using SuppaBattle.Core;

namespace SuppaBattle.Tests;

/// <summary>
/// A <see cref="ActorSelector.TokenSource"/> selector resolves the combatant that planted the carrying token through the
/// battle's canonical ids, and resolves to no combatant (instead of aborting the round) when the planter id is not a
/// combatant of the battle, e.g. in a state built or restored by a host.
/// </summary>
public sealed class TokenSourceSelectorTests
{
    private static RulesetDefinition Rules() => TestRules.BasicBuilder()
        .AddTechnique(new TechniqueDefinition("rest")
        {
            DisplayName = "Rest",
            CategoryId = "utility",
            Accuracy = 100,
        })
        .AddToken(new TokenDefinition("drain-mark", TokenScope.Combatant)
        {
            Effects =
            [
                EffectAtom.DealDamage(EffectPhase.EndRound, ActorSelector.SourceOwner, FormulaExpression.Constant(10))
                    .When(GuardExpression.SourceOwnerIsUser()),
                EffectAtom.Heal(EffectPhase.EndRound, ActorSelector.TokenSource, FormulaExpression.Constant(6))
                    .When(GuardExpression.SourceOwnerIsUser()),
            ],
        })
        .AddToken(new TokenDefinition("snare-grid", TokenScope.Side)
        {
            Effects =
            [
                EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(10)),
                EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.TokenSource, FormulaExpression.Constant(7)),
            ],
        })
        .AddToken(new TokenDefinition("static-field", TokenScope.Field)
        {
            Effects =
            [
                EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(10)),
                EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.TokenSource, FormulaExpression.Constant(7)),
            ],
        })
        .AddToken(new TokenDefinition("echo-field", TokenScope.Field)
        {
            Effects =
            [
                EffectAtom.DealDamage(
                    EffectPhase.AfterAction,
                    ActorSelector.Target,
                    FormulaExpression.Add(
                        FormulaExpression.Constant(4),
                        FormulaExpression.MaxHealth(ActorSelector.TokenSource))),
            ],
        })
        .Build();

    private static BattleState Duel()
    {
        var beta = TestCombatant.Create("beta", "right", ["neutral"], ["rest"], health: 100, speed: 10);
        beta.ApplyDamage(50);
        return BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["rest"], health: 100, speed: 30),
                beta,
            ],
            ["left", "right"]);
    }

    private static BattleState RestRound(Action<BattleState> plant)
    {
        var state = Duel();
        plant(state);

        return new BattleEngine(Rules(), new SequenceRandomSource([0]))
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "rest", "beta"))
            .State;
    }

    private static (decimal Alpha, decimal Beta) Health(BattleState state) =>
        (state.GetCombatant("alpha").CurrentHealth, state.GetCombatant("beta").CurrentHealth);

    [Fact]
    public void Combatant_token_planted_by_an_id_absent_from_the_battle_still_damages_its_holder_and_heals_no_one()
    {
        var state = RestRound(s => s.GetCombatant("alpha").Tokens.Add(new StateToken("drain-mark", 1, null, "ghost")));

        Assert.Equal((90m, 50m), Health(state));
    }

    [Fact]
    public void Combatant_token_heals_the_planter_resolved_through_its_canonical_id_written_in_another_case()
    {
        var state = RestRound(s => s.GetCombatant("alpha").Tokens.Add(new StateToken("drain-mark", 1, null, " BETA ")));

        Assert.Equal((90m, 56m), Health(state));
    }

    [Fact]
    public void Side_token_planted_by_an_id_absent_from_the_battle_skips_its_token_source_damage_and_keeps_its_other_effects()
    {
        var state = RestRound(s => s.GetSide("left").Tokens.Add(new StateToken("snare-grid", 1, null, "ghost")));

        Assert.Equal((100m, 40m), Health(state));
    }

    [Fact]
    public void Side_token_deals_its_token_source_damage_to_the_combatant_that_planted_it()
    {
        var state = RestRound(s => s.GetSide("left").Tokens.Add(new StateToken("snare-grid", 1, null, "alpha")));

        Assert.Equal((93m, 40m), Health(state));
    }

    [Fact]
    public void Field_token_planted_by_an_id_absent_from_the_battle_skips_its_token_source_damage_and_keeps_its_other_effects()
    {
        var state = RestRound(s => s.FieldTokens.Add(new StateToken("static-field", 1, null, "ghost")));

        Assert.Equal((100m, 40m), Health(state));
    }

    [Fact]
    public void Field_token_deals_its_token_source_damage_to_the_combatant_that_planted_it()
    {
        var state = RestRound(s => s.FieldTokens.Add(new StateToken("static-field", 1, null, "alpha")));

        Assert.Equal((93m, 40m), Health(state));
    }

    [Fact]
    public void Formula_reading_the_token_source_reads_the_combatant_that_planted_the_token()
    {
        var state = RestRound(s => s.FieldTokens.Add(new StateToken("echo-field", 1, null, "alpha")));

        Assert.Equal((100m, 0m), Health(state));
    }

    [Fact]
    public void Formula_reading_the_token_source_of_a_token_planted_by_an_id_absent_from_the_battle_evaluates_to_zero()
    {
        var state = RestRound(s => s.FieldTokens.Add(new StateToken("echo-field", 1, null, "ghost")));

        Assert.Equal((100m, 46m), Health(state));
    }
}
