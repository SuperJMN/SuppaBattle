using System.Globalization;
using System.Text;
using Lua;
using Lua.Runtime;
using Lua.Standard;

namespace SuppaBattle.Scripting;

/// <summary>
/// Owns the single <see cref="LuaState"/> of a runtime and builds fresh, allowlisted environments per invocation.
/// </summary>
internal sealed class LuaSandbox
{
    private static readonly string[] BasicFunctions =
    [
        "assert", "error", "getmetatable", "ipairs", "next", "pairs", "pcall", "rawequal", "rawget", "rawlen", "rawset",
        "select", "setmetatable", "tonumber", "type", "xpcall",
    ];

    // Pattern matching (find without plain, match, gmatch, gsub) is excluded: LuaCSharp's backtracking matcher does
    // not observe cancellation, so a single call could stall far past the instruction budget.
    private static readonly string[] MeteredStringFunctions = ["byte", "char", "len", "reverse", "sub"];

    // Only functions whose results are exact under IEEE 754 (or pure integer/bit manipulation) are kept, so results
    // do not depend on the platform's libm (ldexp is replaced by an exact Math.ScaleB wrapper). The `^` operator
    // still delegates to Math.Pow.
    private static readonly string[] MathFunctions =
    [
        "abs", "ceil", "deg", "floor", "fmod", "frexp", "max", "min", "modf", "rad", "sqrt",
    ];

    private static readonly string[] BitwiseFunctions =
    [
        "arshift", "band", "bnot", "bor", "btest", "bxor", "extract", "lrotate", "lshift", "replace", "rrotate", "rshift",
    ];

    /// <summary>
    /// Characters scanned or produced by host string work per charged instruction.
    /// </summary>
    internal const int CharactersPerInstruction = 16;

    private readonly LuaState state;
    private readonly LuaFunction instructionHook;
    private readonly Action<long> charge;
    private readonly Action<long> chargeMemory;
    private readonly LuaConcatMeter concatMeter;
    private readonly int maxStringLength;
    private readonly KeyValuePair<string, LuaValue>[] basics;
    private readonly KeyValuePair<string, LuaValue>[] stringLibrary;
    private readonly KeyValuePair<string, LuaValue>[] tableLibrary;
    private readonly KeyValuePair<string, LuaValue>[] mathLibrary;
    private readonly KeyValuePair<string, LuaValue>[] bitwiseLibrary;

    public LuaSandbox(LuaScriptRuntimeOptions options, LuaFunction instructionHook, Action<long> charge, Action<long> chargeMemory)
    {
        this.instructionHook = instructionHook;
        this.charge = charge;
        this.chargeMemory = chargeMemory;
        concatMeter = new LuaConcatMeter(chargeMemory);
        maxStringLength = options.MaxStringLength;
        state = LuaState.Create();
        state.MaxCallDepth = options.MaxCallDepth;
        state.OpenBasicLibrary();
        state.OpenStringLibrary();
        state.OpenTableLibrary();
        state.OpenMathLibrary();
        state.OpenBitwiseLibrary();

        var globals = state.Environment;
        var originalToString = globals["tostring"].Read<LuaFunction>();
        var strings = globals["string"].Read<LuaTable>();
        var originals = strings.ToDictionary(x => x.Key.Read<string>(), x => x.Value.Read<LuaFunction>(), StringComparer.Ordinal);

        // The string metatable's __index closes over this table, so rebuild it in place and lock the metatable so
        // scripts can neither reach nor mutate it through getmetatable("").
        strings.Clear();
        foreach (var name in MeteredStringFunctions)
        {
            strings[name] = Metered(name, originals[name]);
        }

        strings["find"] = CreatePlainFind(originals["find"]);
        strings["format"] = Metered("format", originals["format"], hideIdentities: true);
        strings["rep"] = new LuaFunction("rep", Rep);
        strings["upper"] = new LuaFunction("upper", (context, _) => AsciiCase(context, upper: true));
        strings["lower"] = new LuaFunction("lower", (context, _) => AsciiCase(context, upper: false));
        Call(state.Load("getmetatable('').__metatable = false", "sandbox", globals), [], CancellationToken.None);

        basics = Pick(globals, BasicFunctions);
        basics = [.. basics, new("tostring", CreateToString(originalToString)), new("_VERSION", "Lua 5.2")];
        stringLibrary = strings.Select(x => new KeyValuePair<string, LuaValue>(x.Key.Read<string>(), x.Value)).ToArray();
        var table = globals["table"].Read<LuaTable>();
        tableLibrary =
        [
            new("concat", MeteredConcat(table["concat"].Read<LuaFunction>())),
            new("insert", Metered("insert", table["insert"].Read<LuaFunction>(), capResults: false)),
            new("pack", Metered("pack", table["pack"].Read<LuaFunction>(), capResults: false)),
            new("remove", Metered("remove", table["remove"].Read<LuaFunction>(), capResults: false)),
            new("sort", MeteredSort(table["sort"].Read<LuaFunction>())),
            new("unpack", MeteredUnpack(table["unpack"].Read<LuaFunction>())),
        ];
        var math = globals["math"].Read<LuaTable>();
        mathLibrary =
        [
            .. Pick(math, MathFunctions),
            new("ldexp", new LuaFunction("ldexp", Ldexp)),
            new("huge", math["huge"]),
            new("pi", math["pi"]),
        ];
        bitwiseLibrary = Pick(globals["bit32"].Read<LuaTable>(), BitwiseFunctions);

        globals.Clear();
        state.LoadedModules.Clear();
    }

