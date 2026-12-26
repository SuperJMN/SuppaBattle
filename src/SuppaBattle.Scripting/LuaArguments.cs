using Lua;
using SuppaBattle.Core;

namespace SuppaBattle.Scripting;

/// <summary>
/// Strict argument reader for host functions. Supports both <c>view.fn(...)</c> and <c>view:fn(...)</c> call syntax.
/// </summary>
internal readonly struct LuaArguments
{
    private readonly LuaFunctionExecutionContext context;
    private readonly LuaValue[] values;
    private readonly string functionName;

    public LuaArguments(LuaFunctionExecutionContext context, LuaTable? self, string functionName)
    {
        this.context = context;
        this.functionName = functionName;
        var all = context.Arguments;
        var offset = self is not null && all.Length > 0 && all[0].TryRead<LuaTable>(out var first) && ReferenceEquals(first, self) ? 1 : 0;
        values = all[offset..].ToArray();
    }

    public LuaState State => context.State;

    public LuaValue Raw(int index) => index < values.Length ? values[index] : LuaValue.Nil;

    public bool IsNil(int index) => Raw(index).Type == LuaValueType.Nil;

    public string String(int index) =>
        Raw(index).TryRead<string>(out var value) && Raw(index).Type == LuaValueType.String
            ? value
            : throw Error(index, $"string expected, got {Raw(index).TypeToString()}");

    public string? OptionalString(int index) => IsNil(index) ? null : String(index);

    public bool Boolean(int index) =>
        Raw(index).Type == LuaValueType.Boolean
            ? Raw(index).Read<bool>()
            : throw Error(index, $"boolean expected, got {Raw(index).TypeToString()}");

    public bool? OptionalBoolean(int index) => IsNil(index) ? null : Boolean(index);

    public double Number(int index) =>
        Raw(index).Type == LuaValueType.Number
            ? Raw(index).Read<double>()
            : throw Error(index, $"number expected, got {Raw(index).TypeToString()}");

    public int Int(int index)
    {
        var number = Number(index);
        if (double.IsNaN(number) || Math.Floor(number) != number || number < int.MinValue || number > int.MaxValue)
        {
            throw Error(index, "number has no integer representation");
        }

        return (int)number;
    }

    public int? OptionalInt(int index) => IsNil(index) ? null : Int(index);

    public decimal Decimal(int index)
    {
        var number = Number(index);
        if (!double.IsFinite(number))
        {
            throw Error(index, "finite number expected");
        }

        try
        {
            return (decimal)number;
        }
        catch (OverflowException)
        {
            throw Error(index, "number is out of range");
        }
    }

    public decimal? OptionalDecimal(int index) => IsNil(index) ? null : Decimal(index);

    public LuaTable Table(int index) =>
        Raw(index).TryRead<LuaTable>(out var table) && Raw(index).Type == LuaValueType.Table
            ? table
            : throw Error(index, $"table expected, got {Raw(index).TypeToString()}");

    public LuaTable? OptionalTable(int index) => IsNil(index) ? null : Table(index);

    public T Enum<T>(int index) where T : struct, System.Enum =>
        LuaValues.TryParseEnum<T>(String(index), out var value)
            ? value
            : throw Error(index, $"unknown {typeof(T).Name} '{String(index)}'");

    public PropertyValue Property(int index) => Raw(index).Type switch
    {
        LuaValueType.Number => PropertyValue.FromNumber(Decimal(index)),
        LuaValueType.String => PropertyValue.FromString(String(index)),
        LuaValueType.Boolean => PropertyValue.FromBoolean(Boolean(index)),
        _ => throw Error(index, $"number, string or boolean expected, got {Raw(index).TypeToString()}"),
    };

    public IReadOnlyList<string> StringList(int index) => ReadStrings(Table(index), index);

    public BattleTarget Target(int index)
    {
        var value = Raw(index);
        if (value.Type == LuaValueType.String &&
            string.Equals(value.Read<string>().Trim(), "field", StringComparison.OrdinalIgnoreCase))
        {
            return BattleTarget.Field();
        }

        if (value.Type != LuaValueType.Table)
        {
            throw Error(index, "target expected ({combatant=id}, {side=id}, \"field\" or {field=true}, optionally with token=id)");
        }

        string? combatant = null;
        string? side = null;
        var field = false;
        string? token = null;
        foreach (var (key, entry) in value.Read<LuaTable>())
        {
            var name = key.Type == LuaValueType.String ? key.Read<string>() : null;
            switch (name)
            {
                case "combatant":
                    combatant = entry.Type == LuaValueType.String ? entry.Read<string>() : throw Error(index, "target.combatant must be a string");
                    break;
                case "side":
                    side = entry.Type == LuaValueType.String ? entry.Read<string>() : throw Error(index, "target.side must be a string");
                    break;
                case "field":
                    field = entry.Type == LuaValueType.Boolean && entry.Read<bool>()
                        ? true
                        : throw Error(index, "target.field must be true");
                    break;
                case "token":
                    token = entry.Type == LuaValueType.String ? entry.Read<string>() : throw Error(index, "target.token must be a string");
                    break;
                default:
                    throw Error(index, $"unknown target key '{key}'");
            }
        }

        var scopes = (combatant is null ? 0 : 1) + (side is null ? 0 : 1) + (field ? 1 : 0);
        if (scopes != 1)
        {
            throw Error(index, "target must set exactly one of combatant, side or field");
        }

        return (combatant, side, token) switch
        {
            ({ } id, _, null) => BattleTarget.Combatant(id),
            ({ } id, _, { } tokenId) => BattleTarget.CombatantToken(id, tokenId),
            (_, { } id, null) => BattleTarget.Side(id),
            (_, { } id, { } tokenId) => BattleTarget.SideToken(id, tokenId),
            (_, _, null) => BattleTarget.Field(),
            (_, _, { } tokenId) => BattleTarget.FieldToken(tokenId),
        };
    }

    public DamageOrigin? Origin(int index)
    {
        var table = OptionalTable(index);
        if (table is null)
        {
            return null;
        }

        string? attacker = null;
        string? category = null;
        IReadOnlyList<string>? tags = null;
        foreach (var (key, entry) in table)
        {
            var name = key.Type == LuaValueType.String ? key.Read<string>() : null;
            switch (name)
            {
                case "attackerId":
                    attacker = entry.Type == LuaValueType.String ? entry.Read<string>() : throw Error(index, "origin.attackerId must be a string");
                    break;
                case "categoryId":
                    category = entry.Type == LuaValueType.String ? entry.Read<string>() : throw Error(index, "origin.categoryId must be a string");
                    break;
                case "sourceTags":
                    tags = entry.Type == LuaValueType.Table
                        ? ReadStrings(entry.Read<LuaTable>(), index)
                        : throw Error(index, "origin.sourceTags must be an array of strings");
                    break;
                default:
                    throw Error(index, $"unknown origin key '{key}'");
            }
        }

        return new DamageOrigin(attacker, category, tags);
    }

    private IReadOnlyList<string> ReadStrings(LuaTable table, int index)
    {
        var result = new List<string>();
        for (var position = 1; ; position++)
        {
            var value = table[position];
            if (value.Type == LuaValueType.Nil)
            {
                return result;
            }

            result.Add(value.Type == LuaValueType.String ? value.Read<string>() : throw Error(index, "array of strings expected"));
        }
    }

    private LuaRuntimeException Error(int index, string message) =>
        new(context.State, $"bad argument #{index + 1} to '{functionName}' ({message})");
}
