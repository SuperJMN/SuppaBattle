namespace SuppaBattle.Core;

public sealed class EffectAtom
{
    private readonly IReadOnlyList<string> sourceTags = [];
    private readonly IReadOnlyList<string> affinityIds = [];

    public EffectPhase Phase { get; init; }

    public AtomKind Kind { get; init; }

    /// <summary>
    /// Intra-phase stage in which the atom resolves. Declarative kinds use <see cref="BattleEngine.GetExecutionStage"/>;
    /// <see cref="AtomKind.InvokeScript"/> atoms use <see cref="ScriptStage"/>.
    /// </summary>
    public EffectExecutionStage ExecutionStage => Kind == AtomKind.InvokeScript
        ? ScriptStage
        : BattleEngine.GetExecutionStage(Kind);

    /// <summary>
    /// Pack script identifier invoked by <see cref="AtomKind.InvokeScript"/> atoms; ignored by other kinds.
    /// </summary>
    public string? ScriptId { get; init; }

    /// <summary>
    /// Hook (entry point) name invoked by <see cref="AtomKind.InvokeScript"/> atoms; ignored by other kinds.
    /// </summary>
    public string? ScriptHook { get; init; }

    /// <summary>
    /// Execution stage of <see cref="AtomKind.InvokeScript"/> atoms (default <see cref="EffectExecutionStage.Standard"/>);
    /// ignored by other kinds.
    /// </summary>
    public EffectExecutionStage ScriptStage { get; init; } = EffectExecutionStage.Standard;

    public ActorSelector Target { get; init; } = ActorSelector.Target;

    public ActorSelector? SourceActor { get; init; }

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

    public string? TraitId { get; init; }

    public string? TraitTag { get; init; }

    public string? AffinityId { get; init; }

    public IReadOnlyList<string> AffinityIds
    {
        get => affinityIds;
        init => affinityIds = value is null ? [] : value.ToArray();
    }

    public string? TechniqueId { get; init; }

    public ResourceTechniqueScope ResourceScope { get; init; } = ResourceTechniqueScope.Current;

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

