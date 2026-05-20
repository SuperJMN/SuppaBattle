using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class BattleReplayManifestTests
{
    private const string StableFixtureEventLogHash = "f32aa90b24ac3bd6ecd2de9472cc3a33fadc2289d2de0f3b745fcec16e8059ea";

    [Fact]
    public void Capture_RecordsReplayInputsAndDeterministicEventLogHash()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = CreateStableFixtureState();
        var choices = CreateStableFixtureChoices();

        var result = new BattleEngine(rules, new SeededRandomSource(1234)).ExecuteRound(state, choices);
        var manifest = BattleReplayManifest.Capture(
            rulesetVersion: "rules-v1",
            contentHash: "content-sha",
            seed: 1234,
            choices: choices,
            result: result,
            engineVersion: "engine-v1");

        Assert.Equal("engine-v1", manifest.EngineVersion);
        Assert.Equal("rules-v1", manifest.RulesetVersion);
        Assert.Equal("content-sha", manifest.ContentHash);
        Assert.Equal(1234, manifest.Seed);
        Assert.Equal(choices, manifest.Choices);
        Assert.Equal(BattleReplayManifest.ComputeEventLogHash(result.Messages), manifest.EventLogHash);

        var sameManifest = BattleReplayManifest.Capture("rules-v1", "content-sha", 1234, choices, result, "engine-v1");
        Assert.Equal(manifest.EventLogHash, sameManifest.EventLogHash);

        var changedEvents = result.Messages
            .Append(new BattleEvent(BattleEventKind.ActionFailed, "alpha", DetailId: "changed"))
            .ToArray();
        Assert.NotEqual(manifest.EventLogHash, BattleReplayManifest.ComputeEventLogHash(changedEvents));
    }

    [Fact]
    public void ReplayRunner_ReplaysManifestAndReportsNoMismatchesWhenEventLogIsStable()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = CreateStableFixtureState();
        var manifest = CreateStableFixtureManifest();

        var replay = BattleReplayRunner.Run(rules, state, manifest, "rules-v1", "content-sha", "engine-v1");

        Assert.True(replay.MatchesManifest);
        Assert.Empty(replay.Mismatches);
        Assert.Equal(manifest.EventLogHash, replay.EventLogHash);
        Assert.Equal(StableFixtureEventLogHash, replay.EventLogHash);
    }

    [Fact]
    public void ReplayRunner_ReportsMetadataAndEventLogMismatches()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = CreateStableFixtureState();
        var manifest = CreateStableFixtureManifest() with { EventLogHash = "stale-hash" };

        var replay = BattleReplayRunner.Run(rules, state, manifest, "rules-v2", "content-v2", "engine-v2");

        Assert.False(replay.MatchesManifest);
        Assert.Contains(replay.Mismatches, x =>
            x.Kind == BattleReplayMismatchKind.EngineVersion &&
            x.Expected == "engine-v1" &&
            x.Actual == "engine-v2");
        Assert.Contains(replay.Mismatches, x =>
            x.Kind == BattleReplayMismatchKind.RulesetVersion &&
            x.Expected == "rules-v1" &&
            x.Actual == "rules-v2");
        Assert.Contains(replay.Mismatches, x =>
            x.Kind == BattleReplayMismatchKind.ContentHash &&
            x.Expected == "content-sha" &&
            x.Actual == "content-v2");
        Assert.Contains(replay.Mismatches, x =>
            x.Kind == BattleReplayMismatchKind.EventLogHash &&
            x.Expected == "stale-hash" &&
            x.Actual == replay.EventLogHash);
    }

    private static BattleState CreateStableFixtureState()
    {
        return BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);
    }

    private static TurnChoice[] CreateStableFixtureChoices()
    {
        return
        [
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"),
        ];
    }

    private static BattleReplayManifest CreateStableFixtureManifest()
    {
        return new BattleReplayManifest(
            "engine-v1",
            "rules-v1",
            "content-sha",
            1234,
            CreateStableFixtureChoices(),
            StableFixtureEventLogHash);
    }
}
