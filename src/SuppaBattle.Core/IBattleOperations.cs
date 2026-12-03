using System.Collections.ObjectModel;

namespace SuppaBattle.Core;

public enum BattleTargetScope
{
    Combatant,
    Side,
    Field,
}

public sealed record BattleTarget
{
    private static readonly BattleTarget FieldInstance = new(BattleTargetScope.Field, null, null);

    private BattleTarget(BattleTargetScope scope, string? targetId, string? tokenId)
    {
        Scope = scope;
        TargetId = targetId;
        TokenId = tokenId;
    }

    public BattleTargetScope Scope { get; }

    public string? TargetId { get; }

    public string? TokenId { get; }

    public static BattleTarget Combatant(string combatantId) =>
        new(BattleTargetScope.Combatant, RulesetDefinition.RequireId(combatantId, nameof(combatantId)), null);

    public static BattleTarget Side(string sideId) =>
        new(BattleTargetScope.Side, RulesetDefinition.RequireId(sideId, nameof(sideId)), null);

    public static BattleTarget Field() => FieldInstance;

    public static BattleTarget CombatantToken(string combatantId, string tokenId) =>
        new(
            BattleTargetScope.Combatant,
            RulesetDefinition.RequireId(combatantId, nameof(combatantId)),
            RulesetDefinition.RequireId(tokenId, nameof(tokenId)));

    public static BattleTarget SideToken(string sideId, string tokenId) =>
        new(
            BattleTargetScope.Side,
            RulesetDefinition.RequireId(sideId, nameof(sideId)),
            RulesetDefinition.RequireId(tokenId, nameof(tokenId)));

    public static BattleTarget FieldToken(string tokenId) =>
        new(BattleTargetScope.Field, null, RulesetDefinition.RequireId(tokenId, nameof(tokenId)));

    public bool Equals(BattleTarget? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return Scope == other.Scope &&
               string.Equals(TargetId, other.TargetId, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(TokenId, other.TokenId, StringComparison.OrdinalIgnoreCase);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Scope);
        hash.Add(TargetId, StringComparer.OrdinalIgnoreCase);
        hash.Add(TokenId, StringComparer.OrdinalIgnoreCase);
        return hash.ToHashCode();
    }
}

public sealed record DamageOrigin
{
    public static DamageOrigin None { get; } = new();

    public DamageOrigin(
        string? attackerId = null,
        string? categoryId = null,
        IEnumerable<string>? sourceTags = null)
    {
        AttackerId = NormalizeOptionalId(attackerId, nameof(attackerId));
        CategoryId = NormalizeOptionalId(categoryId, nameof(categoryId));
        SourceTags = NormalizeSourceTags(sourceTags);
    }

    public string? AttackerId { get; }

    public string? CategoryId { get; }

    public IReadOnlyList<string> SourceTags { get; }

    public bool HasSourceTag(string tag)
    {
        var normalized = RulesetDefinition.RequireId(tag, nameof(tag));
        return SourceTags.Contains(normalized, StringComparer.OrdinalIgnoreCase);
    }