    public Prototype Compile(string source, string chunkName) => concatMeter.Instrument(state.Load(source, chunkName).Proto, chunkName);

    public void ResetInstructionCounter() => state.SetHook(instructionHook, string.Empty, LuaScriptRuntime.InstructionCheckInterval);

    public LuaTable CreateEnvironment(LuaBattleBindings bindings)
    {
        var environment = new LuaTable(0, basics.Length + 8);
        Fill(environment, basics);
        environment["_G"] = environment;
        environment["string"] = Fill(new LuaTable(0, stringLibrary.Length), stringLibrary);
        environment["table"] = Fill(new LuaTable(0, tableLibrary.Length), tableLibrary);
        environment["bit32"] = Fill(new LuaTable(0, bitwiseLibrary.Length), bitwiseLibrary);
        var math = Fill(new LuaTable(0, mathLibrary.Length + 1), mathLibrary);
        math["random"] = bindings.CreateMathRandom();
        environment["math"] = math;
        return environment;
    }

    public LuaTable? RunChunk(Prototype prototype, LuaTable environment, CancellationToken token)
    {
        var results = Call(new LuaClosure(state, prototype, environment), [], token);
        return results.Length > 0 && results[0].TryRead<LuaTable>(out var table) ? table : null;
    }

    public LuaValue[] Call(LuaFunction function, ReadOnlySpan<LuaValue> arguments, CancellationToken token)
    {
        var top = state.Stack.Count;
        try
        {
            var pending = state.CallAsync(function, arguments, token);
            // Every host binding completes synchronously, so the interpreter never actually suspends.
            return pending.IsCompleted ? pending.Result : pending.AsTask().GetAwaiter().GetResult();
        }
        finally
        {
            if (state.Stack.Count > top)
            {
                state.Stack.PopUntil(top);
            }
        }
    }

    private static KeyValuePair<string, LuaValue>[] Pick(LuaTable source, IEnumerable<string> names) =>
        names.Select(name => new KeyValuePair<string, LuaValue>(name, source[name]))
            .Where(x => x.Value.Type != LuaValueType.Nil)
            .ToArray();

    private static LuaTable Fill(LuaTable table, KeyValuePair<string, LuaValue>[] entries)
    {
        foreach (var (key, value) in entries)
        {
            table[key] = value;
        }

        return table;
    }

    private static bool HidesIdentity(LuaValue value)
    {
        switch (value.Type)
        {
            case LuaValueType.Table:
                var metatable = value.Read<LuaTable>().Metatable;
                return metatable is null || metatable["__tostring"].Type == LuaValueType.Nil;
            case LuaValueType.Function:
            case LuaValueType.Thread:
            case LuaValueType.UserData:
            case LuaValueType.LightUserData:
                return true;
            default:
                return false;
        }
    }

    // Reference values would otherwise print a process-specific identity hash, which breaks replay determinism.
    private static LuaFunction CreateToString(LuaFunction original) => new(
        "tostring",
        async (context, cancellationToken) =>
        {
            var value = context.GetArgument(0);
            if (HidesIdentity(value))
            {
                return context.Return(value.TypeToString());
            }

            var results = await context.State.CallAsync(original, [value], cancellationToken);
            return context.Return(results.Length > 0 ? results[0] : LuaValue.Nil);
        });

