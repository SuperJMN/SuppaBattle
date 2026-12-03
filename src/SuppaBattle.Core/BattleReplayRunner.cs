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
    /// pack script hooks reproduce their recorded event log. Pass a freshly created runtime for each replay.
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
        var result = new BattleEngine(ruleset, new SeededRandomSource(manifest.Seed), proposalInterceptor: null, customEffectRuntime)
            .ExecuteRound(initialState, manifest.Choices.ToArray());
        var eventLogHash = BattleReplayManifest.ComputeEventLogHash(result.Messages);
        var mismatches = new List<BattleReplayMismatch>();

        AddMismatch(mismatches, BattleReplayMismatchKind.EngineVersion, manifest.EngineVersion, actualEngineVersion);
        AddMismatch(mismatches, BattleReplayMismatchKind.RulesetVersion, manifest.RulesetVersion, rulesetVersion);
        AddMismatch(mismatches, BattleReplayMismatchKind.ContentHash, manifest.ContentHash, contentHash);
        AddMismatch(mismatches, BattleReplayMismatchKind.EventLogHash, manifest.EventLogHash, eventLogHash);

        return new BattleReplayRunResult(
            result,
            actualEngineVersion,
            rulesetVersion,
            contentHash,
            eventLogHash,
            mismatches.ToArray());
    }

    private static void AddMismatch(
        ICollection<BattleReplayMismatch> mismatches,
        BattleReplayMismatchKind kind,
        string expected,
        string actual)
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
    public bool MatchesManifest => Mismatches.Count == 0;
}

public sealed record BattleReplayMismatch(
    BattleReplayMismatchKind Kind,
    string Expected,
    string Actual);

public enum BattleReplayMismatchKind
{
    EngineVersion,
    RulesetVersion,
    ContentHash,
    EventLogHash,
}
