namespace SuppaBattle.Core;

public sealed class GuardExpression
{
    public GuardKind Kind { get; init; }

    public IReadOnlyList<GuardExpression> Children { get; init; } = [];

    public ActorSelector Actor { get; init; } = ActorSelector.Target;

    public string? TokenId { get; init; }

    public string? StatId { get; init; }

    public string? LockId { get; init; }

    public string? PropertyKey { get; init; }

    public PropertyValue? PropertyValue { get; init; }

    public string? Tag { get; init; }

    public string? AffinityId { get; init; }

    public string? TraitSlotId { get; init; }

    public string? TraitId { get; init; }

    public string? CategoryId { get; init; }

    public string? TechniqueId { get; init; }

    public FormulaExpression? Left { get; init; }

    public FormulaExpression? Right { get; init; }

    public FormulaComparisonOperator ComparisonOperator { get; init; }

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

    public static GuardExpression PropertyEquals(
        ActorSelector actor,
        string key,
        PropertyValue value,
        string? tokenId = null) =>
        new()
        {
            Kind = GuardKind.PropertyEquals,
            Actor = actor,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            PropertyValue = value,
            TokenId = tokenId is null ? null : RulesetDefinition.RequireId(tokenId, nameof(tokenId)),
        };

    public static GuardExpression TechniquePropertyEquals(string key, PropertyValue value) =>
        new()
        {
            Kind = GuardKind.TechniquePropertyEquals,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            PropertyValue = value,
        };

    public static GuardExpression TraitPropertyEquals(string key, PropertyValue value) =>
        new()
        {
            Kind = GuardKind.TraitPropertyEquals,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            PropertyValue = value,
        };

    public static GuardExpression CompareFormula(
        FormulaExpression left,
        FormulaComparisonOperator comparison,
        FormulaExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (!Enum.IsDefined(comparison))
        {
            throw new ArgumentOutOfRangeException(nameof(comparison), comparison, "Formula comparison operator is not defined.");
        }

        return new GuardExpression
        {
            Kind = GuardKind.CompareFormula,
            Left = left,
            ComparisonOperator = comparison,
            Right = right,
        };
    }

    public static GuardExpression ActorHasAffinity(ActorSelector actor, string affinityId) =>
        new()
        {
            Kind = GuardKind.ActorHasAffinity,
            Actor = FormulaExpression.RequireCombatantSelector(actor, nameof(actor)),
            AffinityId = RulesetDefinition.RequireId(affinityId, nameof(affinityId)),
        };

    public static GuardExpression ActorHasTraitInSlot(ActorSelector actor, string slotId, string? traitId = null) =>
        new()
        {
            Kind = GuardKind.ActorHasTraitInSlot,
            Actor = FormulaExpression.RequireCombatantSelector(actor, nameof(actor)),
            TraitSlotId = RulesetDefinition.RequireId(slotId, nameof(slotId)),
            TraitId = traitId is null ? null : RulesetDefinition.RequireId(traitId, nameof(traitId)),
        };

    public static GuardExpression UserSharesTechniqueAffinity() =>
        new() { Kind = GuardKind.UserSharesTechniqueAffinity };

    public static GuardExpression ActorTookDamageThisTurn(ActorSelector actor, string? categoryId = null) =>
        new()
        {
            Kind = GuardKind.ActorTookDamageThisTurn,
            Actor = FormulaExpression.RequireCombatantSelector(actor, nameof(actor)),
            CategoryId = categoryId is null ? null : RulesetDefinition.RequireId(categoryId, nameof(categoryId)),
        };

    public static GuardExpression LastTechniqueIs(ActorSelector actor, string techniqueId) =>
        new()
        {
            Kind = GuardKind.LastTechniqueIs,
            Actor = FormulaExpression.RequireCombatantSelector(actor, nameof(actor)),
            TechniqueId = RulesetDefinition.RequireId(techniqueId, nameof(techniqueId)),
        };

    public static GuardExpression DamageHasSourceTag(string tag) =>
        new()
        {
            Kind = GuardKind.DamageHasSourceTag,
            Tag = RulesetDefinition.RequireId(tag, nameof(tag)),
        };

    public static GuardExpression ProposedStatIs(string statId) =>
        new()
        {
            Kind = GuardKind.ProposedStatIs,
            StatId = RulesetDefinition.RequireId(statId, nameof(statId)),
        };

    public static GuardExpression EventTokenIs(string tokenId) =>
        new()
        {
            Kind = GuardKind.EventTokenIs,
            TokenId = RulesetDefinition.RequireId(tokenId, nameof(tokenId)),
        };

    public static GuardExpression EventTokenHasTag(string tag) =>
        new()
        {
            Kind = GuardKind.EventTokenHasTag,
            Tag = RulesetDefinition.RequireId(tag, nameof(tag)),
        };
}

