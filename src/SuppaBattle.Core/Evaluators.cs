namespace SuppaBattle.Core;

internal static class GuardEvaluator
{
    public static bool Evaluate(GuardExpression guard, RuleExecutionContext context)
    {
        return guard.Kind switch
        {
            GuardKind.Always => true,
            GuardKind.All => guard.Children.All(child => Evaluate(child, context)),
            GuardKind.Any => guard.Children.Any(child => Evaluate(child, context)),
            GuardKind.Not => guard.Children.Count == 0 || !Evaluate(guard.Children[0], context),
            GuardKind.SourceOwnerIsTarget => context.Target is not null &&
                                             string.Equals(context.SourceOwnerId, context.Target.Id, StringComparison.OrdinalIgnoreCase),
            GuardKind.SourceOwnerIsUser => string.Equals(context.SourceOwnerId, context.User.Id, StringComparison.OrdinalIgnoreCase),
            GuardKind.SourceSideIsTargetSide => context.Target is not null &&
                                                string.Equals(context.SourceSideId, context.Target.SideId, StringComparison.OrdinalIgnoreCase),
            GuardKind.TechniqueHasTag => context.Action.Technique?.Tags.Contains(guard.Tag ?? string.Empty, StringComparer.OrdinalIgnoreCase) == true,
            GuardKind.TechniqueCategoryIs => context.Action.Technique is { } technique &&
                                             guard.CategoryIds.Contains(technique.CategoryId, StringComparer.OrdinalIgnoreCase),
            GuardKind.TechniqueAffinityIs => context.Action.Technique?.AffinityId is { } affinityId &&
                                             guard.CategoryIds.Contains(affinityId, StringComparer.OrdinalIgnoreCase),
            GuardKind.TargetAlreadyActed => context.Target is not null && context.Runtime.HasActed(context.Target.Id),
            GuardKind.TargetPlannedCategoryIs => context.Target is not null &&
                                                 context.Runtime.GetPlannedTechnique(context.Target.Id) is { } planned &&
                                                 guard.CategoryIds.Contains(planned.CategoryId, StringComparer.OrdinalIgnoreCase),
            GuardKind.ActorHasAffinityTag => ActorHasAffinityTag(guard.Actor, guard.Tag, context),
            GuardKind.ActorHasToken => ActorHasToken(guard.Actor, guard.TokenId, context),
            GuardKind.ActorHasTokenTag => ActorHasTokenTag(guard.Actor, guard.Tag, context),
            GuardKind.ActorHasTraitTag => ActorHasTraitTag(guard.Actor, guard.Tag, context),
            GuardKind.ActorHealthAtOrBelowFraction => ActorHealthAtOrBelowFraction(guard.Actor, guard.Numerator, guard.Denominator, context),
            GuardKind.ActorHealthAtOrAboveFraction => ActorHealthAtOrAboveFraction(guard.Actor, guard.Numerator, guard.Denominator, context),
            GuardKind.ActorReceivedTokenThisAction => ActorReceivedTokenThisAction(guard.Actor, guard.TokenId, context),
            GuardKind.ActorHadStatStageLoweredThisAction => ActorHadStatStageLoweredThisAction(guard.Actor, guard.StatId, context),
            GuardKind.ActiveTraitHasTag => ActiveTraitHasTag(guard.Tag, context),
            GuardKind.ActionHit => context.ActionHit,
            GuardKind.DamageDealt => context.DamageDealt > 0,
            GuardKind.IsSwitchAction => context.Action.Choice.Kind == TurnChoiceKind.Switch,
            GuardKind.IsContinuationRelease => context.Action.IsContinuationRelease,
            GuardKind.TechniqueLockMismatch => TechniqueLockMismatch(guard.Actor, guard.LockId, context),
            GuardKind.PropertyEquals => PropertyEquals(guard.Actor, guard.PropertyKey, guard.PropertyValue, guard.TokenId, context),
            GuardKind.TechniquePropertyEquals => TechniquePropertyEquals(guard.PropertyKey, guard.PropertyValue, context),
            GuardKind.TraitPropertyEquals => TraitPropertyEquals(guard.PropertyKey, guard.PropertyValue, context),
            GuardKind.CompareFormula => CompareFormula(guard, context),
            GuardKind.ActorHasAffinity => ActorHasAffinity(guard.Actor, guard.AffinityId, context),
            GuardKind.ActorHasTraitInSlot => ActorHasTraitInSlot(guard.Actor, guard.TraitSlotId, guard.TraitId, context),
            GuardKind.UserSharesTechniqueAffinity => UserSharesTechniqueAffinity(context),
            GuardKind.ActorTookDamageThisTurn => ActorTookDamageThisTurn(guard.Actor, guard.CategoryId, context),
            GuardKind.LastTechniqueIs => LastTechniqueIs(guard.Actor, guard.TechniqueId, context),
            _ => false,
        };
    }

