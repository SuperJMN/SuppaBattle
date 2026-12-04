namespace SuppaBattle.Core;

public static class BattleReplayRunner
{
    public static BattleReplayRunResult Run(
        RulesetDefinition ruleset,
        BattleState initialState,
        BattleReplayManifest manifest,
        string rulesetVersion,
        string contentHash,
        string? engineVersion = null)
    {
        return Run(ruleset, initialState, manifest, rulesetVersion, contentHash, engineVersion, customEffectRuntime: null);
    }

    /// <summary>
    /// Replays <paramref name="manifest"/> with an optional <paramref name="customEffectRuntime"/> so battles that use
    /// pack script hooks reproduce their recorded event log. Pass a freshly created runtime for each replay. The
    /// runtime's <see cref="ICustomEffectRuntime.Identity"/> (or <see langword="null"/> without a runtime) is compared with
    /// <see cref="BattleReplayManifest.CustomEffectRuntimeIdentity"/> and reported as
    /// <see cref="BattleReplayMismatchKind.CustomEffectRuntime"/> drift.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="customEffectRuntime"/> is <see langword="null"/> and
    /// <see cref="RulesetDefinition.RequiresCustomEffectRuntime"/> is <see langword="true"/> (this also applies to the
    /// overload without a runtime). Pass <see cref="NoOpCustomEffectRuntime.Instance"/> to replay without scripts on purpose.
    /// </exception>
    public static BattleReplayRunResult Run(
        RulesetDefinition ruleset,
        BattleState initialState,
        BattleReplayManifest manifest,
        string rulesetVersion,
        string contentHash,
        string? engineVersion,
        ICustomEffectRuntime? customEffectRuntime)
    {
        ArgumentNullException.ThrowIfNull(ruleset);
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(rulesetVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);

        var actualEngineVersion = string.IsNullOrWhiteSpace(engineVersion)
            ? BattleReplayManifest.ResolveEngineVersion()
            : engineVersion;
        var engine = new BattleEngine(ruleset, new SeededRandomSource(manifest.Seed), proposalInterceptor: null, customEffectRuntime);
        var result = manifest.StepKind switch
        {
            BattleReplayStepKind.Round => engine.ExecuteRound(initialState, manifest.Choices.ToArray()),
            BattleReplayStepKind.Replacement => ReplayReplacement(engine, initialState, manifest.Choices),
            _ => throw new InvalidOperationException($"Replay step kind '{manifest.StepKind}' is not supported."),
        };
        var eventLogHash = BattleReplayManifest.ComputeEventLogHash(result.Messages);
        var runtimeIdentity = customEffectRuntime?.Identity;
        var mismatches = new List<BattleReplayMismatch>();

        AddMismatch(mismatches, BattleReplayMismatchKind.EngineVersion, manifest.EngineVersion, actualEngineVersion);
        AddMismatch(mismatches, BattleReplayMismatchKind.RulesetVersion, manifest.RulesetVersion, rulesetVersion);
        AddMismatch(mismatches, BattleReplayMismatchKind.ContentHash, manifest.ContentHash, contentHash);
        AddMismatch(mismatches, BattleReplayMismatchKind.CustomEffectRuntime, manifest.CustomEffectRuntimeIdentity, runtimeIdentity);
        AddMismatch(mismatches, BattleReplayMismatchKind.EventLogHash, manifest.EventLogHash, eventLogHash);

        return new BattleReplayRunResult(
            result,
            actualEngineVersion,
            rulesetVersion,
            contentHash,
            eventLogHash,
            mismatches.ToArray())
        {
            CustomEffectRuntimeIdentity = runtimeIdentity,
        };
    }

    private static TurnResult ReplayReplacement(BattleEngine engine, BattleState initialState, IReadOnlyList<TurnChoice> choices)
    {
        if (choices is not [{ Kind: TurnChoiceKind.Switch } choice]
            || string.IsNullOrWhiteSpace(choice.UserId)
            || string.IsNullOrWhiteSpace(choice.IncomingCombatantId))
        {
            throw new InvalidOperationException("A replacement replay manifest must record exactly one switch choice with an incoming combatant.");
        }

        var outgoing = initialState.Combatants.FirstOrDefault(x => string.Equals(x.Id, choice.UserId, StringComparison.OrdinalIgnoreCase))
                       ?? throw new InvalidOperationException($"Replacement outgoing combatant '{choice.UserId}' is not in the battle.");
        if (!initialState.IsActiveCombatant(outgoing.Id))
        {
            throw new InvalidOperationException($"Replacement outgoing combatant '{outgoing.Id}' is not the active combatant of side '{outgoing.SideId}'.");
        }

        return engine.ReplaceDefeatedActiveCombatant(initialState, outgoing.SideId, choice.IncomingCombatantId);
    }

    private static void AddMismatch(
        ICollection<BattleReplayMismatch> mismatches,
        BattleReplayMismatchKind kind,
        string? expected,
        string? actual)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            mismatches.Add(new BattleReplayMismatch(kind, expected, actual));
        }
    }
}

public sealed record BattleReplayRunResult(
    TurnResult Result,
    string EngineVersion,
    string RulesetVersion,
    string ContentHash,
    string EventLogHash,
    IReadOnlyList<BattleReplayMismatch> Mismatches)
{
    /// <summary>Identity of the runtime used by the replay, or <see langword="null"/> when none was passed.</summary>
    public string? CustomEffectRuntimeIdentity { get; init; }

    public bool MatchesManifest => Mismatches.Count == 0;
}

/// <summary>
/// One replay drift. <see cref="Expected"/> and <see cref="Actual"/> are <see langword="null"/> only for
/// <see cref="BattleReplayMismatchKind.CustomEffectRuntime"/>, when that side has no runtime identity.
/// </summary>
public sealed record BattleReplayMismatch(
    BattleReplayMismatchKind Kind,
    string? Expected,
    string? Actual);

public enum BattleReplayMismatchKind
{
    EngineVersion,
    RulesetVersion,
    ContentHash,
    EventLogHash,

    /// <summary>The custom-effect runtime identity differs (see <see cref="ICustomEffectRuntime.Identity"/>).</summary>
    CustomEffectRuntime,
}
