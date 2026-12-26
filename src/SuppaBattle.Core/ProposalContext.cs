namespace SuppaBattle.Core;

/// <summary>
/// Controls intra-phase execution order across declarative atoms and custom effect interceptors.
/// Lower ordinal stages resolve before higher ordinal stages while preserving source collection order within each stage.
/// </summary>
public enum EffectExecutionStage
{
    /// <summary>
    /// Action-scoped modifiers that affect which downstream effects run or how their chances roll
    /// (for example trait suppression, token-tag bypass, and chance multipliers).
    /// </summary>
    ScopeModifier = 0,

    /// <summary>
    /// Regular declarative effects and custom hooks.
    /// </summary>
    Standard = 1,
}

/// <summary>
/// Optional phase/stage hook invoked alongside declarative effects during battle resolution
/// and direct <see cref="IBattleOperations"/> mutations.
/// </summary>
public interface IProposalInterceptor
{
    /// <summary>
    /// Called once per <see cref="EffectExecutionStage"/> of every resolved effect phase, after the declarative atoms
    /// of that stage. The callback is skipped for the remaining stages only when the proposal became cancelled or the
    /// action became blocked during the current phase; a phase entered already blocked still reports every stage.
    /// The supplied <paramref name="context"/> (including <see cref="IProposalContext.Operations"/>) is valid only
    /// for the duration of the call.
    /// </summary>
    void Intercept(IProposalContext context, EffectExecutionStage stage);
}

/// <summary>
/// Public read/write interception seam exposed for the active <see cref="EffectPhase"/>.
/// Phase-specific modification capabilities are exposed through nullable sub-views that are non-null
/// only when the corresponding proposal or override is active in the current phase.
/// </summary>
public interface IProposalContext
{
    EffectPhase Phase { get; }

    /// <summary>
    /// Battle mutation facade bound to the active phase. Only valid while the interceptor callback runs;
    /// accessing it afterwards throws <see cref="InvalidOperationException"/>. Do not retain the returned
    /// <see cref="IBattleOperations"/> reference beyond the callback: it is bound to whatever context is active when used.
    /// </summary>
    IBattleOperations Operations { get; }

    string UserId { get; }

    string? TargetId { get; }

    string? IncomingCombatantId { get; }

    string? TechniqueId { get; }

    string? SourceOwnerId { get; }

    string? SourceSideId { get; }

    string? SourceTokenId { get; }

    string? SourceTraitId { get; }

    string? SourceSlotId { get; }

    bool IsSwitchAction { get; }

    bool IsContinuationRelease { get; }

    bool ActionHit { get; }

    int DamageDealt { get; }

    int HitNumber { get; }

    /// <summary>
    /// Origin metadata for <see cref="EffectPhase.ModifyDamage"/>, <see cref="EffectPhase.BeforeDirectDamage"/>,
    /// and <see cref="EffectPhase.OnFaint"/>; <see langword="null"/> in other phases.
    /// </summary>
    DamageOrigin? DamageOrigin { get; }

    /// <summary>
    /// Token identifier associated with <see cref="EffectPhase.BeforeTokenApply"/>
    /// or <see cref="EffectPhase.OnTokenExpired"/>; <see langword="null"/> in other phases.
    /// </summary>
    string? EventTokenId { get; }

    /// <summary>
    /// Non-null during <see cref="EffectPhase.PlanPriority"/>.
    /// </summary>
    IActionPlanProposal? ActionPlan { get; }

    /// <summary>
    /// Non-null during action execution phases (<see cref="EffectPhase.BeforeAction"/>,
    /// <see cref="EffectPhase.BeforeAccuracy"/>, <see cref="EffectPhase.DetermineHitCount"/>,
    /// <see cref="EffectPhase.ModifyDamage"/>, <see cref="EffectPhase.AfterHit"/>, and
    /// <see cref="EffectPhase.AfterAction"/>).
    /// </summary>
    IActionExecutionProposal? ActionExecution { get; }

    /// <summary>
    /// Non-null during <see cref="EffectPhase.ModifyDamage"/> and <see cref="EffectPhase.BeforeDirectDamage"/>.
    /// </summary>
    IDamageProposal? Damage { get; }

    /// <summary>
    /// Non-null during <see cref="EffectPhase.BeforeStatStageChange"/>.
    /// </summary>
    IStatStageProposal? StatStage { get; }

