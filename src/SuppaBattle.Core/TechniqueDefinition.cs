namespace SuppaBattle.Core;

public sealed class TechniqueDefinition
{
    private readonly IReadOnlyDictionary<string, PropertyValue> properties = PropertyBag.Empty;

    public TechniqueDefinition(string id)
    {
        Id = RulesetDefinition.RequireId(id, nameof(id));
    }

    public string Id { get; }

    public string DisplayName { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Descriptions { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string? AffinityId { get; init; }

    public IReadOnlyDictionary<string, decimal> AffinityMultiplierOverrides { get; init; } =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

    public bool CheckAffinityImmunity { get; init; }

    public string CategoryId { get; init; } = "default";

    public int Power { get; init; }

    public int Accuracy { get; init; } = 100;

    public bool BypassAccuracyCheck { get; init; }

    public int Priority { get; init; }

    public int ResourceCost { get; init; } = 1;

    public int? BaseResource { get; init; }

    public TargetPolicy Targeting { get; init; } = TargetPolicy.Opponent;

    public IReadOnlyCollection<string> Tags { get; init; } = [];

    public AiHintDefinition AiHints { get; init; } = AiHintDefinition.None;

    public IReadOnlyList<EffectAtom> Effects { get; init; } = [];

    public IReadOnlyDictionary<string, PropertyValue> Properties
    {
        get => properties;
        init => properties = PropertyBag.CopyReadOnly(value, nameof(Properties));
    }

    /// <summary>
    /// Whether the technique deals base-power damage: a positive declared <see cref="Power"/> outside the
    /// <c>utility</c> category. Gates the power-damage step and non-damaging affinity immunity.
    /// </summary>
    public bool DealsDamage => PowerDamageGate.PowerOpensDamageGate(Power, CategoryId);

    /// <summary>
    /// Whether the technique, as declared, can damage the opposing side's active combatant. True when it deals
    /// base-power damage (<see cref="DealsDamage"/>, or base power granted at runtime by one of its own
    /// <see cref="AtomKind.ModifyBasePower"/> effects in <see cref="EffectPhase.BeforeAction"/> or
    /// <see cref="EffectPhase.BeforeAccuracy"/> outside the <c>utility</c> category) aimed at a target other than
    /// its user, or when one of its own <see cref="AtomKind.DealDamage"/> / <see cref="AtomKind.DamageAndFailAction"/>
    /// effects aims at <see cref="ActorSelector.OpponentActive"/>, or at <see cref="ActorSelector.Target"/> while the
    /// technique does not target its user (<see cref="TargetPolicy.Self"/>). Damage to the user, its side or team, and
    /// damage aimed at a side selector does not count.
    /// Derived from declared data only: guards, chances and formula values are not evaluated,
    /// <see cref="AtomKind.InvokeScript"/> bodies and base power granted by traits or tokens are not inspected, and
    /// <see cref="TargetPolicy.AnyCombatant"/> is assumed to aim at the opponent. A declared
    /// <see cref="AtomKind.ModifyBasePower"/> never clears the signal, even when it lowers a positive declared power to
    /// zero. Unlike <see cref="DealsDamage"/> it has no effect on battle resolution; hosts can read it, for example, to
    /// pick presentation for techniques.
    /// </summary>
    public bool StrikesOpponent
    {
        get
        {
            var targetsOpponent = Targeting != TargetPolicy.Self;
            if (targetsOpponent && (DealsDamage || (!PowerDamageGate.CategoryExcludesPowerDamage(CategoryId) && Effects.Any(IsEarlyBasePowerGrant))))
            {
                return true;
            }

            return Effects.Any(effect =>
                effect.Kind is AtomKind.DealDamage or AtomKind.DamageAndFailAction &&
                (effect.Target == ActorSelector.OpponentActive ||
                 (targetsOpponent && effect.Target == ActorSelector.Target)));
        }
    }

    // Only base power granted before the engine evaluates its power-damage gate can make a technique without declared
    // power run the power-damage step.
    private static bool IsEarlyBasePowerGrant(EffectAtom effect)
    {
        return effect.Kind == AtomKind.ModifyBasePower && PowerDamageGate.RunsBeforePowerDamageGate(effect.Phase);
    }

    public string GetDisplayName(string? locale)
    {
        return LocalizedDisplayName.Resolve(DisplayNames, locale, DisplayName, Id);
    }

    public string GetDescription(string? locale)
    {
        if (!string.IsNullOrWhiteSpace(locale))
        {
            if (Descriptions.TryGetValue(locale, out var exact) && !string.IsNullOrWhiteSpace(exact))
            {
                return exact;
            }

            var neutral = locale.Split('-', '_')[0];
            if (Descriptions.TryGetValue(neutral, out var neutralDescription) && !string.IsNullOrWhiteSpace(neutralDescription))
            {
                return neutralDescription;
            }
        }

        return Descriptions.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english)
            ? english
            : string.Empty;
    }
}

public sealed class AiHintDefinition
{
    public static AiHintDefinition None { get; } = new();

