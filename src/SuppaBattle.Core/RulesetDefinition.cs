namespace SuppaBattle.Core;

public sealed class RulesetDefinition
{
    private readonly Dictionary<string, AffinityDefinition> affinities;
    private readonly Dictionary<string, TokenDefinition> tokens;
    private readonly Dictionary<string, TraitSlotDefinition> traitSlots;
    private readonly Dictionary<string, TraitDefinition> traits;
    private readonly Dictionary<string, TechniqueDefinition> techniques;
    private readonly Dictionary<string, CombatantArchetypeDefinition> combatantArchetypes;
    private readonly Dictionary<string, StatProfileDefinition> statProfiles;
    private readonly RulesetScriptHook[] scriptHooks;

    public RulesetDefinition(
        string id,
        IReadOnlyCollection<AffinityDefinition>? affinities = null,
        AffinityChart? affinityChart = null,
        StatSchema? statSchema = null,
        DamageModel? damageModel = null,
        StatDerivationDefinition? statDerivation = null,
        IReadOnlyCollection<StatProfileDefinition>? statProfiles = null,
        IReadOnlyCollection<TraitSlotDefinition>? traitSlots = null,
        IReadOnlyCollection<TokenDefinition>? tokens = null,
        IReadOnlyCollection<TraitDefinition>? traits = null,
        IReadOnlyCollection<TechniqueDefinition>? techniques = null,
        IReadOnlyCollection<CombatantArchetypeDefinition>? combatantArchetypes = null,
        ResourceExhaustionPolicy? resourceExhaustion = null,
        SwitchOutCleanupPolicy? switchOutCleanup = null,
        IReadOnlyCollection<RulesetScriptHook>? scriptHooks = null)
    {
        Id = RequireId(id, nameof(id));
        this.affinities = (affinities ?? []).ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        AffinityChart = affinityChart ?? new AffinityChart();
        StatSchema = statSchema ?? StatSchema.Default;
        DamageModel = damageModel ?? DamageModel.PowerPlusStatDelta();
        StatDerivation = statDerivation;
        ResourceExhaustion = resourceExhaustion ?? new ResourceExhaustionPolicy();
        SwitchOutCleanup = switchOutCleanup ?? SwitchOutCleanupPolicy.Default;
        this.statProfiles = (statProfiles ?? []).ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        this.traitSlots = (traitSlots ?? []).ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        this.tokens = (tokens ?? []).ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        this.traits = (traits ?? []).ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        this.techniques = (techniques ?? []).ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        this.combatantArchetypes = (combatantArchetypes ?? []).ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        this.scriptHooks = OrderScriptHooks(scriptHooks);
        CustomEffectRuntimeBinding = FindCustomEffectRuntimeBinding();
    }

    public string Id { get; }

    public IReadOnlyCollection<AffinityDefinition> Affinities => affinities.Values.ToArray();

    public AffinityChart AffinityChart { get; }

    public StatSchema StatSchema { get; }

    public DamageModel DamageModel { get; }

    public StatDerivationDefinition? StatDerivation { get; }

    public ResourceExhaustionPolicy ResourceExhaustion { get; }

    public SwitchOutCleanupPolicy SwitchOutCleanup { get; }

    public IReadOnlyCollection<StatProfileDefinition> StatProfiles => statProfiles.Values.ToArray();

    public IReadOnlyCollection<TokenDefinition> Tokens => tokens.Values.ToArray();

    public IReadOnlyCollection<TraitSlotDefinition> TraitSlots => traitSlots.Values.ToArray();

    public IReadOnlyCollection<TraitDefinition> Traits => traits.Values.ToArray();

    public IReadOnlyCollection<TechniqueDefinition> Techniques => techniques.Values.ToArray();

    public IReadOnlyCollection<CombatantArchetypeDefinition> CombatantArchetypes => combatantArchetypes.Values.ToArray();

    /// <summary>
    /// Ruleset-wide script hooks in canonical id order (<see cref="StringComparer.OrdinalIgnoreCase"/>, then
    /// <see cref="StringComparer.Ordinal"/>). Ids are unique case-insensitively.
    /// </summary>
    public IReadOnlyList<RulesetScriptHook> ScriptHooks => scriptHooks;

