namespace SuppaBattle.Core;

public sealed class GuardExpression
{
    public GuardKind Kind { get; init; }

    public IReadOnlyList<GuardExpression> Children { get; init; } = [];

    public ActorSelector Actor { get; init; } = ActorSelector.Target;

    public string? TokenId { get; init; }

    public string? StatId { get; init; }

    public string? LockId { get; init; }

    public string? Tag { get; init; }

    public IReadOnlyCollection<string> CategoryIds { get; init; } = [];

    public int Numerator { get; init; } = 1;

    public int Denominator { get; init; } = 1;

    public static GuardExpression Always() => new() { Kind = GuardKind.Always };

    public static GuardExpression All(params GuardExpression[] children) => new() { Kind = GuardKind.All, Children = children };

    public static GuardExpression Any(params GuardExpression[] children) => new() { Kind = GuardKind.Any, Children = children };

    public static GuardExpression Not(GuardExpression child) => new() { Kind = GuardKind.Not, Children = [child] };

    public static GuardExpression SourceOwnerIsTarget() => new() { Kind = GuardKind.SourceOwnerIsTarget };

    public static GuardExpression SourceOwnerIsUser() => new() { Kind = GuardKind.SourceOwnerIsUser };

    public static GuardExpression SourceSideIsTargetSide() => new() { Kind = GuardKind.SourceSideIsTargetSide };

    public static GuardExpression TechniqueHasTag(string tag) => new() { Kind = GuardKind.TechniqueHasTag, Tag = tag };

    public static GuardExpression TechniqueCategoryIs(IReadOnlyCollection<string> categoryIds) =>
        new() { Kind = GuardKind.TechniqueCategoryIs, CategoryIds = categoryIds.ToArray() };

    public static GuardExpression TechniqueAffinityIs(IReadOnlyCollection<string> affinityIds) =>
        new() { Kind = GuardKind.TechniqueAffinityIs, CategoryIds = affinityIds.ToArray() };

    public static GuardExpression TargetAlreadyActed() => new() { Kind = GuardKind.TargetAlreadyActed };

    public static GuardExpression TargetPlannedCategoryIs(IReadOnlyCollection<string> categoryIds) =>
        new() { Kind = GuardKind.TargetPlannedCategoryIs, CategoryIds = categoryIds.ToArray() };

    public static GuardExpression ActorHasAffinityTag(ActorSelector actor, string tag) =>
        new() { Kind = GuardKind.ActorHasAffinityTag, Actor = actor, Tag = tag };

    public static GuardExpression ActorHasToken(ActorSelector actor, string tokenId) =>
        new() { Kind = GuardKind.ActorHasToken, Actor = actor, TokenId = tokenId };

    public static GuardExpression ActorHasTokenTag(ActorSelector actor, string tag) =>
        new() { Kind = GuardKind.ActorHasTokenTag, Actor = actor, Tag = tag };

    public static GuardExpression ActorHasTraitTag(ActorSelector actor, string tag) =>
        new() { Kind = GuardKind.ActorHasTraitTag, Actor = actor, Tag = tag };

    public static GuardExpression ActorHealthAtOrBelowFraction(ActorSelector actor, int numerator, int denominator) =>
        new()
        {
            Kind = GuardKind.ActorHealthAtOrBelowFraction,
            Actor = actor,
            Numerator = numerator,
            Denominator = denominator,
        };

    public static GuardExpression ActorHealthAtOrAboveFraction(ActorSelector actor, int numerator, int denominator) =>
        new()
        {
            Kind = GuardKind.ActorHealthAtOrAboveFraction,
            Actor = actor,
            Numerator = numerator,
            Denominator = denominator,
        };

    public static GuardExpression ActorReceivedTokenThisAction(ActorSelector actor, string tokenId) =>
        new() { Kind = GuardKind.ActorReceivedTokenThisAction, Actor = actor, TokenId = tokenId };

    public static GuardExpression ActorHadStatStageLoweredThisAction(ActorSelector actor, string? statId = null) =>
        new() { Kind = GuardKind.ActorHadStatStageLoweredThisAction, Actor = actor, StatId = statId };