    /// <summary>
    /// Non-null during <see cref="EffectPhase.BeforeTokenApply"/>.
    /// </summary>
    ITokenApplicationProposal? TokenApplication { get; }

    /// <summary>
    /// Registers an action-scoped trait suppression rule. Pass <see langword="null"/> for
    /// <paramref name="combatantId"/> to suppress across all combatants on the field;
    /// <paramref name="slotId"/> and <paramref name="traitTag"/> further narrow the suppression.
    /// </summary>
    void SuppressTraits(string? combatantId = null, string? slotId = null, string? traitTag = null);

    bool IsTraitSuppressed(string combatantId, string traitId, string? slotId = null);
}

public interface IActionPlanProposal
{
    int Priority { get; }

    int ActionStat { get; }

    bool ReverseActionOrder { get; }

    void ModifyPriority(int delta);

    void SetPriority(int priority);

    void ScaleActionStat(decimal factor);

    void SetActionStat(int actionStat);

    void SetReverseActionOrder(bool reversed = true);
}

/// <summary>
/// Action-scoped execution state for technique and switch actions. Mutators throw
/// <see cref="InvalidOperationException"/> when called outside the phases they are valid in
/// (for example <see cref="BlockAction"/> only during <see cref="EffectPhase.BeforeAction"/> or
/// <see cref="EffectPhase.BeforeAccuracy"/>) or, for technique-only overrides, on switch actions.
/// </summary>
public interface IActionExecutionProposal
{
    bool IsBlocked { get; }

    string? BlockDetailId { get; }

    decimal AccuracyMultiplier { get; }

    decimal ChanceMultiplier { get; }

    int HitCount { get; }

    int CriticalStage { get; }

    int ResourceCost { get; }

    int? EffectiveBasePower { get; }

    string? TechniqueAffinityOverride { get; }

    string? EffectiveTechniqueAffinityId { get; }

    string? OffenseStatOverrideId { get; }

    ActorSelector? OffenseStatOverrideActor { get; }

    string? DefenseStatOverrideId { get; }

    ActorSelector? DefenseStatOverrideActor { get; }

    void BlockAction(string? detailId = null);

    void ScaleAccuracy(decimal factor);

    void ScaleChance(decimal factor);

    void SetHitCount(int hitCount);

    void ModifyCriticalStage(int delta);

    void ModifyResourceCost(int delta);

    void SetResourceCost(int resourceCost);

    void SetBasePower(int power);

    void OverrideTechniqueAffinity(string affinityId);

    void OverrideOffenseStat(string statId, ActorSelector sourceActor = ActorSelector.User);

    void OverrideDefenseStat(string statId, ActorSelector sourceActor = ActorSelector.Target);

    void BypassTokenTag(string tokenTag, decimal? damageMultiplier = null, string? detailId = null);

    /// <summary>
    /// Combatant the technique action will be redirected to, or <see langword="null"/> when no redirect was requested.
    /// </summary>
    string? RedirectTargetId { get; }

    /// <summary>
    /// Redirects the technique action to <paramref name="combatantId"/>, which must be an active, living combatant
    /// (otherwise <see cref="InvalidOperationException"/>). Only valid during <see cref="EffectPhase.BeforeAction"/> of a
    /// technique action. The redirect takes effect after the phase resolves and the action's resource is paid (a blocked
    /// action or one that fails on its resource is not redirected): the engine emits
    /// <see cref="BattleEventKind.ActionRedirected"/>, and every later phase, selector, accuracy check, damage calculation
    /// and event of the action uses the new target. Token-tag bypasses registered against the previous target move to the
    /// new one; trait suppressions registered for explicit combatant ids are kept. A later call in the same phase replaces
    /// an earlier one; redirecting to the current target, or to a combatant that is no longer active and living when the
    /// phase ends, is a no-op.
    /// </summary>
    void RedirectTarget(string combatantId, string? detailId = null);
}

/// <summary>
/// Proposed damage during <see cref="EffectPhase.ModifyDamage"/> (attack damage; scale/replace/floor only) or
/// <see cref="EffectPhase.BeforeDirectDamage"/> (direct damage; may also be cancelled, see <see cref="CanCancel"/>).
/// Redirecting damage to another combatant is not supported; cancel and re-issue through
/// <see cref="IProposalContext.Operations"/> instead.
/// </summary>
public interface IDamageProposal
{
    decimal Amount { get; }