    /// <summary>
    /// <see langword="true"/> when any technique, trait or token carries an <see cref="AtomKind.InvokeScript"/> atom
    /// or <see cref="ScriptHooks"/> is not empty. Such rulesets cannot be played correctly without an
    /// <see cref="ICustomEffectRuntime"/>, so <see cref="BattleEngine"/> refuses to run them without one; pass
    /// <see cref="NoOpCustomEffectRuntime.Instance"/> to skip their scripts on purpose. Derived once at construction
    /// from the (already composed and patched) definitions.
    /// </summary>
    public bool RequiresCustomEffectRuntime => CustomEffectRuntimeBinding is not null;

    /// <summary>
    /// Describes the first script binding found (e.g. <c>technique 'zap'</c>), checking techniques, traits, tokens and
    /// then ruleset hooks, each in case-insensitive id order; <see langword="null"/> when there is none.
    /// </summary>
    internal string? CustomEffectRuntimeBinding { get; }

    private string? FindCustomEffectRuntimeBinding()
    {
        static string? First<T>(string kind, IEnumerable<T> definitions, Func<T, string> id, Func<T, IReadOnlyList<EffectAtom>> effects)
        {
            var match = definitions
                .Where(x => effects(x).Any(atom => atom.Kind == AtomKind.InvokeScript))
                .Select(id)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x, StringComparer.Ordinal)
                .FirstOrDefault();
            return match is null ? null : $"{kind} '{match}'";
        }