    public static GuardExpression FieldHasToken(string tokenId) =>
        new() { Kind = GuardKind.ActorHasToken, Actor = ActorSelector.Field, TokenId = tokenId };

    public static GuardExpression ActiveTraitHasTag(string tag) => new() { Kind = GuardKind.ActiveTraitHasTag, Tag = tag };

    public static GuardExpression ActionHit() => new() { Kind = GuardKind.ActionHit };

    public static GuardExpression DamageDealt() => new() { Kind = GuardKind.DamageDealt };

    public static GuardExpression IsSwitchAction() => new() { Kind = GuardKind.IsSwitchAction };

    public static GuardExpression IsContinuationRelease() => new() { Kind = GuardKind.IsContinuationRelease };

    public static GuardExpression TechniqueLockMismatch(ActorSelector actor, string lockId) =>
        new() { Kind = GuardKind.TechniqueLockMismatch, Actor = actor, LockId = lockId };
}

public enum GuardKind
{
    Always,
    All,
    Any,
    Not,
    SourceOwnerIsTarget,
    SourceOwnerIsUser,
    SourceSideIsTargetSide,
    TechniqueHasTag,
    TechniqueCategoryIs,
    TechniqueAffinityIs,
    TargetAlreadyActed,
    TargetPlannedCategoryIs,
    ActorHasAffinityTag,
    ActorHasToken,
    ActorHasTokenTag,
    ActorHasTraitTag,
    ActorHealthAtOrBelowFraction,
    ActorHealthAtOrAboveFraction,
    ActorReceivedTokenThisAction,
    ActorHadStatStageLoweredThisAction,
    ActiveTraitHasTag,
    ActionHit,
    DamageDealt,
    IsSwitchAction,
    IsContinuationRelease,
    TechniqueLockMismatch,
}

public sealed class FormulaExpression
{
    public FormulaKind Kind { get; init; }

    public decimal Value { get; init; }

    public ActorSelector Actor { get; init; }

    public string? TokenId { get; init; }

    public FormulaExpression? Left { get; init; }

    public FormulaExpression? Right { get; init; }

    public IReadOnlyList<WeightedFormulaChoice> Choices { get; init; } = [];

    public static FormulaExpression Constant(decimal value) => new() { Kind = FormulaKind.Constant, Value = value };

    public static FormulaExpression MaxHealth(ActorSelector actor) => new() { Kind = FormulaKind.MaxHealth, Actor = actor };

    public static FormulaExpression TokenStacks(ActorSelector actor, string tokenId) =>
        new() { Kind = FormulaKind.TokenStacks, Actor = actor, TokenId = tokenId };

    public static FormulaExpression Divide(FormulaExpression left, FormulaExpression right) =>
        new() { Kind = FormulaKind.Divide, Left = left, Right = right };

    public static FormulaExpression Pow(FormulaExpression left, FormulaExpression right) =>
        new() { Kind = FormulaKind.Pow, Left = left, Right = right };

    public static FormulaExpression Max(FormulaExpression left, FormulaExpression right) =>
        new() { Kind = FormulaKind.Max, Left = left, Right = right };

    public static FormulaExpression DamageDealt() => new() { Kind = FormulaKind.DamageDealt };

    public static FormulaExpression WeightedRandom(params WeightedFormulaChoice[] choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Length == 0)
        {
            throw new ArgumentException("At least one weighted formula choice is required.", nameof(choices));
        }

        if (choices.Any(choice => choice.Weight <= 0))
        {
            throw new ArgumentException("Weighted formula choices must have positive weights.", nameof(choices));
        }

        return new FormulaExpression { Kind = FormulaKind.WeightedRandom, Choices = choices.ToArray() };
    }
}

public sealed record WeightedFormulaChoice(decimal Value, int Weight);

public enum FormulaKind
{
    Constant,
    MaxHealth,
    TokenStacks,
    Divide,
    Pow,
    Max,
    DamageDealt,
    WeightedRandom,
}