    public bool Equals(DamageOrigin? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        if (!string.Equals(AttackerId, other.AttackerId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(CategoryId, other.CategoryId, StringComparison.OrdinalIgnoreCase) ||
            SourceTags.Count != other.SourceTags.Count)
        {
            return false;
        }

        for (var index = 0; index < SourceTags.Count; index++)
        {
            if (!other.SourceTags.Contains(SourceTags[index], StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(AttackerId, StringComparer.OrdinalIgnoreCase);
        hash.Add(CategoryId, StringComparer.OrdinalIgnoreCase);

        var tagHash = 0;
        for (var index = 0; index < SourceTags.Count; index++)
        {
            tagHash ^= StringComparer.OrdinalIgnoreCase.GetHashCode(SourceTags[index]);
        }

        hash.Add(tagHash);
        return hash.ToHashCode();
    }

    private static string? NormalizeOptionalId(string? value, string paramName)
    {
        return value is null ? null : RulesetDefinition.RequireId(value, paramName);
    }

    private static IReadOnlyList<string> NormalizeSourceTags(IEnumerable<string>? sourceTags)
    {
        if (sourceTags is null)
        {
            return ReadOnlyCollection<string>.Empty;
        }

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in sourceTags)
        {
            var id = RulesetDefinition.RequireId(tag, nameof(sourceTags));
            if (seen.Add(id))
            {
                normalized.Add(id);
            }
        }

        return normalized.Count == 0
            ? ReadOnlyCollection<string>.Empty
            : Array.AsReadOnly(normalized.ToArray());
    }
}

public interface IBattleOperations
{
    BattleState State { get; }

    RulesetDefinition Ruleset { get; }

    IReadOnlyList<BattleEvent> Events { get; }

    IReadOnlyList<CalculationTrace> Calculations { get; }

    int DealDamage(string combatantId, int amount, string? sourceId = null, DamageOrigin? origin = null);

    int Heal(string combatantId, int amount, string? sourceId = null);

    /// <summary>
    /// Marks <paramref name="combatantId"/> as defeated and emits <see cref="BattleEventKind.CombatantDefeated"/>.
    /// Returns <see langword="false"/> without emitting an event if the combatant is already defeated.
    /// </summary>
    bool Defeat(string combatantId, string? sourceId = null);

    bool ApplyToken(
        BattleTarget target,
        string tokenId,
        int stacks = 1,
        int? duration = null,
        string? sourceOwnerId = null,
        string? sourceId = null);

    bool ClearToken(BattleTarget target, string tokenId, string? sourceId = null);

    int ClearTokensByTag(string combatantId, string tokenTag, string? sourceId = null);

    int TransferTokens(string fromCombatantId, string toCombatantId, string tokenTag);

    int ModifyStatStage(string combatantId, string statId, int delta, string? sourceId = null);

    void ResetStatStages(string combatantId);

    int TransferStatStages(string fromCombatantId, string toCombatantId);

    int CopyStatStages(string fromCombatantId, string toCombatantId);

    int StealPositiveStatStages(string fromCombatantId, string toCombatantId, string? sourceId = null);

    bool ForceSwitch(
        string combatantId,
        ForceSwitchReplacementPolicy replacementPolicy = ForceSwitchReplacementPolicy.FirstLiving,
        string? sourceId = null);

    void SetTraitSlot(string combatantId, string slotId, string traitId);

    string? ClearTraitSlot(string combatantId, string slotId);

    bool SwapTraitSlot(string firstCombatantId, string secondCombatantId, string slotId);

    void SetAffinities(string combatantId, IReadOnlyList<string> affinityIds);

    /// <summary>
    /// Makes <paramref name="toCombatantId"/> take the form of <paramref name="fromCombatantId"/>: archetype id,
    /// affinities, every stat except the ruleset health stat, stat stages, technique list and traits by slot are copied;
    /// technique resources are reset (copied techniques start at their base resource), technique locks are cleared, and a
    /// pending (continuation) technique that is not in the copied technique list is cleared. Id, display name, side,
    /// current and maximum health, tokens, properties, last technique and technique pool are kept, so
    /// <see cref="CombatantState.TechniquePoolIds"/> may no longer contain the active technique list. Emits
    /// <see cref="BattleEventKind.FormCopied"/>. Returns <see langword="false"/> without changes or events when both ids
    /// name the same combatant or either combatant is defeated.
    /// </summary>
    bool CopyForm(string fromCombatantId, string toCombatantId, string? sourceId = null);

    bool AddAffinity(string combatantId, string affinityId);

    bool ClearAffinity(string combatantId, string affinityId);

    int ModifyResource(string combatantId, string techniqueId, int delta);

    void SetTechniqueLock(string combatantId, string lockId, string techniqueId);

    void ClearTechniqueLock(string combatantId, string lockId);

    void SetPendingTechnique(string combatantId, string? techniqueId);

    bool SetProperty(BattleTarget target, string key, PropertyValue value);

    bool ClearProperty(BattleTarget target, string key);

    int RollRandom(int exclusiveMax);

    void EmitEvent(
        BattleEventKind kind,
        string? subjectId,
        string? targetId = null,
        string? sourceId = null,
        string? detailId = null,
        int? value = null);

    void RecordCalculation(CalculationTrace trace);
}
