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

    public bool DealsDamage => Power > 0 && !string.Equals(CategoryId, "utility", StringComparison.OrdinalIgnoreCase);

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
