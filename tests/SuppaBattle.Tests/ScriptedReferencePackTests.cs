using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Scripting;

namespace SuppaBattle.Tests;

/// <summary>
/// End-to-end coverage of the public <c>aether-scripted</c> reference pack: Lua hooks for a decoy with its own health
/// pool, reflection of utility techniques, and full form copy, composed over <c>aether-circuit</c>.
/// </summary>
public sealed class ScriptedReferencePackTests
{
    private static readonly Lazy<ContentPackDefinition> BasePack = new(() =>
        ContentPackLoader.LoadDirectory(Path.Combine(FindRepositoryRoot(), "packs", "aether-circuit")));

    private static readonly Lazy<ContentPackDefinition> ReferencePack = new(() =>
        ContentPackLoader.LoadDirectory(Path.Combine(FindRepositoryRoot(), "packs", "aether-scripted")));

    private static readonly Lazy<ContentPackDefinition> Pack = new(() =>
        ContentPackComposer.ComposeStrict("aether-reference", BasePack.Value, ReferencePack.Value));

    private static RulesetDefinition Rules => Pack.Value.Ruleset;

    private static BattleState Duel(string leftArchetype, string rightArchetype) => BattleState.Create(
        [Rules.CreateCombatant("left", "left", leftArchetype), Rules.CreateCombatant("right", "right", rightArchetype)],
        ["left", "right"]);

    private static TurnResult Round(BattleState state, string leftTechnique, string rightTechnique, int seed = 1) =>
        new BattleEngine(Rules, new SeededRandomSource(seed), proposalInterceptor: null, LuaScriptRuntime.FromPack(Pack.Value))
            .ExecuteRound(
                state,
                TurnChoice.UseTechnique("left", leftTechnique, "right"),
                TurnChoice.UseTechnique("right", rightTechnique, "left"));

    private static PropertyValue? DecoyPool(TurnResult result) =>
        result.State.GetCombatant("left").GetToken("decoy")?.Properties.GetValueOrDefault("hp");

    [Fact]
    public void Reference_pack_composes_strictly_over_the_base_pack_without_validation_issues()
    {
        var composed = ContentPackComposer.ComposeStrict("aether-reference", BasePack.Value, ReferencePack.Value);

        Assert.Empty(ContentPackValidator.ValidateStrict(composed).Issues);
        Assert.Equal(["decoy", "mimic", "mirror"], composed.Scripts.Select(x => x.Id));
    }

    [Fact]
    public void Decoy_split_pays_a_quarter_of_max_health_into_the_decoy_pool()
    {
        var result = Round(Duel("shade-weaver", "bulwark-seed"), "decoy-split", "focus-breath");

        Assert.Equal(75, result.State.GetCombatant("left").CurrentHealth);
        Assert.Equal(PropertyValue.FromNumber(25), DecoyPool(result));
    }

    [Fact]
    public void Decoy_absorbs_an_opposing_hit_and_spends_its_pool()
    {
        var first = Round(Duel("shade-weaver", "bulwark-seed"), "decoy-split", "focus-breath");

        var second = Round(first.State, "hex-mark", "thorn-jab");

        Assert.Equal(75, second.State.GetCombatant("left").CurrentHealth);
        Assert.Equal(PropertyValue.FromNumber(1), DecoyPool(second));
        Assert.Contains(new BattleEvent(BattleEventKind.TechniqueHadNoEffect, "right", "left", "thorn-jab"), second.Messages);
    }

    [Fact]
    public void Decoy_breaks_mid_sequence_and_the_remaining_hits_reach_the_holder()
    {
        var first = Round(Duel("shade-weaver", "spark-imp"), "decoy-split", "focus-breath");

        var second = Round(first.State, "thorn-jab", "triple-spark");

        Assert.False(second.State.GetCombatant("left").HasToken("decoy"));
        Assert.Equal(51, second.State.GetCombatant("left").CurrentHealth);
        Assert.Equal(
            [
                new BattleEvent(BattleEventKind.TechniqueHadNoEffect, "right", "left", "triple-spark"),
                new BattleEvent(BattleEventKind.TokenCleared, "left", SourceId: "decoy.broken", DetailId: "decoy"),
                new BattleEvent(BattleEventKind.TechniqueHadNoEffect, "right", "left", "triple-spark"),
                new BattleEvent(BattleEventKind.DamageApplied, "left", SourceId: "triple-spark", Value: 24),
            ],
            second.Messages.Skip(1).Take(4));
    }

