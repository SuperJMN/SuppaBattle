using SuppaBattle.Core;

namespace SuppaBattle.Tests;

/// <summary>
/// A <see cref="BattleEventKind.TraitActivated"/> event whose atom target resolves to no combatant is attributed the same
/// way as a token applied by the same effect: the owner of the effect source, else the combatant that planted the carrying
/// side or field token (when present in the battle), else the acting combatant.
/// </summary>
public sealed class TraitActivationAttributionTests
{
    private static RulesetDefinition Rules() => TestRules.BasicBuilder()
        .AddToken(new TokenDefinition("beacon-grid", TokenScope.Side)
        {
            Effects = [EffectAtom.ActivateTrait(EffectPhase.AfterAction)],
        })
        .AddToken(new TokenDefinition("beacon-field", TokenScope.Field)
        {
            Effects = [EffectAtom.ActivateTrait(EffectPhase.AfterAction)],
        })
        .Build();

    private static BattleState Duel() => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 30),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
        ],
        ["left", "right"]);

    private static IReadOnlyList<string?> ActivationSubjects(Action<BattleState> plant)
    {
        var state = Duel();
        plant(state);

        var result = new BattleEngine(Rules(), new SequenceRandomSource([0]))
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        return result.Messages.Where(m => m.Kind == BattleEventKind.TraitActivated).Select(m => m.SubjectId).ToList();
    }

    [Fact]
    public void Side_token_effect_activation_is_attributed_to_the_combatant_that_planted_the_side_token()
    {
        var subjects = ActivationSubjects(state => state.GetSide("left").Tokens.Add(new StateToken("beacon-grid", 1, null, "beta")));

        Assert.Equal(["beta"], subjects);
    }

    [Fact]
    public void Field_token_effect_activation_is_attributed_to_the_canonical_id_of_the_combatant_that_planted_the_field_token()
    {
        var subjects = ActivationSubjects(state => state.FieldTokens.Add(new StateToken("beacon-field", 1, null, "BETA")));

        Assert.Equal(["beta"], subjects);
    }

    [Fact]
    public void Side_token_effect_activation_planted_by_an_id_absent_from_the_battle_is_attributed_to_the_acting_combatant()
    {
        var subjects = ActivationSubjects(state => state.GetSide("left").Tokens.Add(new StateToken("beacon-grid", 1, null, "ghost")));

        Assert.Equal(["alpha"], subjects);
    }

    [Fact]
    public void Unowned_field_token_effect_activation_is_attributed_to_the_acting_combatant()
    {
        var subjects = ActivationSubjects(state => state.FieldTokens.Add(new StateToken("beacon-field")));

        Assert.Equal(["alpha"], subjects);
    }
}
