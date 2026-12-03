namespace SuppaBattle.Core;

public sealed class EffectAtom
{
    private readonly IReadOnlyList<string> sourceTags = [];

    public EffectPhase Phase { get; init; }

    public AtomKind Kind { get; init; }

    public ActorSelector Target { get; init; } = ActorSelector.Target;

    public GuardExpression? Guard { get; private set; }

    public FormulaExpression? Amount { get; init; }

    public FormulaExpression? ChancePercent { get; private set; }

    public string? TokenId { get; init; }

    public string? StatId { get; init; }

    public int? Duration { get; init; }

    public int Stacks { get; init; } = 1;

    public string? DetailId { get; init; }

    public string? ContinuationTechniqueId { get; init; }

    public string? TokenTag { get; init; }

    public string? TraitSlotId { get; init; }

    public string? LockId { get; init; }

    public string? PropertyKey { get; init; }

    public PropertyValue? PropertyValue { get; init; }

    public ForceSwitchReplacementPolicy ReplacementPolicy { get; init; } = ForceSwitchReplacementPolicy.FirstLiving;

    public IReadOnlyList<string> SourceTags
    {
        get => sourceTags;
        init => sourceTags = value is null ? [] : value.ToArray();
    }

    public bool TriggerWhileBenched { get; private set; }

    public bool TriggerWhileDefeated { get; private set; }

    public static EffectAtom FailAction(EffectPhase phase, string detailId)
    {
        return new EffectAtom { Phase = phase, Kind = AtomKind.FailAction, DetailId = detailId };
    }

