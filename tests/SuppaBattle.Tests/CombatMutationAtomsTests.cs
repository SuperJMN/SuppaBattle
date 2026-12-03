using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class CombatMutationAtomsTests
{
    [Fact]
    public void Json_SetTraitSlot_assigns_literal_trait_or_copies_from_source_actor_and_takes_effect_immediately()
    {
        const string json = """
        {
          "id": "trait-set-pack",
          "ruleset": {
            "id": "trait-set-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "traits": [
              { "id": "dampened-core", "slotId": "passive" },
              {
                "id": "power-surge",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 2,
                    "detailId": "power-surge.boost",
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              }
            ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "categoryId": "melee", "power": 20, "accuracy": 100 },
              {
                "id": "dampen-ray",
                "displayName": "Dampen Ray",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "setTraitSlot",
                    "target": "target",
                    "traitSlotId": "passive",
                    "traitId": "dampened-core"
                  }
                ]
              },
              {
                "id": "mimic-core",
                "displayName": "Mimic Core",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "setTraitSlot",
                    "target": "user",
                    "slotId": "passive",
                    "sourceActor": "target"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // 1. Copy target's trait to user, then user immediately benefits next round.
        var copyState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["mimic-core", "jab"], health: 100, speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "power-surge" }),
            ],
            ["left", "right"]);

        var r1 = engine.ExecuteRound(copyState, TurnChoice.UseTechnique("alpha", "mimic-core", "beta"));
        Assert.Equal("power-surge", r1.State.GetCombatant("alpha").TraitsBySlot["passive"]);

        var r2 = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "jab", "beta"));
        Assert.Equal(60, r2.State.GetCombatant("beta").CurrentHealth); // 20 * 2 = 40 damage

        // 2. Overwrite target's trait with literal traitId before target acts in same round.
        var overwriteState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["dampen-ray"], health: 100, speed: 30),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "power-surge" }),
            ],
            ["left", "right"]);

        var r3 = engine.ExecuteRound(
            overwriteState,
            TurnChoice.UseTechnique("alpha", "dampen-ray", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal("dampened-core", r3.State.GetCombatant("beta").TraitsBySlot["passive"]);
        Assert.Equal(80, r3.State.GetCombatant("alpha").CurrentHealth); // 20 normal damage (power-surge overwritten)
    }

    [Fact]
    public void Json_SwapTraitSlot_swaps_between_combatants_including_single_empty_slot_and_ignores_same_actor()
    {
        const string json = """
        {
          "id": "trait-swap-pack",
          "ruleset": {
            "id": "trait-swap-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "equipment" } ],
            "traits": [
              { "id": "focus-lens", "slotId": "equipment" },
              { "id": "heavy-plate", "slotId": "equipment" }
            ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "categoryId": "melee", "power": 10, "accuracy": 100 },
              {
                "id": "gear-swap",
                "displayName": "Gear Swap",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "swapTraitSlot",
                    "traitSlotId": "equipment"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // Both hold equipment -> swapped.
        var bothState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["gear-swap"],
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "focus-lens" }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "heavy-plate" }),
            ],
            ["left", "right"]);

        var afterBoth = engine.ExecuteRound(bothState, TurnChoice.UseTechnique("alpha", "gear-swap", "beta"));
        Assert.Equal("heavy-plate", afterBoth.State.GetCombatant("alpha").TraitsBySlot["equipment"]);
        Assert.Equal("focus-lens", afterBoth.State.GetCombatant("beta").TraitsBySlot["equipment"]);

        // One empty slot -> moves equipment cleanly to empty holder and clears giver.
        var oneEmptyState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["gear-swap"]),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "heavy-plate" }),
            ],
            ["left", "right"]);

        var afterOneEmpty = engine.ExecuteRound(oneEmptyState, TurnChoice.UseTechnique("alpha", "gear-swap", "beta"));
        Assert.Equal("heavy-plate", afterOneEmpty.State.GetCombatant("alpha").TraitsBySlot["equipment"]);
        Assert.False(afterOneEmpty.State.GetCombatant("beta").TraitsBySlot.ContainsKey("equipment"));

        // Direct IBattleOperations.SwapTraitSlot on same combatant is a no-op.
        var ops = engine.CreateOperations(afterOneEmpty.State);
        Assert.False(ops.SwapTraitSlot("alpha", "alpha", "equipment"));
        Assert.Equal("heavy-plate", afterOneEmpty.State.GetCombatant("alpha").TraitsBySlot["equipment"]);
    }

    [Fact]
    public void Json_SuppressTraits_temporarily_bypasses_target_traits_across_phases_interceptions_and_guards_independent_of_side_order()
    {
        const string json = """
        {
          "id": "trait-suppress-pack",
          "ruleset": {
            "id": "trait-suppress-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" }, { "id": "equipment" } ],
            "tokens": [
              { "id": "scorch", "scope": "combatant", "tags": [ "affliction" ] }
            ],
            "traits": [
              {
                "id": "iron-shell",
                "slotId": "passive",
                "tags": [ "defensive" ],
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "shell.block",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "techniqueHasTag", "tag": "priority-check" }
                      ]
                    }
                  },
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 0.5,
                    "detailId": "shell.halve",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  },
                  {
                    "phase": "beforeStatStageChange",
                    "kind": "cancelProposal",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "sourceOwner",
                    "tokenTag": "affliction"
                  }
                ]
              },
              {
                "id": "focus-belt",
                "slotId": "equipment",
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "preserveHealthFloor",
                    "target": "sourceOwner",
                    "amount": 1,
                    "detailId": "belt.survive",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "core-breaker",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "suppressTraits",
                    "target": "target",
                    "traitSlotId": "passive",
                    "traitTag": "defensive",
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "piercing-blow",
                "displayName": "Piercing Blow",
                "categoryId": "melee",
                "power": 40,
                "accuracy": 100,
                "tags": [ "priority-check" ],
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "modifyStatStage",
                    "target": "target",
                    "statId": "guard",
                    "amount": -1
                  },
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "scorch"
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "sawDefensiveTrait",
                    "value": true,
                    "when": { "kind": "actorHasTraitTag", "actor": "target", "tag": "defensive" }
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // Defender (alpha) is listed BEFORE attacker (beta) to verify side-order symmetry in BeforeAction.
        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["piercing-blow"],
                    health: 30,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string>
                    {
                        ["passive"] = "iron-shell",
                        ["equipment"] = "focus-belt",
                    }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["piercing-blow"],
                    health: 100,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "core-breaker" }),
            ],
            ["left", "right"]);

        var r1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("beta", "piercing-blow", "alpha"));

        var alphaAfter = r1.State.GetCombatant("alpha");
        // Passive iron-shell was suppressed: BeforeAction failAction bypassed, damage not halved,
        // stat drop landed, legacy affliction blocker bypassed, guard did not see suppressed trait,
        // while equipment focus-belt was NOT suppressed (filtered by traitSlotId: "passive") and saved alpha at 1 HP!
        Assert.Equal(1, alphaAfter.CurrentHealth);
        Assert.Equal(-1, alphaAfter.GetStatStage("guard"));
        Assert.True(alphaAfter.HasToken("scorch"));
        Assert.Null(r1.State.GetCombatant("beta").GetProperty("sawDefensiveTrait"));
        Assert.Equal("iron-shell", alphaAfter.TraitsBySlot["passive"]);

        // Next action by a normal attacker (no core-breaker) -> iron-shell is active again and blocks priority-check!
        var normalAttackerState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["piercing-blow"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "iron-shell" }),
                TestCombatant.Create("gamma", "right", ["neutral"], ["piercing-blow"], health: 100, speed: 20),
            ],
            ["left", "right"]);

        var r2 = engine.ExecuteRound(normalAttackerState, TurnChoice.UseTechnique("gamma", "piercing-blow", "alpha"));
        Assert.Equal(100, r2.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(r2.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "shell.block");
    }

    [Fact]
    public void CombatantState_affinities_mutate_independently_across_clones_and_operations()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("ember")
            .AddAffinity("aqua")
            .Build();

        var original = TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]);
        var clone = original.Clone();

        clone.SetAffinities(["ember", "EMBER", "aqua"]);
        Assert.Equal(["ember", "aqua"], clone.AffinityIds);
        Assert.Equal(["neutral"], original.AffinityIds);

        Assert.False(clone.AddAffinity("ember"));
        Assert.True(clone.AddAffinity("neutral"));
        Assert.Equal(["ember", "aqua", "neutral"], clone.AffinityIds);

        Assert.True(clone.ClearAffinity("AQUA"));
        Assert.False(clone.ClearAffinity("aqua"));
        Assert.Equal(["ember", "neutral"], clone.AffinityIds);

        var state = BattleState.Create([original, TestCombatant.Create("beta", "right", ["neutral"], ["jab"])], ["left", "right"]);
        var ops = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);
        Assert.True(ops.AddAffinity("alpha", "aqua"));
        Assert.Equal(["neutral", "aqua"], state.GetCombatant("alpha").AffinityIds);
        Assert.True(ops.ClearAffinity("alpha", "neutral"));
        Assert.Equal(["aqua"], state.GetCombatant("alpha").AffinityIds);
    }

    [Fact]
    public void Json_SetAffinities_AddAffinity_and_RemoveAffinity_alias_update_chart_effectiveness_and_same_affinity_bonus()
    {
        const string json = """
        {
          "id": "affinity-mutation-pack",
          "ruleset": {
            "id": "affinity-mutation-rules",
            "affinities": [
              { "id": "neutral" },
              { "id": "ember" },
              { "id": "aqua" },
              { "id": "volt" }
            ],
            "affinityChart": {
              "volt": { "aqua": 2.0 },
              "aqua": { "ember": 2.0 }
            },
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": {
              "kind": "levelScaled",
              "criticalMultiplier": 1.5,
              "sameAffinityMultiplier": 1.5,
              "defaultLevel": 50
            },
            "techniques": [
              {
                "id": "drench",
                "displayName": "Drench",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "setAffinities", "target": "target", "affinityIds": [ "aqua" ] }
                ]
              },
              {
                "id": "ignite-graft",
                "displayName": "Ignite Graft",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "addAffinity", "target": "target", "affinityId": "ember" }
                ]
              },
              {
                "id": "purge-aqua",
                "displayName": "Purge Aqua",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "removeAffinity", "target": "target", "affinityId": "aqua" }
                ]
              },
              {
                "id": "spark-strike",
                "displayName": "Spark Strike",
                "affinityId": "volt",
                "categoryId": "melee",
                "power": 40,
                "accuracy": 100
              },
              {
                "id": "mirror-affinity",
                "displayName": "Mirror Affinity",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "setAffinities", "target": "user", "sourceActor": "target" }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["drench", "ignite-graft", "purge-aqua", "spark-strike", "mirror-affinity"], health: 200, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["spark-strike"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        // Baseline neutral spark-strike damage.
        var baseline = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "spark-strike", "beta"));
        var neutralDamage = 200 - baseline.State.GetCombatant("beta").CurrentHealth;

        // Drench turns beta into [aqua] -> spark-strike deals 2x damage.
        var r1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "drench", "beta"));
        Assert.Equal(["aqua"], r1.State.GetCombatant("beta").AffinityIds);
        var afterDrenchStrike = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "spark-strike", "beta"));
        var superEffectiveDamage = 200 - afterDrenchStrike.State.GetCombatant("beta").CurrentHealth;
        Assert.Equal(neutralDamage * 2, superEffectiveDamage);

        // AddAffinity appends ember -> [aqua, ember].
        var r2 = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "ignite-graft", "beta"));
        Assert.Equal(["aqua", "ember"], r2.State.GetCombatant("beta").AffinityIds);

        // ClearAffinity ("removeAffinity" JSON alias) removes aqua -> [ember].
        var r3 = engine.ExecuteRound(r2.State, TurnChoice.UseTechnique("alpha", "purge-aqua", "beta"));
        Assert.Equal(["ember"], r3.State.GetCombatant("beta").AffinityIds);

        // SetAffinities with sourceActor copies target's affinities to user.
        var r4 = engine.ExecuteRound(r3.State, TurnChoice.UseTechnique("alpha", "mirror-affinity", "beta"));
        Assert.Equal(["ember"], r4.State.GetCombatant("alpha").AffinityIds);
    }

    [Fact]
    public void Json_ModifyResource_adjusts_current_last_used_and_specific_technique_uses_with_clamping()
    {
        const string json = """
        {
          "id": "resource-mod-pack",
          "ruleset": {
            "id": "resource-mod-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "techniques": [
              {
                "id": "heavy-bolt",
                "displayName": "Heavy Bolt",
                "categoryId": "melee",
                "power": 10,
                "accuracy": 100,
                "baseResource": 5,
                "resourceCost": 1
              },
              {
                "id": "drain-last",
                "displayName": "Drain Last",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "modifyResource",
                    "target": "target",
                    "techniqueScope": "lastUsed",
                    "amount": -4
                  }
                ]
              },
              {
                "id": "recharge-bolt",
                "displayName": "Recharge Bolt",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "modifyResource",
                    "target": "user",
                    "techniqueId": "heavy-bolt",
                    "amount": 10
                  }
                ]
              },
              {
                "id": "self-tax-strike",
                "displayName": "Self Tax Strike",
                "categoryId": "melee",
                "power": 10,
                "accuracy": 100,
                "baseResource": 5,
                "resourceCost": 1,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "modifyResource",
                    "target": "user",
                    "techniqueScope": "current",
                    "amount": -2
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        var state = BattleState.Create(
            [
                new CombatantState(
                    "alpha",
                    "alpha-archetype",
                    "alpha",
                    "left",
                    ["neutral"],
                    new Dictionary<string, int> { ["vitality"] = 100, ["force"] = 20, ["guard"] = 20, ["tempo"] = 20 },
                    100,
                    ["heavy-bolt", "recharge-bolt", "self-tax-strike"],
                    new Dictionary<string, string>(),
                    TechniqueResources: new Dictionary<string, int> { ["heavy-bolt"] = 5, ["self-tax-strike"] = 5 }),
                TestCombatant.Create("beta", "right", ["neutral"], ["drain-last"], speed: 10),
            ],
            ["left", "right"]);

        // Round 1: alpha uses heavy-bolt (5 -> 4), then beta uses drain-last (-4 on alpha's lastUsed -> 0).
        var r1 = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy-bolt", "beta"),
            TurnChoice.UseTechnique("beta", "drain-last", "alpha"));
        Assert.Equal(0, r1.State.GetCombatant("alpha").GetTechniqueResource("heavy-bolt"));

        // Round 2: alpha uses recharge-bolt (+10 specific heavy-bolt -> clamped to baseResource 5).
        var r2 = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "recharge-bolt", "alpha"));
        Assert.Equal(5, r2.State.GetCombatant("alpha").GetTechniqueResource("heavy-bolt"));

        // Round 3: alpha uses self-tax-strike (5 - 1 spend - 2 modifyResource current = 2).
        var r3 = engine.ExecuteRound(r2.State, TurnChoice.UseTechnique("alpha", "self-tax-strike", "beta"));
        Assert.Equal(2, r3.State.GetCombatant("alpha").GetTechniqueResource("self-tax-strike"));
    }

    [Fact]
    public void Json_ModifyResourceCost_in_BeforeAction_increases_or_waives_cost_without_softlocking_on_final_use()
    {
        const string json = """
        {
          "id": "resource-cost-pack",
          "ruleset": {
            "id": "resource-cost-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "traits": [
              {
                "id": "draining-aura",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "modifyResourceCost",
                    "amount": 1,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "zero-cost-focus",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "modifyResourceCost",
                    "amount": -1,
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "pulse",
                "displayName": "Pulse",
                "categoryId": "melee",
                "power": 15,
                "accuracy": 100,
                "baseResource": 3,
                "resourceCost": 1
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // 1. Target has draining-aura (+1 cost): 3 -> 1 on first hit, then 1 -> 0 on second hit (does NOT softlock!).
        var auraState = BattleState.Create(
            [
                new CombatantState(
                    "alpha",
                    "alpha-archetype",
                    "alpha",
                    "left",
                    ["neutral"],
                    new Dictionary<string, int> { ["vitality"] = 100, ["force"] = 20, ["guard"] = 20, ["tempo"] = 20 },
                    100,
                    ["pulse"],
                    new Dictionary<string, string>(),
                    TechniqueResources: new Dictionary<string, int> { ["pulse"] = 3 }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["pulse"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "draining-aura" }),
            ],
            ["left", "right"]);

        var r1 = engine.ExecuteRound(auraState, TurnChoice.UseTechnique("alpha", "pulse", "beta"));
        Assert.Equal(1, r1.State.GetCombatant("alpha").GetTechniqueResource("pulse"));
        Assert.Equal(85, r1.State.GetCombatant("beta").CurrentHealth);

        var r2 = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "pulse", "beta"));
        Assert.Equal(0, r2.State.GetCombatant("alpha").GetTechniqueResource("pulse"));
        Assert.Equal(70, r2.State.GetCombatant("beta").CurrentHealth);

        // Third attempt at 0 remaining fails with resource.empty.
        var r3 = engine.ExecuteRound(r2.State, TurnChoice.UseTechnique("alpha", "pulse", "beta"));
        Assert.Contains(r3.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "resource.empty");

        // 2. User has zero-cost-focus (-1 cost): spends 0 uses.
        var freeState = BattleState.Create(
            [
                new CombatantState(
                    "alpha",
                    "alpha-archetype",
                    "alpha",
                    "left",
                    ["neutral"],
                    new Dictionary<string, int> { ["vitality"] = 100, ["force"] = 20, ["guard"] = 20, ["tempo"] = 20 },
                    100,
                    ["pulse"],
                    new Dictionary<string, string> { ["passive"] = "zero-cost-focus" },
                    TechniqueResources: new Dictionary<string, int> { ["pulse"] = 3 }),
                TestCombatant.Create("beta", "right", ["neutral"], ["pulse"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var freeResult = engine.ExecuteRound(freeState, TurnChoice.UseTechnique("alpha", "pulse", "beta"));
        Assert.Equal(3, freeResult.State.GetCombatant("alpha").GetTechniqueResource("pulse"));
        Assert.Equal(85, freeResult.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Json_TransferStatStages_moves_stages_to_incoming_relay_in_both_atom_orderings_without_triggering_stat_drop_reactions()
    {
        const string json = """
        {
          "id": "transfer-stages-pack",
          "ruleset": {
            "id": "transfer-stages-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "traits": [
              {
                "id": "stage-inverter",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeStatStageChange",
                    "kind": "modifyStatStageDelta",
                    "amount": -1,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              }
            ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "categoryId": "melee", "power": 10, "accuracy": 100 },
              {
                "id": "relay-switch-first",
                "displayName": "Relay Switch First",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "switchActive" },
                  { "phase": "afterAction", "kind": "transferStatStages" }
                ]
              },
              {
                "id": "relay-transfer-first",
                "displayName": "Relay Transfer First",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "transferStatStages" },
                  { "phase": "afterAction", "kind": "switchActive" }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        foreach (var relayTechnique in new[] { "relay-switch-first", "relay-transfer-first" })
        {
            var alpha = TestCombatant.Create("alpha", "left", ["neutral"], [relayTechnique], speed: 20);
            alpha.ChangeStatStage("force", 2);
            alpha.ChangeStatStage("guard", -1);

            var state = BattleState.Create(
                [
                    alpha,
                    TestCombatant.Create(
                        "gamma",
                        "left",
                        ["neutral"],
                        ["jab"],
                        speed: 15,
                        traitsBySlot: new Dictionary<string, string> { ["passive"] = "stage-inverter" }),
                    TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                ],
                ["left", "right"]);

            var result = engine.ExecuteRound(
                state,
                TurnChoice.UseTechnique("alpha", relayTechnique, "alpha", incomingCombatantId: "gamma"));

            Assert.Equal("gamma", result.State.GetSide("left").ActiveCombatantId);
            Assert.Empty(result.State.GetCombatant("alpha").StatStages);
            Assert.Equal(2, result.State.GetCombatant("gamma").GetStatStage("force"));
            Assert.Equal(-1, result.State.GetCombatant("gamma").GetStatStage("guard"));
            Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.StatStageChanged);
        }
    }

    [Fact]
    public void Json_CopyStatStages_replaces_destination_stages_including_reset_when_source_is_neutral()
    {
        const string json = """
        {
          "id": "copy-stages-pack",
          "ruleset": {
            "id": "copy-stages-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "techniques": [
              { "id": "jab", "displayName": "Jab", "categoryId": "melee", "power": 10, "accuracy": 100 },
              {
                "id": "mirror-stages",
                "displayName": "Mirror Stages",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "copyStatStages" }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["mirror-stages"], speed: 20);
        alpha.ChangeStatStage("tempo", 3);
        var beta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10);
        beta.ChangeStatStage("force", 2);
        beta.ChangeStatStage("guard", -1);

        var r1 = engine.ExecuteRound(
            BattleState.Create([alpha, beta], ["left", "right"]),
            TurnChoice.UseTechnique("alpha", "mirror-stages", "beta"));

        Assert.Equal(2, r1.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Equal(-1, r1.State.GetCombatant("alpha").GetStatStage("guard"));
        Assert.Equal(0, r1.State.GetCombatant("alpha").GetStatStage("tempo"));
        Assert.Equal(2, r1.State.GetCombatant("beta").GetStatStage("force"));

        // Copying from a neutral target clears user's stages.
        var boostedAlpha = TestCombatant.Create("alpha", "left", ["neutral"], ["mirror-stages"], speed: 20);
        boostedAlpha.ChangeStatStage("force", 4);
        var neutralBeta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10);

        var r2 = engine.ExecuteRound(
            BattleState.Create([boostedAlpha, neutralBeta], ["left", "right"]),
            TurnChoice.UseTechnique("alpha", "mirror-stages", "beta"));
        Assert.Empty(r2.State.GetCombatant("alpha").StatStages);
    }

    [Fact]
    public void Json_StealPositiveStatStages_steals_only_positive_stages_preserves_negatives_and_runs_destination_interception()
    {
        const string json = """
        {
          "id": "steal-stages-pack",
          "ruleset": {
            "id": "steal-stages-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "traits": [
              {
                "id": "amplified-growth",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeStatStageChange",
                    "kind": "modifyStatStageDelta",
                    "amount": 2,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "drop-shield",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeStatStageChange",
                    "kind": "cancelProposal",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              }
            ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "categoryId": "melee", "power": 10, "accuracy": 100 },
              {
                "id": "siphon-strike",
                "displayName": "Siphon Strike",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "stealPositiveStatStages" }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        var alpha = TestCombatant.Create(
            "alpha",
            "left",
            ["neutral"],
            ["siphon-strike"],
            health: 100,
            force: 20,
            speed: 20,
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "amplified-growth" });
        alpha.ChangeStatStage("force", 1);

        var beta = TestCombatant.Create(
            "beta",
            "right",
            ["neutral"],
            ["jab"],
            health: 200,
            guard: 20,
            speed: 10,
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "drop-shield" });
        beta.ChangeStatStage("force", 2);
        beta.ChangeStatStage("tempo", 1);
        beta.ChangeStatStage("guard", -2);

        var result = engine.ExecuteRound(
            BattleState.Create([alpha, beta], ["left", "right"]),
            TurnChoice.UseTechnique("alpha", "siphon-strike", "beta"));

        var alphaAfter = result.State.GetCombatant("alpha");
        var betaAfter = result.State.GetCombatant("beta");

        // Beta lost positive force/tempo (even with drop-shield!), kept negative guard -2.
        Assert.Equal(0, betaAfter.GetStatStage("force"));
        Assert.Equal(0, betaAfter.GetStatStage("tempo"));
        Assert.Equal(-2, betaAfter.GetStatStage("guard"));

        // Alpha's amplified-growth doubled stolen +2 force -> +4 (1 + 4 = +5) and +1 tempo -> +2.
        Assert.Equal(5, alphaAfter.GetStatStage("force"));
        Assert.Equal(2, alphaAfter.GetStatStage("tempo"));

        // Because steal happened in BeforeAction, alpha's siphon-strike used the newly boosted +5 force!
        // Effective force = 20 * 7 / 2 = 70; beta effective guard = 20 * 2 / 4 = 10; damage = 20 + 70 - 10 = 80.
        Assert.Equal(120, betaAfter.CurrentHealth);

        // StatStageChanged events emitted in deterministic canonical statId order (force before tempo).
        var stageEvents = result.Messages.Where(m => m.Kind == BattleEventKind.StatStageChanged).ToArray();
        Assert.Equal(new[] { "force", "tempo" }, stageEvents.Select(e => e.DetailId!).ToArray());
    }

    [Fact]
    public void Json_ModifyChance_scales_technique_secondary_chances_without_altering_status_or_defender_trait_chances()
    {
        const string json = """
        {
          "id": "modify-chance-pack",
          "ruleset": {
            "id": "modify-chance-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "tokens": [
              { "id": "scorch", "scope": "combatant" },
              {
                "id": "jolt-lock",
                "scope": "combatant",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "jolt.stalled",
                    "chancePercent": 25,
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              }
            ],
            "traits": [
              {
                "id": "lucky-aura",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "modifyChance",
                    "amount": 2,
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              },
              {
                "id": "dust-cloak",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "modifyChance",
                    "amount": 0,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "static-coat",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "afterHit",
                    "kind": "applyToken",
                    "target": "user",
                    "tokenId": "scorch",
                    "chancePercent": 30,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "cinder-tap",
                "displayName": "Cinder Tap",
                "categoryId": "melee",
                "power": 10,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "scorch",
                    "chancePercent": 30
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);

        // 1. lucky-aura doubles technique 30% -> 60%, so roll 45 succeeds for technique,
        //    while jolt-lock (25% token self-fail) and static-coat (30% defender trait) stay unscaled (45 >= 25 and 45 >= 30)!
        var luckyState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["cinder-tap"],
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "lucky-aura" })
                    .AddToken("jolt-lock"),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["cinder-tap"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "static-coat" }),
            ],
            ["left", "right"]);

        var luckyResult = new BattleEngine(pack.Ruleset, new SequenceRandomSource([45, 45, 45])).ExecuteRound(
            luckyState,
            TurnChoice.UseTechnique("alpha", "cinder-tap", "beta"));

        Assert.True(luckyResult.State.GetCombatant("beta").HasToken("scorch"));
        Assert.False(luckyResult.State.GetCombatant("alpha").HasToken("scorch"));

        // 2. dust-cloak multiplies technique chance by 0 -> technique secondary fails without rolling RNG (roll 0 fails!).
        var cloakState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["cinder-tap"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["cinder-tap"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "dust-cloak" }),
            ],
            ["left", "right"]);

        var cloakResult = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0])).ExecuteRound(
            cloakState,
            TurnChoice.UseTechnique("alpha", "cinder-tap", "beta"));

        Assert.False(cloakResult.State.GetCombatant("beta").HasToken("scorch"));
    }

    [Fact]
    public void Json_ModifyBasePower_overrides_base_power_updates_BasePower_formula_and_escalates_per_hit_in_multihit()
    {
        const string json = """
        {
          "id": "base-power-pack",
          "ruleset": {
            "id": "base-power-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "traits": [
              {
                "id": "lightweight-adept",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "modifyBasePower",
                    "amount": { "kind": "multiply", "left": { "kind": "basePower" }, "right": 1.5 },
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsUser" },
                        {
                          "kind": "compareFormula",
                          "left": { "kind": "basePower" },
                          "operator": "<=",
                          "right": 60
                        }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "rising-triple",
                "displayName": "Rising Triple",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  { "phase": "determineHitCount", "kind": "setHitCount", "amount": 3 },
                  {
                    "phase": "afterHit",
                    "kind": "modifyBasePower",
                    "amount": { "kind": "add", "left": { "kind": "basePower" }, "right": 20 }
                  }
                ]
              },
              {
                "id": "dynamic-zero-base",
                "displayName": "Dynamic Zero Base",
                "categoryId": "melee",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "modifyBasePower", "amount": 40 }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // Rising Triple with lightweight-adept:
        // BeforeAction: 20 <= 60 -> 20 * 1.5 = 30.
        // Hit 1: 30; AfterHit -> 50.
        // Hit 2: 50; AfterHit -> 70.
        // Hit 3: 70. Total = 30 + 50 + 70 = 150 (force == guard == 20).
        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["rising-triple", "dynamic-zero-base"],
                    health: 200,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "lightweight-adept" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["rising-triple"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        var r1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "rising-triple", "beta"));
        Assert.Equal(50, r1.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal([30m, 50m, 70m], r1.Calculations.Select(c => c.FinalValue).ToArray());

        // Technique with static power 0 overridden to 40 in BeforeAction deals damage (40 * 1.5 = 60 with adept).
        var r2 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "dynamic-zero-base", "beta"));
        Assert.Equal(140, r2.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Json_OverrideTechniqueAffinity_updates_effectiveness_same_affinity_non_damaging_immunity_and_guards()
    {
        const string json = """
        {
          "id": "override-affinity-pack",
          "ruleset": {
            "id": "override-affinity-rules",
            "affinities": [
              { "id": "neutral" },
              { "id": "volt" },
              { "id": "terra" }
            ],
            "affinityChart": {
              "volt": { "terra": 0.0, "neutral": 2.0 }
            },
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": {
              "kind": "levelScaled",
              "criticalMultiplier": 1.5,
              "sameAffinityMultiplier": 1.5,
              "defaultLevel": 50
            },
            "traitSlots": [ { "id": "passive" } ],
            "tokens": [
              { "id": "stun", "scope": "combatant" }
            ],
            "traits": [
              {
                "id": "volt-infuser",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "overrideTechniqueAffinity",
                    "affinityId": "volt",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsUser" },
                        { "kind": "techniqueAffinityIs", "affinities": [ "neutral" ] }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "plain-hit",
                "displayName": "Plain Hit",
                "affinityId": "neutral",
                "categoryId": "melee",
                "power": 40,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "shared",
                    "value": true,
                    "when": { "kind": "userSharesTechniqueAffinity" }
                  }
                ]
              },
              {
                "id": "static-glare",
                "displayName": "Static Glare",
                "affinityId": "neutral",
                "checkAffinityImmunity": true,
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "stun" }
                ]
              },
              {
                "id": "innate-pulse",
                "displayName": "Innate Pulse",
                "affinityId": "neutral",
                "categoryId": "melee",
                "power": 40,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "overrideTechniqueAffinity", "sourceActor": "user" }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // 1. volt user with volt-infuser turns neutral plain-hit into volt:
        //    gets 2x chart effectiveness vs neutral AND 1.5x same-affinity bonus AND UserSharesTechniqueAffinity guard!
        var infusedState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["volt"],
                    ["plain-hit", "static-glare"],
                    health: 200,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "volt-infuser" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["plain-hit"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        var infusedResult = engine.ExecuteRound(infusedState, TurnChoice.UseTechnique("alpha", "plain-hit", "beta"));
        Assert.Equal(PropertyValue.FromBoolean(true), infusedResult.State.GetCombatant("alpha").GetProperty("shared"));
        var calc = Assert.Single(infusedResult.Calculations);
        Assert.Contains(calc.Modifiers, m => m.Label == "affinity.multiplier" && m.Operand == 2.0m);
        Assert.Contains(calc.Modifiers, m => m.Label == "same-affinity.multiplier" && m.Operand == 1.5m);

        // 2. Non-damaging checkAffinityImmunity honors overridden affinity (volt vs terra = 0.0 -> TechniqueHadNoEffect!).
        var immuneState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["volt"],
                    ["static-glare"],
                    health: 200,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "volt-infuser" }),
                TestCombatant.Create("terra-foe", "right", ["terra"], ["plain-hit"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        var immuneResult = engine.ExecuteRound(immuneState, TurnChoice.UseTechnique("alpha", "static-glare", "terra-foe"));
        Assert.False(immuneResult.State.GetCombatant("terra-foe").HasToken("stun"));
        Assert.Contains(immuneResult.Messages, m => m.Kind == BattleEventKind.TechniqueHadNoEffect);

        // 3. sourceActor mode copies user's primary affinity (volt -> 0x against terra).
        var sourceState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["volt"], ["innate-pulse"], health: 200, speed: 20),
                TestCombatant.Create("terra-foe", "right", ["terra"], ["plain-hit"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        var sourceResult = engine.ExecuteRound(sourceState, TurnChoice.UseTechnique("alpha", "innate-pulse", "terra-foe"));
        Assert.Equal(200, sourceResult.State.GetCombatant("terra-foe").CurrentHealth);
    }

    [Fact]
    public void Json_OverrideOffenseStat_and_OverrideDefenseStat_support_alternate_and_target_stats_with_critical_stage_rules()
    {
        const string json = """
        {
          "id": "override-stats-pack",
          "ruleset": {
            "id": "override-stats-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "ranged": "focus", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "ranged": "ward", "utility": "guard" }
            },
            "damageModel": {
              "kind": "powerPlusStatDelta",
              "criticalMultiplier": 1.5,
              "criticalIgnoresUnfavorableStages": true
            },
            "techniques": [
              {
                "id": "armor-slam",
                "displayName": "Armor Slam",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "overrideOffenseStat", "statId": "guard" }
                ]
              },
              {
                "id": "turnabout-hit",
                "displayName": "Turnabout Hit",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "overrideOffenseStat", "statId": "force", "sourceActor": "target" },
                  { "phase": "modifyDamage", "kind": "modifyCriticalStage", "amount": 3 }
                ]
              },
              {
                "id": "mind-crush",
                "displayName": "Mind Crush",
                "categoryId": "ranged",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  { "phase": "beforeAction", "kind": "overrideDefenseStat", "statId": "guard" }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        CombatantState MakeFighter(string id, string side, int force, int guard, int focus, int ward, string[] techniques) =>
            new(
                id,
                id,
                id,
                side,
                ["neutral"],
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["vitality"] = 200,
                    ["tempo"] = 20,
                    ["force"] = force,
                    ["guard"] = guard,
                    ["focus"] = focus,
                    ["ward"] = ward,
                },
                200,
                techniques,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        // 1. armor-slam uses user's guard (60) instead of force (10) vs target guard (20) -> 20 + 60 - 20 = 60.
        var s1 = BattleState.Create(
            [
                MakeFighter("alpha", "left", force: 10, guard: 60, focus: 10, ward: 10, ["armor-slam"]),
                MakeFighter("beta", "right", force: 10, guard: 20, focus: 10, ward: 80, ["armor-slam"]),
            ],
            ["left", "right"]);
        var r1 = engine.ExecuteRound(s1, TurnChoice.UseTechnique("alpha", "armor-slam", "beta"));
        Assert.Equal(140, r1.State.GetCombatant("beta").CurrentHealth);

        // 2. mind-crush (ranged) uses user's focus (50) vs target's guard (15) instead of ward (90) -> 20 + 50 - 15 = 55.
        var s2 = BattleState.Create(
            [
                MakeFighter("alpha", "left", force: 10, guard: 10, focus: 50, ward: 10, ["mind-crush"]),
                MakeFighter("beta", "right", force: 10, guard: 15, focus: 10, ward: 90, ["mind-crush"]),
            ],
            ["left", "right"]);
        var r2 = engine.ExecuteRound(s2, TurnChoice.UseTechnique("alpha", "mind-crush", "beta"));
        Assert.Equal(145, r2.State.GetCombatant("beta").CurrentHealth);

        // 3. turnabout-hit reads TARGET's force (50) with target's +2 force stage -> effective 100!
        //    Damage = 20 + 100 - 20 = 100 (target's guard +2 would apply normally).
        var betaBoosted = MakeFighter("beta", "right", force: 50, guard: 20, focus: 10, ward: 10, ["armor-slam"]);
        betaBoosted.ChangeStatStage("force", 2);
        var s3 = BattleState.Create(
            [
                MakeFighter("alpha", "left", force: 10, guard: 10, focus: 10, ward: 10, ["turnabout-hit"]),
                betaBoosted,
            ],
            ["left", "right"]);
        var r3 = engine.ExecuteRound(s3, TurnChoice.UseTechnique("alpha", "turnabout-hit", "beta"));
        Assert.Equal(100, r3.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Json_BypassTokenTag_ignores_protection_screens_and_ward_blockers_regardless_of_side_order()
    {
        const string json = """
        {
          "id": "bypass-token-pack",
          "ruleset": {
            "id": "bypass-token-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "tokens": [
              {
                "id": "guarded",
                "scope": "combatant",
                "tags": [ "protection" ],
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "guard.block",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "side-screen",
                "scope": "side",
                "tags": [ "screen" ],
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 0.5,
                    "detailId": "screen.halve",
                    "when": { "kind": "sourceSideIsTargetSide" }
                  }
                ]
              },
              {
                "id": "side-ward",
                "scope": "side",
                "tags": [ "ward" ],
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "targetSide",
                    "tokenTag": "affliction",
                    "when": { "kind": "sourceSideIsTargetSide" }
                  }
                ]
              },
              { "id": "scorch", "scope": "combatant", "tags": [ "affliction" ] }
            ],
            "traits": [
              {
                "id": "veil-piercer",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "bypassTokenTag",
                    "tokenTag": "protection",
                    "when": { "kind": "sourceOwnerIsUser" }
                  },
                  {
                    "phase": "beforeAction",
                    "kind": "bypassTokenTag",
                    "tokenTag": "screen",
                    "when": { "kind": "sourceOwnerIsUser" }
                  },
                  {
                    "phase": "beforeAction",
                    "kind": "bypassTokenTag",
                    "tokenTag": "ward",
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "scorch-hit",
                "displayName": "Scorch Hit",
                "categoryId": "melee",
                "power": 40,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "scorch" }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // Defender (alpha) is listed BEFORE attacker (beta) to verify side-order symmetry.
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["scorch-hit"], health: 100, speed: 10)
                    .AddToken("guarded"),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["scorch-hit"],
                    health: 100,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "veil-piercer" }),
            ],
            ["left", "right"]);
        state.GetSide("left").Tokens.Add(new StateToken("side-screen"));
        state.GetSide("left").Tokens.Add(new StateToken("side-ward"));

        var result = engine.ExecuteRound(state, TurnChoice.UseTechnique("beta", "scorch-hit", "alpha"));

        // Bypassed guarded (no FailAction), side-screen (full 40 damage, not 20), and side-ward (scorch landed!).
        Assert.Equal(60, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.True(result.State.GetCombatant("alpha").HasToken("scorch"));
    }

    [Fact]
    public void Json_BypassTokenTag_multiplies_damage_against_invulnerable_token_preserves_health_floor_and_leaves_normal_target_at_1x()
    {
        const string json = """
        {
          "id": "invulnerable-bypass-pack",
          "ruleset": {
            "id": "invulnerable-bypass-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "equipment" } ],
            "tokens": [
              {
                "id": "burrowed",
                "scope": "combatant",
                "tags": [ "subsurface", "invulnerable" ],
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "invulnerable",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              }
            ],
            "traits": [
              {
                "id": "endure-band",
                "slotId": "equipment",
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "preserveHealthFloor",
                    "target": "sourceOwner",
                    "amount": 1,
                    "detailId": "endure.one",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "tremor",
                "displayName": "Tremor",
                "categoryId": "melee",
                "power": 30,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "bypassTokenTag",
                    "tokenTag": "subsurface",
                    "damageMultiplier": 2,
                    "detailId": "bypass.subsurface"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // 1. Target IS burrowed -> bypasses invulnerability AND deals 2x damage (60).
        var burrowedState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["tremor"], health: 100, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["tremor"], health: 100, speed: 10)
                    .AddToken("burrowed"),
            ],
            ["left", "right"]);

        var burrowedResult = engine.ExecuteRound(burrowedState, TurnChoice.UseTechnique("alpha", "tremor", "beta"));
        Assert.Equal(40, burrowedResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(burrowedResult.Calculations.Single().Modifiers, m => m.Label == "bypass.subsurface" && m.Operand == 2m);

        // 2. Target is NOT burrowed -> deals normal 1x damage (30) and records no bypass modifier.
        var normalState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["tremor"], health: 100, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["tremor"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var normalResult = engine.ExecuteRound(normalState, TurnChoice.UseTechnique("alpha", "tremor", "beta"));
        Assert.Equal(70, normalResult.State.GetCombatant("beta").CurrentHealth);
        Assert.DoesNotContain(normalResult.Calculations.Single().Modifiers, m => m.Label == "bypass.subsurface");

        // 3. Burrowed target with 50 HP and PreserveHealthFloor(1) survives the doubled 60 damage at 1 HP!
        var endureState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["tremor"], health: 100, speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["tremor"],
                    health: 50,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "endure-band" })
                    .AddToken("burrowed"),
            ],
            ["left", "right"]);

        var endureResult = engine.ExecuteRound(endureState, TurnChoice.UseTechnique("alpha", "tremor", "beta"));
        Assert.Equal(1, endureResult.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void BypassTokenTag_in_ModifyDamage_applies_once_per_hit_in_multihit_without_compounding()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("side-screen", TokenScope.Side)
            {
                Tags = ["screen"],
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(0.5m), "screen.halve")
                        .When(GuardExpression.SourceSideIsTargetSide()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("screen-shredder")
            {
                DisplayName = "Screen Shredder",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetHitCount(EffectPhase.DetermineHitCount, FormulaExpression.Constant(3)),
                    EffectAtom.BypassTokenTag(EffectPhase.ModifyDamage, "screen", FormulaExpression.Constant(1.5m), "shred.bonus"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["screen-shredder"], health: 200, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, speed: 10),
            ],
            ["left", "right"]);
        state.GetSide("right").Tokens.Add(new StateToken("side-screen"));

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "screen-shredder", "beta"));

        // Each of the 3 hits ignores side-screen and deals 20 * 1.5 = 30 (never compounding across hits!).
        Assert.Equal([30m, 30m, 30m], result.Calculations.Select(c => c.FinalValue).ToArray());
        Assert.Equal(110, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Json_ReverseActionOrder_in_PlanPriority_inverts_speed_order_within_same_priority_while_preserving_priority_brackets_and_ties()
    {
        const string json = """
        {
          "id": "reverse-order-pack",
          "ruleset": {
            "id": "reverse-order-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "tokens": [
              {
                "id": "inverted-field",
                "scope": "field",
                "effects": [
                  { "phase": "planPriority", "kind": "reverseActionOrder" }
                ]
              }
            ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "categoryId": "melee", "power": 10, "accuracy": 100 },
              { "id": "quick-jab", "displayName": "Quick Jab", "categoryId": "melee", "power": 10, "accuracy": 100, "priority": 1 }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // 1. Same priority (0): slower beta (tempo 10) acts BEFORE faster alpha (tempo 50) under inverted-field!
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab", "quick-jab"], speed: 50),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab", "quick-jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("inverted-field");

        var samePriority = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        var usedOrder1 = samePriority.Messages
            .Where(m => m.Kind == BattleEventKind.TechniqueUsed)
            .Select(m => m.SubjectId!)
            .ToArray();
        Assert.Equal(new[] { "beta", "alpha" }, usedOrder1);

        // 2. Higher priority (+1) on faster alpha STILL acts BEFORE priority 0 on slower beta!
        var diffPriority = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "quick-jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        var usedOrder2 = diffPriority.Messages
            .Where(m => m.Kind == BattleEventKind.TechniqueUsed)
            .Select(m => m.SubjectId!)
            .ToArray();
        Assert.Equal(new[] { "alpha", "beta" }, usedOrder2);

        // 3. Equal speed tie still breaks deterministically by choice Sequence.
        var tieState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 20),
            ],
            ["left", "right"])
            .AddFieldToken("inverted-field");

        var tieResult = engine.ExecuteRound(
            tieState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        var tieOrder = tieResult.Messages
            .Where(m => m.Kind == BattleEventKind.TechniqueUsed)
            .Select(m => m.SubjectId!)
            .ToArray();
        Assert.Equal(new[] { "alpha", "beta" }, tieOrder);
    }

    [Fact]
    public void Json_UserBench_and_UserTeam_selectors_clear_party_statuses_skip_defeated_allies_and_support_team_guards()
    {
        const string json = """
        {
          "id": "team-scope-pack",
          "ruleset": {
            "id": "team-scope-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "tokens": [
              { "id": "scorch", "scope": "combatant", "tags": [ "major-status" ] },
              { "id": "chill", "scope": "combatant", "tags": [ "major-status" ] },
              { "id": "focus-mark", "scope": "combatant", "tags": [ "benign" ] }
            ],
            "techniques": [
              { "id": "jab", "displayName": "Jab", "categoryId": "melee", "power": 10, "accuracy": 100 },
              {
                "id": "bench-cleanse",
                "displayName": "Bench Cleanse",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "clearTokensByTag",
                    "target": "userBench",
                    "tokenTag": "major-status",
                    "when": { "kind": "actorHasTokenTag", "actor": "userBench", "tag": "major-status" }
                  }
                ]
              },
              {
                "id": "party-chime",
                "displayName": "Party Chime",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "clearTokensByTag",
                    "target": "userTeam",
                    "tokenTag": "major-status"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        BattleState CreatePartyState()
        {
            var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["bench-cleanse", "party-chime"], health: 100, speed: 20)
                .AddToken("scorch")
                .AddToken("focus-mark");
            var gamma = TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], health: 100, speed: 15)
                .AddToken("chill")
                .AddToken("focus-mark");
            var delta = TestCombatant.Create("delta", "left", ["neutral"], ["jab"], health: 100, speed: 15)
                .AddToken("chill");
            delta.Defeat();
            var beta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10)
                .AddToken("scorch");

            return BattleState.Create([alpha, gamma, delta, beta], ["left", "right"]);
        }

        // 1. UserBench clears living bench (gamma) only; leaves active alpha, defeated delta, and opponent beta untouched.
        var benchResult = engine.ExecuteRound(CreatePartyState(), TurnChoice.UseTechnique("alpha", "bench-cleanse", "alpha"));
        Assert.True(benchResult.State.GetCombatant("alpha").HasToken("scorch"));
        Assert.False(benchResult.State.GetCombatant("gamma").HasToken("chill"));
        Assert.True(benchResult.State.GetCombatant("gamma").HasToken("focus-mark"));
        Assert.True(benchResult.State.GetCombatant("delta").HasToken("chill"));
        Assert.True(benchResult.State.GetCombatant("beta").HasToken("scorch"));

        // 2. UserTeam clears both active alpha and living bench gamma; skips defeated delta and opponent beta.
        var teamResult = engine.ExecuteRound(CreatePartyState(), TurnChoice.UseTechnique("alpha", "party-chime", "alpha"));
        Assert.False(teamResult.State.GetCombatant("alpha").HasToken("scorch"));
        Assert.True(teamResult.State.GetCombatant("alpha").HasToken("focus-mark"));
        Assert.False(teamResult.State.GetCombatant("gamma").HasToken("chill"));
        Assert.True(teamResult.State.GetCombatant("gamma").HasToken("focus-mark"));
        Assert.True(teamResult.State.GetCombatant("delta").HasToken("chill"));
        Assert.True(teamResult.State.GetCombatant("beta").HasToken("scorch"));
    }

    [Fact]
    public void Enum_ordinals_for_AtomKind_and_ActorSelector_are_preserved()
    {
        Assert.Equal(29, (int)AtomKind.ModifyStatStageDelta);
        Assert.Equal(30, (int)AtomKind.SetTraitSlot);
        Assert.Equal(31, (int)AtomKind.SwapTraitSlot);
        Assert.Equal(32, (int)AtomKind.SuppressTraits);
        Assert.Equal(33, (int)AtomKind.SetAffinities);
        Assert.Equal(34, (int)AtomKind.AddAffinity);
        Assert.Equal(35, (int)AtomKind.ClearAffinity);
        Assert.Equal(36, (int)AtomKind.ModifyResource);
        Assert.Equal(37, (int)AtomKind.ModifyResourceCost);
        Assert.Equal(38, (int)AtomKind.TransferStatStages);
        Assert.Equal(39, (int)AtomKind.CopyStatStages);
        Assert.Equal(40, (int)AtomKind.StealPositiveStatStages);
        Assert.Equal(41, (int)AtomKind.ModifyChance);
        Assert.Equal(42, (int)AtomKind.ModifyBasePower);
        Assert.Equal(43, (int)AtomKind.OverrideTechniqueAffinity);
        Assert.Equal(44, (int)AtomKind.OverrideOffenseStat);
        Assert.Equal(45, (int)AtomKind.OverrideDefenseStat);
        Assert.Equal(46, (int)AtomKind.BypassTokenTag);
        Assert.Equal(47, (int)AtomKind.ReverseActionOrder);

        Assert.Equal(8, (int)ActorSelector.Field);
        Assert.Equal(9, (int)ActorSelector.UserBench);
        Assert.Equal(10, (int)ActorSelector.UserTeam);
    }

    [Theory]
    [InlineData("""{ "phase": "afterAction", "kind": "setTraitSlot", "target": "target", "traitSlotId": "passive" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "setTraitSlot", "target": "target", "traitSlotId": "passive", "traitId": "t1", "sourceActor": "user" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "setTraitSlot", "target": "field", "traitSlotId": "passive", "traitId": "t1" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "swapTraitSlot", "target": "target" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "swapTraitSlot", "traitSlotId": "passive", "target": "userTeam" }""")]
    [InlineData("""{ "phase": "beforeAction", "kind": "suppressTraits", "target": "userSide" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "setAffinities", "target": "target", "affinityIds": [] }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "setAffinities", "target": "target", "affinityIds": [ "neutral" ], "sourceActor": "user" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "addAffinity", "target": "target" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "removeAffinity", "target": "field", "affinityId": "neutral" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "modifyResource", "target": "target" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "modifyResource", "target": "target", "techniqueScope": "specific", "amount": -1 }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "modifyResource", "target": "target", "techniqueScope": "lastUsed", "techniqueId": "jab", "amount": -1 }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "modifyResourceCost", "amount": 1 }""")]
    [InlineData("""{ "phase": "beforeAction", "kind": "modifyResourceCost" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "transferStatStages", "target": "userTeam" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "copyStatStages", "sourceActor": "field" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "stealPositiveStatStages", "target": "userBench" }""")]
    [InlineData("""{ "phase": "endRound", "kind": "modifyChance", "amount": 2 }""")]
    [InlineData("""{ "phase": "modifyDamage", "kind": "modifyBasePower", "amount": 50 }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "overrideTechniqueAffinity", "affinityId": "neutral" }""")]
    [InlineData("""{ "phase": "beforeAction", "kind": "overrideTechniqueAffinity", "affinityId": "neutral", "sourceActor": "user" }""")]
    [InlineData("""{ "phase": "modifyDamage", "kind": "overrideOffenseStat", "statId": "guard" }""")]
    [InlineData("""{ "phase": "beforeAction", "kind": "overrideDefenseStat", "statId": "guard", "sourceActor": "userTeam" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "bypassTokenTag", "tokenTag": "screen" }""")]
    [InlineData("""{ "phase": "beforeAction", "kind": "bypassTokenTag", "tokenTag": "screen", "amount": 2, "damageMultiplier": 2 }""")]
    [InlineData("""{ "phase": "beforeAction", "kind": "reverseActionOrder" }""")]
    [InlineData("""{ "phase": "planPriority", "kind": "reverseActionOrder", "amount": 1 }""")]
    [InlineData("""{ "phase": "beforeAction", "kind": "overrideOffenseStat", "statId": "guard", "target": "target" }""")]
    [InlineData("""{ "phase": "beforeAction", "kind": "modifyBasePower", "amount": 50, "target": "user" }""")]
    public void ContentPackLoader_rejects_invalid_combat_mutation_atoms(string effectJson)
    {
        var json = $$"""
        {
          "id": "invalid-mutation-pack",
          "ruleset": {
            "id": "invalid-mutation-rules",
            "techniques": [
              {
                "id": "probe",
                "displayName": "Probe",
                "categoryId": "utility",
                "effects": [ {{effectJson}} ]
              }
            ]
          }
        }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));
    }

    [Fact]
    public void ContentPackLoader_preserves_legacy_atom_lenience_for_stray_fields()
    {
        const string json = """
        {
          "id": "legacy-lenience-pack",
          "ruleset": {
            "id": "legacy-lenience-rules",
            "techniques": [
              {
                "id": "legacy-jab",
                "displayName": "Legacy Jab",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "heal",
                    "target": "user",
                    "amount": 5,
                    "affinityId": "ignored",
                    "traitId": "ignored",
                    "sourceActor": "ignored"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.Single(pack.Ruleset.Techniques);
    }

    [Fact]
    public void ContentPackValidator_validates_combat_mutation_atoms_and_selectors_in_strict_authoring_and_patch_modes()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddTrait(new TraitDefinition("equip-only", "equipment"))
            .AddTechnique(new TechniqueDefinition("invalid-mutations")
            {
                DisplayName = "Invalid Mutations",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.SetTraitSlot(EffectPhase.AfterAction, ActorSelector.Target, "passive", "equip-only"),
                    EffectAtom.SetAffinities(EffectPhase.AfterAction, ActorSelector.Target, ["missing-aff"]),
                    EffectAtom.AddAffinity(EffectPhase.AfterAction, ActorSelector.Target, "missing-aff"),
                    EffectAtom.ClearAffinity(EffectPhase.AfterAction, ActorSelector.Target, "missing-aff"),
                    EffectAtom.ModifyResource(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(-1), ResourceTechniqueScope.Specific, "missing-tech"),
                    EffectAtom.ModifyResourceCost(EffectPhase.AfterAction, FormulaExpression.Constant(1)),
                    EffectAtom.OverrideTechniqueAffinity(EffectPhase.BeforeAction, "missing-aff"),
                    EffectAtom.OverrideOffenseStat(EffectPhase.BeforeAction, "missing-stat"),
                    EffectAtom.OverrideDefenseStat(EffectPhase.BeforeAction, "missing-stat"),
                    EffectAtom.ReverseActionOrder(EffectPhase.BeforeAction),
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = AtomKind.SwapTraitSlot,
                        TraitSlotId = "passive",
                        SourceActor = ActorSelector.User,
                        Target = ActorSelector.UserTeam,
                    },
                ],
            })
            .Build();

        var pack = new ContentPackDefinition("invalid-refs-pack", rules, new PresentationDefinition([], [], []), "hash");
        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.False(authoring.IsValid);

        Assert.Contains(strict.Issues, i => i.Code == "trait-slot-mismatch" && i.Path == "ruleset.techniques.invalid-mutations.effects[0].traitId");
        Assert.Contains(strict.Issues, i => i.Code == "missing-affinity" && i.Path == "ruleset.techniques.invalid-mutations.effects[1].affinityIds[0]");
        Assert.Contains(strict.Issues, i => i.Code == "missing-affinity" && i.Path == "ruleset.techniques.invalid-mutations.effects[2].affinityId");
        Assert.Contains(strict.Issues, i => i.Code == "missing-affinity" && i.Path == "ruleset.techniques.invalid-mutations.effects[3].affinityId");
        Assert.Contains(strict.Issues, i => i.Code == "missing-technique" && i.Path == "ruleset.techniques.invalid-mutations.effects[4].techniqueId");
        Assert.Contains(strict.Issues, i => i.Code == "invalid-atom-phase" && i.Path == "ruleset.techniques.invalid-mutations.effects[5].phase");
        Assert.Contains(strict.Issues, i => i.Code == "missing-affinity" && i.Path == "ruleset.techniques.invalid-mutations.effects[6].affinityId");
        Assert.Contains(strict.Issues, i => i.Code == "missing-stat" && i.Path == "ruleset.techniques.invalid-mutations.effects[7].statId");
        Assert.Contains(strict.Issues, i => i.Code == "missing-stat" && i.Path == "ruleset.techniques.invalid-mutations.effects[8].statId");
        Assert.Contains(strict.Issues, i => i.Code == "invalid-atom-phase" && i.Path == "ruleset.techniques.invalid-mutations.effects[9].phase");
        Assert.Contains(strict.Issues, i => i.Code == "invalid-atom-selector" && i.Path == "ruleset.techniques.invalid-mutations.effects[10].target");

        // Authoring downgrades missing-* to Warning while keeping structural/mismatch errors as Error.
        Assert.Contains(authoring.Issues, i => i.Code == "missing-affinity" && i.Severity == ContentPackValidationSeverity.Warning);
        Assert.Contains(authoring.Issues, i => i.Code == "trait-slot-mismatch" && i.Severity == ContentPackValidationSeverity.Error);
        Assert.Contains(authoring.Issues, i => i.Code == "invalid-atom-phase" && i.Severity == ContentPackValidationSeverity.Error);
        Assert.Contains(authoring.Issues, i => i.Code == "invalid-atom-selector" && i.Severity == ContentPackValidationSeverity.Error);

        // Patch structural validation catches invalid phase/selector even before composition.
        var patchPack = new ContentPackDefinition(
            "bad-patch-pack",
            new RulesetDefinition("bad-patch-pack"),
            new PresentationDefinition([], [], []),
            "patch-hash")
        {
            Patches = new RulesetPatchSet
            {
                Techniques =
                [
                    new TechniquePatchDefinition("jab")
                    {
                        Effects = new EffectListPatch
                        {
                            Add = [EffectAtom.ReverseActionOrder(EffectPhase.AfterAction)],
                        },
                    },
                ],
            },
        };

        var patchValidation = ContentPackValidator.ValidateComposition(patchPack);
        Assert.Contains(patchValidation.Issues, i => i.Code == "invalid-atom-phase" && i.Severity == ContentPackValidationSeverity.Error);
    }

    [Fact]
    public void BypassTokenTag_does_not_multiply_damage_when_only_attacker_or_attacker_side_holds_matching_token()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("burrowed", TokenScope.Combatant)
            {
                Tags = ["subsurface"],
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "invulnerable")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddToken(new TokenDefinition("side-screen", TokenScope.Side)
            {
                Tags = ["screen"],
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(0.5m), "screen.halve")
                        .When(GuardExpression.SourceSideIsTargetSide()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("tremor")
            {
                DisplayName = "Tremor",
                CategoryId = "melee",
                Power = 30,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.BypassTokenTag(EffectPhase.BeforeAction, "subsurface", FormulaExpression.Constant(2m), "bypass.subsurface"),
                    EffectAtom.BypassTokenTag(EffectPhase.BeforeAction, "screen", FormulaExpression.Constant(2m), "bypass.screen"),
                ],
            })
            .Build();

        // Only attacker alpha (and alpha's side) hold burrowed/side-screen; target beta has neither.
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["tremor"], health: 100, speed: 20)
                    .AddToken("burrowed"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);
        state.GetSide("left").Tokens.Add(new StateToken("side-screen"));

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "tremor", "beta"));

        // Must deal normal 1x damage (30), NOT multiplied by attacker's own tokens!
        Assert.Equal(70, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Empty(result.Calculations.Single().Modifiers);
    }

    [Fact]
    public void ModifyResource_and_ModifyResourceCost_handle_saturated_deltas_without_overflow()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("extreme-tax", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyResourceCost(EffectPhase.BeforeAction, FormulaExpression.Constant(decimal.MaxValue))
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("pulse")
            {
                DisplayName = "Pulse",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                BaseResource = 5,
                ResourceCost = 1,
                Effects =
                [
                    EffectAtom.ModifyResource(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Constant(decimal.MaxValue)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                new CombatantState(
                    "alpha",
                    "alpha-archetype",
                    "alpha",
                    "left",
                    ["neutral"],
                    new Dictionary<string, int> { ["vitality"] = 100, ["force"] = 20, ["guard"] = 20, ["tempo"] = 20 },
                    100,
                    ["pulse"],
                    new Dictionary<string, string>(),
                    TechniqueResources: new Dictionary<string, int> { ["pulse"] = 3 }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["pulse"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "extreme-tax" }),
            ],
            ["left", "right"]);

        // BeforeAction cost saturates to int.MaxValue -> drains 3 to 0 safely;
        // AfterAction ModifyResource saturates to +int.MaxValue -> clamps to BaseResource (5) safely.
        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "pulse", "beta"));

        Assert.Equal(90, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(5, result.State.GetCombatant("alpha").GetTechniqueResource("pulse"));
    }

    [Fact]
    public void ModifyChance_on_trait_in_AfterAction_scales_same_phase_technique_secondary_effect()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("scorch", TokenScope.Combatant))
            .AddTrait(new TraitDefinition("after-action-cloak", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyChance(EffectPhase.AfterAction, FormulaExpression.Constant(0m))
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("cinder-tap")
            {
                DisplayName = "Cinder Tap",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "scorch")
                        .WithChance(FormulaExpression.Constant(50m)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["cinder-tap"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["cinder-tap"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "after-action-cloak" }),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "cinder-tap", "beta"));

        Assert.False(result.State.GetCombatant("beta").HasToken("scorch"));
    }

    [Fact]
    public void BypassTokenTag_does_not_leak_into_self_targeted_recoil_or_self_stat_child_contexts_across_multihit()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("ward-token", TokenScope.Combatant)
            {
                Tags = ["ward"],
                Effects =
                [
                    EffectAtom.CancelProposal(EffectPhase.BeforeDirectDamage, "ward.block-direct")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                    EffectAtom.CancelProposal(EffectPhase.BeforeStatStageChange, "ward.block-stage")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("double-recoil-tap")
            {
                DisplayName = "Double Recoil Tap",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetHitCount(EffectPhase.DetermineHitCount, FormulaExpression.Constant(2)),
                    EffectAtom.BypassTokenTag(EffectPhase.BeforeAction, "ward", FormulaExpression.Constant(2m), "bypass.ward"),
                    EffectAtom.DealDamage(EffectPhase.AfterHit, ActorSelector.User, FormulaExpression.Constant(5m)),
                    EffectAtom.ModifyStatStage(EffectPhase.AfterHit, ActorSelector.User, "guard", FormulaExpression.Constant(-1m)),
                ],
            })
            .Build();

        // Only attacker alpha holds ward-token; defender beta does NOT hold any ward token.
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["double-recoil-tap"], health: 100, speed: 20)
                    .AddToken("ward-token"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "double-recoil-tap", "beta"));

        // 1. Neither hit against beta is doubled ([20, 20], NOT [20, 40]).
        Assert.Equal([20m, 20m], result.Calculations.Select(c => c.FinalValue).ToArray());
        Assert.Equal(60, result.State.GetCombatant("beta").CurrentHealth);
        // 2. Attacker's own ward-token was NOT bypassed for attacker's own recoil or self-drop.
        Assert.Equal(100, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(0, result.State.GetCombatant("alpha").GetStatStage("guard"));
    }

    [Fact]
    public void ModifyChance_in_AfterHit_does_not_compound_across_hits_in_multihit_while_BeforeAction_applies_to_each_hit()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("scorch", TokenScope.Combatant))
            .AddTechnique(new TechniqueDefinition("triple-afterhit-boost")
            {
                DisplayName = "Triple AfterHit Boost",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetHitCount(EffectPhase.DetermineHitCount, FormulaExpression.Constant(3)),
                    EffectAtom.ModifyChance(EffectPhase.AfterHit, FormulaExpression.Constant(2m)),
                    EffectAtom.ApplyToken(EffectPhase.AfterHit, ActorSelector.Target, "scorch")
                        .WithChance(FormulaExpression.Constant(30m)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("triple-beforeaction-boost")
            {
                DisplayName = "Triple BeforeAction Boost",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetHitCount(EffectPhase.DetermineHitCount, FormulaExpression.Constant(3)),
                    EffectAtom.ModifyChance(EffectPhase.BeforeAction, FormulaExpression.Constant(2m)),
                    EffectAtom.ApplyToken(EffectPhase.AfterHit, ActorSelector.Target, "scorch")
                        .WithChance(FormulaExpression.Constant(30m)),
                ],
            })
            .Build();

        // With RNG always returning 99: 30% * 2 = 60% < 99 on EVERY hit -> 3 ChanceFailed events (never compounding to 120%!).
        var afterHitState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["triple-afterhit-boost"], health: 100, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var afterHitResult = new BattleEngine(rules, new SequenceRandomSource([99, 99, 99])).ExecuteRound(
            afterHitState,
            TurnChoice.UseTechnique("alpha", "triple-afterhit-boost", "beta"));

        Assert.Equal(3, afterHitResult.Messages.Count(m => m.Kind == BattleEventKind.ChanceFailed));
        Assert.False(afterHitResult.State.GetCombatant("beta").HasToken("scorch"));

        // BeforeAction ModifyChance (x2) still applies uniformly across all 3 hits (roll 55 succeeds on hit 1, 2, 3 -> 60% > 55).
        var beforeActionState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["triple-beforeaction-boost"], health: 100, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var beforeActionResult = new BattleEngine(rules, new SequenceRandomSource([55, 55, 55])).ExecuteRound(
            beforeActionState,
            TurnChoice.UseTechnique("alpha", "triple-beforeaction-boost", "beta"));

        Assert.True(beforeActionResult.State.GetCombatant("beta").HasToken("scorch"));
        Assert.Equal(0, beforeActionResult.Messages.Count(m => m.Kind == BattleEventKind.ChanceFailed));
    }

    [Fact]
    public void TransferStatStages_ignores_defeated_or_opposing_side_incoming_replacement()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("stage-relay")
            {
                DisplayName = "Stage Relay",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.TransferStatStages(EffectPhase.AfterAction),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // Defeated same-side reserve -> TransferStatStages safely no-ops.
        var alpha1 = TestCombatant.Create("alpha", "left", ["neutral"], ["stage-relay"], speed: 20);
        alpha1.ChangeStatStage("force", 2);
        var defeatedReserve = TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 15);
        defeatedReserve.Defeat();
        var r1 = engine.ExecuteRound(
            BattleState.Create([alpha1, defeatedReserve, TestCombatant.Create("beta", "right", ["neutral"], ["jab"])], ["left", "right"]),
            TurnChoice.UseTechnique("alpha", "stage-relay", "alpha", incomingCombatantId: "gamma"));
        Assert.Equal(2, r1.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Empty(r1.State.GetCombatant("gamma").StatStages);

        // Opposing-side combatant -> TransferStatStages safely no-ops.
        var alpha2 = TestCombatant.Create("alpha", "left", ["neutral"], ["stage-relay"], speed: 20);
        alpha2.ChangeStatStage("force", 2);
        var r2 = engine.ExecuteRound(
            BattleState.Create([alpha2, TestCombatant.Create("beta", "right", ["neutral"], ["jab"])], ["left", "right"]),
            TurnChoice.UseTechnique("alpha", "stage-relay", "alpha", incomingCombatantId: "beta"));
        Assert.Equal(2, r2.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Empty(r2.State.GetCombatant("beta").StatStages);
    }

    [Fact]
    public void StealPositiveStatStages_strips_source_boosts_even_when_destination_interception_cancels_the_gain()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("no-stage-changes", "passive")
            {
                Effects =
                [
                    EffectAtom.CancelProposal(EffectPhase.BeforeStatStageChange)
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("siphon-strike")
            {
                DisplayName = "Siphon Strike",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                Effects = [EffectAtom.StealPositiveStatStages(EffectPhase.BeforeAction)],
            })
            .Build();

        var alpha = TestCombatant.Create(
            "alpha",
            "left",
            ["neutral"],
            ["siphon-strike"],
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "no-stage-changes" });
        var beta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"]);
        beta.ChangeStatStage("force", 3);
        beta.ChangeStatStage("guard", -1);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            BattleState.Create([alpha, beta], ["left", "right"]),
            TurnChoice.UseTechnique("alpha", "siphon-strike", "beta"));

        Assert.Equal(0, result.State.GetCombatant("beta").GetStatStage("force"));
        Assert.Equal(-1, result.State.GetCombatant("beta").GetStatStage("guard"));
        Assert.Equal(0, result.State.GetCombatant("alpha").GetStatStage("force"));
    }

    [Fact]
    public void ContentPackValidator_rejects_UserBench_and_UserTeam_on_single_actor_atoms_guards_and_formulas()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("mark", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddTechnique(new TechniqueDefinition("bad-multi-selectors")
            {
                DisplayName = "Bad Multi Selectors",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.ForceSwitch(EffectPhase.AfterAction, ActorSelector.UserBench),
                    EffectAtom.SetTechniqueLock(EffectPhase.AfterAction, ActorSelector.UserTeam, "choice"),
                    EffectAtom.PreserveHealthFloor(EffectPhase.ModifyDamage, ActorSelector.UserTeam, FormulaExpression.Constant(1m), "floor"),
                    EffectAtom.BlockTokenApplication(EffectPhase.BeforeTokenApply, ActorSelector.UserTeam, "affliction"),
                    EffectAtom.Heal(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.MaxHealth(ActorSelector.UserTeam))
                        .When(GuardExpression.ActorHealthAtOrBelowFraction(ActorSelector.UserBench, 1, 2)),
                    EffectAtom.Heal(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.TokenStacks(ActorSelector.UserTeam, "mark"))
                        .When(GuardExpression.PropertyEquals(ActorSelector.UserTeam, "flag", PropertyValue.FromBoolean(true))),
                    EffectAtom.Heal(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Property(ActorSelector.UserBench, "score")),
                    EffectAtom.Heal(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.TokenRoundsActive(ActorSelector.UserTeam, "mark")),
                ],
            })
            .Build();

        var pack = new ContentPackDefinition("bad-multi-pack", rules, new PresentationDefinition([], [], []), "hash");
        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        foreach (var result in new[] { strict, authoring })
        {
            Assert.False(result.IsValid);
            Assert.Contains(result.Issues, i => i.Code == "invalid-atom-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[0].target");
            Assert.Contains(result.Issues, i => i.Code == "invalid-atom-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[1].target");
            Assert.Contains(result.Issues, i => i.Code == "invalid-atom-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[2].target");
            Assert.Contains(result.Issues, i => i.Code == "invalid-atom-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[3].target");
            Assert.Contains(result.Issues, i => i.Code == "invalid-formula-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[4].amount.actor");
            Assert.Contains(result.Issues, i => i.Code == "invalid-guard-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[4].guard.actor");
            Assert.Contains(result.Issues, i => i.Code == "invalid-formula-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[5].amount.actor");
            Assert.Contains(result.Issues, i => i.Code == "invalid-guard-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[5].guard.actor");
            Assert.Contains(result.Issues, i => i.Code == "invalid-formula-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[6].amount.actor");
            Assert.Contains(result.Issues, i => i.Code == "invalid-formula-selector" && i.Path == "ruleset.techniques.bad-multi-selectors.effects[7].amount.actor");
        }
    }

    [Fact]
    public void SuppressTraits_suppresses_trait_tag_guards_inside_legacy_BlockTokenApplication_blockers()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("scorch", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddToken(new TokenDefinition("field-trait-ward", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.Target, "affliction")
                        .When(GuardExpression.ActorHasTraitTag(ActorSelector.Target, "warded")),
                ],
            })
            .AddTrait(new TraitDefinition("warded-shell", "passive") { Tags = ["warded"] })
            .AddTechnique(new TechniqueDefinition("pierce-scorch")
            {
                DisplayName = "Pierce Scorch",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.SuppressTraits(EffectPhase.BeforeAction, ActorSelector.Target, slotId: "passive"),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "scorch"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["pierce-scorch"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "warded-shell" }),
            ],
            ["left", "right"])
            .AddFieldToken("field-trait-ward");

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "pierce-scorch", "beta"));

        // Because beta's passive warded-shell is suppressed, the field blocker's ActorHasTraitTag(Target, "warded")
        // evaluates to false, allowing scorch to land.
        Assert.True(result.State.GetCombatant("beta").HasToken("scorch"));
    }

    [Fact]
    public void Combat_mutation_atoms_preserve_deterministic_replays_and_consume_zero_extra_rng_when_unused()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("ember")
            .AddAffinity("aqua")
            .SetAffinity("aqua", "ember", 2m)
            .AddToken(new TokenDefinition("inverted-field", TokenScope.Field)
            {
                Effects = [EffectAtom.ReverseActionOrder(EffectPhase.PlanPriority)],
            })
            .AddTechnique(new TechniqueDefinition("drench-strike")
            {
                DisplayName = "Drench Strike",
                AffinityId = "aqua",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetAffinities(EffectPhase.BeforeAction, ActorSelector.Target, ["ember"]),
                ],
            })
            .Build();

        var initial = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["drench-strike", "jab"], health: 120, speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 120, speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("inverted-field");

        TurnChoice[] choices =
        [
            TurnChoice.UseTechnique("alpha", "drench-strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"),
        ];

        var recordedResult = new BattleEngine(rules, new SeededRandomSource(42)).ExecuteRound(initial, choices);
        var manifest = BattleReplayManifest.Capture(
            rulesetVersion: "1.0.0",
            contentHash: "mutation-replay-hash",
            seed: 42,
            choices,
            recordedResult);

        var verification = BattleReplayRunner.Run(rules, initial, manifest, "1.0.0", "mutation-replay-hash");
        Assert.True(verification.MatchesManifest);

        // Zero extra RNG draws on a plain jab round.
        var rng = new CountingRandomSource(0);
        new BattleEngine(TestRules.BasicBuilder().Build(), rng).ExecuteRound(
            BattleState.Create(
                [
                    TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, speed: 20),
                    TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
                ],
                ["left", "right"]),
            TurnChoice.UseTechnique("alpha", "jab", "beta"));
        Assert.Equal(0, rng.CallCount);
    }

    private sealed class CountingRandomSource(int fixedValue) : IRandomSource
    {
        public int CallCount { get; private set; }

        public int Next(int exclusiveMax)
        {
            CallCount++;
            return fixedValue % exclusiveMax;
        }
    }
}
