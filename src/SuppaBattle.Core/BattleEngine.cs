using System.Diagnostics;

namespace SuppaBattle.Core;

public sealed class BattleEngine
{
    internal const int MaximumHitCount = 100;

    private static readonly EffectExecutionStage[] OrderedExecutionStages =
    [
        EffectExecutionStage.ScopeModifier,
        EffectExecutionStage.Standard,
    ];

    private readonly RulesetDefinition ruleset;
    private readonly IRandomSource random;
    private readonly IProposalInterceptor? proposalInterceptor;
    private readonly ICustomEffectRuntime? customEffectRuntime;
    private readonly IReadOnlyList<RulesetScriptHook> rulesetScriptHooks;

    public BattleEngine(RulesetDefinition ruleset, IRandomSource random)
        : this(ruleset, random, proposalInterceptor: null)
    {
    }

    /// <summary>
    /// Creates an engine that additionally invokes <paramref name="proposalInterceptor"/> once per
    /// <see cref="EffectExecutionStage"/> for every resolved effect phase, after the declarative atoms of that stage.
    /// </summary>
    public BattleEngine(RulesetDefinition ruleset, IRandomSource random, IProposalInterceptor? proposalInterceptor)
        : this(ruleset, random, proposalInterceptor, customEffectRuntime: null)
    {
    }

    /// <summary>
    /// Creates an engine that additionally runs <see cref="AtomKind.InvokeScript"/> atoms and
    /// <see cref="RulesetDefinition.ScriptHooks"/> through <paramref name="customEffectRuntime"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="customEffectRuntime"/> is <see langword="null"/> and
    /// <see cref="RulesetDefinition.RequiresCustomEffectRuntime"/> is <see langword="true"/> (this also applies to the
    /// overloads without a runtime). Pass <see cref="NoOpCustomEffectRuntime.Instance"/> to skip scripts on purpose.
    /// </exception>
    public BattleEngine(
        RulesetDefinition ruleset,
        IRandomSource random,
        IProposalInterceptor? proposalInterceptor,
        ICustomEffectRuntime? customEffectRuntime)
    {
        this.ruleset = ruleset;
        this.random = random;
        this.proposalInterceptor = proposalInterceptor;
        this.customEffectRuntime = customEffectRuntime;
        rulesetScriptHooks = ruleset?.ScriptHooks ?? [];
        if (customEffectRuntime is null && ruleset?.CustomEffectRuntimeBinding is { } binding)
        {
            throw new InvalidOperationException(
                $"Ruleset '{ruleset.Id}' binds script hooks ({binding}) and requires an {nameof(ICustomEffectRuntime)}. " +
                $"Pass a runtime, or {nameof(NoOpCustomEffectRuntime)}.{nameof(NoOpCustomEffectRuntime.Instance)} to skip scripts on purpose.");
        }
    }

    /// <summary>
    /// Creates an operations facade over <paramref name="state"/> that mutates the supplied state in place
    /// using this engine's ruleset, random source, interception hooks, and event/calculation logs.
    /// Clone <paramref name="state"/> first for speculative or what-if evaluation.
    /// </summary>
    public IBattleOperations CreateOperations(BattleState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return CreateBattleOperations(state);
    }

    // Keep in sync with ApplyAtom and ApplyResolvedEffects; verified by AtomExhaustivenessAndTokenBlockerTests.
    public static bool IsSupportedAtomKind(AtomKind kind)
    {
        return kind switch
        {
            AtomKind.FailAction or
            AtomKind.ApplyToken or
            AtomKind.ClearToken or
            AtomKind.DealDamage or
            AtomKind.Heal or
            AtomKind.ModifyDamage or
            AtomKind.DamageAndFailAction or
            AtomKind.SelfFaint or
            AtomKind.QueueContinuation or
            AtomKind.SwitchActive or
            AtomKind.ForceSwitch or
            AtomKind.TransferTokens or
            AtomKind.ModifyPriority or
            AtomKind.ModifyActionStat or
            AtomKind.ModifyAccuracy or
            AtomKind.PreserveHealthFloor or
            AtomKind.SetHitCount or
            AtomKind.ModifyCriticalStage or
            AtomKind.ModifyStatStage or
            AtomKind.ResetStatStages or
            AtomKind.ActivateTrait or
            AtomKind.ClearTraitSlot or
            AtomKind.ClearTokensByTag or
            AtomKind.BlockTokenApplication or
            AtomKind.SetTechniqueLock or
            AtomKind.ClearTechniqueLock or
            AtomKind.SetProperty or
            AtomKind.ClearProperty or
            AtomKind.CancelProposal or
            AtomKind.ModifyStatStageDelta or
            AtomKind.SetTraitSlot or
            AtomKind.SwapTraitSlot or
            AtomKind.SuppressTraits or
            AtomKind.SetAffinities or
            AtomKind.AddAffinity or
            AtomKind.ClearAffinity or
            AtomKind.ModifyResource or
            AtomKind.ModifyResourceCost or
            AtomKind.TransferStatStages or
            AtomKind.CopyStatStages or
            AtomKind.StealPositiveStatStages or
            AtomKind.ModifyChance or
            AtomKind.ModifyBasePower or
            AtomKind.OverrideTechniqueAffinity or
            AtomKind.OverrideOffenseStat or
            AtomKind.OverrideDefenseStat or
            AtomKind.BypassTokenTag or
            AtomKind.ReverseActionOrder or
            AtomKind.InvokeScript => true,
            _ => false,
        };
    }

    /// <summary>
    /// Returns the explicit intra-phase stage in which atoms of <paramref name="kind"/> resolve.
    /// Scope modifiers (trait suppression, token-tag bypass, chance scaling) resolve before standard atoms.
    /// </summary>
    public static EffectExecutionStage GetExecutionStage(AtomKind kind)
    {
        return kind switch
        {
            AtomKind.SuppressTraits or
            AtomKind.BypassTokenTag or
            AtomKind.ModifyChance => EffectExecutionStage.ScopeModifier,
            _ => EffectExecutionStage.Standard,
        };
    }

    public TurnResult ExecuteRound(BattleState state, params TurnChoice[] choices)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(choices);

        var working = state.Clone();
        var operations = CreateBattleOperations(working);
        var runtime = operations.Runtime;
        var planned = choices.Select((choice, index) => Plan(choice, index, operations)).ToArray();

        foreach (var action in planned)
        {
            runtime.RegisterPlan(action.UserId, action.Technique);
        }

        var reverseActionOrder = planned.Any(x => x.ReverseActionOrder);
        var ordered = reverseActionOrder
            ? planned.OrderByDescending(x => x.Priority).ThenBy(x => x.ActionStat).ThenBy(x => x.Sequence)
            : planned.OrderByDescending(x => x.Priority).ThenByDescending(x => x.ActionStat).ThenBy(x => x.Sequence);

        foreach (var action in ordered)
        {
            ExecuteAction(action, operations);
            runtime.MarkActed(action.UserId);
        }

