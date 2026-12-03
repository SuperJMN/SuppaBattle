using System.Collections.ObjectModel;

namespace SuppaBattle.Core;

public sealed class CombatantState
{
    private const int MinStatStage = -6;
    private const int MaxStatStage = 6;

    private readonly List<string> affinityIds;
    private readonly ReadOnlyCollection<string> readOnlyAffinityIds;
    private readonly Dictionary<string, int> stats;
    private readonly Dictionary<string, string> traitsBySlot;
    private readonly Dictionary<string, int> techniqueResources;
    private readonly Dictionary<string, string> techniqueLocks;
    private readonly Dictionary<string, int> statStages;
    private readonly Dictionary<string, PropertyValue> properties;

    public CombatantState(
        string Id,
        string ArchetypeId,
        string DisplayName,
        string SideId,
        IReadOnlyList<string> AffinityIds,
        IReadOnlyDictionary<string, int> Stats,
        int CurrentHealth,
        IReadOnlyList<string> TechniqueIds,
        IReadOnlyDictionary<string, string> TraitsBySlot,
        IReadOnlyList<string>? TechniquePoolIds = null,
        IReadOnlyDictionary<string, int>? TechniqueResources = null,
        IReadOnlyDictionary<string, string>? TechniqueLocks = null,
        IReadOnlyDictionary<string, int>? StatStages = null,
        IReadOnlyDictionary<string, PropertyValue>? Properties = null,
        string? LastTechniqueId = null)
    {
        this.Id = RulesetDefinition.RequireId(Id, nameof(Id));
        this.ArchetypeId = RulesetDefinition.RequireId(ArchetypeId, nameof(ArchetypeId));
        this.DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? this.Id : DisplayName;
        this.SideId = RulesetDefinition.RequireId(SideId, nameof(SideId));
        affinityIds = AffinityIds.ToList();
        readOnlyAffinityIds = affinityIds.AsReadOnly();
        stats = new Dictionary<string, int>(Stats, StringComparer.OrdinalIgnoreCase);
        this.CurrentHealth = CurrentHealth;
        this.TechniqueIds = TechniqueIds.ToArray();
        this.TechniquePoolIds = (TechniquePoolIds ?? TechniqueIds).ToArray();
        traitsBySlot = new Dictionary<string, string>(TraitsBySlot, StringComparer.OrdinalIgnoreCase);
        techniqueResources = new Dictionary<string, int>(TechniqueResources ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
        techniqueLocks = new Dictionary<string, string>(TechniqueLocks ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        statStages = (StatStages ?? new Dictionary<string, int>())
            .ToDictionary(x => x.Key, x => ClampStatStage(x.Value), StringComparer.OrdinalIgnoreCase);
        properties = PropertyBag.CopyMutable(Properties, nameof(Properties));
        this.LastTechniqueId = string.IsNullOrWhiteSpace(LastTechniqueId) ? null : LastTechniqueId.Trim();
    }

    public string Id { get; }

    public string ArchetypeId { get; private set; }

    public string DisplayName { get; }

    public string SideId { get; }

    public IReadOnlyList<string> AffinityIds => readOnlyAffinityIds;

    public IReadOnlyList<string> TechniqueIds { get; private set; }

    public IReadOnlyList<string> TechniquePoolIds { get; }

    public IReadOnlyDictionary<string, int> Stats => stats;

    public IReadOnlyDictionary<string, string> TraitsBySlot => traitsBySlot;

    public IReadOnlyDictionary<string, int> TechniqueResources => techniqueResources;

    public IReadOnlyDictionary<string, string> TechniqueLocks => techniqueLocks;

    public IReadOnlyDictionary<string, int> StatStages => statStages;

    public IReadOnlyDictionary<string, PropertyValue> Properties => properties;

    public int CurrentHealth { get; private set; }

    public string? PendingTechniqueId { get; private set; }

    public string? LastTechniqueId { get; private set; }

    public List<StateToken> Tokens { get; } = [];

    public int MaxHealth(string healthStatId) => GetStat(healthStatId);

    public bool IsDefeated => CurrentHealth <= 0;

    public int GetStat(string statId) => stats.TryGetValue(statId, out var value) ? value : 0;

    public int GetEffectiveStat(string statId)
    {
        return ApplyStatStage(GetStat(statId), GetStatStage(statId));
    }

    public int GetStatStage(string statId)
    {
        return statStages.TryGetValue(statId, out var stage) ? stage : 0;
    }

    public int ChangeStatStage(string statId, int delta)
    {
        var next = (int)Math.Clamp((long)GetStatStage(statId) + delta, MinStatStage, MaxStatStage);
        if (next == 0)
        {
            statStages.Remove(statId);
        }
        else
        {
            statStages[statId] = next;
        }

        return next;
    }

    public void ResetStatStages()
    {
        statStages.Clear();
    }

    internal void SetStatStages(IReadOnlyDictionary<string, int> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);

        var copy = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (statId, stage) in stages)
        {
            var clamped = ClampStatStage(stage);
            if (clamped != 0)
            {
                copy[RulesetDefinition.RequireId(statId, nameof(stages))] = clamped;
            }
        }

        statStages.Clear();
        foreach (var (statId, stage) in copy)
        {
            statStages[statId] = stage;
        }
    }

