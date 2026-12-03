using Lua;
using Lua.CodeAnalysis;
using Lua.Runtime;

namespace SuppaBattle.Scripting;

/// <summary>
/// Meters the VM <c>..</c> operator, which LuaCSharp executes as a single <c>CONCAT</c> instruction without any host
/// callback. <see cref="Instrument"/> rewrites compiled prototypes so that every <c>CONCAT A B C</c> is preceded by
/// <code>
/// LOADK X, meter   ; X = C + 1, the first free register
/// CALL  X, 1, 2    ; R(X) := meter()
/// TEST  X, 1       ; not handled by the meter: skip the jump and run the native CONCAT
/// JMP   +1         ; handled by the meter: skip the native CONCAT
/// CONCAT A, B, C
/// </code>
/// The meter reads the operands in place. When no operand is a table with a <c>__concat</c> metamethod it charges the
/// operands' total length and lets the native instruction run, so results and error messages are unchanged. Otherwise
/// it performs the Lua 5.2 concatenation itself, charging every intermediate join before it is built, writes
/// <c>R(A)</c> and skips the native instruction.
/// </summary>
internal sealed class LuaConcatMeter
{
    private const int MeterLength = 4;

    private readonly Action<long> chargeMemory;
    private readonly Dictionary<(int OperandCount, int TargetOffset), LuaFunction> meters = [];

    public LuaConcatMeter(Action<long> chargeMemory)
    {
        this.chargeMemory = chargeMemory;
    }

    /// <summary>
    /// Returns a copy of <paramref name="prototype"/> (and of its nested prototypes) whose concatenations are metered.
    /// </summary>
    public Prototype Instrument(Prototype prototype, string scriptId)
    {
        var children = prototype.ChildPrototypes.ToArray().Select(child => Instrument(child, scriptId)).ToArray();
        var code = prototype.Code;
        var lines = prototype.LineInfo;

        // Old pc -> first new pc emitted for it (the meter prologue for a CONCAT); the extra entry maps the end.
        var starts = new int[code.Length + 1];
        var position = 0;
        for (var pc = 0; pc < code.Length; pc++)
        {
            starts[pc] = position;
            position += code[pc].OpCode == OpCode.Concat ? MeterLength + 1 : 1;
        }

        starts[code.Length] = position;
        if (position == code.Length && children.SequenceEqual(prototype.ChildPrototypes.ToArray()))
        {
            return prototype;
        }

        var constants = prototype.Constants.ToArray().ToList();
        var constantIndexes = new Dictionary<LuaFunction, int>(ReferenceEqualityComparer.Instance);
        var newCode = new Instruction[position];
        var newLines = new int[position];
        var maxStackSize = prototype.MaxStackSize;
        for (var pc = 0; pc < code.Length; pc++)
        {
            var instruction = code[pc];
            var at = starts[pc];
            for (var index = at; index < starts[pc + 1]; index++)
            {
                newLines[index] = lines[pc];
            }

            switch (instruction.OpCode)
            {
                case OpCode.Concat:
                    {
                        if (pc > 0 && SkipsNextInstruction(code[pc - 1]))
                        {
                            throw new InvalidOperationException($"Script '{scriptId}' has a concatenation the sandbox cannot meter.");
                        }

                        if (instruction.A > instruction.C)
                        {
                            throw new InvalidOperationException($"Script '{scriptId}' has a concatenation the sandbox cannot meter.");
                        }

                        var register = instruction.C + 1;
                        if (register > Instruction.MaxArgA)
                        {
                            throw new LuaScriptException(
                                LuaScriptErrorKind.Compile,
                                scriptId,
                                null,
                                $"Script '{scriptId}' failed to compile: a concatenation on line {lines[pc]} uses too many registers to be metered.");
                        }

                        var meter = Meter(instruction.C - instruction.B + 1, instruction.B - instruction.A);
                        if (!constantIndexes.TryGetValue(meter, out var constant))
                        {
                            constant = constants.Count;
                            if (constant > Instruction.MaxArgBx)
                            {
                                throw new LuaScriptException(
                                    LuaScriptErrorKind.Compile,
                                    scriptId,
                                    null,
                                    $"Script '{scriptId}' failed to compile: a function on line {prototype.LineDefined} has too many constants for its concatenations to be metered.");
                            }

                            constants.Add(meter);
                            constantIndexes.Add(meter, constant);
                        }

                        newCode[at] = Encode(OpCode.LoadK, register, bx: constant);
                        newCode[at + 1] = Encode(OpCode.Call, register, b: 1, c: 2);
                        newCode[at + 2] = Encode(OpCode.Test, register, c: 1);
                        newCode[at + 3] = Encode(OpCode.Jmp, 0, sbx: 1);
                        newCode[at + 4] = instruction;
                        maxStackSize = Math.Max(maxStackSize, register + 1);
                        break;
                    }

                case OpCode.Jmp:
                case OpCode.ForLoop:
                case OpCode.ForPrep:
                case OpCode.TForLoop:
                    instruction.SBx = starts[pc + 1 + instruction.SBx] - (at + 1);
                    newCode[at] = instruction;
                    break;
                default:
                    newCode[at] = instruction;
                    break;
            }
        }

        var locals = prototype.LocalVariables.ToArray();
        for (var index = 0; index < locals.Length; index++)
        {
            locals[index].StartPc = starts[locals[index].StartPc];
            locals[index].EndPc = starts[locals[index].EndPc];
        }

        return new Prototype(
            prototype.ChunkName,
            prototype.LineDefined,
            prototype.LastLineDefined,
            prototype.ParameterCount,
            maxStackSize,
            prototype.HasVariableArguments,
            [.. constants],
            newCode,
            children,
            newLines,
            locals,
            prototype.UpValues.ToArray());
    }