        ApplyEndRoundEffects(operations);
        TickTokens(operations);
        working.AdvanceRound();
        return new TurnResult(working, operations.Events, operations.Calculations);
    }

    /// <summary>
    /// Fires the <see cref="EffectPhase.SwitchIn"/> effects of the combatants that are active when the battle begins, as
    /// if each had just entered: the entering combatant is the user, the target and the incoming combatant. They enter in
    /// descending action-stat order, and equal action stats are ordered with the random source. Hosts call it once, on
    /// the initial state, before the first round. It does not advance the round or tick tokens.
    /// </summary>
    public TurnResult StartBattle(BattleState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var working = state.Clone();
        var operations = CreateBattleOperations(working);
        foreach (var entrant in OrderEntrants(working, operations))
        {
            if (!CombatantEligibility.IsActiveLiving(working, entrant))
            {
                continue;
            }

            var action = new PlannedAction(
                TurnChoice.Switch(entrant.Id, entrant.Id),
                entrant.Id,
                Technique: null,
                Sequence: 0,
                Priority: 0,
                ActionStat: 0,
                IsContinuationRelease: false);
            var context = new RuleExecutionContext(operations, action, entrant, entrant, entrant, null, entrant.SideId, null);
            ApplyEffects(EffectPhase.SwitchIn, context, includeTechnique: false);
        }

        return new TurnResult(working, operations.Events, operations.Calculations);
    }

    private IReadOnlyList<CombatantState> OrderEntrants(BattleState state, BattleOperations operations)
    {
        var ordered = new List<CombatantState>();
        var groups = state.Sides
            .Select(side => state.GetCombatant(side.ActiveCombatantId))
            .Where(combatant => !combatant.IsDefeated)
            .GroupBy(combatant => combatant.GetEffectiveStat(ruleset.StatSchema.Action))
            .OrderByDescending(group => group.Key);
        foreach (var group in groups)
        {
            var tied = group.ToList();
            while (tied.Count > 1)
            {
                var index = operations.RollRandom(tied.Count);
                ordered.Add(tied[index]);
                tied.RemoveAt(index);
            }

            ordered.AddRange(tied);
        }

        return ordered;
    }

    /// <summary>
    /// Returns whether a technique lock held by the combatant makes <paramref name="techniqueId"/> fail before acting: one
    /// of its active traits or tokens has a <see cref="EffectPhase.BeforeAction"/> fail effect, without a chance, whose
    /// guard requires <see cref="GuardKind.TechniqueLockMismatch"/> and holds for that technique. Hosts use it to leave
    /// such techniques out of the choices they offer. It draws no random numbers and does not change the state.
    /// </summary>
    public bool IsBlockedByTechniqueLock(BattleState state, string combatantId, string techniqueId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(combatantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(techniqueId);

        var user = state.GetCombatant(combatantId);
        var technique = ruleset.GetTechnique(techniqueId);
        if (user.TechniqueLocks.Count == 0)
        {
            return false;
        }

        var operations = CreateBattleOperations(state);
        var action = new PlannedAction(
            TurnChoice.UseTechnique(user.Id, technique.Id, user.Id),
            user.Id,
            technique,
            Sequence: 0,
            technique.Priority,
            ActionStat: 0,
            IsContinuationRelease: false);
        var context = new RuleExecutionContext(operations, action, user, Target: null, Incoming: null, null, null, null);
        var effects = new List<ResolvedEffectAtom>();
        CollectCombatantEffects(effects, user, EffectPhase.BeforeAction, context, CombatantEffectScope.EligibleWithOptIns);
        return effects.Any(effect =>
            effect.Atom is { Kind: AtomKind.FailAction, ChancePercent: null, Guard: { } guard } &&
            RequiresTechniqueLockMismatch(guard) &&
            GuardEvaluator.Evaluate(guard, context with
            {
                SourceOwnerId = effect.SourceOwnerId,
                SourceSideId = effect.SourceSideId,
                SourceToken = effect.SourceToken,
                SourceTraitId = effect.SourceTraitId,
                SourceSlotId = effect.SourceSlotId,
            }));
    }

    private static bool RequiresTechniqueLockMismatch(GuardExpression guard) =>
        guard.Kind == GuardKind.TechniqueLockMismatch ||
        (guard.Kind == GuardKind.All && guard.Children.Any(RequiresTechniqueLockMismatch));

    public TurnResult ReplaceDefeatedActiveCombatant(BattleState state, string sideId, string incomingCombatantId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(sideId);
        ArgumentException.ThrowIfNullOrWhiteSpace(incomingCombatantId);

        var working = state.Clone();
        var operations = CreateBattleOperations(working);
        var side = working.GetSide(sideId);
        var outgoing = working.GetCombatant(side.ActiveCombatantId);
        if (!outgoing.IsDefeated)
        {
            throw new InvalidOperationException($"Active combatant '{outgoing.Id}' on side '{sideId}' is not defeated.");
        }

        var incoming = working.GetCombatant(incomingCombatantId);
        if (!string.Equals(outgoing.SideId, incoming.SideId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Combatant '{incoming.Id}' is not on side '{outgoing.SideId}'.");
        }

        if (incoming.IsDefeated)
        {
            throw new InvalidOperationException($"Incoming combatant '{incoming.Id}' is defeated.");
        }

        if (string.Equals(outgoing.Id, incoming.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Incoming combatant is already active.");
        }

        var action = new PlannedAction(
            TurnChoice.Switch(outgoing.Id, incoming.Id),
            outgoing.Id,
            Technique: null,
            Sequence: 0,
            Priority: 0,
            ActionStat: 0,
            IsContinuationRelease: false);

        operations.ExecuteReplacementSwitch(action, outgoing, incoming, "replacement");
        return new TurnResult(working, operations.Events, operations.Calculations);
    }

    private BattleOperations CreateBattleOperations(BattleState state)
    {
        var runtime = new BattleRuntime(state, ruleset, random);
        return new BattleOperations(runtime, ApplyEffects);
    }

    private PlannedAction Plan(TurnChoice choice, int sequence, BattleOperations operations)
    {
        var user = operations.State.GetCombatant(choice.UserId);
        if (!operations.State.IsActiveCombatant(user.Id))
        {
            throw new InvalidOperationException($"Combatant '{user.Id}' is not active.");
        }

        if (choice.Kind == TurnChoiceKind.Switch)
        {
            return new PlannedAction(choice, user.Id, Technique: null, sequence, Priority: 6, user.GetEffectiveStat(ruleset.StatSchema.Action), IsContinuationRelease: false);
        }

        var release = user.PendingTechniqueId is not null;
        var techniqueId = user.PendingTechniqueId ?? choice.TechniqueId ?? throw new InvalidOperationException("Technique choice is missing.");
        var selectedTechnique = ruleset.GetTechnique(techniqueId);
        if (!user.TechniqueIds.Contains(selectedTechnique.Id, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Combatant '{user.Id}' cannot use technique '{selectedTechnique.Id}'.");
        }

        var technique = ResolveResourceFallback(user, selectedTechnique) ?? selectedTechnique;
        var resourceFallbackSourceId = string.Equals(technique.Id, selectedTechnique.Id, StringComparison.OrdinalIgnoreCase)
            ? null
            : selectedTechnique.Id;
        var priority = technique.Priority;
        var actionStat = user.GetEffectiveStat(ruleset.StatSchema.Action);
        var action = new PlannedAction(choice, user.Id, technique, sequence, priority, actionStat, release, resourceFallbackSourceId);
        var target = ResolveTarget(action, operations.State);
        var context = new RuleExecutionContext(
            operations,
            action,
            user,
            target,
            Incoming: null,
            SourceOwnerId: null,
            SourceSideId: null,
            SourceToken: null)
        {
            Priority = priority,
            ActionStat = actionStat,
        };

        ApplyEffects(EffectPhase.PlanPriority, context, includeTechnique: true);
        return action with
        {
            Priority = context.Priority,
            ActionStat = context.ActionStat,
            ReverseActionOrder = context.ReverseActionOrder,
        };
    }

    private TechniqueDefinition? ResolveResourceFallback(CombatantState user, TechniqueDefinition selectedTechnique)
    {
        if (user.CanPayTechniqueResource(selectedTechnique))
        {
            return null;
        }

        if (ruleset.ResourceExhaustion.FallbackTechniqueId is not { } fallbackTechniqueId)
        {
            return null;
        }

        if (!AllActiveTechniquesAreResourceExhausted(user))
        {
            return null;
        }

        var fallback = ruleset.GetTechnique(fallbackTechniqueId);
        return string.Equals(fallback.Id, selectedTechnique.Id, StringComparison.OrdinalIgnoreCase)
            ? null
            : fallback;
    }

    private bool AllActiveTechniquesAreResourceExhausted(CombatantState user)
    {
        return user.TechniqueIds
            .Select(ruleset.GetTechnique)
            .All(technique => !user.CanPayTechniqueResource(technique));
    }

    private void ExecuteAction(PlannedAction action, BattleOperations operations)
    {
        var user = operations.State.GetCombatant(action.UserId);
        if (user.IsDefeated || !operations.State.IsActiveCombatant(user.Id))
        {
            return;
        }

        if (action.Choice.Kind == TurnChoiceKind.Switch)
        {
            var incoming = operations.State.GetCombatant(action.Choice.IncomingCombatantId ?? throw new InvalidOperationException("Switch choice is missing an incoming combatant."));
            var switchContext = new RuleExecutionContext(
                operations,
                action,
                user,
                incoming,
                incoming,
                SourceOwnerId: null,
                SourceSideId: null,
                SourceToken: null);

            ApplyEffects(EffectPhase.BeforeAction, switchContext, includeTechnique: false);
            if (switchContext.ActionBlocked)
            {
                operations.EmitEvent(BattleEventKind.ActionFailed, action.UserId, incoming.Id, detailId: switchContext.BlockDetailId);
                return;
            }

            operations.ExecuteSwitch(action, fireSwitchInEffects: true);
            return;
        }

        if (action.IsContinuationRelease)
        {
            // The release consumes the continuation whether or not the action succeeds; effects may queue another one.
            operations.SetPendingTechnique(user.Id, null);
        }

        var technique = action.Technique!;
        var target = ResolveTarget(action, operations.State);
        var context = new RuleExecutionContext(
            operations,
            action,
            user,
            target,
            Incoming: null,
            SourceOwnerId: null,
            SourceSideId: null,
            SourceToken: null)
        {
            ResourceCost = Math.Max(0, technique.ResourceCost),
        };

        ApplyEffects(EffectPhase.BeforeAction, context, includeTechnique: true);
        if (context.ActionBlocked)
        {
            operations.EmitEvent(BattleEventKind.ActionFailed, action.UserId, target?.Id, technique.Id, context.BlockDetailId);
            return;
        }

        if (action.ResourceFallbackSourceId is not null)
        {
            operations.EmitEvent(BattleEventKind.ResourceFallbackUsed, action.UserId, target?.Id, technique.Id, action.ResourceFallbackSourceId);
        }
        else if (!operations.TrySpendTechniqueResource(user.Id, technique, Math.Max(0, context.ResourceCost)))
        {
            operations.EmitEvent(BattleEventKind.ActionFailed, action.UserId, target?.Id, technique.Id, "resource.empty");
            return;
        }

        if (TryRedirectTarget(context, target, operations) is { } redirected)
        {
            target = redirected.Target;
            context = redirected;
            operations.EmitEvent(BattleEventKind.ActionRedirected, action.UserId, target!.Id, technique.Id, context.RedirectDetailId);
        }

        operations.EmitEvent(BattleEventKind.TechniqueUsed, action.UserId, target?.Id, technique.Id);
        ExecuteUsedTechnique(action, user, target, technique, operations, context);
        operations.SetLastTechnique(user.Id, technique.Id);
    }

    /// <summary>
    /// Applies a redirect requested during <see cref="EffectPhase.BeforeAction"/>. Returns the rebound context, or
    /// <see langword="null"/> when no redirect applies (none requested, same target, or the requested combatant is no
    /// longer active and living). Token-tag bypass rules bound to the previous target are rebound to the new one.
    /// </summary>
    private static RuleExecutionContext? TryRedirectTarget(
        RuleExecutionContext context,
        CombatantState? currentTarget,
        BattleOperations operations)
    {
        if (context.RedirectTargetId is not { } redirectTargetId ||
            string.Equals(redirectTargetId, currentTarget?.Id, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var newTarget = operations.State.GetCombatant(redirectTargetId);
        if (!CombatantEligibility.IsActiveLiving(operations.State, newTarget))
        {
            return null;
        }

        var bypassRules = context.BypassedTokenRules
            .Select(rule => currentTarget is not null &&
                            string.Equals(rule.TargetCombatantId, currentTarget.Id, StringComparison.OrdinalIgnoreCase)
                ? rule.Rebind(newTarget.Id, newTarget.SideId)
                : rule)
            .ToList();
        return context with { Target = newTarget, BypassedTokenRules = bypassRules };
    }

    private void ExecuteUsedTechnique(
        PlannedAction action,
        CombatantState user,
        CombatantState? target,
        TechniqueDefinition technique,
        BattleOperations operations,
        RuleExecutionContext context)
    {
        ApplyEffects(EffectPhase.BeforeAccuracy, context, includeTechnique: true);
        if (context.ActionBlocked)
        {
            operations.EmitEvent(BattleEventKind.ActionFailed, action.UserId, target?.Id, technique.Id, context.BlockDetailId);
            return;
        }

        var effectiveDealsDamage = EffectiveDealsDamage(technique, context);
        if (IsBlockedByNonDamagingAffinityImmunity(technique, target, context, effectiveDealsDamage))
        {
            operations.EmitEvent(BattleEventKind.TechniqueHadNoEffect, action.UserId, target!.Id, technique.Id);
            ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: false);
            return;
        }

        var effectiveAccuracy = CalculateAccuracy(technique, user, target, context.AccuracyMultiplier);
        if (!technique.BypassAccuracyCheck && effectiveAccuracy < 100 && operations.RollRandom(100) >= effectiveAccuracy)
        {
            operations.EmitEvent(BattleEventKind.TechniqueMissed, action.UserId, target?.Id, technique.Id);
            ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: true);
            return;
        }

        context.ActionHit = true;
        if (target is not null && effectiveDealsDamage)
        {
            ResolveDamage(action, user, target, operations, context);
        }

        ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: true);
    }

    private static CombatantState? ResolveTarget(PlannedAction action, BattleState state)
    {
        var technique = action.Technique!;
        if (technique.Targeting == TargetPolicy.Self)
        {
            return state.GetCombatant(action.UserId);
        }

        if (action.Choice.TargetSideId is not null)
        {
            return state.GetActiveCombatant(action.Choice.TargetSideId);
        }

        if (action.Choice.TargetId is null)
        {
            return null;
        }

        return state.GetCombatant(action.Choice.TargetId);
    }

    private void ResolveDamage(PlannedAction action, CombatantState user, CombatantState target, BattleOperations operations, RuleExecutionContext context)
    {
        var technique = action.Technique!;
        ApplyEffects(EffectPhase.DetermineHitCount, context, includeTechnique: true);

        var damageOrigin = new DamageOrigin(user.Id, NormalizeOptionalOriginId(technique.CategoryId));
        var damageSequence = operations.BeginDamageSequence(technique);
        var preHitChanceMultiplier = context.ChanceMultiplier;
        for (var hit = 1; hit <= Math.Clamp(context.HitCount, 1, MaximumHitCount); hit++)
        {
            if (target.IsDefeated)
            {
                break;
            }

            context.ChanceMultiplier = preHitChanceMultiplier;
            try
            {
                context.HitNumber = hit;
                var ignoreUnfavorableStagesOnCrit = ruleset.DamageModel.CriticalIgnoresUnfavorableStages;
                var isCritical = ignoreUnfavorableStagesOnCrit && RollCriticalHit(context.CriticalStage, operations);
                var ignoreUnfavorableStages = ignoreUnfavorableStagesOnCrit && isCritical;

                var offenseStatId = context.OffenseStatOverrideId ?? ruleset.StatSchema.GetOffenseStat(technique.CategoryId);
                var offenseActor = context.OffenseStatOverrideActor is { } offenseSelector
                    ? ActorSelectorResolver.ResolveActor(offenseSelector, context) ?? user
                    : user;
                var defenseStatId = context.DefenseStatOverrideId ?? ruleset.StatSchema.GetDefenseStat(technique.CategoryId);
                var defenseActor = context.DefenseStatOverrideActor is { } defenseSelector
                    ? ActorSelectorResolver.ResolveActor(defenseSelector, context) ?? target
                    : target;
                var offense = GetDamageOffenseStat(offenseActor, offenseStatId, ignoreUnfavorableStages);
                var defense = GetDamageDefenseStat(defenseActor, defenseStatId, ignoreUnfavorableStages);
                var effectivePower = context.EffectiveBasePower ?? technique.Power;
                var effectiveAffinityId = context.EffectiveTechniqueAffinityId;
                var baseDamage = CalculateBaseDamage(effectivePower, user, offense, defense);
                var affinity = ruleset.GetAffinityMultiplierBreakdown(
                    effectiveAffinityId,
                    target.AffinityIds,
                    technique.AffinityMultiplierOverrides);
                var modifiers = new List<CalculationModifier>();
                var finalDamage = CalculateModifiedDamage(effectiveAffinityId, user, baseDamage, affinity, modifiers);
                context.DamageValue = finalDamage;
                context.DamageModifiers = modifiers;
                var previousDamageOrigin = context.DamageOrigin;
                context.DamageOrigin = damageOrigin;
                try
                {
                    ApplyPreModifyDamageBypassMultipliers(context, target);
                    ApplyEffects(EffectPhase.ModifyDamage, context, includeTechnique: true);
                }
                finally
                {
                    context.DamageOrigin = previousDamageOrigin;
                }

                finalDamage = Math.Max(0, FloorToInt32(context.DamageValue));

                if (!ignoreUnfavorableStagesOnCrit)
                {
                    isCritical = RollCriticalHit(context.CriticalStage, operations);
                }

                if (finalDamage > 0 && isCritical)
                {
                    var before = finalDamage;
                    finalDamage = Math.Max(1, ScaleDamageWithFloor(before, ruleset.DamageModel.CriticalMultiplier, preserveMinimumOneForPositiveFactor: true));
                    modifiers.Add(new CalculationModifier("critical.multiplier", before, finalDamage, ruleset.DamageModel.CriticalMultiplier));
                }

                if (TryGetDamageVarianceRange(out var minVariance, out var maxVariance) && finalDamage > 0)
                {
                    var factor = RollDamageVariance(minVariance, maxVariance, operations);
                    var before = finalDamage;
                    finalDamage = ScaleDamageWithFloor(before, factor, preserveMinimumOneForPositiveFactor: true);
                    modifiers.Add(new CalculationModifier("damage.variance", before, finalDamage, factor));
                }

                operations.RecordCalculation(new CalculationTrace(
                    CalculationKind.Damage,
                    user.Id,
                    target.Id,
                    technique.Id,
                    baseDamage,
                    finalDamage,
                    modifiers,
                    hit));

                var applied = damageSequence.DealDamage(target.Id, finalDamage, technique.Id, damageOrigin);
                operations.Runtime.LastDamage = applied;
                context.DamageDealt = SaturatingAddInt32(context.DamageDealt, applied);

                ApplyEffects(EffectPhase.AfterHit, context, includeTechnique: true);
                if (applied == 0 && finalDamage == 0)
                {
                    operations.EmitEvent(BattleEventKind.TechniqueHadNoEffect, user.Id, target.Id, technique.Id);
                }
            }
            finally
            {
                context.ChanceMultiplier = preHitChanceMultiplier;
            }
        }
    }

    private decimal CalculateBaseDamage(int power, CombatantState user, int offense, int defense)
    {
        return string.Equals(ruleset.DamageModel.Kind, "levelScaled", StringComparison.OrdinalIgnoreCase)
            ? CalculateLevelScaledBaseDamage(GetDamageLevel(user), power, offense, defense)
            : Math.Max(1, power + offense - defense);
    }

    private int CalculateModifiedDamage(
        string? effectiveAffinityId,
        CombatantState user,
        decimal baseDamage,
        AffinityMultiplierBreakdown affinity,
        List<CalculationModifier> modifiers)
    {
        if (!string.Equals(ruleset.DamageModel.Kind, "levelScaled", StringComparison.OrdinalIgnoreCase))
        {
            var finalDamage = (int)baseDamage;
            if (affinity.Multiplier != 1m)
            {
                var before = finalDamage;
                finalDamage = Math.Max(0, (int)Math.Floor(finalDamage * affinity.Multiplier));
                modifiers.Add(CreateAffinityModifier(before, finalDamage, affinity));
            }

            return finalDamage;
        }

        var scaled = baseDamage;
        if (affinity.Multiplier != 1m)
        {
            var before = scaled;
            scaled *= affinity.Multiplier;
            modifiers.Add(CreateAffinityModifier(before, scaled, affinity));
        }

        if (HasSameAffinity(effectiveAffinityId, user) && ruleset.DamageModel.SameAffinityMultiplier != 1m)
        {
            var before = scaled;
            scaled *= ruleset.DamageModel.SameAffinityMultiplier;
            modifiers.Add(new CalculationModifier(
                "same-affinity.multiplier",
                before,
                scaled,
                ruleset.DamageModel.SameAffinityMultiplier));
        }

        return scaled <= 0m ? 0 : Math.Max(1, (int)Math.Floor(scaled));
    }

    private static CalculationModifier CreateAffinityModifier(
        decimal previousValue,
        decimal resultValue,
        AffinityMultiplierBreakdown affinity)
    {
        return new CalculationModifier("affinity.multiplier", previousValue, resultValue, affinity.Multiplier)
        {
            Factors = affinity.Factors
                .Select(factor => new CalculationModifierFactor(factor.DefenderAffinityId, factor.Multiplier))
                .ToArray(),
        };
    }

    private int GetDamageLevel(CombatantState user)
    {
        if (!string.IsNullOrWhiteSpace(ruleset.DamageModel.LevelStatId))
        {
            var level = user.GetStat(ruleset.DamageModel.LevelStatId);
            if (level > 0)
            {
                return level;
            }
        }

        return Math.Max(1, ruleset.DamageModel.DefaultLevel);
    }

    private static decimal CalculateLevelScaledBaseDamage(int level, int power, int offense, int defense)
    {
        var safeDefense = Math.Max(1, defense);
        var levelFactor = (2m * level / 5m) + 2m;
        var scaled = Math.Floor(levelFactor * power * offense / safeDefense);
        return Math.Floor(scaled / 50m) + 2m;
    }

    private static bool EffectiveDealsDamage(TechniqueDefinition technique, RuleExecutionContext context)
    {
        return PowerDamageGate.PowerOpensDamageGate(context.EffectiveBasePower ?? technique.Power, technique.CategoryId);
    }

    private static bool HasSameAffinity(string? effectiveAffinityId, CombatantState user)
    {
        return !string.IsNullOrWhiteSpace(effectiveAffinityId) &&
               user.AffinityIds.Contains(effectiveAffinityId, StringComparer.OrdinalIgnoreCase);
    }

    private bool IsBlockedByNonDamagingAffinityImmunity(
        TechniqueDefinition technique,
        CombatantState? target,
        RuleExecutionContext context,
        bool effectiveDealsDamage)
    {
        var effectiveAffinityId = context.EffectiveTechniqueAffinityId;
        if (effectiveDealsDamage ||
            !technique.CheckAffinityImmunity ||
            target is null ||
            string.IsNullOrWhiteSpace(effectiveAffinityId))
        {
            return false;
        }

        return ruleset.GetAffinityMultiplier(
            effectiveAffinityId,
            target.AffinityIds,
            technique.AffinityMultiplierOverrides) == 0m;
    }

    private static int GetDamageOffenseStat(CombatantState user, string statId, bool ignoreUnfavorableStages)
    {
        return ignoreUnfavorableStages && user.GetStatStage(statId) < 0
            ? user.GetStat(statId)
            : user.GetEffectiveStat(statId);
    }

    private static int GetDamageDefenseStat(CombatantState target, string statId, bool ignoreUnfavorableStages)
    {
        return ignoreUnfavorableStages && target.GetStatStage(statId) > 0
            ? target.GetStat(statId)
            : target.GetEffectiveStat(statId);
    }

    private bool RollCriticalHit(int stage, BattleOperations operations)
    {
        var criticalPercent = CriticalPercent(stage);
        return criticalPercent >= 100 || (criticalPercent > 0 && operations.RollRandom(100) < criticalPercent);
    }

    private static int ScaleDamageWithFloor(int baseDamage, decimal factor, bool preserveMinimumOneForPositiveFactor)
    {
        if (baseDamage <= 0 || factor <= 0m)
        {
            return 0;
        }

        if (factor >= int.MaxValue / (decimal)baseDamage)
        {
            return int.MaxValue;
        }

        var scaled = Math.Floor(baseDamage * factor);
        if (preserveMinimumOneForPositiveFactor)
        {
            scaled = Math.Max(1m, scaled);
        }

        return Math.Clamp((int)scaled, 0, int.MaxValue);
    }

    private int CriticalPercent(int stage)
    {
        if (stage < 0)
        {
            return 0;
        }

        var chances = ruleset.DamageModel.CriticalStageChances;
        if (chances.Count == 0)
        {
            return 0;
        }

        var index = Math.Min(stage, chances.Count - 1);
        return Math.Clamp(chances[index], 0, 100);
    }

    private bool TryGetDamageVarianceRange(out decimal min, out decimal max)
    {
        var configuredMin = ruleset.DamageModel.RandomDamageMin;
        var configuredMax = ruleset.DamageModel.RandomDamageMax;
        if (configuredMin is null && configuredMax is null)
        {
            min = 0m;
            max = 0m;
            return false;
        }

        if (configuredMin is null || configuredMax is null)
        {
            throw new InvalidOperationException("Damage variance requires both RandomDamageMin and RandomDamageMax to be configured.");
        }

        if (configuredMin.Value < 0m || configuredMax.Value < 0m || configuredMin.Value > configuredMax.Value)
        {
            throw new InvalidOperationException(
                $"Damage variance bounds [{configuredMin.Value}, {configuredMax.Value}] must be non-negative with RandomDamageMin <= RandomDamageMax.");
        }

        min = configuredMin.Value;
        max = configuredMax.Value;
        return true;
    }

    private static decimal RollDamageVariance(decimal min, decimal max, BattleOperations operations)
    {
        if (min == max)
        {
            return min;
        }

        var precision = Math.Max(2, Math.Max(GetDecimalPlaces(min), GetDecimalPlaces(max)));
        var scale = precision switch
        {
            2 => 100m,
            3 => 1_000m,
            _ => 10_000m,
        };

        var step = 1m / scale;
        var delta = max - min;
        var spanSteps = delta >= (int.MaxValue - 1) / scale
            ? int.MaxValue - 1
            : (int)decimal.Floor(delta * scale);
        if (spanSteps < 1)
        {
            return min;
        }

        var roll = operations.RollRandom(spanSteps + 1);
        return Math.Min(max, min + (roll * step));
    }

    private static int GetDecimalPlaces(decimal value)
    {
        value = decimal.Abs(value);
        var places = 0;
        while (places < 4 && value != decimal.Truncate(value))
        {
            value *= 10m;
            places++;
        }

        return places;
    }

    private void ApplyEffects(
        EffectPhase phase,
        RuleExecutionContext context,
        bool includeTechnique,
        CombatantEffectScope combatantScope = CombatantEffectScope.EligibleWithOptIns)
    {
        var previousPhase = context.CurrentPhase;
        context.CurrentPhase = phase;
        try
        {
            var effects = CollectEffects(phase, context, includeTechnique, combatantScope);
            ApplyResolvedEffects(effects, context);
        }
        finally
        {
            context.CurrentPhase = previousPhase;
        }
    }

    private void ApplyResolvedEffects(
        IReadOnlyList<ResolvedEffectAtom> effects,
        RuleExecutionContext context,
        bool preserveCollectionOrder = false)
    {
        var deferredCleanups = new List<PendingSwitchOutCleanup>();
        var enteredBlocked = context.ActionBlocked;
        var enteredCancelled = context.ProposalCancelled;
        try
        {
            if (preserveCollectionOrder)
            {
                // Lists assembled outside CollectEffects (off-field EndRound, OnTokenExpired) keep their
                // collection order for declarative atoms; interceptor stages still bracket them.
                if (!InvokeProposalInterceptor(EffectExecutionStage.ScopeModifier, context, enteredBlocked, enteredCancelled))
                {
                    return;
                }

                ExecuteDeclarativeAtoms(effects, stage: null, context, deferredCleanups);
                if (StoppedDuringPhase(context, enteredBlocked, enteredCancelled))
                {
                    return;
                }

                InvokeProposalInterceptor(EffectExecutionStage.Standard, context, enteredBlocked, enteredCancelled);
                return;
            }

            var declarativeHalted = false;
            foreach (var stage in OrderedExecutionStages)
            {
                if (!declarativeHalted)
                {
                    declarativeHalted = !ExecuteDeclarativeAtoms(effects, stage, context, deferredCleanups);
                }

                if (StoppedDuringPhase(context, enteredBlocked, enteredCancelled))
                {
                    return;
                }

                if (!InvokeProposalInterceptor(stage, context, enteredBlocked, enteredCancelled))
                {
                    return;
                }
            }
        }
        finally
        {
            foreach (var pending in deferredCleanups)
            {
                context.Operations.ApplySwitchOutCleanup(pending.Outgoing, pending.SourceId);
            }
        }
    }

    /// <summary>
    /// Runs the declarative atoms of <paramref name="stage"/> (or all atoms in collection order when
    /// <paramref name="stage"/> is <see langword="null"/>). Returns <see langword="false"/> when an atom left the
    /// proposal cancelled or the action blocked, which halts the remaining declarative atoms of the phase.
    /// </summary>
    private bool ExecuteDeclarativeAtoms(
        IReadOnlyList<ResolvedEffectAtom> effects,
        EffectExecutionStage? stage,
        RuleExecutionContext context,
        List<PendingSwitchOutCleanup> deferredCleanups)
    {
        foreach (var resolved in effects)
        {
            if (stage is { } expected && resolved.Atom.ExecutionStage != expected)
            {
                continue;
            }

            if (!ExecuteResolvedAtom(resolved, context, deferredCleanups))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Invokes the optional interceptor for <paramref name="stage"/>. Returns <see langword="false"/> when the
    /// phase became cancelled or blocked during this resolution, so later stages are skipped.
    /// </summary>
    private bool InvokeProposalInterceptor(
        EffectExecutionStage stage,
        RuleExecutionContext context,
        bool enteredBlocked,
        bool enteredCancelled)
    {
        if (proposalInterceptor is null)
        {
            return true;
        }

        var proposal = new ProposalContext(context);
        try
        {
            using (context.Operations.PushContext(context))
            {
                proposalInterceptor.Intercept(proposal, stage);
            }
        }
        finally
        {
            proposal.Deactivate();
        }

        return !StoppedDuringPhase(context, enteredBlocked, enteredCancelled);
    }

    private static bool StoppedDuringPhase(RuleExecutionContext context, bool enteredBlocked, bool enteredCancelled)
    {
        return (!enteredCancelled && context.ProposalCancelled) || (!enteredBlocked && context.ActionBlocked);
    }

    private bool ExecuteResolvedAtom(
        ResolvedEffectAtom resolved,
        RuleExecutionContext context,
        List<PendingSwitchOutCleanup> deferredCleanups)
    {
        var (atom, sourceOwnerId, sourceSideId, sourceToken, sourceTraitId, sourceSlotId, sourceTechnique) = resolved;
        if (atom.Kind == AtomKind.BlockTokenApplication && context.CurrentPhase != EffectPhase.BeforeTokenApply)
        {
            return true;
        }

        if (sourceOwnerId is not null &&
            sourceTraitId is not null &&
            context.IsTraitSuppressed(sourceOwnerId, sourceTraitId, sourceSlotId, ruleset))
        {
            return true;
        }

        if (sourceToken is not null &&
            ruleset.FindToken(sourceToken.Id) is { } sourceTokenDef &&
            context.IsTokenBypassed(sourceTokenDef, sourceOwnerId, sourceSideId))
        {
            return true;
        }

        var enriched = context with
        {
            SourceOwnerId = sourceOwnerId,
            SourceSideId = sourceSideId,
            SourceToken = sourceToken,
            SourceTraitId = sourceTraitId,
            SourceSlotId = sourceSlotId,
            SourceTechnique = sourceTechnique,
        };

        if (atom.Guard is not null && !GuardEvaluator.Evaluate(atom.Guard, enriched))
        {
            return true;
        }

        if (atom.ChancePercent is not null && !RollChance(atom, enriched))
        {
            enriched.Operations.EmitEvent(BattleEventKind.ChanceFailed, enriched.User.Id, enriched.Target?.Id, SourceId(enriched), atom.TokenId);
            return true;
        }

        using (enriched.Operations.PushContext(enriched))
        {
            ApplyAtom(atom, enriched, deferredCleanups);
        }

        context.Priority = enriched.Priority;
        context.ActionStat = enriched.ActionStat;
        context.DamageValue = enriched.DamageValue;
        context.DamageModifiers = enriched.DamageModifiers;
        context.ActionHit = enriched.ActionHit;
        context.DamageDealt = enriched.DamageDealt;
        context.HitCount = enriched.HitCount;
        context.HitNumber = enriched.HitNumber;
        context.CriticalStage = enriched.CriticalStage;
        context.AccuracyMultiplier = enriched.AccuracyMultiplier;
        context.ChanceMultiplier = enriched.ChanceMultiplier;
        context.ResourceCost = enriched.ResourceCost;
        context.EffectiveBasePower = enriched.EffectiveBasePower;
        context.TechniqueAffinityOverride = enriched.TechniqueAffinityOverride;
        context.OffenseStatOverrideId = enriched.OffenseStatOverrideId;
        context.OffenseStatOverrideActor = enriched.OffenseStatOverrideActor;
        context.DefenseStatOverrideId = enriched.DefenseStatOverrideId;
        context.DefenseStatOverrideActor = enriched.DefenseStatOverrideActor;
        context.ReverseActionOrder = enriched.ReverseActionOrder;
        context.StatStageChanges = enriched.StatStageChanges;
        context.ProposedStatStageDelta = enriched.ProposedStatStageDelta;
        context.RedirectTargetId = enriched.RedirectTargetId;
        context.RedirectDetailId = enriched.RedirectDetailId;
        if (enriched.ProposalCancelled)
        {
            context.ProposalCancelled = true;
            context.ProposalCancelDetailId = enriched.ProposalCancelDetailId;
            return false;
        }

        if (enriched.ActionBlocked)
        {
            context.ActionBlocked = true;
            context.BlockDetailId = enriched.BlockDetailId;
            return false;
        }

        return true;
    }

    private static bool RollChance(EffectAtom atom, RuleExecutionContext context)
    {
        var chance = FormulaEvaluator.Evaluate(atom.ChancePercent!, context);
        if (context.SourceTechnique is not null && context.ChanceMultiplier != 1m)
        {
            chance = FormulaEvaluator.SafeMultiply(chance, Math.Max(0m, context.ChanceMultiplier));
        }

        if (chance <= 0)
        {
            return false;
        }

        if (chance >= 100)
        {
            return true;
        }

        return context.Operations.RollRandom(100) < chance;
    }

    private IReadOnlyList<ResolvedEffectAtom> CollectEffects(
        EffectPhase phase,
        RuleExecutionContext context,
        bool includeTechnique,
        CombatantEffectScope combatantScope = CombatantEffectScope.EligibleWithOptIns)
    {
        var effects = new List<ResolvedEffectAtom>();

        if (includeTechnique && context.Action.Technique is { } technique)
        {
            effects.AddRange(technique.Effects
                .Where(x => x.Phase == phase)
                .Select(x => new ResolvedEffectAtom(x, context.User.Id, context.User.SideId, null, null, null, technique)));
        }

        foreach (var combatant in context.Runtime.State.Combatants)
        {
            CollectCombatantEffects(effects, combatant, phase, context, combatantScope);
        }

        foreach (var side in context.Runtime.State.Sides)
        {
            foreach (var token in side.Tokens)
            {
                var definition = ruleset.FindToken(token.Id);
                if (definition is null || context.IsTokenBypassed(definition, sourceOwnerId: null, sourceSideId: side.Id))
                {
                    continue;
                }

                effects.AddRange(definition.Effects
                    .Where(x => x.Phase == phase)
                    .Select(x => new ResolvedEffectAtom(x, null, side.Id, token, null, null)));
            }
        }

        foreach (var token in context.Runtime.State.FieldTokens)
        {
            var definition = ruleset.FindToken(token.Id);
            if (definition is null || context.IsTokenBypassed(definition, sourceOwnerId: null, sourceSideId: null))
            {
                continue;
            }

            effects.AddRange(definition.Effects
                .Where(x => x.Phase == phase)
                .Select(x => new ResolvedEffectAtom(x, null, null, token, null, null)));
        }

        AddRulesetScriptHooks(effects, phase);

        // Intra-phase ordering (scope modifiers before standard atoms) is applied explicitly by
        // ApplyResolvedEffects through EffectExecutionStage.
        return effects;
    }

    private void AddRulesetScriptHooks(List<ResolvedEffectAtom> effects, EffectPhase phase)
    {
        // Ruleset hooks have no source owner; they resolve after field tokens in canonical id order.
        foreach (var hook in rulesetScriptHooks)
        {
            if (hook.Atom.Phase == phase)
            {
                effects.Add(new ResolvedEffectAtom(hook.Atom, null, null, null, null, null));
            }
        }
    }

    private void CollectCombatantEffects(
        List<ResolvedEffectAtom> effects,
        CombatantState combatant,
        EffectPhase phase,
        RuleExecutionContext context,
        CombatantEffectScope combatantScope)
    {
        var state = context.Runtime.State;
        foreach (var traitId in combatant.TraitsBySlot.Values)
        {
            var trait = ruleset.FindTrait(traitId);
            if (trait is null || context.IsTraitSuppressed(combatant.Id, trait.Id, trait.SlotId, ruleset))
            {
                continue;
            }

            effects.AddRange(trait.Effects
                .Where(x => x.Phase == phase && CombatantEligibility.CanTriggerEffect(state, combatant, phase, context, x, combatantScope))
                .Select(x => new ResolvedEffectAtom(x, combatant.Id, combatant.SideId, null, trait.Id, trait.SlotId)));
        }

        foreach (var token in combatant.Tokens)
        {
            var definition = ruleset.FindToken(token.Id);
            if (definition is null || context.IsTokenBypassed(definition, combatant.Id, combatant.SideId))
            {
                continue;
            }

            effects.AddRange(definition.Effects
                .Where(x => x.Phase == phase && CombatantEligibility.CanTriggerEffect(state, combatant, phase, context, x, combatantScope))
                .Select(x => new ResolvedEffectAtom(x, combatant.Id, combatant.SideId, token, null, null)));
        }
    }

    private void ApplyAtom(EffectAtom atom, RuleExecutionContext context, List<PendingSwitchOutCleanup> deferredCleanups)
    {
        switch (atom.Kind)
        {
            case AtomKind.FailAction:
                ProposalMutations.BlockAction(context, atom.DetailId);
                break;
            case AtomKind.ApplyToken:
                ApplyToken(atom, context);
                break;
            case AtomKind.ClearToken:
                ClearToken(atom, context);
                break;
            case AtomKind.DealDamage:
                ApplyDirectDamage(atom, context);
                break;
            case AtomKind.Heal:
                ApplyHealing(atom, context);
                break;
            case AtomKind.ModifyDamage:
                ApplyDamageModifier(atom, context);
                break;
            case AtomKind.DamageAndFailAction:
                ApplyDirectDamage(atom, context);
                ProposalMutations.BlockAction(context, atom.DetailId);
                break;
            case AtomKind.QueueContinuation:
                context.Operations.SetPendingTechnique(context.User.Id, atom.ContinuationTechniqueId ?? context.Action.Technique?.Id);
                ProposalMutations.BlockAction(context, atom.DetailId);
                break;
            case AtomKind.SwitchActive:
                context.Operations.ExecuteSwitch(context.Action, fireSwitchInEffects: false, deferredCleanups);
                break;
            case AtomKind.ForceSwitch:
                ApplyForceSwitch(atom, context);
                break;
            case AtomKind.TransferTokens:
                TransferTokens(atom, context);
                break;
            case AtomKind.ModifyPriority:
                if (atom.Amount is not null)
                {
                    context.Priority = SaturatingAddInt32(context.Priority, FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context)));
                }
                break;
            case AtomKind.ModifyActionStat:
                ApplyActionStatModifier(atom, context);
                break;
            case AtomKind.ModifyAccuracy:
                ApplyAccuracyModifier(atom, context);
                break;
            case AtomKind.PreserveHealthFloor:
                ApplyHealthFloor(atom, context);
                break;
            case AtomKind.SelfFaint:
                context.Operations.DefeatUnconditionally(context.User.Id, context.Action.Technique?.Id);
                break;
            case AtomKind.SetHitCount:
                if (atom.Amount is not null)
                {
                    context.HitCount = Math.Clamp(FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context)), 1, MaximumHitCount);
                }
                break;
            case AtomKind.ModifyCriticalStage:
                if (atom.Amount is not null)
                {
                    context.CriticalStage = SaturatingAddInt32(context.CriticalStage, FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context)));
                }
                break;
            case AtomKind.ModifyStatStage:
                ApplyStatStage(atom, context);
                break;
            case AtomKind.ResetStatStages:
                ApplyResetStatStages(atom, context);
                break;
            case AtomKind.ActivateTrait:
                ActivateTrait(atom, context);
                break;
            case AtomKind.ClearTraitSlot:
                ClearTraitSlot(atom, context);
                break;
            case AtomKind.ClearTokensByTag:
                ClearTokensByTag(atom, context);
                break;
            case AtomKind.BlockTokenApplication:
                ApplyBlockTokenApplication(atom, context);
                break;
            case AtomKind.SetTechniqueLock:
                SetTechniqueLock(atom, context);
                break;
            case AtomKind.ClearTechniqueLock:
                ClearTechniqueLock(atom, context);
                break;
            case AtomKind.SetProperty:
                ApplySetProperty(atom, context);
                break;
            case AtomKind.ClearProperty:
                ApplyClearProperty(atom, context);
                break;
            case AtomKind.CancelProposal:
                ApplyCancelProposal(atom, context);
                break;
            case AtomKind.ModifyStatStageDelta:
                ApplyStatStageDeltaModifier(atom, context);
                break;
            case AtomKind.SetTraitSlot:
                ApplySetTraitSlot(atom, context);
                break;
            case AtomKind.SwapTraitSlot:
                ApplySwapTraitSlot(atom, context);
                break;
            case AtomKind.SuppressTraits:
                ApplySuppressTraits(atom, context);
                break;
            case AtomKind.SetAffinities:
                ApplySetAffinities(atom, context);
                break;
            case AtomKind.AddAffinity:
                ApplyAddAffinity(atom, context);
                break;
            case AtomKind.ClearAffinity:
                ApplyClearAffinity(atom, context);
                break;
            case AtomKind.ModifyResource:
                ApplyModifyResource(atom, context);
                break;
            case AtomKind.ModifyResourceCost:
                ApplyModifyResourceCost(atom, context);
                break;
            case AtomKind.TransferStatStages:
                ApplyTransferStatStages(atom, context);
                break;
            case AtomKind.CopyStatStages:
                ApplyCopyStatStages(atom, context);
                break;
            case AtomKind.StealPositiveStatStages:
                ApplyStealPositiveStatStages(atom, context);
                break;
            case AtomKind.ModifyChance:
                ApplyChanceModifier(atom, context);
                break;
            case AtomKind.ModifyBasePower:
                ApplyModifyBasePower(atom, context);
                break;
            case AtomKind.OverrideTechniqueAffinity:
                ApplyOverrideTechniqueAffinity(atom, context);
                break;
            case AtomKind.OverrideOffenseStat:
                ApplyOverrideOffenseStat(atom, context);
                break;
            case AtomKind.OverrideDefenseStat:
                ApplyOverrideDefenseStat(atom, context);
                break;
            case AtomKind.BypassTokenTag:
                ApplyBypassTokenTag(atom, context);
                break;
            case AtomKind.ReverseActionOrder:
                if (context.CurrentPhase == EffectPhase.PlanPriority)
                {
                    context.ReverseActionOrder = true;
                }
                break;
            case AtomKind.InvokeScript:
                InvokeCustomEffect(atom, context);
                break;
            default:
                throw new NotSupportedException($"Atom kind '{atom.Kind}' is not supported by {nameof(BattleEngine)}.");
        }
    }

    private void InvokeCustomEffect(EffectAtom atom, RuleExecutionContext context)
    {
        // The constructor rejects script-bound rulesets without a runtime, so this only happens when a definition's
        // effect list was mutated after the ruleset was built. Fail loudly instead of silently skipping the hook.
        if (customEffectRuntime is null)
        {
            throw new InvalidOperationException(
                $"Script hook '{atom.ScriptId}.{atom.ScriptHook}' resolved without an {nameof(ICustomEffectRuntime)}; " +
                $"ruleset definitions must not change after the {nameof(RulesetDefinition)} is built.");
        }

        if (string.IsNullOrWhiteSpace(atom.ScriptId) || string.IsNullOrWhiteSpace(atom.ScriptHook))
        {
            throw new InvalidOperationException(
                $"{nameof(AtomKind.InvokeScript)} atoms require a non-blank {nameof(EffectAtom.ScriptId)} and {nameof(EffectAtom.ScriptHook)}.");
        }

        var invocation = new CustomEffectInvocation(atom.ScriptId.Trim(), atom.ScriptHook.Trim(), atom.ExecutionStage);
        var proposal = new ProposalContext(context);
        try
        {
            customEffectRuntime.Invoke(invocation, proposal);
        }
        finally
        {
            proposal.Deactivate();
        }
    }

    private static int CalculateAccuracy(
        TechniqueDefinition technique,
        CombatantState user,
        CombatantState? target,
        decimal accuracyMultiplier)
    {
        var accuracy = technique.Accuracy * AccuracyStageMultiplier(user.GetStatStage("accuracy"));
        if (target is not null)
        {
            accuracy /= AccuracyStageMultiplier(target.GetStatStage("evasion"));
        }

        accuracy = FormulaEvaluator.SafeMultiply(accuracy, Math.Max(0m, accuracyMultiplier));
        return Math.Clamp(FloorToInt32(accuracy), 0, 100);
    }

    private static decimal AccuracyStageMultiplier(int stage)
    {
        return stage >= 0
            ? (3m + stage) / 3m
            : 3m / (3m - stage);
    }

    private static void ApplyStatStage(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.StatId) || atom.Amount is null)
        {
            return;
        }

        var targets = ActorSelectorResolver.ResolveActors(atom.Target, context).Where(target => CanReceive(atom, target)).ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        var delta = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        var sourceId = SourceId(context);
        foreach (var target in targets)
        {
            context.Operations.ModifyStatStage(target.Id, atom.StatId, delta, sourceId);
        }
    }

    // A defeated combatant only receives what an effect opted into defeat applies.
    private static bool CanReceive(EffectAtom atom, CombatantState target) => !target.IsDefeated || atom.TriggerWhileDefeated;

    private static void ApplyResetStatStages(EffectAtom atom, RuleExecutionContext context)
    {
        foreach (var target in ActorSelectorResolver.ResolveActors(atom.Target, context))
        {
            context.Operations.ResetStatStages(target.Id);
        }
    }

    private static void ApplyDamageModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null || context.DamageValue <= 0)
        {
            return;
        }

        var factor = FormulaEvaluator.Evaluate(atom.Amount, context);
        ApplyDamageFactor(context, factor, atom.DetailId ?? context.SourceToken?.Id ?? "damage.modified");
    }

    internal static void ApplyDamageFactor(RuleExecutionContext context, decimal factor, string label)
    {
        if (context.DamageValue <= 0)
        {
            return;
        }

        var before = context.DamageValue;
        var modified = decimal.Floor(FormulaEvaluator.SafeMultiply(before, factor));
        if (factor > 0)
        {
            modified = Math.Max(1, modified);
        }

        context.DamageValue = Math.Max(0, modified);
        context.DamageModifiers.Add(new CalculationModifier(
            label,
            before,
            context.DamageValue,
            factor));
    }

    private static void ApplyPreModifyDamageBypassMultipliers(RuleExecutionContext context, CombatantState target)
    {
        if (context.BypassedTokenRules.Count == 0 || context.DamageValue <= 0)
        {
            return;
        }

        foreach (var rule in context.BypassedTokenRules)
        {
            if (rule.DamageMultiplier is not { } factor)
            {
                continue;
            }

            if (!rule.MatchedBypassedToken && !HasMatchingDefensiveToken(context, target, rule.TokenTag))
            {
                continue;
            }

            ApplyDamageFactor(context, factor, rule.DetailId ?? $"bypass.{rule.TokenTag}");
        }
    }

    internal static bool HasMatchingDefensiveToken(RuleExecutionContext context, CombatantState target, string tokenTag)
    {
        var ruleset = context.Runtime.Ruleset;
        foreach (var token in target.Tokens)
        {
            if (ruleset.FindToken(token.Id)?.Tags.Contains(tokenTag, StringComparer.OrdinalIgnoreCase) == true)
            {
                return true;
            }
        }

        var targetSide = context.Runtime.State.GetSide(target.SideId);
        foreach (var token in targetSide.Tokens)
        {
            if (ruleset.FindToken(token.Id)?.Tags.Contains(tokenTag, StringComparer.OrdinalIgnoreCase) == true)
            {
                return true;
            }
        }

        foreach (var token in context.Runtime.State.FieldTokens)
        {
            if (ruleset.FindToken(token.Id)?.Tags.Contains(tokenTag, StringComparer.OrdinalIgnoreCase) == true)
            {
                return true;
            }
        }

        return false;
    }

    private static void ApplyActionStatModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null || context.ActionStat <= 0)
        {
            return;
        }

        ProposalMutations.ScaleActionStat(context, FormulaEvaluator.Evaluate(atom.Amount, context));
    }

    private static void ApplyAccuracyModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null)
        {
            return;
        }

        ProposalMutations.ScaleAccuracy(context, FormulaEvaluator.Evaluate(atom.Amount, context));
    }

    private static void ApplyHealthFloor(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (target is null || atom.Amount is null || context.DamageValue <= 0)
        {
            return;
        }

        var floor = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        ProposalMutations.PreserveHealthFloor(context, target, floor, atom.DetailId ?? "health-floor");
    }

    private static void ApplyDirectDamage(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null)
        {
            return;
        }

        var targets = ActorSelectorResolver.ResolveActors(atom.Target, context);
        if (targets.Count == 0)
        {
            return;
        }

        var damage = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        var sourceId = atom.TokenId ?? SourceId(context);
        foreach (var target in targets)
        {
            var origin = CreateDirectDamageOrigin(atom, context, target);
            context.Operations.DealDamage(target.Id, damage, sourceId, origin);
        }
    }

    private static DamageOrigin CreateDirectDamageOrigin(EffectAtom atom, RuleExecutionContext context, CombatantState target)
    {
        var sourceTags = NormalizeRuntimeSourceTags(atom.SourceTags);
        if (context.SourceTechnique is { } technique)
        {
            var categoryId = string.Equals(target.Id, context.User.Id, StringComparison.OrdinalIgnoreCase)
                ? null
                : NormalizeOptionalOriginId(technique.CategoryId);
            return new DamageOrigin(context.User.Id, categoryId, sourceTags);
        }

        var attackerId = context.SourceToken is not null
            ? ResolveOptionalCombatantId(context.Runtime.State, context.SourceToken.SourceOwnerId) ??
              ResolveOptionalCombatantId(context.Runtime.State, context.SourceOwnerId)
            : ResolveOptionalCombatantId(context.Runtime.State, context.SourceOwnerId);
        return new DamageOrigin(attackerId, categoryId: null, sourceTags);
    }

    private static IReadOnlyList<string>? NormalizeRuntimeSourceTags(IReadOnlyList<string> sourceTags)
    {
        if (sourceTags.Count == 0)
        {
            return null;
        }

        List<string>? normalized = null;
        for (var index = 0; index < sourceTags.Count; index++)
        {
            var tag = sourceTags[index];
            if (string.IsNullOrWhiteSpace(tag))
            {
                continue;
            }

            normalized ??= new List<string>(sourceTags.Count);
            normalized.Add(tag.Trim());
        }

        return normalized;
    }

    private static void ApplyCancelProposal(EffectAtom atom, RuleExecutionContext context)
    {
        if (context.CurrentPhase is not (EffectPhase.BeforeDirectDamage or EffectPhase.BeforeStatStageChange or EffectPhase.BeforeTokenApply))
        {
            return;
        }

        ProposalMutations.CancelProposal(context, atom.DetailId);
    }

    private static void ApplyStatStageDeltaModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (context.CurrentPhase != EffectPhase.BeforeStatStageChange || atom.Amount is null || context.ProposedStatStageDelta == 0)
        {
            return;
        }

        ProposalMutations.ScaleStatStageDelta(context, FormulaEvaluator.Evaluate(atom.Amount, context));
    }

    private static void ApplyBlockTokenApplication(EffectAtom atom, RuleExecutionContext context)
    {
        if (context.CurrentPhase != EffectPhase.BeforeTokenApply ||
            context.ProposedTokenTarget is null ||
            context.EventTokenDefinition is null ||
            string.IsNullOrWhiteSpace(atom.TokenTag))
        {
            return;
        }

        if (!context.EventTokenDefinition.Tags.Contains(atom.TokenTag.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        if (!BattleOperations.BlockTargetMatches(atom.Target, context, context.ProposedTokenTarget))
        {
            return;
        }

        ProposalMutations.CancelProposal(context, atom.DetailId ?? atom.TokenTag.Trim());
    }

    private static string? NormalizeOptionalOriginId(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? ResolveOptionalCombatantId(BattleState state, string? candidateId) =>
        state.FindCombatant(candidateId)?.Id;

    private static void ApplyHealing(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null)
        {
            return;
        }

        var targets = ActorSelectorResolver.ResolveActors(atom.Target, context);
        if (targets.Count == 0)
        {
            return;
        }

        var amount = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        var sourceId = atom.TokenId ?? SourceId(context);
        foreach (var target in targets)
        {
            context.Operations.Heal(target.Id, amount, sourceId);
        }
    }

    internal static int FloorToInt32(decimal value)
    {
        var floored = decimal.Floor(value);
        if (floored >= int.MaxValue)
        {
            return int.MaxValue;
        }

        if (floored <= int.MinValue)
        {
            return int.MinValue;
        }

        return (int)floored;
    }

    internal static int SaturatingAddInt32(int current, int delta)
    {
        return (int)Math.Clamp((long)current + delta, int.MinValue, int.MaxValue);
    }

    private static void ClearToken(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TokenId))
        {
            return;
        }

        var tokenId = atom.TokenId.Trim();
        var sourceId = SourceId(context);
        switch (atom.Target)
        {
            case ActorSelector.UserSide:
            case ActorSelector.TargetSide:
                var side = ActorSelectorResolver.ResolveSideOrUserSide(atom.Target, context);
                context.Operations.ClearToken(BattleTarget.Side(side.Id), tokenId, sourceId);
                break;
            case ActorSelector.Field:
                context.Operations.ClearToken(BattleTarget.Field(), tokenId, sourceId);
                break;
            default:
                foreach (var actor in ActorSelectorResolver.ResolveActors(atom.Target, context))
                {
                    context.Operations.ClearToken(BattleTarget.Combatant(actor.Id), tokenId, sourceId);
                }
                break;
        }
    }

    private void ApplyToken(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.TokenId is null)
        {
            return;
        }

        var tokenId = RulesetDefinition.RequireId(atom.TokenId, nameof(atom.TokenId));
        var definition = ruleset.FindToken(tokenId);
        var scope = definition?.Scope ?? InferScope(atom.Target);
        var sourceOwnerId = ResolveEffectOwnerId(context);
        var sourceId = SourceId(context);

        switch (scope)
        {
            case TokenScope.Combatant:
                foreach (var combatant in ActorSelectorResolver.ResolveActors(atom.Target, context).Where(target => CanReceive(atom, target)))
                {
                    context.Operations.ApplyToken(
                        BattleTarget.Combatant(combatant.Id),
                        tokenId,
                        atom.Stacks,
                        atom.Duration,
                        sourceOwnerId,
                        sourceId);
                }
                break;
            case TokenScope.Side:
                var side = ActorSelectorResolver.ResolveSideOrUserSide(atom.Target, context);
                context.Operations.ApplyToken(
                    BattleTarget.Side(side.Id),
                    tokenId,
                    atom.Stacks,
                    atom.Duration,
                    sourceOwnerId,
                    sourceId);
                break;
            case TokenScope.Field:
            case TokenScope.Battle:
                context.Operations.ApplyToken(
                    BattleTarget.Field(),
                    tokenId,
                    atom.Stacks,
                    atom.Duration,
                    sourceOwnerId,
                    sourceId);
                break;
        }
    }

    // The combatant an effect acts on behalf of: the owner of its source (trait holder, combatant-token holder or
    // technique user), else the combatant that planted the side or field token carrying it, else the acting combatant.
    // Ids absent from the battle state are skipped, and the canonical combatant id is returned.
    private static string ResolveEffectOwnerId(RuleExecutionContext context)
    {
        var state = context.Runtime.State;
        return ResolveOptionalCombatantId(state, context.SourceOwnerId) ??
               ResolveOptionalCombatantId(state, context.SourceToken?.SourceOwnerId) ??
               context.User.Id;
    }

    private static void ActivateTrait(EffectAtom atom, RuleExecutionContext context)
    {
        var actor = ActorSelectorResolver.ResolveActor(atom.Target, context);
        context.Operations.EmitEvent(
            BattleEventKind.TraitActivated,
            actor?.Id ?? ResolveEffectOwnerId(context),
            sourceId: context.SourceTraitId ?? SourceId(context),
            detailId: context.SourceSlotId);
    }

    private static void ClearTraitSlot(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TraitSlotId))
        {
            return;
        }

        foreach (var actor in ActorSelectorResolver.ResolveActors(atom.Target, context))
        {
            context.Operations.ClearTraitSlot(actor.Id, atom.TraitSlotId);
        }
    }

    private static void ClearTokensByTag(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TokenTag))
        {
            return;
        }

        var sourceId = SourceId(context);
        foreach (var actor in ActorSelectorResolver.ResolveActors(atom.Target, context))
        {
            context.Operations.ClearTokensByTag(actor.Id, atom.TokenTag, sourceId);
        }
    }

    private static void SetTechniqueLock(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.LockId) || context.Action.Technique is null)
        {
            return;
        }

        var actor = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (actor is null || actor.GetTechniqueLock(atom.LockId) is not null)
        {
            return;
        }

        context.Operations.SetTechniqueLock(actor.Id, atom.LockId, context.Action.Technique.Id);
    }

    private static void ClearTechniqueLock(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.LockId))
        {
            return;
        }

        foreach (var actor in ActorSelectorResolver.ResolveActors(atom.Target, context))
        {
            context.Operations.ClearTechniqueLock(actor.Id, atom.LockId);
        }
    }

    private static void ApplySetProperty(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.PropertyKey))
        {
            return;
        }

        PropertyValue value;
        if (atom.Amount is not null)
        {
            value = PropertyValue.FromNumber(FormulaEvaluator.Evaluate(atom.Amount, context));
        }
        else if (atom.PropertyValue is { } literal)
        {
            value = literal;
        }
        else
        {
            return;
        }

        foreach (var target in ActorSelectorResolver.ResolveTargets(atom.Target, atom.TokenId, context))
        {
            context.Operations.SetProperty(target, atom.PropertyKey, value);
        }
    }

    private static void ApplyClearProperty(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.PropertyKey))
        {
            return;
        }

        foreach (var target in ActorSelectorResolver.ResolveTargets(atom.Target, atom.TokenId, context))
        {
            context.Operations.ClearProperty(target, atom.PropertyKey);
        }
    }

    private static void ApplySetTraitSlot(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TraitSlotId))
        {
            return;
        }

        var slotId = atom.TraitSlotId.Trim();
        string? resolvedTraitId;
        if (!string.IsNullOrWhiteSpace(atom.TraitId))
        {
            resolvedTraitId = atom.TraitId.Trim();
        }
        else if (atom.SourceActor is { } sourceSelector)
        {
            var source = ActorSelectorResolver.ResolveActor(sourceSelector, context);
            if (source is null || !source.TraitsBySlot.TryGetValue(slotId, out resolvedTraitId) || string.IsNullOrWhiteSpace(resolvedTraitId))
            {
                return;
            }
        }
        else
        {
            return;
        }

        foreach (var target in ActorSelectorResolver.ResolveActors(atom.Target, context))
        {
            context.Operations.SetTraitSlot(target.Id, slotId, resolvedTraitId);
        }
    }

    private static void ApplySwapTraitSlot(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TraitSlotId))
        {
            return;
        }

        var first = ActorSelectorResolver.ResolveActor(atom.SourceActor ?? ActorSelector.User, context);
        var second = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (first is null || second is null)
        {
            return;
        }

        context.Operations.SwapTraitSlot(first.Id, second.Id, atom.TraitSlotId.Trim());
    }

    private static void ApplySuppressTraits(EffectAtom atom, RuleExecutionContext context)
    {
        var slotId = string.IsNullOrWhiteSpace(atom.TraitSlotId) ? null : atom.TraitSlotId.Trim();
        var traitTag = string.IsNullOrWhiteSpace(atom.TraitTag) ? null : atom.TraitTag.Trim();

        if (atom.Target == ActorSelector.Field)
        {
            context.SuppressedTraits.Add(new TraitSuppressionRule(CombatantId: null, slotId, traitTag));
            return;
        }

        var target = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (target is null)
        {
            return;
        }

        context.SuppressedTraits.Add(new TraitSuppressionRule(target.Id, slotId, traitTag));
    }

    private static void ApplySetAffinities(EffectAtom atom, RuleExecutionContext context)
    {
        IReadOnlyList<string> affinities;
        if (atom.AffinityIds.Count > 0)
        {
            affinities = atom.AffinityIds;
        }
        else if (atom.SourceActor is { } sourceSelector)
        {
            var source = ActorSelectorResolver.ResolveActor(sourceSelector, context);
            if (source is null)
            {
                return;
            }

            affinities = source.AffinityIds.ToArray();
        }
        else
        {
            return;
        }

        foreach (var target in ActorSelectorResolver.ResolveActors(atom.Target, context))
        {
            context.Operations.SetAffinities(target.Id, affinities);
        }
    }

    private static void ApplyAddAffinity(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.AffinityId))
        {
            return;
        }

        var affinityId = atom.AffinityId.Trim();
        foreach (var target in ActorSelectorResolver.ResolveActors(atom.Target, context))
        {
            context.Operations.AddAffinity(target.Id, affinityId);
        }
    }

    private static void ApplyClearAffinity(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.AffinityId))
        {
            return;
        }

        var affinityId = atom.AffinityId.Trim();
        foreach (var target in ActorSelectorResolver.ResolveActors(atom.Target, context))
        {
            context.Operations.ClearAffinity(target.Id, affinityId);
        }
    }

    private static void ApplyModifyResource(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null)
        {
            return;
        }

        var targets = ActorSelectorResolver.ResolveActors(atom.Target, context);
        if (targets.Count == 0)
        {
            return;
        }

        var delta = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        foreach (var target in targets)
        {
            var techniqueId = atom.ResourceScope switch
            {
                ResourceTechniqueScope.Current => string.Equals(target.Id, context.User.Id, StringComparison.OrdinalIgnoreCase)
                    ? context.Action.Technique?.Id
                    : context.Runtime.GetPlannedTechnique(target.Id)?.Id,
                ResourceTechniqueScope.LastUsed => target.LastTechniqueId,
                ResourceTechniqueScope.Specific => string.IsNullOrWhiteSpace(atom.TechniqueId) ? null : atom.TechniqueId.Trim(),
                _ => null,
            };

            if (!string.IsNullOrWhiteSpace(techniqueId))
            {
                context.Operations.ModifyResource(target.Id, techniqueId, delta);
            }
        }
    }

    private static void ApplyModifyResourceCost(EffectAtom atom, RuleExecutionContext context)
    {
        if (context.CurrentPhase != EffectPhase.BeforeAction || atom.Amount is null)
        {
            return;
        }

        var delta = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        context.ResourceCost = SaturatingAddInt32(context.ResourceCost, delta);
    }

    private static void ApplyTransferStatStages(EffectAtom atom, RuleExecutionContext context)
    {
        var source = ActorSelectorResolver.ResolveActor(atom.SourceActor ?? ActorSelector.User, context);
        var destination = ActorSelectorResolver.ResolveRelayDestination(atom.Target, context);
        if (source is null || destination is null)
        {
            return;
        }

        context.Operations.TransferStatStages(source.Id, destination.Id);
    }

    private static void ApplyCopyStatStages(EffectAtom atom, RuleExecutionContext context)
    {
        var source = ActorSelectorResolver.ResolveActor(atom.SourceActor ?? ActorSelector.Target, context);
        var destination = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (source is null || destination is null)
        {
            return;
        }

        context.Operations.CopyStatStages(source.Id, destination.Id);
    }

    private static void ApplyStealPositiveStatStages(EffectAtom atom, RuleExecutionContext context)
    {
        var source = ActorSelectorResolver.ResolveActor(atom.SourceActor ?? ActorSelector.Target, context);
        var destination = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (source is null || destination is null)
        {
            return;
        }

        context.Operations.StealPositiveStatStages(source.Id, destination.Id, SourceId(context));
    }

    private static void ApplyChanceModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null)
        {
            return;
        }

        if (context.CurrentPhase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.ModifyDamage or EffectPhase.AfterHit or EffectPhase.AfterAction))
        {
            return;
        }

        ProposalMutations.ScaleChance(context, FormulaEvaluator.Evaluate(atom.Amount, context));
    }

    private static void ApplyModifyBasePower(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null)
        {
            return;
        }

        if (context.CurrentPhase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
        {
            return;
        }

        context.EffectiveBasePower = Math.Max(0, FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context)));
    }

    private static void ApplyOverrideTechniqueAffinity(EffectAtom atom, RuleExecutionContext context)
    {
        if (context.CurrentPhase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(atom.AffinityId))
        {
            context.TechniqueAffinityOverride = atom.AffinityId.Trim();
            return;
        }

        if (atom.SourceActor is { } sourceSelector)
        {
            var source = ActorSelectorResolver.ResolveActor(sourceSelector, context);
            var primary = source?.AffinityIds.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(primary))
            {
                context.TechniqueAffinityOverride = primary;
            }
        }
    }

    private static void ApplyOverrideOffenseStat(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.StatId))
        {
            return;
        }

        if (context.CurrentPhase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
        {
            return;
        }

        context.OffenseStatOverrideId = atom.StatId.Trim();
        context.OffenseStatOverrideActor = atom.SourceActor ?? ActorSelector.User;
    }

    private static void ApplyOverrideDefenseStat(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.StatId))
        {
            return;
        }

        if (context.CurrentPhase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
        {
            return;
        }

        context.DefenseStatOverrideId = atom.StatId.Trim();
        context.DefenseStatOverrideActor = atom.SourceActor ?? ActorSelector.Target;
    }

    private static void ApplyBypassTokenTag(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TokenTag))
        {
            return;
        }

        if (context.CurrentPhase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.ModifyDamage))
        {
            return;
        }

        var amount = atom.Amount;
        ProposalMutations.BypassTokenTag(
            context,
            atom.TokenTag.Trim(),
            amount is null ? null : () => FormulaEvaluator.Evaluate(amount, context),
            atom.DetailId);
    }

    private static void ApplyForceSwitch(EffectAtom atom, RuleExecutionContext context)
    {
        var outgoing = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (outgoing is null)
        {
            return;
        }

        context.Operations.ForceSwitch(
            outgoing.Id,
            atom.ReplacementPolicy,
            SourceId(context) ?? atom.DetailId ?? "force-switch");
    }

    private static TokenScope InferScope(ActorSelector target)
    {
        return target switch
        {
            ActorSelector.UserSide or ActorSelector.TargetSide => TokenScope.Side,
            ActorSelector.Field => TokenScope.Field,
            _ => TokenScope.Combatant,
        };
    }

    private static void TransferTokens(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TokenTag) || context.Action.Choice.IncomingCombatantId is null)
        {
            return;
        }

        context.Operations.TransferTokens(context.User.Id, context.Action.Choice.IncomingCombatantId, atom.TokenTag);
    }

    private void ApplyEndRoundEffects(BattleOperations operations)
    {
        var state = operations.State;
        var sides = state.Sides.ToArray();
        var processedActiveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < sides.Length; index++)
        {
            var combatant = state.GetCombatant(sides[index].ActiveCombatantId);
            if (!CombatantEligibility.IsActiveLiving(state, combatant))
            {
                continue;
            }

            processedActiveIds.Add(combatant.Id);
            var context = CreateEndRoundContext(operations, combatant, index);
            ApplyEffects(EffectPhase.EndRound, context, includeTechnique: false, CombatantEffectScope.ActiveLivingOnly);
        }

        var offFieldSequence = sides.Length;
        foreach (var combatant in state.Combatants)
        {
            if (processedActiveIds.Contains(combatant.Id) || CombatantEligibility.IsActiveLiving(state, combatant))
            {
                continue;
            }

            var context = CreateEndRoundContext(operations, combatant, offFieldSequence++);
            context.CurrentPhase = EffectPhase.EndRound;
            var effects = new List<ResolvedEffectAtom>();
            CollectCombatantEffects(effects, combatant, EffectPhase.EndRound, context, CombatantEffectScope.EligibleWithOptIns);
            if (effects.Count > 0 || proposalInterceptor is not null)
            {
                ApplyResolvedEffects(effects, context, preserveCollectionOrder: true);
            }
        }
    }

    private static RuleExecutionContext CreateEndRoundContext(BattleOperations operations, CombatantState combatant, int sequence)
    {
        var action = new PlannedAction(
            new TurnChoice(TurnChoiceKind.UseTechnique, combatant.Id),
            combatant.Id,
            Technique: null,
            Sequence: sequence,
            Priority: 0,
            ActionStat: 0,
            IsContinuationRelease: false);
        return new RuleExecutionContext(
            operations,
            action,
            combatant,
            Target: null,
            Incoming: null,
            SourceOwnerId: null,
            SourceSideId: null,
            SourceToken: null);
    }

    private void TickTokens(BattleOperations operations)
    {
        var state = operations.State;
        var ticked = new List<(StateToken Token, CombatantState? Combatant, BattleSideState? Side)>();

        // Pass 1: Snapshot and tick all eligible tokens up front so OnTokenExpired callbacks
        // see a consistent post-tick state and newly applied tokens survive their first round
        // regardless of combatant/side/field container order.
        foreach (var combatant in state.Combatants)
        {
            foreach (var token in combatant.Tokens.ToArray())
            {
                if (!CombatantEligibility.CanTickCombatantToken(state, ruleset, combatant, token))
                {
                    continue;
                }

                token.Tick();
                ticked.Add((token, combatant, null));
            }
        }

        foreach (var side in state.Sides)
        {
            foreach (var token in side.Tokens.ToArray())
            {
                token.Tick();
                ticked.Add((token, null, side));
            }
        }

        foreach (var token in state.FieldTokens.ToArray())
        {
            token.Tick();
            ticked.Add((token, null, null));
        }

        // Pass 2: Fire OnTokenExpired right before removing each snapshotted expired token.
        foreach (var (token, combatant, side) in ticked)
        {
            if (!token.HasExpired)
            {
                continue;
            }

            if (combatant is not null)
            {
                if (!combatant.Tokens.Contains(token))
                {
                    continue;
                }

                if (!combatant.IsDefeated)
                {
                    FireOnTokenExpired(operations, token, combatant, side: null);
                }

                if (token.HasExpired)
                {
                    combatant.Tokens.Remove(token);
                }
            }
            else if (side is not null)
            {
                if (!side.Tokens.Contains(token))
                {
                    continue;
                }

                FireOnTokenExpired(operations, token, combatant: null, side: side);
                if (token.HasExpired)
                {
                    side.Tokens.Remove(token);
                }
            }
            else
            {
                if (!state.FieldTokens.Contains(token))
                {
                    continue;
                }

                FireOnTokenExpired(operations, token, combatant: null, side: null);
                if (token.HasExpired)
                {
                    state.FieldTokens.Remove(token);
                }
            }
        }
    }

    private void FireOnTokenExpired(
        BattleOperations operations,
        StateToken expiringToken,
        CombatantState? combatant,
        BattleSideState? side)
    {
        if (!operations.TryEnterInterceptionScope(out var scope))
        {
            return;
        }

        using (scope)
        {
            var state = operations.State;
            var definition = ruleset.FindToken(expiringToken.Id);

            CombatantState? user;
            CombatantState? target;
            string? sourceOwnerId;
            string? sourceSideId;

            if (combatant is not null)
            {
                user = combatant;
                target = combatant;
                sourceOwnerId = combatant.Id;
                sourceSideId = combatant.SideId;
            }
            else if (side is not null)
            {
                var active = state.GetCombatant(side.ActiveCombatantId);
                target = active;
                user = ResolveOptionalCombatantId(state, expiringToken.SourceOwnerId) is { } tokenSourceId
                    ? state.GetCombatant(tokenSourceId)
                    : active;
                sourceOwnerId = null;
                sourceSideId = side.Id;
            }
            else
            {
                target = null;
                user = ResolveOptionalCombatantId(state, expiringToken.SourceOwnerId) is { } tokenSourceId
                    ? state.GetCombatant(tokenSourceId)
                    : state.Sides.FirstOrDefault() is { } firstSide
                        ? state.GetCombatant(firstSide.ActiveCombatantId)
                        : state.Combatants.FirstOrDefault();
                sourceOwnerId = null;
                sourceSideId = null;
            }

            if (user is null)
            {
                return;
            }

            var action = new PlannedAction(
                new TurnChoice(TurnChoiceKind.UseTechnique, user.Id, TargetId: target?.Id),
                user.Id,
                Technique: null,
                Sequence: 0,
                Priority: 0,
                ActionStat: 0,
                IsContinuationRelease: false);

            var context = new RuleExecutionContext(
                operations,
                action,
                user,
                target,
                Incoming: null,
                SourceOwnerId: null,
                SourceSideId: null,
                SourceToken: expiringToken)
            {
                EventTokenId = expiringToken.Id,
                EventTokenDefinition = definition,
                CurrentPhase = EffectPhase.OnTokenExpired,
            };

            var effects = new List<ResolvedEffectAtom>();

            // 1. Run only the expiring token's own OnTokenExpired effects (never unrelated tokens).
            if (definition is not null)
            {
                effects.AddRange(definition.Effects
                    .Where(x => x.Phase == EffectPhase.OnTokenExpired)
                    .Select(x => new ResolvedEffectAtom(x, sourceOwnerId, sourceSideId, expiringToken, null, null)));
            }

            // 2. Run eligible combatant traits observing OnTokenExpired.
            foreach (var observer in state.Combatants)
            {
                foreach (var traitId in observer.TraitsBySlot.Values)
                {
                    var trait = ruleset.FindTrait(traitId);
                    if (trait is null)
                    {
                        continue;
                    }

                    effects.AddRange(trait.Effects
                        .Where(x =>
                            x.Phase == EffectPhase.OnTokenExpired &&
                            CombatantEligibility.CanTriggerEffect(state, observer, EffectPhase.OnTokenExpired, context, x, CombatantEffectScope.EligibleWithOptIns))
                        .Select(x => new ResolvedEffectAtom(x, observer.Id, observer.SideId, null, trait.Id, trait.SlotId)));
                }
            }

            // 3. Run ruleset-wide script hooks observing OnTokenExpired.
            AddRulesetScriptHooks(effects, EffectPhase.OnTokenExpired);

            if (effects.Count > 0 || proposalInterceptor is not null)
            {
                ApplyResolvedEffects(effects, context, preserveCollectionOrder: true);
            }
        }
    }

    private static string? SourceId(RuleExecutionContext context)
    {
        return context.SourceToken?.Id ?? context.SourceTraitId ?? context.Action.Technique?.Id;
    }
}