    bool CanCancel { get; }

    bool IsCancelled { get; }

    string? CancelDetailId { get; }

    DamageOrigin? Origin { get; }

    IReadOnlyList<CalculationModifier> Modifiers { get; }

    void Scale(decimal factor, string? detailId = null);

    void SetAmount(decimal amount, string? detailId = null);

    void PreserveHealthFloor(string targetCombatantId, int floor, string? detailId = null);

    void Cancel(string? detailId = null);
}

public interface IStatStageProposal
{
    string StatId { get; }

    int Delta { get; }

    bool IsCancelled { get; }

    string? CancelDetailId { get; }

    void ScaleDelta(decimal factor);

    void SetDelta(int delta);

    void Cancel(string? detailId = null);
}

/// <summary>
/// Proposed token application during <see cref="EffectPhase.BeforeTokenApply"/>. Only cancellation is supported;
/// stacks and duration cannot be altered in place (cancel and re-apply through <see cref="IProposalContext.Operations"/>).
/// </summary>
public interface ITokenApplicationProposal
{
    string TokenId { get; }

    TokenDefinition? TokenDefinition { get; }

    BattleTarget Target { get; }

    /// <summary>
    /// Canonical id of the source owner passed to <see cref="IBattleOperations.ApplyToken"/>, which the applied token
    /// records as its source owner; <see langword="null"/> when the caller gave none. Declarative <c>applyToken</c> atoms
    /// pass the source owner of the resolving effect, falling back to the acting combatant: a technique effect reports
    /// its user; a trait or combatant-token effect reports the combatant that owns the trait or holds the token (not
    /// whoever planted that token); a side or field token effect reports the combatant that planted the side or field
    /// token, or the acting combatant when it has none. A token
    /// applied by a defender's reaction during the attacker's action therefore reports the defender even when
    /// <see cref="IProposalContext.UserId"/> (the combatant the engine attributes the mutation to) is the attacker.
    /// </summary>
    string? SourceOwnerId { get; }

    bool IsCancelled { get; }

    string? CancelDetailId { get; }

    void Cancel(string? detailId = null);
}

internal sealed class ProposalContext : IProposalContext
{
    private readonly RuleExecutionContext context;
    private readonly EffectPhase phase;
    private bool isActive = true;
    private ActionPlanView? actionPlanView;
    private ActionExecutionView? actionExecutionView;
    private DamageProposalView? damageView;
    private StatStageProposalView? statStageView;
    private TokenApplicationView? tokenApplicationView;

    public ProposalContext(RuleExecutionContext context)
    {
        this.context = context ?? throw new ArgumentNullException(nameof(context));
        phase = context.CurrentPhase ?? throw new InvalidOperationException("Cannot create a proposal context without an active phase.");
    }

    public EffectPhase Phase => phase;

    public IBattleOperations Operations
    {
        get
        {
            EnsureActive();
            return context.Operations;
        }
    }

    public string UserId => context.User.Id;

    public string? TargetId => context.Target?.Id;

    public string? IncomingCombatantId => context.Incoming?.Id;

    public string? TechniqueId => context.Action.Technique?.Id;

    public string? SourceOwnerId => context.SourceOwnerId;

    public string? SourceSideId => context.SourceSideId;

    public string? SourceTokenId => context.SourceToken?.Id;

    public string? SourceTraitId => context.SourceTraitId;

    public string? SourceSlotId => context.SourceSlotId;

    public bool IsSwitchAction => context.Action.Choice.Kind == TurnChoiceKind.Switch;

    public bool IsContinuationRelease => context.Action.IsContinuationRelease;

    public bool ActionHit => context.ActionHit;

    public int DamageDealt => context.DamageDealt;

    public int HitNumber => context.HitNumber;

    public DamageOrigin? DamageOrigin => context.DamageOrigin;

    public string? EventTokenId => context.EventTokenId;

    public IActionPlanProposal? ActionPlan =>
        phase == EffectPhase.PlanPriority
            ? actionPlanView ??= new ActionPlanView(this)
            : null;

    public IActionExecutionProposal? ActionExecution =>
        IsActionExecutionPhase(phase)
            ? actionExecutionView ??= new ActionExecutionView(this)
            : null;