    public static EffectAtom ApplyToken(EffectPhase phase, ActorSelector target, string tokenId, int? duration = null, int stacks = 1)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ApplyToken,
            Target = target,
            TokenId = tokenId,
            Duration = duration,
            Stacks = stacks,
        };
    }

    public static EffectAtom DealDamage(
        EffectPhase phase,
        ActorSelector target,
        FormulaExpression amount,
        IEnumerable<string>? sourceTags = null)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.DealDamage,
            Target = target,
            Amount = amount,
            SourceTags = NormalizeSourceTags(sourceTags),
        };
    }

    public static EffectAtom Heal(EffectPhase phase, ActorSelector target, FormulaExpression amount)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.Heal,
            Target = target,
            Amount = amount,
        };
    }

    public static EffectAtom DamageAndFailAction(
        EffectPhase phase,
        ActorSelector target,
        FormulaExpression amount,
        string detailId,
        IEnumerable<string>? sourceTags = null)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.DamageAndFailAction,
            Target = target,
            Amount = amount,
            DetailId = detailId,
            SourceTags = NormalizeSourceTags(sourceTags),
        };
    }

    public static EffectAtom ClearToken(EffectPhase phase, ActorSelector target, string tokenId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ClearToken,
            Target = target,
            TokenId = tokenId,
        };
    }

    public static EffectAtom ModifyDamage(EffectPhase phase, FormulaExpression amount, string detailId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyDamage,
            Amount = amount,
            DetailId = detailId,
        };
    }

    public static EffectAtom ModifyActionStat(EffectPhase phase, FormulaExpression amount, string detailId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyActionStat,
            Amount = amount,
            DetailId = detailId,
        };
    }

    public static EffectAtom ModifyAccuracy(EffectPhase phase, FormulaExpression amount, string detailId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyAccuracy,
            Amount = amount,
            DetailId = detailId,
        };
    }

    public static EffectAtom PreserveHealthFloor(EffectPhase phase, ActorSelector target, FormulaExpression amount, string detailId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.PreserveHealthFloor,
            Target = target,
            Amount = amount,
            DetailId = detailId,
        };
    }

    public static EffectAtom QueueContinuation(EffectPhase phase, string techniqueId, string detailId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.QueueContinuation,
            ContinuationTechniqueId = techniqueId,
            DetailId = detailId,
        };
    }

    public static EffectAtom SwitchActive(EffectPhase phase)
    {
        return new EffectAtom { Phase = phase, Kind = AtomKind.SwitchActive };
    }

    public static EffectAtom ForceSwitch(
        EffectPhase phase,
        ActorSelector target,
        ForceSwitchReplacementPolicy replacementPolicy = ForceSwitchReplacementPolicy.FirstLiving)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ForceSwitch,
            Target = target,
            ReplacementPolicy = replacementPolicy,
        };
    }

    public static EffectAtom TransferTokens(EffectPhase phase, string tokenTag)
    {
        return new EffectAtom { Phase = phase, Kind = AtomKind.TransferTokens, TokenTag = tokenTag };
    }

    public static EffectAtom SelfFaint(EffectPhase phase)
    {
        return new EffectAtom { Phase = phase, Kind = AtomKind.SelfFaint, Target = ActorSelector.User };
    }

    public static EffectAtom SetHitCount(EffectPhase phase, FormulaExpression amount)
    {
        return new EffectAtom { Phase = phase, Kind = AtomKind.SetHitCount, Amount = amount };
    }

    public static EffectAtom ModifyCriticalStage(EffectPhase phase, FormulaExpression amount)
    {
        return new EffectAtom { Phase = phase, Kind = AtomKind.ModifyCriticalStage, Amount = amount };
    }

    public static EffectAtom ModifyStatStage(EffectPhase phase, ActorSelector target, string statId, FormulaExpression amount)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyStatStage,
            Target = target,
            StatId = statId,
            Amount = amount,
        };
    }

    public static EffectAtom ResetStatStages(EffectPhase phase, ActorSelector target)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ResetStatStages,
            Target = target,
        };
    }

    public static EffectAtom ActivateTrait(EffectPhase phase)
    {
        return new EffectAtom { Phase = phase, Kind = AtomKind.ActivateTrait, Target = ActorSelector.SourceOwner };
    }

    public static EffectAtom ClearTraitSlot(EffectPhase phase, ActorSelector target, string slotId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ClearTraitSlot,
            Target = target,
            TraitSlotId = RulesetDefinition.RequireId(slotId, nameof(slotId)),
        };
    }

    public static EffectAtom ClearTokensByTag(EffectPhase phase, ActorSelector target, string tokenTag)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ClearTokensByTag,
            Target = target,
            TokenTag = RulesetDefinition.RequireId(tokenTag, nameof(tokenTag)),
        };
    }

    public static EffectAtom BlockTokenApplication(EffectPhase phase, ActorSelector target, string tokenTag)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.BlockTokenApplication,
            Target = target,
            TokenTag = RulesetDefinition.RequireId(tokenTag, nameof(tokenTag)),
        };
    }

    public static EffectAtom SetTechniqueLock(EffectPhase phase, ActorSelector target, string lockId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SetTechniqueLock,
            Target = target,
            LockId = RulesetDefinition.RequireId(lockId, nameof(lockId)),
        };
    }

    public static EffectAtom ClearTechniqueLock(EffectPhase phase, ActorSelector target, string lockId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ClearTechniqueLock,
            Target = target,
            LockId = RulesetDefinition.RequireId(lockId, nameof(lockId)),
        };
    }

    public static EffectAtom SetProperty(
        EffectPhase phase,
        ActorSelector target,
        string key,
        FormulaExpression valueFormula,
        string? tokenId = null)
    {
        ArgumentNullException.ThrowIfNull(valueFormula);
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SetProperty,
            Target = target,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            Amount = valueFormula,
            TokenId = tokenId is null ? null : RulesetDefinition.RequireId(tokenId, nameof(tokenId)),
        };
    }

    public static EffectAtom SetProperty(
        EffectPhase phase,
        ActorSelector target,
        string key,
        PropertyValue value,
        string? tokenId = null)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SetProperty,
            Target = target,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            PropertyValue = value,
            TokenId = tokenId is null ? null : RulesetDefinition.RequireId(tokenId, nameof(tokenId)),
        };
    }

    public static EffectAtom ClearProperty(
        EffectPhase phase,
        ActorSelector target,
        string key,
        string? tokenId = null)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ClearProperty,
            Target = target,
            PropertyKey = RulesetDefinition.RequireId(key, nameof(key)),
            TokenId = tokenId is null ? null : RulesetDefinition.RequireId(tokenId, nameof(tokenId)),
        };
    }

    public static EffectAtom CancelProposal(EffectPhase phase, string? detailId = null)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.CancelProposal,
            DetailId = detailId is null ? null : RulesetDefinition.RequireId(detailId, nameof(detailId)),
        };
    }

    public static EffectAtom ModifyStatStageDelta(
        EffectPhase phase,
        FormulaExpression amount,
        string? detailId = null)
    {
        ArgumentNullException.ThrowIfNull(amount);
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyStatStageDelta,
            Amount = amount,
            DetailId = detailId is null ? null : RulesetDefinition.RequireId(detailId, nameof(detailId)),
        };
    }

    private static IReadOnlyList<string> NormalizeSourceTags(IEnumerable<string>? sourceTags)
    {
        if (sourceTags is null)
        {
            return [];
        }

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in sourceTags)
        {
            var id = RulesetDefinition.RequireId(tag, nameof(sourceTags));
            if (seen.Add(id))
            {
                normalized.Add(id);
            }
        }

        return normalized.Count == 0 ? [] : normalized.ToArray();
    }

    public EffectAtom When(GuardExpression guard)
    {
        Guard = guard;
        return this;
    }

    public EffectAtom WithChance(FormulaExpression chancePercent)
    {
        ChancePercent = chancePercent;
        return this;
    }

    public EffectAtom WithTriggerWhileBenched(bool value = true)
    {
        TriggerWhileBenched = value;
        return this;
    }

    public EffectAtom WithTriggerWhileDefeated(bool value = true)
    {
        TriggerWhileDefeated = value;
        return this;
    }
}

public enum EffectPhase
{
    PlanPriority,
    BeforeAction,
    BeforeAccuracy,
    DetermineHitCount,
    ModifyDamage,
    AfterHit,
    AfterAction,
    SwitchIn,
    SwitchOut,
    EndRound,
    BeforeDirectDamage,
    BeforeStatStageChange,
    BeforeTokenApply,
    OnFaint,
    OnTokenExpired,
}

public enum AtomKind
{
    FailAction,
    ApplyToken,
    ClearToken,
    DealDamage,
    Heal,
    ModifyDamage,
    DamageAndFailAction,
    SelfFaint,
    QueueContinuation,
    SwitchActive,
    ForceSwitch,
    TransferTokens,
    ModifyPriority,
    ModifyActionStat,
    ModifyAccuracy,
    PreserveHealthFloor,
    SetHitCount,
    ModifyCriticalStage,
    ModifyStatStage,
    ResetStatStages,
    ActivateTrait,
    ClearTraitSlot,
    ClearTokensByTag,
    BlockTokenApplication,
    SetTechniqueLock,
    ClearTechniqueLock,
    SetProperty,
    ClearProperty,
    CancelProposal,
    ModifyStatStageDelta,
}

public enum ForceSwitchReplacementPolicy
{
    FirstLiving,
    RandomLiving,
}

public enum ActorSelector
{
    User,
    Target,
    Incoming,
    SourceOwner,
    TokenSource,
    OpponentActive,
    UserSide,
    TargetSide,
    Field,
}
