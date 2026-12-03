namespace SuppaBattle.Core;

/// <summary>
/// Optional adapter that executes pack-authored script hooks bound through <see cref="AtomKind.InvokeScript"/> atoms
/// (on techniques, traits and tokens) or <see cref="RulesetDefinition.ScriptHooks"/>.
/// </summary>
/// <remarks>
/// <para>
/// The engine calls <see cref="Invoke"/> exactly when the bound atom resolves: after its phase was selected, its
/// eligibility flags, trait suppression, token bypass, <c>guard</c> and <c>chancePercent</c> passed, and in the
/// <see cref="EffectExecutionStage"/> requested by the atom. A <see cref="BattleEngine"/> refuses to run a ruleset whose
/// <see cref="RulesetDefinition.RequiresCustomEffectRuntime"/> is set without a runtime; hosts that want to skip scripts
/// on purpose pass <see cref="NoOpCustomEffectRuntime.Instance"/>, under which hooks emit no events and draw no random
/// numbers.
/// </para>
/// <para>
/// Implementations must be deterministic for replay parity: read state only through <paramref name="context"/>, mutate
/// it only through the proposal views and <see cref="IProposalContext.Operations"/>, and draw randomness only through
/// <see cref="IBattleOperations.RollRandom"/>. Exceptions thrown by the runtime propagate to the caller of the engine.
/// </para>
/// </remarks>
public interface ICustomEffectRuntime
{
    /// <summary>
    /// Runs the hook described by <paramref name="invocation"/>. The supplied <paramref name="context"/> (including
    /// <see cref="IProposalContext.Operations"/>) is valid only for the duration of the call.
    /// </summary>
    void Invoke(CustomEffectInvocation invocation, IProposalContext context);

    /// <summary>
    /// Opaque replay identity of this runtime: its implementation and version plus every option that can change hook
    /// behaviour (script sources are covered by the pack <c>ContentHash</c> instead). <see cref="BattleReplayManifest.Capture"/>
    /// records it and <see cref="BattleReplayRunner"/> compares it ordinally, reporting
    /// <see cref="BattleReplayMismatchKind.CustomEffectRuntime"/> drift. Defaults to <see langword="null"/> (unidentified).
    /// </summary>
    string? Identity => null;
}

/// <summary>
/// Runtime that deliberately skips every script hook: <see cref="Invoke"/> does nothing, so hooks emit no events and
/// draw no random numbers. Use it where a host knowingly plays a script-bound ruleset without its scripts (for example
/// a replay check that expects event-log drift); everywhere else pass the real runtime.
/// </summary>
public sealed class NoOpCustomEffectRuntime : ICustomEffectRuntime
{
    private NoOpCustomEffectRuntime()
    {
    }

    /// <summary>Shared stateless instance.</summary>
    public static NoOpCustomEffectRuntime Instance { get; } = new();

    /// <summary>Always <c>no-op</c>, so replaying a scripted manifest without its scripts reports runtime drift.</summary>
    public string Identity => "no-op";

    /// <inheritdoc />
    public void Invoke(CustomEffectInvocation invocation, IProposalContext context)
    {
    }
}

/// <summary>
/// Identifies the script hook being run. Phase, participants, the source entity and the active proposal are exposed
/// by the accompanying <see cref="IProposalContext"/>.
/// </summary>
/// <param name="ScriptId">Pack script identifier as authored on the atom (match it case-insensitively).</param>
/// <param name="HookName">Hook (entry point) name inside the script.</param>
/// <param name="Stage">Execution stage in which the hook resolved.</param>
public sealed record CustomEffectInvocation(string ScriptId, string HookName, EffectExecutionStage Stage);

/// <summary>
/// Ruleset-wide script hook with no source owner. Ruleset hooks are keyed by <see cref="Id"/> (case-insensitive) and
/// always resolve in canonical id order after field tokens every time an on-field effect phase resolves, plus
/// <see cref="EffectPhase.OnTokenExpired"/>. Like field tokens, an <see cref="EffectPhase.EndRound"/> hook therefore runs
/// once per active living combatant's end-of-round pass (<see cref="IProposalContext.UserId"/> identifies the pass).
/// They are not collected in the off-field <see cref="EffectPhase.EndRound"/> pass, which only runs combatant-owned
/// opt-in effects.
/// </summary>
public sealed record RulesetScriptHook
{
    public RulesetScriptHook(string id, EffectAtom atom)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Ruleset script hook id cannot be blank.", nameof(id));
        }

        ArgumentNullException.ThrowIfNull(atom);
        if (atom.Kind != AtomKind.InvokeScript)
        {
            throw new ArgumentException(
                $"Ruleset script hook '{id}' must use an '{nameof(AtomKind.InvokeScript)}' atom, not '{atom.Kind}'.",
                nameof(atom));
        }

        if (atom.TriggerWhileBenched || atom.TriggerWhileDefeated)
        {
            throw new ArgumentException(
                $"Ruleset script hook '{id}' has no source owner and cannot set trigger-while-benched or trigger-while-defeated.",
                nameof(atom));
        }

        Id = id.Trim();
        Atom = atom;
    }

    public string Id { get; }

    public EffectAtom Atom { get; }
}