    public IDamageProposal? Damage =>
        phase is EffectPhase.ModifyDamage or EffectPhase.BeforeDirectDamage
            ? damageView ??= new DamageProposalView(this)
            : null;

    public IStatStageProposal? StatStage =>
        phase == EffectPhase.BeforeStatStageChange && context.ProposedStatId is not null
            ? statStageView ??= new StatStageProposalView(this)
            : null;

    public ITokenApplicationProposal? TokenApplication =>
        phase == EffectPhase.BeforeTokenApply && context.ProposedTokenTarget is not null && context.EventTokenId is not null
            ? tokenApplicationView ??= new TokenApplicationView(this)
            : null;

    public void Deactivate() => isActive = false;

    public void SuppressTraits(string? combatantId = null, string? slotId = null, string? traitTag = null)
    {
        EnsureActive();
        var canonicalCombatantId = combatantId is null
            ? null
            : context.Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId))).Id;
        var normalizedSlotId = NormalizeOptionalId(slotId, nameof(slotId));
        var normalizedTraitTag = NormalizeOptionalId(traitTag, nameof(traitTag));
        context.SuppressedTraits.Add(new TraitSuppressionRule(canonicalCombatantId, normalizedSlotId, normalizedTraitTag));
    }

    public bool IsTraitSuppressed(string combatantId, string traitId, string? slotId = null)
    {
        var normalizedCombatantId = RulesetDefinition.RequireId(combatantId, nameof(combatantId));
        var normalizedTraitId = RulesetDefinition.RequireId(traitId, nameof(traitId));
        var normalizedSlotId = NormalizeOptionalId(slotId, nameof(slotId));
        return context.IsTraitSuppressed(normalizedCombatantId, normalizedTraitId, normalizedSlotId, context.Runtime.Ruleset);
    }

    private void EnsureActive()
    {
        if (!isActive)
        {
            throw new InvalidOperationException("Proposal context can only be modified while its phase callback is active.");
        }
    }

    private static bool IsActionExecutionPhase(EffectPhase phase)
    {
        return phase is
            EffectPhase.BeforeAction or
            EffectPhase.BeforeAccuracy or
            EffectPhase.DetermineHitCount or
            EffectPhase.ModifyDamage or
            EffectPhase.AfterHit or
            EffectPhase.AfterAction;
    }

    private static string? NormalizeOptionalId(string? value, string paramName)
    {
        return value is null ? null : RulesetDefinition.RequireId(value, paramName);
    }

    private sealed class ActionPlanView(ProposalContext owner) : IActionPlanProposal
    {
        public int Priority => owner.context.Priority;

        public int ActionStat => owner.context.ActionStat;

        public bool ReverseActionOrder => owner.context.ReverseActionOrder;

        public void ModifyPriority(int delta)
        {
            owner.EnsureActive();
            owner.context.Priority = BattleEngine.SaturatingAddInt32(owner.context.Priority, delta);
        }

        public void SetPriority(int priority)
        {
            owner.EnsureActive();
            owner.context.Priority = priority;
        }

        public void ScaleActionStat(decimal factor)
        {
            owner.EnsureActive();
            ProposalMutations.ScaleActionStat(owner.context, factor);
        }

        public void SetActionStat(int actionStat)
        {
            owner.EnsureActive();
            owner.context.ActionStat = Math.Max(0, actionStat);
        }

        public void SetReverseActionOrder(bool reversed = true)
        {
            owner.EnsureActive();
            owner.context.ReverseActionOrder = reversed;
        }
    }

    private sealed class ActionExecutionView(ProposalContext owner) : IActionExecutionProposal
    {
        public bool IsBlocked => owner.context.ActionBlocked;

        public string? BlockDetailId => owner.context.BlockDetailId;

        public decimal AccuracyMultiplier => owner.context.AccuracyMultiplier;

        public decimal ChanceMultiplier => owner.context.ChanceMultiplier;

        public int HitCount => owner.context.HitCount;

        public int CriticalStage => owner.context.CriticalStage;

        public int ResourceCost => owner.context.ResourceCost;

        public int? EffectiveBasePower => owner.context.EffectiveBasePower;

        public string? TechniqueAffinityOverride => owner.context.TechniqueAffinityOverride;

        public string? EffectiveTechniqueAffinityId => owner.context.EffectiveTechniqueAffinityId;

        public string? OffenseStatOverrideId => owner.context.OffenseStatOverrideId;

        public ActorSelector? OffenseStatOverrideActor => owner.context.OffenseStatOverrideActor;

        public string? DefenseStatOverrideId => owner.context.DefenseStatOverrideId;

        public ActorSelector? DefenseStatOverrideActor => owner.context.DefenseStatOverrideActor;

        public void BlockAction(string? detailId = null)
        {
            owner.EnsureActive();
            if (owner.phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy))
            {
                throw new InvalidOperationException(
                    $"{nameof(BlockAction)} is only valid during {nameof(EffectPhase.BeforeAction)} or {nameof(EffectPhase.BeforeAccuracy)} (current phase: {owner.phase}).");
            }

            ProposalMutations.BlockAction(owner.context, NormalizeOptionalId(detailId, nameof(detailId)));
        }

        public void ScaleAccuracy(decimal factor)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(ScaleAccuracy));
            if (owner.phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy))
            {
                throw new InvalidOperationException(
                    $"{nameof(ScaleAccuracy)} is only valid during {nameof(EffectPhase.BeforeAction)} or {nameof(EffectPhase.BeforeAccuracy)} (current phase: {owner.phase}).");
            }

            ProposalMutations.ScaleAccuracy(owner.context, factor);
        }

        public void ScaleChance(decimal factor)
        {
            owner.EnsureActive();
            ProposalMutations.ScaleChance(owner.context, factor);
        }

        public void SetHitCount(int hitCount)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(SetHitCount));
            EnsureHitLoopPhase(nameof(SetHitCount));
            owner.context.HitCount = Math.Clamp(hitCount, 1, BattleEngine.MaximumHitCount);
        }

        public void ModifyCriticalStage(int delta)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(ModifyCriticalStage));
            EnsureHitLoopPhase(nameof(ModifyCriticalStage));
            owner.context.CriticalStage = BattleEngine.SaturatingAddInt32(owner.context.CriticalStage, delta);
        }

        public void ModifyResourceCost(int delta)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(ModifyResourceCost));
            EnsurePhase(EffectPhase.BeforeAction, nameof(ModifyResourceCost));
            owner.context.ResourceCost = BattleEngine.SaturatingAddInt32(owner.context.ResourceCost, delta);
        }

        public void SetResourceCost(int resourceCost)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(SetResourceCost));
            EnsurePhase(EffectPhase.BeforeAction, nameof(SetResourceCost));
            owner.context.ResourceCost = Math.Max(0, resourceCost);
        }

        public void SetBasePower(int power)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(SetBasePower));
            EnsureDamageSetupOverridePhase(nameof(SetBasePower));
            owner.context.EffectiveBasePower = Math.Max(0, power);
        }

        public void OverrideTechniqueAffinity(string affinityId)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(OverrideTechniqueAffinity));
            EnsureDamageSetupOverridePhase(nameof(OverrideTechniqueAffinity));
            owner.context.TechniqueAffinityOverride = RulesetDefinition.RequireId(affinityId, nameof(affinityId));
        }

        public void OverrideOffenseStat(string statId, ActorSelector sourceActor = ActorSelector.User)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(OverrideOffenseStat));
            EnsureDamageSetupOverridePhase(nameof(OverrideOffenseStat));
            var normalizedStatId = RulesetDefinition.RequireId(statId, nameof(statId));
            var validatedActor = FormulaExpression.RequireCombatantSelector(sourceActor, nameof(sourceActor));
            owner.context.OffenseStatOverrideId = normalizedStatId;
            owner.context.OffenseStatOverrideActor = validatedActor;
        }

        public void OverrideDefenseStat(string statId, ActorSelector sourceActor = ActorSelector.Target)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(OverrideDefenseStat));
            EnsureDamageSetupOverridePhase(nameof(OverrideDefenseStat));
            var normalizedStatId = RulesetDefinition.RequireId(statId, nameof(statId));
            var validatedActor = FormulaExpression.RequireCombatantSelector(sourceActor, nameof(sourceActor));
            owner.context.DefenseStatOverrideId = normalizedStatId;
            owner.context.DefenseStatOverrideActor = validatedActor;
        }

        public void BypassTokenTag(string tokenTag, decimal? damageMultiplier = null, string? detailId = null)
        {
            owner.EnsureActive();
            if (owner.phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.ModifyDamage))
            {
                throw new InvalidOperationException(
                    $"{nameof(BypassTokenTag)} is only valid during {nameof(EffectPhase.BeforeAction)}, {nameof(EffectPhase.BeforeAccuracy)}, {nameof(EffectPhase.DetermineHitCount)}, or {nameof(EffectPhase.ModifyDamage)} (current phase: {owner.phase}).");
            }

            var tag = RulesetDefinition.RequireId(tokenTag, nameof(tokenTag));
            var normalizedDetailId = NormalizeOptionalId(detailId, nameof(detailId));
            ProposalMutations.BypassTokenTag(
                owner.context,
                tag,
                damageMultiplier is { } factor ? () => factor : null,
                normalizedDetailId);
        }

        public string? RedirectTargetId => owner.context.RedirectTargetId;

        public void RedirectTarget(string combatantId, string? detailId = null)
        {
            owner.EnsureActive();
            EnsureTechniqueAction(nameof(RedirectTarget));
            EnsurePhase(EffectPhase.BeforeAction, nameof(RedirectTarget));
            var state = owner.context.Runtime.State;
            var target = state.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
            if (!CombatantEligibility.IsActiveLiving(state, target))
            {
                throw new InvalidOperationException(
                    $"{nameof(RedirectTarget)} requires an active, living combatant ('{target.Id}' is benched or defeated).");
            }

            var normalizedDetailId = NormalizeOptionalId(detailId, nameof(detailId));
            owner.context.RedirectTargetId = target.Id;
            owner.context.RedirectDetailId = normalizedDetailId;
        }

        private void EnsureTechniqueAction(string operationName)
        {
            if (owner.context.Action.Technique is null)
            {
                throw new InvalidOperationException($"{operationName} is only valid for technique actions.");
            }
        }

        private void EnsurePhase(EffectPhase expected, string operationName)
        {
            if (owner.phase != expected)
            {
                throw new InvalidOperationException(
                    $"{operationName} is only valid during {nameof(EffectPhase)}.{expected} (current phase: {owner.phase}).");
            }
        }

        private void EnsureHitLoopPhase(string operationName)
        {
            if (owner.phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.ModifyDamage or EffectPhase.AfterHit))
            {
                throw new InvalidOperationException(
                    $"{operationName} is only valid before {nameof(EffectPhase.AfterAction)} (current phase: {owner.phase}).");
            }
        }

        private void EnsureDamageSetupOverridePhase(string operationName)
        {
            if (owner.phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
            {
                throw new InvalidOperationException(
                    $"{operationName} is only valid during {nameof(EffectPhase.BeforeAction)}, {nameof(EffectPhase.BeforeAccuracy)}, {nameof(EffectPhase.DetermineHitCount)}, or {nameof(EffectPhase.AfterHit)} (current phase: {owner.phase}).");
            }
        }
    }

    private sealed class DamageProposalView(ProposalContext owner) : IDamageProposal
    {
        public decimal Amount => owner.context.DamageValue;

        public bool CanCancel => owner.phase == EffectPhase.BeforeDirectDamage;

        public bool IsCancelled => owner.context.ProposalCancelled;

        public string? CancelDetailId => owner.context.ProposalCancelDetailId;

        public DamageOrigin? Origin => owner.context.DamageOrigin;

        public IReadOnlyList<CalculationModifier> Modifiers => owner.context.DamageModifiers.AsReadOnly();

        public void Scale(decimal factor, string? detailId = null)
        {
            owner.EnsureActive();
            var normalizedDetailId = NormalizeOptionalId(detailId, nameof(detailId));
            if (owner.context.ProposalCancelled || owner.context.DamageValue <= 0)
            {
                return;
            }

            BattleEngine.ApplyDamageFactor(
                owner.context,
                factor,
                normalizedDetailId ?? owner.context.SourceToken?.Id ?? "damage.modified");
        }

        public void SetAmount(decimal amount, string? detailId = null)
        {
            owner.EnsureActive();
            var normalizedDetailId = NormalizeOptionalId(detailId, nameof(detailId));
            if (owner.context.ProposalCancelled)
            {
                return;
            }

            var clamped = Math.Max(0m, amount);
            var before = owner.context.DamageValue;
            owner.context.DamageValue = clamped;
            if (before != clamped)
            {
                owner.context.DamageModifiers.Add(new CalculationModifier(
                    normalizedDetailId ?? owner.context.SourceToken?.Id ?? "damage.override",
                    before,
                    clamped,
                    clamped));
            }
        }

        public void PreserveHealthFloor(string targetCombatantId, int floor, string? detailId = null)
        {
            owner.EnsureActive();
            var target = owner.context.Runtime.State.GetCombatant(RulesetDefinition.RequireId(targetCombatantId, nameof(targetCombatantId)));
            var normalizedDetailId = NormalizeOptionalId(detailId, nameof(detailId));
            if (owner.context.ProposalCancelled || owner.context.DamageValue <= 0)
            {
                return;
            }

            ProposalMutations.PreserveHealthFloor(owner.context, target, floor, normalizedDetailId ?? "health-floor");
        }

        public void Cancel(string? detailId = null)
        {
            owner.EnsureActive();
            if (!CanCancel)
            {
                throw new InvalidOperationException(
                    $"Damage proposal cancellation is only supported during {nameof(EffectPhase)}.{nameof(EffectPhase.BeforeDirectDamage)}.");
            }

            var normalizedDetailId = NormalizeOptionalId(detailId, nameof(detailId));
            if (owner.context.ProposalCancelled)
            {
                return;
            }

            ProposalMutations.CancelProposal(owner.context, normalizedDetailId);
        }
    }

    private sealed class StatStageProposalView(ProposalContext owner) : IStatStageProposal
    {
        public string StatId => owner.context.ProposedStatId!;

        public int Delta => owner.context.ProposedStatStageDelta;

        public bool IsCancelled => owner.context.ProposalCancelled;

        public string? CancelDetailId => owner.context.ProposalCancelDetailId;

        public void ScaleDelta(decimal factor)
        {
            owner.EnsureActive();
            if (owner.context.ProposalCancelled)
            {
                return;
            }

            ProposalMutations.ScaleStatStageDelta(owner.context, factor);
        }

        public void SetDelta(int delta)
        {
            owner.EnsureActive();
            if (owner.context.ProposalCancelled)
            {
                return;
            }

            owner.context.ProposedStatStageDelta = delta;
        }

        public void Cancel(string? detailId = null)
        {
            owner.EnsureActive();
            var normalizedDetailId = NormalizeOptionalId(detailId, nameof(detailId));
            if (owner.context.ProposalCancelled)
            {
                return;
            }

            ProposalMutations.CancelProposal(owner.context, normalizedDetailId);
        }
    }

    private sealed class TokenApplicationView(ProposalContext owner) : ITokenApplicationProposal
    {
        private readonly BattleTarget target = ToBattleTarget(owner.context.ProposedTokenTarget!);

        public string TokenId => owner.context.EventTokenId!;

        public TokenDefinition? TokenDefinition => owner.context.EventTokenDefinition;

        public BattleTarget Target => target;

        public string? SourceOwnerId => owner.context.ProposedTokenSourceOwnerId;

        public bool IsCancelled => owner.context.ProposalCancelled;

        public string? CancelDetailId => owner.context.ProposalCancelDetailId;

        public void Cancel(string? detailId = null)
        {
            owner.EnsureActive();
            var normalizedDetailId = NormalizeOptionalId(detailId, nameof(detailId));
            if (owner.context.ProposalCancelled)
            {
                return;
            }

            ProposalMutations.CancelProposal(owner.context, normalizedDetailId);
        }

        private static BattleTarget ToBattleTarget(TokenApplicationTarget proposedTarget)
        {
            if (proposedTarget.CombatantId is not null)
            {
                return BattleTarget.Combatant(proposedTarget.CombatantId);
            }

            if (proposedTarget.SideId is not null)
            {
                return BattleTarget.Side(proposedTarget.SideId);
            }

            return BattleTarget.Field();
        }
    }
}

