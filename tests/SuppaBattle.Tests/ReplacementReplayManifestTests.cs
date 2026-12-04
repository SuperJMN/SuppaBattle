using SuppaBattle.Core;

namespace SuppaBattle.Tests;

/// <summary>
/// Replacements of a defeated active combatant are captured as <see cref="BattleReplayStepKind.Replacement"/> manifests
/// and replayed by <see cref="BattleReplayRunner"/> with the same seed, runtime identity and drift checks as rounds.
/// </summary>
public sealed class ReplacementReplayManifestTests
{
    // With a 50% entry chance, seed 1 applies the "jolt" token on switch-in and seed 2 does not.
    private const int JoltingSeed = 1;
    private const int CalmSeed = 2;

    [Fact]
    public void Capture_replacement_records_a_replacement_step_with_the_switch_choice_and_the_event_log_hash()
    {
        var rules = CreateRules();
        var result = Replace(rules, JoltingSeed);

        var manifest = BattleReplayManifest.CaptureReplacement(
            "rules-v1",
            "content-sha",
            JoltingSeed,
            "alpha",
            "gamma",
            result,
            "engine-v1",
            NoOpCustomEffectRuntime.Instance);

        Assert.Equal(
            (BattleReplayStepKind.Replacement, "engine-v1", "rules-v1", "content-sha", JoltingSeed, "no-op"),
            (manifest.StepKind, manifest.EngineVersion, manifest.RulesetVersion, manifest.ContentHash, manifest.Seed, manifest.CustomEffectRuntimeIdentity));
        Assert.Equal([TurnChoice.Switch("alpha", "gamma")], manifest.Choices);
        Assert.Equal(BattleReplayManifest.ComputeEventLogHash(result.Messages), manifest.EventLogHash);
    }

    [Fact]
    public void Round_manifests_default_to_the_round_step_kind()
    {
        var manifest = new BattleReplayManifest("engine-v1", "rules-v1", "content-sha", 1, [], "hash");

        Assert.Equal(BattleReplayStepKind.Round, manifest.StepKind);
    }

    [Fact]
    public void Captured_round_manifests_keep_the_round_step_kind()
    {
        var rules = CreateRules();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);
        TurnChoice[] choices = [TurnChoice.UseTechnique("alpha", "jab", "beta"), TurnChoice.UseTechnique("beta", "jab", "alpha")];
        var result = new BattleEngine(rules, new SeededRandomSource(5)).ExecuteRound(state, choices);

        var manifest = BattleReplayManifest.Capture("rules-v1", "content-sha", 5, choices, result, "engine-v1");