    [Fact]
    public void Decoy_blocks_tokens_applied_by_an_opponent()
    {
        var first = Round(Duel("shade-weaver", "prism-warden"), "decoy-split", "focus-breath");

        var second = Round(first.State, "thorn-jab", "hex-mark");

        Assert.False(second.State.GetCombatant("left").HasToken("hexed"));
        Assert.Contains(new BattleEvent(BattleEventKind.TokenApplicationBlocked, "left", SourceId: "hex-mark", DetailId: "hexed"), second.Messages);
    }

    private sealed class AfterHitReaction(Action<IProposalContext> reaction) : IProposalInterceptor
    {
        public void Intercept(IProposalContext context, EffectExecutionStage stage)
        {
            if (context.Phase == EffectPhase.AfterHit && stage == EffectExecutionStage.Standard)
            {
                reaction(context);
            }
        }
    }

    [Fact]
    public void Decoy_blocks_tokens_an_opponent_reaction_applies_during_the_holder_action()
    {
        var first = Round(Duel("shade-weaver", "prism-warden"), "decoy-split", "focus-breath");
        var barbs = new AfterHitReaction(ctx =>
        {
            if (ctx.UserId == "left")
            {
                ctx.Operations.ApplyToken(BattleTarget.Combatant("left"), "hexed", sourceOwnerId: "right", sourceId: "barbs");
            }
        });

        var second = new BattleEngine(Rules, new SeededRandomSource(1), barbs, LuaScriptRuntime.FromPack(Pack.Value))
            .ExecuteRound(
                first.State,
                TurnChoice.UseTechnique("left", "thorn-jab", "right"),
                TurnChoice.UseTechnique("right", "focus-breath", "left"));

        Assert.False(second.State.GetCombatant("left").HasToken("hexed"));
        Assert.Contains(new BattleEvent(BattleEventKind.TokenApplicationBlocked, "left", SourceId: "barbs", DetailId: "hexed"), second.Messages);
    }

    // Tokens whose effects apply "hexed": a combatant token that targets its holder at end of round (the applied token
    // records the holder as its source owner) and a field token that targets the target of every action (the applied token
    // records whoever planted the field token). The decoy must attribute both to whoever planted the carrier token.
    private static readonly Lazy<ContentPackDefinition> PlantedTokensPack = new(() => ContentPackComposer.ComposeStrict(
        "aether-reference-planted",
        BasePack.Value,
        ReferencePack.Value,
        ContentPackLoader.LoadJson("""
            {
              "id": "planted-tokens",
              "schemaVersion": 1,
              "version": "1.0.0",
              "dependencies": [ { "id": "aether-scripted" } ],
              "ruleset": {
                "tokens": [
                  {
                    "id": "planted-curse",
                    "scope": "combatant",
                    "effects": [ { "phase": "endRound", "kind": "applyToken", "target": "user", "tokenId": "hexed" } ]
                  },
                  {
                    "id": "planted-terrain",
                    "scope": "field",
                    "effects": [ { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "hexed" } ]
                  }
                ]
              }
            }
            """)));