/// <summary>
/// Single decision site for proposal mutations shared by declarative atoms (which keep their legacy
/// formula-evaluation conditions and raw <c>detailId</c> labels) and the public proposal views (which add
/// phase validation and identifier normalization at the public boundary).
/// </summary>
internal static class ProposalMutations
{
    public static void BlockAction(RuleExecutionContext context, string? detailId)
    {
        context.ActionBlocked = true;
        context.BlockDetailId = detailId;
    }

    public static void ScaleActionStat(RuleExecutionContext context, decimal factor)
    {
        if (context.ActionStat <= 0)
        {
            return;
        }

        var modified = decimal.Floor(FormulaEvaluator.SafeMultiply(context.ActionStat, factor));
        if (factor > 0)
        {
            modified = Math.Max(1, modified);
        }

        context.ActionStat = Math.Max(0, BattleEngine.FloorToInt32(modified));
    }

    public static void ScaleAccuracy(RuleExecutionContext context, decimal factor)
    {
        context.AccuracyMultiplier = FormulaEvaluator.SafeMultiply(context.AccuracyMultiplier, Math.Max(0m, factor));
    }

    public static void ScaleChance(RuleExecutionContext context, decimal factor)
    {
        context.ChanceMultiplier = FormulaEvaluator.SafeMultiply(context.ChanceMultiplier, Math.Max(0m, factor));
    }

