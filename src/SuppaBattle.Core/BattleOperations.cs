namespace SuppaBattle.Core;

internal sealed class BattleOperations : IBattleOperations
{
    private const int MaxInterceptionDepth = 16;

    private readonly Action<EffectPhase, RuleExecutionContext, bool, CombatantEffectScope> applyPhaseEffects;
    private RuleExecutionContext? activeContext;
    private int interceptionDepth;

    public BattleOperations(
        BattleRuntime runtime,
        Action<EffectPhase, RuleExecutionContext, bool, CombatantEffectScope> applyPhaseEffects)
    {
        Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        this.applyPhaseEffects = applyPhaseEffects ?? throw new ArgumentNullException(nameof(applyPhaseEffects));
    }

    internal BattleRuntime Runtime { get; }

    public BattleState State => Runtime.State;

    public RulesetDefinition Ruleset => Runtime.Ruleset;

    public IReadOnlyList<BattleEvent> Events => Runtime.Messages;

    public IReadOnlyList<CalculationTrace> Calculations => Runtime.Calculations;

    internal ContextScope PushContext(RuleExecutionContext context)
    {
        var previous = activeContext;
        activeContext = context;
        return new ContextScope(this, previous);
    }

    internal bool TryEnterInterceptionScope(out InterceptionScope scope)
    {
        if (interceptionDepth >= MaxInterceptionDepth)
        {
            scope = default;
            return false;
        }

        interceptionDepth++;
        scope = new InterceptionScope(this);
        return true;
    }

    public int DealDamage(string combatantId, int amount, string? sourceId = null, DamageOrigin? origin = null)
    {
        return DealDamageCore(
            combatantId,
            amount,
            sourceId,
            origin,
            accumulationGroup: null,
            runDirectDamageInterception: true,
            causeTechnique: activeContext?.SourceTechnique);
    }

    internal DamageSequence BeginDamageSequence(TechniqueDefinition? causeTechnique = null) => new(this, causeTechnique);

    private int DealDamageCore(
        string combatantId,
        int amount,
        string? sourceId,
        DamageOrigin? origin,
        object? accumulationGroup,
        bool runDirectDamageInterception,
        TechniqueDefinition? causeTechnique)
    {
        var target = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        var effectiveOrigin = ResolveDamageOrigin(origin);
        if (target.IsDefeated)
        {
            return 0;
        }

        var effectiveAmount = amount;
        if (runDirectDamageInterception && effectiveAmount > 0)
        {
            if (!TryInterceptDirectDamage(target, effectiveOrigin, causeTechnique, ref effectiveAmount))
            {
                return 0;
            }

            if (target.IsDefeated || effectiveAmount <= 0)
            {
                return 0;
            }
        }

        var applied = target.ApplyDamage(effectiveAmount);
        if (applied > 0)
        {
            Runtime.RecordDamageReceived(target.Id, effectiveOrigin, applied, accumulationGroup);
            EmitEvent(BattleEventKind.DamageApplied, target.Id, sourceId: sourceId, value: applied);
        }

        if (target.IsDefeated)
        {
            EmitEvent(BattleEventKind.CombatantDefeated, target.Id, sourceId: sourceId);
            FireOnFaint(target, effectiveOrigin, applied, causeTechnique);
        }

        return applied;
    }

    private DamageOrigin ResolveDamageOrigin(DamageOrigin? origin)
    {
        if (origin is null)
        {
            return DamageOrigin.None;
        }

        if (origin.AttackerId is null)
        {
            return origin;
        }

        var attacker = Runtime.State.GetCombatant(origin.AttackerId);
        return string.Equals(attacker.Id, origin.AttackerId, StringComparison.Ordinal)
            ? origin
            : new DamageOrigin(attacker.Id, origin.CategoryId, origin.SourceTags);
    }

    public int Heal(string combatantId, int amount, string? sourceId = null)
    {
        var target = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        if (target.IsDefeated)
        {
            return 0;
        }

        var applied = target.Heal(amount, Runtime.Ruleset.StatSchema.Health);
        if (applied > 0)
        {
            EmitEvent(BattleEventKind.HealingApplied, target.Id, sourceId: sourceId, value: applied);
        }

        return applied;
    }

    public bool Defeat(string combatantId, string? sourceId = null)
    {
        var target = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        if (target.IsDefeated)
        {
            return false;
        }

        var lethalDamage = Math.Max(0, target.CurrentHealth);
        target.Defeat();
        EmitEvent(BattleEventKind.CombatantDefeated, target.Id, sourceId: sourceId);
        FireOnFaint(target, ResolveDefeatOrigin(target), lethalDamage, activeContext?.SourceTechnique);
        return true;
    }

    internal void DefeatUnconditionally(string combatantId, string? sourceId = null)
    {
        var target = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        var wasDefeated = target.IsDefeated;
        var lethalDamage = Math.Max(0, target.CurrentHealth);
        target.Defeat();
        EmitEvent(BattleEventKind.CombatantDefeated, target.Id, sourceId: sourceId);
        if (!wasDefeated)
        {
            FireOnFaint(target, ResolveDefeatOrigin(target), lethalDamage, activeContext?.SourceTechnique);
        }
    }

    public bool ApplyToken(
        BattleTarget target,
        string tokenId,
        int stacks = 1,
        int? duration = null,
        string? sourceOwnerId = null,
        string? sourceId = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.TokenId is not null)
        {
            throw new ArgumentException("Cannot apply a token to a token target; target a combatant, side, or field.", nameof(target));
        }

        var normalizedTokenId = RulesetDefinition.RequireId(tokenId, nameof(tokenId));
        var normalizedSourceOwnerId = string.IsNullOrWhiteSpace(sourceOwnerId)
            ? null
            : Runtime.State.GetCombatant(sourceOwnerId.Trim()).Id;
        var definition = Runtime.Ruleset.FindToken(normalizedTokenId);
        if (definition is not null && !TokenScopeMatchesTarget(definition.Scope, target.Scope))
        {
            throw new InvalidOperationException(
                $"Token '{definition.Id}' has scope '{definition.Scope}' and cannot be applied to target scope '{target.Scope}'.");
        }

