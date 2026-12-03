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
            AtomKind.ClearProperty => true,
            _ => false,
        };
    }

    public TurnResult ExecuteRound(BattleState state, params TurnChoice[] choices)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(choices);

        var working = state.Clone();
        var runtime = new BattleRuntime(working, ruleset, random);
        var planned = choices.Select((choice, index) => Plan(choice, index, runtime)).ToArray();

        foreach (var action in planned)
        {
            runtime.RegisterPlan(action.UserId, action.Technique);
        }

        foreach (var action in planned.OrderByDescending(x => x.Priority).ThenByDescending(x => x.ActionStat).ThenBy(x => x.Sequence))
        {
            ExecuteAction(action, runtime);
            runtime.MarkActed(action.UserId);
        }

        ApplyEndRoundEffects(runtime);
        TickTokens(working);
        working.AdvanceRound();
        return new TurnResult(working, runtime.Messages, runtime.Calculations);
    }

    public TurnResult ReplaceDefeatedActiveCombatant(BattleState state, string sideId, string incomingCombatantId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(sideId);
        ArgumentException.ThrowIfNullOrWhiteSpace(incomingCombatantId);

        var working = state.Clone();
        var runtime = new BattleRuntime(working, ruleset, random);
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

        outgoing.SetPendingTechnique(null);
        ApplySwitchOutCleanup(outgoing, runtime, "replacement");

        runtime.State.SetActiveCombatant(outgoing.SideId, incoming.Id);
        runtime.AddMessage(BattleEventKind.CombatantSwitched, outgoing.Id, incoming.Id, "replacement");

        var context = new RuleExecutionContext(runtime, action, outgoing, incoming, incoming, null, outgoing.SideId, null);
        ApplyEffects(EffectPhase.SwitchIn, context, includeTechnique: false);
        return new TurnResult(working, runtime.Messages, runtime.Calculations);
    }

    private PlannedAction Plan(TurnChoice choice, int sequence, BattleRuntime runtime)
    {
        var user = runtime.State.GetCombatant(choice.UserId);
        if (!runtime.State.IsActiveCombatant(user.Id))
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
        var target = ResolveTarget(action, runtime);
        var context = new RuleExecutionContext(
            runtime,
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

    private void ExecuteAction(PlannedAction action, BattleRuntime runtime)
    {
        var user = runtime.State.GetCombatant(action.UserId);
        if (user.IsDefeated || !runtime.State.IsActiveCombatant(user.Id))
        {
            return;
        }

        if (action.Choice.Kind == TurnChoiceKind.Switch)
        {
            var incoming = runtime.State.GetCombatant(action.Choice.IncomingCombatantId ?? throw new InvalidOperationException("Switch choice is missing an incoming combatant."));
            var switchContext = new RuleExecutionContext(
                runtime,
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
                runtime.AddMessage(BattleEventKind.ActionFailed, action.UserId, incoming.Id, detailId: switchContext.BlockDetailId);
                return;
            }

            ExecuteSwitch(action, runtime, fireSwitchInEffects: true);
            return;
        }

        var technique = action.Technique!;
        var target = ResolveTarget(action, runtime);
        var context = new RuleExecutionContext(
            runtime,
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
            runtime.AddMessage(BattleEventKind.ActionFailed, action.UserId, target?.Id, technique.Id, context.BlockDetailId);
            return;
        }

        if (action.ResourceFallbackSourceId is not null)
        {
            runtime.AddMessage(BattleEventKind.ResourceFallbackUsed, action.UserId, target?.Id, technique.Id, action.ResourceFallbackSourceId);
        }
        else if (!user.TrySpendTechniqueResource(technique))
        {
            runtime.AddMessage(BattleEventKind.ActionFailed, action.UserId, target?.Id, technique.Id, "resource.empty");
            return;
        }

        runtime.AddMessage(BattleEventKind.TechniqueUsed, action.UserId, target?.Id, technique.Id);
        ExecuteUsedTechnique(action, user, target, technique, runtime, context);
        user.SetLastTechnique(technique.Id);
    }

    private void ExecuteUsedTechnique(
        PlannedAction action,
        CombatantState user,
        CombatantState? target,
        TechniqueDefinition technique,
        BattleRuntime runtime,
        RuleExecutionContext context)
    {
        ApplyEffects(EffectPhase.BeforeAccuracy, context, includeTechnique: true);
        if (context.ActionBlocked)
        {
            runtime.AddMessage(BattleEventKind.ActionFailed, action.UserId, target?.Id, technique.Id, context.BlockDetailId);
            return;
        }

        if (IsBlockedByNonDamagingAffinityImmunity(technique, target))
        {
            runtime.AddMessage(BattleEventKind.TechniqueHadNoEffect, action.UserId, target!.Id, technique.Id);
            ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: false);
            ClearContinuationIfReleased(action, user);
            return;
        }

        var effectiveAccuracy = CalculateAccuracy(technique, user, target, context.AccuracyMultiplier);
        if (!technique.BypassAccuracyCheck && effectiveAccuracy < 100 && random.Next(100) >= effectiveAccuracy)
        {
            runtime.AddMessage(BattleEventKind.TechniqueMissed, action.UserId, target?.Id, technique.Id);
            ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: true);
            ClearContinuationIfReleased(action, user);
            return;
        }

        context.ActionHit = true;
        if (target is not null && technique.DealsDamage)
        {
            ResolveDamage(action, user, target, runtime, context);
        }

        ApplyEffects(EffectPhase.AfterAction, context, includeTechnique: true);
        ClearContinuationIfReleased(action, user);
    }

    private void ClearContinuationIfReleased(PlannedAction action, CombatantState user)
    {
        if (action.IsContinuationRelease)
        {
            user.SetPendingTechnique(null);
        }
    }

    private CombatantState? ResolveTarget(PlannedAction action, BattleRuntime runtime)
    {
        var technique = action.Technique!;
        if (technique.Targeting == TargetPolicy.Self)
        {
            return runtime.State.GetCombatant(action.UserId);
        }

        if (action.Choice.TargetSideId is not null)
        {
            return runtime.State.GetActiveCombatant(action.Choice.TargetSideId);
        }

        if (action.Choice.TargetId is null)
        {
            return null;
        }

        return runtime.State.GetCombatant(action.Choice.TargetId);
    }

    private void ResolveDamage(PlannedAction action, CombatantState user, CombatantState target, BattleRuntime runtime, RuleExecutionContext context)
    {
        var technique = action.Technique!;
        ApplyEffects(EffectPhase.DetermineHitCount, context, includeTechnique: true);

        TurnDamageRecord? actionDamageRecord = null;
        for (var hit = 1; hit <= Math.Clamp(context.HitCount, 1, MaximumHitCount); hit++)
        {
            if (target.IsDefeated)
            {
                break;
            }

            context.HitNumber = hit;
            var ignoreUnfavorableStagesOnCrit = ruleset.DamageModel.CriticalIgnoresUnfavorableStages;
            var isCritical = ignoreUnfavorableStagesOnCrit && RollCriticalHit(context.CriticalStage);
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
                isCritical = RollCriticalHit(context.CriticalStage);
            }

            if (finalDamage > 0 && isCritical)
            {
                var before = finalDamage;
                finalDamage = Math.Max(1, ScaleDamageWithFloor(before, ruleset.DamageModel.CriticalMultiplier, preserveMinimumOneForPositiveFactor: true));
                modifiers.Add(new CalculationModifier("critical.multiplier", before, finalDamage, ruleset.DamageModel.CriticalMultiplier));
            }

            if (TryGetDamageVarianceRange(out var minVariance, out var maxVariance) && finalDamage > 0)
            {
                var factor = RollDamageVariance(minVariance, maxVariance);
                var before = finalDamage;
                finalDamage = ScaleDamageWithFloor(before, factor, preserveMinimumOneForPositiveFactor: true);
                modifiers.Add(new CalculationModifier("damage.variance", before, finalDamage, factor));
            }

            runtime.AddCalculation(new CalculationTrace(
                CalculationKind.Damage,
                user.Id,
                target.Id,
                technique.Id,
                baseDamage,
                finalDamage,
                modifiers,
                hit));

            var applied = runtime.ApplyDamage(target.Id, finalDamage, technique.Id);
            runtime.LastDamage = applied;
            context.DamageDealt = SaturatingAddInt32(context.DamageDealt, applied);
            if (applied > 0)
            {
                if (actionDamageRecord is null)
                {
                    actionDamageRecord = runtime.RecordDamageReceived(target.Id, user.Id, technique.CategoryId, applied);
                }
                else
                {
                    runtime.UpdateDamageRecord(actionDamageRecord, context.DamageDealt);
                }
            }

            ApplyEffects(EffectPhase.AfterHit, context, includeTechnique: true);
            if (applied == 0 && finalDamage == 0)
            {
                runtime.AddMessage(BattleEventKind.TechniqueHadNoEffect, user.Id, target.Id, technique.Id);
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

    private bool RollCriticalHit(int stage)
    {
        var criticalPercent = CriticalPercent(stage);
        return criticalPercent >= 100 || (criticalPercent > 0 && random.Next(100) < criticalPercent);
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

    private decimal RollDamageVariance(decimal min, decimal max)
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

        var roll = random.Next(spanSteps + 1);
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

    private void ExecuteSwitch(
        PlannedAction action,
        BattleRuntime runtime,
        bool fireSwitchInEffects,
        List<PendingSwitchOutCleanup>? deferredCleanups = null)
    {
        var user = runtime.State.GetCombatant(action.UserId);
        var incomingId = action.Choice.IncomingCombatantId ?? throw new InvalidOperationException("Switch choice is missing an incoming combatant.");
        var incoming = runtime.State.GetCombatant(incomingId);
        ExecuteSwitch(action, runtime, user, incoming, "switch", fireSwitchInEffects, deferredCleanups);
    }

    private void ExecuteSwitch(
        PlannedAction action,
        BattleRuntime runtime,
        CombatantState outgoing,
        CombatantState incoming,
        string sourceId,
        bool fireSwitchInEffects,
        List<PendingSwitchOutCleanup>? deferredCleanups = null)
    {
        if (!runtime.State.IsActiveCombatant(outgoing.Id))
        {
            throw new InvalidOperationException($"Combatant '{outgoing.Id}' is not active.");
        }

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

        outgoing.SetPendingTechnique(null);
        var switchOutContext = new RuleExecutionContext(runtime, action, outgoing, incoming, incoming, null, outgoing.SideId, null);
        ApplyEffects(EffectPhase.SwitchOut, switchOutContext, includeTechnique: false);

        if (deferredCleanups is not null)
        {
            deferredCleanups.Add(new PendingSwitchOutCleanup(outgoing, sourceId));
        }
        else
        {
            ApplySwitchOutCleanup(outgoing, runtime, sourceId);
        }

        runtime.State.SetActiveCombatant(outgoing.SideId, incoming.Id);
        runtime.AddMessage(BattleEventKind.CombatantSwitched, outgoing.Id, incoming.Id, sourceId);

        if (fireSwitchInEffects)
        {
            var context = new RuleExecutionContext(runtime, action, outgoing, incoming, incoming, null, outgoing.SideId, null);
            ApplyEffects(EffectPhase.SwitchIn, context, includeTechnique: false);
        }
    }

    private void ApplySwitchOutCleanup(CombatantState outgoing, BattleRuntime runtime, string sourceId)
    {
        var policy = ruleset.SwitchOutCleanup;
        if (policy.ResetStatStages)
        {
            outgoing.ResetStatStages();
        }

        if (!policy.ClearMarkedTokens)
        {
            return;
        }

        foreach (var token in outgoing.Tokens.ToArray())
        {
            var definition = ruleset.FindToken(token.Id);
            if (definition is not { Scope: TokenScope.Combatant, ClearOnSwitchOut: true })
            {
                continue;
            }

            outgoing.Tokens.Remove(token);
            runtime.AddMessage(BattleEventKind.TokenCleared, outgoing.Id, sourceId: sourceId, detailId: token.Id);
        }
    }

    private void ApplyEffects(
        EffectPhase phase,
        RuleExecutionContext context,
        bool includeTechnique,
        CombatantEffectScope combatantScope = CombatantEffectScope.EligibleWithOptIns)
    {
        var effects = CollectEffects(phase, context, includeTechnique, combatantScope);
        ApplyResolvedEffects(effects, context);
    }

    private void ApplyResolvedEffects(IReadOnlyList<ResolvedEffectAtom> effects, RuleExecutionContext context)
    {
        var deferredCleanups = new List<PendingSwitchOutCleanup>();
        try
        {
            foreach (var (atom, sourceOwnerId, sourceSideId, sourceToken, sourceTraitId, sourceSlotId) in effects)
            {
                if (atom.Kind == AtomKind.BlockTokenApplication)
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
                };

                if (atom.Guard is not null && !GuardEvaluator.Evaluate(atom.Guard, enriched))
                {
                    continue;
                }

                if (atom.ChancePercent is not null && !RollChance(atom, enriched))
                {
                    enriched.Runtime.AddMessage(BattleEventKind.ChanceFailed, enriched.User.Id, enriched.Target?.Id, SourceId(enriched), atom.TokenId);
                    continue;
                }

                ApplyAtom(atom, enriched, deferredCleanups);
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
                ApplySwitchOutCleanup(pending.Outgoing, context.Runtime, pending.SourceId);
            }
        }
    }

    private bool RollChance(EffectAtom atom, RuleExecutionContext context)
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

        return random.Next(100) < chance;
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
                .Select(x => new ResolvedEffectAtom(x, context.User.Id, context.User.SideId, null, null, null)));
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
        foreach (var traitId in combatant.TraitsBySlot.Values)
        {
            var trait = ruleset.FindTrait(traitId);
            if (trait is null)
            {
                continue;
            }

            effects.AddRange(trait.Effects
                .Where(x => x.Phase == phase && IsCombatantEffectEligible(combatant, phase, context, x, combatantScope))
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
                .Where(x => x.Phase == phase && IsCombatantEffectEligible(combatant, phase, context, x, combatantScope))
                .Select(x => new ResolvedEffectAtom(x, combatant.Id, combatant.SideId, token, null, null)));
        }
    }

    private static bool IsCombatantEffectEligible(
        CombatantState combatant,
        EffectPhase phase,
        RuleExecutionContext context,
        EffectAtom atom,
        CombatantEffectScope combatantScope)
    {
        var isActive = context.Runtime.State.IsActiveCombatant(combatant.Id);
        if (combatantScope == CombatantEffectScope.ActiveLivingOnly)
        {
            return isActive && !combatant.IsDefeated;
        }

        // Preserve SwitchOut (outgoing User) and SwitchIn (Incoming) participants even if
        // a switch flow evaluates those phases before or after active-slot mutation.
        var isSwitchParticipant =
            (phase == EffectPhase.SwitchOut && string.Equals(combatant.Id, context.User.Id, StringComparison.OrdinalIgnoreCase)) ||
            (phase == EffectPhase.SwitchIn && context.Incoming is not null && string.Equals(combatant.Id, context.Incoming.Id, StringComparison.OrdinalIgnoreCase));

        return (isActive || isSwitchParticipant || atom.TriggerWhileBenched) &&
               (!combatant.IsDefeated || atom.TriggerWhileDefeated);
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
                context.User.SetPendingTechnique(atom.ContinuationTechniqueId ?? context.Action.Technique?.Id);
                context.ActionBlocked = true;
                context.BlockDetailId = atom.DetailId;
                break;
            case AtomKind.SwitchActive:
                ExecuteSwitch(context.Action, context.Runtime, fireSwitchInEffects: false, deferredCleanups);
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
                context.User.Defeat();
                context.Runtime.AddMessage(BattleEventKind.CombatantDefeated, context.User.Id, null, context.Action.Technique?.Id);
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
                throw new UnreachableException("Passive BlockTokenApplication atoms are skipped before ApplyAtom and evaluated during token application.");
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

    private void ApplyStatStage(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.StatId) || atom.Amount is null)
        {
            return;
        }

        var target = ResolveActor(atom.Target, context);
        if (target is null)
        {
            return;
        }

        var before = target.GetStatStage(atom.StatId);
        var after = target.ChangeStatStage(atom.StatId, FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context)));
        var delta = after - before;
        if (delta != 0)
        {
            context.StatStageChanges.Add(new StatStageChange(target.Id, atom.StatId, delta));
            context.Runtime.AddMessage(BattleEventKind.StatStageChanged, target.Id, sourceId: SourceId(context), detailId: atom.StatId, value: delta);
        }
    }

    private void ApplyResetStatStages(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ResolveActor(atom.Target, context);
        if (target is null)
        {
            return;
        }

        target.ResetStatStages();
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

    private void ApplyHealthFloor(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ResolveActor(atom.Target, context);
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

    private void ApplyDirectDamage(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ResolveActor(atom.Target, context);
        if (target is null || atom.Amount is null)
        {
            return;
        }

        var damage = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        var applied = context.Runtime.ApplyDamage(target.Id, damage, atom.TokenId ?? SourceId(context));
        if (applied > 0)
        {
            var isDirectTechniqueAttack = context.SourceToken is null &&
                                          context.SourceTraitId is null &&
                                          context.Action.Technique is not null;
            var attackerId = isDirectTechniqueAttack
                ? context.User.Id
                : context.SourceToken is not null
                    ? context.SourceToken.SourceOwnerId ?? context.SourceOwnerId
                    : context.SourceOwnerId;
            var categoryId = isDirectTechniqueAttack &&
                             !string.Equals(target.Id, context.User.Id, StringComparison.OrdinalIgnoreCase)
                ? context.Action.Technique!.CategoryId
                : null;
            context.Runtime.RecordDamageReceived(target.Id, attackerId, categoryId, applied);
        }
    }

    private void ApplyHealing(EffectAtom atom, RuleExecutionContext context)
    {
        var target = ResolveActor(atom.Target, context);
        if (target is null || atom.Amount is null)
        {
            return;
        }

        var amount = FloorToInt32(FormulaEvaluator.Evaluate(atom.Amount, context));
        context.Runtime.ApplyHealing(target.Id, amount, atom.TokenId ?? SourceId(context));
    }

    private static int FloorToInt32(decimal value)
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

    private void ClearToken(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.TokenId is null)
        {
            return;
        }

        switch (atom.Target)
        {
            case ActorSelector.UserSide:
            case ActorSelector.TargetSide:
                var side = ResolveSide(atom.Target, context);
                RemoveToken(side.Tokens, atom.TokenId, side.ActiveCombatantId, context);
                break;
            case ActorSelector.Field:
                RemoveToken(context.Runtime.State.FieldTokens, atom.TokenId, context.User.Id, context);
                break;
            default:
                var actor = ResolveActor(atom.Target, context);
                if (actor is not null)
                {
                    RemoveToken(actor.Tokens, atom.TokenId, actor.Id, context);
                }
                break;
        }
    }

    private static void RemoveToken(List<StateToken> tokens, string tokenId, string subjectId, RuleExecutionContext context)
    {
        var token = tokens.FirstOrDefault(x => string.Equals(x.Id, tokenId, StringComparison.OrdinalIgnoreCase));
        if (token is null)
        {
            return;
        }

        tokens.Remove(token);
        context.Runtime.AddMessage(BattleEventKind.TokenCleared, subjectId, sourceId: SourceId(context), detailId: tokenId);
    }

    private void ApplyToken(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.TokenId is null)
        {
            return;
        }

        var definition = ruleset.FindToken(atom.TokenId);
        var scope = definition?.Scope ?? InferScope(atom.Target);
        var token = new StateToken(atom.TokenId, atom.Stacks, atom.Duration, context.SourceOwnerId ?? context.User.Id);

        switch (scope)
        {
            case TokenScope.Combatant:
                var combatant = ResolveActor(atom.Target, context);
                if (combatant is not null)
                {
                    if (IsTokenApplicationBlocked(atom, context, TokenApplicationTarget.Combatant(combatant)))
                    {
                        return;
                    }

                    StateToken.AddOrStack(combatant.Tokens, token, definition?.MaxStacks);
                    context.AppliedTokens.Add(new AppliedToken(combatant.Id, atom.TokenId));
                    context.Runtime.AddMessage(BattleEventKind.TokenApplied, combatant.Id, null, SourceId(context), atom.TokenId);
                }
                break;
            case TokenScope.Side:
                var side = ResolveSide(atom.Target, context);
                if (IsTokenApplicationBlocked(atom, context, TokenApplicationTarget.Side(side)))
                {
                    return;
                }

                StateToken.AddOrStack(side.Tokens, token, definition?.MaxStacks);
                context.Runtime.AddMessage(BattleEventKind.TokenApplied, side.ActiveCombatantId, null, SourceId(context), atom.TokenId);
                break;
            case TokenScope.Field:
            case TokenScope.Battle:
                if (IsTokenApplicationBlocked(atom, context, TokenApplicationTarget.Field(context.User.Id)))
                {
                    return;
                }

                StateToken.AddOrStack(context.Runtime.State.FieldTokens, token, definition?.MaxStacks);
                context.Runtime.AddMessage(BattleEventKind.TokenApplied, context.User.Id, null, SourceId(context), atom.TokenId);
                break;
        }
    }

    private bool IsTokenApplicationBlocked(
        EffectAtom atom,
        RuleExecutionContext context,
        TokenApplicationTarget target)
    {
        if (atom.TokenId is null)
        {
            return false;
        }

        var token = ruleset.FindToken(atom.TokenId);
        if (token is null || token.Tags.Count == 0)
        {
            return false;
        }

        var recipient = ResolveTokenApplicationRecipient(context, target);

        foreach (var (blocker, sourceOwnerId, sourceSideId, sourceToken, sourceTraitId, sourceSlotId) in
                 CollectTokenApplicationBlockers(context, target))
        {
            if (string.IsNullOrWhiteSpace(blocker.TokenTag) ||
                token.Tags.Contains(blocker.TokenTag, StringComparer.OrdinalIgnoreCase) != true)
            {
                continue;
            }

            var enriched = context with
            {
                Target = recipient,
                SourceOwnerId = sourceOwnerId,
                SourceSideId = sourceSideId,
                SourceToken = sourceToken,
                SourceTraitId = sourceTraitId,
                SourceSlotId = sourceSlotId,
            };

            if (blocker.Guard is not null && !GuardEvaluator.Evaluate(blocker.Guard, enriched))
            {
                continue;
            }

            if (!BlockTargetMatches(blocker.Target, enriched, target))
            {
                continue;
            }

            context.Runtime.AddMessage(
                BattleEventKind.TokenApplicationBlocked,
                target.SubjectId,
                sourceId: SourceId(context),
                detailId: atom.TokenId);
            return true;
        }

        return false;
    }

    private static CombatantState? ResolveTokenApplicationRecipient(
        RuleExecutionContext context,
        TokenApplicationTarget target)
    {
        if (target.CombatantId is not null)
        {
            return context.Runtime.State.GetCombatant(target.CombatantId);
        }

        if (target.SideId is not null)
        {
            return context.Runtime.State.GetActiveCombatant(target.SideId);
        }

        return context.Target;
    }

    private IReadOnlyList<ResolvedEffectAtom> CollectTokenApplicationBlockers(
        RuleExecutionContext context,
        TokenApplicationTarget target)
    {
        var blockers = new List<ResolvedEffectAtom>();

        if (target.CombatantId is not null)
        {
            var combatant = context.Runtime.State.GetCombatant(target.CombatantId);
            AddCombatantBlockers(blockers, combatant);
        }

        if (target.SideId is not null)
        {
            var side = context.Runtime.State.GetSide(target.SideId);
            AddSideBlockers(blockers, side);
        }

        AddFieldBlockers(blockers, context.Runtime.State.FieldTokens);
        return blockers;
    }

    private void AddCombatantBlockers(
        List<ResolvedEffectAtom> blockers,
        CombatantState combatant)
    {
        foreach (var traitId in combatant.TraitsBySlot.Values)
        {
            var trait = ruleset.FindTrait(traitId);
            if (trait is null)
            {
                continue;
            }

            blockers.AddRange(trait.Effects
                .Where(effect =>
                    effect.Kind == AtomKind.BlockTokenApplication &&
                    (!combatant.IsDefeated || effect.TriggerWhileDefeated))
                .Select(effect => new ResolvedEffectAtom(effect, combatant.Id, combatant.SideId, null, trait.Id, trait.SlotId)));
        }

        foreach (var token in combatant.Tokens)
        {
            var definition = ruleset.FindToken(token.Id);
            if (definition is null)
            {
                continue;
            }

            blockers.AddRange(definition.Effects
                .Where(effect =>
                    effect.Kind == AtomKind.BlockTokenApplication &&
                    (!combatant.IsDefeated || effect.TriggerWhileDefeated))
                .Select(effect => new ResolvedEffectAtom(effect, combatant.Id, combatant.SideId, token, null, null)));
        }
    }

    private void AddSideBlockers(List<ResolvedEffectAtom> blockers, BattleSideState side)
    {
        foreach (var token in side.Tokens)
        {
            var definition = ruleset.FindToken(token.Id);
            if (definition is null)
            {
                continue;
            }

            blockers.AddRange(definition.Effects
                .Where(effect => effect.Kind == AtomKind.BlockTokenApplication)
                .Select(effect => new ResolvedEffectAtom(effect, null, side.Id, token, null, null)));
        }
    }

    private void AddFieldBlockers(List<ResolvedEffectAtom> blockers, IEnumerable<StateToken> fieldTokens)
    {
        foreach (var token in fieldTokens)
        {
            var definition = ruleset.FindToken(token.Id);
            if (definition is null)
            {
                continue;
            }

            blockers.AddRange(definition.Effects
                .Where(effect => effect.Kind == AtomKind.BlockTokenApplication)
                .Select(effect => new ResolvedEffectAtom(effect, null, null, token, null, null)));
        }
    }

    private bool BlockTargetMatches(
        ActorSelector selector,
        RuleExecutionContext context,
        TokenApplicationTarget target)
    {
        return selector switch
        {
            ActorSelector.Field => target.IsField,
            ActorSelector.UserSide or ActorSelector.TargetSide => target.SideId is not null &&
                string.Equals(ResolveSide(selector, context).Id, target.SideId, StringComparison.OrdinalIgnoreCase),
            _ => ResolveActor(selector, context) is { } actor &&
                (target.CombatantId is not null
                    ? string.Equals(actor.Id, target.CombatantId, StringComparison.OrdinalIgnoreCase)
                    : target.SideId is not null &&
                      string.Equals(actor.SideId, target.SideId, StringComparison.OrdinalIgnoreCase)),
        };
    }

    private void ActivateTrait(EffectAtom atom, RuleExecutionContext context)
    {
        var actor = ResolveActor(atom.Target, context);
        context.Runtime.AddMessage(
            BattleEventKind.TraitActivated,
            actor?.Id ?? context.SourceOwnerId ?? context.User.Id,
            sourceId: context.SourceTraitId ?? SourceId(context),
            detailId: context.SourceSlotId);
    }

    private void ClearTraitSlot(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TraitSlotId))
        {
            return;
        }

        ResolveActor(atom.Target, context)?.ClearTraitSlot(atom.TraitSlotId);
    }

    private void ClearTokensByTag(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.TokenTag))
        {
            return;
        }

        var actor = ResolveActor(atom.Target, context);
        if (actor is null)
        {
            return;
        }

        foreach (var token in actor.Tokens.ToArray())
        {
            var definition = ruleset.FindToken(token.Id);
            if (definition?.Tags.Contains(atom.TokenTag, StringComparer.OrdinalIgnoreCase) != true)
            {
                continue;
            }

            actor.Tokens.Remove(token);
            context.Runtime.AddMessage(BattleEventKind.TokenCleared, actor.Id, sourceId: SourceId(context), detailId: token.Id);
        }
    }

    private void SetTechniqueLock(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.LockId) || context.Action.Technique is null)
        {
            return;
        }

        var actor = ResolveActor(atom.Target, context);
        if (actor is null || actor.GetTechniqueLock(atom.LockId) is not null)
        {
            return;
        }

        actor.SetTechniqueLock(atom.LockId, context.Action.Technique.Id);
    }

    private void ClearTechniqueLock(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.LockId))
        {
            return;
        }

        ResolveActor(atom.Target, context)?.ClearTechniqueLock(atom.LockId);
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

        PropertyResolver.Set(atom.Target, atom.PropertyKey, value, atom.TokenId, context);
    }

    private static void ApplyClearProperty(EffectAtom atom, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(atom.PropertyKey))
        {
            return;
        }

        PropertyResolver.Clear(atom.Target, atom.PropertyKey, atom.TokenId, context);
    }

    private void ApplyForceSwitch(EffectAtom atom, RuleExecutionContext context)
    {
        var outgoing = ResolveActor(atom.Target, context);
        if (outgoing is null || outgoing.IsDefeated || !context.Runtime.State.IsActiveCombatant(outgoing.Id))
        {
            return;
        }

        var incoming = SelectForceSwitchReserve(
            context.Runtime.State,
            outgoing,
            atom.ReplacementPolicy,
            context.Runtime.Random);
        if (incoming is null)
        {
            return;
        }

        var forcedAction = context.Action with
        {
            Choice = TurnChoice.Switch(outgoing.Id, incoming.Id),
            UserId = outgoing.Id,
            IsContinuationRelease = false,
            ResourceFallbackSourceId = null,
        };

        ExecuteSwitch(
            forcedAction,
            context.Runtime,
            outgoing,
            incoming,
            SourceId(context) ?? atom.DetailId ?? "force-switch",
            fireSwitchInEffects: true);
    }

    private static CombatantState? SelectForceSwitchReserve(
        BattleState state,
        CombatantState outgoing,
        ForceSwitchReplacementPolicy replacementPolicy,
        IRandomSource random)
    {
        var reserves = state.Combatants
            .Where(combatant =>
                string.Equals(combatant.SideId, outgoing.SideId, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(combatant.Id, outgoing.Id, StringComparison.OrdinalIgnoreCase) &&
                !combatant.IsDefeated &&
                !state.IsActiveCombatant(combatant.Id))
            .ToArray();

        return replacementPolicy switch
        {
            ForceSwitchReplacementPolicy.FirstLiving => reserves.FirstOrDefault(),
            ForceSwitchReplacementPolicy.RandomLiving => reserves.Length == 0 ? null : reserves[random.Next(reserves.Length)],
            _ => reserves.FirstOrDefault(),
        };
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

    private void TransferTokens(EffectAtom atom, RuleExecutionContext context)
    {
        if (atom.TokenTag is null || context.Action.Choice.IncomingCombatantId is null)
        {
            return;
        }

        var incoming = context.Runtime.State.GetCombatant(context.Action.Choice.IncomingCombatantId);
        var transferable = context.User.Tokens
            .Where(t => ruleset.FindToken(t.Id)?.Tags.Contains(atom.TokenTag, StringComparer.OrdinalIgnoreCase) == true)
            .ToArray();

        foreach (var token in transferable)
        {
            StateToken.AddOrStack(incoming.Tokens, token.Clone(), ruleset.FindToken(token.Id)?.MaxStacks);
            context.User.Tokens.Remove(token);
        }
    }

    internal CombatantState? ResolveActor(ActorSelector selector, RuleExecutionContext context)
    {
        return selector switch
        {
            ActorSelector.User => context.User,
            ActorSelector.Target => context.Target,
            ActorSelector.Incoming => context.Incoming,
            ActorSelector.SourceOwner when context.SourceOwnerId is not null => context.Runtime.State.GetCombatant(context.SourceOwnerId),
            ActorSelector.TokenSource when context.SourceToken?.SourceOwnerId is not null => context.Runtime.State.GetCombatant(context.SourceToken.SourceOwnerId),
            ActorSelector.OpponentActive => ResolveOpponentActive(context),
            _ => null,
        };
    }

    private static CombatantState? ResolveOpponentActive(RuleExecutionContext context)
    {
        var sideId = context.SourceOwnerId is not null
            ? context.Runtime.State.GetCombatant(context.SourceOwnerId).SideId
            : context.User.SideId;

        var opponentSide = context.Runtime.State.Sides
            .FirstOrDefault(side => !string.Equals(side.Id, sideId, StringComparison.OrdinalIgnoreCase));

        return opponentSide is null ? null : context.Runtime.State.GetCombatant(opponentSide.ActiveCombatantId);
    }

    internal BattleSideState ResolveSide(ActorSelector selector, RuleExecutionContext context)
    {
        return selector switch
        {
            ActorSelector.UserSide => context.Runtime.State.GetSide(context.User.SideId),
            ActorSelector.TargetSide => context.Target is null
                ? context.Runtime.State.GetSide(context.User.SideId)
                : context.Runtime.State.GetSide(context.Target.SideId),
            _ => context.Runtime.State.GetSide(context.User.SideId),
        };
    }

    private void ApplyEndRoundEffects(BattleRuntime runtime)
    {
        var sides = runtime.State.Sides.ToArray();
        var processedActiveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < sides.Length; index++)
        {
            var combatant = runtime.State.GetCombatant(sides[index].ActiveCombatantId);
            if (combatant.IsDefeated)
            {
                continue;
            }

            processedActiveIds.Add(combatant.Id);
            var context = CreateEndRoundContext(runtime, combatant, index);
            ApplyEffects(EffectPhase.EndRound, context, includeTechnique: false, CombatantEffectScope.ActiveLivingOnly);
        }

        var offFieldSequence = sides.Length;
        foreach (var combatant in runtime.State.Combatants)
        {
            if (processedActiveIds.Contains(combatant.Id))
            {
                continue;
            }

            if (runtime.State.IsActiveCombatant(combatant.Id) && !combatant.IsDefeated)
            {
                continue;
            }

            var context = CreateEndRoundContext(runtime, combatant, offFieldSequence++);
            var effects = new List<ResolvedEffectAtom>();
            CollectCombatantEffects(effects, combatant, EffectPhase.EndRound, context, CombatantEffectScope.EligibleWithOptIns);
            if (effects.Count > 0)
            {
                ApplyResolvedEffects(effects, context);
            }
        }
    }

    private static RuleExecutionContext CreateEndRoundContext(BattleRuntime runtime, CombatantState combatant, int sequence)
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
            runtime,
            action,
            combatant,
            Target: null,
            Incoming: null,
            SourceOwnerId: null,
            SourceSideId: null,
            SourceToken: null);
    }

    private void TickTokens(BattleState state)
    {
        foreach (var combatant in state.Combatants)
        {
            if (combatant.IsDefeated)
            {
                continue;
            }

            var isActive = state.IsActiveCombatant(combatant.Id);
            foreach (var token in combatant.Tokens.ToArray())
            {
                if (!isActive && ruleset.FindToken(token.Id)?.TickWhileBenched != true)
                {
                    continue;
                }

                token.Tick();
                if (token.HasExpired)
                {
                    combatant.Tokens.Remove(token);
                }
            }
        }

        foreach (var tokenList in state.Sides.Select(s => s.Tokens).Append(state.FieldTokens))
        {
            foreach (var token in tokenList.ToArray())
            {
                token.Tick();
                if (token.HasExpired)
                {
                    tokenList.Remove(token);
                }
            }
        }
    }

    private static string? SourceId(RuleExecutionContext context)
    {
        return context.SourceToken?.Id ?? context.SourceTraitId ?? context.Action.Technique?.Id;
    }

    private enum CombatantEffectScope
    {
        EligibleWithOptIns,
        ActiveLivingOnly,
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
    string? SourceSlotId);

