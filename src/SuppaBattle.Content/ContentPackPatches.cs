using SuppaBattle.Core;

namespace SuppaBattle.Content;

public enum EntityMergeMode
{
    Replace,
    Patch,
}

public readonly record struct OptionalPatch<T>(bool IsSet, T Value)
{
    public static OptionalPatch<T> Unchanged => default;

    public static OptionalPatch<T> Set(T value) => new(true, value);
}

public sealed record StringListPatch
{
    private readonly IReadOnlyList<string>? replace;
    private readonly IReadOnlyList<string> add = [];
    private readonly IReadOnlyList<string> delete = [];

    public static StringListPatch Empty { get; } = new();

    public IReadOnlyList<string>? Replace
    {
        get => replace;
        init => replace = value?.ToArray();
    }

    public IReadOnlyList<string> Add
    {
        get => add;
        init => add = value?.ToArray() ?? [];
    }

    public IReadOnlyList<string> Delete
    {
        get => delete;
        init => delete = value?.ToArray() ?? [];
    }

    public bool IsEmpty => Replace is null && Add.Count == 0 && Delete.Count == 0;

    public bool Equals(StringListPatch? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return PatchEquality.NullableSequenceEquals(Replace, other.Replace, StringComparer.Ordinal) &&
               Add.SequenceEqual(other.Add, StringComparer.Ordinal) &&
               Delete.SequenceEqual(other.Delete, StringComparer.Ordinal);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        PatchEquality.AddNullableSequenceHash(ref hash, Replace, StringComparer.Ordinal);
        PatchEquality.AddSequenceHash(ref hash, Add, StringComparer.Ordinal);
        PatchEquality.AddSequenceHash(ref hash, Delete, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

public sealed record MapPatch<TValue>
{
    private readonly IReadOnlyDictionary<string, TValue> set = new Dictionary<string, TValue>(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<string> delete = [];

    public static MapPatch<TValue> Empty { get; } = new();

    public IReadOnlyDictionary<string, TValue> Set
    {
        get => set;
        init => set = CopyMap(value);
    }

    public IReadOnlyList<string> Delete
    {
        get => delete;
        init => delete = value?.ToArray() ?? [];
    }

    public bool IsEmpty => Set.Count == 0 && Delete.Count == 0;

    public bool Equals(MapPatch<TValue>? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return PatchEquality.MapEquals(Set, other.Set) &&
               Delete.SequenceEqual(other.Delete, StringComparer.Ordinal);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        PatchEquality.AddMapHash(ref hash, Set);
        PatchEquality.AddSequenceHash(ref hash, Delete, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    private static IReadOnlyDictionary<string, TValue> CopyMap(IReadOnlyDictionary<string, TValue>? source)
    {
        if (source is null || source.Count == 0)
        {
            return new Dictionary<string, TValue>(StringComparer.OrdinalIgnoreCase);
        }

        var copy = new Dictionary<string, TValue>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            if (!copy.TryAdd(key, value))
            {
                throw new ArgumentException($"Duplicate key '{key}' in map patch.", nameof(source));
            }
        }

        return copy;
    }
}

public sealed record EffectListPatch
{
    private readonly IReadOnlyList<EffectAtom>? replace;
    private readonly IReadOnlyList<EffectAtom> add = [];

    public static EffectListPatch Empty { get; } = new();

    public IReadOnlyList<EffectAtom>? Replace
    {
        get => replace;
        init => replace = value?.ToArray();
    }

    public IReadOnlyList<EffectAtom> Add
    {
        get => add;
        init => add = value?.ToArray() ?? [];
    }

    public bool IsEmpty => Replace is null && Add.Count == 0;

    public bool Equals(EffectListPatch? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return PatchEquality.NullableSequenceEquals(Replace, other.Replace, EqualityComparer<EffectAtom>.Default) &&
               Add.SequenceEqual(other.Add, EqualityComparer<EffectAtom>.Default);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        PatchEquality.AddNullableSequenceHash(ref hash, Replace, EqualityComparer<EffectAtom>.Default);
        PatchEquality.AddSequenceHash(ref hash, Add, EqualityComparer<EffectAtom>.Default);
        return hash.ToHashCode();
    }
}

public sealed record AiHintPatchDefinition
{
    private readonly StringListPatch roles = StringListPatch.Empty;
    private readonly MapPatch<decimal> weights = MapPatch<decimal>.Empty;

    public StringListPatch Roles
    {
        get => roles;
        init => roles = value ?? StringListPatch.Empty;
    }

    public MapPatch<decimal> Weights
    {
        get => weights;
        init => weights = value ?? MapPatch<decimal>.Empty;
    }

    public bool IsEmpty => Roles.IsEmpty && Weights.IsEmpty;
}

public sealed record AffinityPatchDefinition(string Id)
{
    private readonly StringListPatch tags = StringListPatch.Empty;
    private readonly MapPatch<string> displayNames = MapPatch<string>.Empty;

    public StringListPatch Tags
    {
        get => tags;
        init => tags = value ?? StringListPatch.Empty;
    }

    public MapPatch<string> DisplayNames
    {
        get => displayNames;
        init => displayNames = value ?? MapPatch<string>.Empty;
    }

    public bool IsEmpty => Tags.IsEmpty && DisplayNames.IsEmpty;
}

public sealed record TokenPatchDefinition(string Id)
{
    private readonly StringListPatch tags = StringListPatch.Empty;
    private readonly MapPatch<string> displayNames = MapPatch<string>.Empty;
    private readonly EffectListPatch effects = EffectListPatch.Empty;
    private readonly MapPatch<PropertyValue> properties = MapPatch<PropertyValue>.Empty;

    public TokenScope? Scope { get; init; }

    public StringListPatch Tags
    {
        get => tags;
        init => tags = value ?? StringListPatch.Empty;
    }

    public MapPatch<string> DisplayNames
    {
        get => displayNames;
        init => displayNames = value ?? MapPatch<string>.Empty;
    }

    public EffectListPatch Effects
    {
        get => effects;
        init => effects = value ?? EffectListPatch.Empty;
    }

    public MapPatch<PropertyValue> Properties
    {
        get => properties;
        init => properties = value ?? MapPatch<PropertyValue>.Empty;
    }

    public bool? TickWhileBenched { get; init; }

    public bool? ClearOnSwitchOut { get; init; }

    public OptionalPatch<int?> MaxStacks { get; init; }

    public OptionalPatch<string?> ExclusiveTag { get; init; }

    public bool IsEmpty =>
        Scope is null &&
        Tags.IsEmpty &&
        DisplayNames.IsEmpty &&
        Effects.IsEmpty &&
        Properties.IsEmpty &&
        TickWhileBenched is null &&
        ClearOnSwitchOut is null &&
        !MaxStacks.IsSet &&
        !ExclusiveTag.IsSet;
}

public sealed record TraitPatchDefinition(string Id)
{
    private readonly StringListPatch tags = StringListPatch.Empty;
    private readonly MapPatch<string> displayNames = MapPatch<string>.Empty;
    private readonly EffectListPatch effects = EffectListPatch.Empty;
    private readonly MapPatch<PropertyValue> properties = MapPatch<PropertyValue>.Empty;

    public string? SlotId { get; init; }

    public StringListPatch Tags
    {
        get => tags;
        init => tags = value ?? StringListPatch.Empty;
    }

    public MapPatch<string> DisplayNames
    {
        get => displayNames;
        init => displayNames = value ?? MapPatch<string>.Empty;
    }

    public EffectListPatch Effects
    {
        get => effects;
        init => effects = value ?? EffectListPatch.Empty;
    }

    public MapPatch<PropertyValue> Properties
    {
        get => properties;
        init => properties = value ?? MapPatch<PropertyValue>.Empty;
    }

    public bool IsEmpty =>
        SlotId is null &&
        Tags.IsEmpty &&
        DisplayNames.IsEmpty &&
        Effects.IsEmpty &&
        Properties.IsEmpty;
}

public sealed record TechniquePatchDefinition(string Id)
{
    private readonly MapPatch<string> displayNames = MapPatch<string>.Empty;
    private readonly MapPatch<string> descriptions = MapPatch<string>.Empty;
    private readonly MapPatch<decimal> affinityMultiplierOverrides = MapPatch<decimal>.Empty;
    private readonly StringListPatch tags = StringListPatch.Empty;
    private readonly EffectListPatch effects = EffectListPatch.Empty;
    private readonly MapPatch<PropertyValue> properties = MapPatch<PropertyValue>.Empty;

    public string? DisplayName { get; init; }

    public MapPatch<string> DisplayNames
    {
        get => displayNames;
        init => displayNames = value ?? MapPatch<string>.Empty;
    }

    public MapPatch<string> Descriptions
    {
        get => descriptions;
        init => descriptions = value ?? MapPatch<string>.Empty;
    }

    public OptionalPatch<string?> AffinityId { get; init; }

    public MapPatch<decimal> AffinityMultiplierOverrides
    {
        get => affinityMultiplierOverrides;
        init => affinityMultiplierOverrides = value ?? MapPatch<decimal>.Empty;
    }

    public bool? CheckAffinityImmunity { get; init; }

    public string? CategoryId { get; init; }

    public int? Power { get; init; }

    public int? Accuracy { get; init; }

    public bool? BypassAccuracyCheck { get; init; }

    public int? Priority { get; init; }

    public int? ResourceCost { get; init; }

    public OptionalPatch<int?> BaseResource { get; init; }

    public TargetPolicy? Targeting { get; init; }

    public StringListPatch Tags
    {
        get => tags;
        init => tags = value ?? StringListPatch.Empty;
    }

    public AiHintPatchDefinition? AiHints { get; init; }

    public EffectListPatch Effects
    {
        get => effects;
        init => effects = value ?? EffectListPatch.Empty;
    }

    public MapPatch<PropertyValue> Properties
    {
        get => properties;
        init => properties = value ?? MapPatch<PropertyValue>.Empty;
    }

    public bool IsEmpty =>
        DisplayName is null &&
        DisplayNames.IsEmpty &&
        Descriptions.IsEmpty &&
        !AffinityId.IsSet &&
        AffinityMultiplierOverrides.IsEmpty &&
        CheckAffinityImmunity is null &&
        CategoryId is null &&
        Power is null &&
        Accuracy is null &&
        BypassAccuracyCheck is null &&
        Priority is null &&
        ResourceCost is null &&
        !BaseResource.IsSet &&
        Targeting is null &&
        Tags.IsEmpty &&
        (AiHints is null || AiHints.IsEmpty) &&
        Effects.IsEmpty &&
        Properties.IsEmpty;
}

public sealed record CombatantPresetPatchDefinition(string Id)
{
    private readonly MapPatch<string> displayNames = MapPatch<string>.Empty;
    private readonly StringListPatch techniqueIds = StringListPatch.Empty;
    private readonly MapPatch<int> individualValues = MapPatch<int>.Empty;
    private readonly MapPatch<int> effortValues = MapPatch<int>.Empty;
    private readonly MapPatch<string> traitsBySlot = MapPatch<string>.Empty;

    public string? DisplayName { get; init; }

    public MapPatch<string> DisplayNames
    {
        get => displayNames;
        init => displayNames = value ?? MapPatch<string>.Empty;
    }

    public StringListPatch TechniqueIds
    {
        get => techniqueIds;
        init => techniqueIds = value ?? StringListPatch.Empty;
    }

    public OptionalPatch<string?> StatProfileId { get; init; }

    public OptionalPatch<int?> Level { get; init; }

    public MapPatch<int> IndividualValues
    {
        get => individualValues;
        init => individualValues = value ?? MapPatch<int>.Empty;
    }

    public MapPatch<int> EffortValues
    {
        get => effortValues;
        init => effortValues = value ?? MapPatch<int>.Empty;
    }

    public MapPatch<string> TraitsBySlot
    {
        get => traitsBySlot;
        init => traitsBySlot = value ?? MapPatch<string>.Empty;
    }

    public bool IsEmpty =>
        DisplayName is null &&
        DisplayNames.IsEmpty &&
        TechniqueIds.IsEmpty &&
        !StatProfileId.IsSet &&
        !Level.IsSet &&
        IndividualValues.IsEmpty &&
        EffortValues.IsEmpty &&
        TraitsBySlot.IsEmpty;
}

public sealed record CombatantArchetypePatchDefinition(string Id)
{
    private readonly MapPatch<string> displayNames = MapPatch<string>.Empty;
    private readonly StringListPatch affinityIds = StringListPatch.Empty;
    private readonly MapPatch<int> stats = MapPatch<int>.Empty;
    private readonly MapPatch<int> baseStats = MapPatch<int>.Empty;
    private readonly StringListPatch techniqueIds = StringListPatch.Empty;
    private readonly StringListPatch techniquePoolIds = StringListPatch.Empty;
    private readonly MapPatch<string> traitsBySlot = MapPatch<string>.Empty;
    private readonly MapPatch<PropertyValue> properties = MapPatch<PropertyValue>.Empty;
    private readonly IReadOnlyList<CombatantPresetDefinition>? presets;
    private readonly IReadOnlyList<CombatantPresetDefinition> addPresets = [];
    private readonly IReadOnlyList<string> deletePresetIds = [];
    private readonly IReadOnlyList<CombatantPresetPatchDefinition> patchPresets = [];

    public string? DisplayName { get; init; }

    public MapPatch<string> DisplayNames
    {
        get => displayNames;
        init => displayNames = value ?? MapPatch<string>.Empty;
    }

    public StringListPatch AffinityIds
    {
        get => affinityIds;
        init => affinityIds = value ?? StringListPatch.Empty;
    }

    public MapPatch<int> Stats
    {
        get => stats;
        init => stats = value ?? MapPatch<int>.Empty;
    }

    public MapPatch<int> BaseStats
    {
        get => baseStats;
        init => baseStats = value ?? MapPatch<int>.Empty;
    }

    public StringListPatch TechniqueIds
    {
        get => techniqueIds;
        init => techniqueIds = value ?? StringListPatch.Empty;
    }

    public StringListPatch TechniquePoolIds
    {
        get => techniquePoolIds;
        init => techniquePoolIds = value ?? StringListPatch.Empty;
    }

    public MapPatch<string> TraitsBySlot
    {
        get => traitsBySlot;
        init => traitsBySlot = value ?? MapPatch<string>.Empty;
    }

    public MapPatch<PropertyValue> Properties
    {
        get => properties;
        init => properties = value ?? MapPatch<PropertyValue>.Empty;
    }

    public OptionalPatch<string?> PortraitAssetId { get; init; }

    public IReadOnlyList<CombatantPresetDefinition>? Presets
    {
        get => presets;
        init => presets = value?.ToArray();
    }

    public IReadOnlyList<CombatantPresetDefinition> AddPresets
    {
        get => addPresets;
        init => addPresets = value?.ToArray() ?? [];
    }

    public IReadOnlyList<string> DeletePresetIds
    {
        get => deletePresetIds;
        init => deletePresetIds = value?.ToArray() ?? [];
    }

    public IReadOnlyList<CombatantPresetPatchDefinition> PatchPresets
    {
        get => patchPresets;
        init => patchPresets = value?.ToArray() ?? [];
    }

    public bool IsEmpty =>
        DisplayName is null &&
        DisplayNames.IsEmpty &&
        AffinityIds.IsEmpty &&
        Stats.IsEmpty &&
        BaseStats.IsEmpty &&
        TechniqueIds.IsEmpty &&
        TechniquePoolIds.IsEmpty &&
        TraitsBySlot.IsEmpty &&
        Properties.IsEmpty &&
        !PortraitAssetId.IsSet &&
        Presets is null &&
        AddPresets.Count == 0 &&
        DeletePresetIds.Count == 0 &&
        PatchPresets.Count == 0;

    public bool Equals(CombatantArchetypePatchDefinition? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return string.Equals(Id, other.Id, StringComparison.Ordinal) &&
               string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal) &&
               DisplayNames.Equals(other.DisplayNames) &&
               AffinityIds.Equals(other.AffinityIds) &&
               Stats.Equals(other.Stats) &&
               BaseStats.Equals(other.BaseStats) &&
               TechniqueIds.Equals(other.TechniqueIds) &&
               TechniquePoolIds.Equals(other.TechniquePoolIds) &&
               TraitsBySlot.Equals(other.TraitsBySlot) &&
               Properties.Equals(other.Properties) &&
               PortraitAssetId.Equals(other.PortraitAssetId) &&
               PatchEquality.NullableSequenceEquals(Presets, other.Presets, EqualityComparer<CombatantPresetDefinition>.Default) &&
               AddPresets.SequenceEqual(other.AddPresets) &&
               DeletePresetIds.SequenceEqual(other.DeletePresetIds, StringComparer.Ordinal) &&
               PatchPresets.SequenceEqual(other.PatchPresets);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Id, StringComparer.Ordinal);
        hash.Add(DisplayName, StringComparer.Ordinal);
        hash.Add(DisplayNames);
        hash.Add(AffinityIds);
        hash.Add(Stats);
        hash.Add(BaseStats);
        hash.Add(TechniqueIds);
        hash.Add(TechniquePoolIds);
        hash.Add(TraitsBySlot);
        hash.Add(Properties);
        hash.Add(PortraitAssetId);
        PatchEquality.AddNullableSequenceHash(ref hash, Presets, EqualityComparer<CombatantPresetDefinition>.Default);
        PatchEquality.AddSequenceHash(ref hash, AddPresets, EqualityComparer<CombatantPresetDefinition>.Default);
        PatchEquality.AddSequenceHash(ref hash, DeletePresetIds, StringComparer.Ordinal);
        PatchEquality.AddSequenceHash(ref hash, PatchPresets, EqualityComparer<CombatantPresetPatchDefinition>.Default);
        return hash.ToHashCode();
    }
}

public sealed record RulesetPatchSet
{
    private readonly IReadOnlyList<AffinityPatchDefinition> affinities = [];
    private readonly IReadOnlyList<TokenPatchDefinition> tokens = [];
    private readonly IReadOnlyList<TraitPatchDefinition> traits = [];
    private readonly IReadOnlyList<TechniquePatchDefinition> techniques = [];
    private readonly IReadOnlyList<CombatantArchetypePatchDefinition> combatants = [];

    public static RulesetPatchSet Empty { get; } = new();

    public IReadOnlyList<AffinityPatchDefinition> Affinities
    {
        get => affinities;
        init => affinities = value?.ToArray() ?? [];
    }

    public IReadOnlyList<TokenPatchDefinition> Tokens
    {
        get => tokens;
        init => tokens = value?.ToArray() ?? [];
    }

    public IReadOnlyList<TraitPatchDefinition> Traits
    {
        get => traits;
        init => traits = value?.ToArray() ?? [];
    }

    public IReadOnlyList<TechniquePatchDefinition> Techniques
    {
        get => techniques;
        init => techniques = value?.ToArray() ?? [];
    }

    public IReadOnlyList<CombatantArchetypePatchDefinition> Combatants
    {
        get => combatants;
        init => combatants = value?.ToArray() ?? [];
    }

    public bool IsEmpty =>
        Affinities.Count == 0 &&
        Tokens.Count == 0 &&
        Traits.Count == 0 &&
        Techniques.Count == 0 &&
        Combatants.Count == 0;

    public bool Equals(RulesetPatchSet? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return Affinities.SequenceEqual(other.Affinities) &&
               Tokens.SequenceEqual(other.Tokens) &&
               Traits.SequenceEqual(other.Traits) &&
               Techniques.SequenceEqual(other.Techniques) &&
               Combatants.SequenceEqual(other.Combatants);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        PatchEquality.AddSequenceHash(ref hash, Affinities, EqualityComparer<AffinityPatchDefinition>.Default);
        PatchEquality.AddSequenceHash(ref hash, Tokens, EqualityComparer<TokenPatchDefinition>.Default);
        PatchEquality.AddSequenceHash(ref hash, Traits, EqualityComparer<TraitPatchDefinition>.Default);
        PatchEquality.AddSequenceHash(ref hash, Techniques, EqualityComparer<TechniquePatchDefinition>.Default);
        PatchEquality.AddSequenceHash(ref hash, Combatants, EqualityComparer<CombatantArchetypePatchDefinition>.Default);
        return hash.ToHashCode();
    }
}

internal sealed record CombatantImplicitPatchState
{
    private readonly IReadOnlyList<MapPatch<int>> deferredBaseStatsPatches = [];
    private readonly IReadOnlyList<StringListPatch> deferredTechniquePoolPatches = [];

    public bool HasExplicitBaseStats { get; init; }

    public bool HasExplicitTechniquePoolIds { get; init; }

    public IReadOnlyList<MapPatch<int>> DeferredBaseStatsPatches
    {
        get => deferredBaseStatsPatches;
        init => deferredBaseStatsPatches = value?.ToArray() ?? [];
    }

    public IReadOnlyList<StringListPatch> DeferredTechniquePoolPatches
    {
        get => deferredTechniquePoolPatches;
        init => deferredTechniquePoolPatches = value?.ToArray() ?? [];
    }

    public bool Equals(CombatantImplicitPatchState? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return HasExplicitBaseStats == other.HasExplicitBaseStats &&
               HasExplicitTechniquePoolIds == other.HasExplicitTechniquePoolIds &&
               DeferredBaseStatsPatches.SequenceEqual(other.DeferredBaseStatsPatches) &&
               DeferredTechniquePoolPatches.SequenceEqual(other.DeferredTechniquePoolPatches);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(HasExplicitBaseStats);
        hash.Add(HasExplicitTechniquePoolIds);
        PatchEquality.AddSequenceHash(ref hash, DeferredBaseStatsPatches, EqualityComparer<MapPatch<int>>.Default);
        PatchEquality.AddSequenceHash(ref hash, DeferredTechniquePoolPatches, EqualityComparer<StringListPatch>.Default);
        return hash.ToHashCode();
    }
}

internal static class PatchEquality
{
    public static bool NullableSequenceEquals<T>(
        IReadOnlyList<T>? left,
        IReadOnlyList<T>? right,
        IEqualityComparer<T> comparer)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return left.SequenceEqual(right, comparer);
    }

    public static void AddNullableSequenceHash<T>(
        ref HashCode hash,
        IReadOnlyList<T>? values,
        IEqualityComparer<T> comparer)
    {
        if (values is null)
        {
            hash.Add(-1);
            return;
        }

        AddSequenceHash(ref hash, values, comparer);
    }

    public static void AddSequenceHash<T>(
        ref HashCode hash,
        IReadOnlyList<T> values,
        IEqualityComparer<T> comparer)
    {
        hash.Add(values.Count);
        foreach (var value in values)
        {
            hash.Add(value, comparer);
        }
    }

    public static bool MapEquals<TValue>(
        IReadOnlyDictionary<string, TValue> left,
        IReadOnlyDictionary<string, TValue> right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        var comparer = EqualityComparer<TValue>.Default;
        foreach (var (key, value) in left)
        {
            if (!right.TryGetValue(key, out var otherValue) || !comparer.Equals(value, otherValue))
            {
                return false;
            }
        }

        return true;
    }

    public static void AddMapHash<TValue>(
        ref HashCode hash,
        IReadOnlyDictionary<string, TValue> map)
    {
        hash.Add(map.Count);
        foreach (var pair in map.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            hash.Add(pair.Key, StringComparer.OrdinalIgnoreCase);
            hash.Add(pair.Value);
        }
    }
}
