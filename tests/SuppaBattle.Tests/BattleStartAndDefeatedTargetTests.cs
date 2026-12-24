using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class BattleStartAndDefeatedTargetTests
{
    [Fact]
    public void StartBattle_fires_the_entry_effects_of_each_initial_active_combatant_once_from_fastest_to_slowest()
    {
        var engine = new BattleEngine(EntryRules(), new SequenceRandomSource([0]));
        var state = BattleState.Create(
            [
                TestCombatant.Create("slow", "left", ["neutral"], ["jab"], speed: 10, traitsBySlot: Menace),
                TestCombatant.Create("benched", "left", ["neutral"], ["jab"], speed: 99, traitsBySlot: Menace),
                TestCombatant.Create("fast", "right", ["neutral"], ["jab"], speed: 20, traitsBySlot: Menace),
            ],
            ["left", "right"]);

        var started = engine.StartBattle(state);

        Assert.Equal(
            ["fast", "slow"],
            started.Messages.Where(m => m.Kind == BattleEventKind.TraitActivated).Select(m => m.SubjectId));
        Assert.Equal(-1, started.State.GetCombatant("slow").GetStatStage("force"));
        Assert.Equal(-1, started.State.GetCombatant("fast").GetStatStage("force"));
        Assert.Equal(0, started.State.GetCombatant("benched").GetStatStage("force"));
        Assert.Equal(state.RoundNumber, started.State.RoundNumber);
        Assert.Equal(0, state.GetCombatant("slow").GetStatStage("force"));
    }

    [Theory]
    [InlineData(0, "left-lead")]
    [InlineData(1, "right-lead")]
    public void StartBattle_orders_equally_fast_combatants_with_the_random_source(int roll, string expectedFirst)
    {
        var engine = new BattleEngine(EntryRules(), new SequenceRandomSource([roll]));
        var state = BattleState.Create(
            [
                TestCombatant.Create("left-lead", "left", ["neutral"], ["jab"], speed: 10, traitsBySlot: Menace),
                TestCombatant.Create("right-lead", "right", ["neutral"], ["jab"], speed: 10, traitsBySlot: Menace),
            ],
            ["left", "right"]);

        var started = engine.StartBattle(state);

        Assert.Equal(expectedFirst, started.Messages.First(m => m.Kind == BattleEventKind.TraitActivated).SubjectId);
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(500, true)]
    public void A_combatant_defeated_by_a_hit_does_not_receive_the_tokens_or_stat_changes_that_follow_it(int health, bool survives)
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("numb", TokenScope.Combatant))
            .AddTechnique(new TechniqueDefinition("numbing-blow")
            {
                DisplayName = "Numbing Blow",
                CategoryId = "ranged",
                Power = 80,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "numb"),
                    EffectAtom.ModifyStatStage(EffectPhase.AfterAction, ActorSelector.Target, "force", FormulaExpression.Constant(-1)),
                ],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["numbing-blow"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: health, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "numbing-blow", "beta"));

        Assert.Equal(survives, !result.State.GetCombatant("beta").IsDefeated);
        Assert.Equal(survives, result.State.GetCombatant("beta").HasToken("numb"));
        Assert.Equal(survives, result.Messages.Any(m => m.Kind == BattleEventKind.TokenApplied));
        Assert.Equal(survives, result.Messages.Any(m => m.Kind == BattleEventKind.StatStageChanged));
    }

    [Fact]
    public void Technique_lock_blocks_every_technique_except_the_locked_one_while_its_trait_is_held()
    {
        var engine = new BattleEngine(LockRules(), new SequenceRandomSource([0]));
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab", "swipe"], traitsBySlot: new Dictionary<string, string> { ["equipment"] = "tether" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 500),
            ],
            ["left", "right"]);
        Assert.False(engine.IsBlockedByTechniqueLock(state, "alpha", "swipe"));

        var locked = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta")).State;
        var released = locked.Clone();
        engine.CreateOperations(released).ClearTraitSlot("alpha", "equipment");

        Assert.False(engine.IsBlockedByTechniqueLock(locked, "alpha", "jab"));
        Assert.True(engine.IsBlockedByTechniqueLock(locked, "alpha", "swipe"));
        Assert.False(engine.IsBlockedByTechniqueLock(released, "alpha", "swipe"));
    }

    private static Dictionary<string, string> Menace => new() { ["instinct"] = "menace" };

    private static RulesetDefinition EntryRules() => TestRules.BasicBuilder()
        .AddTraitSlot(new TraitSlotDefinition("instinct"))
        .AddTrait(new TraitDefinition("menace", "instinct")
        {
            Effects =
            [
                EffectAtom.ActivateTrait(EffectPhase.SwitchIn).When(GuardExpression.SourceOwnerIsTarget()),
                EffectAtom.ModifyStatStage(EffectPhase.SwitchIn, ActorSelector.OpponentActive, "force", FormulaExpression.Constant(-1))
                    .When(GuardExpression.SourceOwnerIsTarget()),
            ],
        })
        .Build();

    private static RulesetDefinition LockRules() => TestRules.BasicBuilder()
        .AddTraitSlot(new TraitSlotDefinition("equipment"))
        .AddTechnique(new TechniqueDefinition("swipe") { DisplayName = "Swipe", CategoryId = "ranged", Power = 10 })
        .AddTrait(new TraitDefinition("tether", "equipment")
        {
            Effects =
            [
                EffectAtom.FailAction(EffectPhase.BeforeAction, "tether.locked").When(GuardExpression.All(
                    GuardExpression.SourceOwnerIsUser(),
                    GuardExpression.TechniqueLockMismatch(ActorSelector.SourceOwner, "tether"))),
                EffectAtom.SetTechniqueLock(EffectPhase.AfterAction, ActorSelector.SourceOwner, "tether")
                    .When(GuardExpression.SourceOwnerIsUser()),
            ],
        })
        .Build();
}