    /// <summary>
    /// Wraps a library function so the characters it scans (string arguments, array parts of table arguments) and
    /// produces are charged against the budget, string results are charged against the memory budget, and string
    /// results longer than the configured maximum fail.
    /// </summary>
    private LuaFunction Metered(string name, LuaFunction original, bool hideIdentities = false, bool capResults = true) => new(
        name,
        async (context, cancellationToken) =>
        {
            var arguments = context.Arguments.ToArray();
            long scanned = 0;
            for (var index = 0; index < arguments.Length; index++)
            {
                var argument = arguments[index];
                if (argument.Type == LuaValueType.String)
                {
                    scanned += argument.Read<string>().Length;
                }
                else if (argument.Type == LuaValueType.Table)
                {
                    scanned += argument.Read<LuaTable>().ArrayLength;
                }

                if (hideIdentities && index > 0 && HidesIdentity(argument))
                {
                    arguments[index] = argument.TypeToString();
                }
            }

            charge(scanned / CharactersPerInstruction);
            var results = await context.State.CallAsync(original, arguments, cancellationToken);
            foreach (var result in results)
            {
                if (capResults && result.Type == LuaValueType.String)
                {
                    var length = result.Read<string>().Length;
                    ThrowIfTooLong(context, $"string.{name}", length);
                    charge(length / CharactersPerInstruction);
                    chargeMemory(length);
                }
            }

            return context.Return(results);
        });

    // table.concat builds its whole result before returning, so its exact length is computed, capped and charged first.
    private LuaFunction MeteredConcat(LuaFunction original) => new(
        "concat",
        async (context, cancellationToken) =>
        {
            var table = context.GetArgument<LuaTable>(0);
            var separator = context.HasArgument(1) ? context.GetArgument<string>(1) : string.Empty;
            var first = context.HasArgument(2) ? (long)context.GetArgument<double>(2) : 1;
            var last = context.HasArgument(3) ? (long)context.GetArgument<double>(3) : await LengthAsync(context, table, cancellationToken);
            long length = 0;
            long count = 0;
            try
            {
                for (var index = first; index <= last; index++)
                {
                    var value = table[index];
                    if (value.Type == LuaValueType.String)
                    {
                        length += value.Read<string>().Length;
                    }
                    else if (value.Type == LuaValueType.Number)
                    {
                        length += value.Read<double>().ToString(CultureInfo.InvariantCulture).Length;
                    }
                    else
                    {
                        break; // The original reports the invalid element.
                    }

                    length += index == last ? 0 : separator.Length;
                    count++;
                    ThrowIfTooLong(context, "table.concat", length);
                }
            }
            finally
            {
                // Charge the scan even when an oversized result is rejected part-way.
                charge((count + length) / CharactersPerInstruction);
            }

            chargeMemory(length);

            // Pass the resolved bounds so a __len metamethod is not evaluated twice.
            var results = await context.State.CallAsync(original, [table, separator, first, last], cancellationToken);
            return context.Return(results);
        });

    // table.unpack pushes j - i + 1 values regardless of the table's size.
    private LuaFunction MeteredUnpack(LuaFunction original) => new(
        "unpack",
        async (context, cancellationToken) =>
        {
            var table = context.GetArgument<LuaTable>(0);
            var first = context.HasArgument(1) ? (long)context.GetArgument<double>(1) : 1;
            var last = context.HasArgument(2) ? (long)context.GetArgument<double>(2) : await LengthAsync(context, table, cancellationToken);
            charge(last < first ? 0 : (long)Math.Min(long.MaxValue, ((decimal)last - first + 1) / CharactersPerInstruction));
            var results = await context.State.CallAsync(original, [table, first, last], cancellationToken);
            return context.Return(results);
        });

    // table.sort performs O(n log n) comparisons; without a comparator each one scans string elements on the host.
    private LuaFunction MeteredSort(LuaFunction original) => new(
        "sort",
        async (context, cancellationToken) =>
        {
            var table = context.GetArgument<LuaTable>(0);
            // Charge by the raw array length and leave any __len metamethod for the original to evaluate exactly once.
            // A larger __len only adds work that is metered anyway: with a comparator every extra comparison runs Lua
            // code counted by the VM hook, and without one the first nil element fails its comparison at once.
            long length = table.ArrayLength;
            if (length > 1)
            {
                var passes = (long)Math.Ceiling(Math.Log2(length));
                long scanned = length;
                if (!context.HasArgument(1))
                {
                    for (var index = 1L; index <= length; index++)
                    {
                        var value = table[index];
                        if (value.Type == LuaValueType.Nil)
                        {
                            break;
                        }

                        if (value.Type == LuaValueType.String)
                        {
                            scanned += value.Read<string>().Length;
                        }
                    }
                }

                charge(scanned > long.MaxValue / passes ? long.MaxValue : scanned * passes / CharactersPerInstruction);
            }

            var results = await context.State.CallAsync(original, context.Arguments.ToArray(), cancellationToken);
            return context.Return(results);
        });

