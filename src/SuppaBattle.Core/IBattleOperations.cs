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

public interface IBattleOperations
{
    BattleState State { get; }

    RulesetDefinition Ruleset { get; }

    IReadOnlyList<BattleEvent> Events { get; }

    IReadOnlyList<CalculationTrace> Calculations { get; }

    int DealDamage(string combatantId, int amount, string? sourceId = null);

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

    bool ForceSwitch(
        string combatantId,
        ForceSwitchReplacementPolicy replacementPolicy = ForceSwitchReplacementPolicy.FirstLiving,
        string? sourceId = null);

    void SetTraitSlot(string combatantId, string slotId, string traitId);

    string? ClearTraitSlot(string combatantId, string slotId);

    void SetAffinities(string combatantId, IReadOnlyList<string> affinityIds);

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