        Assert.Equal(BattleReplayStepKind.Round, manifest.StepKind);
    }

    [Fact]
    public void Replacement_manifest_replays_the_seeded_entry_effect_without_drift()
    {
        var rules = CreateRules();
        var captured = Replace(rules, JoltingSeed);
        var manifest = BattleReplayManifest.CaptureReplacement("rules-v1", "content-sha", JoltingSeed, "alpha", "gamma", captured, "engine-v1");

        var replay = BattleReplayRunner.Run(rules, CreateStateWithDefeatedActive(), manifest, "rules-v1", "content-sha", "engine-v1");

        Assert.True(captured.State.GetCombatant("beta").HasToken("jolt"));
        Assert.Empty(replay.Mismatches);
        Assert.Equal("gamma", replay.Result.State.GetSide("left").ActiveCombatantId);
        Assert.True(replay.Result.State.GetCombatant("beta").HasToken("jolt"));
    }

    [Fact]
    public void Replacement_manifest_ids_match_combatants_ignoring_case()
    {
        var rules = CreateRules();
        var captured = Replace(rules, JoltingSeed);
        var manifest = BattleReplayManifest.CaptureReplacement("rules-v1", "content-sha", JoltingSeed, "ALPHA", "Gamma", captured, "engine-v1");

        var replay = BattleReplayRunner.Run(rules, CreateStateWithDefeatedActive(), manifest, "rules-v1", "content-sha", "engine-v1");

        Assert.Empty(replay.Mismatches);
        Assert.Equal("gamma", replay.Result.State.GetSide("left").ActiveCombatantId);
    }

    [Fact]
    public void Replacement_manifest_outgoing_id_is_trimmed_like_other_optional_combatant_lookups()
    {
        var rules = CreateRules();
        var captured = Replace(rules, JoltingSeed);
        var manifest = BattleReplayManifest.CaptureReplacement("rules-v1", "content-sha", JoltingSeed, "  Alpha ", "gamma", captured, "engine-v1");

        var replay = BattleReplayRunner.Run(rules, CreateStateWithDefeatedActive(), manifest, "rules-v1", "content-sha", "engine-v1");

        Assert.Empty(replay.Mismatches);
        Assert.Equal("gamma", replay.Result.State.GetSide("left").ActiveCombatantId);
    }

    [Fact]
    public void Replacement_manifest_replayed_from_another_seed_reports_event_log_drift()
    {
        var rules = CreateRules();
        var captured = Replace(rules, JoltingSeed);
        var manifest = BattleReplayManifest.CaptureReplacement("rules-v1", "content-sha", JoltingSeed, "alpha", "gamma", captured, "engine-v1");

        var replay = BattleReplayRunner.Run(rules, CreateStateWithDefeatedActive(), manifest with { Seed = CalmSeed }, "rules-v1", "content-sha", "engine-v1");

        Assert.True(captured.State.GetCombatant("beta").HasToken("jolt"));
        Assert.False(replay.Result.State.GetCombatant("beta").HasToken("jolt"));
        Assert.Equal([BattleReplayMismatchKind.EventLogHash], replay.Mismatches.Select(x => x.Kind).ToArray());
    }

    [Fact]
    public void Replacement_manifest_replayed_without_the_recorded_runtime_reports_runtime_drift()
    {
        var rules = CreateRules();
        var captured = Replace(rules, JoltingSeed);
        var manifest = BattleReplayManifest.CaptureReplacement(
            "rules-v1",
            "content-sha",
            JoltingSeed,
            "alpha",
            "gamma",
            captured,
            "engine-v1",
            NoOpCustomEffectRuntime.Instance);

        var replay = BattleReplayRunner.Run(rules, CreateStateWithDefeatedActive(), manifest, "rules-v1", "content-sha", "engine-v1");

        Assert.Equal(
            [new BattleReplayMismatch(BattleReplayMismatchKind.CustomEffectRuntime, "no-op", null)],
            replay.Mismatches);
    }

    public static TheoryData<TurnChoice[]> MalformedReplacementChoices => new()
    {
        Array.Empty<TurnChoice>(),
        new[] { TurnChoice.Switch("alpha", "gamma"), TurnChoice.Switch("alpha", "gamma") },
        new[] { TurnChoice.UseTechnique("alpha", "jab", "beta") },
        new[] { new TurnChoice(TurnChoiceKind.Switch, "alpha") },
        new[] { TurnChoice.Switch("alpha", " ") },
        new[] { TurnChoice.Switch("unknown", "gamma") },
        new[] { TurnChoice.Switch("gamma", "delta") },
    };

    [Theory]
    [MemberData(nameof(MalformedReplacementChoices))]
    public void Malformed_replacement_manifest_is_rejected(TurnChoice[] choices)
    {
        var rules = CreateRules();
        var manifest = new BattleReplayManifest("engine-v1", "rules-v1", "content-sha", JoltingSeed, choices, "hash")
        {
            StepKind = BattleReplayStepKind.Replacement,
        };

        Assert.Throws<InvalidOperationException>(() =>
            BattleReplayRunner.Run(rules, CreateStateWithDefeatedActive(), manifest, "rules-v1", "content-sha", "engine-v1"));
    }

    [Fact]
    public void Manifest_with_an_undefined_step_kind_is_rejected()
    {
        var rules = CreateRules();
        var manifest = new BattleReplayManifest("engine-v1", "rules-v1", "content-sha", JoltingSeed, [TurnChoice.Switch("alpha", "gamma")], "hash")
        {
            StepKind = (BattleReplayStepKind)7,
        };

        Assert.Throws<InvalidOperationException>(() =>
            BattleReplayRunner.Run(rules, CreateStateWithDefeatedActive(), manifest, "rules-v1", "content-sha", "engine-v1"));
    }

    [Fact]
    public void Appending_the_step_kind_keeps_round_as_the_default_ordinal()
    {
        Assert.Equal((0, 1), ((int)BattleReplayStepKind.Round, (int)BattleReplayStepKind.Replacement));
    }

    private static TurnResult Replace(RulesetDefinition rules, int seed)
    {
        return new BattleEngine(rules, new SeededRandomSource(seed))
            .ReplaceDefeatedActiveCombatant(CreateStateWithDefeatedActive(), "left", "gamma");
    }

    private static RulesetDefinition CreateRules()
    {
        return TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("jolt", TokenScope.Combatant))
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("unsteady-entry", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.SwitchIn, ActorSelector.OpponentActive, "jolt")
                        .WithChance(FormulaExpression.Constant(50)),
                ],
            })
            .Build();
    }

    private static BattleState CreateStateWithDefeatedActive()
    {
        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]);
        alpha.Defeat();
        return BattleState.Create(
            [
                alpha,
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "unsteady-entry" }),
                TestCombatant.Create("delta", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);
    }
}
