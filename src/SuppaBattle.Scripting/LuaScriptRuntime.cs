using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Lua;
using Lua.Runtime;
using SuppaBattle.Content;
using SuppaBattle.Core;

namespace SuppaBattle.Scripting;

/// <summary>
/// Limits applied by <see cref="LuaScriptRuntime"/> to every hook invocation.
/// </summary>
public sealed record LuaScriptRuntimeOptions
{
    /// <summary>
    /// Maximum number of Lua VM instructions one outermost hook invocation may execute before it is aborted with
    /// <see cref="LuaScriptErrorKind.InstructionBudgetExceeded"/>. The budget covers re-running the script chunk, every
    /// hook triggered re-entrantly through operations, and host string work (one instruction per 16 characters scanned
    /// or produced). VM instructions are charged in deterministic blocks of
    /// <see cref="LuaScriptRuntime.InstructionCheckInterval"/>. Default: 100 000.
    /// </summary>
    public int InstructionBudget { get; init; } = 100_000;

    /// <summary>
    /// Maximum Lua call depth (Lua frames plus host callbacks). Bounds recursion deterministically before the platform
    /// stack limit is reached. Default: 128.
    /// </summary>
    public int MaxCallDepth { get; init; } = 128;

    /// <summary>
    /// Maximum length of a string returned by a <c>string</c> library function or <c>table.concat</c>. The <c>..</c>
    /// operator is limited only by <see cref="MemoryBudget"/>. Default: 65 536 characters.
    /// </summary>
    public int MaxStringLength { get; init; } = 65_536;

    /// <summary>
    /// Maximum number of string characters (UTF-16 code units) one outermost hook invocation may create before it is
    /// aborted with <see cref="LuaScriptErrorKind.MemoryBudgetExceeded"/>. The budget is shared with every hook
    /// triggered re-entrantly through operations and counts the results of the <c>..</c> operator (every intermediate
    /// join, charged before it is built), of <c>string</c> library functions and of <c>table.concat</c>. It is
    /// cumulative (discarded strings are not refunded) and depends only on string lengths, so it aborts at the same
    /// point on every platform. Default: 4 194 304 characters.
    /// </summary>
    public int MemoryBudget { get; init; } = 4_194_304;

    /// <summary>
    /// Canonical, culture-independent form of every option, used in <see cref="LuaScriptRuntime.Identity"/>. Any new
    /// option that can change hook behaviour must be appended here.
    /// </summary>
    internal string ToCanonicalString() => string.Create(
        CultureInfo.InvariantCulture,
        $"instructionBudget={InstructionBudget};maxCallDepth={MaxCallDepth};maxStringLength={MaxStringLength};memoryBudget={MemoryBudget}");
}

/// <summary>
/// Classifies failures raised by <see cref="LuaScriptRuntime"/>.
/// </summary>
public enum LuaScriptErrorKind
{
    /// <summary>The script source has a syntax error.</summary>
    Compile,

    /// <summary>The hook raised a Lua error, called a disallowed function, or passed invalid arguments to the engine.</summary>
    Runtime,

    /// <summary>The hook exceeded <see cref="LuaScriptRuntimeOptions.InstructionBudget"/>.</summary>
    InstructionBudgetExceeded,

    /// <summary>The invoked script id is not loaded in the runtime.</summary>
    UnknownScript,

    /// <summary>The script does not expose the invoked hook, or exposes several hooks matching it case-insensitively.</summary>
    UnknownHook,

    /// <summary>The script chunk did not return a table of hook functions.</summary>
    InvalidModule,

    /// <summary>The hook created more string characters than <see cref="LuaScriptRuntimeOptions.MemoryBudget"/>.</summary>
    MemoryBudgetExceeded,
}

/// <summary>
/// Controlled failure raised by <see cref="LuaScriptRuntime"/>. It propagates out of the <see cref="BattleEngine"/>
/// call that triggered the hook; <see cref="BattleEngine.ExecuteRound"/> works on a clone, so the caller's state is left
/// untouched.
/// </summary>
public sealed class LuaScriptException : Exception
{
    public LuaScriptException(LuaScriptErrorKind kind, string scriptId, string? hookName, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        ScriptId = scriptId;
        HookName = hookName;
    }