internal sealed record RuleExecutionContext(
    BattleRuntime Runtime,
    PlannedAction Action,
    CombatantState User,
    CombatantState? Target,
    CombatantState? Incoming,
    string? SourceOwnerId,
    string? SourceSideId,
    StateToken? SourceToken,
    string? SourceTraitId = null,
    string? SourceSlotId = null)
{
    public bool ActionBlocked { get; set; }

    public string? BlockDetailId { get; set; }

    public int HitCount { get; set; } = 1;

    public int HitNumber { get; set; }

    public int CriticalStage { get; set; } = Runtime.Ruleset.DamageModel.DefaultCriticalStage;

    public decimal AccuracyMultiplier { get; set; } = 1m;

    public int Priority { get; set; }

    public int ActionStat { get; set; }

    public decimal DamageValue { get; set; }

    public List<CalculationModifier> DamageModifiers { get; set; } = [];

    public bool ActionHit { get; set; }

    public int DamageDealt { get; set; }

    public List<AppliedToken> AppliedTokens { get; set; } = [];

    public List<StatStageChange> StatStageChanges { get; set; } = [];
}

internal sealed record AppliedToken(string ActorId, string TokenId);

internal sealed record TokenApplicationTarget(string? CombatantId, string? SideId, bool IsField, string SubjectId)
{
    public static TokenApplicationTarget Combatant(CombatantState combatant) =>
        new(combatant.Id, combatant.SideId, IsField: false, combatant.Id);

    public static TokenApplicationTarget Side(BattleSideState side) =>
        new(CombatantId: null, side.Id, IsField: false, side.ActiveCombatantId);

    public static TokenApplicationTarget Field(string subjectId) =>
        new(CombatantId: null, SideId: null, IsField: true, subjectId);
}

internal sealed record StatStageChange(string ActorId, string StatId, int Delta);

internal sealed record PendingSwitchOutCleanup(CombatantState Outgoing, string SourceId);
