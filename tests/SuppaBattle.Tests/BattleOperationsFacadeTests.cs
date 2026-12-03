using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class BattleOperationsFacadeTests
{
    [Fact]
    public void DealDamage_and_Heal_mutate_health_emit_events_and_skip_defeated_targets()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 40),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.Equal(25, operations.DealDamage("beta", 25, "strike"));
        Assert.Equal(15, state.GetCombatant("beta").CurrentHealth);
        Assert.Equal(10, operations.Heal("beta", 10, "tonic"));
        Assert.Equal(25, state.GetCombatant("beta").CurrentHealth);
        Assert.Equal(25, operations.DealDamage("beta", 50, "finisher"));
        Assert.True(state.GetCombatant("beta").IsDefeated);
        Assert.Equal(0, operations.DealDamage("beta", 10, "overkill"));
        Assert.Equal(0, operations.Heal("beta", 20, "late-tonic"));

        Assert.Collection(
            operations.Events,
            e =>
            {
                Assert.Equal(BattleEventKind.DamageApplied, e.Kind);
                Assert.Equal("beta", e.SubjectId);
                Assert.Equal("strike", e.SourceId);
                Assert.Equal(25, e.Value);
            },
            e =>
            {
                Assert.Equal(BattleEventKind.HealingApplied, e.Kind);
                Assert.Equal("beta", e.SubjectId);
                Assert.Equal("tonic", e.SourceId);
                Assert.Equal(10, e.Value);
            },
            e =>
            {
                Assert.Equal(BattleEventKind.DamageApplied, e.Kind);
                Assert.Equal("beta", e.SubjectId);
                Assert.Equal("finisher", e.SourceId);
                Assert.Equal(25, e.Value);
            },
            e =>
            {
                Assert.Equal(BattleEventKind.CombatantDefeated, e.Kind);
                Assert.Equal("beta", e.SubjectId);
                Assert.Equal("finisher", e.SourceId);
            });
    }

    [Fact]
    public void Defeat_sets_health_to_zero_emits_once_and_returns_false_when_already_defeated()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.True(operations.Defeat("alpha", "self-overload"));
        Assert.False(operations.Defeat("alpha", "self-overload"));
        Assert.Equal(0, state.GetCombatant("alpha").CurrentHealth);
        Assert.True(state.GetCombatant("alpha").IsDefeated);
        var defeatedEvent = Assert.Single(operations.Events);
        Assert.Equal(BattleEventKind.CombatantDefeated, defeatedEvent.Kind);
        Assert.Equal("alpha", defeatedEvent.SubjectId);
        Assert.Equal("self-overload", defeatedEvent.SourceId);
    }

    [Fact]
    public void SelfFaint_after_lethal_recoil_preserves_legacy_event_sequence()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("overload-burst")
            {
                DisplayName = "Overload Burst",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Constant(999)),
                    EffectAtom.SelfFaint(EffectPhase.AfterAction),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["overload-burst"], health: 50, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "overload-burst", "beta"));

        Assert.True(result.State.GetCombatant("alpha").IsDefeated);
        var defeatEvents = result.Messages
            .Where(e => e.Kind == BattleEventKind.CombatantDefeated && e.SubjectId == "alpha")
            .ToArray();
        Assert.Equal(2, defeatEvents.Length);
        Assert.All(defeatEvents, e => Assert.Equal("overload-burst", e.SourceId));
    }

    [Fact]
    public void ApplyToken_and_ClearToken_operate_across_scopes_and_enforce_maxStacks()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("mark", TokenScope.Combatant) { MaxStacks = 2 })
            .AddToken(new TokenDefinition("snare-layer", TokenScope.Side) { MaxStacks = 3 })
            .AddToken(new TokenDefinition("storm", TokenScope.Field))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.True(operations.ApplyToken(BattleTarget.Combatant("alpha"), "mark", stacks: 2, duration: 3, sourceOwnerId: "BETA", sourceId: "hex"));
        Assert.True(operations.ApplyToken(BattleTarget.Combatant("alpha"), "mark", stacks: 5, sourceOwnerId: "beta", sourceId: "hex"));
        Assert.Equal(2, state.GetCombatant("alpha").GetToken("mark")?.Stacks);
        Assert.Equal("beta", state.GetCombatant("alpha").GetToken("mark")?.SourceOwnerId);

        Assert.True(operations.ApplyToken(BattleTarget.Side("right"), "snare-layer", stacks: 4, sourceOwnerId: "alpha", sourceId: "snare"));
        Assert.Equal(3, state.GetSide("right").Tokens.Single(t => t.Id == "snare-layer").Stacks);
        Assert.True(operations.ApplyToken(BattleTarget.Field(), "storm", duration: 5, sourceOwnerId: "alpha", sourceId: "tempest"));
        Assert.Single(state.FieldTokens, t => t.Id == "storm");

        Assert.True(operations.ClearToken(BattleTarget.Combatant("alpha"), "mark", "cleanse"));
        Assert.False(operations.ClearToken(BattleTarget.Combatant("alpha"), "mark", "cleanse"));
        Assert.True(operations.ClearToken(BattleTarget.Side("right"), "snare-layer", "sweep"));
        Assert.True(operations.ClearToken(BattleTarget.Field(), "storm", "calm"));

        Assert.False(state.GetCombatant("alpha").HasToken("mark"));
        Assert.Empty(state.GetSide("right").Tokens);
        Assert.Empty(state.FieldTokens);
    }

    [Fact]
    public void Standalone_ApplyToken_runs_BlockTokenApplication_interception()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("mark", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddTrait(new TraitDefinition("affliction-ward", "passive")
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.SourceOwner, "affliction"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "affliction-ward" }),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.False(operations.ApplyToken(BattleTarget.Combatant("beta"), "mark", stacks: 1, sourceOwnerId: "alpha", sourceId: "hex"));
        Assert.False(state.GetCombatant("beta").HasToken("mark"));
        var blocked = Assert.Single(operations.Events);
        Assert.Equal(BattleEventKind.TokenApplicationBlocked, blocked.Kind);
        Assert.Equal("beta", blocked.SubjectId);
        Assert.Equal("hex", blocked.SourceId);
        Assert.Equal("mark", blocked.DetailId);
    }

    [Fact]
    public void ApplyToken_throws_on_unknown_sourceOwnerId_and_leaves_state_and_events_unchanged()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("mark", TokenScope.Combatant))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.Throws<InvalidOperationException>(() =>
            operations.ApplyToken(BattleTarget.Combatant("alpha"), "mark", sourceOwnerId: "ghost"));
        Assert.False(state.GetCombatant("alpha").HasToken("mark"));
        Assert.Empty(operations.Events);
    }

    [Fact]
    public void ApplyToken_and_ClearToken_reject_token_targets()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("combatant-mark", TokenScope.Combatant))
            .AddToken(new TokenDefinition("field-mist", TokenScope.Field))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.Throws<ArgumentException>(() => operations.ApplyToken(BattleTarget.CombatantToken("alpha", "combatant-mark"), "combatant-mark"));
        Assert.Throws<ArgumentException>(() => operations.ClearToken(BattleTarget.FieldToken("field-mist"), "field-mist"));
    }

    [Fact]
    public void ApplyToken_rejects_mismatched_registered_token_scopes()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("side-veil", TokenScope.Side))
            .AddToken(new TokenDefinition("combatant-mark", TokenScope.Combatant))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.Throws<InvalidOperationException>(() => operations.ApplyToken(BattleTarget.Combatant("alpha"), "side-veil"));
        Assert.Throws<InvalidOperationException>(() => operations.ApplyToken(BattleTarget.Side("left"), "combatant-mark"));
        Assert.Throws<InvalidOperationException>(() => operations.ApplyToken(BattleTarget.Field(), "side-veil"));
    }

    [Fact]
    public void ClearTokensByTag_and_TransferTokens_mutate_tagged_tokens_and_guard_self_transfer()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("volatile-boost", TokenScope.Combatant) { Tags = ["relay"], MaxStacks = 2 })
            .AddToken(new TokenDefinition("sticky-mark", TokenScope.Combatant) { Tags = ["status"] })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"])
                    .AddToken("volatile-boost", stacks: 2)
                    .AddToken("sticky-mark", stacks: 1),
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"])
                    .AddToken("volatile-boost", stacks: 1),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.Equal(0, operations.TransferTokens("alpha", "alpha", "relay"));
        Assert.Equal(2, state.GetCombatant("alpha").GetToken("volatile-boost")?.Stacks);

        Assert.Equal(1, operations.TransferTokens("alpha", "gamma", "relay"));
        Assert.False(state.GetCombatant("alpha").HasToken("volatile-boost"));
        Assert.Equal(2, state.GetCombatant("gamma").GetToken("volatile-boost")?.Stacks);
        Assert.True(state.GetCombatant("alpha").HasToken("sticky-mark"));

        Assert.Equal(1, operations.ClearTokensByTag("alpha", "status", "purify"));
        Assert.False(state.GetCombatant("alpha").HasToken("sticky-mark"));
        Assert.Contains(operations.Events, e =>
            e.Kind == BattleEventKind.TokenCleared &&
            e.SubjectId == "alpha" &&
            e.SourceId == "purify" &&
            e.DetailId == "sticky-mark");
    }

    [Fact]
    public void ModifyStatStage_and_ResetStatStages_clamp_emit_events_and_clear_stages()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.Equal(6, operations.ModifyStatStage("alpha", "force", 10, "rally"));
        Assert.Equal(0, operations.ModifyStatStage("alpha", "force", 2, "rally"));
        Assert.Equal(-2, operations.ModifyStatStage("alpha", "force", -2, "chill"));
        Assert.Equal(4, state.GetCombatant("alpha").GetStatStage("force"));

        Assert.Equal(2, operations.Events.Count);
        Assert.Equal(6, operations.Events[0].Value);
        Assert.Equal(-2, operations.Events[1].Value);

        operations.ResetStatStages("alpha");
        Assert.Equal(0, state.GetCombatant("alpha").GetStatStage("force"));
    }

    [Fact]
    public void ForceSwitch_uses_engine_random_source_and_executes_switch_out_cleanup_and_switch_in_hooks()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("volatile-charge", TokenScope.Combatant) { ClearOnSwitchOut = true })
            .AddTrait(new TraitDefinition("exit-spark", "passive")
            {
                Effects = [EffectAtom.ActivateTrait(EffectPhase.SwitchOut)],
            })
            .AddTrait(new TraitDefinition("entry-spark", "passive")
            {
                Effects = [EffectAtom.ActivateTrait(EffectPhase.SwitchIn)],
            })
            .Build();

        var alpha = TestCombatant.Create(
            "alpha",
            "left",
            ["neutral"],
            ["jab"],
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "exit-spark" })
            .AddToken("volatile-charge");
        alpha.ChangeStatStage("force", 2);

        var state = BattleState.Create(
            [
                alpha,
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"]),
                TestCombatant.Create(
                    "delta",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-spark" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        // SequenceRandomSource returns 1 -> picks second living reserve ("delta").
        var operations = new BattleEngine(rules, new SequenceRandomSource([1])).CreateOperations(state);

        Assert.True(operations.ForceSwitch("alpha", ForceSwitchReplacementPolicy.RandomLiving, "eject-pulse"));
        Assert.Equal("delta", state.GetSide("left").ActiveCombatantId);
        Assert.Equal(0, state.GetCombatant("alpha").GetStatStage("force"));
        Assert.False(state.GetCombatant("alpha").HasToken("volatile-charge"));
        Assert.Contains(operations.Events, e => e.Kind == BattleEventKind.TraitActivated && e.SubjectId == "alpha" && e.SourceId == "exit-spark");
        Assert.Contains(operations.Events, e => e.Kind == BattleEventKind.CombatantSwitched && e.SubjectId == "alpha" && e.TargetId == "delta" && e.SourceId == "eject-pulse");
        Assert.Contains(operations.Events, e => e.Kind == BattleEventKind.TraitActivated && e.SubjectId == "delta" && e.SourceId == "entry-spark");

        // Benched actor cannot be force-switched.
        Assert.False(operations.ForceSwitch("alpha"));
    }

    [Fact]
    public void Nested_ForceSwitch_restores_outer_execution_context_for_subsequent_same_phase_atoms()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("entry-mark", TokenScope.Combatant))
            .AddToken(new TokenDefinition("outer-mark", TokenScope.Combatant))
            .AddToken(new TokenDefinition("confirmed-outer", TokenScope.Combatant))
            .AddToken(new TokenDefinition("leaked-inner", TokenScope.Combatant))
            .AddTrait(new TraitDefinition("entry-tagger", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.SwitchIn, ActorSelector.OpponentActive, "entry-mark")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("eject-and-tag")
            {
                DisplayName = "Eject And Tag",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ForceSwitch(EffectPhase.AfterAction, ActorSelector.Target),
                    // Inner SwitchIn applied entry-mark to alpha, which must NOT leak into outer AppliedTokens.
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "leaked-inner")
                        .When(GuardExpression.ActorReceivedTokenThisAction(ActorSelector.User, "entry-mark")),
                    // Subsequent outer ApplyToken must register in the restored outer context.
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "outer-mark"),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "confirmed-outer")
                        .When(GuardExpression.ActorReceivedTokenThisAction(ActorSelector.User, "outer-mark")),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["eject-and-tag"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create(
                    "gamma",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-tagger" }),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "eject-and-tag", "beta"));

        var alpha = result.State.GetCombatant("alpha");
        Assert.Equal("gamma", result.State.GetSide("right").ActiveCombatantId);
        Assert.True(alpha.HasToken("entry-mark"));
        Assert.False(alpha.HasToken("leaked-inner"));
        Assert.True(alpha.HasToken("outer-mark"));
        Assert.True(alpha.HasToken("confirmed-outer"));
    }

    [Fact]
    public void SetTraitSlot_and_ClearTraitSlot_update_slots_reject_registered_slot_mismatch_and_clone_independently()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddTrait(new TraitDefinition("plate-shell", "passive"))
            .AddTrait(new TraitDefinition("focus-lens", "equipment"))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        operations.SetTraitSlot("alpha", "passive", "plate-shell");
        Assert.Equal("plate-shell", state.GetCombatant("alpha").TraitsBySlot["passive"]);

        var cloned = state.Clone();
        Assert.Equal("plate-shell", operations.ClearTraitSlot("alpha", "passive"));
        Assert.DoesNotContain("passive", state.GetCombatant("alpha").TraitsBySlot.Keys);
        Assert.Equal("plate-shell", cloned.GetCombatant("alpha").TraitsBySlot["passive"]);

        Assert.Throws<InvalidOperationException>(() => operations.SetTraitSlot("alpha", "passive", "focus-lens"));
    }

    [Fact]
    public void SetAffinities_normalizes_deduplicates_allows_empty_affects_damage_and_clones_independently()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("flame")
            .AddAffinity("frost")
            .SetAffinity("flame", "frost", 2m)
            .AddTechnique(new TechniqueDefinition("flare-bolt")
            {
                DisplayName = "Flare Bolt",
                AffinityId = "flame",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["flare-bolt"], force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var operations = engine.CreateOperations(state);

        operations.SetAffinities("beta", [" frost ", "FROST", "neutral"]);
        Assert.Equal(["frost", "neutral"], state.GetCombatant("beta").AffinityIds);

        var cloned = state.Clone();
        operations.SetAffinities("beta", []);
        Assert.Empty(state.GetCombatant("beta").AffinityIds);
        Assert.Equal(["frost", "neutral"], cloned.GetCombatant("beta").AffinityIds);

        // Mutated affinity on clone doubles flame damage (20 -> 40).
        var boosted = engine.ExecuteRound(cloned, TurnChoice.UseTechnique("alpha", "flare-bolt", "beta"));
        Assert.Equal(60, boosted.State.GetCombatant("beta").CurrentHealth);

        // Empty affinity on original takes neutral damage (20).
        var neutral = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "flare-bolt", "beta"));
        Assert.Equal(80, neutral.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void ModifyResource_adjusts_tracked_resources_clamps_saturated_deltas_and_ignores_untracked_or_unowned_techniques()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("burst")
            {
                DisplayName = "Burst",
                CategoryId = "melee",
                Power = 30,
                Accuracy = 100,
                BaseResource = 5,
                ResourceCost = 1,
            })
            .AddTechnique(new TechniqueDefinition("unowned-burst")
            {
                DisplayName = "Unowned Burst",
                CategoryId = "melee",
                Power = 30,
                Accuracy = 100,
                BaseResource = 5,
                ResourceCost = 1,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab", "burst"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        // Initialized lazily from BaseResource (5) -> drain 3 -> 2 remaining.
        Assert.Equal(-3, operations.ModifyResource("alpha", "burst", -3));
        Assert.Equal(2, state.GetCombatant("alpha").GetTechniqueResource("burst"));

        // Extreme positive delta clamps safely to BaseResource (5).
        Assert.Equal(3, operations.ModifyResource("alpha", "burst", int.MaxValue));
        Assert.Equal(5, state.GetCombatant("alpha").GetTechniqueResource("burst"));

        // Extreme negative delta clamps safely to 0.
        Assert.Equal(-5, operations.ModifyResource("alpha", "burst", int.MinValue));
        Assert.Equal(0, state.GetCombatant("alpha").GetTechniqueResource("burst"));

        // Untracked ("jab") and unowned ("unowned-burst") techniques are clean no-ops.
        Assert.Equal(0, operations.ModifyResource("alpha", "jab", -2));
        Assert.Null(state.GetCombatant("alpha").GetTechniqueResource("jab"));
        Assert.Equal(0, operations.ModifyResource("alpha", "unowned-burst", -2));
        Assert.Null(state.GetCombatant("alpha").GetTechniqueResource("unowned-burst"));
    }

    [Fact]
    public void ModifyResource_does_not_materialize_tracking_entry_when_delta_produces_no_change()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("burst")
            {
                DisplayName = "Burst",
                CategoryId = "melee",
                Power = 30,
                Accuracy = 100,
                BaseResource = 5,
                ResourceCost = 1,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["burst"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.Equal(0, operations.ModifyResource("alpha", "burst", 0));
        Assert.Equal(0, operations.ModifyResource("alpha", "burst", 10));
        Assert.Null(state.GetCombatant("alpha").GetTechniqueResource("burst"));
    }

    [Fact]
    public void SetProperty_and_ClearProperty_mutate_combatant_side_field_and_token_properties_and_return_false_for_missing_token()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("charge", TokenScope.Combatant))
            .AddToken(new TokenDefinition("barrier", TokenScope.Side))
            .AddToken(new TokenDefinition("arena", TokenScope.Field))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]).AddToken("charge"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"])
            .AddFieldToken("arena");
        state.GetSide("left").Tokens.Add(new StateToken("barrier"));

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.True(operations.SetProperty(BattleTarget.Combatant("alpha"), "stance", PropertyValue.FromString("focus")));
        Assert.True(operations.SetProperty(BattleTarget.Side("left"), "layers", PropertyValue.FromNumber(2)));
        Assert.True(operations.SetProperty(BattleTarget.Field(), "gravity", PropertyValue.FromBoolean(true)));
        Assert.True(operations.SetProperty(BattleTarget.CombatantToken("alpha", "charge"), "tier", PropertyValue.FromNumber(3)));
        Assert.True(operations.SetProperty(BattleTarget.SideToken("left", "barrier"), "active", PropertyValue.FromBoolean(true)));
        Assert.True(operations.SetProperty(BattleTarget.FieldToken("arena"), "mode", PropertyValue.FromString("dense")));
        Assert.False(operations.SetProperty(BattleTarget.CombatantToken("alpha", "missing"), "tier", PropertyValue.FromNumber(1)));

        Assert.Equal(PropertyValue.FromString("focus"), state.GetCombatant("alpha").GetProperty("stance"));
        Assert.Equal(PropertyValue.FromNumber(2), state.GetSide("left").GetProperty("layers"));
        Assert.Equal(PropertyValue.FromBoolean(true), state.GetProperty("gravity"));
        Assert.Equal(PropertyValue.FromNumber(3), state.GetCombatant("alpha").GetToken("charge")?.GetProperty("tier"));
        Assert.Equal(PropertyValue.FromBoolean(true), state.GetSide("left").Tokens[0].GetProperty("active"));
        Assert.Equal(PropertyValue.FromString("dense"), state.FieldTokens[0].GetProperty("mode"));

        Assert.True(operations.ClearProperty(BattleTarget.Combatant("alpha"), "stance"));
        Assert.False(operations.ClearProperty(BattleTarget.Combatant("alpha"), "stance"));
        Assert.True(operations.ClearProperty(BattleTarget.Side("left"), "layers"));
        Assert.True(operations.ClearProperty(BattleTarget.Field(), "gravity"));
        Assert.True(operations.ClearProperty(BattleTarget.CombatantToken("alpha", "charge"), "tier"));
        Assert.False(operations.ClearProperty(BattleTarget.CombatantToken("alpha", "missing"), "tier"));
    }

    [Fact]
    public void BattleTarget_equality_and_hash_code_are_case_insensitive_for_ids()
    {
        var lower = BattleTarget.CombatantToken("alpha", "charge");
        var upper = BattleTarget.CombatantToken("ALPHA", "CHARGE");
        var different = BattleTarget.SideToken("alpha", "charge");

        Assert.Equal(lower, upper);
        Assert.Equal(lower.GetHashCode(), upper.GetHashCode());
        Assert.NotEqual(lower, different);
        Assert.Equal(BattleTarget.Field(), BattleTarget.Field());
    }

    [Fact]
    public void RollRandom_delegates_to_engine_random_source_and_rejects_non_positive_bounds()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([7, 3])).CreateOperations(state);

        Assert.Equal(7, operations.RollRandom(10));
        Assert.Equal(3, operations.RollRandom(10));
        Assert.Throws<ArgumentOutOfRangeException>(() => operations.RollRandom(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => operations.RollRandom(-5));
    }

    [Fact]
    public void EmitEvent_and_RecordCalculation_append_entries_and_reject_null_trace()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        operations.EmitEvent(BattleEventKind.TraitActivated, "alpha", sourceId: "custom-hook", detailId: "passive");
        var recordedEvent = Assert.Single(operations.Events);
        Assert.Equal(BattleEventKind.TraitActivated, recordedEvent.Kind);
        Assert.Equal("alpha", recordedEvent.SubjectId);
        Assert.Equal("custom-hook", recordedEvent.SourceId);

        var trace = new CalculationTrace(CalculationKind.Damage, "alpha", "beta", "jab", 10m, 15m, []);
        operations.RecordCalculation(trace);
        Assert.Equal(trace, Assert.Single(operations.Calculations));
        Assert.Throws<ArgumentNullException>(() => operations.RecordCalculation(null!));
    }

    [Fact]
    public void TechniqueLocks_and_PendingTechnique_mutate_combatant_state_via_IBattleOperations()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        operations.SetTechniqueLock("alpha", "focus-lock", "jab");
        Assert.Equal("jab", state.GetCombatant("alpha").GetTechniqueLock("focus-lock"));
        operations.ClearTechniqueLock("alpha", "focus-lock");
        Assert.Null(state.GetCombatant("alpha").GetTechniqueLock("focus-lock"));

        operations.SetPendingTechnique("alpha", "jab");
        Assert.Equal("jab", state.GetCombatant("alpha").PendingTechniqueId);
        operations.SetPendingTechnique("alpha", "   ");
        Assert.Null(state.GetCombatant("alpha").PendingTechniqueId);
    }

    [Fact]
    public void BattleEngine_routing_through_IBattleOperations_consumes_exact_expected_rng_draws_and_replays_deterministically()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("burn-mark", TokenScope.Combatant)
            {
                Tags = ["affliction"],
                Effects = [EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.SourceOwner, FormulaExpression.Constant(5))],
            })
            .AddTechnique(new TechniqueDefinition("scorch")
            {
                DisplayName = "Scorch",
                CategoryId = "melee",
                Power = 15,
                Accuracy = 90,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "burn-mark")
                        .WithChance(FormulaExpression.Constant(50)),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "hits", FormulaExpression.Constant(1)),
                ],
            })
            .Build();

        BattleState CreateState() => BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["scorch"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var choices = new[]
        {
            TurnChoice.UseTechnique("alpha", "scorch", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"),
        };

        var rng = new CountingRandomSource(42);
        var result = new BattleEngine(rules, rng).ExecuteRound(CreateState(), choices);
        var manifest = BattleReplayManifest.Capture("rules-v1", "hash-v1", 42, choices, result, "engine-v1");

        var replay = BattleReplayRunner.Run(rules, CreateState(), manifest, "rules-v1", "hash-v1", "engine-v1");
        Assert.True(replay.MatchesManifest);
        Assert.Empty(replay.Mismatches);
        // Exactly 2 RNG draws: accuracy roll (< 100) + 50% chance roll for ApplyToken.
        Assert.Equal(2, rng.CallCount);
        Assert.Equal(PropertyValue.FromNumber(1), result.State.GetCombatant("alpha").GetProperty("hits"));
    }

    private sealed class CountingRandomSource(int seed) : IRandomSource
    {
        private readonly SeededRandomSource inner = new(seed);

        public int CallCount { get; private set; }

        public int Next(int exclusiveMax)
        {
            CallCount++;
            return inner.Next(exclusiveMax);
        }
    }
}
