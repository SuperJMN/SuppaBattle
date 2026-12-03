namespace SuppaBattle.Core;

internal static class ActorSelectorResolver
{
    public static CombatantState? ResolveActor(ActorSelector selector, RuleExecutionContext context)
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

    public static CombatantState? ResolveRelayDestination(ActorSelector selector, RuleExecutionContext context)
    {
        if (selector == ActorSelector.Incoming)
        {
            return context.Incoming ?? ResolveLivingSameSideIncomingFromChoice(context);
        }

        return ResolveActor(selector, context);
    }

    public static IReadOnlyList<CombatantState> ResolveActors(ActorSelector selector, RuleExecutionContext context)
    {
        switch (selector)
        {
            case ActorSelector.UserBench:
                return ResolveSideCombatants(context, context.User.SideId, includeActive: false);
            case ActorSelector.UserTeam:
                return ResolveSideCombatants(context, context.User.SideId, includeActive: true);
            default:
                var actor = ResolveActor(selector, context);
                return actor is null ? [] : [actor];
        }
    }

    public static IReadOnlyList<BattleTarget> ResolveTargets(
        ActorSelector selector,
        string? tokenId,
        RuleExecutionContext context)
    {
        var normalizedTokenId = string.IsNullOrWhiteSpace(tokenId) ? null : tokenId.Trim();
        if (FormulaExpression.IsMultiCombatantSelector(selector))
        {
            var actors = ResolveActors(selector, context);
            if (actors.Count == 0)
            {
                return [];
            }

            var targets = new BattleTarget[actors.Count];
            for (var index = 0; index < actors.Count; index++)
            {
                targets[index] = normalizedTokenId is null
                    ? BattleTarget.Combatant(actors[index].Id)
                    : BattleTarget.CombatantToken(actors[index].Id, normalizedTokenId);
            }

            return targets;
        }

        return TryResolveTarget(selector, tokenId, context, out var target) ? [target] : [];
    }

    private static CombatantState? ResolveLivingSameSideIncomingFromChoice(RuleExecutionContext context)
    {
        var incomingId = context.Action.Choice.IncomingCombatantId;
        if (string.IsNullOrWhiteSpace(incomingId))
        {
            return null;
        }

        var trimmed = incomingId.Trim();
        var candidate = context.Runtime.State.Combatants
            .FirstOrDefault(c => string.Equals(c.Id, trimmed, StringComparison.OrdinalIgnoreCase));
        if (candidate is null ||
            candidate.IsDefeated ||
            string.Equals(candidate.Id, context.User.Id, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(candidate.SideId, context.User.SideId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return candidate;
    }

    private static CombatantState[] ResolveSideCombatants(
        RuleExecutionContext context,
        string sideId,
        bool includeActive)
    {
        var state = context.Runtime.State;
        return state.Combatants
            .Where(c =>
                string.Equals(c.SideId, sideId, StringComparison.OrdinalIgnoreCase) &&
                !c.IsDefeated &&
                (includeActive || !state.IsActiveCombatant(c.Id)))
            .ToArray();
    }

    public static CombatantState? ResolveOpponentActive(RuleExecutionContext context)
    {
        var sideId = context.SourceOwnerId is not null
            ? context.Runtime.State.GetCombatant(context.SourceOwnerId).SideId
            : context.User.SideId;

        var opponentSide = context.Runtime.State.Sides
            .FirstOrDefault(side => !string.Equals(side.Id, sideId, StringComparison.OrdinalIgnoreCase));

        return opponentSide is null ? null : context.Runtime.State.GetCombatant(opponentSide.ActiveCombatantId);
    }

    public static BattleSideState? ResolveSideOrNull(ActorSelector selector, RuleExecutionContext context)
    {
        return selector switch
        {
            ActorSelector.UserSide => context.Runtime.State.GetSide(context.User.SideId),
            ActorSelector.TargetSide => context.Target is null
                ? null
                : context.Runtime.State.GetSide(context.Target.SideId),
            _ => null,
        };
    }

    public static BattleSideState ResolveSideOrUserSide(ActorSelector selector, RuleExecutionContext context)
    {
        return ResolveSideOrNull(selector, context) ?? context.Runtime.State.GetSide(context.User.SideId);
    }

    public static StateToken? ResolveToken(ActorSelector selector, string tokenId, RuleExecutionContext context)
    {
        return selector switch
        {
            ActorSelector.Field => context.Runtime.State.FieldTokens
                .FirstOrDefault(t => string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase)),
            ActorSelector.UserSide or ActorSelector.TargetSide => ResolveSideOrNull(selector, context)?.Tokens
                .FirstOrDefault(t => string.Equals(t.Id, tokenId, StringComparison.OrdinalIgnoreCase)),
            _ => ResolveActor(selector, context)?.GetToken(tokenId),
        };
    }

    public static bool TryResolveTarget(
        ActorSelector selector,
        string? tokenId,
        RuleExecutionContext context,
        out BattleTarget target)
    {
        var normalizedTokenId = string.IsNullOrWhiteSpace(tokenId) ? null : tokenId.Trim();

        switch (selector)
        {
            case ActorSelector.Field:
                target = normalizedTokenId is null
                    ? BattleTarget.Field()
                    : BattleTarget.FieldToken(normalizedTokenId);
                return true;
            case ActorSelector.UserSide:
            case ActorSelector.TargetSide:
                var side = ResolveSideOrNull(selector, context);
                if (side is null)
                {
                    target = null!;
                    return false;
                }

                target = normalizedTokenId is null
                    ? BattleTarget.Side(side.Id)
                    : BattleTarget.SideToken(side.Id, normalizedTokenId);
                return true;
            default:
                var actor = ResolveActor(selector, context);
                if (actor is null)
                {
                    target = null!;
                    return false;
                }

                target = normalizedTokenId is null
                    ? BattleTarget.Combatant(actor.Id)
                    : BattleTarget.CombatantToken(actor.Id, normalizedTokenId);
                return true;
        }
    }
}
