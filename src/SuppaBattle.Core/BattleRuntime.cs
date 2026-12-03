namespace SuppaBattle.Core;

internal sealed class BattleRuntime
{
    private readonly Dictionary<string, TechniqueDefinition?> turnPlan = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> acted = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TurnDamageRecord> damageReceived = [];
    private readonly List<BattleEvent> messages = [];
    private readonly List<CalculationTrace> calculations = [];

    public BattleRuntime(BattleState state, RulesetDefinition ruleset, IRandomSource random)
    {
        State = state;
        Ruleset = ruleset;
        Random = random;
    }

    public BattleState State { get; }

    public RulesetDefinition Ruleset { get; }

    public IRandomSource Random { get; }

    public int LastDamage { get; set; }

    public IReadOnlyList<BattleEvent> Messages => messages;

    public IReadOnlyList<CalculationTrace> Calculations => calculations;

    public void RegisterPlan(string combatantId, TechniqueDefinition? technique)
    {
        turnPlan[combatantId] = technique;
    }

    public TechniqueDefinition? GetPlannedTechnique(string combatantId)
    {
        return turnPlan.TryGetValue(combatantId, out var technique) ? technique : null;
    }

    public void MarkActed(string combatantId)
    {
        acted.Add(combatantId);
    }

    public bool HasActed(string combatantId) => acted.Contains(combatantId);

    public void RecordDamageReceived(
        string targetId,
        DamageOrigin origin,
        int amount,
        object? accumulationGroup = null)
    {
        if (amount <= 0)
        {
            return;
        }

        if (accumulationGroup is not null)
        {
            for (var index = damageReceived.Count - 1; index >= 0; index--)
            {
                var existing = damageReceived[index];
                if (ReferenceEquals(existing.AccumulationGroup, accumulationGroup) &&
                    string.Equals(existing.TargetId, targetId, StringComparison.OrdinalIgnoreCase) &&
                    existing.Origin.Equals(origin))
                {
                    existing.Amount = SaturatingAddInt32(existing.Amount, amount);
                    if (index != damageReceived.Count - 1)
                    {
                        damageReceived.RemoveAt(index);
                        damageReceived.Add(existing);
                    }

                    return;
                }
            }
        }

        damageReceived.Add(new TurnDamageRecord(targetId, origin, amount, accumulationGroup));
    }

    private static int SaturatingAddInt32(int current, int delta)
    {
        return (int)Math.Clamp((long)current + delta, int.MinValue, int.MaxValue);
    }

    public bool TookDamageThisTurn(string targetId, string? categoryId = null)
    {
        if (categoryId is not null && string.IsNullOrWhiteSpace(categoryId))
        {
            return false;
        }

        var normalizedCategory = categoryId?.Trim();
        for (var index = damageReceived.Count - 1; index >= 0; index--)
        {
            var record = damageReceived[index];
            if (record.Amount > 0 &&
                string.Equals(record.TargetId, targetId, StringComparison.OrdinalIgnoreCase) &&
                (normalizedCategory is null || string.Equals(record.CategoryId, normalizedCategory, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    public int GetLastDamageReceived(string targetId, string? categoryId = null)
    {
        if (categoryId is not null && string.IsNullOrWhiteSpace(categoryId))
        {
            return 0;
        }

        var normalizedCategory = categoryId?.Trim();
        for (var index = damageReceived.Count - 1; index >= 0; index--)
        {
            var record = damageReceived[index];
            if (record.Amount > 0 &&
                string.Equals(record.TargetId, targetId, StringComparison.OrdinalIgnoreCase) &&
                (normalizedCategory is null || string.Equals(record.CategoryId, normalizedCategory, StringComparison.OrdinalIgnoreCase)))
            {
                return record.Amount;
            }
        }

        return 0;
    }

    public void AddMessage(BattleEventKind kind, string? subjectId, string? targetId = null, string? sourceId = null, string? detailId = null, int? value = null)
    {
        messages.Add(new BattleEvent(kind, subjectId, targetId, sourceId, detailId, value));
    }

    public void AddCalculation(CalculationTrace trace)
    {
        calculations.Add(trace);
    }
}

public sealed record BattleEvent(
    BattleEventKind Kind,
    string? SubjectId,
    string? TargetId = null,
    string? SourceId = null,
    string? DetailId = null,
    int? Value = null);

public enum BattleEventKind
{
    TechniqueUsed,
    ResourceFallbackUsed,
    TechniqueMissed,
    TechniqueHadNoEffect,
    ActionFailed,
    ChanceFailed,
    DamageApplied,
    HealingApplied,
    CombatantDefeated,
    CombatantSwitched,
    TokenApplied,
    TokenApplicationBlocked,
    TokenCleared,
    TraitActivated,
    StatStageChanged,

    /// <summary>
    /// A technique action was redirected during <see cref="EffectPhase.BeforeAction"/>
    /// (<see cref="IActionExecutionProposal.RedirectTarget"/>). Subject: user; target: new target; source: technique;
    /// detail: redirect detail id.
    /// </summary>
    ActionRedirected,

    /// <summary>
    /// <see cref="IBattleOperations.CopyForm"/> copied a combatant's form. Subject: copier; target: model; source:
    /// caller-supplied source id; detail: copied archetype id.
    /// </summary>
    FormCopied,
}

internal sealed class TurnDamageRecord
{
    public TurnDamageRecord(string targetId, DamageOrigin origin, int amount, object? accumulationGroup = null)
    {
        TargetId = targetId;
        Origin = origin;
        Amount = amount;
        AccumulationGroup = accumulationGroup;
    }

    public string TargetId { get; }

    public DamageOrigin Origin { get; }

    public string? AttackerId => Origin.AttackerId;

    public string? CategoryId => Origin.CategoryId;

    public IReadOnlyList<string> SourceTags => Origin.SourceTags;

    public int Amount { get; set; }

    public object? AccumulationGroup { get; }
}