    public LuaScriptErrorKind Kind { get; }

    public string ScriptId { get; }

    public string? HookName { get; }
}

/// <summary>
/// Deterministic, sandboxed Lua 5.2 implementation of <see cref="ICustomEffectRuntime"/> built on the pure C#
/// LuaCSharp interpreter (no <c>Reflection.Emit</c>, no native binaries).
/// </summary>
/// <remarks>
/// <para>
/// Each script chunk must return a table of hook functions; the engine calls <c>hooks[hookName](ctx)</c>. Script ids
/// are matched case-insensitively; hook names match exactly first and then by a unique case-insensitive match.
/// </para>
/// <para>
/// Every invocation re-runs the compiled chunk in a fresh sandbox environment, so globals, upvalues and library edits
/// never leak between hooks, cloned states, AI lookahead or replays. The sandbox exposes only deterministic libraries:
/// no <c>io</c>, <c>os</c>, <c>debug</c>, <c>package</c>, <c>require</c>, <c>load</c>, <c>dofile</c>, <c>loadfile</c>,
/// <c>print</c>, <c>collectgarbage</c>, <c>coroutine</c> or clock access; <c>math.random(m[, n])</c> draws through the
/// engine's <see cref="IRandomSource"/> via <see cref="IBattleOperations.RollRandom"/>.
/// </para>
/// <para>
/// The runtime is safe to share between battles and replays. Calls are serialized; nested hooks triggered through
/// operations run re-entrantly on the same thread.
/// </para>
/// </remarks>
public sealed class LuaScriptRuntime : ICustomEffectRuntime
{
    /// <summary>
    /// Number of Lua VM instructions charged per budget check.
    /// </summary>
    public const int InstructionCheckInterval = 64;

    private readonly object gate = new();
    private readonly LuaScriptRuntimeOptions options;
    private readonly Dictionary<string, CompiledScript> scripts = new(StringComparer.OrdinalIgnoreCase);
    private readonly LuaSandbox sandbox;
    private readonly List<ActiveInvocation> active = [];
    private CancellationTokenSource? abortSource;
    private Exception? abortFailure;
    private long consumed;
    private long allocated;