    public AiHintDefinition(
        IReadOnlyCollection<string>? roles = null,
        IReadOnlyDictionary<string, decimal>? weights = null)
    {
        Roles = (roles ?? [])
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Weights = new Dictionary<string, decimal>(weights ?? new Dictionary<string, decimal>(), StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<string> Roles { get; }

    public IReadOnlyDictionary<string, decimal> Weights { get; }

    public bool HasRole(string role)
    {
        return Roles.Contains(role, StringComparer.OrdinalIgnoreCase);
    }

    public decimal GetWeight(string key)
    {
        return Weights.TryGetValue(key, out var value) ? value : 0m;
    }
}

public enum TargetPolicy
{
    Opponent,
    Self,
    OpposingSide,
    AnyCombatant,
}

public sealed class TokenDefinition
{
    private readonly IReadOnlyDictionary<string, PropertyValue> properties = PropertyBag.Empty;

    public TokenDefinition(string id, TokenScope scope)
    {
        Id = RulesetDefinition.RequireId(id, nameof(id));
        Scope = scope;
    }

    public string Id { get; }

    public TokenScope Scope { get; }

    public IReadOnlyCollection<string> Tags { get; init; } = [];

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<EffectAtom> Effects { get; init; } = [];

    public IReadOnlyDictionary<string, PropertyValue> Properties
    {
        get => properties;
        init => properties = PropertyBag.CopyReadOnly(value, nameof(Properties));
    }

    public bool TickWhileBenched { get; init; }

    public bool ClearOnSwitchOut { get; init; }

    public int? MaxStacks { get; init; }

    public string? ExclusiveTag { get; init; }

    public string GetDisplayName(string? locale)
    {
        return LocalizedDisplayName.Resolve(DisplayNames, locale, string.Empty, Id);
    }
}

public sealed class TraitSlotDefinition
{
    public TraitSlotDefinition(string id)
    {
        Id = RulesetDefinition.RequireId(id, nameof(id));
    }

    public string Id { get; }

    public IReadOnlyCollection<string> Tags { get; init; } = [];

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string GetDisplayName(string? locale)
    {
        return LocalizedDisplayName.Resolve(DisplayNames, locale, string.Empty, Id);
    }
}

public sealed class TraitDefinition
{
    private readonly IReadOnlyDictionary<string, PropertyValue> properties = PropertyBag.Empty;

    public TraitDefinition(string id, string slotId)
    {
        Id = RulesetDefinition.RequireId(id, nameof(id));
        SlotId = RulesetDefinition.RequireId(slotId, nameof(slotId));
    }

    public string Id { get; }

    public string SlotId { get; }

    public IReadOnlyCollection<string> Tags { get; init; } = [];

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<EffectAtom> Effects { get; init; } = [];

    public IReadOnlyDictionary<string, PropertyValue> Properties
    {
        get => properties;
        init => properties = PropertyBag.CopyReadOnly(value, nameof(Properties));
    }

    public string GetDisplayName(string? locale)
    {
        return LocalizedDisplayName.Resolve(DisplayNames, locale, string.Empty, Id);
    }
}

public enum TokenScope
{
    Combatant,
    Side,
    Field,
    Battle,
}
