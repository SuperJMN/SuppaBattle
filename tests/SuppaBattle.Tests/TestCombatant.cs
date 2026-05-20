using SuppaBattle.Core;

namespace SuppaBattle.Tests;

internal static class TestCombatant
{
    public static CombatantState Create(
        string id,
        string sideId,
        IReadOnlyList<string> affinities,
        IReadOnlyList<string> techniques,
        int health = 100,
        int force = 20,
        int guard = 20,
        int speed = 20,
        IReadOnlyDictionary<string, string>? traitsBySlot = null)
    {
        return new CombatantState(
            Id: id,
            ArchetypeId: $"{id}-archetype",
            DisplayName: id,
            SideId: sideId,
            AffinityIds: affinities,
            Stats: new Dictionary<string, int>
            {
                ["vitality"] = health,
                ["force"] = force,
                ["guard"] = guard,
                ["tempo"] = speed,
            },
            CurrentHealth: health,
            TechniqueIds: techniques,
            TraitsBySlot: traitsBySlot ?? new Dictionary<string, string>());
    }
}