public enum FormulaComparisonOperator
{
    LessThan,
    LessThanOrEqual,
    Equal,
    NotEqual,
    GreaterThanOrEqual,
    GreaterThan,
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
    PropertyEquals,
    TechniquePropertyEquals,
    TraitPropertyEquals,
    CompareFormula,
    ActorHasAffinity,
    ActorHasTraitInSlot,
    UserSharesTechniqueAffinity,
    ActorTookDamageThisTurn,
    LastTechniqueIs,
    DamageHasSourceTag,
    ProposedStatIs,
    EventTokenIs,
    EventTokenHasTag,
}

public sealed class FormulaExpression
{
    public FormulaKind Kind { get; init; }

    public decimal Value { get; init; }

    public ActorSelector Actor { get; init; }

    public string? TokenId { get; init; }

    public string? StatId { get; init; }

    public string? AffinityId { get; init; }

    public string? CategoryId { get; init; }

    public bool Effective { get; init; } = true;

    public bool PositiveOnly { get; init; }

    public bool NegativeOnly { get; init; }

    public string? PropertyKey { get; init; }

    public FormulaExpression? Fallback { get; init; }

    public FormulaExpression? Left { get; init; }

    public FormulaExpression? Right { get; init; }

    public FormulaExpression? Operand { get; init; }

    public FormulaExpression? MinBound { get; init; }

    public FormulaExpression? MaxBound { get; init; }

    public IReadOnlyList<WeightedFormulaChoice> Choices { get; init; } = [];

    public static FormulaExpression Constant(decimal value) => new() { Kind = FormulaKind.Constant, Value = value };

    public static FormulaExpression MaxHealth(ActorSelector actor) => new() { Kind = FormulaKind.MaxHealth, Actor = actor };

    public static FormulaExpression CurrentHealth(ActorSelector actor) =>
        new() { Kind = FormulaKind.CurrentHealth, Actor = RequireCombatantSelector(actor, nameof(actor)) };

    public static FormulaExpression MissingHealth(ActorSelector actor) =>
        new() { Kind = FormulaKind.MissingHealth, Actor = RequireCombatantSelector(actor, nameof(actor)) };

    public static FormulaExpression Level(ActorSelector actor) =>
        new() { Kind = FormulaKind.Level, Actor = RequireCombatantSelector(actor, nameof(actor)) };

    public static FormulaExpression Stat(ActorSelector actor, string statId, bool effective = true) =>
        new()
        {
            Kind = FormulaKind.Stat,
            Actor = RequireCombatantSelector(actor, nameof(actor)),
            StatId = RulesetDefinition.RequireId(statId, nameof(statId)),
            Effective = effective,
        };

    public static FormulaExpression StatStage(ActorSelector actor, string statId) =>
        new()
        {
            Kind = FormulaKind.StatStage,
            Actor = RequireCombatantSelector(actor, nameof(actor)),
            StatId = RulesetDefinition.RequireId(statId, nameof(statId)),
        };

    public static FormulaExpression StatStageSum(ActorSelector actor, bool positiveOnly = false, bool negativeOnly = false)
    {
        if (positiveOnly && negativeOnly)
        {
            throw new ArgumentException("StatStageSum cannot set both positiveOnly and negativeOnly to true.", nameof(positiveOnly));
        }

        return new FormulaExpression
        {
            Kind = FormulaKind.StatStageSum,
            Actor = RequireCombatantSelector(actor, nameof(actor)),
            PositiveOnly = positiveOnly,
            NegativeOnly = negativeOnly,
        };
    }

    public static FormulaExpression AffinityMultiplier(string affinityId, ActorSelector actor) =>
        new()
        {
            Kind = FormulaKind.AffinityMultiplier,
            AffinityId = RulesetDefinition.RequireId(affinityId, nameof(affinityId)),
            Actor = RequireCombatantSelector(actor, nameof(actor)),
        };

    public static FormulaExpression TokenStacks(ActorSelector actor, string tokenId) =>
        new() { Kind = FormulaKind.TokenStacks, Actor = actor, TokenId = tokenId };

    public static FormulaExpression TokenRoundsActive(ActorSelector actor, string tokenId)
    {
        if (!Enum.IsDefined(actor))
        {
            throw new ArgumentOutOfRangeException(nameof(actor), actor, "Actor selector is not defined.");
        }

        return new FormulaExpression
        {
            Kind = FormulaKind.TokenRoundsActive,
            Actor = actor,
            TokenId = RulesetDefinition.RequireId(tokenId, nameof(tokenId)),
        };
    }

    public static FormulaExpression BasePower() => new() { Kind = FormulaKind.BasePower };

    public static FormulaExpression Add(FormulaExpression left, FormulaExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new FormulaExpression { Kind = FormulaKind.Add, Left = left, Right = right };
    }

    public static FormulaExpression Subtract(FormulaExpression left, FormulaExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new FormulaExpression { Kind = FormulaKind.Subtract, Left = left, Right = right };
    }

    public static FormulaExpression Multiply(FormulaExpression left, FormulaExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new FormulaExpression { Kind = FormulaKind.Multiply, Left = left, Right = right };
    }

