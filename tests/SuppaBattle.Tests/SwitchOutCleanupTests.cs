using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class SwitchOutCleanupTests
{
    [Fact]
    public void CombatantState_ResetStatStages_clears_all_stages_and_restores_base_effective_stats()
    {
        var combatant = TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], force: 20, guard: 30, speed: 40);
        combatant.ChangeStatStage("force", 2);
        combatant.ChangeStatStage("guard", -1);
        combatant.ChangeStatStage("tempo", 3);

        combatant.ResetStatStages();

        Assert.Empty(combatant.StatStages);
        Assert.Equal(0, combatant.GetStatStage("force"));
        Assert.Equal(0, combatant.GetStatStage("guard"));
        Assert.Equal(0, combatant.GetStatStage("tempo"));
        Assert.Equal(20, combatant.GetEffectiveStat("force"));
        Assert.Equal(30, combatant.GetEffectiveStat("guard"));
        Assert.Equal(40, combatant.GetEffectiveStat("tempo"));
    }

    [Fact]
    public void ResetStatStages_atom_resets_resolved_actor_stages_without_triggering_stat_drop_reactions()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("stage-drop-watcher", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.AfterAction)
                        .When(GuardExpression.ActorHadStatStageLoweredThisAction(ActorSelector.SourceOwner)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("clear-aura")
            {
                DisplayName = "Clear Aura",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ResetStatStages(EffectPhase.AfterAction, ActorSelector.User),
                    EffectAtom.ResetStatStages(EffectPhase.AfterAction, ActorSelector.Target),
                ],
            })
            .AddTechnique(new TechniqueDefinition("weaken-pulse")
            {
                DisplayName = "Weaken Pulse",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ModifyStatStage(EffectPhase.AfterAction, ActorSelector.Target, "force", FormulaExpression.Constant(-1)),
                ],
            })
            .Build();

        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["clear-aura", "weaken-pulse", "jab"], force: 20, guard: 20, speed: 20);
        alpha.ChangeStatStage("force", -2);
        var beta = TestCombatant.Create(
            "beta",
            "right",
            ["neutral"],
            ["jab"],
            force: 20,
            guard: 20,
            speed: 10,
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "stage-drop-watcher" });
        beta.ChangeStatStage("force", 3);
        beta.ChangeStatStage("guard", -1);

        var state = BattleState.Create([alpha, beta], ["left", "right"]);
        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // Positive control: an explicit stat-stage drop triggers stage-drop-watcher on beta.
        var dropResult = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "weaken-pulse", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Contains(dropResult.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "beta" && m.SourceId == "stage-drop-watcher");

        // ResetStatStages clears both actors' stages back to base stats without triggering stage-drop-watcher.
        var result = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "clear-aura", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Empty(result.State.GetCombatant("alpha").StatStages);
        Assert.Empty(result.State.GetCombatant("beta").StatStages);
        // beta's jab runs after clear-aura resets beta's +3 force back to 0 -> unboosted base damage (20 vs 50 boosted).
        Assert.Equal(80, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "beta");
    }

    [Fact]
    public void Voluntary_switch_runs_SwitchOut_before_resetting_stat_stages_and_clearing_marked_tokens()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("volatile-hex", TokenScope.Combatant) { ClearOnSwitchOut = true })
            .AddToken(new TokenDefinition("persistent-mark", TokenScope.Combatant))
            .AddTrait(new TraitDefinition("exit-observer", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchOut)
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.ActorHasToken(ActorSelector.User, "volatile-hex"))),
                ],
            })
            .Build();

        var alpha = TestCombatant.Create(
            "alpha",
            "left",
            ["neutral"],
            ["jab"],
            force: 20,
            guard: 20,
            speed: 20,
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "exit-observer" })
            .AddToken("volatile-hex")
            .AddToken("persistent-mark");
        alpha.ChangeStatStage("force", 2);
        alpha.ChangeStatStage("guard", -1);

        var state = BattleState.Create(
            [
                alpha,
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 15),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var round1 = engine.ExecuteRound(
            state,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechnique("beta", "jab", "gamma"));

        var switchedOutAlpha = round1.State.GetCombatant("alpha");
        Assert.Empty(switchedOutAlpha.StatStages);
        Assert.False(switchedOutAlpha.HasToken("volatile-hex"));
        Assert.True(switchedOutAlpha.HasToken("persistent-mark"));

        var traitIndex = IndexOfEvent(round1.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "alpha" && m.SourceId == "exit-observer");
        var clearedIndex = IndexOfEvent(round1.Messages, m => m.Kind == BattleEventKind.TokenCleared && m.SubjectId == "alpha" && m.DetailId == "volatile-hex");
        var switchedIndex = IndexOfEvent(round1.Messages, m => m.Kind == BattleEventKind.CombatantSwitched && m.SubjectId == "alpha" && m.TargetId == "gamma");

        Assert.True(traitIndex >= 0, "Expected SwitchOut trait to observe volatile-hex before cleanup.");
        Assert.True(clearedIndex > traitIndex, "Expected volatile-hex cleanup after SwitchOut effects.");
        Assert.True(switchedIndex > clearedIndex, "Expected CombatantSwitched after switch-out cleanup.");
    }

    [Fact]
    public void SwitchOutCleanupPolicy_controls_stat_stage_reset_and_marked_token_cleanup_independently()
    {
        var keepStagesRules = CreatePolicyRules(new SwitchOutCleanupPolicy(ResetStatStages: false, ClearMarkedTokens: true));
        var keepTokensRules = CreatePolicyRules(new SwitchOutCleanupPolicy(ResetStatStages: true, ClearMarkedTokens: false));
        var keepBothRules = CreatePolicyRules(new SwitchOutCleanupPolicy(ResetStatStages: false, ClearMarkedTokens: false));

        var keepStagesResult = ExecuteVoluntarySwitch(keepStagesRules);
        var keepStagesAlpha = keepStagesResult.State.GetCombatant("alpha");
        Assert.Equal(2, keepStagesAlpha.GetStatStage("force"));
        Assert.False(keepStagesAlpha.HasToken("volatile-hex"));
        Assert.Contains(keepStagesResult.Messages, m => m.Kind == BattleEventKind.TokenCleared && m.SubjectId == "alpha" && m.DetailId == "volatile-hex");

        var keepTokensResult = ExecuteVoluntarySwitch(keepTokensRules);
        var keepTokensAlpha = keepTokensResult.State.GetCombatant("alpha");
        Assert.Empty(keepTokensAlpha.StatStages);
        Assert.True(keepTokensAlpha.HasToken("volatile-hex"));
        Assert.DoesNotContain(keepTokensResult.Messages, m => m.Kind == BattleEventKind.TokenCleared && m.SubjectId == "alpha");

        var keepBothResult = ExecuteVoluntarySwitch(keepBothRules);
        var keepBothAlpha = keepBothResult.State.GetCombatant("alpha");
        Assert.Equal(2, keepBothAlpha.GetStatStage("force"));
        Assert.True(keepBothAlpha.HasToken("volatile-hex"));
        Assert.DoesNotContain(keepBothResult.Messages, m => m.Kind == BattleEventKind.TokenCleared && m.SubjectId == "alpha");
    }

    [Fact]
    public void Blocked_switch_leaves_outgoing_stat_stages_and_marked_tokens_untouched()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("trapped", TokenScope.Combatant)
            {
                ClearOnSwitchOut = true,
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "switch.blocked")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.IsSwitchAction())),
                ],
            })
            .Build();

        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20)
            .AddToken("trapped");
        alpha.ChangeStatStage("force", 2);

        var state = BattleState.Create(
            [
                alpha,
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 15),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal("alpha", result.State.GetSide("left").ActiveCombatantId);
        Assert.Equal(2, result.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.True(result.State.GetCombatant("alpha").HasToken("trapped"));
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.TokenCleared);
    }

    [Fact]
    public void ForceSwitch_cleans_ejected_actor_and_leaves_target_untouched_when_no_living_reserves_exist()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("volatile-hex", TokenScope.Combatant) { ClearOnSwitchOut = true })
            .AddToken(new TokenDefinition("persistent-mark", TokenScope.Combatant))
            .AddTrait(new TraitDefinition("exit-signal", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchOut)
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.ActorHasToken(ActorSelector.User, "volatile-hex"))),
                ],
            })
            .AddTechnique(new TechniqueDefinition("gust-eject")
            {
                DisplayName = "Gust Eject",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ForceSwitch(EffectPhase.AfterAction, ActorSelector.Target),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // With living reserve: SwitchOut runs, then cleanup resets stages and clears volatile-hex.
        var betaWithReserve = TestCombatant.Create(
            "beta",
            "right",
            ["neutral"],
            ["jab"],
            speed: 10,
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "exit-signal" })
            .AddToken("volatile-hex")
            .AddToken("persistent-mark");
        betaWithReserve.ChangeStatStage("guard", 2);

        var withReserveState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["gust-eject"], speed: 20),
                betaWithReserve,
                TestCombatant.Create("delta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var withReserveResult = engine.ExecuteRound(
            withReserveState,
            TurnChoice.UseTechnique("alpha", "gust-eject", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal("delta", withReserveResult.State.GetSide("right").ActiveCombatantId);
        Assert.Empty(withReserveResult.State.GetCombatant("beta").StatStages);
        Assert.False(withReserveResult.State.GetCombatant("beta").HasToken("volatile-hex"));
        Assert.True(withReserveResult.State.GetCombatant("beta").HasToken("persistent-mark"));
        Assert.Contains(withReserveResult.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "beta" && m.SourceId == "exit-signal");
        Assert.Contains(withReserveResult.Messages, m => m.Kind == BattleEventKind.TokenCleared && m.SubjectId == "beta" && m.DetailId == "volatile-hex" && m.SourceId == "gust-eject");

        // Without living reserve: ForceSwitch is a no-op and target stages/tokens remain untouched.
        var betaAlone = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10)
            .AddToken("volatile-hex");
        betaAlone.ChangeStatStage("guard", 2);

        var defeatedReserve = TestCombatant.Create("delta", "right", ["neutral"], ["jab"], speed: 10);
        defeatedReserve.Defeat();

        var withoutReserveState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["gust-eject"], speed: 20),
                betaAlone,
                defeatedReserve,
            ],
            ["left", "right"]);

        var withoutReserveResult = engine.ExecuteRound(
            withoutReserveState,
            TurnChoice.UseTechnique("alpha", "gust-eject", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal("beta", withoutReserveResult.State.GetSide("right").ActiveCombatantId);
        Assert.Equal(2, withoutReserveResult.State.GetCombatant("beta").GetStatStage("guard"));
        Assert.True(withoutReserveResult.State.GetCombatant("beta").HasToken("volatile-hex"));
        Assert.DoesNotContain(withoutReserveResult.Messages, m => m.Kind == BattleEventKind.TokenCleared);
    }

    [Fact]
    public void ReplaceDefeatedActiveCombatant_clears_continuation_and_applies_cleanup_without_firing_SwitchOut_passives()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("volatile-hex", TokenScope.Combatant) { ClearOnSwitchOut = true })
            .AddToken(new TokenDefinition("persistent-mark", TokenScope.Combatant))
            .AddTrait(new TraitDefinition("exit-passive", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchOut).WithTriggerWhileDefeated(),
                ],
            })
            .AddTrait(new TraitDefinition("entry-passive", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchIn),
                ],
            })
            .AddTechnique(new TechniqueDefinition("gather-pulse")
            {
                DisplayName = "Gather Pulse",
                CategoryId = "ranged",
                Power = 50,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.QueueContinuation(EffectPhase.BeforeAction, "gather-pulse", "charge")
                        .When(GuardExpression.Not(GuardExpression.IsContinuationRelease())),
                ],
            })
            .AddTechnique(new TechniqueDefinition("heavy-blow")
            {
                DisplayName = "Heavy Blow",
                CategoryId = "melee",
                Power = 120,
                Accuracy = 100,
            })
            .Build();

        var beta = TestCombatant.Create(
            "beta",
            "right",
            ["neutral"],
            ["gather-pulse", "jab"],
            health: 60,
            speed: 25,
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "exit-passive" })
            .AddToken("volatile-hex")
            .AddToken("persistent-mark");
        beta.ChangeStatStage("force", 2);

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["heavy-blow"], speed: 10),
                beta,
                TestCombatant.Create(
                    "delta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 15,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-passive" }),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        // Round 1: beta queues gather-pulse continuation, then alpha defeats beta.
        var defeatRound = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("beta", "gather-pulse", "alpha"),
            TurnChoice.UseTechnique("alpha", "heavy-blow", "beta"));

        Assert.True(defeatRound.State.GetCombatant("beta").IsDefeated);
        Assert.Equal("gather-pulse", defeatRound.State.GetCombatant("beta").PendingTechniqueId);

        var replaced = engine.ReplaceDefeatedActiveCombatant(defeatRound.State, "right", "delta");
        var replacedBeta = replaced.State.GetCombatant("beta");

        Assert.Null(replacedBeta.PendingTechniqueId);
        Assert.Empty(replacedBeta.StatStages);
        Assert.False(replacedBeta.HasToken("volatile-hex"));
        Assert.True(replacedBeta.HasToken("persistent-mark"));
        Assert.Contains(replaced.Messages, m => m.Kind == BattleEventKind.TokenCleared && m.SubjectId == "beta" && m.DetailId == "volatile-hex" && m.SourceId == "replacement");
        Assert.DoesNotContain(replaced.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "beta" && m.SourceId == "exit-passive");
        Assert.Contains(replaced.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "delta" && m.SourceId == "entry-passive");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Relay_technique_transfers_tagged_marked_tokens_before_cleanup_in_both_atom_orderings(bool transferBeforeSwitch)
    {
        EffectAtom[] relayEffects = transferBeforeSwitch
            ? [
                EffectAtom.TransferTokens(EffectPhase.AfterAction, tokenTag: "transferable"),
                EffectAtom.SwitchActive(EffectPhase.AfterAction),
              ]
            : [
                EffectAtom.SwitchActive(EffectPhase.AfterAction),
                EffectAtom.TransferTokens(EffectPhase.AfterAction, tokenTag: "transferable"),
              ];

        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("relay-focus", TokenScope.Combatant)
            {
                Tags = ["transferable"],
                ClearOnSwitchOut = true,
            })
            .AddToken(new TokenDefinition("volatile-hex", TokenScope.Combatant)
            {
                ClearOnSwitchOut = true,
            })
            .AddToken(new TokenDefinition("persistent-mark", TokenScope.Combatant))
            .AddTechnique(new TechniqueDefinition("relay")
            {
                DisplayName = "Relay",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects = relayEffects,
            })
            .Build();

        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["relay"], speed: 20)
            .AddToken("relay-focus", stacks: 2, duration: 4)
            .AddToken("volatile-hex")
            .AddToken("persistent-mark");
        alpha.ChangeStatStage("force", 2);
        alpha.ChangeStatStage("guard", -1);

        var state = BattleState.Create(
            [
                alpha,
                TestCombatant.Create("alpha2", "left", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 5),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "relay", "alpha", incomingCombatantId: "alpha2"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        var outgoing = result.State.GetCombatant("alpha");
        var incoming = result.State.GetCombatant("alpha2");

        Assert.Equal("alpha2", result.State.GetSide("left").ActiveCombatantId);

        // Incoming receives the transferable ClearOnSwitchOut token intact.
        Assert.True(incoming.HasToken("relay-focus"));
        Assert.Equal(2, incoming.GetToken("relay-focus")?.Stacks);
        Assert.False(incoming.HasToken("volatile-hex"));
        Assert.False(incoming.HasToken("persistent-mark"));

        // Outgoing has stat stages reset, volatile-hex cleared with event, relay-focus moved (not cleared), and persistent-mark preserved.
        Assert.Empty(outgoing.StatStages);
        Assert.False(outgoing.HasToken("relay-focus"));
        Assert.False(outgoing.HasToken("volatile-hex"));
        Assert.True(outgoing.HasToken("persistent-mark"));

        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.TokenCleared && m.SubjectId == "alpha" && m.DetailId == "volatile-hex");
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.TokenCleared && m.SubjectId == "alpha" && m.DetailId == "relay-focus");
    }

    private static RulesetDefinition CreatePolicyRules(SwitchOutCleanupPolicy policy)
    {
        return TestRules.BasicBuilder()
            .WithSwitchOutCleanupPolicy(policy)
            .AddToken(new TokenDefinition("volatile-hex", TokenScope.Combatant) { ClearOnSwitchOut = true })
            .Build();
    }

    private static TurnResult ExecuteVoluntarySwitch(RulesetDefinition rules)
    {
        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20)
            .AddToken("volatile-hex");
        alpha.ChangeStatStage("force", 2);

        var state = BattleState.Create(
            [
                alpha,
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 15),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        return new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechnique("beta", "jab", "gamma"));
    }

    private static int IndexOfEvent(IReadOnlyList<BattleEvent> events, Func<BattleEvent, bool> predicate)
    {
        for (var i = 0; i < events.Count; i++)
        {
            if (predicate(events[i]))
            {
                return i;
            }
        }

        return -1;
    }
}
