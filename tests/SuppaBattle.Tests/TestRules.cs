using SuppaBattle.Core;

namespace SuppaBattle.Tests;

internal static class TestRules
{
    public static RulesetBuilder BasicBuilder()
    {
        return new RulesetBuilder("test-rules")
            .AddAffinity("neutral")
            .WithStatSchema(new StatSchema(
                Health: "vitality",
                Action: "tempo",
                OffenseByCategory: new Dictionary<string, string>
                {
                    ["melee"] = "force",
                    ["ranged"] = "force",
                    ["utility"] = "force",
                },
                DefenseByCategory: new Dictionary<string, string>
                {
                    ["melee"] = "guard",
                    ["ranged"] = "guard",
                    ["utility"] = "guard",
                }))
            .WithDamageModel(DamageModel.PowerPlusStatDelta(criticalMultiplier: 1.5m))
            .AddTechnique(new TechniqueDefinition("jab")
            {
                DisplayName = "Jab",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Tags = ["hostile"],
            });
    }
}