    // Splits a decoy on "left", then plants the carrier token directly (bypassing ApplyToken, so the decoy cannot block
    // the carrier itself) and plays a round where the holder and "right" attack each other, so only "right"'s action
    // targets the holder.
    private static TurnResult RoundWithPlantedToken(Action<BattleState> plant)
    {
        var composed = PlantedTokensPack.Value;
        var state = BattleState.Create(
            [
                composed.Ruleset.CreateCombatant("left", "left", "shade-weaver"),
                composed.Ruleset.CreateCombatant("left-ally", "left", "prism-warden"),
                composed.Ruleset.CreateCombatant("right", "right", "bulwark-seed"),
            ],
            ["left", "right"]);
        var split = Engine(composed).ExecuteRound(
            state,
            TurnChoice.UseTechnique("left", "decoy-split", "right"),
            TurnChoice.UseTechnique("right", "focus-breath", "left")).State;
        plant(split);

        return Engine(composed).ExecuteRound(
            split,
            TurnChoice.UseTechnique("left", "thorn-jab", "right"),
            TurnChoice.UseTechnique("right", "thorn-jab", "left"));

        static BattleEngine Engine(ContentPackDefinition pack) =>
            new(pack.Ruleset, new SeededRandomSource(1), proposalInterceptor: null, LuaScriptRuntime.FromPack(pack));
    }

    private static TurnResult RoundWithPlantedCurse(string plantedBy) =>
        RoundWithPlantedToken(state => state.GetCombatant("left").Tokens.Add(new StateToken("planted-curse", 1, null, plantedBy)));

    private static TurnResult RoundWithPlantedTerrain(string plantedBy) =>
        RoundWithPlantedToken(state => state.FieldTokens.Add(new StateToken("planted-terrain", 1, null, plantedBy)));

    [Fact]
    public void Decoy_blocks_tokens_applied_by_the_effect_of_a_token_an_opponent_planted_on_the_holder()
    {
        var result = RoundWithPlantedCurse(plantedBy: "right");

        Assert.True(result.State.GetCombatant("left").HasToken("decoy"));
        Assert.False(result.State.GetCombatant("left").HasToken("hexed"));
        Assert.Contains(new BattleEvent(BattleEventKind.TokenApplicationBlocked, "left", SourceId: "planted-curse", DetailId: "hexed"), result.Messages);
    }

    [Fact]
    public void Decoy_lets_tokens_applied_by_the_effect_of_a_token_an_ally_planted_on_the_holder_through()
    {
        var result = RoundWithPlantedCurse(plantedBy: "left-ally");

        Assert.True(result.State.GetCombatant("left").HasToken("decoy"));
        Assert.True(result.State.GetCombatant("left").HasToken("hexed"));
    }

    [Fact]
    public void Decoy_blocks_tokens_applied_during_an_opponent_action_by_a_field_token_the_opponent_planted()
    {
        var result = RoundWithPlantedTerrain(plantedBy: "right");

        Assert.True(result.State.GetCombatant("left").HasToken("decoy"));
        Assert.False(result.State.GetCombatant("left").HasToken("hexed"));
        Assert.Contains(new BattleEvent(BattleEventKind.TokenApplicationBlocked, "left", SourceId: "planted-terrain", DetailId: "hexed"), result.Messages);
    }

    [Theory]
    [InlineData("left")]
    [InlineData("left-ally")]
    public void Decoy_lets_tokens_applied_during_an_opponent_action_by_a_field_token_its_own_side_planted_through(string plantedBy)
    {
        var result = RoundWithPlantedTerrain(plantedBy);

        Assert.True(result.State.GetCombatant("left").HasToken("decoy"));
        Assert.Equal(plantedBy, result.State.GetCombatant("left").GetToken("hexed")?.SourceOwnerId);
    }

    private static BattleState DecoyHolderWithAlly()
    {
        var state = BattleState.Create(
            [
                Rules.CreateCombatant("left", "left", "shade-weaver"),
                Rules.CreateCombatant("left-ally", "left", "prism-warden"),
                Rules.CreateCombatant("right", "right", "bulwark-seed"),
            ],
            ["left", "right"]);
        return Round(state, "decoy-split", "focus-breath").State;
    }

    private static IBattleOperations ScriptedOperations(BattleState state) =>
        new BattleEngine(Rules, new SeededRandomSource(1), proposalInterceptor: null, LuaScriptRuntime.FromPack(Pack.Value))
            .CreateOperations(state);

