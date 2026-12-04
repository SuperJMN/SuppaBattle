using SuppaBattle.Content;
using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class TechniqueStrikesOpponentTests
{
    private const string Pack = """
    {
      "id": "strike-signal-pack",
      "ruleset": {
        "id": "strike-signal-rules",
        "affinities": [ { "id": "neutral" } ],
        "statSchema": {
          "health": "vitality",
          "action": "tempo",
          "offenseByCategory": { "melee": "force", "utility": "force" },
          "defenseByCategory": { "melee": "guard", "utility": "guard" }
        },
        "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
        "tokens": [ { "id": "dazed", "scope": "combatant" } ],
        "techniques": [
          { "id": "jab", "affinityId": "neutral", "categoryId": "melee", "power": 20 },
          { "id": "sided-jab", "affinityId": "neutral", "categoryId": "melee", "power": 20, "targeting": "opposingSide" },
          { "id": "wide-jab", "affinityId": "neutral", "categoryId": "melee", "power": 20, "targeting": "anyCombatant" },
          { "id": "charged-utility", "affinityId": "neutral", "categoryId": "utility", "power": 20 },
          { "id": "self-burst", "affinityId": "neutral", "categoryId": "melee", "power": 20, "targeting": "self" },
          {
            "id": "fixed-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 20, "when": { "kind": "actionHit" } } ]
          },
          {
            "id": "formula-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [
              {
                "phase": "afterAction", "kind": "dealDamage", "target": "target",
                "amount": { "kind": "divide", "left": { "kind": "currentHealth", "actor": "target" }, "right": 2 }
              }
            ]
          },
          {
            "id": "stalling-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [ { "phase": "beforeAction", "kind": "damageAndFailAction", "target": "target", "amount": 10 } ]
          },
          {
            "id": "status-strike", "affinityId": "neutral", "categoryId": "utility", "power": 0,
            "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 20 } ]
          },
          {
            "id": "rebound-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0, "targeting": "self",
            "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "opponentActive", "amount": 20 } ]
          },
          {
            "id": "life-tithe", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "user", "amount": 20 } ]
          },
          {
            "id": "inward-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0, "targeting": "self",
            "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 20 } ]
          },
          {
            "id": "side-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "targetSide", "amount": 20 } ]
          },
          {
            "id": "dazing-gaze", "affinityId": "neutral", "categoryId": "utility", "power": 0,
            "effects": [ { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "dazed" } ]
          },
          {
            "id": "rising-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [ { "phase": "beforeAction", "kind": "modifyBasePower", "amount": 40 } ]
          },
          {
            "id": "guarded-rising-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [ { "phase": "beforeAccuracy", "kind": "modifyBasePower", "amount": 40 } ]
          },
          {
            "id": "late-rising-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [ { "phase": "determineHitCount", "kind": "modifyBasePower", "amount": 40 } ]
          },
          {
            "id": "after-hit-rising-strike", "affinityId": "neutral", "categoryId": "melee", "power": 0,
            "effects": [ { "phase": "afterHit", "kind": "modifyBasePower", "amount": 40 } ]
          },
          {
            "id": "rising-utility", "affinityId": "neutral", "categoryId": "utility", "power": 0,
            "effects": [ { "phase": "beforeAction", "kind": "modifyBasePower", "amount": 40 } ]
          },
          {
            "id": "rising-self", "affinityId": "neutral", "categoryId": "melee", "power": 0, "targeting": "self",
            "effects": [ { "phase": "beforeAction", "kind": "modifyBasePower", "amount": 40 } ]
          }
        ]
      }
    }
    """;

    [Theory]
    [InlineData("jab")]
    [InlineData("sided-jab")]
    [InlineData("wide-jab")]
    [InlineData("fixed-strike")]
    [InlineData("formula-strike")]
    [InlineData("stalling-strike")]
    [InlineData("status-strike")]
    [InlineData("rebound-strike")]
    [InlineData("rising-strike")]
    [InlineData("guarded-rising-strike")]
    public void Technique_that_can_damage_the_opposing_active_strikes_the_opponent(string techniqueId)
    {
        var technique = LoadTechnique(techniqueId);

        Assert.True(technique.StrikesOpponent);
    }

    [Theory]
    [InlineData("charged-utility")]
    [InlineData("self-burst")]
    [InlineData("life-tithe")]
    [InlineData("inward-strike")]
    [InlineData("side-strike")]
    [InlineData("dazing-gaze")]
    [InlineData("rising-utility")]
    [InlineData("rising-self")]
    [InlineData("late-rising-strike")]
    [InlineData("after-hit-rising-strike")]
    public void Technique_that_cannot_damage_the_opposing_active_does_not_strike_the_opponent(string techniqueId)
    {
        var technique = LoadTechnique(techniqueId);

        Assert.False(technique.StrikesOpponent);
    }

    [Theory]
    [InlineData("fixed-strike")]
    [InlineData("status-strike")]
    [InlineData("rebound-strike")]
    public void Direct_damage_technique_without_base_power_keeps_dealing_no_power_damage(string techniqueId)
    {
        var technique = LoadTechnique(techniqueId);

        Assert.False(technique.DealsDamage);
    }

    [Fact]
    public void Patching_targeting_to_self_stops_a_power_technique_from_striking_the_opponent()
    {
        var basePack = ContentPackLoader.LoadJson(Pack);
        var patchPack = ContentPackLoader.LoadJson("""
        {
          "id": "strike-signal-patch",
          "dependencies": [ { "id": "strike-signal-pack" } ],
          "ruleset": {
            "techniques": [ { "id": "jab", "mode": "patch", "targeting": "self" } ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("strike-signal-composed", basePack, patchPack);

        Assert.True(basePack.Ruleset.GetTechnique("jab").StrikesOpponent);
        Assert.False(composed.Ruleset.GetTechnique("jab").StrikesOpponent);
    }

    public static TheoryData<string> DeclaredTechniqueIds()
    {
        var data = new TheoryData<string>();
        foreach (var technique in ContentPackLoader.LoadJson(Pack).Ruleset.Techniques)
        {
            data.Add(technique.Id);
        }

        return data;
    }

    // Guards the agreement between the declared signal and battle resolution for every shape in the pack, so a change
    // to the engine's power-damage gate or to the phases it runs before it cannot make StrikesOpponent drift silently.
    [Theory]
    [MemberData(nameof(DeclaredTechniqueIds))]
    public void Opposing_active_loses_health_exactly_when_the_technique_strikes_the_opponent(string techniqueId)
    {
        var pack = ContentPackLoader.LoadJson(Pack);
        var validation = ContentPackValidator.ValidateStrict(pack);
        Assert.True(validation.IsValid, string.Join(Environment.NewLine, validation.Issues.Select(x => x.Message)));
        var technique = pack.Ruleset.GetTechnique(techniqueId);
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], [techniqueId], health: 100, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], [techniqueId], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", techniqueId, "beta"));

        Assert.Contains(result.Messages, e =>
            e.Kind is BattleEventKind.TechniqueUsed or BattleEventKind.ActionFailed &&
            e.SubjectId == "alpha" &&
            e.SourceId == techniqueId);
        var opponentLostHealth = result.State.GetCombatant("beta").CurrentHealth < 100;
        Assert.Equal(technique.StrikesOpponent, opponentLostHealth);
    }

    private static TechniqueDefinition LoadTechnique(string techniqueId)
    {
        var pack = ContentPackLoader.LoadJson(Pack);
        var validation = ContentPackValidator.ValidateStrict(pack);
        Assert.True(validation.IsValid, string.Join(Environment.NewLine, validation.Issues.Select(x => x.Message)));
        return pack.Ruleset.GetTechnique(techniqueId);
    }
}
