namespace SuppaBattle.Core;

internal sealed class BattleRuntime
{
    private readonly Dictionary<string, TechniqueDefinition?> turnPlan = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> acted = new(StringComparer.OrdinalIgnoreCase);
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

    public void AddMessage(BattleEventKind kind, string? subjectId, string? targetId = null, string? sourceId = null, string? detailId = null, int? value = null)
    {
        messages.Add(new BattleEvent(kind, subjectId, targetId, sourceId, detailId, value));
    }

    public void AddCalculation(CalculationTrace trace)
    {
        calculations.Add(trace);
    }

    public int ApplyDamage(string combatantId, int amount, string? sourceId)
    {
        var target = State.GetCombatant(combatantId);
        if (target.IsDefeated)
        {
            return 0;
        }

        var applied = target.ApplyDamage(amount);
        if (applied > 0)
        {
            AddMessage(BattleEventKind.DamageApplied, target.Id, sourceId: sourceId, value: applied);
        }

        if (target.IsDefeated)
        {
            AddMessage(BattleEventKind.CombatantDefeated, target.Id, sourceId: sourceId);
        }

        return applied;
    }

    public int ApplyHealing(string combatantId, int amount, string? sourceId)
    {
        var target = State.GetCombatant(combatantId);
        if (target.IsDefeated)
        {
            return 0;
        }

        var applied = target.Heal(amount, Ruleset.StatSchema.Health);
        if (applied > 0)
        {
            AddMessage(BattleEventKind.HealingApplied, target.Id, sourceId: sourceId, value: applied);
        }

        return applied;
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
}