    public static FormulaExpression Divide(FormulaExpression left, FormulaExpression right) =>
        new() { Kind = FormulaKind.Divide, Left = left, Right = right };

    public static FormulaExpression Pow(FormulaExpression left, FormulaExpression right) =>
        new() { Kind = FormulaKind.Pow, Left = left, Right = right };

    public static FormulaExpression Max(FormulaExpression left, FormulaExpression right) =>
        new() { Kind = FormulaKind.Max, Left = left, Right = right };

    public static FormulaExpression Min(FormulaExpression left, FormulaExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new FormulaExpression { Kind = FormulaKind.Min, Left = left, Right = right };
    }

    public static FormulaExpression Clamp(FormulaExpression value, FormulaExpression min, FormulaExpression max)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(min);
        ArgumentNullException.ThrowIfNull(max);
        if (min.Kind == FormulaKind.Constant && max.Kind == FormulaKind.Constant && min.Value > max.Value)
        {
            throw new ArgumentException($"Clamp minimum bound ({min.Value}) cannot exceed maximum bound ({max.Value}).", nameof(min));
        }

        return new FormulaExpression
        {
            Kind = FormulaKind.Clamp,
            Operand = value,
            MinBound = min,
            MaxBound = max,
        };
    }

    public static FormulaExpression Floor(FormulaExpression value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new FormulaExpression { Kind = FormulaKind.Floor, Operand = value };
    }

    public static FormulaExpression Ceiling(FormulaExpression value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new FormulaExpression { Kind = FormulaKind.Ceiling, Operand = value };
    }

    public static FormulaExpression DamageDealt() => new() { Kind = FormulaKind.DamageDealt };

    public static FormulaExpression LastDamageReceived(ActorSelector actor, string? categoryId = null) =>
        new()
        {
            Kind = FormulaKind.LastDamageReceived,
            Actor = RequireCombatantSelector(actor, nameof(actor)),
            CategoryId = categoryId is null ? null : RulesetDefinition.RequireId(categoryId, nameof(categoryId)),
        };

    public static FormulaExpression ProposedDamage() => new() { Kind = FormulaKind.ProposedDamage };

    public static FormulaExpression ProposedStatStageDelta() => new() { Kind = FormulaKind.ProposedStatStageDelta };

    public static bool IsCombatantSelector(ActorSelector selector) => selector is
        ActorSelector.User or
        ActorSelector.Target or
        ActorSelector.Incoming or
        ActorSelector.SourceOwner or
        ActorSelector.TokenSource or
        ActorSelector.OpponentActive;

    public static bool IsMultiCombatantSelector(ActorSelector selector) => selector is
        ActorSelector.UserBench or
        ActorSelector.UserTeam;

    internal static ActorSelector RequireCombatantSelector(ActorSelector selector, string paramName)
    {
        if (!IsCombatantSelector(selector))
        {
            throw new ArgumentException($"Selector '{selector}' does not refer to a combatant.", paramName);
        }

        return selector;
    }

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

    public static FormulaExpression Property(
        ActorSelector actor,
        string key,
        decimal fallback = 0m,
        string? tokenId = null) =>
        new()
        {
            Kind = FormulaKind.Property,
            Actor = actor,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            Fallback = fallback == 0m ? null : Constant(fallback),
            TokenId = tokenId is null ? null : RulesetDefinition.RequireId(tokenId, nameof(tokenId)),
        };

    public static FormulaExpression Property(
        ActorSelector actor,
        string key,
        FormulaExpression fallback,
        string? tokenId = null)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return new FormulaExpression
        {
            Kind = FormulaKind.Property,
            Actor = actor,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            Fallback = fallback,
            TokenId = tokenId is null ? null : RulesetDefinition.RequireId(tokenId, nameof(tokenId)),
        };
    }

    public static FormulaExpression TechniqueProperty(string key, decimal fallback = 0m) =>
        new()
        {
            Kind = FormulaKind.TechniqueProperty,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            Fallback = fallback == 0m ? null : Constant(fallback),
        };

    public static FormulaExpression TechniqueProperty(string key, FormulaExpression fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return new FormulaExpression
        {
            Kind = FormulaKind.TechniqueProperty,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            Fallback = fallback,
        };
    }

    public static FormulaExpression TraitProperty(string key, decimal fallback = 0m) =>
        new()
        {
            Kind = FormulaKind.TraitProperty,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            Fallback = fallback == 0m ? null : Constant(fallback),
        };

    public static FormulaExpression TraitProperty(string key, FormulaExpression fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return new FormulaExpression
        {
            Kind = FormulaKind.TraitProperty,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            Fallback = fallback,
        };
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
    Property,
    TechniqueProperty,
    TraitProperty,
    Add,
    Subtract,
    Multiply,
    Min,
    Clamp,
    Floor,
    Ceiling,
    CurrentHealth,
    MissingHealth,
    Level,
    Stat,
    StatStage,
    StatStageSum,
    AffinityMultiplier,
    TokenRoundsActive,
    BasePower,
    LastDamageReceived,
    ProposedDamage,
    ProposedStatStageDelta,
}