    // Lua's code generator only follows these with a jump or their paired instruction, never with a CONCAT.
    private static bool SkipsNextInstruction(Instruction instruction) => instruction.OpCode switch
    {
        OpCode.Eq or OpCode.Lt or OpCode.Le or OpCode.Test or OpCode.TestSet or OpCode.TForCall => true,
        OpCode.LoadBool => instruction.C != 0,
        _ => false,
    };

    private static Instruction Encode(OpCode opCode, int a, int b = 0, int c = 0, int? bx = null, int? sbx = null)
    {
        var instruction = new Instruction(0) { OpCode = opCode, A = a };
        if (bx is { } unsigned)
        {
            instruction.Bx = unsigned;
        }
        else if (sbx is { } signed)
        {
            instruction.SBx = signed;
        }
        else
        {
            instruction.B = b;
            instruction.C = c;
        }

        return instruction;
    }

    private LuaFunction Meter(int operandCount, int targetOffset)
    {
        if (meters.TryGetValue((operandCount, targetOffset), out var existing))
        {
            return existing;
        }

        LuaFunction? self = null;
        self = new LuaFunction("concat", (context, cancellationToken) => MeterAsync(context, self!, operandCount, targetOffset, cancellationToken));
        meters.Add((operandCount, targetOffset), self);
        return self;
    }

    private async ValueTask<int> MeterAsync(
        LuaFunctionExecutionContext context,
        LuaFunction self,
        int operandCount,
        int targetOffset,
        CancellationToken cancellationToken)
    {
        // The instrumented CALL passes no arguments, so the meter sits right above the operands R(B)..R(C).
        var stack = context.State.Stack;
        var functionSlot = context.FrameBase - 1;
        var first = functionSlot - operandCount;
        if (context.ArgumentCount != 0 || first < 0 || !stack[functionSlot].TryRead<LuaFunction>(out var called) ||
            !ReferenceEquals(called, self))
        {
            throw new InvalidOperationException("The concatenation meter ran outside an instrumented concatenation.");
        }

        if (NativeJoinLength(stack.AsSpan().Slice(first, operandCount)) is { } length)
        {
            chargeMemory(length);
            return context.Return(false);
        }

        var operands = stack.AsSpan().Slice(first, operandCount).ToArray();
        var result = await ConcatenateAsync(context, operands, cancellationToken);
        context.State.Stack[first - targetOffset] = result;
        return context.Return(true);
    }

    /// <summary>
    /// Returns the characters the native instruction may join (string and number operands, numbers formatted with the
    /// invariant culture), or <see langword="null"/> when an operand has a <c>__concat</c> metamethod and the meter
    /// must concatenate itself. Without metamethods the native instruction joins at most these characters before it
    /// returns or fails on an operand that cannot be concatenated.
    /// </summary>
    private static long? NativeJoinLength(ReadOnlySpan<LuaValue> operands)
    {
        long length = 0;
        foreach (var operand in operands)
        {
            if (HasConcatMetamethod(operand))
            {
                return null;
            }

            if (operand.Type is LuaValueType.String or LuaValueType.Number)
            {
                length += operand.ToString().Length;
            }
        }

        return length;
    }

    private static bool HasConcatMetamethod(LuaValue value) =>
        value.TryRead<LuaTable>(out var table) && table.Metatable is { } metatable && metatable["__concat"].Type != LuaValueType.Nil;

    private static bool ToStringInPlace(ref LuaValue value)
    {
        if (value.Type == LuaValueType.String)
        {
            return true;
        }

        if (value.Type == LuaValueType.Number)
        {
            value = value.ToString();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Lua 5.2 <c>luaV_concat</c>, as LuaCSharp implements it: operands are folded from the right, runs of strings and
    /// numbers are joined at once, and other pairs go through <c>__concat</c> (left operand first).
    /// </summary>
    private async ValueTask<LuaValue> ConcatenateAsync(LuaFunctionExecutionContext context, LuaValue[] values, CancellationToken cancellationToken)
    {
        var total = values.Length;
        while (total > 1)
        {
            var top = total;
            var joined = 2;
            var left = values[top - 2];
            if (left.Type is not (LuaValueType.String or LuaValueType.Number) || !ToStringInPlace(ref values[top - 1]))
            {
                var right = values[top - 1];
                var metamethod = Metamethod(left);
                if (metamethod.Type == LuaValueType.Nil)
                {
                    metamethod = Metamethod(right);
                }

                if (metamethod.Type == LuaValueType.Nil)
                {
                    LuaRuntimeException.AttemptInvalidOperation(context.State, "concatenate", left, right);
                }

                var results = await context.State.CallAsync(metamethod, [left, right], cancellationToken);
                values[top - 2] = results.Length > 0 ? results[0] : LuaValue.Nil;
            }
            else if (values[top - 1].Read<string>().Length == 0)
            {
                ToStringInPlace(ref values[top - 2]);
            }
            else if (left.Type == LuaValueType.String && left.Read<string>().Length == 0)
            {
                values[top - 2] = values[top - 1];
            }
            else
            {
                long length = values[top - 1].Read<string>().Length;
                for (joined = 1; joined < total; joined++)
                {
                    if (!ToStringInPlace(ref values[top - joined - 1]))
                    {
                        break;
                    }

                    length += values[top - joined - 1].Read<string>().Length;
                }

                chargeMemory(length);
                values[top - joined] = string.Concat(values.Skip(top - joined).Take(joined).Select(x => x.Read<string>()));
            }

            total -= joined - 1;
        }

        return values[0];
    }

    private static LuaValue Metamethod(LuaValue value) =>
        value.TryRead<LuaTable>(out var table) && table.Metatable is { } metatable ? metatable["__concat"] : LuaValue.Nil;
}
