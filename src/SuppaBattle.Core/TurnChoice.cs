namespace SuppaBattle.Core;

public sealed record TurnChoice(
    TurnChoiceKind Kind,
    string UserId,
    string? TechniqueId = null,
    string? TargetId = null,
    string? IncomingCombatantId = null,
    string? TargetSideId = null)
{
    public static TurnChoice UseTechnique(string userId, string techniqueId, string targetId, string? incomingCombatantId = null)
    {
        return new TurnChoice(TurnChoiceKind.UseTechnique, userId, techniqueId, targetId, incomingCombatantId);
    }

    public static TurnChoice UseTechniqueAgainstSide(string userId, string techniqueId, string targetSideId, string? incomingCombatantId = null)
    {
        return new TurnChoice(TurnChoiceKind.UseTechnique, userId, techniqueId, TargetId: null, incomingCombatantId, targetSideId);
    }

    public static TurnChoice Switch(string userId, string incomingCombatantId)
    {
        return new TurnChoice(TurnChoiceKind.Switch, userId, IncomingCombatantId: incomingCombatantId);
    }
}

public enum TurnChoiceKind
{
    UseTechnique,
    Switch,
}

public sealed record TurnResult(
    BattleState State,
    IReadOnlyList<BattleEvent> Messages,
    IReadOnlyList<CalculationTrace> Calculations);
