using Lua;
using SuppaBattle.Core;

namespace SuppaBattle.Scripting;

/// <summary>
/// Conversions from engine values to fresh Lua values. Maps are filled in canonical key order so <c>pairs</c>
/// iteration is deterministic.
/// </summary>
internal static class LuaValues
{
    public static LuaValue String(string? value) => value is null ? LuaValue.Nil : value;

    public static LuaValue Number(int? value) => value is { } number ? number : LuaValue.Nil;

    public static LuaValue Number(decimal value) => (double)value;

    public static LuaValue Name<T>(T? value) where T : struct, Enum => value is { } item ? Name(item) : LuaValue.Nil;

    public static string Name<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
    }

    public static LuaValue Property(PropertyValue value) => value.Kind switch
    {
        PropertyValueKind.Number => (double)value.NumberValue,
        PropertyValueKind.String => value.StringValue,
        PropertyValueKind.Boolean => value.BooleanValue,
        _ => LuaValue.Nil,
    };

    public static LuaTable Array(IEnumerable<string> values)
    {
        var table = new LuaTable();
        var index = 1;
        foreach (var value in values)
        {
            table[index++] = value;
        }

        return table;
    }

    public static LuaTable Map<T>(IReadOnlyDictionary<string, T> values, Func<T, LuaValue> convert)
    {
        var table = new LuaTable(0, values.Count);
        foreach (var key in values.Keys.Order(StringComparer.OrdinalIgnoreCase).ThenBy(x => x, StringComparer.Ordinal))
        {
            table[key] = convert(values[key]);
        }

        return table;
    }

    public static LuaTable Properties(IReadOnlyDictionary<string, PropertyValue> values) => Map(values, Property);

    public static LuaTable Tokens(IEnumerable<StateToken> tokens)
    {
        var table = new LuaTable();
        var index = 1;
        foreach (var token in tokens)
        {
            var entry = new LuaTable(0, 6);
            entry["id"] = token.Id;
            entry["stacks"] = token.Stacks;
            entry["duration"] = Number(token.Duration);
            entry["sourceOwnerId"] = String(token.SourceOwnerId);
            entry["roundsActive"] = token.RoundsActive;
            entry["properties"] = Properties(token.Properties);
            table[index++] = entry;
        }

        return table;
    }

    public static LuaValue Origin(DamageOrigin? origin)
    {
        if (origin is null)
        {
            return LuaValue.Nil;
        }

        var table = new LuaTable(0, 3);
        table["attackerId"] = String(origin.AttackerId);
        table["categoryId"] = String(origin.CategoryId);
        table["sourceTags"] = Array(origin.SourceTags);
        return table;
    }

    public static bool TryParseEnum<T>(string text, out T value) where T : struct, Enum
    {
        var normalized = Normalize(text);
        foreach (var candidate in Enum.GetValues<T>())
        {
            if (string.Equals(Normalize(candidate.ToString()), normalized, StringComparison.Ordinal))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string Normalize(string value) =>
        value.Trim().Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
}
