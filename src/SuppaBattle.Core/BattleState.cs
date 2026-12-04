namespace SuppaBattle.Core;

public sealed class BattleState
{
    private readonly Dictionary<string, CombatantState> combatants;
    private readonly Dictionary<string, BattleSideState> sides;
    private readonly Dictionary<string, PropertyValue> properties;

    private BattleState(
        IEnumerable<CombatantState> combatants,
        IEnumerable<BattleSideState> sides,
        IEnumerable<StateToken>? fieldTokens,
        int roundNumber,
        IReadOnlyDictionary<string, PropertyValue>? properties = null)
    {
        this.combatants = combatants.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        this.sides = sides.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        FieldTokens = fieldTokens?.Select(x => x.Clone()).ToList() ?? [];
        RoundNumber = roundNumber;
        this.properties = PropertyBag.CopyMutable(properties, nameof(properties));
    }

    public IReadOnlyCollection<CombatantState> Combatants => combatants.Values.ToArray();

    public IReadOnlyCollection<BattleSideState> Sides => sides.Values.ToArray();

    public List<StateToken> FieldTokens { get; }

    public int RoundNumber { get; private set; }

    public IReadOnlyDictionary<string, PropertyValue> Properties => properties;

    public PropertyValue? GetProperty(string key) =>
        !string.IsNullOrWhiteSpace(key) && properties.TryGetValue(key.Trim(), out var value) ? value : (PropertyValue?)null;

    public bool TryGetProperty(string key, out PropertyValue value)
    {
        if (!string.IsNullOrWhiteSpace(key) && properties.TryGetValue(key.Trim(), out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    public void SetProperty(string key, PropertyValue value)
    {
        properties[RulesetDefinition.RequireId(key, nameof(key))] = value;
    }

    public bool ClearProperty(string key)
    {
        return properties.Remove(RulesetDefinition.RequireId(key, nameof(key)));
    }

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

    /// <summary>
    /// Finds the combatant with the given id (trimmed, case-insensitive) and returns its canonical state, or
    /// <see langword="null"/> when the id is blank or not a combatant of this battle.
    /// </summary>
    internal CombatantState? FindCombatant(string? id)
    {
        return !string.IsNullOrWhiteSpace(id) && combatants.TryGetValue(id.Trim(), out var combatant)
            ? combatant
            : null;
    }

    /// <summary>
    /// Finds the side with the given id (trimmed, case-insensitive) and returns its canonical state, or
    /// <see langword="null"/> when the id is blank or not a side of this battle.
    /// </summary>
    internal BattleSideState? FindSide(string? id)
    {
        return !string.IsNullOrWhiteSpace(id) && sides.TryGetValue(id.Trim(), out var side)
            ? side
            : null;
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
            RoundNumber,
            properties);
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
    private readonly Dictionary<string, PropertyValue> properties;

    public BattleSideState(string id, string activeCombatantId, IReadOnlyDictionary<string, PropertyValue>? properties = null)
    {
        Id = id;
        ActiveCombatantId = activeCombatantId;
        this.properties = PropertyBag.CopyMutable(properties, nameof(properties));
    }

    public string Id { get; }

    public string ActiveCombatantId { get; internal set; }

    public List<StateToken> Tokens { get; } = [];

    public IReadOnlyDictionary<string, PropertyValue> Properties => properties;

    public PropertyValue? GetProperty(string key) =>
        !string.IsNullOrWhiteSpace(key) && properties.TryGetValue(key.Trim(), out var value) ? value : (PropertyValue?)null;

    public bool TryGetProperty(string key, out PropertyValue value)
    {
        if (!string.IsNullOrWhiteSpace(key) && properties.TryGetValue(key.Trim(), out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    public void SetProperty(string key, PropertyValue value)
    {
        properties[RulesetDefinition.RequireId(key, nameof(key))] = value;
    }

    public bool ClearProperty(string key)
    {
        return properties.Remove(RulesetDefinition.RequireId(key, nameof(key)));
    }

    public bool HasToken(string tokenId) => Tokens.Any(x => string.Equals(x.Id, tokenId, StringComparison.OrdinalIgnoreCase));

    public BattleSideState Clone()
    {
        var clone = new BattleSideState(Id, ActiveCombatantId, properties);
        clone.Tokens.AddRange(Tokens.Select(x => x.Clone()));
        return clone;
    }
}

public sealed class StateToken
{
    private readonly Dictionary<string, PropertyValue> properties;

    public StateToken(
        string id,
        int stacks = 1,
        int? duration = null,
        string? sourceOwnerId = null,
        IReadOnlyDictionary<string, PropertyValue>? properties = null)
    {
        Id = RulesetDefinition.RequireId(id, nameof(id));
        Stacks = Math.Max(1, stacks);
        Duration = duration;
        SourceOwnerId = string.IsNullOrWhiteSpace(sourceOwnerId) ? null : sourceOwnerId.Trim();
        this.properties = PropertyBag.CopyMutable(properties, nameof(properties));
    }

    public string Id { get; }

    public int Stacks { get; set; }

    public int? Duration { get; set; }

    public string? SourceOwnerId { get; private set; }

    public int RoundsActive { get; private set; }

    public IReadOnlyDictionary<string, PropertyValue> Properties => properties;

    public PropertyValue? GetProperty(string key) =>
        !string.IsNullOrWhiteSpace(key) && properties.TryGetValue(key.Trim(), out var value) ? value : (PropertyValue?)null;

    public bool TryGetProperty(string key, out PropertyValue value)
    {
        if (!string.IsNullOrWhiteSpace(key) && properties.TryGetValue(key.Trim(), out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    public void SetProperty(string key, PropertyValue value)
    {
        properties[RulesetDefinition.RequireId(key, nameof(key))] = value;
    }

    public bool ClearProperty(string key)
    {
        return properties.Remove(RulesetDefinition.RequireId(key, nameof(key)));
    }

    public StateToken Clone() => new(Id, Stacks, Duration, SourceOwnerId, properties) { RoundsActive = RoundsActive };

    public void Tick()
    {
        RoundsActive++;
    }

    public bool HasExpired => Duration is { } duration && RoundsActive >= duration;

    internal static StateToken AddOrStack(List<StateToken> list, StateToken token, int? maxStacks = null)
    {
        int? effectiveCap = maxStacks is { } cap ? Math.Max(1, cap) : null;
        var existing = list.FirstOrDefault(x => string.Equals(x.Id, token.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            if (effectiveCap is { } initialCap)
            {
                token.Stacks = Math.Min(token.Stacks, initialCap);
            }

            list.Add(token);
            return token;
        }

        var combinedStacks = (long)existing.Stacks + token.Stacks;
        existing.Stacks = (int)Math.Clamp(combinedStacks, 1L, effectiveCap ?? int.MaxValue);
        if (token.Duration is not null)
        {
            existing.Duration = token.Duration;
        }

        if (token.SourceOwnerId is not null)
        {
            existing.SourceOwnerId = token.SourceOwnerId;
        }

        foreach (var (key, value) in token.Properties)
        {
            existing.SetProperty(key, value);
        }

        return existing;
    }
}