    // Mirrors LuaCSharp's length resolution for table functions: a __len metamethod wins over the array length.
    private static async ValueTask<long> LengthAsync(LuaFunctionExecutionContext context, LuaTable table, CancellationToken cancellationToken)
    {
        var metamethod = table.Metatable?["__len"] ?? LuaValue.Nil;
        if (metamethod.Type == LuaValueType.Nil)
        {
            return table.ArrayLength;
        }

        var results = await context.State.CallAsync(metamethod, [table], cancellationToken);
        if (results.Length == 0 || results[0].Type != LuaValueType.Number)
        {
            throw new LuaRuntimeException(context.State, "object length is not a number");
        }

        var length = results[0].Read<double>();
        if (double.IsNaN(length) || length < int.MinValue || length > int.MaxValue)
        {
            throw new LuaRuntimeException(context.State, "object length is out of range");
        }

        return (int)length;
    }

    private LuaFunction CreatePlainFind(LuaFunction original) => new(
        "find",
        async (context, cancellationToken) =>
        {
            var subject = context.GetArgument<string>(0);
            var needle = context.GetArgument<string>(1);
            var plain = context.ArgumentCount > 3 ? context.Arguments[3] : LuaValue.Nil;
            if (plain.Type == LuaValueType.Nil || (plain.Type == LuaValueType.Boolean && !plain.Read<bool>()))
            {
                throw new LuaRuntimeException(
                    context.State,
                    "string patterns are disabled in the sandbox; use string.find(s, text, init, true)");
            }

            // Worst-case plain search compares every needle character at every subject position.
            charge((long)subject.Length * Math.Max(1, needle.Length) / CharactersPerInstruction);
            var results = await context.State.CallAsync(original, context.Arguments.ToArray(), cancellationToken);
            return context.Return(results);
        });

    private ValueTask<int> Rep(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
    {
        var text = context.GetArgument<string>(0);
        var count = Math.Truncate(context.GetArgument<double>(1));
        var separator = context.HasArgument(2) ? context.GetArgument<string>(2) : string.Empty;
        if (!(count >= 1) || text.Length + separator.Length == 0)
        {
            return new ValueTask<int>(context.Return(string.Empty));
        }

        var length = count * text.Length + (count - 1) * separator.Length;
        ThrowIfTooLong(context, "string.rep", length);
        charge((long)length / CharactersPerInstruction);
        chargeMemory((long)length);
        var builder = new StringBuilder((int)length);
        for (var index = 0; index < (int)count; index++)
        {
            if (index > 0)
            {
                builder.Append(separator);
            }

            builder.Append(text);
        }

        return new ValueTask<int>(context.Return(builder.ToString()));
    }

    // Lua's C library cases ASCII letters only in the default "C" locale; keep that, independent of the device culture.
    private ValueTask<int> AsciiCase(LuaFunctionExecutionContext context, bool upper)
    {
        var text = context.GetArgument<string>(0);
        charge(text.Length / CharactersPerInstruction);
        chargeMemory(text.Length);
        var result = string.Create(text.Length, (text, upper), static (span, state) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                var character = state.text[index];
                span[index] = state.upper
                    ? character is >= 'a' and <= 'z' ? (char)(character - 32) : character
                    : character is >= 'A' and <= 'Z' ? (char)(character + 32) : character;
            }
        });
        return new ValueTask<int>(context.Return(result));
    }

    // Exact replacement for LuaCSharp's x * Math.Pow(2, e), which depends on the platform libm.
    private static ValueTask<int> Ldexp(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
    {
        var mantissa = context.GetArgument<double>(0);
        var exponent = context.GetArgument<double>(1);
        if (double.IsNaN(exponent) || Math.Floor(exponent) != exponent || exponent < int.MinValue || exponent > int.MaxValue)
        {
            throw new LuaRuntimeException(context.State, "bad argument #2 to 'ldexp' (number has no integer representation)");
        }

        return new ValueTask<int>(context.Return(Math.ScaleB(mantissa, (int)exponent)));
    }

    private void ThrowIfTooLong(LuaFunctionExecutionContext context, string name, double length)
    {
        if (length > maxStringLength)
        {
            throw new LuaRuntimeException(context.State, $"{name} result exceeds the maximum length of {maxStringLength}");
        }
    }
}