        var token = new StateToken(normalizedTokenId, stacks, duration, normalizedSourceOwnerId);
        switch (target.Scope)
        {
            case BattleTargetScope.Combatant:
                var combatant = Runtime.State.GetCombatant(target.TargetId!);
                var combatantTarget = TokenApplicationTarget.Combatant(combatant);
                if (IsBlockedByExclusiveTag(combatant.Tokens, definition, combatantTarget, normalizedTokenId, sourceId) ||
                    IsTokenApplicationBlocked(normalizedTokenId, definition, combatantTarget, normalizedSourceOwnerId, sourceId) ||
                    IsBlockedByExclusiveTag(combatant.Tokens, definition, combatantTarget, normalizedTokenId, sourceId))
                {
                    return false;
                }

                StateToken.AddOrStack(combatant.Tokens, token, definition?.MaxStacks);
                activeContext?.AppliedTokens.Add(new AppliedToken(combatant.Id, normalizedTokenId));
                EmitEvent(BattleEventKind.TokenApplied, combatant.Id, null, sourceId, normalizedTokenId);
                return true;

            case BattleTargetScope.Side:
                var side = Runtime.State.GetSide(target.TargetId!);
                var sideTarget = TokenApplicationTarget.Side(side);
                if (IsBlockedByExclusiveTag(side.Tokens, definition, sideTarget, normalizedTokenId, sourceId) ||
                    IsTokenApplicationBlocked(normalizedTokenId, definition, sideTarget, normalizedSourceOwnerId, sourceId) ||
                    IsBlockedByExclusiveTag(side.Tokens, definition, sideTarget, normalizedTokenId, sourceId))
                {
                    return false;
                }

                StateToken.AddOrStack(side.Tokens, token, definition?.MaxStacks);
                EmitEvent(BattleEventKind.TokenApplied, side.ActiveCombatantId, null, sourceId, normalizedTokenId);
                return true;

            case BattleTargetScope.Field:
                var fieldSubjectId = activeContext?.User.Id ?? normalizedSourceOwnerId;
                var fieldTarget = TokenApplicationTarget.Field(fieldSubjectId);
                if (IsBlockedByExclusiveTag(Runtime.State.FieldTokens, definition, fieldTarget, normalizedTokenId, sourceId) ||
                    IsTokenApplicationBlocked(normalizedTokenId, definition, fieldTarget, normalizedSourceOwnerId, sourceId) ||
                    IsBlockedByExclusiveTag(Runtime.State.FieldTokens, definition, fieldTarget, normalizedTokenId, sourceId))
                {
                    return false;
                }

                StateToken.AddOrStack(Runtime.State.FieldTokens, token, definition?.MaxStacks);
                EmitEvent(BattleEventKind.TokenApplied, fieldSubjectId, null, sourceId, normalizedTokenId);
                return true;

            default:
                throw new ArgumentOutOfRangeException(nameof(target), target.Scope, "Unsupported battle target scope.");
        }
    }

    public bool ClearToken(BattleTarget target, string tokenId, string? sourceId = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.TokenId is not null)
        {
            throw new ArgumentException("Cannot clear a token from a token target; target a combatant, side, or field.", nameof(target));
        }

        var normalizedTokenId = RulesetDefinition.RequireId(tokenId, nameof(tokenId));
        return target.Scope switch
        {
            BattleTargetScope.Combatant => ClearTokenFromCombatant(target.TargetId!, normalizedTokenId, sourceId),
            BattleTargetScope.Side => ClearTokenFromSide(target.TargetId!, normalizedTokenId, sourceId),
            BattleTargetScope.Field => ClearTokenFromList(
                Runtime.State.FieldTokens,
                normalizedTokenId,
                activeContext?.User.Id,
                sourceId),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target.Scope, "Unsupported battle target scope."),
        };
    }

    public int ClearTokensByTag(string combatantId, string tokenTag, string? sourceId = null)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        var normalizedTag = RulesetDefinition.RequireId(tokenTag, nameof(tokenTag));
        var cleared = 0;

        foreach (var token in combatant.Tokens.ToArray())
        {
            var definition = Runtime.Ruleset.FindToken(token.Id);
            if (definition?.Tags.Contains(normalizedTag, StringComparer.OrdinalIgnoreCase) != true)
            {
                continue;
            }

            combatant.Tokens.Remove(token);
            EmitEvent(BattleEventKind.TokenCleared, combatant.Id, sourceId: sourceId, detailId: token.Id);
            cleared++;
        }

        return cleared;
    }

    public int TransferTokens(string fromCombatantId, string toCombatantId, string tokenTag)
    {
        var source = Runtime.State.GetCombatant(RulesetDefinition.RequireId(fromCombatantId, nameof(fromCombatantId)));
        var destination = Runtime.State.GetCombatant(RulesetDefinition.RequireId(toCombatantId, nameof(toCombatantId)));
        var normalizedTag = RulesetDefinition.RequireId(tokenTag, nameof(tokenTag));
        if (string.Equals(source.Id, destination.Id, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var transferable = source.Tokens
            .Where(t => Runtime.Ruleset.FindToken(t.Id)?.Tags.Contains(normalizedTag, StringComparer.OrdinalIgnoreCase) == true)
            .ToArray();

        var transferred = 0;
        var destinationTarget = TokenApplicationTarget.Combatant(destination);
        foreach (var token in transferable)
        {
            var definition = Runtime.Ruleset.FindToken(token.Id);
            if (IsBlockedByExclusiveTag(destination.Tokens, definition, destinationTarget, token.Id, sourceId: "transfer"))
            {
                continue;
            }

            StateToken.AddOrStack(destination.Tokens, token.Clone(), definition?.MaxStacks);
            source.Tokens.Remove(token);
            transferred++;
        }

        return transferred;
    }

    public int ModifyStatStage(string combatantId, string statId, int delta, string? sourceId = null)
    {
        var target = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        var normalizedStatId = RulesetDefinition.RequireId(statId, nameof(statId));
        if (delta == 0)
        {
            return 0;
        }

        var effectiveDelta = delta;
        if (!TryInterceptStatStageChange(target, normalizedStatId, ref effectiveDelta) || effectiveDelta == 0)
        {
            return 0;
        }

        var before = target.GetStatStage(normalizedStatId);
        var after = target.ChangeStatStage(normalizedStatId, effectiveDelta);
        var actualDelta = after - before;
        if (actualDelta != 0)
        {
            activeContext?.StatStageChanges.Add(new StatStageChange(target.Id, normalizedStatId, actualDelta));
            EmitEvent(BattleEventKind.StatStageChanged, target.Id, sourceId: sourceId, detailId: normalizedStatId, value: actualDelta);
        }

        return actualDelta;
    }

    public void ResetStatStages(string combatantId)
    {
        var target = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        target.ResetStatStages();
    }

    public int TransferStatStages(string fromCombatantId, string toCombatantId)
    {
        var source = Runtime.State.GetCombatant(RulesetDefinition.RequireId(fromCombatantId, nameof(fromCombatantId)));
        var destination = Runtime.State.GetCombatant(RulesetDefinition.RequireId(toCombatantId, nameof(toCombatantId)));
        if (string.Equals(source.Id, destination.Id, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var count = source.StatStages.Count;
        destination.SetStatStages(source.StatStages);
        source.ResetStatStages();
        return count;
    }

    public int CopyStatStages(string fromCombatantId, string toCombatantId)
    {
        var source = Runtime.State.GetCombatant(RulesetDefinition.RequireId(fromCombatantId, nameof(fromCombatantId)));
        var destination = Runtime.State.GetCombatant(RulesetDefinition.RequireId(toCombatantId, nameof(toCombatantId)));
        if (string.Equals(source.Id, destination.Id, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var count = source.StatStages.Count;
        destination.SetStatStages(source.StatStages);
        return count;
    }

    public int StealPositiveStatStages(string fromCombatantId, string toCombatantId, string? sourceId = null)
    {
        var source = Runtime.State.GetCombatant(RulesetDefinition.RequireId(fromCombatantId, nameof(fromCombatantId)));
        var destination = Runtime.State.GetCombatant(RulesetDefinition.RequireId(toCombatantId, nameof(toCombatantId)));
        if (string.Equals(source.Id, destination.Id, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var positiveStages = source.StatStages
            .Where(pair => pair.Value > 0)
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .ToArray();

        if (positiveStages.Length == 0)
        {
            return 0;
        }

        source.ClearPositiveStatStages();
        foreach (var (statId, stage) in positiveStages)
        {
            ModifyStatStage(destination.Id, statId, stage, sourceId);
        }

        return positiveStages.Length;
    }

    public bool ForceSwitch(
        string combatantId,
        ForceSwitchReplacementPolicy replacementPolicy = ForceSwitchReplacementPolicy.FirstLiving,
        string? sourceId = null)
    {
        var outgoing = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        if (outgoing.IsDefeated || !Runtime.State.IsActiveCombatant(outgoing.Id))
        {
            return false;
        }

        var incoming = SelectForceSwitchReserve(outgoing, replacementPolicy);
        if (incoming is null)
        {
            return false;
        }

        var forcedAction = activeContext is not null
            ? activeContext.Action with
            {
                Choice = TurnChoice.Switch(outgoing.Id, incoming.Id),
                UserId = outgoing.Id,
                IsContinuationRelease = false,
                ResourceFallbackSourceId = null,
            }
            : new PlannedAction(
                TurnChoice.Switch(outgoing.Id, incoming.Id),
                outgoing.Id,
                Technique: null,
                Sequence: 0,
                Priority: 0,
                ActionStat: 0,
                IsContinuationRelease: false);

        ExecuteSwitch(
            forcedAction,
            outgoing,
            incoming,
            string.IsNullOrWhiteSpace(sourceId) ? "force-switch" : sourceId,
            fireSwitchInEffects: true);
        return true;
    }

    public void SetTraitSlot(string combatantId, string slotId, string traitId)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        var normalizedSlotId = RulesetDefinition.RequireId(slotId, nameof(slotId));
        var normalizedTraitId = RulesetDefinition.RequireId(traitId, nameof(traitId));
        if (Runtime.Ruleset.FindTrait(normalizedTraitId) is { } trait &&
            !string.Equals(trait.SlotId, normalizedSlotId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Trait '{trait.Id}' belongs to slot '{trait.SlotId}' and cannot be assigned to slot '{normalizedSlotId}'.");
        }

        combatant.SetTraitSlot(normalizedSlotId, normalizedTraitId);
    }

    public string? ClearTraitSlot(string combatantId, string slotId)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        return combatant.ClearTraitSlot(RulesetDefinition.RequireId(slotId, nameof(slotId)));
    }

    public bool SwapTraitSlot(string firstCombatantId, string secondCombatantId, string slotId)
    {
        var first = Runtime.State.GetCombatant(RulesetDefinition.RequireId(firstCombatantId, nameof(firstCombatantId)));
        var second = Runtime.State.GetCombatant(RulesetDefinition.RequireId(secondCombatantId, nameof(secondCombatantId)));
        var normalizedSlotId = RulesetDefinition.RequireId(slotId, nameof(slotId));
        if (string.Equals(first.Id, second.Id, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var firstTrait = first.TraitsBySlot.TryGetValue(normalizedSlotId, out var t1) ? t1 : null;
        var secondTrait = second.TraitsBySlot.TryGetValue(normalizedSlotId, out var t2) ? t2 : null;
        if (firstTrait is null && secondTrait is null)
        {
            return false;
        }

        if (secondTrait is not null)
        {
            SetTraitSlot(first.Id, normalizedSlotId, secondTrait);
        }
        else
        {
            first.ClearTraitSlot(normalizedSlotId);
        }

        if (firstTrait is not null)
        {
            SetTraitSlot(second.Id, normalizedSlotId, firstTrait);
        }
        else
        {
            second.ClearTraitSlot(normalizedSlotId);
        }

        return true;
    }

    public bool CopyForm(string fromCombatantId, string toCombatantId, string? sourceId = null)
    {
        var model = Runtime.State.GetCombatant(RulesetDefinition.RequireId(fromCombatantId, nameof(fromCombatantId)));
        var copier = Runtime.State.GetCombatant(RulesetDefinition.RequireId(toCombatantId, nameof(toCombatantId)));
        if (ReferenceEquals(model, copier) || model.IsDefeated || copier.IsDefeated)
        {
            return false;
        }

        copier.CopyFormFrom(model, Runtime.Ruleset.StatSchema.Health);
        EmitEvent(BattleEventKind.FormCopied, copier.Id, model.Id, sourceId, model.ArchetypeId);
        return true;
    }

    public void SetAffinities(string combatantId, IReadOnlyList<string> affinityIds)
    {
        ArgumentNullException.ThrowIfNull(affinityIds);
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        combatant.SetAffinities(affinityIds);
    }

    public bool AddAffinity(string combatantId, string affinityId)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        return combatant.AddAffinity(affinityId);
    }

    public bool ClearAffinity(string combatantId, string affinityId)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        return combatant.ClearAffinity(affinityId);
    }

    public int ModifyResource(string combatantId, string techniqueId, int delta)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        var normalizedTechniqueId = RulesetDefinition.RequireId(techniqueId, nameof(techniqueId));
        if (!combatant.TechniqueResources.ContainsKey(normalizedTechniqueId) &&
            !combatant.TechniqueIds.Contains(normalizedTechniqueId, StringComparer.OrdinalIgnoreCase))
        {
            return 0;
        }

        int? baseResource = Runtime.Ruleset.TryGetTechnique(normalizedTechniqueId, out var technique)
            ? technique.BaseResource
            : null;
        return combatant.ModifyTechniqueResource(normalizedTechniqueId, delta, baseResource);
    }

    public void SetTechniqueLock(string combatantId, string lockId, string techniqueId)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        combatant.SetTechniqueLock(lockId, techniqueId);
    }

    public void ClearTechniqueLock(string combatantId, string lockId)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        combatant.ClearTechniqueLock(lockId);
    }

    public void SetPendingTechnique(string combatantId, string? techniqueId)
    {
        var combatant = Runtime.State.GetCombatant(RulesetDefinition.RequireId(combatantId, nameof(combatantId)));
        combatant.SetPendingTechnique(techniqueId);
    }

    public bool SetProperty(BattleTarget target, string key, PropertyValue value)
    {
        ArgumentNullException.ThrowIfNull(target);
        var normalizedKey = RulesetDefinition.RequireId(key, nameof(key));

        if (target.TokenId is not null)
        {
            var token = ResolveTargetToken(target);
            if (token is null)
            {
                return false;
            }

            token.SetProperty(normalizedKey, value);
            return true;
        }

        switch (target.Scope)
        {
            case BattleTargetScope.Combatant:
                Runtime.State.GetCombatant(target.TargetId!).SetProperty(normalizedKey, value);
                return true;
            case BattleTargetScope.Side:
                Runtime.State.GetSide(target.TargetId!).SetProperty(normalizedKey, value);
                return true;
            case BattleTargetScope.Field:
                Runtime.State.SetProperty(normalizedKey, value);
                return true;
            default:
                throw new ArgumentOutOfRangeException(nameof(target), target.Scope, "Unsupported battle target scope.");
        }
    }

    public bool ClearProperty(BattleTarget target, string key)
    {
        ArgumentNullException.ThrowIfNull(target);
        var normalizedKey = RulesetDefinition.RequireId(key, nameof(key));

        if (target.TokenId is not null)
        {
            var token = ResolveTargetToken(target);
            return token is not null && token.ClearProperty(normalizedKey);
        }

        return target.Scope switch
        {
            BattleTargetScope.Combatant => Runtime.State.GetCombatant(target.TargetId!).ClearProperty(normalizedKey),
            BattleTargetScope.Side => Runtime.State.GetSide(target.TargetId!).ClearProperty(normalizedKey),
            BattleTargetScope.Field => Runtime.State.ClearProperty(normalizedKey),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target.Scope, "Unsupported battle target scope."),
        };
    }

    public int RollRandom(int exclusiveMax)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(exclusiveMax, 0);
        return Runtime.Random.Next(exclusiveMax);
    }

    public void EmitEvent(
        BattleEventKind kind,
        string? subjectId,
        string? targetId = null,
        string? sourceId = null,
        string? detailId = null,
        int? value = null)
    {
        Runtime.AddMessage(kind, subjectId, targetId, sourceId, detailId, value);
    }

    public void RecordCalculation(CalculationTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        Runtime.AddCalculation(trace);
    }

    internal bool TrySpendTechniqueResource(string combatantId, TechniqueDefinition technique)
    {
        var combatant = Runtime.State.GetCombatant(combatantId);
        return combatant.TrySpendTechniqueResource(technique);
    }

    internal bool TrySpendTechniqueResource(string combatantId, TechniqueDefinition technique, int effectiveCost)
    {
        var combatant = Runtime.State.GetCombatant(combatantId);
        return combatant.TrySpendTechniqueResource(technique, effectiveCost);
    }

    internal void SetLastTechnique(string combatantId, string? techniqueId)
    {
        Runtime.State.GetCombatant(combatantId).SetLastTechnique(techniqueId);
    }

    internal void ExecuteSwitch(
        PlannedAction action,
        bool fireSwitchInEffects,
        List<PendingSwitchOutCleanup>? deferredCleanups = null)
    {
        var user = Runtime.State.GetCombatant(action.UserId);
        var incomingId = action.Choice.IncomingCombatantId ?? throw new InvalidOperationException("Switch choice is missing an incoming combatant.");
        var incoming = Runtime.State.GetCombatant(incomingId);
        ExecuteSwitch(action, user, incoming, "switch", fireSwitchInEffects, deferredCleanups);
    }

    internal void ExecuteSwitch(
        PlannedAction action,
        CombatantState outgoing,
        CombatantState incoming,
        string sourceId,
        bool fireSwitchInEffects,
        List<PendingSwitchOutCleanup>? deferredCleanups = null)
    {
        if (!Runtime.State.IsActiveCombatant(outgoing.Id))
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

        SetPendingTechnique(outgoing.Id, null);
        var switchOutContext = new RuleExecutionContext(this, action, outgoing, incoming, incoming, null, outgoing.SideId, null);
        applyPhaseEffects(EffectPhase.SwitchOut, switchOutContext, false, CombatantEffectScope.EligibleWithOptIns);

        if (deferredCleanups is not null)
        {
            deferredCleanups.Add(new PendingSwitchOutCleanup(outgoing, sourceId));
        }
        else
        {
            ApplySwitchOutCleanup(outgoing, sourceId);
        }

        Runtime.State.SetActiveCombatant(outgoing.SideId, incoming.Id);
        EmitEvent(BattleEventKind.CombatantSwitched, outgoing.Id, incoming.Id, sourceId);

        if (fireSwitchInEffects)
        {
            var switchInContext = new RuleExecutionContext(this, action, outgoing, incoming, incoming, null, outgoing.SideId, null);
            applyPhaseEffects(EffectPhase.SwitchIn, switchInContext, false, CombatantEffectScope.EligibleWithOptIns);
        }
    }

    internal void ExecuteReplacementSwitch(
        PlannedAction action,
        CombatantState outgoing,
        CombatantState incoming,
        string sourceId)
    {
        SetPendingTechnique(outgoing.Id, null);
        ApplySwitchOutCleanup(outgoing, sourceId);

        Runtime.State.SetActiveCombatant(outgoing.SideId, incoming.Id);
        EmitEvent(BattleEventKind.CombatantSwitched, outgoing.Id, incoming.Id, sourceId);

        var context = new RuleExecutionContext(this, action, outgoing, incoming, incoming, null, outgoing.SideId, null);
        applyPhaseEffects(EffectPhase.SwitchIn, context, false, CombatantEffectScope.EligibleWithOptIns);
    }

    internal void ApplySwitchOutCleanup(CombatantState outgoing, string sourceId)
    {
        var policy = Runtime.Ruleset.SwitchOutCleanup;
        if (policy.ResetStatStages)
        {
            ResetStatStages(outgoing.Id);
        }

        if (!policy.ClearMarkedTokens)
        {
            return;
        }

        foreach (var token in outgoing.Tokens.ToArray())
        {
            var definition = Runtime.Ruleset.FindToken(token.Id);
            if (definition is not { Scope: TokenScope.Combatant, ClearOnSwitchOut: true })
            {
                continue;
            }

            ClearToken(BattleTarget.Combatant(outgoing.Id), token.Id, sourceId);
        }
    }

    private bool ClearTokenFromCombatant(string combatantId, string tokenId, string? sourceId)
    {
        var combatant = Runtime.State.GetCombatant(combatantId);
        return ClearTokenFromList(combatant.Tokens, tokenId, combatant.Id, sourceId);
    }

    private bool ClearTokenFromSide(string sideId, string tokenId, string? sourceId)
    {
        var side = Runtime.State.GetSide(sideId);
        return ClearTokenFromList(side.Tokens, tokenId, side.ActiveCombatantId, sourceId);
    }

    private bool ClearTokenFromList(List<StateToken> tokens, string tokenId, string? subjectId, string? sourceId)
    {
        var token = tokens.FirstOrDefault(x => string.Equals(x.Id, tokenId, StringComparison.OrdinalIgnoreCase));
        if (token is null)
        {
            return false;
        }

        tokens.Remove(token);
        EmitEvent(BattleEventKind.TokenCleared, subjectId, sourceId: sourceId, detailId: tokenId);
        return true;
    }

    private StateToken? ResolveTargetToken(BattleTarget target)
    {
        return target.Scope switch
        {
            BattleTargetScope.Combatant => Runtime.State.GetCombatant(target.TargetId!).GetToken(target.TokenId!),
            BattleTargetScope.Side => Runtime.State.GetSide(target.TargetId!).Tokens
                .FirstOrDefault(t => string.Equals(t.Id, target.TokenId, StringComparison.OrdinalIgnoreCase)),
            BattleTargetScope.Field => Runtime.State.FieldTokens
                .FirstOrDefault(t => string.Equals(t.Id, target.TokenId, StringComparison.OrdinalIgnoreCase)),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target.Scope, "Unsupported battle target scope."),
        };
    }

    private CombatantState? SelectForceSwitchReserve(
        CombatantState outgoing,
        ForceSwitchReplacementPolicy replacementPolicy)
    {
        var reserves = Runtime.State.Combatants
            .Where(combatant =>
                string.Equals(combatant.SideId, outgoing.SideId, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(combatant.Id, outgoing.Id, StringComparison.OrdinalIgnoreCase) &&
                !combatant.IsDefeated &&
                !Runtime.State.IsActiveCombatant(combatant.Id))
            .ToArray();

        return replacementPolicy switch
        {
            ForceSwitchReplacementPolicy.FirstLiving => reserves.FirstOrDefault(),
            ForceSwitchReplacementPolicy.RandomLiving => reserves.Length == 0 ? null : reserves[RollRandom(reserves.Length)],
            _ => reserves.FirstOrDefault(),
        };
    }

    private bool TryInterceptDirectDamage(
        CombatantState target,
        DamageOrigin origin,
        TechniqueDefinition? causeTechnique,
        ref int amount)
    {
        if (!TryEnterInterceptionScope(out var scope))
        {
            return true;
        }

        using (scope)
        {
            var causer = (origin.AttackerId is not null ? ResolveOptionalCombatant(origin.AttackerId) : null)
                         ?? ResolveMutationCauser(target);
            var action = new PlannedAction(
                new TurnChoice(TurnChoiceKind.UseTechnique, causer.Id, causeTechnique?.Id, target.Id),
                causer.Id,
                causeTechnique,
                Sequence: 0,
                Priority: 0,
                ActionStat: 0,
                IsContinuationRelease: false);

            var proposalContext = new RuleExecutionContext(
                this,
                action,
                causer,
                Target: target,
                Incoming: null,
                SourceOwnerId: null,
                SourceSideId: null,
                SourceToken: null)
            {
                DamageValue = amount,
                DamageOrigin = origin,
                CurrentPhase = EffectPhase.BeforeDirectDamage,
            };
            InheritActionOverrides(proposalContext, causeTechnique);

            applyPhaseEffects(EffectPhase.BeforeDirectDamage, proposalContext, false, CombatantEffectScope.EligibleWithOptIns);
            if (proposalContext.ProposalCancelled)
            {
                return false;
            }

            amount = Math.Max(0, BattleEngine.FloorToInt32(proposalContext.DamageValue));
            return amount > 0;
        }
    }

    private bool TryInterceptStatStageChange(
        CombatantState target,
        string statId,
        ref int delta)
    {
        if (!TryEnterInterceptionScope(out var scope))
        {
            return true;
        }

        using (scope)
        {
            var causer = ResolveMutationCauser(target);
            var causeTechnique = activeContext?.SourceTechnique;
            var action = new PlannedAction(
                new TurnChoice(TurnChoiceKind.UseTechnique, causer.Id, causeTechnique?.Id, target.Id),
                causer.Id,
                causeTechnique,
                Sequence: 0,
                Priority: 0,
                ActionStat: 0,
                IsContinuationRelease: false);

            var proposalContext = new RuleExecutionContext(
                this,
                action,
                causer,
                Target: target,
                Incoming: null,
                SourceOwnerId: null,
                SourceSideId: null,
                SourceToken: null)
            {
                ProposedStatId = statId,
                ProposedStatStageDelta = delta,
                CurrentPhase = EffectPhase.BeforeStatStageChange,
            };
            InheritActionOverrides(proposalContext, causeTechnique);

            applyPhaseEffects(EffectPhase.BeforeStatStageChange, proposalContext, false, CombatantEffectScope.EligibleWithOptIns);
            if (proposalContext.ProposalCancelled)
            {
                return false;
            }

            delta = proposalContext.ProposedStatStageDelta;
            return delta != 0;
        }
    }

    private void FireOnFaint(
        CombatantState fainted,
        DamageOrigin origin,
        int lethalDamage,
        TechniqueDefinition? causeTechnique)
    {
        if (!TryEnterInterceptionScope(out var scope))
        {
            return;
        }

        using (scope)
        {
            var attacker = origin.AttackerId is not null
                ? ResolveOptionalCombatant(origin.AttackerId) ?? fainted
                : fainted;

            var action = new PlannedAction(
                new TurnChoice(TurnChoiceKind.UseTechnique, attacker.Id, causeTechnique?.Id, fainted.Id),
                attacker.Id,
                causeTechnique,
                Sequence: 0,
                Priority: 0,
                ActionStat: 0,
                IsContinuationRelease: false);

            var faintContext = new RuleExecutionContext(
                this,
                action,
                attacker,
                Target: fainted,
                Incoming: null,
                SourceOwnerId: null,
                SourceSideId: null,
                SourceToken: null)
            {
                DamageOrigin = origin,
                DamageValue = lethalDamage,
                DamageDealt = lethalDamage,
                CurrentPhase = EffectPhase.OnFaint,
            };
            InheritActionOverrides(faintContext, causeTechnique);

            applyPhaseEffects(EffectPhase.OnFaint, faintContext, false, CombatantEffectScope.EligibleWithOptIns);
        }
    }

    private DamageOrigin ResolveDefeatOrigin(CombatantState target)
    {
        if (activeContext is null)
        {
            return DamageOrigin.None;
        }

        if (activeContext.SourceTechnique is not null)
        {
            return new DamageOrigin(activeContext.User.Id);
        }

        var attackerId = activeContext.SourceToken is not null
            ? ResolveOptionalCombatant(activeContext.SourceToken.SourceOwnerId)?.Id ??
              ResolveOptionalCombatant(activeContext.SourceOwnerId)?.Id
            : ResolveOptionalCombatant(activeContext.SourceOwnerId)?.Id;
        return new DamageOrigin(attackerId ?? target.Id);
    }

    private CombatantState ResolveMutationCauser(CombatantState fallbackTarget)
    {
        if (activeContext is null)
        {
            return fallbackTarget;
        }

        if (activeContext.SourceTechnique is not null)
        {
            return activeContext.User;
        }

        if (activeContext.SourceToken?.SourceOwnerId is not null &&
            ResolveOptionalCombatant(activeContext.SourceToken.SourceOwnerId) is { } tokenSource)
        {
            return tokenSource;
        }

        if (activeContext.SourceOwnerId is not null &&
            ResolveOptionalCombatant(activeContext.SourceOwnerId) is { } sourceOwner)
        {
            return sourceOwner;
        }

        return activeContext.User;
    }

    private CombatantState? ResolveOptionalCombatant(string? combatantId)
    {
        if (string.IsNullOrWhiteSpace(combatantId))
        {
            return null;
        }

        var trimmed = combatantId.Trim();
        return Runtime.State.Combatants.FirstOrDefault(c => string.Equals(c.Id, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsBlockedByExclusiveTag(
        IReadOnlyList<StateToken> existingTokens,
        TokenDefinition? incomingDefinition,
        TokenApplicationTarget target,
        string normalizedTokenId,
        string? sourceId)
    {
        if (incomingDefinition is null)
        {
            return false;
        }

        var incomingExclusiveTag = string.IsNullOrWhiteSpace(incomingDefinition.ExclusiveTag)
            ? null
            : incomingDefinition.ExclusiveTag.Trim();

        foreach (var existing in existingTokens)
        {
            var existingDef = Runtime.Ruleset.FindToken(existing.Id);
            if (existingDef is null)
            {
                continue;
            }

            var existingExclusiveTag = string.IsNullOrWhiteSpace(existingDef.ExclusiveTag)
                ? null
                : existingDef.ExclusiveTag.Trim();

            var incomingConflictsWithExisting = incomingExclusiveTag is not null &&
                (existingDef.Tags.Contains(incomingExclusiveTag, StringComparer.OrdinalIgnoreCase) ||
                 (existingExclusiveTag is not null &&
                  string.Equals(existingExclusiveTag, incomingExclusiveTag, StringComparison.OrdinalIgnoreCase)));

            var existingConflictsWithIncoming = existingExclusiveTag is not null &&
                incomingDefinition.Tags.Contains(existingExclusiveTag, StringComparer.OrdinalIgnoreCase);

            if (incomingConflictsWithExisting || existingConflictsWithIncoming)
            {
                EmitEvent(
                    BattleEventKind.TokenApplicationBlocked,
                    target.SubjectId,
                    sourceId: sourceId,
                    detailId: normalizedTokenId);
                return true;
            }
        }

        return false;
    }

    private bool IsTokenApplicationBlocked(
        string tokenId,
        TokenDefinition? token,
        TokenApplicationTarget target,
        string? sourceOwnerId,
        string? sourceId)
    {
        var blockerContext = ResolveBlockerContext(target, sourceOwnerId);
        if (blockerContext is null)
        {
            return false;
        }

        var recipient = ResolveTokenApplicationRecipient(blockerContext, target);

        // Evaluate pure, deterministic legacy BlockTokenApplication blockers first so
        // stateful BeforeTokenApply interceptors (e.g. consumable wards) are not wasted
        // when a legacy blocker already rejects the token.
        if (token is not null && token.Tags.Count > 0)
        {
            foreach (var (blocker, blockerOwnerId, blockerSideId, blockerToken, blockerTraitId, blockerSlotId, _) in
                     CollectLegacyTokenApplicationBlockers(target))
            {
                if (string.IsNullOrWhiteSpace(blocker.TokenTag) ||
                    token.Tags.Contains(blocker.TokenTag, StringComparer.OrdinalIgnoreCase) != true)
                {
                    continue;
                }

                var enriched = blockerContext with
                {
                    Target = recipient,
                    SourceOwnerId = blockerOwnerId,
                    SourceSideId = blockerSideId,
                    SourceToken = blockerToken,
                    SourceTraitId = blockerTraitId,
                    SourceSlotId = blockerSlotId,
                    SourceTechnique = null,
                };

                if (blocker.Guard is not null && !GuardEvaluator.Evaluate(blocker.Guard, enriched))
                {
                    continue;
                }

                if (!BlockTargetMatches(blocker.Target, enriched, target))
                {
                    continue;
                }

                EmitEvent(
                    BattleEventKind.TokenApplicationBlocked,
                    target.SubjectId,
                    sourceId: sourceId,
                    detailId: tokenId);
                return true;
            }
        }

        if (TryEnterInterceptionScope(out var scope))
        {
            using (scope)
            {
                var proposalTarget = target.IsField ? null : recipient;
                var causer = activeContext is not null
                    ? ResolveMutationCauser(proposalTarget ?? blockerContext.User)
                    : (sourceOwnerId is not null ? ResolveOptionalCombatant(sourceOwnerId) : null) ?? blockerContext.User;
                var causeTechnique = activeContext?.SourceTechnique;
                var proposalAction = new PlannedAction(
                    new TurnChoice(TurnChoiceKind.UseTechnique, causer.Id, causeTechnique?.Id, proposalTarget?.Id),
                    causer.Id,
                    causeTechnique,
                    Sequence: 0,
                    Priority: 0,
                    ActionStat: 0,
                    IsContinuationRelease: false);

                var proposalContext = new RuleExecutionContext(
                    this,
                    proposalAction,
                    causer,
                    Target: proposalTarget,
                    Incoming: null,
                    SourceOwnerId: null,
                    SourceSideId: null,
                    SourceToken: null)
                {
                    EventTokenId = tokenId,
                    EventTokenDefinition = token,
                    ProposedTokenTarget = target,
                    ProposedTokenSourceOwnerId = sourceOwnerId,
                    CurrentPhase = EffectPhase.BeforeTokenApply,
                };
                InheritActionOverrides(proposalContext, causeTechnique);

                applyPhaseEffects(EffectPhase.BeforeTokenApply, proposalContext, false, CombatantEffectScope.EligibleWithOptIns);
                if (proposalContext.ProposalCancelled)
                {
                    EmitEvent(
                        BattleEventKind.TokenApplicationBlocked,
                        target.SubjectId,
                        sourceId: sourceId,
                        detailId: tokenId);
                    return true;
                }
            }
        }

        return false;
    }

    private RuleExecutionContext? ResolveBlockerContext(TokenApplicationTarget target, string? sourceOwnerId)
    {
        if (activeContext is not null)
        {
            return activeContext;
        }

        var user = sourceOwnerId is not null
            ? Runtime.State.GetCombatant(sourceOwnerId)
            : target.CombatantId is not null
                ? Runtime.State.GetCombatant(target.CombatantId)
                : target.SideId is not null
                    ? Runtime.State.GetActiveCombatant(target.SideId)
                    : Runtime.State.Sides.FirstOrDefault() is { } firstSide
                        ? Runtime.State.GetActiveCombatant(firstSide.Id)
                        : Runtime.State.Combatants.FirstOrDefault();

        if (user is null)
        {
            return null;
        }

        var action = new PlannedAction(
            new TurnChoice(TurnChoiceKind.UseTechnique, user.Id),
            user.Id,
            Technique: null,
            Sequence: 0,
            Priority: 0,
            ActionStat: 0,
            IsContinuationRelease: false);

        return new RuleExecutionContext(
            this,
            action,
            user,
            Target: null,
            Incoming: null,
            SourceOwnerId: sourceOwnerId,
            SourceSideId: null,
            SourceToken: null);
    }

    private CombatantState? ResolveTokenApplicationRecipient(
        RuleExecutionContext context,
        TokenApplicationTarget target)
    {
        if (target.CombatantId is not null)
        {
            return Runtime.State.GetCombatant(target.CombatantId);
        }

        if (target.SideId is not null)
        {
            return Runtime.State.GetActiveCombatant(target.SideId);
        }

        return context.Target;
    }

    private IReadOnlyList<ResolvedEffectAtom> CollectLegacyTokenApplicationBlockers(TokenApplicationTarget target)
    {
        var blockers = new List<ResolvedEffectAtom>();

        if (target.CombatantId is not null)
        {
            var combatant = Runtime.State.GetCombatant(target.CombatantId);
            AddCombatantBlockers(blockers, combatant);
        }

        if (target.SideId is not null)
        {
            var side = Runtime.State.GetSide(target.SideId);
            AddSideBlockers(blockers, side);
        }

        AddFieldBlockers(blockers, Runtime.State.FieldTokens);
        return blockers;
    }

    private void InheritActionOverrides(RuleExecutionContext child, TechniqueDefinition? causeTechnique)
    {
        if (activeContext is null)
        {
            return;
        }

        if (activeContext.SuppressedTraits.Count > 0)
        {
            child.SuppressedTraits = [.. activeContext.SuppressedTraits];
        }

        if (activeContext.BypassedTokenRules.Count > 0)
        {
            var isDifferentCombatantTarget =
                child.Target is not null &&
                activeContext.Target is not null &&
                !string.Equals(child.Target.Id, activeContext.Target.Id, StringComparison.OrdinalIgnoreCase);
            if (!isDifferentCombatantTarget)
            {
                child.BypassedTokenRules = activeContext.BypassedTokenRules.Select(r => r.Clone()).ToList();
            }
        }

        if (causeTechnique is not null &&
            activeContext.Action.Technique is not null &&
            ReferenceEquals(causeTechnique, activeContext.Action.Technique))
        {
            child.TechniqueAffinityOverride = activeContext.TechniqueAffinityOverride;
            child.EffectiveBasePower = activeContext.EffectiveBasePower;
        }
    }

    private void AddCombatantBlockers(List<ResolvedEffectAtom> blockers, CombatantState combatant)
    {
        foreach (var traitId in combatant.TraitsBySlot.Values)
        {
            var trait = Runtime.Ruleset.FindTrait(traitId);
            if (trait is null || activeContext?.IsTraitSuppressed(combatant.Id, trait.Id, trait.SlotId, Runtime.Ruleset) == true)
            {
                continue;
            }

            blockers.AddRange(trait.Effects
                .Where(effect =>
                    effect.Kind == AtomKind.BlockTokenApplication &&
                    effect.Phase != EffectPhase.BeforeTokenApply &&
                    CombatantEligibility.CanTriggerRecipientInterception(combatant, effect))
                .Select(effect => new ResolvedEffectAtom(effect, combatant.Id, combatant.SideId, null, trait.Id, trait.SlotId)));
        }

        foreach (var token in combatant.Tokens)
        {
            var definition = Runtime.Ruleset.FindToken(token.Id);
            if (definition is null || activeContext?.IsTokenBypassed(definition, combatant.Id, combatant.SideId) == true)
            {
                continue;
            }

            blockers.AddRange(definition.Effects
                .Where(effect =>
                    effect.Kind == AtomKind.BlockTokenApplication &&
                    effect.Phase != EffectPhase.BeforeTokenApply &&
                    CombatantEligibility.CanTriggerRecipientInterception(combatant, effect))
                .Select(effect => new ResolvedEffectAtom(effect, combatant.Id, combatant.SideId, token, null, null)));
        }
    }

    private void AddSideBlockers(List<ResolvedEffectAtom> blockers, BattleSideState side)
    {
        foreach (var token in side.Tokens)
        {
            var definition = Runtime.Ruleset.FindToken(token.Id);
            if (definition is null || activeContext?.IsTokenBypassed(definition, sourceOwnerId: null, sourceSideId: side.Id) == true)
            {
                continue;
            }

            blockers.AddRange(definition.Effects
                .Where(effect =>
                    effect.Kind == AtomKind.BlockTokenApplication &&
                    effect.Phase != EffectPhase.BeforeTokenApply)
                .Select(effect => new ResolvedEffectAtom(effect, null, side.Id, token, null, null)));
        }
    }

    private void AddFieldBlockers(List<ResolvedEffectAtom> blockers, IEnumerable<StateToken> fieldTokens)
    {
        foreach (var token in fieldTokens)
        {
            var definition = Runtime.Ruleset.FindToken(token.Id);
            if (definition is null || activeContext?.IsTokenBypassed(definition, sourceOwnerId: null, sourceSideId: null) == true)
            {
                continue;
            }

            blockers.AddRange(definition.Effects
                .Where(effect =>
                    effect.Kind == AtomKind.BlockTokenApplication &&
                    effect.Phase != EffectPhase.BeforeTokenApply)
                .Select(effect => new ResolvedEffectAtom(effect, null, null, token, null, null)));
        }
    }

    internal static bool BlockTargetMatches(
        ActorSelector selector,
        RuleExecutionContext context,
        TokenApplicationTarget target)
    {
        return selector switch
        {
            ActorSelector.Field => target.IsField,
            ActorSelector.UserSide or ActorSelector.TargetSide => target.SideId is not null &&
                string.Equals(ActorSelectorResolver.ResolveSideOrUserSide(selector, context).Id, target.SideId, StringComparison.OrdinalIgnoreCase),
            _ => ActorSelectorResolver.ResolveActor(selector, context) is { } actor &&
                (target.CombatantId is not null
                    ? string.Equals(actor.Id, target.CombatantId, StringComparison.OrdinalIgnoreCase)
                    : target.SideId is not null &&
                      string.Equals(actor.SideId, target.SideId, StringComparison.OrdinalIgnoreCase)),
        };
    }

    private static bool TokenScopeMatchesTarget(TokenScope tokenScope, BattleTargetScope targetScope)
    {
        return tokenScope switch
        {
            TokenScope.Combatant => targetScope == BattleTargetScope.Combatant,
            TokenScope.Side => targetScope == BattleTargetScope.Side,
            TokenScope.Field or TokenScope.Battle => targetScope == BattleTargetScope.Field,
            _ => false,
        };
    }

    internal sealed class DamageSequence
    {
        private readonly BattleOperations operations;
        private readonly TechniqueDefinition? causeTechnique;

        public DamageSequence(BattleOperations operations, TechniqueDefinition? causeTechnique)
        {
            this.operations = operations;
            this.causeTechnique = causeTechnique;
        }

        public int DealDamage(string combatantId, int amount, string? sourceId = null, DamageOrigin? origin = null)
        {
            return operations.DealDamageCore(
                combatantId,
                amount,
                sourceId,
                origin,
                accumulationGroup: this,
                runDirectDamageInterception: false,
                causeTechnique: causeTechnique);
        }
    }

    internal readonly struct InterceptionScope : IDisposable
    {
        private readonly BattleOperations? operations;

        public InterceptionScope(BattleOperations operations)
        {
            this.operations = operations;
        }

        public void Dispose()
        {
            if (operations is not null)
            {
                operations.interceptionDepth--;
            }
        }
    }

    internal readonly struct ContextScope : IDisposable
    {
        private readonly BattleOperations operations;
        private readonly RuleExecutionContext? previous;

        public ContextScope(BattleOperations operations, RuleExecutionContext? previous)
        {
            this.operations = operations;
            this.previous = previous;
        }

        public void Dispose()
        {
            operations.activeContext = previous;
        }
    }
}

internal sealed record TokenApplicationTarget(string? CombatantId, string? SideId, bool IsField, string? SubjectId)
{
    public static TokenApplicationTarget Combatant(CombatantState combatant) =>
        new(combatant.Id, combatant.SideId, IsField: false, combatant.Id);

    public static TokenApplicationTarget Side(BattleSideState side) =>
        new(CombatantId: null, side.Id, IsField: false, side.ActiveCombatantId);

    public static TokenApplicationTarget Field(string? subjectId) =>
        new(CombatantId: null, SideId: null, IsField: true, subjectId);
}

internal sealed record PendingSwitchOutCleanup(CombatantState Outgoing, string SourceId);
