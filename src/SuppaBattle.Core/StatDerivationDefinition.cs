namespace SuppaBattle.Core;

public sealed record StatDerivationDefinition(
    string LevelStatId,
    int DefaultLevel,
    int DefaultIndividualValue,
    int EffortDivisor,
    int ScaleDivisor,
    int HealthLevelBonus,
    int OtherStatBonus)
{
    public static StatDerivationDefinition Scaled(
        string levelStatId,
        int defaultLevel = 50,
        int defaultIndividualValue = 0,
        int effortDivisor = 4,
        int scaleDivisor = 100,
        int healthLevelBonus = 10,
        int otherStatBonus = 5)
    {
        return new StatDerivationDefinition(
            RulesetDefinition.RequireId(levelStatId, nameof(levelStatId)),
            Math.Max(1, defaultLevel),
            Math.Max(0, defaultIndividualValue),
            Math.Max(1, effortDivisor),
            Math.Max(1, scaleDivisor),
            healthLevelBonus,
            otherStatBonus);
    }

    public IReadOnlyDictionary<string, int> DeriveStats(
        StatSchema statSchema,
        CombatantArchetypeDefinition archetype,
        CombatantPresetDefinition preset,
        StatProfileDefinition? profile)
    {
        var level = preset.Level ?? DefaultLevel;
        var stats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [LevelStatId] = level,
        };

        foreach (var (statId, baseValue) in archetype.BaseStats)
        {
            stats[statId] = string.Equals(statId, statSchema.Health, StringComparison.OrdinalIgnoreCase)
                ? DeriveHealth(baseValue, level, preset.GetIndividualValue(statId, DefaultIndividualValue), preset.GetEffortValue(statId))
                : DeriveOther(statId, baseValue, level, preset.GetIndividualValue(statId, DefaultIndividualValue), preset.GetEffortValue(statId), profile);
        }

        return stats;
    }

    private int DeriveHealth(int baseValue, int level, int individualValue, int effortValue)
    {
        if (baseValue <= 0)
        {
            return 1;
        }

        return CalculateScaled(baseValue, level, individualValue, effortValue) + level + HealthLevelBonus;
    }

    private int DeriveOther(
        string statId,
        int baseValue,
        int level,
        int individualValue,
        int effortValue,
        StatProfileDefinition? profile)
    {
        var raw = CalculateScaled(baseValue, level, individualValue, effortValue) + OtherStatBonus;
        var multiplier = profile?.GetMultiplier(statId) ?? 1m;
        return Math.Max(1, (int)Math.Floor(raw * multiplier));
    }

    private int CalculateScaled(int baseValue, int level, int individualValue, int effortValue)
    {
        return (2 * baseValue + individualValue + effortValue / EffortDivisor) * level / ScaleDivisor;
    }
}

public sealed record StatProfileDefinition(string Id)
{
    private readonly IReadOnlyDictionary<string, string> displayNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, PropertyValue> properties = PropertyBag.Empty;

    public IReadOnlyDictionary<string, string> DisplayNames
    {
        get => displayNames;
        init => displayNames = CopyStringMap(value, nameof(DisplayNames));
    }

    public IReadOnlyDictionary<string, decimal> StatMultipliers { get; init; } =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, PropertyValue> Properties
    {
        get => properties;
        init => properties = PropertyBag.CopyReadOnly(value, nameof(Properties));
    }

    public decimal GetMultiplier(string statId)
    {
        return StatMultipliers.TryGetValue(statId, out var multiplier) ? multiplier : 1m;
    }

    public string GetDisplayName(string? locale)
    {
        return LocalizedDisplayName.Resolve(DisplayNames, locale, string.Empty, Id);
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