    internal int ClearPositiveStatStages()
    {
        var positiveKeys = statStages
            .Where(pair => pair.Value > 0)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var key in positiveKeys)
        {
            statStages.Remove(key);
        }

        return positiveKeys.Length;
    }

    public int? GetTechniqueResource(string techniqueId)
    {
        return techniqueResources.TryGetValue(techniqueId, out var value) ? value : null;
    }

    public bool CanPayTechniqueResource(TechniqueDefinition technique)
    {
        if (technique.BaseResource is null || technique.ResourceCost <= 0)
        {
            return true;
        }

        var current = techniqueResources.TryGetValue(technique.Id, out var value)
            ? value
            : Math.Max(0, technique.BaseResource.Value);
        return current >= technique.ResourceCost;
    }

    public bool TrySpendTechniqueResource(TechniqueDefinition technique)
    {
        return TrySpendTechniqueResource(technique, technique.ResourceCost);
    }

    internal bool TrySpendTechniqueResource(TechniqueDefinition technique, int effectiveResourceCost)
    {
        if (technique.BaseResource is null || effectiveResourceCost <= 0)
        {
            return true;
        }

        if (!techniqueResources.TryGetValue(technique.Id, out var current))
        {
            current = Math.Max(0, technique.BaseResource.Value);
        }

        var minimumRequired = Math.Min(Math.Max(0, technique.ResourceCost), effectiveResourceCost);
        if (current < minimumRequired)
        {
            techniqueResources[technique.Id] = current;
            return false;
        }

        techniqueResources[technique.Id] = (int)Math.Max(0L, (long)current - effectiveResourceCost);
        return true;
    }

    internal int ModifyTechniqueResource(string techniqueId, int delta, int? baseResource = null)
    {
        var normalizedId = RulesetDefinition.RequireId(techniqueId, nameof(techniqueId));
        var wasTracked = techniqueResources.TryGetValue(normalizedId, out var tracked);
        int current;
        if (wasTracked)
        {
            current = Math.Max(0, tracked);
        }
        else if (baseResource is { } initial)
        {
            current = Math.Max(0, initial);
        }
        else
        {
            return 0;
        }

        var maxCap = baseResource is { } cap
            ? Math.Max(current, Math.Max(0, cap))
            : int.MaxValue;
        var next = (int)Math.Clamp((long)current + delta, 0L, maxCap);
        if (!wasTracked && next == current)
        {
            return 0;
        }

        techniqueResources[normalizedId] = next;
        return next - current;
    }

    public string? GetTechniqueLock(string lockId)
    {
        return techniqueLocks.TryGetValue(lockId, out var techniqueId) ? techniqueId : null;
    }

    public void SetTechniqueLock(string lockId, string techniqueId)
    {
        techniqueLocks[RulesetDefinition.RequireId(lockId, nameof(lockId))] =
            RulesetDefinition.RequireId(techniqueId, nameof(techniqueId));
    }

    public void ClearTechniqueLock(string lockId)
    {
        techniqueLocks.Remove(RulesetDefinition.RequireId(lockId, nameof(lockId)));
    }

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

    public StateToken? GetToken(string tokenId) => Tokens.FirstOrDefault(x => string.Equals(x.Id, tokenId, StringComparison.OrdinalIgnoreCase));

    public void SetAffinities(IEnumerable<string> affinityIds)
    {
        ArgumentNullException.ThrowIfNull(affinityIds);

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var affinityId in affinityIds)
        {
            var id = RulesetDefinition.RequireId(affinityId, nameof(affinityIds));
            if (seen.Add(id))
            {
                normalized.Add(id);
            }
        }

        this.affinityIds.Clear();
        this.affinityIds.AddRange(normalized);
    }

    public bool AddAffinity(string affinityId)
    {
        var id = RulesetDefinition.RequireId(affinityId, nameof(affinityId));
        if (affinityIds.Contains(id, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        affinityIds.Add(id);
        return true;
    }

    public bool ClearAffinity(string affinityId)
    {
        var id = RulesetDefinition.RequireId(affinityId, nameof(affinityId));
        var index = affinityIds.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        affinityIds.RemoveAt(index);
        return true;
    }

    internal void SetTraitSlot(string slotId, string traitId)
    {
        traitsBySlot[RulesetDefinition.RequireId(slotId, nameof(slotId))] =
            RulesetDefinition.RequireId(traitId, nameof(traitId));
    }

    public string? ClearTraitSlot(string slotId)
    {
        var normalizedSlotId = RulesetDefinition.RequireId(slotId, nameof(slotId));
        if (!traitsBySlot.TryGetValue(normalizedSlotId, out var traitId))
        {
            return null;
        }

        traitsBySlot.Remove(normalizedSlotId);
        return traitId;
    }

    public CombatantState AddToken(string tokenId, int stacks = 1, int? duration = null)
    {
        var clone = Clone();
        StateToken.AddOrStack(clone.Tokens, new StateToken(tokenId, stacks, duration));
        return clone;
    }

    public int ApplyDamage(int amount)
    {
        var actual = Math.Min(CurrentHealth, Math.Max(0, amount));
        CurrentHealth -= actual;
        return actual;
    }

    public int Heal(int amount, string healthStatId)
    {
        var max = MaxHealth(healthStatId);
        var actual = Math.Min(max - CurrentHealth, Math.Max(0, amount));
        CurrentHealth += actual;
        return actual;
    }

    public void Defeat()
    {
        CurrentHealth = 0;
    }

    internal void CopyFormFrom(CombatantState model, string healthStatId)
    {
        ArgumentNullException.ThrowIfNull(model);

        ArchetypeId = model.ArchetypeId;
        SetAffinities(model.AffinityIds);

        var hasHealth = stats.TryGetValue(healthStatId, out var health);
        stats.Clear();
        foreach (var (statId, value) in model.stats)
        {
            if (!string.Equals(statId, healthStatId, StringComparison.OrdinalIgnoreCase))
            {
                stats[statId] = value;
            }
        }

        if (hasHealth)
        {
            stats[healthStatId] = health;
        }

        SetStatStages(model.statStages);
        traitsBySlot.Clear();
        foreach (var (slotId, traitId) in model.traitsBySlot)
        {
            traitsBySlot[slotId] = traitId;
        }

        TechniqueIds = model.TechniqueIds.ToArray();
        techniqueResources.Clear();
        techniqueLocks.Clear();
        if (PendingTechniqueId is { } pending &&
            !TechniqueIds.Contains(pending, StringComparer.OrdinalIgnoreCase))
        {
            PendingTechniqueId = null;
        }
    }

    internal void SetPendingTechnique(string? techniqueId)
    {
        PendingTechniqueId = string.IsNullOrWhiteSpace(techniqueId) ? null : techniqueId.Trim();
    }

    internal void SetLastTechnique(string? techniqueId)
    {
        LastTechniqueId = string.IsNullOrWhiteSpace(techniqueId) ? null : techniqueId.Trim();
    }

    public CombatantState Clone()
    {
        var clone = new CombatantState(
            Id,
            ArchetypeId,
            DisplayName,
            SideId,
            AffinityIds.ToArray(),
            new Dictionary<string, int>(stats, StringComparer.OrdinalIgnoreCase),
            CurrentHealth,
            TechniqueIds.ToArray(),
            new Dictionary<string, string>(traitsBySlot, StringComparer.OrdinalIgnoreCase),
            TechniquePoolIds.ToArray(),
            new Dictionary<string, int>(techniqueResources, StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(techniqueLocks, StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, int>(statStages, StringComparer.OrdinalIgnoreCase),
            properties,
            LastTechniqueId);

        clone.SetPendingTechnique(PendingTechniqueId);
        clone.Tokens.AddRange(Tokens.Select(x => x.Clone()));
        return clone;
    }

    private static int ClampStatStage(int stage)
    {
        return Math.Clamp(stage, MinStatStage, MaxStatStage);
    }

    private static int ApplyStatStage(int baseValue, int stage)
    {
        if (stage == 0)
        {
            return baseValue;
        }

        return Math.Max(1, stage > 0
            ? baseValue * (2 + stage) / 2
            : baseValue * 2 / (2 - stage));
    }
}