    [Fact]
    public void Decoy_lets_tokens_from_an_ally_through()
    {
        var state = DecoyHolderWithAlly();

        ScriptedOperations(state).ApplyToken(BattleTarget.Combatant("left"), "hexed", sourceOwnerId: "left-ally");

        Assert.True(state.GetCombatant("left").HasToken("hexed"));
    }

    [Fact]
    public void Decoy_blocks_tokens_from_an_opponent_outside_an_action()
    {
        var state = DecoyHolderWithAlly();

        ScriptedOperations(state).ApplyToken(BattleTarget.Combatant("left"), "hexed", sourceOwnerId: "right");

        Assert.False(state.GetCombatant("left").HasToken("hexed"));
    }

    [Fact]
    public void Decoy_split_fails_while_a_decoy_already_stands()
    {
        var first = Round(Duel("shade-weaver", "bulwark-seed"), "decoy-split", "focus-breath");

        var second = Round(first.State, "decoy-split", "focus-breath");

        Assert.Equal(75, second.State.GetCombatant("left").CurrentHealth);
        Assert.Contains(new BattleEvent(BattleEventKind.ActionFailed, "left", "left", "decoy-split", "decoy.already-active"), second.Messages);
    }

    [Fact]
    public void Decoy_split_fails_when_the_user_cannot_pay_and_survive()
    {
        var state = Duel("shade-weaver", "bulwark-seed");
        state.GetCombatant("left").ApplyDamage(75);

        var result = Round(state, "decoy-split", "focus-breath");

        Assert.Equal(25, result.State.GetCombatant("left").CurrentHealth);
        Assert.False(result.State.GetCombatant("left").HasToken("decoy"));
        Assert.Contains(new BattleEvent(BattleEventKind.ActionFailed, "left", "left", "decoy-split", "decoy.too-weak"), result.Messages);
    }

    [Fact]
    public void Mirror_veil_reflects_a_reflectable_technique_onto_its_user()
    {
        var result = Round(Duel("shade-weaver", "prism-warden"), "hex-mark", "mirror-veil");

        Assert.True(result.State.GetCombatant("left").HasToken("hexed"));
        Assert.False(result.State.GetCombatant("right").HasToken("hexed"));
        Assert.Contains(new BattleEvent(BattleEventKind.ActionRedirected, "left", "left", "hex-mark", "mirror-veil.reflect"), result.Messages);
    }

    [Fact]
    public void Reflected_token_ticks_on_its_user_at_end_of_round()
    {
        var result = Round(Duel("shade-weaver", "prism-warden"), "hex-mark", "mirror-veil");

        Assert.Equal(88, result.State.GetCombatant("left").CurrentHealth);
        Assert.Equal(110, result.State.GetCombatant("right").CurrentHealth);
    }

    [Fact]
    public void Mirror_veil_does_not_reflect_attacks()
    {
        var result = Round(Duel("shade-weaver", "prism-warden"), "thorn-jab", "mirror-veil");

        Assert.Equal(100, result.State.GetCombatant("left").CurrentHealth);
        Assert.Equal(92, result.State.GetCombatant("right").CurrentHealth);
        Assert.DoesNotContain(result.Messages, e => e.Kind == BattleEventKind.ActionRedirected);
    }

    [Fact]
    public void Reflected_status_lands_on_a_user_protected_by_its_own_decoy()
    {
        var first = Round(Duel("shade-weaver", "prism-warden"), "decoy-split", "focus-breath");

        var second = Round(first.State, "hex-mark", "mirror-veil");

        Assert.True(second.State.GetCombatant("left").HasToken("hexed"));
        Assert.True(second.State.GetCombatant("left").HasToken("decoy"));
    }

