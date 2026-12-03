namespace SuppaBattle.Core;

internal enum CombatantEffectScope
{
    EligibleWithOptIns,
    ActiveLivingOnly,
}

internal static class CombatantEligibility
{
    public static bool IsActiveLiving(BattleState state, CombatantState combatant) =>
        state.IsActiveCombatant(combatant.Id) && !combatant.IsDefeated;

    public static bool CanTriggerEffect(
        BattleState state,
        CombatantState combatant,
        EffectPhase phase,
        RuleExecutionContext context,
        EffectAtom atom,
        CombatantEffectScope scope = CombatantEffectScope.EligibleWithOptIns)
    {
        if (scope == CombatantEffectScope.ActiveLivingOnly)
        {
            return IsActiveLiving(state, combatant);
        }

        // Preserve SwitchOut (outgoing User) and SwitchIn (Incoming) participants even if
        // a switch flow evaluates those phases before or after active-slot mutation.
        var isActive = state.IsActiveCombatant(combatant.Id);
        var isSwitchParticipant =
            (phase == EffectPhase.SwitchOut && string.Equals(combatant.Id, context.User.Id, StringComparison.OrdinalIgnoreCase)) ||
            (phase == EffectPhase.SwitchIn && context.Incoming is not null && string.Equals(combatant.Id, context.Incoming.Id, StringComparison.OrdinalIgnoreCase));

        return (isActive || isSwitchParticipant || atom.TriggerWhileBenched) &&
               (!combatant.IsDefeated || atom.TriggerWhileDefeated);
    }

    public static bool CanTriggerRecipientInterception(CombatantState recipient, EffectAtom atom) =>
        !recipient.IsDefeated || atom.TriggerWhileDefeated;

    public static bool CanTickCombatantToken(
        BattleState state,
        RulesetDefinition ruleset,
        CombatantState combatant,
        StateToken token)
    {
        if (combatant.IsDefeated)
        {
            return false;
        }

        return state.IsActiveCombatant(combatant.Id) ||
               ruleset.FindToken(token.Id)?.TickWhileBenched == true;
    }
}
