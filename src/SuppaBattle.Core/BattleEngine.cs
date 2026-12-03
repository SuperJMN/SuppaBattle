using System.Diagnostics;

namespace SuppaBattle.Core;

public sealed class BattleEngine
{
    private const int MaximumHitCount = 100;

    private readonly RulesetDefinition ruleset;
    private readonly IRandomSource random;

    public BattleEngine(RulesetDefinition ruleset, IRandomSource random)
    {
        this.ruleset = ruleset;
        this.random = random;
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
            AtomKind.ModifyStatStageDelta => true,
            _ => false,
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

        foreach (var action in planned.OrderByDescending(x => x.Priority).ThenByDescending(x => x.ActionStat).ThenBy(x => x.Sequence))
        {
            ExecuteAction(action, operations);
            runtime.MarkActed(action.UserId);
        }

        ApplyEndRoundEffects(operations);
        TickTokens(operations);
        working.AdvanceRound();
        return new TurnResult(working, operations.Events, operations.Calculations);
    }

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
        return action with { Priority = context.Priority, ActionStat = context.ActionStat };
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
            SourceToken: null);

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
        else if (!operations.TrySpendTechniqueResource(user.Id, technique))
        {
            operations.EmitEvent(BattleEventKind.ActionFailed, action.UserId, target?.Id, technique.Id, "resource.empty");
            return;
        }

        operations.EmitEvent(BattleEventKind.TechniqueUsed, action.UserId, target?.Id, technique.Id);
        ExecuteUsedTechnique(action, user, target, technique, operations, context);
        operations.SetLastTechnique(user.Id, technique.Id);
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

        if (IsBlockedByNonDamagingAffinityImmunity(technique, target))
        {
            operations.EmitEvent(BattleEventKind.TechniqueHadNoEffect, action.UserId, target!.Id, technique.Id);
            ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: false);
            ClearContinuationIfReleased(action, user, operations);
            return;
        }

        var effectiveAccuracy = CalculateAccuracy(technique, user, target, context.AccuracyMultiplier);
        if (!technique.BypassAccuracyCheck && effectiveAccuracy < 100 && operations.RollRandom(100) >= effectiveAccuracy)
        {
            operations.EmitEvent(BattleEventKind.TechniqueMissed, action.UserId, target?.Id, technique.Id);
            ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: true);
            ClearContinuationIfReleased(action, user, operations);
            return;
        }

        context.ActionHit = true;
        if (target is not null && technique.DealsDamage)
        {
            ResolveDamage(action, user, target, operations, context);
        }

        ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: true);
        ClearContinuationIfReleased(action, user, operations);
    }

    private static void ClearContinuationIfReleased(PlannedAction action, CombatantState user, BattleOperations operations)
    {
        if (action.IsContinuationRelease)
        {
            operations.SetPendingTechnique(user.Id, null);
        }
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
        for (var hit = 1; hit <= Math.Clamp(context.HitCount, 1, MaximumHitCount); hit++)
        {
            if (target.IsDefeated)
            {
                break;
            }

            context.HitNumber = hit;
            var ignoreUnfavorableStagesOnCrit = ruleset.DamageModel.CriticalIgnoresUnfavorableStages;
            var isCritical = ignoreUnfavorableStagesOnCrit && RollCriticalHit(context.CriticalStage, operations);
            var ignoreUnfavorableStages = ignoreUnfavorableStagesOnCrit && isCritical;

            var offenseStatId = ruleset.StatSchema.GetOffenseStat(technique.CategoryId);
            var defenseStatId = ruleset.StatSchema.GetDefenseStat(technique.CategoryId);
            var offense = GetDamageOffenseStat(user, offenseStatId, ignoreUnfavorableStages);
            var defense = GetDamageDefenseStat(target, defenseStatId, ignoreUnfavorableStages);
            var baseDamage = CalculateBaseDamage(technique, user, offense, defense);
            var affinity = ruleset.GetAffinityMultiplierBreakdown(
                technique.AffinityId,
                target.AffinityIds,
                technique.AffinityMultiplierOverrides);
            var modifiers = new List<CalculationModifier>();
            var finalDamage = CalculateModifiedDamage(technique, user, baseDamage, affinity, modifiers);
            context.DamageValue = finalDamage;
            context.DamageModifiers = modifiers;
            ApplyEffects(EffectPhase.ModifyDamage, context, includeTechnique: true);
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
    }

    private decimal CalculateBaseDamage(TechniqueDefinition technique, CombatantState user, int offense, int defense)
    {
        return string.Equals(ruleset.DamageModel.Kind, "levelScaled", StringComparison.OrdinalIgnoreCase)
            ? CalculateLevelScaledBaseDamage(GetDamageLevel(user), technique.Power, offense, defense)
            : Math.Max(1, technique.Power + offense - defense);
    }

    private int CalculateModifiedDamage(
        TechniqueDefinition technique,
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

        if (HasSameAffinity(technique, user) && ruleset.DamageModel.SameAffinityMultiplier != 1m)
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

    private static bool HasSameAffinity(TechniqueDefinition technique, CombatantState user)
    {
        return !string.IsNullOrWhiteSpace(technique.AffinityId) &&
               user.AffinityIds.Contains(technique.AffinityId, StringComparer.OrdinalIgnoreCase);
    }

    private bool IsBlockedByNonDamagingAffinityImmunity(TechniqueDefinition technique, CombatantState? target)
    {
        if (technique.DealsDamage ||
            !technique.CheckAffinityImmunity ||
            target is null ||
            string.IsNullOrWhiteSpace(technique.AffinityId))
        {
            return false;
        }

        return ruleset.GetAffinityMultiplier(
            technique.AffinityId,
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

    private void ApplyResolvedEffects(IReadOnlyList<ResolvedEffectAtom> effects, RuleExecutionContext context)
    {
        var deferredCleanups = new List<PendingSwitchOutCleanup>();
        try
        {
            foreach (var (atom, sourceOwnerId, sourceSideId, sourceToken, sourceTraitId, sourceSlotId, sourceTechnique) in effects)
            {
                if (atom.Kind == AtomKind.BlockTokenApplication && context.CurrentPhase != EffectPhase.BeforeTokenApply)
                {
                    continue;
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
                    continue;
                }

                if (atom.ChancePercent is not null && !RollChance(atom, enriched))
                {
                    enriched.Operations.EmitEvent(BattleEventKind.ChanceFailed, enriched.User.Id, enriched.Target?.Id, SourceId(enriched), atom.TokenId);
                    continue;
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
                context.StatStageChanges = enriched.StatStageChanges;
                context.ProposedStatStageDelta = enriched.ProposedStatStageDelta;
                if (enriched.ProposalCancelled)
                {
                    context.ProposalCancelled = true;
                    context.ProposalCancelDetailId = enriched.ProposalCancelDetailId;
                    return;
                }

                if (enriched.ActionBlocked)
                {
                    context.ActionBlocked = true;
                    context.BlockDetailId = enriched.BlockDetailId;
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

    private static bool RollChance(EffectAtom atom, RuleExecutionContext context)
    {
        var chance = FormulaEvaluator.Evaluate(atom.ChancePercent!, context);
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
                if (definition is null)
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
            if (definition is null)
            {
                continue;
            }

            effects.AddRange(definition.Effects
                .Where(x => x.Phase == phase)
                .Select(x => new ResolvedEffectAtom(x, null, null, token, null, null)));
        }

        return effects;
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
            if (trait is null)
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
            if (definition is null)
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
                context.ActionBlocked = true;
                context.BlockDetailId = atom.DetailId;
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
                context.ActionBlocked = true;
                context.BlockDetailId = atom.DetailId;
                break;
            case AtomKind.QueueContinuation:
                context.Operations.SetPendingTechnique(context.User.Id, atom.ContinuationTechniqueId ?? context.Action.Technique?.Id);
                context.ActionBlocked = true;
                context.BlockDetailId = atom.DetailId;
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
            default:
                throw new NotSupportedException($"Atom kind '{atom.Kind}' is not supported by {nameof(BattleEngine)}.");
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

        var target = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (target is null)
        {
            return;
        }

        var delta = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        context.Operations.ModifyStatStage(target.Id, atom.StatId, delta, SourceId(context));
    }

    private static void ApplyResetStatStages(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (target is null)
        {
            return;
        }

        context.Operations.ResetStatStages(target.Id);
    }

    private static void ApplyDamageModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null || context.DamageValue <= 0)
        {
            return;
        }

        var factor = FormulaEvaluator.Evaluate(atom.Amount, context);
        var before = context.DamageValue;
        var modified = decimal.Floor(FormulaEvaluator.SafeMultiply(before, factor));
        if (factor > 0)
        {
            modified = Math.Max(1, modified);
        }

        context.DamageValue = Math.Max(0, modified);
        context.DamageModifiers.Add(new CalculationModifier(
            atom.DetailId ?? context.SourceToken?.Id ?? "damage.modified",
            before,
            context.DamageValue,
            factor));
    }

    private static void ApplyActionStatModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null || context.ActionStat <= 0)
        {
            return;
        }

        var factor = FormulaEvaluator.Evaluate(atom.Amount, context);
        var modified = decimal.Floor(FormulaEvaluator.SafeMultiply(context.ActionStat, factor));
        if (factor > 0)
        {
            modified = Math.Max(1, modified);
        }

        context.ActionStat = Math.Max(0, FloorToInt32(modified));
    }

    private static void ApplyAccuracyModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.Amount is null)
        {
            return;
        }

        context.AccuracyMultiplier = FormulaEvaluator.SafeMultiply(
            context.AccuracyMultiplier,
            Math.Max(0m, FormulaEvaluator.Evaluate(atom.Amount, context)));
    }

    private static void ApplyHealthFloor(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (target is null || atom.Amount is null || context.DamageValue <= 0)
        {
            return;
        }

        var floor = Math.Max(0, FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context)));
        var maximumDamage = Math.Max(0, target.CurrentHealth - floor);
        if (context.DamageValue <= maximumDamage)
        {
            return;
        }

        var before = context.DamageValue;
        context.DamageValue = maximumDamage;
        context.DamageModifiers.Add(new CalculationModifier(
            atom.DetailId ?? "health-floor",
            before,
            context.DamageValue,
            floor));
    }

    private static void ApplyDirectDamage(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (target is null || atom.Amount is null)
        {
            return;
        }

        var damage = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        var origin = CreateDirectDamageOrigin(atom, context, target);
        context.Operations.DealDamage(target.Id, damage, atom.TokenId ?? SourceId(context), origin);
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

        context.ProposalCancelled = true;
        context.ProposalCancelDetailId = atom.DetailId;
        if (context.CurrentPhase == EffectPhase.BeforeDirectDamage)
        {
            context.DamageValue = 0m;
        }
        else if (context.CurrentPhase == EffectPhase.BeforeStatStageChange)
        {
            context.ProposedStatStageDelta = 0;
        }
    }

    private static void ApplyStatStageDeltaModifier(EffectAtom atom, RuleExecutionContext context)
    {
        if (context.CurrentPhase != EffectPhase.BeforeStatStageChange || atom.Amount is null || context.ProposedStatStageDelta == 0)
        {
            return;
        }

        var factor = FormulaEvaluator.Evaluate(atom.Amount, context);
        var scaled = decimal.Truncate(FormulaEvaluator.SafeMultiply(context.ProposedStatStageDelta, factor));
        context.ProposedStatStageDelta = scaled >= int.MaxValue
            ? int.MaxValue
            : scaled <= int.MinValue
                ? int.MinValue
                : (int)scaled;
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

        context.ProposalCancelled = true;
        context.ProposalCancelDetailId = atom.DetailId ?? atom.TokenTag.Trim();
    }

    private static string? NormalizeOptionalOriginId(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? ResolveOptionalCombatantId(BattleState state, string? candidateId)
    {
        var normalized = NormalizeOptionalOriginId(candidateId);
        if (normalized is null)
        {
            return null;
        }

        return state.Combatants.FirstOrDefault(c => string.Equals(c.Id, normalized, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private static void ApplyHealing(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (target is null || atom.Amount is null)
        {
            return;
        }

        var amount = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        context.Operations.Heal(target.Id, amount, atom.TokenId ?? SourceId(context));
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

    private static int SaturatingAddInt32(int current, int delta)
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
                var actor = ActorSelectorResolver.ResolveActor(atom.Target, context);
                if (actor is not null)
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
        var sourceOwnerId = context.SourceOwnerId ?? context.User.Id;
        var sourceId = SourceId(context);

        switch (scope)
        {
            case TokenScope.Combatant:
                var combatant = ActorSelectorResolver.ResolveActor(atom.Target, context);
                if (combatant is not null)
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

    private static void ActivateTrait(EffectAtom atom, RuleExecutionContext context)
    {
        var actor = ActorSelectorResolver.ResolveActor(atom.Target, context);
        context.Operations.EmitEvent(
            BattleEventKind.TraitActivated,
            actor?.Id ?? context.SourceOwnerId ?? context.User.Id,
            sourceId: context.SourceTraitId ?? SourceId(context),
            detailId: context.SourceSlotId);
    }

    private static void ClearTraitSlot(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TraitSlotId))
        {
            return;
        }

        var actor = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (actor is not null)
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

        var actor = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (actor is not null)
        {
            context.Operations.ClearTokensByTag(actor.Id, atom.TokenTag, SourceId(context));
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

        var actor = ActorSelectorResolver.ResolveActor(atom.Target, context);
        if (actor is not null)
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

        if (ActorSelectorResolver.TryResolveTarget(atom.Target, atom.TokenId, context, out var target))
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

        if (ActorSelectorResolver.TryResolveTarget(atom.Target, atom.TokenId, context, out var target))
        {
            context.Operations.ClearProperty(target, atom.PropertyKey);
        }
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
            if (effects.Count > 0)
            {
                ApplyResolvedEffects(effects, context);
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

            if (effects.Count > 0)
            {
                ApplyResolvedEffects(effects, context);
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
    string? ResourceFallbackSourceId = null);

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

    public int HitCount { get; set; } = 1;

    public int HitNumber { get; set; }

    public int CriticalStage { get; set; } = Operations.Ruleset.DamageModel.DefaultCriticalStage;

    public decimal AccuracyMultiplier { get; set; } = 1m;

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
}

internal sealed record AppliedToken(string ActorId, string TokenId);

internal sealed record StatStageChange(string ActorId, string StatId, int Delta);