    public static void PreserveHealthFloor(RuleExecutionContext context, CombatantState target, int floor, string label)
    {
        var safeFloor = Math.Max(0, floor);
        var maximumDamage = Math.Max(0, target.CurrentHealth - safeFloor);
        if (context.DamageValue <= maximumDamage)
        {
            return;
        }

        var before = context.DamageValue;
        context.DamageValue = maximumDamage;
        context.DamageModifiers.Add(new CalculationModifier(label, before, context.DamageValue, safeFloor));
    }

    public static void ScaleStatStageDelta(RuleExecutionContext context, decimal factor)
    {
        if (context.ProposedStatStageDelta == 0)
        {
            return;
        }

        var scaled = decimal.Truncate(FormulaEvaluator.SafeMultiply(context.ProposedStatStageDelta, factor));
        context.ProposedStatStageDelta = scaled >= int.MaxValue
            ? int.MaxValue
            : scaled <= int.MinValue
                ? int.MinValue
                : (int)scaled;
    }

    /// <summary>
    /// Cancels the active proposal. Direct damage is zeroed during <see cref="EffectPhase.BeforeDirectDamage"/>
    /// and the stat-stage delta is zeroed during <see cref="EffectPhase.BeforeStatStageChange"/>.
    /// </summary>
    public static void CancelProposal(RuleExecutionContext context, string? detailId)
    {
        context.ProposalCancelled = true;
        context.ProposalCancelDetailId = detailId;
        if (context.CurrentPhase == EffectPhase.BeforeDirectDamage)
        {
            context.DamageValue = 0m;
        }
        else if (context.CurrentPhase == EffectPhase.BeforeStatStageChange)
        {
            context.ProposedStatStageDelta = 0;
        }
    }