    [Fact]
    public void Mimic_shift_copies_the_target_form_and_keeps_the_user_health()
    {
        var result = Round(Duel("echo-mime", "bulwark-seed"), "mimic-shift", "focus-breath");

        var mime = result.State.GetCombatant("left");
        Assert.Equal("bulwark-seed", mime.ArchetypeId);
        Assert.Equal(["root"], mime.AffinityIds);
        Assert.Equal(["thorn-jab", "focus-breath", "phase-guard"], mime.TechniqueIds);
        Assert.Equal("rooted", mime.TraitsBySlot["innate"]);
        Assert.Equal(
            new Dictionary<string, int> { ["vitality"] = 90, ["force"] = 24, ["focus"] = 15, ["guard"] = 30, ["ward"] = 22, ["tempo"] = 12 },
            mime.Stats.ToDictionary(x => x.Key, x => x.Value));
        Assert.Equal(90, mime.CurrentHealth);
        Assert.Contains(new BattleEvent(BattleEventKind.FormCopied, "left", "right", "mimic-shift", "bulwark-seed"), result.Messages);
    }

    [Fact]
    public void Mimic_shift_on_itself_fails_without_changing_form()
    {
        var state = Duel("echo-mime", "bulwark-seed");

        var result = new BattleEngine(Rules, new SeededRandomSource(1), proposalInterceptor: null, LuaScriptRuntime.FromPack(Pack.Value))
            .ExecuteRound(state, TurnChoice.UseTechnique("left", "mimic-shift", "left"));

        Assert.Equal("echo-mime", result.State.GetCombatant("left").ArchetypeId);
        Assert.Contains(new BattleEvent(BattleEventKind.ActionFailed, "left", "left", "mimic-shift", "mimic-shift.failed"), result.Messages);
        Assert.DoesNotContain(result.Messages, e => e.Kind == BattleEventKind.FormCopied);
    }

    [Fact]
    public void Copied_defense_applies_to_hits_later_in_the_same_round()
    {
        var result = Round(Duel("echo-mime", "bulwark-seed"), "mimic-shift", "thorn-jab");

        Assert.Equal(76, result.State.GetCombatant("left").CurrentHealth);
    }

    [Fact]
    public void Copied_technique_and_offense_are_used_in_the_next_round()
    {
        var first = Round(Duel("echo-mime", "bulwark-seed"), "mimic-shift", "focus-breath");

        var second = Round(first.State, "thorn-jab", "focus-breath");

        Assert.Equal(146, second.State.GetCombatant("right").CurrentHealth);
    }

    private static readonly TurnChoice[][] ReferenceBattleChoices =
    [
        [Use("l-shade", "decoy-split"), Use("r-prism", "focus-breath")],
        [Use("l-shade", "thorn-jab"), Use("r-prism", "hex-mark")],
        [Use("l-shade", "hex-mark"), Use("r-prism", "mirror-veil")],
        [Use("l-shade", "thorn-jab"), TurnChoice.Switch("r-prism", "r-imp")],
        [Use("l-shade", "thorn-jab"), Use("r-imp", "triple-spark")],
        [TurnChoice.Switch("l-shade", "l-mime"), Use("r-imp", "focus-breath")],
        [Use("l-mime", "mimic-shift"), Use("r-imp", "triple-spark")],
        [Use("l-mime", "triple-spark"), Use("r-imp", "focus-breath")],
    ];

    // Golden per-round event-log hashes of the reference battle: decoy split, blocked token, reflected token, hits that
    // break the decoy mid-sequence, form copy and a copied multi-hit technique. Update only for intentional changes.
    private static readonly string[] ReferenceBattleEventLogHashes =
    [
        "3bc92520361f47cffec2045f6bc0370cb2723e8fe86a65182c59842a3b2f1ae8",
        "0d3f65def809a4545ebecb70740677992b21ac36b5886316ebacdd7a695aee4c",
        "1e1fd5102b9ff53320dd0d6b631c90029b573aab7744418abf66f5226453ba86",
        "aeefaef5b091c6fa279909337a8b0ac370dc5507823a90586b415385d24b8cc8",
        "17522eb834b706b859f031576efaab66740e8c59616301e7c18299e67522a72e",
        "6f912d142dcbc507a28c891203fe1c1c3cd80082c4f6f1f4a72e57bc7bbc34b6",
        "ebe2da0e0dd21447f9d471c9747b7738de03fdd1133f5771793465d878f28a1b",
        "f267339be32cec52cbfc6ce0133992974c5aad8310bd5e6878f67470899cc421",
    ];

