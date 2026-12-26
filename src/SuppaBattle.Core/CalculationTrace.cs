namespace SuppaBattle.Core;

public sealed record CalculationTrace(
    CalculationKind Kind,
    string SubjectId,
    string? TargetId,
    string? SourceId,
    decimal BaseValue,
    decimal FinalValue,
    IReadOnlyList<CalculationModifier> Modifiers,
    int? HitNumber = null);

public sealed record CalculationModifier(
    string Label,
    decimal PreviousValue,
    decimal ResultValue,
    decimal? Operand = null)
{
    public IReadOnlyList<CalculationModifierFactor> Factors { get; init; } = [];
}

public sealed record CalculationModifierFactor(
    string Id,
    decimal Operand);

public enum CalculationKind
{
    Priority,
    ActionStat,
    Accuracy,
    Damage,
}
