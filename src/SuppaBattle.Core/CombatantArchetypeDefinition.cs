namespace SuppaBattle.Core;

public sealed record CombatantArchetypeDefinition(
    string Id,
    string DisplayName,
    IReadOnlyList<string> AffinityIds,
    IReadOnlyDictionary<string, int> Stats,
    IReadOnlyList<string> TechniqueIds,
    IReadOnlyDictionary<string, string> TraitsBySlot,
    string? PortraitAssetId = null)
{
    private readonly IReadOnlyDictionary<string, int>? baseStats;
    private readonly IReadOnlyList<string>? techniquePoolIds;
    private readonly IReadOnlyDictionary<string, PropertyValue> properties = PropertyBag.Empty;

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, PropertyValue> Properties
    {
        get => properties;
        init => properties = PropertyBag.CopyReadOnly(value, nameof(Properties));
    }

    public IReadOnlyDictionary<string, int> BaseStats
    {
        get => baseStats ?? Stats;
        init => baseStats = value;
    }

    public bool HasExplicitBaseStats => baseStats is not null;

    public IReadOnlyList<CombatantPresetDefinition> Presets { get; init; } = [];

    public IReadOnlyList<string> TechniquePoolIds
    {
        get => techniquePoolIds ?? TechniqueIds;
        init => techniquePoolIds = value;
    }

    public bool HasExplicitTechniquePoolIds => techniquePoolIds is not null;

    public int GetMaxHealth(string healthStatId)
    {
        return Stats.TryGetValue(healthStatId, out var value)
            ? value
            : throw new InvalidOperationException($"Archetype '{Id}' does not define health stat '{healthStatId}'.");
    }

    public string GetDisplayName(string? locale)
    {
        return LocalizedDisplayName.Resolve(DisplayNames, locale, DisplayName, Id);
    }
}

public sealed record CombatantPresetDefinition(
    string Id,
    string DisplayName,
    IReadOnlyList<string> TechniqueIds)
{
    private readonly IReadOnlyDictionary<string, string> traitsBySlot =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string? StatProfileId { get; init; }

    public int? Level { get; init; }

    public IReadOnlyDictionary<string, int> IndividualValues { get; init; } =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, int> EffortValues { get; init; } =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> TraitsBySlot
    {
        get => traitsBySlot;
        init => traitsBySlot = CopyStringMap(value, nameof(TraitsBySlot));
    }

    public int GetIndividualValue(string statId, int fallback)
    {
        return IndividualValues.TryGetValue(statId, out var value) ? value : fallback;
    }

    public int GetEffortValue(string statId)
    {
        return EffortValues.TryGetValue(statId, out var value) ? value : 0;
    }

    public string GetDisplayName(string? locale)
    {
        return LocalizedDisplayName.Resolve(DisplayNames, locale, DisplayName, Id);
    }

    private static IReadOnlyDictionary<string, string> CopyStringMap(
        IReadOnlyDictionary<string, string>? source,
        string paramName)
    {
        if (source is null || source.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var copy = new Dictionary<string, string>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            if (!copy.TryAdd(key, value))
            {
                throw new ArgumentException($"Duplicate key '{key}' in {paramName}.", paramName);
            }
        }

        return copy;
    }
}
