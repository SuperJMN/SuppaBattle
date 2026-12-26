using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class CombatantEligibilityAndBenchTickingTests
{
    [Fact]
    public void Benched_combatant_trait_and_token_effects_do_not_trigger_in_combat_or_end_round_by_default()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("bench-amplifier", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(2m), "bench-amplifier"),
                ],
            })
            .AddToken(new TokenDefinition("ambient-drain", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.SourceOwner, FormulaExpression.Constant(15)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    force: 20,
                    guard: 20,
                    speed: 15,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "bench-amplifier" })
                    .AddToken("ambient-drain"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(80, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(80, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(100, result.State.GetCombatant("gamma").CurrentHealth);
    }

    [Fact]
    public void Defeated_combatant_effects_and_field_end_round_effects_do_not_trigger_after_defeat_by_default()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("thorn-counter", "passive")
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterHit, ActorSelector.User, FormulaExpression.Constant(25))
                        .When(GuardExpression.SourceOwnerIsTarget()),
                    EffectAtom.ActivateTrait(EffectPhase.EndRound),
                ],
            })
            .AddToken(new TokenDefinition("residual-pulse", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.OpponentActive, FormulaExpression.Constant(12)),
                ],
            })
            .AddToken(new TokenDefinition("storm-mark", TokenScope.Combatant))
            .AddToken(new TokenDefinition("acid-storm", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.User, FormulaExpression.Constant(10)),
                    EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.User, "storm-mark"),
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

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["heavy-blow"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 60,
                    force: 20,
                    guard: 20,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "thorn-counter" })
                    .AddToken("residual-pulse"),
            ],
            ["left", "right"])
            .AddFieldToken("acid-storm");

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy-blow", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.True(result.State.GetCombatant("beta").IsDefeated);
        Assert.Equal(90, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.True(result.State.GetCombatant("alpha").HasToken("storm-mark"));
        Assert.False(result.State.GetCombatant("beta").HasToken("storm-mark"));
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "beta");
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.DamageApplied && m.SubjectId == "beta" && m.SourceId == "acid-storm");
    }

    [Fact]
    public void Switch_phases_preserve_incoming_and_outgoing_participants_while_excluding_unrelated_benched_combatants()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("exit-signal", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchOut),
                ],
            })
            .AddTrait(new TraitDefinition("entry-signal", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchIn),
                ],
            })
            .AddTrait(new TraitDefinition("bench-observer", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchOut),
                    EffectAtom.ActivateTrait(EffectPhase.SwitchIn),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "exit-signal" }),
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-signal" }),
                TestCombatant.Create(
                    "delta",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "bench-observer" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechnique("beta", "jab", "gamma"));

        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "alpha" && m.SourceId == "exit-signal");
        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "gamma" && m.SourceId == "entry-signal");
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SubjectId == "delta");
    }

    [Fact]
    public void TriggerWhileBenched_allows_living_bench_effects_once_per_round_without_field_tokens_and_stops_when_defeated()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("reserve-mentor", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(1.5m), "reserve-mentor")
                        .WithTriggerWhileBenched(),
                    EffectAtom.Heal(EffectPhase.EndRound, ActorSelector.User, FormulaExpression.Constant(10))
                        .WithTriggerWhileBenched(),
                ],
            })
            .AddToken(new TokenDefinition("dust-storm", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.User, FormulaExpression.Constant(5)),
                ],
            })
            .Build();

        var gamma = TestCombatant.Create(
            "gamma",
            "left",
            ["neutral"],
            ["jab"],
            health: 100,
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "reserve-mentor" });
        gamma.ApplyDamage(40);

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 20),
                gamma,
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("dust-storm");

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var livingRound = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(65, livingRound.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(70, livingRound.State.GetCombatant("gamma").CurrentHealth);
        Assert.DoesNotContain(livingRound.Messages, m => m.Kind == BattleEventKind.DamageApplied && m.SubjectId == "gamma" && m.SourceId == "dust-storm");

        var defeatedGammaState = state.Clone();
        defeatedGammaState.GetCombatant("gamma").Defeat();

        var defeatedRound = engine.ExecuteRound(
            defeatedGammaState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(75, defeatedRound.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(0, defeatedRound.State.GetCombatant("gamma").CurrentHealth);
    }

    [Fact]
    public void TriggerWhileDefeated_allows_defeated_active_aftermath_and_stops_after_replacement()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("final-burst", "passive")
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterHit, ActorSelector.User, FormulaExpression.Constant(15))
                        .When(GuardExpression.SourceOwnerIsTarget())
                        .WithTriggerWhileDefeated(),
                    EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.OpponentActive, FormulaExpression.Constant(7))
                        .WithTriggerWhileDefeated(),
                ],
            })
            .AddToken(new TokenDefinition("chill-mark", TokenScope.Combatant))
            .AddToken(new TokenDefinition("frost-storm", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.User, FormulaExpression.Constant(5)),
                    EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.User, "chill-mark"),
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

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["heavy-blow", "jab"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 60,
                    force: 20,
                    guard: 20,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "final-burst" }),
                TestCombatant.Create("delta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("frost-storm");

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var defeatRound = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy-blow", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        // alpha takes 15 from final-burst AfterHit + 5 from frost-storm + 7 from final-burst EndRound = 27 total.
        Assert.Equal(73, defeatRound.State.GetCombatant("alpha").CurrentHealth);
        Assert.True(defeatRound.State.GetCombatant("alpha").HasToken("chill-mark"));
        Assert.False(defeatRound.State.GetCombatant("beta").HasToken("chill-mark"));
        Assert.DoesNotContain(defeatRound.Messages, m => m.Kind == BattleEventKind.DamageApplied && m.SubjectId == "beta" && m.SourceId == "frost-storm");

        var replaced = engine.ReplaceDefeatedActiveCombatant(defeatRound.State, "right", "delta");
        var nextRound = engine.ExecuteRound(
            replaced.State,
            TurnChoice.UseTechnique("alpha", "jab", "delta"),
            TurnChoice.UseTechnique("delta", "jab", "alpha"));

        // alpha takes 20 from delta's jab + 5 from frost-storm = 25 total; benched defeated beta does NOT trigger final-burst again.
        Assert.Equal(48, nextRound.State.GetCombatant("alpha").CurrentHealth);
    }

    [Fact]
    public void TriggerWhileBenched_and_TriggerWhileDefeated_together_allow_defeated_bench_end_round_effect_once()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("echoing-vow", "passive")
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.OpponentActive, FormulaExpression.Constant(9))
                        .WithTriggerWhileBenched()
                        .WithTriggerWhileDefeated(),
                ],
            })
            .Build();

        var gamma = TestCombatant.Create(
            "gamma",
            "left",
            ["neutral"],
            ["jab"],
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "echoing-vow" });
        gamma.Defeat();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 20),
                gamma,
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        // beta takes 20 from jab + 9 once from defeated benched gamma's echoing-vow.
        Assert.Equal(71, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Combatant_token_application_blockers_protect_living_benched_recipients_and_skip_defeated_unless_opted_in()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddToken(new TokenDefinition("mark", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddTrait(new TraitDefinition("exit-marker", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.SwitchOut, ActorSelector.Incoming, "mark"),
                ],
            })
            .AddTrait(new TraitDefinition("defeated-marker", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.SourceOwner, "mark")
                        .WithTriggerWhileBenched()
                        .WithTriggerWhileDefeated(),
                ],
            })
            .AddTrait(new TraitDefinition("living-ward", "equipment")
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.SwitchOut, ActorSelector.SourceOwner, "affliction"),
                    EffectAtom.BlockTokenApplication(EffectPhase.EndRound, ActorSelector.SourceOwner, "affliction"),
                ],
            })
            .AddTrait(new TraitDefinition("afterlife-ward", "equipment")
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.EndRound, ActorSelector.SourceOwner, "affliction")
                        .WithTriggerWhileDefeated(),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // A living benched recipient (Incoming during SwitchOut) is still protected by its own blocker.
        var switchOutState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "exit-marker" }),
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "living-ward" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var switchOutResult = engine.ExecuteRound(
            switchOutState,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechnique("beta", "jab", "gamma"));

        Assert.False(switchOutResult.State.GetCombatant("gamma").HasToken("mark"));
        Assert.Contains(switchOutResult.Messages, m => m.Kind == BattleEventKind.TokenApplicationBlocked && m.SubjectId == "gamma" && m.DetailId == "mark");

        // A defeated recipient's default blocker does NOT block.
        var defeatedDefaultWard = TestCombatant.Create(
            "gamma",
            "left",
            ["neutral"],
            ["jab"],
            traitsBySlot: new Dictionary<string, string>
            {
                ["passive"] = "defeated-marker",
                ["equipment"] = "living-ward",
            });
        defeatedDefaultWard.Defeat();

        var defeatedDefaultState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                defeatedDefaultWard,
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var defeatedDefaultResult = engine.ExecuteRound(
            defeatedDefaultState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.True(defeatedDefaultResult.State.GetCombatant("gamma").HasToken("mark"));

        // A defeated recipient's blocker WITH TriggerWhileDefeated DOES block.
        var defeatedOptInWard = TestCombatant.Create(
            "gamma",
            "left",
            ["neutral"],
            ["jab"],
            traitsBySlot: new Dictionary<string, string>
            {
                ["passive"] = "defeated-marker",
                ["equipment"] = "afterlife-ward",
            });
        defeatedOptInWard.Defeat();

        var defeatedOptInState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                defeatedOptInWard,
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var defeatedOptInResult = engine.ExecuteRound(
            defeatedOptInState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.False(defeatedOptInResult.State.GetCombatant("gamma").HasToken("mark"));
        Assert.Contains(defeatedOptInResult.Messages, m => m.Kind == BattleEventKind.TokenApplicationBlocked && m.SubjectId == "gamma" && m.DetailId == "mark");
    }

    [Fact]
    public void EndRound_force_switch_runs_field_end_round_effects_for_the_newly_active_replacement()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("storm-mark", TokenScope.Combatant))
            .AddToken(new TokenDefinition("gale-field", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.User, "storm-mark"),
                ],
            })
            .AddTrait(new TraitDefinition("end-round-ejector", "passive")
            {
                Effects =
                [
                    EffectAtom.ForceSwitch(EffectPhase.EndRound, ActorSelector.OpponentActive)
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "end-round-ejector" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create("delta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("gale-field");

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal("delta", result.State.GetSide("right").ActiveCombatantId);
        Assert.True(result.State.GetCombatant("alpha").HasToken("storm-mark"));
        Assert.True(result.State.GetCombatant("delta").HasToken("storm-mark"));
        Assert.False(result.State.GetCombatant("beta").HasToken("storm-mark"));
    }

    [Fact]
    public void Timed_combatant_tokens_pause_on_bench_and_resume_when_switched_back_in()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("focus-stance", TokenScope.Combatant))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20)
                    .AddToken("focus-stance", duration: 2),
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // Round 1: alpha active -> ticks from 0 to 1.
        var round1 = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(1, round1.State.GetCombatant("alpha").GetToken("focus-stance")?.RoundsActive);

        // Round 2: alpha switches to gamma -> alpha ends round benched -> stays at 1.
        var round2 = engine.ExecuteRound(
            round1.State,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechnique("beta", "jab", "gamma"));
        Assert.Equal(1, round2.State.GetCombatant("alpha").GetToken("focus-stance")?.RoundsActive);

        // Round 3: gamma stays active -> alpha stays benched -> still at 1.
        var round3 = engine.ExecuteRound(
            round2.State,
            TurnChoice.UseTechnique("gamma", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "gamma"));
        Assert.Equal(1, round3.State.GetCombatant("alpha").GetToken("focus-stance")?.RoundsActive);

        // Round 4: gamma switches back to alpha -> alpha ends round active -> ticks to 2 and expires.
        var round4 = engine.ExecuteRound(
            round3.State,
            TurnChoice.Switch("gamma", "alpha"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.False(round4.State.GetCombatant("alpha").HasToken("focus-stance"));
    }

    [Fact]
    public void TickTokens_respects_TickWhileBenched_skips_defeated_combatants_and_ticks_side_and_field_tokens()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("active-timer", TokenScope.Combatant))
            .AddToken(new TokenDefinition("bench-timer", TokenScope.Combatant) { TickWhileBenched = true })
            .AddToken(new TokenDefinition("side-veil", TokenScope.Side))
            .AddToken(new TokenDefinition("field-mist", TokenScope.Field))
            .AddTechnique(new TechniqueDefinition("heavy-blow")
            {
                DisplayName = "Heavy Blow",
                CategoryId = "melee",
                Power = 120,
                Accuracy = 100,
            })
            .Build();

        var defeatedReserve = TestCombatant.Create("delta", "left", ["neutral"], ["jab"])
            .AddToken("bench-timer", duration: 1);
        defeatedReserve.Defeat();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["heavy-blow", "jab"], health: 100, speed: 20),
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], health: 100, speed: 15)
                    .AddToken("active-timer", duration: 2)
                    .AddToken("bench-timer", duration: 2),
                defeatedReserve,
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 60, speed: 10)
                    .AddToken("active-timer", duration: 1)
                    .AddToken("bench-timer", duration: 1),
            ],
            ["left", "right"])
            .AddFieldToken("field-mist", duration: 1);
        state.GetSide("left").Tokens.Add(new StateToken("side-veil", duration: 1));

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // Round 1: alpha defeats active beta; gamma is benched & living; delta is benched & defeated.
        var round1 = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy-blow", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        // Benched living gamma ticks only TickWhileBenched token.
        Assert.Equal(0, round1.State.GetCombatant("gamma").GetToken("active-timer")?.RoundsActive);
        Assert.Equal(1, round1.State.GetCombatant("gamma").GetToken("bench-timer")?.RoundsActive);

        // Defeated benched delta and defeated active beta do NOT tick any tokens.
        Assert.Equal(0, round1.State.GetCombatant("delta").GetToken("bench-timer")?.RoundsActive);
        Assert.Equal(0, round1.State.GetCombatant("beta").GetToken("active-timer")?.RoundsActive);
        Assert.Equal(0, round1.State.GetCombatant("beta").GetToken("bench-timer")?.RoundsActive);

        // Side and field tokens tick and expire as before.
        Assert.False(round1.State.GetSide("left").HasToken("side-veil"));
        Assert.Empty(round1.State.FieldTokens);

        // Round 2: gamma's bench-timer expires on the bench while active-timer remains paused at 0.
        var round2 = engine.ExecuteRound(
            round1.State,
            TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.False(round2.State.GetCombatant("gamma").HasToken("bench-timer"));
        Assert.Equal(0, round2.State.GetCombatant("gamma").GetToken("active-timer")?.RoundsActive);
        Assert.Equal(0, round2.State.GetCombatant("delta").GetToken("bench-timer")?.RoundsActive);
    }
}
