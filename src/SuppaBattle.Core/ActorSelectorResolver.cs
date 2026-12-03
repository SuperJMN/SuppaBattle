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
