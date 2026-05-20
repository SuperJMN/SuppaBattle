using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class StatDerivationTests
{
    [Fact]
    public void PresetCombatantCreation_DerivesStatsFromBaseStatsBuildValuesAndProfile()
    {
        var rules = new RulesetBuilder("derived-rules")
            .WithStatSchema(new StatSchema(
                Health: "hp",
                Action: "speed",
                OffenseByCategory: new Dictionary<string, string>
                {
                    ["special"] = "specialAttack",
                    ["default"] = "attack",
                },
                DefenseByCategory: new Dictionary<string, string>
                {
                    ["special"] = "specialDefense",
                    ["default"] = "defense",
                }))
            .WithStatDerivation(StatDerivationDefinition.Scaled(
                levelStatId: "level",
                defaultLevel: 50,
                defaultIndividualValue: 31))
            .AddStatProfile(new StatProfileDefinition("fast-fragile")
            {
                StatMultipliers = new Dictionary<string, decimal>
                {
                    ["speed"] = 1.1m,
                    ["specialDefense"] = 0.9m,
                },
            })
            .AddTechnique(new TechniqueDefinition("spark-bolt")
            {
                DisplayName = "Spark Bolt",
                CategoryId = "special",
                Power = 90,
            })
            .AddTechnique(new TechniqueDefinition("quick-step")
            {
                DisplayName = "Quick Step",
                CategoryId = "default",
                Power = 40,
            })
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "runner",
                "Runner",
                ["spark"],
                new Dictionary<string, int>
                {
                    ["level"] = 50,
                    ["hp"] = 110,
                    ["attack"] = 75,
                    ["defense"] = 60,
                    ["specialAttack"] = 70,
                    ["specialDefense"] = 70,
                    ["speed"] = 110,
                },
                ["quick-step"],
                new Dictionary<string, string>())
            {
                BaseStats = new Dictionary<string, int>
                {
                    ["hp"] = 35,
                    ["attack"] = 55,
                    ["defense"] = 40,
                    ["specialAttack"] = 50,
                    ["specialDefense"] = 50,
                    ["speed"] = 90,
                },
                Presets =
                [
                    new CombatantPresetDefinition("fast-attacker", "Fast Attacker", ["spark-bolt"])
                    {
                        StatProfileId = "fast-fragile",
                        Level = 50,
                        EffortValues = new Dictionary<string, int>
                        {
                            ["hp"] = 4,
                            ["specialAttack"] = 252,
                            ["speed"] = 252,
                        },
                    },
                ],
            })
            .Build();

        var combatant = rules.CreateCombatant("alpha", "left", "runner", "fast-attacker");

        Assert.Equal(50, combatant.Stats["level"]);
        Assert.Equal(111, combatant.Stats["hp"]);
        Assert.Equal(102, combatant.Stats["specialAttack"]);
        Assert.Equal(63, combatant.Stats["specialDefense"]);
        Assert.Equal(156, combatant.Stats["speed"]);
        Assert.Equal(111, combatant.CurrentHealth);
        Assert.Equal(["spark-bolt"], combatant.TechniqueIds);
    }
}