    public static EffectAtom SetTraitSlot(
        EffectPhase phase,
        ActorSelector target,
        string slotId,
        string traitId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SetTraitSlot,
            Target = target,
            TraitSlotId = RulesetDefinition.RequireId(slotId, nameof(slotId)),
            TraitId = RulesetDefinition.RequireId(traitId, nameof(traitId)),
        };
    }

    public static EffectAtom SetTraitSlot(
        EffectPhase phase,
        ActorSelector target,
        string slotId,
        ActorSelector sourceActor)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SetTraitSlot,
            Target = target,
            TraitSlotId = RulesetDefinition.RequireId(slotId, nameof(slotId)),
            SourceActor = FormulaExpression.RequireCombatantSelector(sourceActor, nameof(sourceActor)),
        };
    }

    public static EffectAtom SwapTraitSlot(
        EffectPhase phase,
        string slotId,
        ActorSelector source = ActorSelector.User,
        ActorSelector target = ActorSelector.Target)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SwapTraitSlot,
            TraitSlotId = RulesetDefinition.RequireId(slotId, nameof(slotId)),
            SourceActor = FormulaExpression.RequireCombatantSelector(source, nameof(source)),
            Target = FormulaExpression.RequireCombatantSelector(target, nameof(target)),
        };
    }

    public static EffectAtom SuppressTraits(
        EffectPhase phase,
        ActorSelector target = ActorSelector.Target,
        string? slotId = null,
        string? traitTag = null)
    {
        if (target != ActorSelector.Field && !FormulaExpression.IsCombatantSelector(target))
        {
            throw new ArgumentException($"Selector '{target}' is not valid for SuppressTraits; use a combatant selector or Field.", nameof(target));
        }

        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SuppressTraits,
            Target = target,
            TraitSlotId = slotId is null ? null : RulesetDefinition.RequireId(slotId, nameof(slotId)),
            TraitTag = traitTag is null ? null : RulesetDefinition.RequireId(traitTag, nameof(traitTag)),
        };
    }

    public static EffectAtom SetAffinities(
        EffectPhase phase,
        ActorSelector target,
        IEnumerable<string> affinityIds)
    {
        ArgumentNullException.ThrowIfNull(affinityIds);
        var normalized = NormalizeIdentifiers(affinityIds, nameof(affinityIds));
        if (normalized.Count == 0)
        {
            throw new ArgumentException("SetAffinities requires at least one affinity id.", nameof(affinityIds));
        }

        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SetAffinities,
            Target = target,
            AffinityIds = normalized,
        };
    }

    public static EffectAtom SetAffinities(
        EffectPhase phase,
        ActorSelector target,
        ActorSelector sourceActor)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.SetAffinities,
            Target = target,
            SourceActor = FormulaExpression.RequireCombatantSelector(sourceActor, nameof(sourceActor)),
        };
    }

    public static EffectAtom AddAffinity(EffectPhase phase, ActorSelector target, string affinityId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.AddAffinity,
            Target = target,
            AffinityId = RulesetDefinition.RequireId(affinityId, nameof(affinityId)),
        };
    }

    public static EffectAtom ClearAffinity(EffectPhase phase, ActorSelector target, string affinityId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ClearAffinity,
            Target = target,
            AffinityId = RulesetDefinition.RequireId(affinityId, nameof(affinityId)),
        };
    }

    public static EffectAtom ModifyResource(
        EffectPhase phase,
        ActorSelector target,
        FormulaExpression amount,
        ResourceTechniqueScope scope = ResourceTechniqueScope.Current,
        string? techniqueId = null)
    {
        ArgumentNullException.ThrowIfNull(amount);
        if (!Enum.IsDefined(scope))
        {
            throw new ArgumentOutOfRangeException(nameof(scope), scope, "Resource technique scope is not defined.");
        }

        if (scope == ResourceTechniqueScope.Specific)
        {
            techniqueId = RulesetDefinition.RequireId(techniqueId ?? string.Empty, nameof(techniqueId));
        }
        else if (techniqueId is not null)
        {
            throw new ArgumentException("ModifyResource only accepts techniqueId when scope is Specific.", nameof(techniqueId));
        }

        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyResource,
            Target = target,
            Amount = amount,
            ResourceScope = scope,
            TechniqueId = techniqueId,
        };
    }

    public static EffectAtom ModifyResourceCost(EffectPhase phase, FormulaExpression amount)
    {
        ArgumentNullException.ThrowIfNull(amount);
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyResourceCost,
            Amount = amount,
        };
    }

    public static EffectAtom TransferStatStages(
        EffectPhase phase,
        ActorSelector source = ActorSelector.User,
        ActorSelector target = ActorSelector.Incoming)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.TransferStatStages,
            SourceActor = FormulaExpression.RequireCombatantSelector(source, nameof(source)),
            Target = FormulaExpression.RequireCombatantSelector(target, nameof(target)),
        };
    }

    public static EffectAtom CopyStatStages(
        EffectPhase phase,
        ActorSelector source = ActorSelector.Target,
        ActorSelector target = ActorSelector.User)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.CopyStatStages,
            SourceActor = FormulaExpression.RequireCombatantSelector(source, nameof(source)),
            Target = FormulaExpression.RequireCombatantSelector(target, nameof(target)),
        };
    }

    public static EffectAtom StealPositiveStatStages(
        EffectPhase phase,
        ActorSelector source = ActorSelector.Target,
        ActorSelector target = ActorSelector.User)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.StealPositiveStatStages,
            SourceActor = FormulaExpression.RequireCombatantSelector(source, nameof(source)),
            Target = FormulaExpression.RequireCombatantSelector(target, nameof(target)),
        };
    }

    public static EffectAtom ModifyChance(EffectPhase phase, FormulaExpression amount)
    {
        ArgumentNullException.ThrowIfNull(amount);
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyChance,
            Amount = amount,
        };
    }

    public static EffectAtom ModifyBasePower(EffectPhase phase, FormulaExpression amount)
    {
        ArgumentNullException.ThrowIfNull(amount);
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ModifyBasePower,
            Amount = amount,
        };
    }

    public static EffectAtom OverrideTechniqueAffinity(EffectPhase phase, string affinityId)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.OverrideTechniqueAffinity,
            AffinityId = RulesetDefinition.RequireId(affinityId, nameof(affinityId)),
        };
    }

    public static EffectAtom OverrideTechniqueAffinity(EffectPhase phase, ActorSelector sourceActor)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.OverrideTechniqueAffinity,
            SourceActor = FormulaExpression.RequireCombatantSelector(sourceActor, nameof(sourceActor)),
        };
    }

    public static EffectAtom OverrideOffenseStat(
        EffectPhase phase,
        string statId,
        ActorSelector sourceActor = ActorSelector.User)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.OverrideOffenseStat,
            StatId = RulesetDefinition.RequireId(statId, nameof(statId)),
            SourceActor = FormulaExpression.RequireCombatantSelector(sourceActor, nameof(sourceActor)),
        };
    }

    public static EffectAtom OverrideDefenseStat(
        EffectPhase phase,
        string statId,
        ActorSelector sourceActor = ActorSelector.Target)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.OverrideDefenseStat,
            StatId = RulesetDefinition.RequireId(statId, nameof(statId)),
            SourceActor = FormulaExpression.RequireCombatantSelector(sourceActor, nameof(sourceActor)),
        };
    }

    public static EffectAtom BypassTokenTag(
        EffectPhase phase,
        string tokenTag,
        FormulaExpression? damageMultiplier = null,
        string? detailId = null)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.BypassTokenTag,
            TokenTag = RulesetDefinition.RequireId(tokenTag, nameof(tokenTag)),
            Amount = damageMultiplier,
            DetailId = detailId is null ? null : RulesetDefinition.RequireId(detailId, nameof(detailId)),
        };
    }

    public static EffectAtom ReverseActionOrder(EffectPhase phase = EffectPhase.PlanPriority)
    {
        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.ReverseActionOrder,
        };
    }

    /// <summary>
    /// Creates an atom that runs <paramref name="hookName"/> of pack script <paramref name="scriptId"/> through the
    /// engine's <see cref="ICustomEffectRuntime"/>. A ruleset carrying this atom sets
    /// <see cref="RulesetDefinition.RequiresCustomEffectRuntime"/>, so the engine requires a runtime to run it.
    /// </summary>
    public static EffectAtom InvokeScript(
        EffectPhase phase,
        string scriptId,
        string hookName,
        EffectExecutionStage stage = EffectExecutionStage.Standard)
    {
        if (!Enum.IsDefined(stage))
        {
            throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown effect execution stage.");
        }

        return new EffectAtom
        {
            Phase = phase,
            Kind = AtomKind.InvokeScript,
            ScriptId = RulesetDefinition.RequireId(scriptId, nameof(scriptId)),
            ScriptHook = RulesetDefinition.RequireId(hookName, nameof(hookName)),
            ScriptStage = stage,
        };
    }

    private static IReadOnlyList<string> NormalizeSourceTags(IEnumerable<string>? sourceTags)
    {
        return sourceTags is null ? [] : NormalizeIdentifiers(sourceTags, nameof(sourceTags));
    }

    private static IReadOnlyList<string> NormalizeIdentifiers(IEnumerable<string> values, string paramName)
    {
        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            var id = RulesetDefinition.RequireId(value, paramName);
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
    SetTraitSlot,
    SwapTraitSlot,
    SuppressTraits,
    SetAffinities,
    AddAffinity,
    ClearAffinity,
    ModifyResource,
    ModifyResourceCost,
    TransferStatStages,
    CopyStatStages,
    StealPositiveStatStages,
    ModifyChance,
    ModifyBasePower,
    OverrideTechniqueAffinity,
    OverrideOffenseStat,
    OverrideDefenseStat,
    BypassTokenTag,
    ReverseActionOrder,
    InvokeScript,
}

public enum ResourceTechniqueScope
{
    Current,
    LastUsed,
    Specific,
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
    UserBench,
    UserTeam,
}
