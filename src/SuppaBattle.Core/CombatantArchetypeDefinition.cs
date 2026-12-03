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

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, int> BaseStats
    {
        get => baseStats ?? Stats;
        init => baseStats = value;
    }

    public IReadOnlyList<CombatantPresetDefinition> Presets { get; init; } = [];

    public IReadOnlyList<string> TechniquePoolIds
    {
        get => techniquePoolIds ?? TechniqueIds;
        init => techniquePoolIds = value;
    }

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
    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string? StatProfileId { get; init; }

    public int? Level { get; init; }

    public IReadOnlyDictionary<string, int> IndividualValues { get; init; } =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, int> EffortValues { get; init; } =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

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
}