internal sealed record PlannedAction(
    TurnChoice Choice,
    string UserId,
    TechniqueDefinition? Technique,
    int Sequence,
    int Priority,
    int ActionStat,
    bool IsContinuationRelease,
    string? ResourceFallbackSourceId = null,
    bool ReverseActionOrder = false);

internal sealed record ResolvedEffectAtom(
    EffectAtom Atom,
    string? SourceOwnerId,
    string? SourceSideId,
    StateToken? SourceToken,
    string? SourceTraitId,
    string? SourceSlotId,
    TechniqueDefinition? SourceTechnique = null);

internal sealed record RuleExecutionContext(
    BattleOperations Operations,
    PlannedAction Action,
    CombatantState User,
    CombatantState? Target,
    CombatantState? Incoming,
    string? SourceOwnerId,
    string? SourceSideId,
    StateToken? SourceToken,
    string? SourceTraitId = null,
    string? SourceSlotId = null,
    TechniqueDefinition? SourceTechnique = null)
{
    public BattleRuntime Runtime => Operations.Runtime;

    public bool ActionBlocked { get; set; }

    public string? BlockDetailId { get; set; }

    public string? RedirectTargetId { get; set; }

    public string? RedirectDetailId { get; set; }

    public int HitCount { get; set; } = 1;

    public int HitNumber { get; set; }

    public int CriticalStage { get; set; } = Operations.Ruleset.DamageModel.DefaultCriticalStage;

    public decimal AccuracyMultiplier { get; set; } = 1m;

    public decimal ChanceMultiplier { get; set; } = 1m;

    public int ResourceCost { get; set; }

    public int? EffectiveBasePower { get; set; }

    public string? TechniqueAffinityOverride { get; set; }

    public string? EffectiveTechniqueAffinityId => TechniqueAffinityOverride ?? Action.Technique?.AffinityId;

    public string? OffenseStatOverrideId { get; set; }

    public ActorSelector? OffenseStatOverrideActor { get; set; }

    public string? DefenseStatOverrideId { get; set; }

    public ActorSelector? DefenseStatOverrideActor { get; set; }

    public bool ReverseActionOrder { get; set; }

    public List<TraitSuppressionRule> SuppressedTraits { get; set; } = [];

    public List<TokenBypassRule> BypassedTokenRules { get; set; } = [];

    public int Priority { get; set; }

    public int ActionStat { get; set; }

    public decimal DamageValue { get; set; }

    public List<CalculationModifier> DamageModifiers { get; set; } = [];

    public bool ActionHit { get; set; }

    public int DamageDealt { get; set; }

    public List<AppliedToken> AppliedTokens { get; set; } = [];

    public List<StatStageChange> StatStageChanges { get; set; } = [];

    public EffectPhase? CurrentPhase { get; set; }

    public bool ProposalCancelled { get; set; }

    public string? ProposalCancelDetailId { get; set; }

    public DamageOrigin? DamageOrigin { get; set; }

    public string? ProposedStatId { get; set; }

    public int ProposedStatStageDelta { get; set; }

    public string? EventTokenId { get; set; }

    public TokenDefinition? EventTokenDefinition { get; set; }

    public TokenApplicationTarget? ProposedTokenTarget { get; set; }

    public string? ProposedTokenSourceOwnerId { get; set; }

    public bool IsTraitSuppressed(string combatantId, string traitId, string? slotId, RulesetDefinition ruleset)
    {
        if (SuppressedTraits.Count == 0)
        {
            return false;
        }

        TraitDefinition? resolvedTrait = null;
        var lookedUpTrait = false;

        foreach (var rule in SuppressedTraits)
        {
            if (rule.CombatantId is not null &&
                !string.Equals(rule.CombatantId, combatantId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (rule.SlotId is not null)
            {
                var effectiveSlotId = slotId;
                if (effectiveSlotId is null)
                {
                    if (!lookedUpTrait)
                    {
                        resolvedTrait = ruleset.FindTrait(traitId);
                        lookedUpTrait = true;
                    }

                    effectiveSlotId = resolvedTrait?.SlotId;
                }

                if (!string.Equals(rule.SlotId, effectiveSlotId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            if (rule.TraitTag is not null)
            {
                if (!lookedUpTrait)
                {
                    resolvedTrait = ruleset.FindTrait(traitId);
                    lookedUpTrait = true;
                }

                if (resolvedTrait is null ||
                    !resolvedTrait.Tags.Contains(rule.TraitTag, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            return true;
        }

        return false;
    }

    public bool IsTokenBypassed(TokenDefinition definition, string? sourceOwnerId, string? sourceSideId)
    {
        if (BypassedTokenRules.Count == 0 || definition.Tags.Count == 0)
        {
            return false;
        }

        var isFieldToken = sourceOwnerId is null && sourceSideId is null;
        var matched = false;
        foreach (var rule in BypassedTokenRules)
        {
            var isRuleTargetOrSide =
                (sourceOwnerId is not null &&
                 rule.TargetCombatantId is not null &&
                 string.Equals(sourceOwnerId, rule.TargetCombatantId, StringComparison.OrdinalIgnoreCase)) ||
                (sourceOwnerId is null &&
                 sourceSideId is not null &&
                 rule.TargetSideId is not null &&
                 string.Equals(sourceSideId, rule.TargetSideId, StringComparison.OrdinalIgnoreCase));
            if (!isFieldToken && !isRuleTargetOrSide)
            {
                continue;
            }

            if (definition.Tags.Contains(rule.TokenTag, StringComparer.OrdinalIgnoreCase))
            {
                rule.MatchedBypassedToken = true;
                matched = true;
            }
        }

        return matched;
    }
}

internal sealed record TraitSuppressionRule(string? CombatantId, string? SlotId, string? TraitTag);

internal sealed class TokenBypassRule(
    string tokenTag,
    decimal? damageMultiplier,
    string? detailId,
    string? targetCombatantId,
    string? targetSideId)
{
    public string TokenTag { get; } = tokenTag;

    public decimal? DamageMultiplier { get; } = damageMultiplier;

    public string? DetailId { get; } = detailId;

    public string? TargetCombatantId { get; } = targetCombatantId;

    public string? TargetSideId { get; } = targetSideId;

    public bool MatchedBypassedToken { get; set; }

    public TokenBypassRule Clone() => new(TokenTag, DamageMultiplier, DetailId, TargetCombatantId, TargetSideId)
    {
        MatchedBypassedToken = MatchedBypassedToken,
    };

    public TokenBypassRule Rebind(string targetCombatantId, string targetSideId) =>
        new(TokenTag, DamageMultiplier, DetailId, targetCombatantId, targetSideId)
        {
            MatchedBypassedToken = MatchedBypassedToken,
        };
}

internal sealed record AppliedToken(string ActorId, string TokenId);

internal sealed record StatStageChange(string ActorId, string StatId, int Delta);