        return First("technique", techniques.Values, x => x.Id, x => x.Effects)
               ?? First("trait", traits.Values, x => x.Id, x => x.Effects)
               ?? First("token", tokens.Values, x => x.Id, x => x.Effects)
               ?? (scriptHooks.Length > 0 ? $"ruleset script hook '{scriptHooks[0].Id}'" : null);
    }

    private static RulesetScriptHook[] OrderScriptHooks(IReadOnlyCollection<RulesetScriptHook>? hooks)
    {
        if (hooks is null || hooks.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hook in hooks)
        {
            ArgumentNullException.ThrowIfNull(hook, nameof(hooks));
            if (!seen.Add(hook.Id))
            {
                throw new ArgumentException($"Duplicate ruleset script hook id '{hook.Id}'.", nameof(hooks));
            }
        }

        return hooks
            .OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public TechniqueDefinition GetTechnique(string id)
    {
        if (techniques.TryGetValue(id, out var technique))
        {
            return technique;
        }

        throw new InvalidOperationException($"Technique '{id}' is not registered.");
    }

    public bool TryGetTechnique(string id, out TechniqueDefinition technique)
    {
        return techniques.TryGetValue(id, out technique!);
    }

    public TokenDefinition? FindToken(string id)
    {
        return tokens.TryGetValue(id, out var token) ? token : null;
    }

    public TraitDefinition? FindTrait(string id)
    {
        return traits.TryGetValue(id, out var trait) ? trait : null;
    }

    public TraitSlotDefinition GetTraitSlot(string id)
    {
        if (traitSlots.TryGetValue(id, out var slot))
        {
            return slot;
        }

        throw new InvalidOperationException($"Trait slot '{id}' is not registered.");
    }

    public TraitSlotDefinition? FindTraitSlot(string id)
    {
        return traitSlots.TryGetValue(id, out var slot) ? slot : null;
    }

    public AffinityDefinition? FindAffinity(string id)
    {
        return affinities.TryGetValue(id, out var affinity) ? affinity : null;
    }

    public CombatantArchetypeDefinition GetCombatantArchetype(string id)
    {
        if (combatantArchetypes.TryGetValue(id, out var archetype))
        {
            return archetype;
        }

        throw new InvalidOperationException($"Combatant archetype '{id}' is not registered.");
    }

    public CombatantArchetypeDefinition? FindCombatantArchetype(string id)
    {
        return combatantArchetypes.TryGetValue(id, out var archetype) ? archetype : null;
    }

    public StatProfileDefinition? FindStatProfile(string id)
    {
        return statProfiles.TryGetValue(id, out var profile) ? profile : null;
    }

    public CombatantState CreateCombatant(string id, string sideId, string archetypeId)
    {
        var archetype = GetCombatantArchetype(archetypeId);
        return CreateCombatant(id, sideId, archetype, archetype.Stats, archetype.TechniqueIds, archetype.TraitsBySlot);
    }

    public CombatantState CreateCombatant(
        string id,
        string sideId,
        string archetypeId,
        IReadOnlyList<string> selectedTechniqueIds)
    {
        var archetype = GetCombatantArchetype(archetypeId);
        return CreateCombatant(
            id,
            sideId,
            archetype,
            archetype.Stats,
            ResolveSelectedTechniqueIds(archetype, archetype.TechniqueIds, selectedTechniqueIds),
            archetype.TraitsBySlot);
    }

    public CombatantState CreateCombatant(string id, string sideId, string archetypeId, string presetId)
    {
        return CreateCombatant(id, sideId, archetypeId, presetId, levelOverride: null);
    }

    public CombatantState CreateCombatant(string id, string sideId, string archetypeId, string presetId, int? levelOverride)
    {
        return CreateCombatant(id, sideId, archetypeId, presetId, levelOverride, selectedTechniqueIds: null);
    }

    public CombatantState CreateCombatant(
        string id,
        string sideId,
        string archetypeId,
        string presetId,
        int? levelOverride,
        IReadOnlyList<string>? selectedTechniqueIds)
    {
        var archetype = GetCombatantArchetype(archetypeId);
        var preset = archetype.Presets.FirstOrDefault(x => string.Equals(x.Id, presetId, StringComparison.OrdinalIgnoreCase))
                     ?? throw new InvalidOperationException($"Combatant archetype '{archetypeId}' does not define preset '{presetId}'.");
        if (levelOverride is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(levelOverride), "Level override must be at least 1.");
        }

        var effectivePreset = levelOverride is { } level
            ? preset with { Level = level }
            : preset;
        var stats = StatDerivation is null
            ? archetype.Stats
            : StatDerivation.DeriveStats(
                StatSchema,
                archetype,
                effectivePreset,
                effectivePreset.StatProfileId is null ? null : FindStatProfile(effectivePreset.StatProfileId));

        return CreateCombatant(
            id,
            sideId,
            archetype,
            stats,
            ResolveSelectedTechniqueIds(archetype, effectivePreset.TechniqueIds, selectedTechniqueIds),
            ResolveTraitsBySlot(archetype, effectivePreset));
    }

    private static IReadOnlyDictionary<string, string> ResolveTraitsBySlot(
        CombatantArchetypeDefinition archetype,
        CombatantPresetDefinition preset)
    {
        if (preset.TraitsBySlot.Count == 0)
        {
            return archetype.TraitsBySlot;
        }

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (slotId, traitId) in archetype.TraitsBySlot)
        {
            merged[slotId] = traitId;
        }

        foreach (var (slotId, traitId) in preset.TraitsBySlot)
        {
            merged[slotId] = traitId;
        }

        return merged;
    }

    private IReadOnlyList<string> ResolveSelectedTechniqueIds(
        CombatantArchetypeDefinition archetype,
        IReadOnlyList<string> defaultTechniqueIds,
        IReadOnlyList<string>? selectedTechniqueIds)
    {
        if (selectedTechniqueIds is null)
        {
            return defaultTechniqueIds;
        }

        var selected = selectedTechniqueIds
            .Select(x => RequireId(x, nameof(selectedTechniqueIds)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (selected.Length == 0)
        {
            throw new InvalidOperationException($"Combatant archetype '{archetype.Id}' needs at least one selected technique.");
        }

        var pool = archetype.TechniquePoolIds.Count > 0
            ? archetype.TechniquePoolIds
            : defaultTechniqueIds;
        var poolIds = pool.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var techniqueId in selected)
        {
            if (!poolIds.Contains(techniqueId))
            {
                throw new InvalidOperationException($"Technique '{techniqueId}' is not in combatant archetype '{archetype.Id}' technique pool.");
            }

            if (!techniques.ContainsKey(techniqueId))
            {
                throw new InvalidOperationException($"Technique '{techniqueId}' is not registered.");
            }
        }

        return selected;
    }

    private CombatantState CreateCombatant(
        string id,
        string sideId,
        CombatantArchetypeDefinition archetype,
        IReadOnlyDictionary<string, int> stats,
        IReadOnlyList<string> techniqueIds,
        IReadOnlyDictionary<string, string> traitsBySlot)
    {
        var techniqueResources = techniqueIds
            .Select(techniqueId => techniques.TryGetValue(techniqueId, out var technique) && technique.BaseResource is { } resource
                ? new KeyValuePair<string, int>(techniqueId, Math.Max(0, resource))
                : (KeyValuePair<string, int>?)null)
            .OfType<KeyValuePair<string, int>>()
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);

        return new CombatantState(
            id,
            archetype.Id,
            archetype.DisplayName,
            sideId,
            archetype.AffinityIds,
            stats,
            GetMaxHealth(archetype, stats),
            techniqueIds,
            traitsBySlot,
            archetype.TechniquePoolIds,
            techniqueResources);
    }

    private int GetMaxHealth(CombatantArchetypeDefinition archetype, IReadOnlyDictionary<string, int> stats)
    {
        return stats.TryGetValue(StatSchema.Health, out var value)
            ? value
            : throw new InvalidOperationException($"Archetype '{archetype.Id}' does not define health stat '{StatSchema.Health}'.");
    }

    internal decimal GetAffinityMultiplier(
        string? attackAffinityId,
        IReadOnlyCollection<string> defenderAffinityIds,
        IReadOnlyDictionary<string, decimal>? overrides = null)
    {
        return GetAffinityMultiplierBreakdown(attackAffinityId, defenderAffinityIds, overrides).Multiplier;
    }

    internal AffinityMultiplierBreakdown GetAffinityMultiplierBreakdown(
        string? attackAffinityId,
        IReadOnlyCollection<string> defenderAffinityIds,
        IReadOnlyDictionary<string, decimal>? overrides = null)
    {
        if (string.IsNullOrWhiteSpace(attackAffinityId))
        {
            return AffinityMultiplierBreakdown.Neutral;
        }

        return AffinityChart.GetMultiplierBreakdown(attackAffinityId, defenderAffinityIds, overrides);
    }

    internal static string RequireId(string id, string paramName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Identifier cannot be empty.", paramName);
        }

        return id.Trim();
    }
}

