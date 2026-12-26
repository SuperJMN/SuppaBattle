namespace SuppaBattle.Core;

/// <summary>
/// The power-damage gate: the single decision site shared by battle resolution
/// (<c>BattleEngine.EffectiveDealsDamage</c>), the declared <see cref="TechniqueDefinition.DealsDamage"/> /
/// <see cref="TechniqueDefinition.StrikesOpponent"/> signals, and the content validator through
/// <see cref="TechniqueDefinition.DealsDamage"/>.
/// </summary>
internal static class PowerDamageGate
{
    /// <summary>Whether a technique category never deals base-power damage, whatever its power.</summary>
    internal static bool CategoryExcludesPowerDamage(string? categoryId)
    {
        return string.Equals(categoryId, "utility", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether the given base power, in the given category, runs the power-damage step.</summary>
    internal static bool PowerOpensDamageGate(int power, string? categoryId)
    {
        return power > 0 && !CategoryExcludesPowerDamage(categoryId);
    }

    /// <summary>
    /// Whether a technique's effects in <paramref name="phase"/> run before the power-damage gate is evaluated:
    /// <see cref="EffectPhase.BeforeAction"/> in <c>BattleEngine.ExecuteAction</c>, then
    /// <see cref="EffectPhase.BeforeAccuracy"/> at the start of <c>BattleEngine.ExecuteUsedTechnique</c>. Keep it in step
    /// with those methods when reordering phases.
    /// </summary>
    internal static bool RunsBeforePowerDamageGate(EffectPhase phase)
    {
        return phase is EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy;
    }
}