    private static bool ActorHasAffinityTag(ActorSelector selector, string? tag, RuleExecutionContext context)
    {
        if (tag is null)
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        if (actor is null)
        {
            return false;
        }

        return actor.AffinityIds
            .Select(context.Runtime.Ruleset.FindAffinity)
            .Where(x => x is not null)
            .Any(x => x!.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
    }

    private static bool ActorHasTokenTag(ActorSelector selector, string? tag, RuleExecutionContext context)
    {
        if (tag is null)
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        if (actor is null)
        {
            return false;
        }

        return actor.Tokens
            .Select(token => context.Runtime.Ruleset.FindToken(token.Id))
            .Where(definition => definition is not null)
            .Any(definition => definition!.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
    }

    private static bool ActorHealthAtOrBelowFraction(ActorSelector selector, int numerator, int denominator, RuleExecutionContext context)
    {
        if (denominator <= 0)
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        if (actor is null)
        {
            return false;
        }

        var maxHealth = actor.MaxHealth(context.Runtime.Ruleset.StatSchema.Health);
        return maxHealth > 0 && actor.CurrentHealth * denominator <= maxHealth * numerator;
    }

    private static bool ActorHealthAtOrAboveFraction(ActorSelector selector, int numerator, int denominator, RuleExecutionContext context)
    {
        if (denominator <= 0)
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        if (actor is null)
        {
            return false;
        }

        var maxHealth = actor.MaxHealth(context.Runtime.Ruleset.StatSchema.Health);
        return maxHealth > 0 && actor.CurrentHealth * denominator >= maxHealth * numerator;
    }

    private static bool ActorReceivedTokenThisAction(ActorSelector selector, string? tokenId, RuleExecutionContext context)
    {
        if (tokenId is null)
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        return actor is not null && context.AppliedTokens.Any(token =>
            string.Equals(token.ActorId, actor.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(token.TokenId, tokenId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ActorHadStatStageLoweredThisAction(ActorSelector selector, string? statId, RuleExecutionContext context)
    {
        var actor = ResolveActor(selector, context);
        return actor is not null && context.StatStageChanges.Any(change =>
            string.Equals(change.ActorId, actor.Id, StringComparison.OrdinalIgnoreCase) &&
            change.Delta < 0 &&
            (string.IsNullOrWhiteSpace(statId) || string.Equals(change.StatId, statId, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool ActorHasTraitTag(ActorSelector selector, string? tag, RuleExecutionContext context)
    {
        if (tag is null)
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        if (actor is null)
        {
            return false;
        }

        return actor.TraitsBySlot.Values
            .Select(context.Runtime.Ruleset.FindTrait)
            .Where(trait => trait is not null)
            .Any(trait => trait!.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
    }

    private static bool ActiveTraitHasTag(string? tag, RuleExecutionContext context)
    {
        if (tag is null)
        {
            return false;
        }

        return context.Runtime.State.Sides
            .Select(side => context.Runtime.State.GetCombatant(side.ActiveCombatantId))
            .SelectMany(combatant => combatant.TraitsBySlot.Values)
            .Select(context.Runtime.Ruleset.FindTrait)
            .Where(trait => trait is not null)
            .Any(trait => trait!.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
    }

    private static bool ActorHasToken(ActorSelector selector, string? tokenId, RuleExecutionContext context)
    {
        if (tokenId is null)
        {
            return false;
        }

        return selector switch
        {
            ActorSelector.Field => context.Runtime.State.FieldTokens.Any(t => string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase)),
            ActorSelector.UserSide => context.Runtime.State.GetSide(context.User.SideId).HasToken(tokenId),
            ActorSelector.TargetSide when context.Target is not null => context.Runtime.State.GetSide(context.Target.SideId).HasToken(tokenId),
            _ => ResolveActor(selector, context)?.HasToken(tokenId) == true,
        };
    }

    private static bool TechniqueLockMismatch(ActorSelector selector, string? lockId, RuleExecutionContext context)
    {
        if (lockId is null || context.Action.Technique is null)
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        var lockedTechniqueId = actor?.GetTechniqueLock(lockId);
        return lockedTechniqueId is not null &&
               !string.Equals(lockedTechniqueId, context.Action.Technique.Id, StringComparison.OrdinalIgnoreCase);
    }

    private static bool PropertyEquals(
        ActorSelector selector,
        string? key,
        PropertyValue? expected,
        string? tokenId,
        RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(key) || expected is not { } expectedValue)
        {
            return false;
        }

        return PropertyResolver.TryGet(selector, key, tokenId, context, out var actual) &&
               actual.Equals(expectedValue, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TechniquePropertyEquals(
        string? key,
        PropertyValue? expected,
        RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(key) || expected is not { } expectedValue || context.Action.Technique is null)
        {
            return false;
        }

        return context.Action.Technique.Properties.TryGetValue(key.Trim(), out var actual) &&
               actual.Equals(expectedValue, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TraitPropertyEquals(
        string? key,
        PropertyValue? expected,
        RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(key) || expected is not { } expectedValue || context.SourceTraitId is null)
        {
            return false;
        }

        var trait = context.Runtime.Ruleset.FindTrait(context.SourceTraitId);
        return trait is not null &&
               trait.Properties.TryGetValue(key.Trim(), out var actual) &&
               actual.Equals(expectedValue, StringComparison.OrdinalIgnoreCase);
    }

    private static bool CompareFormula(GuardExpression guard, RuleExecutionContext context)
    {
        if (guard.Left is null || guard.Right is null)
        {
            return false;
        }

        var left = FormulaEvaluator.Evaluate(guard.Left, context);
        var right = FormulaEvaluator.Evaluate(guard.Right, context);
        return guard.ComparisonOperator switch
        {
            FormulaComparisonOperator.LessThan => left < right,
            FormulaComparisonOperator.LessThanOrEqual => left <= right,
            FormulaComparisonOperator.Equal => left == right,
            FormulaComparisonOperator.NotEqual => left != right,
            FormulaComparisonOperator.GreaterThanOrEqual => left >= right,
            FormulaComparisonOperator.GreaterThan => left > right,
            _ => false,
        };
    }

    private static bool ActorHasAffinity(ActorSelector selector, string? affinityId, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(affinityId))
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        return actor is not null &&
               actor.AffinityIds.Contains(affinityId.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    private static bool ActorHasTraitInSlot(
        ActorSelector selector,
        string? slotId,
        string? traitId,
        RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(slotId))
        {
            return false;
        }

        if (traitId is not null && string.IsNullOrWhiteSpace(traitId))
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        if (actor is null ||
            !actor.TraitsBySlot.TryGetValue(slotId.Trim(), out var heldTraitId) ||
            string.IsNullOrWhiteSpace(heldTraitId))
        {
            return false;
        }

        return traitId is null ||
               string.Equals(heldTraitId, traitId.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool UserSharesTechniqueAffinity(RuleExecutionContext context)
    {
        var affinityId = context.Action.Technique?.AffinityId;
        return !string.IsNullOrWhiteSpace(affinityId) &&
               context.User.AffinityIds.Contains(affinityId, StringComparer.OrdinalIgnoreCase);
    }

    private static bool ActorTookDamageThisTurn(ActorSelector selector, string? categoryId, RuleExecutionContext context)
    {
        var actor = ResolveActor(selector, context);
        return actor is not null && context.Runtime.TookDamageThisTurn(actor.Id, categoryId);
    }

    private static bool LastTechniqueIs(ActorSelector selector, string? techniqueId, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(techniqueId))
        {
            return false;
        }

        var actor = ResolveActor(selector, context);
        return actor?.LastTechniqueId is not null &&
               string.Equals(actor.LastTechniqueId, techniqueId.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static CombatantState? ResolveActor(ActorSelector selector, RuleExecutionContext context) =>
        PropertyResolver.ResolveActor(selector, context);
}

internal static class FormulaEvaluator
{
    public static decimal Evaluate(FormulaExpression formula, RuleExecutionContext context)
    {
        return formula.Kind switch
        {
            FormulaKind.Constant => formula.Value,
            FormulaKind.MaxHealth => ResolveActor(formula.Actor, context)?.MaxHealth(context.Runtime.Ruleset.StatSchema.Health) ?? 0m,
            FormulaKind.CurrentHealth => ResolveActor(formula.Actor, context)?.CurrentHealth ?? 0m,
            FormulaKind.MissingHealth => EvaluateMissingHealth(formula, context),
            FormulaKind.Level => EvaluateLevel(formula, context),
            FormulaKind.Stat => EvaluateStat(formula, context),
            FormulaKind.StatStage => EvaluateStatStage(formula, context),
            FormulaKind.StatStageSum => EvaluateStatStageSum(formula, context),
            FormulaKind.AffinityMultiplier => EvaluateAffinityMultiplier(formula, context),
            FormulaKind.TokenStacks => CountTokenStacks(formula.Actor, formula.TokenId, context),
            FormulaKind.TokenRoundsActive => CountTokenRoundsActive(formula.Actor, formula.TokenId, context),
            FormulaKind.BasePower => context.Action.Technique?.Power ?? 0m,
            FormulaKind.Add => SafeAdd(EvaluateOrZero(formula.Left, context), EvaluateOrZero(formula.Right, context)),
            FormulaKind.Subtract => SafeSubtract(EvaluateOrZero(formula.Left, context), EvaluateOrZero(formula.Right, context)),
            FormulaKind.Multiply => SafeMultiply(EvaluateOrZero(formula.Left, context), EvaluateOrZero(formula.Right, context)),
            FormulaKind.Divide => SafeDivide(EvaluateOrZero(formula.Left, context), EvaluateOrZero(formula.Right, context)),
            FormulaKind.Pow => SafePow(EvaluateOrZero(formula.Left, context), EvaluateOrZero(formula.Right, context)),
            FormulaKind.Max => Math.Max(EvaluateOrZero(formula.Left, context), EvaluateOrZero(formula.Right, context)),
            FormulaKind.Min => Math.Min(EvaluateOrZero(formula.Left, context), EvaluateOrZero(formula.Right, context)),
            FormulaKind.Clamp => EvaluateClamp(formula, context),
            FormulaKind.Floor => decimal.Floor(EvaluateOrZero(formula.Operand, context)),
            FormulaKind.Ceiling => decimal.Ceiling(EvaluateOrZero(formula.Operand, context)),
            FormulaKind.DamageDealt => context.DamageDealt,
            FormulaKind.LastDamageReceived => EvaluateLastDamageReceived(formula, context),
            FormulaKind.WeightedRandom => EvaluateWeightedRandom(formula, context),
            FormulaKind.Property => EvaluateProperty(formula, context),
            FormulaKind.TechniqueProperty => EvaluateTechniqueProperty(formula, context),
            FormulaKind.TraitProperty => EvaluateTraitProperty(formula, context),
            _ => 0m,
        };
    }

    private static decimal EvaluateOrZero(FormulaExpression? formula, RuleExecutionContext context) =>
        formula is null ? 0m : Evaluate(formula, context);

    private static decimal EvaluateClamp(FormulaExpression formula, RuleExecutionContext context)
    {
        var value = EvaluateOrZero(formula.Operand, context);
        var min = EvaluateOrZero(formula.MinBound, context);
        var max = EvaluateOrZero(formula.MaxBound, context);
        return Math.Min(Math.Max(value, min), max);
    }

    private static decimal EvaluateMissingHealth(FormulaExpression formula, RuleExecutionContext context)
    {
        var actor = ResolveActor(formula.Actor, context);
        if (actor is null)
        {
            return 0m;
        }

        var maxHealth = actor.MaxHealth(context.Runtime.Ruleset.StatSchema.Health);
        return Math.Max(0, maxHealth - actor.CurrentHealth);
    }

    private static decimal EvaluateLevel(FormulaExpression formula, RuleExecutionContext context)
    {
        var actor = ResolveActor(formula.Actor, context);
        if (actor is null)
        {
            return 0m;
        }

        var ruleset = context.Runtime.Ruleset;
        if (!string.IsNullOrWhiteSpace(ruleset.DamageModel.LevelStatId))
        {
            var level = actor.GetStat(ruleset.DamageModel.LevelStatId);
            if (level > 0)
            {
                return level;
            }
        }

        if (ruleset.StatDerivation is { } derivation && !string.IsNullOrWhiteSpace(derivation.LevelStatId))
        {
            var derivedLevel = actor.GetStat(derivation.LevelStatId);
            if (derivedLevel > 0)
            {
                return derivedLevel;
            }
        }

        return Math.Max(1, ruleset.DamageModel.DefaultLevel);
    }

    private static decimal EvaluateStat(FormulaExpression formula, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(formula.StatId))
        {
            return 0m;
        }

        var actor = ResolveActor(formula.Actor, context);
        if (actor is null)
        {
            return 0m;
        }

        var statId = formula.StatId.Trim();
        return formula.Effective ? actor.GetEffectiveStat(statId) : actor.GetStat(statId);
    }

    private static decimal EvaluateStatStage(FormulaExpression formula, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(formula.StatId))
        {
            return 0m;
        }

        var actor = ResolveActor(formula.Actor, context);
        return actor?.GetStatStage(formula.StatId.Trim()) ?? 0m;
    }

    private static decimal EvaluateStatStageSum(FormulaExpression formula, RuleExecutionContext context)
    {
        var actor = ResolveActor(formula.Actor, context);
        if (actor is null || (formula.PositiveOnly && formula.NegativeOnly))
        {
            return 0m;
        }

        var sum = 0m;
        foreach (var stage in actor.StatStages.Values)
        {
            if (formula.PositiveOnly && stage <= 0)
            {
                continue;
            }

            if (formula.NegativeOnly && stage >= 0)
            {
                continue;
            }

            sum += stage;
        }

        return sum;
    }

    private static decimal EvaluateAffinityMultiplier(FormulaExpression formula, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(formula.AffinityId))
        {
            return 0m;
        }

        var actor = ResolveActor(formula.Actor, context);
        if (actor is null)
        {
            return 0m;
        }

        return context.Runtime.Ruleset.GetAffinityMultiplier(formula.AffinityId.Trim(), actor.AffinityIds);
    }

    internal static decimal SafeAdd(decimal left, decimal right)
    {
        try
        {
            return left + right;
        }
        catch (OverflowException)
        {
            return left >= 0m ? decimal.MaxValue : decimal.MinValue;
        }
    }

    internal static decimal SafeSubtract(decimal left, decimal right)
    {
        try
        {
            return left - right;
        }
        catch (OverflowException)
        {
            return left >= 0m ? decimal.MaxValue : decimal.MinValue;
        }
    }

    internal static decimal SafeMultiply(decimal left, decimal right)
    {
        try
        {
            return left * right;
        }
        catch (OverflowException)
        {
            return (left < 0m) ^ (right < 0m) ? decimal.MinValue : decimal.MaxValue;
        }
    }

    private static decimal SafeDivide(decimal left, decimal right)
    {
        var denominator = Math.Max(0.0001m, right);
        try
        {
            return left / denominator;
        }
        catch (OverflowException)
        {
            return left < 0m ? decimal.MinValue : decimal.MaxValue;
        }
    }

    private static decimal SafePow(decimal left, decimal right)
    {
        var result = Math.Pow((double)left, (double)right);
        if (double.IsNaN(result))
        {
            return 0m;
        }

        if (double.IsPositiveInfinity(result))
        {
            return decimal.MaxValue;
        }

        if (double.IsNegativeInfinity(result))
        {
            return decimal.MinValue;
        }

        try
        {
            return (decimal)result;
        }
        catch (OverflowException)
        {
            return result >= 0d ? decimal.MaxValue : decimal.MinValue;
        }
    }

    private static decimal EvaluateProperty(FormulaExpression formula, RuleExecutionContext context)
    {
        if (!string.IsNullOrWhiteSpace(formula.PropertyKey) &&
            PropertyResolver.TryGet(formula.Actor, formula.PropertyKey, formula.TokenId, context, out var value) &&
            value.TryGetNumber(out var number))
        {
            return number;
        }

        return formula.Fallback is not null ? Evaluate(formula.Fallback, context) : formula.Value;
    }

    private static decimal EvaluateTechniqueProperty(FormulaExpression formula, RuleExecutionContext context)
    {
        if (!string.IsNullOrWhiteSpace(formula.PropertyKey) &&
            context.Action.Technique is { } technique &&
            technique.Properties.TryGetValue(formula.PropertyKey.Trim(), out var value) &&
            value.TryGetNumber(out var number))
        {
            return number;
        }

        return formula.Fallback is not null ? Evaluate(formula.Fallback, context) : formula.Value;
    }

    private static decimal EvaluateTraitProperty(FormulaExpression formula, RuleExecutionContext context)
    {
        if (!string.IsNullOrWhiteSpace(formula.PropertyKey) &&
            context.SourceTraitId is not null &&
            context.Runtime.Ruleset.FindTrait(context.SourceTraitId) is { } trait &&
            trait.Properties.TryGetValue(formula.PropertyKey.Trim(), out var value) &&
            value.TryGetNumber(out var number))
        {
            return number;
        }

        return formula.Fallback is not null ? Evaluate(formula.Fallback, context) : formula.Value;
    }

    private static decimal EvaluateLastDamageReceived(FormulaExpression formula, RuleExecutionContext context)
    {
        var actor = ResolveActor(formula.Actor, context);
        return actor is null ? 0m : context.Runtime.GetLastDamageReceived(actor.Id, formula.CategoryId);
    }

    private static decimal EvaluateWeightedRandom(FormulaExpression formula, RuleExecutionContext context)
    {
        var choices = formula.Choices.Where(choice => choice.Weight > 0).ToArray();
        if (choices.Length == 0)
        {
            return 0m;
        }

        var totalWeight = choices.Sum(choice => choice.Weight);
        var roll = context.Runtime.Random.Next(totalWeight);
        var threshold = 0;
        foreach (var choice in choices)
        {
            threshold += choice.Weight;
            if (roll < threshold)
            {
                return choice.Value;
            }
        }

        return choices[^1].Value;
    }

    private static int CountTokenStacks(ActorSelector selector, string? tokenId, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(tokenId))
        {
            return 0;
        }

        return PropertyResolver.ResolveToken(selector, tokenId.Trim(), context)?.Stacks ?? 0;
    }

    private static int CountTokenRoundsActive(ActorSelector selector, string? tokenId, RuleExecutionContext context)
    {
        if (string.IsNullOrWhiteSpace(tokenId))
        {
            return 0;
        }

        return PropertyResolver.ResolveToken(selector, tokenId.Trim(), context)?.RoundsActive ?? 0;
    }

    private static CombatantState? ResolveActor(ActorSelector selector, RuleExecutionContext context) =>
        PropertyResolver.ResolveActor(selector, context);
}

internal static class PropertyResolver
{
    public static bool TryGet(
        ActorSelector selector,
        string key,
        string? tokenId,
        RuleExecutionContext context,
        out PropertyValue value)
    {
        var normalizedKey = key.Trim();
        if (!string.IsNullOrWhiteSpace(tokenId))
        {
            var token = ResolveToken(selector, tokenId.Trim(), context);
            if (token is null)
            {
                value = default;
                return false;
            }

            if (token.TryGetProperty(normalizedKey, out value))
            {
                return true;
            }

            var definition = context.Runtime.Ruleset.FindToken(token.Id);
            if (definition is not null && definition.Properties.TryGetValue(normalizedKey, out value))
            {
                return true;
            }

            value = default;
            return false;
        }

        switch (selector)
        {
            case ActorSelector.Field:
                return context.Runtime.State.TryGetProperty(normalizedKey, out value);
            case ActorSelector.UserSide:
                return context.Runtime.State.GetSide(context.User.SideId).TryGetProperty(normalizedKey, out value);
            case ActorSelector.TargetSide:
                if (context.Target is null)
                {
                    value = default;
                    return false;
                }

                return context.Runtime.State.GetSide(context.Target.SideId).TryGetProperty(normalizedKey, out value);
            default:
                var actor = ResolveActor(selector, context);
                if (actor is null)
                {
                    value = default;
                    return false;
                }

                if (actor.TryGetProperty(normalizedKey, out value))
                {
                    return true;
                }

                var archetype = context.Runtime.Ruleset.FindCombatantArchetype(actor.ArchetypeId);
                if (archetype is not null && archetype.Properties.TryGetValue(normalizedKey, out value))
                {
                    return true;
                }

                value = default;
                return false;
        }
    }

    public static void Set(
        ActorSelector selector,
        string key,
        PropertyValue value,
        string? tokenId,
        RuleExecutionContext context)
    {
        if (!string.IsNullOrWhiteSpace(tokenId))
        {
            ResolveToken(selector, tokenId.Trim(), context)?.SetProperty(key, value);
            return;
        }

        switch (selector)
        {
            case ActorSelector.Field:
                context.Runtime.State.SetProperty(key, value);
                break;
            case ActorSelector.UserSide:
                context.Runtime.State.GetSide(context.User.SideId).SetProperty(key, value);
                break;
            case ActorSelector.TargetSide:
                if (context.Target is not null)
                {
                    context.Runtime.State.GetSide(context.Target.SideId).SetProperty(key, value);
                }

                break;
            default:
                ResolveActor(selector, context)?.SetProperty(key, value);
                break;
        }
    }

    public static void Clear(
        ActorSelector selector,
        string key,
        string? tokenId,
        RuleExecutionContext context)
    {
        if (!string.IsNullOrWhiteSpace(tokenId))
        {
            ResolveToken(selector, tokenId.Trim(), context)?.ClearProperty(key);
            return;
        }

        switch (selector)
        {
            case ActorSelector.Field:
                context.Runtime.State.ClearProperty(key);
                break;
            case ActorSelector.UserSide:
                context.Runtime.State.GetSide(context.User.SideId).ClearProperty(key);
                break;
            case ActorSelector.TargetSide:
                if (context.Target is not null)
                {
                    context.Runtime.State.GetSide(context.Target.SideId).ClearProperty(key);
                }

                break;
            default:
                ResolveActor(selector, context)?.ClearProperty(key);
                break;
        }
    }

    internal static StateToken? ResolveToken(ActorSelector selector, string tokenId, RuleExecutionContext context)
    {
        return selector switch
        {
            ActorSelector.Field => context.Runtime.State.FieldTokens
                .FirstOrDefault(t => string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase)),
            ActorSelector.UserSide => context.Runtime.State.GetSide(context.User.SideId).Tokens
                .FirstOrDefault(t => string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase)),
            ActorSelector.TargetSide when context.Target is not null => context.Runtime.State.GetSide(context.Target.SideId).Tokens
                .FirstOrDefault(t => string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase)),
            ActorSelector.TargetSide => null,
            _ => ResolveActor(selector, context)?.GetToken(tokenId),
        };
    }

    internal static CombatantState? ResolveActor(ActorSelector selector, RuleExecutionContext context)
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
}