    public LuaScriptRuntime(IEnumerable<PackScriptDefinition> scripts, LuaScriptRuntimeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        this.options = options ?? new LuaScriptRuntimeOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(this.options.InstructionBudget, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(this.options.MaxCallDepth, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(this.options.MaxStringLength, 0, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(this.options.MemoryBudget, 1, nameof(options));
        Identity = $"suppabattle-lua/{AssemblyVersion(typeof(LuaScriptRuntime))};luacsharp/{AssemblyVersion(typeof(LuaState))};{this.options.ToCanonicalString()}";

        sandbox = new LuaSandbox(this.options, new LuaFunction("budget", OnInstructionCheck), ChargeHostWork, ChargeMemory);
        foreach (var script in scripts)
        {
            ArgumentNullException.ThrowIfNull(script, nameof(scripts));
            if (string.IsNullOrWhiteSpace(script.Id))
            {
                throw new ArgumentException("Script ids cannot be blank.", nameof(scripts));
            }

            var id = script.Id.Trim();
            if (script.Source is null)
            {
                throw new ArgumentException($"Script '{id}' has no resolved source.", nameof(scripts));
            }

            if (this.scripts.ContainsKey(id))
            {
                throw new ArgumentException($"Duplicate script id '{id}'.", nameof(scripts));
            }

            Prototype prototype;
            try
            {
                prototype = sandbox.Compile(script.Source, id);
            }
            catch (Exception ex) when (ex is LuaParseException or LuaCompileException)
            {
                throw new LuaScriptException(LuaScriptErrorKind.Compile, id, null, $"Script '{id}' failed to compile: {ex.Message}", ex);
            }

            this.scripts.Add(id, new CompiledScript(id, prototype));
        }
    }

    /// <summary>
    /// Replay identity: <c>suppabattle-lua/&lt;adapter version&gt;;luacsharp/&lt;interpreter version&gt;;</c> followed by the
    /// canonical options (<c>instructionBudget=…;maxCallDepth=…;maxStringLength=…;memoryBudget=…</c>). Runtimes built with equal options
    /// from the same assemblies share it; script sources are not part of it (they are covered by <c>ContentHash</c>).
    /// </summary>
    public string Identity { get; }

    private static string AssemblyVersion(Type type)
    {
        var assembly = type.Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
               ?? assembly.GetName().Version?.ToString()
               ?? "0.0.0";
    }

    /// <summary>
    /// Creates a runtime for every script declared by <paramref name="pack"/> (for example a composed session pack).
    /// </summary>
    public static LuaScriptRuntime FromPack(ContentPackDefinition pack, LuaScriptRuntimeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return new LuaScriptRuntime(pack.Scripts, options);
    }

    public void Invoke(CustomEffectInvocation invocation, IProposalContext context)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentNullException.ThrowIfNull(context);

        lock (gate)
        {
            if (active.Count == 0)
            {
                InvokeOutermost(invocation, context);
            }
            else
            {
                InvokeNested(invocation, context);
            }
        }
    }

    private void InvokeOutermost(CustomEffectInvocation invocation, IProposalContext context)
    {
        using var source = new CancellationTokenSource();
        abortSource = source;
        abortFailure = null;
        consumed = 0;
        allocated = 0;
        sandbox.ResetInstructionCounter();

        // Culture-sensitive formatting and casing inside the interpreter must not depend on the device locale.
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        try
        {
            Run(invocation, context, source.Token);
        }
        catch (Exception ex)
        {
            var failure = abortFailure ?? Classify(invocation, ex);
            if (ReferenceEquals(failure, ex))
            {
                throw;
            }

            ExceptionDispatchInfo.Capture(failure).Throw();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
            abortSource = null;
            abortFailure = null;
        }
    }

    private void InvokeNested(CustomEffectInvocation invocation, IProposalContext context)
    {
        var token = abortSource!.Token;
        ThrowIfAborted(token);
        try
        {
            Run(invocation, context, token);
        }
        catch (Exception ex)
        {
            // A failing nested hook aborts the whole script call chain, so outer pcall/xpcall frames cannot swallow it.
            throw Abort(abortFailure ?? Classify(invocation, ex));
        }
    }

    /// <summary>
    /// Records <paramref name="failure"/> as the root cause of the current script call chain (unless one is already
    /// recorded) and cancels the chain. The returned exception is the one LuaCSharp's <c>pcall</c>/<c>xpcall</c>
    /// re-throw instead of catching.
    /// </summary>
    internal OperationCanceledException Abort(Exception failure)
    {
        abortFailure ??= failure;
        abortSource?.Cancel();
        return new OperationCanceledException("Script execution was aborted.", abortFailure, abortSource?.Token ?? CancellationToken.None);
    }

    private void Run(CustomEffectInvocation invocation, IProposalContext context, CancellationToken token)
    {
        var scriptId = invocation.ScriptId.Trim();
        if (!scripts.TryGetValue(scriptId, out var script))
        {
            throw new LuaScriptException(LuaScriptErrorKind.UnknownScript, scriptId, invocation.HookName, $"Script '{scriptId}' is not loaded.");
        }

        var frame = new ActiveInvocation(script.Id, invocation.HookName);
        active.Add(frame);
        try
        {
            var bindings = new LuaBattleBindings(invocation, context, () => ThrowIfAborted(token), Abort);
            var environment = sandbox.CreateEnvironment(bindings);
            var module = sandbox.RunChunk(script.Prototype, environment, token);
            if (module is not { } hooks)
            {
                throw new LuaScriptException(
                    LuaScriptErrorKind.InvalidModule,
                    script.Id,
                    invocation.HookName,
                    $"Script '{script.Id}' must return a table of hook functions.");
            }

            var hook = FindHook(script.Id, hooks, invocation.HookName);
            sandbox.Call(hook, [bindings.CreateContextTable()], token);
        }
        finally
        {
            active.RemoveAt(active.Count - 1);
        }
    }

    private static LuaFunction FindHook(string scriptId, LuaTable hooks, string hookName)
    {
        if (hooks[hookName].TryRead<LuaFunction>(out var exact))
        {
            return exact;
        }

        LuaFunction? match = null;
        foreach (var (key, value) in hooks)
        {
            if (key.TryRead<string>(out var name) &&
                string.Equals(name, hookName, StringComparison.OrdinalIgnoreCase) &&
                value.TryRead<LuaFunction>(out var candidate))
            {
                if (match is not null)
                {
                    throw new LuaScriptException(
                        LuaScriptErrorKind.UnknownHook,
                        scriptId,
                        hookName,
                        $"Script '{scriptId}' exposes several hooks matching '{hookName}' case-insensitively.");
                }

                match = candidate;
            }
        }

        return match ?? throw new LuaScriptException(
            LuaScriptErrorKind.UnknownHook,
            scriptId,
            hookName,
            $"Script '{scriptId}' does not expose hook '{hookName}'.");
    }

    private LuaScriptException Classify(CustomEffectInvocation invocation, Exception ex)
    {
        var scriptId = invocation.ScriptId.Trim();
        return ex switch
        {
            LuaScriptException scriptException => scriptException,
            _ => new LuaScriptException(
                LuaScriptErrorKind.Runtime,
                scriptId,
                invocation.HookName,
                $"Script '{scriptId}' hook '{invocation.HookName}' failed: {ex.Message}",
                ex),
        };
    }

    private void ThrowIfAborted(CancellationToken token)
    {
        if (token.IsCancellationRequested)
        {
            throw new OperationCanceledException("Script execution was aborted.", abortFailure, token);
        }
    }

    private ValueTask<int> OnInstructionCheck(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
    {
        Charge(InstructionCheckInterval);
        return new ValueTask<int>(context.Return());
    }

    // Host library work (string building and scanning) is charged against the same budget and aborts immediately.
    private void ChargeHostWork(long units)
    {
        if (Charge(units))
        {
            throw new OperationCanceledException("Script execution was aborted.", abortFailure, abortSource!.Token);
        }
    }

    // Created string characters are charged before the string is built (or right after, for library results already
    // capped by MaxStringLength) and abort the whole chain like an exhausted instruction budget.
    private void ChargeMemory(long characters)
    {
        if (active.Count == 0 || abortSource is not { } source)
        {
            return;
        }

        allocated = characters > long.MaxValue - allocated ? long.MaxValue : allocated + characters;
        if (allocated > options.MemoryBudget && abortFailure is null)
        {
            var frame = active[^1];
            abortFailure = new LuaScriptException(
                LuaScriptErrorKind.MemoryBudgetExceeded,
                frame.ScriptId,
                frame.HookName,
                $"Script '{frame.ScriptId}' hook '{frame.HookName}' exhausted the memory budget of {options.MemoryBudget} string characters shared by its script call chain.");
            source.Cancel();
        }

        if (source.IsCancellationRequested)
        {
            throw new OperationCanceledException("Script execution was aborted.", abortFailure, source.Token);
        }
    }

    /// <summary>
    /// Charges <paramref name="units"/> instructions to the budget shared by the current outermost invocation and every
    /// hook it triggers; returns <see langword="true"/> when the chain has been aborted.
    /// </summary>
    private bool Charge(long units)
    {
        if (active.Count == 0 || abortSource is not { } source)
        {
            return false;
        }

        consumed = units > long.MaxValue - consumed ? long.MaxValue : consumed + units;
        if (consumed > options.InstructionBudget && abortFailure is null)
        {
            var frame = active[^1];
            abortFailure = new LuaScriptException(
                LuaScriptErrorKind.InstructionBudgetExceeded,
                frame.ScriptId,
                frame.HookName,
                $"Script '{frame.ScriptId}' hook '{frame.HookName}' exhausted the budget of {options.InstructionBudget} instructions shared by its script call chain.");
            source.Cancel();
        }

        return source.IsCancellationRequested;
    }

    private sealed record CompiledScript(string Id, Prototype Prototype);

    private sealed record ActiveInvocation(string ScriptId, string HookName);
}