    private static TurnChoice Use(string userId, string techniqueId) =>
        TurnChoice.UseTechniqueAgainstSide(userId, techniqueId, userId.StartsWith("l-", StringComparison.Ordinal) ? "right" : "left");

    private static IReadOnlyList<(BattleState Initial, BattleReplayManifest Manifest, TurnResult Result)> RecordReferenceBattle()
    {
        var state = BattleState.Create(
            [
                Rules.CreateCombatant("l-shade", "left", "shade-weaver"),
                Rules.CreateCombatant("l-mime", "left", "echo-mime"),
                Rules.CreateCombatant("r-prism", "right", "prism-warden"),
                Rules.CreateCombatant("r-imp", "right", "spark-imp"),
            ],
            ["left", "right"]);
        var runtime = LuaScriptRuntime.FromPack(Pack.Value);
        var rounds = new List<(BattleState, BattleReplayManifest, TurnResult)>();
        for (var index = 0; index < ReferenceBattleChoices.Length; index++)
        {
            var seed = 100 + index;
            var choices = ReferenceBattleChoices[index];
            var result = new BattleEngine(Rules, new SeededRandomSource(seed), proposalInterceptor: null, runtime)
                .ExecuteRound(state, choices);
            rounds.Add((state, BattleReplayManifest.Capture("aether-reference", Pack.Value.ContentHash, seed, choices, result, "engine-test", runtime), result));
            state = result.State;
        }

        return rounds;
    }

    [Fact]
    public void Scripted_reference_battle_replays_every_round_with_zero_drift()
    {
        var rounds = RecordReferenceBattle();

        var replays = rounds
            .Select(round => BattleReplayRunner.Run(
                Rules,
                round.Initial,
                round.Manifest,
                "aether-reference",
                Pack.Value.ContentHash,
                "engine-test",
                LuaScriptRuntime.FromPack(Pack.Value)))
            .ToArray();

        Assert.All(replays, replay => Assert.Empty(replay.Mismatches));
    }

    [Fact]
    public void Scripted_reference_battle_matches_its_golden_event_logs()
    {
        var rounds = RecordReferenceBattle();

        Assert.Equal(ReferenceBattleEventLogHashes, rounds.Select(x => x.Manifest.EventLogHash));
    }

    [Fact]
    public void Scripted_reference_battle_exercises_every_reference_mechanic()
    {
        var rounds = RecordReferenceBattle();

        var events = rounds.SelectMany(round => round.Result.Messages).ToArray();

        Assert.Contains(events, e => e.Kind == BattleEventKind.TokenCleared && e.DetailId == "decoy");
        Assert.Contains(events, e => e.Kind == BattleEventKind.TokenApplicationBlocked && e.DetailId == "hexed");
        Assert.Contains(events, e => e.Kind == BattleEventKind.ActionRedirected);
        Assert.Contains(events, e => e.Kind == BattleEventKind.FormCopied);
    }

    [Fact]
    public void Replaying_a_scripted_round_with_the_no_op_runtime_reports_runtime_and_event_log_drift()
    {
        var round = RecordReferenceBattle()[0];

        var replay = BattleReplayRunner.Run(
            Rules, round.Initial, round.Manifest, "aether-reference", Pack.Value.ContentHash, "engine-test", NoOpCustomEffectRuntime.Instance);

        Assert.Equal(
            [BattleReplayMismatchKind.CustomEffectRuntime, BattleReplayMismatchKind.EventLogHash],
            replay.Mismatches.Select(x => x.Kind));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SuppaBattle.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}
