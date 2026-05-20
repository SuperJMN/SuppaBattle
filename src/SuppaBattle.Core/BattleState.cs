namespace SuppaBattle.Core;

public sealed class BattleState
{
    private readonly Dictionary<string, CombatantState> combatants;
    private readonly Dictionary<string, BattleSideState> sides;

    private BattleState(
        IEnumerable<CombatantState> combatants,
        IEnumerable<BattleSideState> sides,
        IEnumerable<StateToken>? fieldTokens,
        int roundNumber)
    {
        this.combatants = combatants.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        this.sides = sides.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        FieldTokens = fieldTokens?.Select(x => x.Clone()).ToList() ?? [];
        RoundNumber = roundNumber;
    }

    public IReadOnlyCollection<CombatantState> Combatants => combatants.Values.ToArray();

    public IReadOnlyCollection<BattleSideState> Sides => sides.Values.ToArray();

    public List<StateToken> FieldTokens { get; }

    public int RoundNumber { get; private set; }

    public static BattleState Create(IReadOnlyCollection<CombatantState> combatants, IReadOnlyCollection<string> sideIds)
    {
        var sides = sideIds
            .Select(sideId =>
            {
                var active = combatants.First(x => string.Equals(x.SideId, sideId, StringComparison.OrdinalIgnoreCase));
                return new BattleSideState(sideId, active.Id);
            })
            .ToArray();

        return new BattleState(combatants, sides, fieldTokens: null, roundNumber: 1);
    }

    public BattleState AddFieldToken(string tokenId, int stacks = 1, int? duration = null)
    {
        var clone = Clone();
        StateToken.AddOrStack(clone.FieldTokens, new StateToken(tokenId, stacks, duration));
        return clone;
    }

    public CombatantState GetCombatant(string id)
    {
        if (combatants.TryGetValue(id, out var combatant))
        {
            return combatant;
        }

        throw new InvalidOperationException($"Combatant '{id}' is not in this battle.");
    }

    public BattleSideState GetSide(string id)
    {
        if (sides.TryGetValue(id, out var side))
        {
            return side;
        }

        throw new InvalidOperationException($"Side '{id}' is not in this battle.");
    }

    public CombatantState GetActiveCombatant(string sideId) => GetCombatant(GetSide(sideId).ActiveCombatantId);

    public bool IsActiveCombatant(string combatantId) =>
        sides.Values.Any(x => string.Equals(x.ActiveCombatantId, combatantId, StringComparison.OrdinalIgnoreCase));

    public BattleState Clone()
    {
        return new BattleState(
            combatants.Values.Select(x => x.Clone()),
            sides.Values.Select(x => x.Clone()),
            FieldTokens,
            RoundNumber);
    }

    internal void SetActiveCombatant(string sideId, string combatantId)
    {
        GetSide(sideId).ActiveCombatantId = combatantId;
    }

    internal void AdvanceRound()
    {
        RoundNumber++;
    }
}

public sealed class BattleSideState
{
    public BattleSideState(string id, string activeCombatantId)
    {
        Id = id;
        ActiveCombatantId = activeCombatantId;
    }

    public string Id { get; }

    public string ActiveCombatantId { get; internal set; }

    public List<StateToken> Tokens { get; } = [];

    public bool HasToken(string tokenId) => Tokens.Any(x => string.Equals(x.Id, tokenId, StringComparison.OrdinalIgnoreCase));

    public BattleSideState Clone()
    {
        var clone = new BattleSideState(Id, ActiveCombatantId);
        clone.Tokens.AddRange(Tokens.Select(x => x.Clone()));
        return clone;
    }
}

public sealed class StateToken
{
    public StateToken(string id, int stacks = 1, int? duration = null, string? sourceOwnerId = null)
    {
        Id = RulesetDefinition.RequireId(id, nameof(id));
        Stacks = Math.Max(1, stacks);
        Duration = duration;
        SourceOwnerId = string.IsNullOrWhiteSpace(sourceOwnerId) ? null : sourceOwnerId.Trim();
    }

    public string Id { get; }

    public int Stacks { get; set; }

    public int? Duration { get; set; }

    public string? SourceOwnerId { get; private set; }

    public int RoundsActive { get; private set; }

    public StateToken Clone() => new(Id, Stacks, Duration, SourceOwnerId) { RoundsActive = RoundsActive };

    public void Tick()
    {
        RoundsActive++;
    }

    public bool HasExpired => Duration is { } duration && RoundsActive >= duration;

    internal static StateToken AddOrStack(List<StateToken> list, StateToken token)
    {
        var existing = list.FirstOrDefault(x => string.Equals(x.Id, token.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            list.Add(token);
            return token;
        }

        existing.Stacks += token.Stacks;
        if (token.Duration is not null)
        {
            existing.Duration = token.Duration;
        }

        if (token.SourceOwnerId is not null)
        {
            existing.SourceOwnerId = token.SourceOwnerId;
        }

        return existing;
    }
}
