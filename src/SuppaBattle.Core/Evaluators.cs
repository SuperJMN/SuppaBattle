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

    private static CombatantState? ResolveActor(ActorSelector selector, RuleExecutionContext context)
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

internal static class FormulaEvaluator
{
    public static decimal Evaluate(FormulaExpression formula, RuleExecutionContext context)
    {
        return formula.Kind switch
        {
            FormulaKind.Constant => formula.Value,
            FormulaKind.MaxHealth => ResolveActor(formula.Actor, context)?.MaxHealth(context.Runtime.Ruleset.StatSchema.Health) ?? 0,
            FormulaKind.TokenStacks => CountTokenStacks(formula.Actor, formula.TokenId, context),
            FormulaKind.Divide => Evaluate(formula.Left!, context) / Math.Max(0.0001m, Evaluate(formula.Right!, context)),
            FormulaKind.Pow => (decimal)Math.Pow((double)Evaluate(formula.Left!, context), (double)Evaluate(formula.Right!, context)),
            FormulaKind.Max => Math.Max(Evaluate(formula.Left!, context), Evaluate(formula.Right!, context)),
            FormulaKind.DamageDealt => context.DamageDealt,
            FormulaKind.WeightedRandom => EvaluateWeightedRandom(formula, context),
            _ => 0m,
        };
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
        if (tokenId is null)
        {
            return 0;
        }

        return selector switch
        {
            ActorSelector.UserSide => context.Runtime.State.GetSide(context.User.SideId).Tokens
                .FirstOrDefault(token => string.Equals(token.Id, tokenId, StringComparison.OrdinalIgnoreCase))?.Stacks ?? 0,
            ActorSelector.TargetSide when context.Target is not null => context.Runtime.State.GetSide(context.Target.SideId).Tokens
                .FirstOrDefault(token => string.Equals(token.Id, tokenId, StringComparison.OrdinalIgnoreCase))?.Stacks ?? 0,
            ActorSelector.Field => context.Runtime.State.FieldTokens
                .FirstOrDefault(token => string.Equals(token.Id, tokenId, StringComparison.OrdinalIgnoreCase))?.Stacks ?? 0,
            _ => ResolveActor(selector, context)?.GetToken(tokenId)?.Stacks ?? 0,
        };
    }

    private static CombatantState? ResolveActor(ActorSelector selector, RuleExecutionContext context)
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
