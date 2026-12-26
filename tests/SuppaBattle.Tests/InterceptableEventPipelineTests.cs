using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class InterceptableEventPipelineTests
{
    [Fact]
    public void Json_recoil_immunity_passive_cancels_recoil_direct_damage_without_affecting_normal_attacks_or_other_direct_damage()
    {
        const string json = """
        {
          "id": "recoil-immunity-pack",
          "ruleset": {
            "id": "recoil-immunity-rules",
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
                "id": "scorch-burn",
                "scope": "combatant",
                "effects": [
                  {
                    "phase": "endRound",
                    "kind": "dealDamage",
                    "target": "sourceOwner",
                    "amount": 10,
                    "sourceTags": [ "status", "indirect" ],
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              }
            ],
            "traits": [
              {
                "id": "recoil-cushion",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeDirectDamage",
                    "kind": "cancelProposal",
                    "detailId": "recoil.negated",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "damageHasSourceTag", "tag": "recoil" }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "reckless-charge",
                "displayName": "Reckless Charge",
                "categoryId": "melee",
                "power": 30,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "user",
                    "amount": 15,
                    "sourceTags": [ "recoil", "indirect" ],
                    "when": { "kind": "damageDealt" }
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
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["reckless-charge"],
                    health: 100,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "recoil-cushion" })
                    .AddToken("scorch-burn"),
                TestCombatant.Create("beta", "right", ["neutral"], ["reckless-charge"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var result = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "reckless-charge", "beta"),
            TurnChoice.UseTechnique("beta", "reckless-charge", "alpha"));

        // alpha: took 30 attack damage from beta + 10 burn damage = 60 HP (0 recoil!).
        Assert.Equal(60, result.State.GetCombatant("alpha").CurrentHealth);
        // beta: took 30 attack damage from alpha + 15 recoil damage = 55 HP.
        Assert.Equal(55, result.State.GetCombatant("beta").CurrentHealth);
        // No recoil DamageApplied event for alpha.
        Assert.DoesNotContain(result.Messages, m =>
            m.Kind == BattleEventKind.DamageApplied &&
            m.SubjectId == "alpha" &&
            m.SourceId == "reckless-charge" &&
            m.Value == 15);
    }

    [Fact]
    public void Json_indirect_damage_immunity_and_scaling_passives_intercept_hazard_weather_and_status_direct_damage()
    {
        const string json = """
        {
          "id": "indirect-guard-pack",
          "ruleset": {
            "id": "indirect-guard-rules",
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
                "id": "entry-thorns",
                "scope": "side",
                "effects": [
                  {
                    "phase": "switchIn",
                    "kind": "dealDamage",
                    "target": "incoming",
                    "amount": 20,
                    "sourceTags": [ "hazard", "indirect" ],
                    "when": { "kind": "sourceSideIsTargetSide" }
                  }
                ]
              },
              {
                "id": "ash-storm",
                "scope": "field",
                "effects": [
                  {
                    "phase": "endRound",
                    "kind": "dealDamage",
                    "target": "user",
                    "amount": 12,
                    "sourceTags": [ "weather", "indirect" ]
                  }
                ]
              }
            ],
            "traits": [
              {
                "id": "indirect-shield",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeDirectDamage",
                    "kind": "cancelProposal",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "damageHasSourceTag", "tag": "indirect" }
                      ]
                    }
                  }
                ]
              },
              {
                "id": "indirect-dampener",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeDirectDamage",
                    "kind": "modifyDamage",
                    "amount": 0.5,
                    "detailId": "indirect.halved",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        {
                          "kind": "compareFormula",
                          "left": { "kind": "proposedDamage" },
                          "operator": ">=",
                          "right": 10
                        }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "categoryId": "melee",
                "power": 25,
                "accuracy": 100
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
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, speed: 20),
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "indirect-shield" }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "indirect-dampener" }),
            ],
            ["left", "right"])
            .AddFieldToken("ash-storm");
        state.GetSide("left").Tokens.Add(new StateToken("entry-thorns"));

        // gamma switches into entry-thorns (20 hazard) + takes beta's jab (25 attack) + ash-storm (12 weather).
        // Indirect shield cancels hazard and weather, but normal attack jab still deals 25 -> 75 HP.
        // beta takes ash-storm (12 weather), halved by indirect-dampener -> 6 damage -> 94 HP.
        var result = engine.ExecuteRound(
            state,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechniqueAgainstSide("beta", "jab", "left"));

        Assert.Equal(75, result.State.GetCombatant("gamma").CurrentHealth);
        Assert.Equal(94, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Direct_IBattleOperations_DealDamage_runs_BeforeDirectDamage_interception_with_source_tags()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("hazard-ward", "passive")
            {
                Effects =
                [
                    EffectAtom.CancelProposal(EffectPhase.BeforeDirectDamage, "hazard.ward")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.DamageHasSourceTag("hazard"))),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "hazard-ward" }),
            ],
            ["left", "right"]);

        var operations = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.Equal(0, operations.DealDamage("beta", 30, "entry-hazard", new DamageOrigin("alpha", sourceTags: ["hazard"])));
        Assert.Equal(100, state.GetCombatant("beta").CurrentHealth);
        Assert.Empty(operations.Events);

        Assert.Equal(15, operations.DealDamage("beta", 15, "direct-burn", new DamageOrigin("alpha", sourceTags: ["status"])));
        Assert.Equal(85, state.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Json_stat_drop_blocker_passive_cancels_opponent_stat_drops_while_allowing_self_drops_and_raises()
    {
        const string json = """
        {
          "id": "stat-drop-blocker-pack",
          "ruleset": {
            "id": "stat-drop-blocker-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" }, { "id": "equipment" } ],
            "traits": [
              {
                "id": "steadfast-body",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeStatStageChange",
                    "kind": "cancelProposal",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "not", "child": { "kind": "sourceOwnerIsUser" } },
                        {
                          "kind": "compareFormula",
                          "left": { "kind": "proposedStatStageDelta" },
                          "operator": "<",
                          "right": 0
                        }
                      ]
                    }
                  }
                ]
              },
              {
                "id": "entry-debuff",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "switchIn",
                    "kind": "modifyStatStage",
                    "target": "opponentActive",
                    "statId": "force",
                    "amount": -1,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "contact-slow",
                "slotId": "equipment",
                "effects": [
                  {
                    "phase": "afterHit",
                    "kind": "modifyStatStage",
                    "target": "user",
                    "statId": "tempo",
                    "amount": -1,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "drop-detector",
                "slotId": "equipment",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "sourceOwner",
                    "key": "wasLowered",
                    "value": true,
                    "when": { "kind": "actorHadStatStageLoweredThisAction", "actor": "sourceOwner" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "categoryId": "melee",
                "power": 10,
                "accuracy": 100
              },
              {
                "id": "weaken",
                "displayName": "Weaken",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "modifyStatStage",
                    "target": "target",
                    "statId": "force",
                    "amount": -2
                  }
                ]
              },
              {
                "id": "reckless-stance",
                "displayName": "Reckless Stance",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "modifyStatStage",
                    "target": "user",
                    "statId": "guard",
                    "amount": -1
                  },
                  {
                    "phase": "afterAction",
                    "kind": "modifyStatStage",
                    "target": "user",
                    "statId": "force",
                    "amount": 1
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
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab", "reckless-stance"],
                    health: 100,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string>
                    {
                        ["passive"] = "steadfast-body",
                        ["equipment"] = "drop-detector",
                    }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["weaken"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "contact-slow" }),
                TestCombatant.Create(
                    "gamma",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    speed: 15,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-debuff" }),
            ],
            ["left", "right"]);

        // Round 1: alpha hits beta (beta's contact-slow tries to drop alpha's tempo -> blocked!);
        // beta uses weaken on alpha (force -2 -> blocked! drop-detector stays unset).
        var round1 = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "weaken", "alpha"));

        var alpha1 = round1.State.GetCombatant("alpha");
        Assert.Equal(0, alpha1.GetStatStage("force"));
        Assert.Equal(0, alpha1.GetStatStage("tempo"));
        Assert.Null(alpha1.GetProperty("wasLowered"));

        // Round 2: beta switches to gamma (entry-debuff drops alpha's force -> blocked!),
        // alpha uses reckless-stance (self guard -1 AND self force +1 -> both allowed!).
        var round2 = engine.ExecuteRound(
            round1.State,
            TurnChoice.UseTechnique("alpha", "reckless-stance", "gamma"),
            TurnChoice.Switch("beta", "gamma"));

        var alpha2 = round2.State.GetCombatant("alpha");
        Assert.Equal(1, alpha2.GetStatStage("force"));
        Assert.Equal(-1, alpha2.GetStatStage("guard"));
        Assert.Equal(PropertyValue.FromBoolean(true), alpha2.GetProperty("wasLowered"));
    }

    [Fact]
    public void Json_specific_stat_drop_blocker_uses_proposedStatIs_to_protect_one_stat_only()
    {
        const string json = """
        {
          "id": "specific-stat-blocker-pack",
          "ruleset": {
            "id": "specific-stat-blocker-rules",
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
                "id": "iron-grip",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeStatStageChange",
                    "kind": "cancelProposal",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "proposedStatIs", "statId": "force" },
                        {
                          "kind": "compareFormula",
                          "left": { "kind": "proposedStatStageDelta" },
                          "operator": "<",
                          "right": 0
                        }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "debuff-both",
                "displayName": "Debuff Both",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "target", "statId": "force", "amount": -1 },
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "target", "statId": "guard", "amount": -1 }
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
                TestCombatant.Create("alpha", "left", ["neutral"], ["debuff-both"], health: 100, speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["debuff-both"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "iron-grip" }),
            ],
            ["left", "right"]);

        var result = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "debuff-both", "beta"));

        Assert.Equal(0, result.State.GetCombatant("beta").GetStatStage("force"));
        Assert.Equal(-1, result.State.GetCombatant("beta").GetStatStage("guard"));
    }

    [Fact]
    public void Json_stat_stage_multiplier_and_inverter_passives_double_invert_and_compose_before_applying()
    {
        const string json = """
        {
          "id": "stat-stage-scale-pack",
          "ruleset": {
            "id": "stat-stage-scale-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" }, { "id": "equipment" } ],
            "traits": [
              {
                "id": "stage-doubler",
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
                "id": "stage-inverter",
                "slotId": "equipment",
                "effects": [
                  {
                    "phase": "beforeStatStageChange",
                    "kind": "modifyStatStageDelta",
                    "amount": -1,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "extreme-amplifier",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeStatStageChange",
                    "kind": "modifyStatStageDelta",
                    "amount": 10000000000,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "boost-and-drop",
                "displayName": "Boost And Drop",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "force", "amount": 1 },
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "guard", "amount": -2 }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // Doubler alone: +1 -> +2, -2 -> -4.
        var doublerState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["boost-and-drop"],
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "stage-doubler" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["boost-and-drop"], speed: 10),
            ],
            ["left", "right"]);

        var doublerResult = engine.ExecuteRound(doublerState, TurnChoice.UseTechnique("alpha", "boost-and-drop", "alpha"));
        Assert.Equal(2, doublerResult.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Equal(-4, doublerResult.State.GetCombatant("alpha").GetStatStage("guard"));

        // Inverter alone: +1 -> -1, -2 -> +2.
        var inverterState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["boost-and-drop"],
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "stage-inverter" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["boost-and-drop"], speed: 10),
            ],
            ["left", "right"]);

        var inverterResult = engine.ExecuteRound(inverterState, TurnChoice.UseTechnique("alpha", "boost-and-drop", "alpha"));
        Assert.Equal(-1, inverterResult.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Equal(2, inverterResult.State.GetCombatant("alpha").GetStatStage("guard"));

        // Doubler + Inverter compose multiplicatively: +1 -> -2, -2 -> +4.
        var composedState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["boost-and-drop"],
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string>
                    {
                        ["passive"] = "stage-doubler",
                        ["equipment"] = "stage-inverter",
                    }),
                TestCombatant.Create("beta", "right", ["neutral"], ["boost-and-drop"], speed: 10),
            ],
            ["left", "right"]);

        var composedResult = engine.ExecuteRound(composedState, TurnChoice.UseTechnique("alpha", "boost-and-drop", "alpha"));
        Assert.Equal(-2, composedResult.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Equal(4, composedResult.State.GetCombatant("alpha").GetStatStage("guard"));

        // Extreme multiplier saturates safely and clamps to stat stage bounds [-6, +6].
        var extremeState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["boost-and-drop"],
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "extreme-amplifier" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["boost-and-drop"], speed: 10),
            ],
            ["left", "right"]);

        var extremeResult = engine.ExecuteRound(extremeState, TurnChoice.UseTechnique("alpha", "boost-and-drop", "alpha"));
        Assert.Equal(6, extremeResult.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Equal(-6, extremeResult.State.GetCombatant("alpha").GetStatStage("guard"));
    }

    [Fact]
    public void Json_token_exclusiveTag_blocks_conflicting_and_duplicate_exclusive_tokens_without_per_technique_guards()
    {
        const string json = """
        {
          "id": "exclusive-token-pack",
          "ruleset": {
            "id": "exclusive-token-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "tokens": [
              { "id": "burn-mark", "scope": "combatant", "tags": [ "major-status" ], "exclusiveTag": "major-status" },
              { "id": "toxin-mark", "scope": "combatant", "tags": [ "major-status" ], "exclusiveTag": "major-status" },
              { "id": "focus-note", "scope": "combatant", "tags": [ "volatile" ] },
              { "id": "sun-field", "scope": "field", "tags": [ "weather" ], "exclusiveTag": "weather" },
              { "id": "rain-field", "scope": "field", "tags": [ "weather" ], "exclusiveTag": "weather" }
            ],
            "techniques": [
              {
                "id": "apply-burn",
                "displayName": "Apply Burn",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "burn-mark" } ]
              },
              {
                "id": "apply-toxin",
                "displayName": "Apply Toxin",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "toxin-mark" } ]
              },
              {
                "id": "apply-focus",
                "displayName": "Apply Focus",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "focus-note" } ]
              },
              {
                "id": "cleanse-major",
                "displayName": "Cleanse Major",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "clearTokensByTag", "target": "target", "tokenTag": "major-status" } ]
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
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-burn", "apply-toxin", "apply-focus", "cleanse-major"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["apply-burn"], speed: 10),
            ],
            ["left", "right"]);

        // 1. Apply burn succeeds.
        var r1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "apply-burn", "beta"));
        Assert.True(r1.State.GetCombatant("beta").HasToken("burn-mark"));

        // 2. Apply toxin is blocked by exclusiveTag without any guard on apply-toxin.
        var r2 = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "apply-toxin", "beta"));
        Assert.True(r2.State.GetCombatant("beta").HasToken("burn-mark"));
        Assert.False(r2.State.GetCombatant("beta").HasToken("toxin-mark"));
        Assert.Contains(r2.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "beta" &&
            m.DetailId == "toxin-mark");

        // 3. Re-applying burn is also blocked (does not stack).
        var r3 = engine.ExecuteRound(r2.State, TurnChoice.UseTechnique("alpha", "apply-burn", "beta"));
        Assert.Equal(1, r3.State.GetCombatant("beta").GetToken("burn-mark")!.Stacks);
        Assert.Contains(r3.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "beta" &&
            m.DetailId == "burn-mark");

        // 4. Non-exclusive token still applies freely.
        var r4 = engine.ExecuteRound(r3.State, TurnChoice.UseTechnique("alpha", "apply-focus", "beta"));
        Assert.True(r4.State.GetCombatant("beta").HasToken("focus-note"));

        // 5. Clearing major-status allows toxin to apply.
        var r5 = engine.ExecuteRound(r4.State, TurnChoice.UseTechnique("alpha", "cleanse-major", "beta"));
        var r6 = engine.ExecuteRound(r5.State, TurnChoice.UseTechnique("alpha", "apply-toxin", "beta"));
        Assert.True(r6.State.GetCombatant("beta").HasToken("toxin-mark"));

        // 6. Field-scope exclusivity works symmetrically via IBattleOperations.
        var ops = engine.CreateOperations(r6.State.Clone());
        Assert.True(ops.ApplyToken(BattleTarget.Field(), "sun-field"));
        Assert.False(ops.ApplyToken(BattleTarget.Field(), "rain-field"));
        Assert.Contains(ops.Events, e => e.Kind == BattleEventKind.TokenApplicationBlocked && e.DetailId == "rain-field");
    }

    [Fact]
    public void Json_beforeTokenApply_passive_blocks_token_and_consumes_slot_only_when_not_blocked_by_exclusivity()
    {
        const string json = """
        {
          "id": "before-token-apply-pack",
          "ruleset": {
            "id": "before-token-apply-rules",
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
              { "id": "burn-mark", "scope": "combatant", "tags": [ "major-status" ], "exclusiveTag": "major-status" },
              { "id": "toxin-mark", "scope": "combatant", "tags": [ "major-status" ], "exclusiveTag": "major-status" },
              { "id": "sleep-mark", "scope": "combatant", "tags": [ "sleep" ] }
            ],
            "traits": [
              {
                "id": "one-shot-charm",
                "slotId": "equipment",
                "effects": [
                  {
                    "phase": "beforeTokenApply",
                    "kind": "activateTrait",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "eventTokenHasTag", "tag": "major-status" }
                      ]
                    }
                  },
                  {
                    "phase": "beforeTokenApply",
                    "kind": "clearTraitSlot",
                    "target": "sourceOwner",
                    "traitSlotId": "equipment",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "eventTokenHasTag", "tag": "major-status" }
                      ]
                    }
                  },
                  {
                    "phase": "beforeTokenApply",
                    "kind": "cancelProposal",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "eventTokenHasTag", "tag": "major-status" }
                      ]
                    }
                  }
                ]
              },
              {
                "id": "sleep-ward",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "beforeTokenApply",
                    "kind": "cancelProposal",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "eventTokenIs", "tokenId": "sleep-mark" }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "apply-burn",
                "displayName": "Apply Burn",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "burn-mark" } ]
              },
              {
                "id": "apply-toxin",
                "displayName": "Apply Toxin",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "toxin-mark" } ]
              },
              {
                "id": "apply-sleep",
                "displayName": "Apply Sleep",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [ { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "sleep-mark" } ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // Case 1: Target already has burn-mark; applying toxin-mark is rejected by exclusiveTag BEFORE wasting one-shot-charm.
        var exclusiveState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-toxin"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["apply-burn"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "one-shot-charm" })
                    .AddToken("burn-mark"),
            ],
            ["left", "right"]);

        var exclusiveResult = engine.ExecuteRound(exclusiveState, TurnChoice.UseTechnique("alpha", "apply-toxin", "beta"));
        Assert.False(exclusiveResult.State.GetCombatant("beta").HasToken("toxin-mark"));
        Assert.Equal("one-shot-charm", exclusiveResult.State.GetCombatant("beta").TraitsBySlot["equipment"]);

        // Case 2: Clean target with one-shot-charm and sleep-ward:
        // sleep-mark is blocked by sleep-ward (eventTokenIs) without consuming one-shot-charm;
        // burn-mark consumes one-shot-charm and blocks burn; second burn-mark succeeds.
        var cleanState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-sleep", "apply-burn"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["apply-burn"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string>
                    {
                        ["passive"] = "sleep-ward",
                        ["equipment"] = "one-shot-charm",
                    }),
            ],
            ["left", "right"]);

        var r1 = engine.ExecuteRound(cleanState, TurnChoice.UseTechnique("alpha", "apply-sleep", "beta"));
        Assert.False(r1.State.GetCombatant("beta").HasToken("sleep-mark"));
        Assert.True(r1.State.GetCombatant("beta").TraitsBySlot.ContainsKey("equipment"));

        var r2 = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "apply-burn", "beta"));
        Assert.False(r2.State.GetCombatant("beta").HasToken("burn-mark"));
        Assert.False(r2.State.GetCombatant("beta").TraitsBySlot.ContainsKey("equipment"));
        Assert.Contains(r2.Messages, m => m.Kind == BattleEventKind.TraitActivated && m.SourceId == "one-shot-charm");
        Assert.Contains(r2.Messages, m => m.Kind == BattleEventKind.TokenApplicationBlocked && m.DetailId == "burn-mark");

        var r3 = engine.ExecuteRound(r2.State, TurnChoice.UseTechnique("alpha", "apply-burn", "beta"));
        Assert.True(r3.State.GetCombatant("beta").HasToken("burn-mark"));
    }

    [Fact]
    public void ContentPackComposer_patches_token_exclusiveTag_including_null_clear_with_order_and_staging_invariance()
    {
        const string baseJson = """
        {
          "id": "base-pack",
          "version": "1.0.0",
          "ruleset": {
            "id": "base-rules",
            "tokens": [
              { "id": "burn-mark", "scope": "combatant", "tags": [ "major-status" ] },
              { "id": "freeze-mark", "scope": "combatant", "tags": [ "major-status" ], "exclusiveTag": "major-status" }
            ]
          }
        }
        """;

        const string setExclusiveJson = """
        {
          "id": "overlay-set",
          "version": "1.0.0",
          "dependencies": [ { "id": "base-pack" } ],
          "ruleset": {
            "tokens": [
              { "id": "burn-mark", "mode": "patch", "exclusiveTag": "  major-status  " }
            ]
          }
        }
        """;

        const string clearExclusiveJson = """
        {
          "id": "overlay-clear",
          "version": "1.0.0",
          "dependencies": [ { "id": "base-pack" } ],
          "ruleset": {
            "tokens": [
              { "id": "freeze-mark", "mode": "patch", "exclusiveTag": null }
            ]
          }
        }
        """;

        var basePack = ContentPackLoader.LoadJson(baseJson);
        var setPack = ContentPackLoader.LoadJson(setExclusiveJson);
        var clearPack = ContentPackLoader.LoadJson(clearExclusiveJson);

        var flat1 = ContentPackComposer.ComposeStrict("composed", basePack, setPack, clearPack);
        var flat2 = ContentPackComposer.ComposeStrict("composed", clearPack, setPack, basePack);
        var stagedOverlays = ContentPackComposer.Compose("overlays", setPack, clearPack);
        var staged = ContentPackComposer.ComposeStrict("composed", basePack, stagedOverlays);

        Assert.Equal(flat1.ContentHash, flat2.ContentHash);
        foreach (var composed in new[] { flat1, flat2, staged })
        {
            Assert.Equal("major-status", composed.Ruleset.FindToken("burn-mark")!.ExclusiveTag);
            Assert.Null(composed.Ruleset.FindToken("freeze-mark")!.ExclusiveTag);
        }
    }

    [Fact]
    public void Json_onFaint_passive_retaliates_against_contact_attacker_and_attacker_ko_passive_ignores_self_or_passive_faints()
    {
        const string json = """
        {
          "id": "on-faint-pack",
          "ruleset": {
            "id": "on-faint-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "ranged": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "ranged": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "traits": [
              {
                "id": "final-burst",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "onFaint",
                    "kind": "dealDamage",
                    "target": "user",
                    "amount": 30,
                    "sourceTags": [ "faint-burst", "indirect" ],
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "not", "child": { "kind": "sourceOwnerIsUser" } },
                        { "kind": "techniqueHasTag", "tag": "contact" }
                      ]
                    }
                  }
                ]
              },
              {
                "id": "victory-surge",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "onFaint",
                    "kind": "modifyStatStage",
                    "target": "user",
                    "statId": "force",
                    "amount": 1,
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsUser" },
                        { "kind": "not", "child": { "kind": "sourceOwnerIsTarget" } },
                        { "kind": "techniqueCategoryIs", "categories": [ "melee", "ranged" ] }
                      ]
                    }
                  }
                ]
              },
              {
                "id": "spiky-shell",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "afterHit",
                    "kind": "dealDamage",
                    "target": "user",
                    "amount": 50,
                    "sourceTags": [ "contact-reflect", "indirect" ],
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "techniqueHasTag", "tag": "contact" }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "contact-finisher",
                "displayName": "Contact Finisher",
                "categoryId": "melee",
                "power": 50,
                "accuracy": 100,
                "tags": [ "contact" ]
              },
              {
                "id": "core-detonate",
                "displayName": "Core Detonate",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [ { "phase": "afterAction", "kind": "selfFaint" } ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // 1. alpha (victory-surge) KOs beta (final-burst) with a contact technique:
        //    beta's final-burst deals 30 to alpha (no triggerWhileDefeated needed on beta!),
        //    and alpha's victory-surge raises alpha's force by +1.
        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["contact-finisher", "core-detonate"],
                    health: 100,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "victory-surge" }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["contact-finisher"],
                    health: 20,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "final-burst" }),
            ],
            ["left", "right"]);

        var result = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "contact-finisher", "beta"));
        Assert.True(result.State.GetCombatant("beta").IsDefeated);
        Assert.Equal(70, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(1, result.State.GetCombatant("alpha").GetStatStage("force"));

        // 2. Non-technique AfterHit passive KO: low-HP alpha (final-burst) hits beta (spiky-shell) with contact-finisher.
        //    beta's spiky-shell kills alpha via direct damage (not a technique!).
        //    alpha's final-burst checks TechniqueHasTag("contact") -> MUST NOT falsely trigger from alpha's own technique!
        var passiveKoState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["contact-finisher"],
                    health: 20,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "final-burst" }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["contact-finisher"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "spiky-shell" }),
            ],
            ["left", "right"]);

        var passiveKoResult = engine.ExecuteRound(passiveKoState, TurnChoice.UseTechnique("alpha", "contact-finisher", "beta"));
        Assert.True(passiveKoResult.State.GetCombatant("alpha").IsDefeated);
        // beta took 50 from contact-finisher, NOT an extra 30 from alpha's final-burst!
        Assert.Equal(50, passiveKoResult.State.GetCombatant("beta").CurrentHealth);

        // 3. SelfFaint: victory-surge on self does NOT boost on self-faint.
        var selfFaintState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["core-detonate"],
                    health: 100,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "victory-surge" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["contact-finisher"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var selfFaintResult = engine.ExecuteRound(selfFaintState, TurnChoice.UseTechnique("alpha", "core-detonate", "alpha"));
        Assert.True(selfFaintResult.State.GetCombatant("alpha").IsDefeated);
        Assert.Equal(0, selfFaintResult.State.GetCombatant("alpha").GetStatStage("force"));
    }

    [Fact]
    public void Json_onTokenExpired_drives_delayed_side_strike_delayed_side_heal_and_combatant_countdown_without_cross_firing()
    {
        const string json = """
        {
          "id": "token-expiry-pack",
          "ruleset": {
            "id": "token-expiry-rules",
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
                "id": "delayed-strike",
                "scope": "side",
                "tags": [ "delayed" ],
                "effects": [
                  {
                    "phase": "onTokenExpired",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": 40,
                    "sourceTags": [ "delayed", "indirect" ]
                  }
                ]
              },
              {
                "id": "delayed-heal",
                "scope": "side",
                "tags": [ "delayed" ],
                "effects": [
                  {
                    "phase": "onTokenExpired",
                    "kind": "heal",
                    "target": "target",
                    "amount": {
                      "kind": "divide",
                      "left": { "kind": "maxHealth", "actor": "tokenSource" },
                      "right": 2
                    }
                  }
                ]
              },
              {
                "id": "countdown-ko",
                "scope": "combatant",
                "tags": [ "countdown" ],
                "clearOnSwitchOut": true,
                "effects": [
                  {
                    "phase": "onTokenExpired",
                    "kind": "selfFaint"
                  }
                ]
              },
              {
                "id": "short-timer",
                "scope": "combatant",
                "tags": [ "short" ],
                "effects": [
                  {
                    "phase": "onTokenExpired",
                    "kind": "setProperty",
                    "target": "target",
                    "key": "expiredRounds",
                    "value": { "kind": "tokenRoundsActive", "actor": "target", "tokenId": "short-timer" }
                  }
                ]
              }
            ],
            "traits": [
              {
                "id": "expiry-observer",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "onTokenExpired",
                    "kind": "setProperty",
                    "target": "sourceOwner",
                    "key": "sawShortExpiry",
                    "value": true,
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "eventTokenIs", "tokenId": "short-timer" }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "categoryId": "melee",
                "power": 10,
                "accuracy": 100
              },
              {
                "id": "set-delayed-strike",
                "displayName": "Set Delayed Strike",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "targetSide", "tokenId": "delayed-strike", "duration": 2 }
                ]
              },
              {
                "id": "set-delayed-heal",
                "displayName": "Set Delayed Heal",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "userSide", "tokenId": "delayed-heal", "duration": 2 }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // 1. Delayed side strike + delayed side heal + non-cross-firing combatant timers:
        //    alpha (maxHP 200) sets delayed-strike on right (dur 2) and beta has short-timer (dur 1) + countdown-ko (dur 2).
        //    End of Round 1: short-timer expires (roundsActive == 1 readable!), observer sees it, countdown-ko does NOT fire early!
        //    Round 2: alpha switches to wounded delta (30/100 HP) after having set delayed-heal; delayed-strike hits right active, delayed-heal heals delta!
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["set-delayed-strike", "set-delayed-heal", "jab"], health: 200, speed: 20),
                TestCombatant.Create("delta", "left", ["neutral"], ["jab"], health: 100, speed: 15),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "expiry-observer" })
                    .AddToken("short-timer", duration: 1)
                    .AddToken("countdown-ko", duration: 2),
                TestCombatant.Create("gamma", "right", ["neutral"], ["jab"], health: 100, speed: 12),
            ],
            ["left", "right"]);
        state.GetCombatant("delta").ApplyDamage(70); // delta is at 30/100 HP

        // Round 1: alpha sets delayed-strike on right side (dur 2).
        var r1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "set-delayed-strike", "beta"));
        var beta1 = r1.State.GetCombatant("beta");
        Assert.False(beta1.IsDefeated); // countdown-ko did NOT cross-fire when short-timer expired!
        Assert.False(beta1.HasToken("short-timer"));
        Assert.True(beta1.HasToken("countdown-ko"));
        Assert.Equal(PropertyValue.FromNumber(1m), beta1.GetProperty("expiredRounds"));
        Assert.Equal(PropertyValue.FromBoolean(true), beta1.GetProperty("sawShortExpiry"));
        Assert.True(r1.State.GetSide("right").HasToken("delayed-strike"));

        // Round 2: alpha sets delayed-heal on left side (dur 2), beta switches to gamma (clears countdown-ko on beta!).
        // End of Round 2: delayed-strike expires on right side -> hits active gamma for 40 damage -> gamma at 60 HP!
        var r2 = engine.ExecuteRound(
            r1.State,
            TurnChoice.UseTechnique("alpha", "set-delayed-heal", "alpha"),
            TurnChoice.Switch("beta", "gamma"));
        Assert.False(r2.State.GetSide("right").HasToken("delayed-strike"));
        Assert.Equal(60, r2.State.GetCombatant("gamma").CurrentHealth);
        Assert.False(r2.State.GetCombatant("beta").IsDefeated);

        // Round 3: alpha switches to wounded delta (30/100 HP).
        // End of Round 3: delayed-heal expires on left side -> heals active delta for alpha's maxHP/2 = 100 -> delta at 100/100 HP!
        var r3 = engine.ExecuteRound(r2.State, TurnChoice.Switch("alpha", "delta"));
        Assert.False(r3.State.GetSide("left").HasToken("delayed-heal"));
        Assert.Equal(100, r3.State.GetCombatant("delta").CurrentHealth);

        // 2. Countdown KO actually defeats holder when duration expires without switching out.
        var countdownState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, speed: 20)
                    .AddToken("countdown-ko", duration: 1),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var countdownResult = engine.ExecuteRound(countdownState);
        Assert.True(countdownResult.State.GetCombatant("alpha").IsDefeated);
        Assert.False(countdownResult.State.GetCombatant("alpha").HasToken("countdown-ko"));
        Assert.Contains(countdownResult.Messages, m => m.Kind == BattleEventKind.CombatantDefeated && m.SubjectId == "alpha");
    }

    [Fact]
    public void Cyclic_interception_effects_hit_recursion_cap_cleanly_without_stack_overflow()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("cyclic-stage", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyStatStage(EffectPhase.BeforeStatStageChange, ActorSelector.Target, "force", FormulaExpression.Constant(1)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("trigger-stage")
            {
                DisplayName = "Trigger Stage",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects = [EffectAtom.ModifyStatStage(EffectPhase.AfterAction, ActorSelector.Target, "force", FormulaExpression.Constant(1))],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["trigger-stage"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "cyclic-stage" }),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "trigger-stage", "beta"));

        Assert.Equal(6, result.State.GetCombatant("beta").GetStatStage("force"));
    }

    [Fact]
    public void Enum_ordinals_for_EffectPhase_AtomKind_GuardKind_and_FormulaKind_are_preserved()
    {
        Assert.Equal(9, (int)EffectPhase.EndRound);
        Assert.Equal(10, (int)EffectPhase.BeforeDirectDamage);
        Assert.Equal(11, (int)EffectPhase.BeforeStatStageChange);
        Assert.Equal(12, (int)EffectPhase.BeforeTokenApply);
        Assert.Equal(13, (int)EffectPhase.OnFaint);
        Assert.Equal(14, (int)EffectPhase.OnTokenExpired);

        Assert.Equal(27, (int)AtomKind.ClearProperty);
        Assert.Equal(28, (int)AtomKind.CancelProposal);
        Assert.Equal(29, (int)AtomKind.ModifyStatStageDelta);

        Assert.Equal(34, (int)GuardKind.LastTechniqueIs);
        Assert.Equal(35, (int)GuardKind.DamageHasSourceTag);
        Assert.Equal(36, (int)GuardKind.ProposedStatIs);
        Assert.Equal(37, (int)GuardKind.EventTokenIs);
        Assert.Equal(38, (int)GuardKind.EventTokenHasTag);

        Assert.Equal(27, (int)FormulaKind.LastDamageReceived);
        Assert.Equal(28, (int)FormulaKind.ProposedDamage);
        Assert.Equal(29, (int)FormulaKind.ProposedStatStageDelta);
    }

    [Theory]
    [InlineData("""{ "phase": "afterAction", "kind": "cancelProposal" }""")]
    [InlineData("""{ "phase": "beforeDirectDamage", "kind": "cancelProposal", "amount": 1 }""")]
    [InlineData("""{ "phase": "beforeTokenApply", "kind": "cancelProposal", "tokenId": "burn-mark" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "modifyStatStageDelta", "amount": 2 }""")]
    [InlineData("""{ "phase": "beforeStatStageChange", "kind": "modifyStatStageDelta" }""")]
    [InlineData("""{ "phase": "beforeStatStageChange", "kind": "modifyStatStageDelta", "amount": 2, "tokenId": "burn-mark" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 10, "sourceTags": "recoil" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 10, "sourceTags": [ " " ] }""")]
    public void ContentPackLoader_rejects_invalid_interception_atoms_and_sourceTags(string effectJson)
    {
        var json = $$"""
        {
          "id": "invalid-interception-atom-pack",
          "ruleset": {
            "id": "invalid-rules",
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

    [Theory]
    [InlineData("""{ "kind": "damageHasSourceTag", "tag": " " }""")]
    [InlineData("""{ "kind": "proposedStatIs", "statId": "" }""")]
    [InlineData("""{ "kind": "eventTokenIs", "tokenId": "   " }""")]
    [InlineData("""{ "kind": "eventTokenHasTag", "tag": "" }""")]
    public void ContentPackLoader_rejects_invalid_interception_guards(string guardJson)
    {
        var json = $$"""
        {
          "id": "invalid-guard-pack",
          "ruleset": {
            "id": "invalid-rules",
            "techniques": [
              {
                "id": "probe",
                "displayName": "Probe",
                "categoryId": "utility",
                "effects": [
                  {
                    "phase": "beforeDirectDamage",
                    "kind": "cancelProposal",
                    "when": {{guardJson}}
                  }
                ]
              }
            ]
          }
        }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));
    }

    [Fact]
    public void ContentPackLoader_rejects_blank_exclusiveTag_and_ignores_stray_sourceTags_on_legacy_non_damage_atoms()
    {
        const string blankExclusive = """
        {
          "id": "blank-exclusive-pack",
          "ruleset": {
            "tokens": [ { "id": "bad-token", "scope": "combatant", "exclusiveTag": "  " } ]
          }
        }
        """;
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(blankExclusive));

        const string legacyStrayField = """
        {
          "id": "legacy-stray-pack",
          "ruleset": {
            "techniques": [
              {
                "id": "heal-self",
                "displayName": "Heal Self",
                "categoryId": "utility",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "heal",
                    "target": "user",
                    "amount": 10,
                    "sourceTags": "legacy-ignored"
                  }
                ]
              }
            ]
          }
        }
        """;

        var loaded = ContentPackLoader.LoadJson(legacyStrayField);
        Assert.Empty(loaded.Ruleset.GetTechnique("heal-self").Effects[0].SourceTags);
    }

    [Fact]
    public void ContentPackValidator_validates_interception_primitives_and_exclusiveTag_in_strict_authoring_and_patch_modes()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("bad-exclusive", TokenScope.Combatant) { ExclusiveTag = "   " })
            .AddTrait(new TraitDefinition("bad-trait", "passive")
            {
                Effects =
                [
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = AtomKind.CancelProposal,
                        Amount = FormulaExpression.Constant(1),
                    },
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = AtomKind.ModifyStatStageDelta,
                    },
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = AtomKind.Heal,
                        SourceTags = ["recoil"],
                    },
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = AtomKind.DealDamage,
                        Amount = FormulaExpression.Constant(5),
                        SourceTags = [" "],
                    },
                    EffectAtom.CancelProposal(EffectPhase.BeforeStatStageChange)
                        .When(GuardExpression.All(
                            GuardExpression.ProposedStatIs("unknown-stat"),
                            GuardExpression.EventTokenIs("unknown-token"))),
                ],
            })
            .Build();

        var pack = new ContentPackDefinition("validator-pack", rules, new PresentationDefinition([], [], []), "hash");
        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.False(authoring.IsValid);

        foreach (var result in new[] { strict, authoring })
        {
            Assert.Contains(result.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "invalid-token-exclusive-tag");
            Assert.Contains(result.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "invalid-proposal-atom-phase");
            Assert.Contains(result.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "invalid-proposal-atom" && i.Path == "ruleset.traits.bad-trait.effects[0].amount");
            Assert.Contains(result.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "invalid-proposal-atom" && i.Path == "ruleset.traits.bad-trait.effects[1].amount");
            Assert.Contains(result.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "invalid-source-tags");
            Assert.Contains(result.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "invalid-source-tag");
        }

        Assert.Contains(strict.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "missing-stat");
        Assert.Contains(strict.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "missing-token");
        Assert.Contains(authoring.Issues, i => i.Severity == ContentPackValidationSeverity.Warning && i.Code == "missing-stat");
        Assert.Contains(authoring.Issues, i => i.Severity == ContentPackValidationSeverity.Warning && i.Code == "missing-token");

        // Patch validation catches blank exclusiveTag and invalid patched interception atoms.
        var basePack = new ContentPackDefinition(
            "base",
            TestRules.BasicBuilder().AddToken(new TokenDefinition("t1", TokenScope.Combatant)).Build(),
            new PresentationDefinition([], [], []),
            "base-hash");
        var badPatchPack = new ContentPackDefinition(
            "patch",
            new RulesetDefinition("patch"),
            new PresentationDefinition([], [], []),
            "patch-hash",
            Dependencies: [new PackDependencyDefinition("base")])
        {
            Patches = new RulesetPatchSet
            {
                Tokens =
                [
                    new TokenPatchDefinition("t1")
                    {
                        ExclusiveTag = OptionalPatch<string?>.Set("  "),
                        Effects = new EffectListPatch
                        {
                            Add =
                            [
                                new EffectAtom { Phase = EffectPhase.EndRound, Kind = AtomKind.CancelProposal },
                            ],
                        },
                    },
                ],
            },
        };

        var composition = ContentPackValidator.ValidateComposition(basePack, badPatchPack);
        Assert.False(composition.IsValid);
        Assert.Contains(composition.Issues, i => i.Code == "malformed-patch" && i.Path == "ruleset.tokens.t1.exclusiveTag");
        Assert.Contains(composition.Issues, i => i.Code == "invalid-proposal-atom-phase");
    }

    [Fact]
    public void Interception_pipeline_preserves_deterministic_replays_and_consumes_zero_extra_rng()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("burn-mark", TokenScope.Combatant)
            {
                Tags = ["major-status"],
                ExclusiveTag = "major-status",
            })
            .AddToken(new TokenDefinition("delayed-ping", TokenScope.Side)
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.OnTokenExpired, ActorSelector.Target, FormulaExpression.Constant(10), ["delayed"]),
                ],
            })
            .AddTrait(new TraitDefinition("recoil-ward", "passive")
            {
                Effects =
                [
                    EffectAtom.CancelProposal(EffectPhase.BeforeDirectDamage)
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.DamageHasSourceTag("recoil"))),
                    EffectAtom.ModifyStatStageDelta(EffectPhase.BeforeStatStageChange, FormulaExpression.Constant(2))
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("combo-test")
            {
                DisplayName = "Combo Test",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Constant(10), ["recoil"]),
                    EffectAtom.ModifyStatStage(EffectPhase.AfterAction, ActorSelector.User, "force", FormulaExpression.Constant(1)),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "burn-mark"),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.TargetSide, "delayed-ping", duration: 1),
                ],
            })
            .Build();

        var initial = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["combo-test"],
                    health: 100,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "recoil-ward" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        TurnChoice[] choices =
        [
            TurnChoice.UseTechnique("alpha", "combo-test", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"),
        ];

        var rng = new CountingRandomSource(777);
        var result = new BattleEngine(rules, rng).ExecuteRound(initial, choices);
        Assert.Equal(0, rng.CallCount);

        var manifest = BattleReplayManifest.Capture("rules-v1", "content-hash", 777, choices, result, "engine-v1");
        var replay = BattleReplayRunner.Run(rules, initial, manifest, "rules-v1", "content-hash", "engine-v1");

        Assert.True(replay.MatchesManifest);
        Assert.Empty(replay.Mismatches);
        Assert.Equal(2, result.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Equal(70, result.State.GetCombatant("beta").CurrentHealth); // 20 attack + 10 delayed-ping
    }

    [Fact]
    public void BeforeDirectDamage_PreserveHealthFloor_prevents_lethal_direct_damage_faint()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("endure-direct", "passive")
            {
                Effects =
                [
                    EffectAtom.PreserveHealthFloor(EffectPhase.BeforeDirectDamage, ActorSelector.Target, FormulaExpression.Constant(1), "direct.floor")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 30,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "endure-direct" }),
            ],
            ["left", "right"]);

        var ops = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);
        var applied = ops.DealDamage("beta", 50, "hazard", new DamageOrigin("alpha", sourceTags: ["hazard"]));

        Assert.Equal(29, applied);
        Assert.Equal(1, state.GetCombatant("beta").CurrentHealth);
        Assert.False(state.GetCombatant("beta").IsDefeated);
        Assert.DoesNotContain(ops.Events, e => e.Kind == BattleEventKind.CombatantDefeated);
    }

    [Fact]
    public void BlockTokenApplication_works_on_BeforeTokenApply_phase_alongside_legacy_phase_blockers()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("affliction-a", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddToken(new TokenDefinition("curse-b", TokenScope.Combatant) { Tags = ["curse"] })
            .AddTrait(new TraitDefinition("unified-ward", "passive")
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.BeforeTokenApply, ActorSelector.SourceOwner, "affliction"),
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.SourceOwner, "curse"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "unified-ward" }),
            ],
            ["left", "right"]);

        var ops = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.False(ops.ApplyToken(BattleTarget.Combatant("beta"), "affliction-a", sourceOwnerId: "alpha", sourceId: "hex"));
        Assert.False(ops.ApplyToken(BattleTarget.Combatant("beta"), "curse-b", sourceOwnerId: "alpha", sourceId: "hex"));
        Assert.Equal(2, ops.Events.Count(e => e.Kind == BattleEventKind.TokenApplicationBlocked && e.SubjectId == "beta"));
    }

    [Fact]
    public void OnFaint_chain_defeat_source_tags_already_defeated_isolation_and_direct_Defeat_trigger_once()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("mutual-burst", "passive")
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.OnFaint, ActorSelector.User, FormulaExpression.Constant(50), ["faint-burst"])
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.Not(GuardExpression.SourceOwnerIsUser()))),
                ],
            })
            .AddTrait(new TraitDefinition("burst-witness", "passive")
            {
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.OnFaint, ActorSelector.SourceOwner, "sawBurstKo", PropertyValue.FromBoolean(true))
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.DamageHasSourceTag("faint-burst"))),
                ],
            })
            .AddTrait(new TraitDefinition("benched-faint-watcher", "passive")
            {
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.OnFaint, ActorSelector.SourceOwner, "firedWhileAlreadyDefeated", PropertyValue.FromBoolean(true)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    health: 30,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "burst-witness" }),
                TestCombatant.Create(
                    "fallen-reserve",
                    "left",
                    ["neutral"],
                    ["jab"],
                    health: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "benched-faint-watcher" }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "mutual-burst" }),
            ],
            ["left", "right"]);
        state.GetCombatant("fallen-reserve").Defeat();

        var ops = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        // alpha deals 20 lethal damage to beta -> beta's OnFaint (mutual-burst) deals 50 ("faint-burst") to alpha ->
        // alpha drops to 0 HP -> alpha's OnFaint (burst-witness) sees DamageHasSourceTag("faint-burst")!
        // fallen-reserve (already defeated, no TriggerWhileDefeated) does NOT fire!
        ops.DealDamage("beta", 20, "strike", new DamageOrigin("alpha"));

        Assert.True(state.GetCombatant("beta").IsDefeated);
        Assert.True(state.GetCombatant("alpha").IsDefeated);
        Assert.Equal(PropertyValue.FromBoolean(true), state.GetCombatant("alpha").GetProperty("sawBurstKo"));
        Assert.Null(state.GetCombatant("fallen-reserve").GetProperty("firedWhileAlreadyDefeated"));

        // Direct Defeat on a living combatant fires OnFaint once; calling Defeat again is a no-op.
        var directState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 50),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 50,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "benched-faint-watcher" }),
            ],
            ["left", "right"]);

        var directOps = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(directState);
        Assert.True(directOps.Defeat("beta", "doom"));
        Assert.Equal(PropertyValue.FromBoolean(true), directState.GetCombatant("beta").GetProperty("firedWhileAlreadyDefeated"));
        directState.GetCombatant("beta").ClearProperty("firedWhileAlreadyDefeated");
        Assert.False(directOps.Defeat("beta", "doom"));
        Assert.Null(directState.GetCombatant("beta").GetProperty("firedWhileAlreadyDefeated"));
    }

    [Fact]
    public void OnTokenExpired_handles_mid_expiry_defeat_benched_ticking_and_field_token_observers()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("lethal-timer", TokenScope.Combatant)
            {
                Effects = [EffectAtom.SelfFaint(EffectPhase.OnTokenExpired)],
            })
            .AddToken(new TokenDefinition("second-timer", TokenScope.Combatant)
            {
                Effects = [EffectAtom.SetProperty(EffectPhase.OnTokenExpired, ActorSelector.Target, "secondFired", PropertyValue.FromBoolean(true))],
            })
            .AddToken(new TokenDefinition("bench-timer", TokenScope.Combatant)
            {
                TickWhileBenched = true,
                Effects = [EffectAtom.SetProperty(EffectPhase.OnTokenExpired, ActorSelector.Target, "benchFired", PropertyValue.FromBoolean(true))],
            })
            .AddToken(new TokenDefinition("weather-countdown", TokenScope.Field)
            {
                Tags = ["weather"],
                Effects = [EffectAtom.SetProperty(EffectPhase.OnTokenExpired, ActorSelector.Field, "weatherEnded", PropertyValue.FromBoolean(true))],
            })
            .AddTrait(new TraitDefinition("weather-watcher", "passive")
            {
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.OnTokenExpired, ActorSelector.SourceOwner, "sawWeatherEnd", PropertyValue.FromBoolean(true))
                        .When(GuardExpression.EventTokenHasTag("weather")),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100)
                    .AddToken("lethal-timer", duration: 1)
                    .AddToken("second-timer", duration: 1),
                TestCombatant.Create("reserve", "left", ["neutral"], ["jab"], health: 100)
                    .AddToken("bench-timer", duration: 1),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "weather-watcher" }),
            ],
            ["left", "right"])
            .AddFieldToken("weather-countdown", duration: 1);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(state);

        // lethal-timer defeated alpha in pass 2, so second-timer does not fire OnTokenExpired
        // on the defeated combatant, and the already-expired token is still removed.
        Assert.True(result.State.GetCombatant("alpha").IsDefeated);
        Assert.Null(result.State.GetCombatant("alpha").GetProperty("secondFired"));
        Assert.False(result.State.GetCombatant("alpha").HasToken("second-timer"));
        // bench-timer had TickWhileBenched = true, so it ticked and fired OnTokenExpired on the bench.
        Assert.Equal(PropertyValue.FromBoolean(true), result.State.GetCombatant("reserve").GetProperty("benchFired"));
        Assert.False(result.State.GetCombatant("reserve").HasToken("bench-timer"));
        // weather-countdown expired on field and notified weather-watcher trait via EventTokenHasTag.
        Assert.Equal(PropertyValue.FromBoolean(true), result.State.GetProperty("weatherEnded"));
        Assert.Equal(PropertyValue.FromBoolean(true), result.State.GetCombatant("beta").GetProperty("sawWeatherEnd"));
        Assert.Empty(result.State.FieldTokens);
    }

    [Fact]
    public void ExclusiveTag_is_symmetric_and_combatant_BeforeTokenApply_guard_does_not_block_field_tokens()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("strict-status", TokenScope.Combatant)
            {
                Tags = ["major-status"],
                ExclusiveTag = "major-status",
            })
            .AddToken(new TokenDefinition("tagged-status", TokenScope.Combatant)
            {
                Tags = ["major-status"],
            })
            .AddToken(new TokenDefinition("storm-field", TokenScope.Field) { Tags = ["weather"] })
            .AddTrait(new TraitDefinition("personal-token-shield", "passive")
            {
                Effects =
                [
                    EffectAtom.CancelProposal(EffectPhase.BeforeTokenApply)
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("summon-storm")
            {
                DisplayName = "Summon Storm",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Field, "storm-field"),
                ],
            })
            .Build();

        // 1. Existing exclusive token blocks incoming tagged token even if incoming omits exclusiveTag.
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["summon-storm"]),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "personal-token-shield" }),
            ],
            ["left", "right"]);

        var ops = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);
        Assert.True(ops.ApplyToken(BattleTarget.Combatant("alpha"), "strict-status"));
        Assert.False(ops.ApplyToken(BattleTarget.Combatant("alpha"), "tagged-status"));
        Assert.False(state.GetCombatant("alpha").HasToken("tagged-status"));

        // 2. beta's SourceOwnerIsTarget BeforeTokenApply shield does NOT block alpha's Field token applied while targeting beta.
        var round = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "summon-storm", "beta"));
        Assert.Contains(round.State.FieldTokens, t => t.Id == "storm-field");
    }

    [Fact]
    public void Legacy_blocker_runs_before_BeforeTokenApply_so_consumable_ward_is_not_wasted()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddToken(new TokenDefinition("burn-mark", TokenScope.Combatant) { Tags = ["major-status"] })
            .AddTrait(new TraitDefinition("legacy-immunity", "passive")
            {
                Effects = [EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.SourceOwner, "major-status")],
            })
            .AddTrait(new TraitDefinition("consumable-charm", "equipment")
            {
                Effects =
                [
                    EffectAtom.ClearTraitSlot(EffectPhase.BeforeTokenApply, ActorSelector.SourceOwner, "equipment")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.EventTokenHasTag("major-status"))),
                    EffectAtom.CancelProposal(EffectPhase.BeforeTokenApply)
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.EventTokenHasTag("major-status"))),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string>
                    {
                        ["passive"] = "legacy-immunity",
                        ["equipment"] = "consumable-charm",
                    }),
            ],
            ["left", "right"]);

        var ops = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);

        Assert.False(ops.ApplyToken(BattleTarget.Combatant("beta"), "burn-mark", sourceOwnerId: "alpha", sourceId: "scorch"));
        Assert.Equal("consumable-charm", state.GetCombatant("beta").TraitsBySlot["equipment"]);
        Assert.Single(ops.Events, e => e.Kind == BattleEventKind.TokenApplicationBlocked && e.DetailId == "burn-mark");
    }

    [Fact]
    public void TransferTokens_enforces_exclusiveTag_and_keeps_blocked_token_on_source()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("burn-mark", TokenScope.Combatant)
            {
                Tags = ["major-status", "transferable"],
                ExclusiveTag = "major-status",
            })
            .AddToken(new TokenDefinition("toxin-mark", TokenScope.Combatant)
            {
                Tags = ["major-status", "transferable"],
                ExclusiveTag = "major-status",
            })
            .AddToken(new TokenDefinition("focus-note", TokenScope.Combatant)
            {
                Tags = ["transferable"],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"])
                    .AddToken("toxin-mark")
                    .AddToken("focus-note"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"])
                    .AddToken("burn-mark"),
            ],
            ["left", "right"]);

        var ops = new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state);
        var transferred = ops.TransferTokens("alpha", "beta", "transferable");

        Assert.Equal(1, transferred);
        Assert.True(state.GetCombatant("alpha").HasToken("toxin-mark"));
        Assert.False(state.GetCombatant("alpha").HasToken("focus-note"));
        Assert.True(state.GetCombatant("beta").HasToken("burn-mark"));
        Assert.False(state.GetCombatant("beta").HasToken("toxin-mark"));
        Assert.True(state.GetCombatant("beta").HasToken("focus-note"));
        Assert.Contains(ops.Events, e =>
            e.Kind == BattleEventKind.TokenApplicationBlocked &&
            e.SubjectId == "beta" &&
            e.SourceId == "transfer" &&
            e.DetailId == "toxin-mark");
    }

    [Fact]
    public void Opponent_applied_combatant_token_stat_drop_is_attributed_to_token_applier_in_BeforeStatStageChange()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("drain-hex", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.ModifyStatStage(EffectPhase.EndRound, ActorSelector.SourceOwner, "force", FormulaExpression.Constant(-1))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddTrait(new TraitDefinition("foe-drop-blocker", "passive")
            {
                Effects =
                [
                    EffectAtom.CancelProposal(EffectPhase.BeforeStatStageChange)
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.Not(GuardExpression.SourceOwnerIsUser()),
                            GuardExpression.CompareFormula(
                                FormulaExpression.ProposedStatStageDelta(),
                                FormulaComparisonOperator.LessThan,
                                FormulaExpression.Constant(0)))),
                ],
            })
            .AddTechnique(new TechniqueDefinition("apply-hex")
            {
                DisplayName = "Apply Hex",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "drain-hex")],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-hex"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "foe-drop-blocker" }),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "apply-hex", "beta"));

        Assert.True(result.State.GetCombatant("beta").HasToken("drain-hex"));
        Assert.Equal(0, result.State.GetCombatant("beta").GetStatStage("force"));
    }

    [Fact]
    public void Opponent_applied_combatant_token_applyToken_attributes_BeforeTokenApply_causer_without_changing_persisted_SourceOwnerId()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("spread-hex", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.SourceOwner, "secondary-mark")
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddToken(new TokenDefinition("secondary-mark", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddTrait(new TraitDefinition("foe-token-blocker", "passive")
            {
                Effects =
                [
                    EffectAtom.CancelProposal(EffectPhase.BeforeTokenApply)
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.Not(GuardExpression.SourceOwnerIsUser()),
                            GuardExpression.EventTokenIs("secondary-mark"))),
                ],
            })
            .AddTechnique(new TechniqueDefinition("apply-spread-hex")
            {
                DisplayName = "Apply Spread Hex",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "spread-hex")],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // 1. With foe-token-blocker on beta: BeforeTokenApply attributes causer to alpha (applier of spread-hex), so secondary-mark is blocked.
        var blockedState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-spread-hex"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "foe-token-blocker" }),
            ],
            ["left", "right"]);

        var blockedResult = engine.ExecuteRound(blockedState, TurnChoice.UseTechnique("alpha", "apply-spread-hex", "beta"));
        Assert.False(blockedResult.State.GetCombatant("beta").HasToken("secondary-mark"));

        // 2. Without blocker: secondary-mark applies and preserves legacy persisted SourceOwnerId == beta (holder).
        var unblockedState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-spread-hex"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var unblockedResult = engine.ExecuteRound(unblockedState, TurnChoice.UseTechnique("alpha", "apply-spread-hex", "beta"));
        var applied = unblockedResult.State.GetCombatant("beta").GetToken("secondary-mark");
        Assert.NotNull(applied);
        Assert.Equal("beta", applied!.SourceOwnerId);
    }

    [Fact]
    public void TickTokens_two_pass_prevents_newly_applied_OnTokenExpired_tokens_from_expiring_same_round()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("spawn-field-on-expire", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.OnTokenExpired, ActorSelector.Field, "one-round-field", duration: 1),
                    EffectAtom.ApplyToken(EffectPhase.OnTokenExpired, ActorSelector.OpponentActive, "one-round-mark", duration: 1),
                ],
            })
            .AddToken(new TokenDefinition("one-round-field", TokenScope.Field))
            .AddToken(new TokenDefinition("one-round-mark", TokenScope.Combatant))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"])
                    .AddToken("spawn-field-on-expire", duration: 1),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // Round 1: spawn-field-on-expire expires and applies one-round-field + one-round-mark (duration 1).
        // Neither newly applied token should be ticked in Round 1's TickTokens pass.
        var round1 = engine.ExecuteRound(state);
        Assert.False(round1.State.GetCombatant("alpha").HasToken("spawn-field-on-expire"));
        var fieldToken = Assert.Single(round1.State.FieldTokens, t => t.Id == "one-round-field");
        Assert.Equal(0, fieldToken.RoundsActive);
        var betaMark = round1.State.GetCombatant("beta").GetToken("one-round-mark");
        Assert.NotNull(betaMark);
        Assert.Equal(0, betaMark!.RoundsActive);

        // Round 2: both newly applied tokens now tick once and expire normally.
        var round2 = engine.ExecuteRound(round1.State);
        Assert.Empty(round2.State.FieldTokens);
        Assert.False(round2.State.GetCombatant("beta").HasToken("one-round-mark"));
    }

    [Fact]
    public void ContentPackValidator_authoring_warns_on_exclusive_maxStacks_and_technique_interception_phases_and_rejects_proposal_tokenId()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("exclusive-stack", TokenScope.Combatant)
            {
                Tags = ["major-status"],
                ExclusiveTag = "major-status",
                MaxStacks = 3,
            })
            .AddTrait(new TraitDefinition("bad-proposal-token", "passive")
            {
                Effects =
                [
                    new EffectAtom { Phase = EffectPhase.BeforeTokenApply, Kind = AtomKind.CancelProposal, TokenId = "exclusive-stack" },
                    new EffectAtom { Phase = EffectPhase.BeforeStatStageChange, Kind = AtomKind.ModifyStatStageDelta, Amount = FormulaExpression.Constant(2), TokenId = "exclusive-stack" },
                ],
            })
            .AddTechnique(new TechniqueDefinition("dead-interception-technique")
            {
                DisplayName = "Dead Interception Technique",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.CancelProposal(EffectPhase.BeforeDirectDamage),
                ],
            })
            .Build();

        var pack = new ContentPackDefinition("guidance-pack", rules, new PresentationDefinition([], [], []), "hash");
        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.Contains(strict.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "invalid-proposal-atom" && i.Path == "ruleset.traits.bad-proposal-token.effects[0].tokenId");
        Assert.Contains(strict.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == "invalid-proposal-atom" && i.Path == "ruleset.traits.bad-proposal-token.effects[1].tokenId");

        Assert.Contains(authoring.Issues, i => i.Severity == ContentPackValidationSeverity.Warning && i.Code == "exclusive-token-max-stacks" && i.Path == "ruleset.tokens.exclusive-stack.maxStacks");
        Assert.Contains(authoring.Issues, i => i.Severity == ContentPackValidationSeverity.Warning && i.Code == "unused-technique-effect-phase" && i.Path == "ruleset.techniques.dead-interception-technique.effects[0].phase");
    }

    private sealed class CountingRandomSource(int seed) : IRandomSource
    {
        private readonly SeededRandomSource inner = new(seed);

        public int CallCount { get; private set; }

        public int Next(int maxExclusive)
        {
            CallCount++;
            return inner.Next(maxExclusive);
        }
    }
}