public sealed record AffinityDefinition(string Id, IReadOnlyCollection<string>? Tags = null)
{
    public IReadOnlyCollection<string> Tags { get; init; } = Tags?.ToArray() ?? [];

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public string GetDisplayName(string? locale)
    {
        return LocalizedDisplayName.Resolve(DisplayNames, locale, string.Empty, Id);
    }
}

public sealed record AffinityMultiplierBreakdown(
    decimal Multiplier,
    IReadOnlyList<AffinityMultiplierFactor> Factors)
{
    public static AffinityMultiplierBreakdown Neutral { get; } = new(1m, []);
}

public sealed record AffinityMultiplierFactor(
    string DefenderAffinityId,
    decimal Multiplier);

public sealed class AffinityChart
{
    private readonly Dictionary<(string Attack, string Defense), decimal> multipliers = new();

    public AffinityChart()
    {
    }

    public AffinityChart(IReadOnlyDictionary<string, IReadOnlyDictionary<string, decimal>> values)
    {
        foreach (var (attack, row) in values)
        {
            foreach (var (defense, multiplier) in row)
            {
                Set(attack, defense, multiplier);
            }
        }
    }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, decimal>> Values =>
        multipliers
            .GroupBy(x => x.Key.Attack, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<string, decimal>)g.ToDictionary(x => x.Key.Defense, x => x.Value, StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

    public void Set(string attackAffinityId, string defenseAffinityId, decimal multiplier)
    {
        multipliers[(Normalize(attackAffinityId), Normalize(defenseAffinityId))] = multiplier;
    }

    public decimal GetMultiplier(string attackAffinityId, IReadOnlyCollection<string> defenseAffinityIds)
    {
        return GetMultiplier(attackAffinityId, defenseAffinityIds, overrides: null);
    }

    public decimal GetMultiplier(
        string attackAffinityId,
        IReadOnlyCollection<string> defenseAffinityIds,
        IReadOnlyDictionary<string, decimal>? overrides)
    {
        return GetMultiplierBreakdown(attackAffinityId, defenseAffinityIds, overrides).Multiplier;
    }

    public AffinityMultiplierBreakdown GetMultiplierBreakdown(
        string attackAffinityId,
        IReadOnlyCollection<string> defenseAffinityIds,
        IReadOnlyDictionary<string, decimal>? overrides = null)
    {
        var product = 1m;
        var factors = new List<AffinityMultiplierFactor>();
        var attack = Normalize(attackAffinityId);
        foreach (var defenseAffinityId in defenseAffinityIds)
        {
            if (TryGetOverride(overrides, defenseAffinityId, out var overrideMultiplier))
            {
                product *= overrideMultiplier;
                AddFactor(factors, defenseAffinityId, overrideMultiplier);
            }
            else if (multipliers.TryGetValue((attack, Normalize(defenseAffinityId)), out var multiplier))
            {
                product *= multiplier;
                AddFactor(factors, defenseAffinityId, multiplier);
            }
        }

        return new AffinityMultiplierBreakdown(product, factors);
    }

    private static void AddFactor(List<AffinityMultiplierFactor> factors, string defenseAffinityId, decimal multiplier)
    {
        if (multiplier != 1m)
        {
            factors.Add(new AffinityMultiplierFactor(defenseAffinityId, multiplier));
        }
    }

    private static bool TryGetOverride(
        IReadOnlyDictionary<string, decimal>? overrides,
        string defenseAffinityId,
        out decimal multiplier)
    {
        multiplier = 1m;
        if (overrides is null || overrides.Count == 0)
        {
            return false;
        }

        if (overrides.TryGetValue(defenseAffinityId, out multiplier))
        {
            return true;
        }

        var normalized = Normalize(defenseAffinityId);
        foreach (var (id, value) in overrides)
        {
            if (Normalize(id) == normalized)
            {
                multiplier = value;
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string id) => RulesetDefinition.RequireId(id, nameof(id)).ToLowerInvariant();
}

public sealed record ResourceExhaustionPolicy
{
    public ResourceExhaustionPolicy(string? fallbackTechniqueId = null)
    {
        FallbackTechniqueId = string.IsNullOrWhiteSpace(fallbackTechniqueId)
            ? null
            : RulesetDefinition.RequireId(fallbackTechniqueId, nameof(fallbackTechniqueId));
    }

    public string? FallbackTechniqueId { get; init; }
}

public sealed record SwitchOutCleanupPolicy(
    bool ResetStatStages = true,
    bool ClearMarkedTokens = true)
{
    public static SwitchOutCleanupPolicy Default { get; } = new();
}

public sealed record StatSchema(
    string Health,
    string Action,
    IReadOnlyDictionary<string, string> OffenseByCategory,
    IReadOnlyDictionary<string, string> DefenseByCategory)
{
    public static StatSchema Default { get; } = new(
        "health",
        "speed",
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["default"] = "attack" },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["default"] = "defense" });

    public IReadOnlyDictionary<string, string> OffenseByCategory { get; init; } =
        NormalizeMap(OffenseByCategory, nameof(OffenseByCategory));

    public IReadOnlyDictionary<string, string> DefenseByCategory { get; init; } =
        NormalizeMap(DefenseByCategory, nameof(DefenseByCategory));

    public string GetOffenseStat(string categoryId) => Resolve(OffenseByCategory, categoryId, "offense");

    public string GetDefenseStat(string categoryId) => Resolve(DefenseByCategory, categoryId, "defense");

    public bool Equals(StatSchema? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return string.Equals(Health, other.Health, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(Action, other.Action, StringComparison.OrdinalIgnoreCase) &&
               StatMapEquals(OffenseByCategory, other.OffenseByCategory) &&
               StatMapEquals(DefenseByCategory, other.DefenseByCategory);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Health, StringComparer.OrdinalIgnoreCase);
        hash.Add(Action, StringComparer.OrdinalIgnoreCase);
        AddStatMapHash(ref hash, OffenseByCategory);
        AddStatMapHash(ref hash, DefenseByCategory);
        return hash.ToHashCode();
    }

    private static IReadOnlyDictionary<string, string> NormalizeMap(
        IReadOnlyDictionary<string, string> map,
        string paramName)
    {
        ArgumentNullException.ThrowIfNull(map, paramName);
        var normalized = new Dictionary<string, string>(map.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in map)
        {
            if (!normalized.TryAdd(key, value))
            {
                throw new ArgumentException($"Duplicate category key '{key}' in stat schema.", paramName);
            }
        }

        return normalized;
    }

    private static bool StatMapEquals(
        IReadOnlyDictionary<string, string>? left,
        IReadOnlyDictionary<string, string>? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.Count != right.Count)
        {
            return false;
        }

        foreach (var (key, value) in left)
        {
            if (!right.TryGetValue(key, out var otherValue) ||
                !string.Equals(value, otherValue, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static void AddStatMapHash(ref HashCode hash, IReadOnlyDictionary<string, string>? map)
    {
        if (map is null)
        {
            return;
        }

        hash.Add(map.Count);
        foreach (var pair in map
                     .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase))
        {
            hash.Add(pair.Key, StringComparer.OrdinalIgnoreCase);
            hash.Add(pair.Value, StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string Resolve(IReadOnlyDictionary<string, string> map, string categoryId, string name)
    {
        if (map.TryGetValue(categoryId, out var stat))
        {
            return stat;
        }

        if (map.TryGetValue("default", out var fallback))
        {
            return fallback;
        }

        throw new InvalidOperationException($"No {name} stat is defined for category '{categoryId}'.");
    }
}

public sealed record DamageModel(
    string Kind,
    decimal CriticalMultiplier,
    decimal SameAffinityMultiplier = 1m,
    int DefaultLevel = 50,
    string? LevelStatId = null)
{
    public static IReadOnlyList<int> DefaultCriticalStageChances { get; } = [4, 12, 50, 100];

    private readonly IReadOnlyList<int> criticalStageChances = DefaultCriticalStageChances;

    public int DefaultCriticalStage { get; init; } = -1;

    public IReadOnlyList<int> CriticalStageChances
    {
        get => criticalStageChances;
        init => criticalStageChances = value is null || ReferenceEquals(value, DefaultCriticalStageChances)
            ? DefaultCriticalStageChances
            : value.ToArray();
    }

    public bool CriticalIgnoresUnfavorableStages { get; init; }

    public decimal? RandomDamageMin { get; init; }

    public decimal? RandomDamageMax { get; init; }

    public bool Equals(DamageModel? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return string.Equals(Kind, other.Kind, StringComparison.Ordinal) &&
               CriticalMultiplier == other.CriticalMultiplier &&
               SameAffinityMultiplier == other.SameAffinityMultiplier &&
               DefaultLevel == other.DefaultLevel &&
               string.Equals(LevelStatId, other.LevelStatId, StringComparison.Ordinal) &&
               DefaultCriticalStage == other.DefaultCriticalStage &&
               CriticalStageChances.SequenceEqual(other.CriticalStageChances) &&
               CriticalIgnoresUnfavorableStages == other.CriticalIgnoresUnfavorableStages &&
               RandomDamageMin == other.RandomDamageMin &&
               RandomDamageMax == other.RandomDamageMax;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind, StringComparer.Ordinal);
        hash.Add(CriticalMultiplier);
        hash.Add(SameAffinityMultiplier);
        hash.Add(DefaultLevel);
        hash.Add(LevelStatId, StringComparer.Ordinal);
        hash.Add(DefaultCriticalStage);
        foreach (var chance in CriticalStageChances)
        {
            hash.Add(chance);
        }

        hash.Add(CriticalIgnoresUnfavorableStages);
        hash.Add(RandomDamageMin);
        hash.Add(RandomDamageMax);
        return hash.ToHashCode();
    }

    public static DamageModel PowerPlusStatDelta(decimal criticalMultiplier = 1.5m)
    {
        return new DamageModel("powerPlusStatDelta", criticalMultiplier);
    }

    public static DamageModel LevelScaled(
        decimal criticalMultiplier = 1.5m,
        decimal sameAffinityMultiplier = 1.5m,
        int defaultLevel = 50,
        string? levelStatId = null)
    {
        return new DamageModel(
            "levelScaled",
            criticalMultiplier,
            sameAffinityMultiplier,
            defaultLevel,
            levelStatId);
    }
}

public sealed class RulesetBuilder
{
    private readonly string id;
    private readonly Dictionary<string, AffinityDefinition> affinities = new(StringComparer.OrdinalIgnoreCase);
    private readonly AffinityChart affinityChart = new();
    private readonly Dictionary<string, TokenDefinition> tokens = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TraitSlotDefinition> traitSlots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TraitDefinition> traits = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TechniqueDefinition> techniques = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CombatantArchetypeDefinition> combatantArchetypes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, StatProfileDefinition> statProfiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RulesetScriptHook> scriptHooks = new(StringComparer.OrdinalIgnoreCase);
    private StatSchema statSchema = StatSchema.Default;
    private DamageModel damageModel = DamageModel.PowerPlusStatDelta();
    private StatDerivationDefinition? statDerivation;
    private ResourceExhaustionPolicy resourceExhaustion = new();
    private SwitchOutCleanupPolicy? switchOutCleanup;

    public RulesetBuilder(string id)
    {
        this.id = RulesetDefinition.RequireId(id, nameof(id));
    }

    public RulesetBuilder AddAffinity(string id, IReadOnlyCollection<string>? tags = null)
    {
        affinities[id] = new AffinityDefinition(id, tags);
        return this;
    }

    public RulesetBuilder SetAffinity(string attackAffinityId, string defenseAffinityId, decimal multiplier)
    {
        affinityChart.Set(attackAffinityId, defenseAffinityId, multiplier);
        return this;
    }

    public RulesetBuilder WithStatSchema(StatSchema schema)
    {
        statSchema = schema;
        return this;
    }

    public RulesetBuilder WithDamageModel(DamageModel model)
    {
        damageModel = model;
        return this;
    }

    public RulesetBuilder WithStatDerivation(StatDerivationDefinition derivation)
    {
        statDerivation = derivation;
        return this;
    }

    public RulesetBuilder WithResourceExhaustionPolicy(ResourceExhaustionPolicy policy)
    {
        resourceExhaustion = policy;
        return this;
    }

    public RulesetBuilder WithSwitchOutCleanupPolicy(SwitchOutCleanupPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        switchOutCleanup = policy;
        return this;
    }

    public RulesetBuilder AddStatProfile(StatProfileDefinition profile)
    {
        statProfiles[profile.Id] = profile;
        return this;
    }

    public RulesetBuilder AddToken(TokenDefinition token)
    {
        tokens[token.Id] = token;
        return this;
    }

    public RulesetBuilder AddTraitSlot(TraitSlotDefinition slot)
    {
        traitSlots[slot.Id] = slot;
        return this;
    }

    public RulesetBuilder AddTrait(TraitDefinition trait)
    {
        traits[trait.Id] = trait;
        return this;
    }

    public RulesetBuilder AddTechnique(TechniqueDefinition technique)
    {
        techniques[technique.Id] = technique;
        return this;
    }

    public RulesetBuilder AddCombatantArchetype(CombatantArchetypeDefinition archetype)
    {
        combatantArchetypes[archetype.Id] = archetype;
        return this;
    }

    /// <summary>
    /// Adds (or replaces, by case-insensitive id) a ruleset-wide script hook.
    /// </summary>
    public RulesetBuilder AddScriptHook(RulesetScriptHook hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        scriptHooks[hook.Id] = hook;
        return this;
    }

    public RulesetDefinition Build()
    {
        return new RulesetDefinition(
            id,
            affinities.Values.ToArray(),
            affinityChart,
            statSchema,
            damageModel,
            statDerivation,
            statProfiles.Values.ToArray(),
            traitSlots.Values.ToArray(),
            tokens.Values.ToArray(),
            traits.Values.ToArray(),
            techniques.Values.ToArray(),
            combatantArchetypes.Values.ToArray(),
            resourceExhaustion,
            switchOutCleanup,
            scriptHooks.Values.ToArray());
    }
}