    /// <summary>
    /// Registers a token-tag bypass bound to the current target. During <see cref="EffectPhase.ModifyDamage"/> the
    /// bypass is registered once per target and <paramref name="damageMultiplier"/> is evaluated (lazily) and applied
    /// to the current hit only when the target holds a matching defensive token; in earlier phases the multiplier is
    /// evaluated immediately and stored on the rule.
    /// </summary>
    public static void BypassTokenTag(
        RuleExecutionContext context,
        string tag,
        Func<decimal>? damageMultiplier,
        string? detailId)
    {
        var boundTargetId = context.Target?.Id;
        var boundTargetSideId = context.Target?.SideId;
        if (context.CurrentPhase == EffectPhase.ModifyDamage)
        {
            if (!context.BypassedTokenRules.Any(r =>
                    r.DamageMultiplier is null &&
                    string.Equals(r.TokenTag, tag, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(r.TargetCombatantId, boundTargetId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(r.TargetSideId, boundTargetSideId, StringComparison.OrdinalIgnoreCase)))
            {
                context.BypassedTokenRules.Add(new TokenBypassRule(tag, damageMultiplier: null, detailId: null, boundTargetId, boundTargetSideId));
            }

            if (damageMultiplier is not null &&
                context.Target is not null &&
                BattleEngine.HasMatchingDefensiveToken(context, context.Target, tag))
            {
                BattleEngine.ApplyDamageFactor(context, damageMultiplier(), detailId ?? $"bypass.{tag}");
            }

            return;
        }

        decimal? multiplier = damageMultiplier?.Invoke();
        context.BypassedTokenRules.Add(new TokenBypassRule(tag, multiplier, detailId, boundTargetId, boundTargetSideId));
    }
}
