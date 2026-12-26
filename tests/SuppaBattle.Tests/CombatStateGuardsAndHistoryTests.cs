using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class CombatStateGuardsAndHistoryTests
{
    [Fact]
    public void Json_retaliation_technique_doubles_damage_when_hit_earlier_in_turn_and_resets_next_turn()
    {
        const string json = """
        {
          "id": "retaliation-pack",
          "ruleset": {
            "id": "retaliation-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "ranged": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "ranged": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "whiff-jab",
                "displayName": "Whiff Jab",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 0
              },
              {
                "id": "retaliate",
                "displayName": "Retaliate",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 2,
                    "detailId": "retaliation.doubled",
                    "when": {
                      "kind": "actorTookDamageThisTurn",
                      "actor": "user"
                    }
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

        // Round 1: faster alpha hits slower beta (20 dmg), then beta retaliates for 40 dmg.
        var initial = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab", "whiff-jab"], health: 200, speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["retaliate"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        var round1 = engine.ExecuteRound(
            initial,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "retaliate", "alpha"));

        Assert.Equal(180, round1.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(160, round1.State.GetCombatant("alpha").CurrentHealth);

        // Round 2: alpha misses (0 damage received this turn); previous turn's damage must NOT leak, so beta deals 20.
        var round2 = engine.ExecuteRound(
            round1.State,
            TurnChoice.UseTechnique("alpha", "whiff-jab", "beta"),
            TurnChoice.UseTechnique("beta", "retaliate", "alpha"));

        Assert.Equal(180, round2.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(140, round2.State.GetCombatant("alpha").CurrentHealth);

        // When retaliator acts FIRST (no damage received yet), damage is not doubled (20).
        var fastRetaliatorState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 200, speed: 10),
                TestCombatant.Create("beta", "right", ["neutral"], ["retaliate"], health: 200, speed: 30),
            ],
            ["left", "right"]);

        var fastResult = engine.ExecuteRound(
            fastRetaliatorState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "retaliate", "alpha"));

        Assert.Equal(180, fastResult.State.GetCombatant("alpha").CurrentHealth);
    }

    [Fact]
    public void Json_counter_technique_doubles_last_damage_received_by_category_and_accumulates_multihit()
    {
        const string json = """
        {
          "id": "counter-pack",
          "ruleset": {
            "id": "counter-rules",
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
                "id": "contact-thorns",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "afterHit",
                    "kind": "dealDamage",
                    "target": "user",
                    "amount": 5,
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "melee-flurry",
                "displayName": "Melee Flurry",
                "categoryId": "melee",
                "power": 10,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "determineHitCount",
                    "kind": "setHitCount",
                    "amount": 3
                  }
                ]
              },
              {
                "id": "ranged-bolt",
                "displayName": "Ranged Bolt",
                "categoryId": "ranged",
                "power": 25,
                "accuracy": 100
              },
              {
                "id": "fixed-melee",
                "displayName": "Fixed Melee",
                "categoryId": "melee",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": 18
                  }
                ]
              },
              {
                "id": "melee-counter",
                "displayName": "Melee Counter",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "priority": -1,
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "counter.no-melee-hit",
                    "when": {
                      "kind": "not",
                      "child": {
                        "kind": "actorTookDamageThisTurn",
                        "actor": "user",
                        "categoryId": "melee"
                      }
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": {
                      "kind": "multiply",
                      "left": {
                        "kind": "lastDamageReceived",
                        "actor": "user",
                        "categoryId": "melee"
                      },
                      "right": 2
                    }
                  }
                ]
              },
              {
                "id": "any-counter",
                "displayName": "Any Counter",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "priority": -1,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": {
                      "kind": "lastDamageReceived",
                      "actor": "user"
                    }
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

        // 1. Multi-hit melee attack (3 x 10 = 30 damage) -> melee-counter deals 2 x 30 = 60 damage.
        var multiHitState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["melee-flurry", "ranged-bolt", "fixed-melee"], health: 200, speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["melee-counter", "any-counter"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        var multiHitResult = engine.ExecuteRound(
            multiHitState,
            TurnChoice.UseTechnique("alpha", "melee-flurry", "beta"),
            TurnChoice.UseTechnique("beta", "melee-counter", "alpha"));

        Assert.Equal(170, multiHitResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(140, multiHitResult.State.GetCombatant("alpha").CurrentHealth);

        // 2. Ranged attack -> melee-counter fails because category does not match "melee".
        var rangedResult = engine.ExecuteRound(
            multiHitState,
            TurnChoice.UseTechnique("alpha", "ranged-bolt", "beta"),
            TurnChoice.UseTechnique("beta", "melee-counter", "alpha"));

        Assert.Equal(175, rangedResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(200, rangedResult.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(rangedResult.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "beta" &&
            m.DetailId == "counter.no-melee-hit");

        // 3. Fixed-damage melee technique (DealDamage atom) -> melee-counter sees 18 and deals 36.
        var fixedResult = engine.ExecuteRound(
            multiHitState,
            TurnChoice.UseTechnique("alpha", "fixed-melee", "beta"),
            TurnChoice.UseTechnique("beta", "melee-counter", "alpha"));

        Assert.Equal(182, fixedResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(164, fixedResult.State.GetCombatant("alpha").CurrentHealth);

        // 4. Trait direct damage (contact-thorns) has no technique category: unfiltered any-counter sees 5,
        // while melee-counter does not trigger on trait damage.
        var thornsState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["melee-flurry", "melee-counter", "any-counter"], health: 200, speed: 30),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["ranged-bolt"],
                    health: 200,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "contact-thorns" }),
            ],
            ["left", "right"]);

        var thornsResult = engine.ExecuteRound(
            thornsState,
            TurnChoice.UseTechnique("alpha", "melee-flurry", "beta"),
            TurnChoice.UseTechnique("beta", "ranged-bolt", "alpha"));
        Assert.Equal(160, thornsResult.State.GetCombatant("alpha").CurrentHealth); // 3x5 thorns + 25 ranged = 40
    }

    [Fact]
    public void Direct_damage_from_traits_tokens_and_self_recoil_records_unfiltered_damage_without_technique_category()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("entry-needle", "passive")
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.SwitchIn, ActorSelector.OpponentActive, FormulaExpression.Constant(12m))
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("recoil-strike")
            {
                DisplayName = "Recoil Strike",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Constant(7m)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("inspect-damage")
            {
                DisplayName = "Inspect Damage",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "anyHit", PropertyValue.FromBoolean(true))
                        .When(GuardExpression.ActorTookDamageThisTurn(ActorSelector.User)),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "meleeHit", PropertyValue.FromBoolean(true))
                        .When(GuardExpression.ActorTookDamageThisTurn(ActorSelector.User, "melee")),
                    EffectAtom.SetProperty(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        "lastAny",
                        FormulaExpression.LastDamageReceived(ActorSelector.User)),
                    EffectAtom.SetProperty(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        "lastMelee",
                        FormulaExpression.LastDamageReceived(ActorSelector.User, "melee")),
                ],
            })
            .AddToken(new TokenDefinition("end-probe", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.User, "endAny", PropertyValue.FromBoolean(true))
                        .When(GuardExpression.ActorTookDamageThisTurn(ActorSelector.User)),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.User, "endMelee", PropertyValue.FromBoolean(true))
                        .When(GuardExpression.ActorTookDamageThisTurn(ActorSelector.User, "melee")),
                    EffectAtom.SetProperty(
                        EffectPhase.EndRound,
                        ActorSelector.User,
                        "endLastAny",
                        FormulaExpression.LastDamageReceived(ActorSelector.User)),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // 1. Switch-in trait deals 12 direct damage to alpha (categoryId = null); alpha's inspect-damage sees 12 unfiltered, 0 melee.
        var switchTraitState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["inspect-damage"], health: 200, speed: 10),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, speed: 20),
                TestCombatant.Create(
                    "gamma",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 200,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-needle" }),
            ],
            ["left", "right"]);

        var switchTraitResult = engine.ExecuteRound(
            switchTraitState,
            TurnChoice.Switch("beta", "gamma"),
            TurnChoice.UseTechnique("alpha", "inspect-damage", "gamma"));

        var alphaAfterTrait = switchTraitResult.State.GetCombatant("alpha");
        Assert.Equal(PropertyValue.FromBoolean(true), alphaAfterTrait.GetProperty("anyHit"));
        Assert.Null(alphaAfterTrait.GetProperty("meleeHit"));
        Assert.Equal(PropertyValue.FromNumber(12m), alphaAfterTrait.GetProperty("lastAny"));
        Assert.Equal(PropertyValue.FromNumber(0m), alphaAfterTrait.GetProperty("lastMelee"));

        // 2. Self-recoil from a melee technique does NOT count as incoming "melee" damage, only unfiltered damage.
        var recoilState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["recoil-strike"], health: 200, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, speed: 10),
            ],
            ["left", "right"]);
        recoilState.GetCombatant("alpha").Tokens.Add(new StateToken("end-probe"));

        var recoilResult = engine.ExecuteRound(recoilState, TurnChoice.UseTechnique("alpha", "recoil-strike", "beta"));
        var alphaAfterRecoil = recoilResult.State.GetCombatant("alpha");
        Assert.Equal(PropertyValue.FromBoolean(true), alphaAfterRecoil.GetProperty("endAny"));
        Assert.Null(alphaAfterRecoil.GetProperty("endMelee"));
        Assert.Equal(PropertyValue.FromNumber(7m), alphaAfterRecoil.GetProperty("endLastAny"));
    }

    [Fact]
    public void Json_same_affinity_passive_amplifies_damage_only_when_user_shares_technique_affinity()
    {
        const string json = """
        {
          "id": "same-affinity-pack",
          "ruleset": {
            "id": "same-affinity-rules",
            "affinities": [
              { "id": "flame" },
              { "id": "tide" },
              { "id": "neutral" }
            ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force" },
              "defenseByCategory": { "melee": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "traits": [
              {
                "id": "affinity-mastery",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 1.5,
                    "detailId": "affinity-mastery.boost",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsUser" },
                        { "kind": "userSharesTechniqueAffinity" }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "ember-slash",
                "displayName": "Ember Slash",
                "affinityId": "flame",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "wave-slash",
                "displayName": "Wave Slash",
                "affinityId": "tide",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "typeless-slash",
                "displayName": "Typeless Slash",
                "categoryId": "melee",
                "power": 20,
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
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral", "flame"],
                    ["ember-slash", "wave-slash", "typeless-slash"],
                    health: 200,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "affinity-mastery" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["ember-slash"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        // Dual-affinity user matches flame -> 20 * 1.5 = 30.
        var matching = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "ember-slash", "beta"));
        Assert.Equal(170, matching.State.GetCombatant("beta").CurrentHealth);

        // Mismatched affinity (tide) -> 20.
        var mismatched = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "wave-slash", "beta"));
        Assert.Equal(180, mismatched.State.GetCombatant("beta").CurrentHealth);

        // Typeless technique (no affinityId) -> 20.
        var typeless = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "typeless-slash", "beta"));
        Assert.Equal(180, typeless.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Json_slot_presence_bonus_damage_checks_any_or_specific_trait_in_slot_and_reacts_to_slot_clearing()
    {
        const string json = """
        {
          "id": "slot-bonus-pack",
          "ruleset": {
            "id": "slot-bonus-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force" },
              "defenseByCategory": { "melee": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [
              { "id": "passive" },
              { "id": "equipment" }
            ],
            "traits": [
              { "id": "iron-charm", "slotId": "equipment" },
              { "id": "blade-focus", "slotId": "passive" },
              { "id": "other-passive", "slotId": "passive" }
            ],
            "techniques": [
              {
                "id": "disarm-strike",
                "displayName": "Disarm Strike",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 1.5,
                    "detailId": "slot.occupied",
                    "when": {
                      "kind": "actorHasTraitInSlot",
                      "actor": "target",
                      "slotId": "equipment"
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "clearTraitSlot",
                    "target": "target",
                    "traitSlotId": "equipment",
                    "when": { "kind": "actionHit" }
                  }
                ]
              },
              {
                "id": "focused-strike",
                "displayName": "Focused Strike",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 2,
                    "detailId": "slot.exact-trait",
                    "when": {
                      "kind": "actorHasTraitInSlot",
                      "actor": "user",
                      "slotId": "passive",
                      "traitId": "blade-focus"
                    }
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

        // 1. Disarm Strike boosts damage when target holds any equipment, clears the slot, then deals base damage next turn.
        var disarmState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["disarm-strike", "focused-strike"],
                    health: 200,
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "blade-focus" }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["focused-strike"],
                    health: 200,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string>
                    {
                        ["equipment"] = "iron-charm",
                        ["passive"] = "other-passive",
                    }),
            ],
            ["left", "right"]);

        var turn1 = engine.ExecuteRound(disarmState, TurnChoice.UseTechnique("alpha", "disarm-strike", "beta"));
        Assert.Equal(170, turn1.State.GetCombatant("beta").CurrentHealth); // 20 * 1.5 = 30
        Assert.False(turn1.State.GetCombatant("beta").TraitsBySlot.ContainsKey("equipment"));

        var turn2 = engine.ExecuteRound(turn1.State, TurnChoice.UseTechnique("alpha", "disarm-strike", "beta"));
        Assert.Equal(150, turn2.State.GetCombatant("beta").CurrentHealth); // 20 (slot is now empty)

        // 2. Specific traitId match: alpha has blade-focus -> 40 damage; beta has other-passive -> 20 damage.
        var alphaFocused = engine.ExecuteRound(disarmState, TurnChoice.UseTechnique("alpha", "focused-strike", "beta"));
        Assert.Equal(160, alphaFocused.State.GetCombatant("beta").CurrentHealth);

        var betaFocused = engine.ExecuteRound(disarmState, TurnChoice.UseTechnique("beta", "focused-strike", "alpha"));
        Assert.Equal(180, betaFocused.State.GetCombatant("alpha").CurrentHealth);
    }

    [Fact]
    public void Json_affinity_based_token_immunity_blocks_affliction_via_actorHasAffinity_on_effect_and_blocker()
    {
        const string json = """
        {
          "id": "affinity-immunity-pack",
          "ruleset": {
            "id": "affinity-immunity-rules",
            "affinities": [
              { "id": "neutral" },
              { "id": "flame" },
              { "id": "frost" }
            ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "utility": "force" },
              "defenseByCategory": { "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "tokens": [
              { "id": "scorch", "scope": "combatant", "tags": [ "thermal-affliction" ] },
              { "id": "chill", "scope": "combatant", "tags": [ "cryo-affliction" ] },
              {
                "id": "cryo-affinity-rule",
                "scope": "field",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "target",
                    "tokenTag": "cryo-affliction",
                    "when": {
                      "kind": "actorHasAffinity",
                      "actor": "target",
                      "affinityId": "frost"
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "apply-scorch",
                "displayName": "Apply Scorch",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "scorch",
                    "when": {
                      "kind": "not",
                      "child": {
                        "kind": "actorHasAffinity",
                        "actor": "target",
                        "affinityId": "flame"
                      }
                    }
                  }
                ]
              },
              {
                "id": "apply-chill",
                "displayName": "Apply Chill",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "chill"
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

        // 1. Direct guard on applyToken: flame (including dual-affinity) is immune to scorch; neutral is afflicted.
        var flameTargetState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-scorch", "apply-chill"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral", "flame"], ["apply-scorch"], speed: 10),
            ],
            ["left", "right"]);

        var scorchFlame = engine.ExecuteRound(flameTargetState, TurnChoice.UseTechnique("alpha", "apply-scorch", "beta"));
        Assert.False(scorchFlame.State.GetCombatant("beta").HasToken("scorch"));

        var neutralTargetState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-scorch", "apply-chill"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["apply-scorch"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("cryo-affinity-rule");

        var scorchNeutral = engine.ExecuteRound(neutralTargetState, TurnChoice.UseTechnique("alpha", "apply-scorch", "beta"));
        Assert.True(scorchNeutral.State.GetCombatant("beta").HasToken("scorch"));

        // 2. Field BlockTokenApplication guarded by actorHasAffinity: frost target is blocked with event; neutral target is afflicted.
        var frostTargetState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-chill"], speed: 20),
                TestCombatant.Create("beta", "right", ["frost"], ["apply-chill"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("cryo-affinity-rule");

        var chillFrost = engine.ExecuteRound(frostTargetState, TurnChoice.UseTechnique("alpha", "apply-chill", "beta"));
        Assert.False(chillFrost.State.GetCombatant("beta").HasToken("chill"));
        Assert.Contains(chillFrost.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "beta" &&
            m.DetailId == "chill");

        var chillNeutral = engine.ExecuteRound(neutralTargetState, TurnChoice.UseTechnique("alpha", "apply-chill", "beta"));
        Assert.True(chillNeutral.State.GetCombatant("beta").HasToken("chill"));
    }

    [Fact]
    public void CompareFormula_evaluates_all_six_comparison_operators_with_dynamic_formulas_from_json()
    {
        const string json = """
        {
          "id": "compare-formula-pack",
          "ruleset": {
            "id": "compare-formula-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "utility": "force" },
              "defenseByCategory": { "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "techniques": [
              {
                "id": "probe-compare",
                "displayName": "Probe Compare",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "ltTrue",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "stat", "actor": "user", "statId": "tempo" },
                      "operator": "<",
                      "right": { "kind": "stat", "actor": "target", "statId": "tempo" }
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "ltEqBoundary",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "stat", "actor": "user", "statId": "force" },
                      "operator": "<",
                      "right": { "kind": "stat", "actor": "target", "statId": "force" }
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "lteTrue",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "stat", "actor": "user", "statId": "force" },
                      "operator": "<=",
                      "right": { "kind": "stat", "actor": "target", "statId": "force" }
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "eqTrue",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "stat", "actor": "user", "statId": "force" },
                      "operator": "==",
                      "right": 20.0
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "neqTrue",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "stat", "actor": "user", "statId": "tempo" },
                      "operator": "!=",
                      "right": { "kind": "stat", "actor": "target", "statId": "tempo" }
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "neqFalseOnEqual",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "stat", "actor": "user", "statId": "force" },
                      "operator": "!=",
                      "right": 20
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "gteTrue",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "stat", "actor": "user", "statId": "force" },
                      "operator": ">=",
                      "right": 20
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "gtTrue",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "stat", "actor": "target", "statId": "tempo" },
                      "operator": ">",
                      "right": { "kind": "stat", "actor": "user", "statId": "tempo" }
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "gtAlias",
                    "value": true,
                    "when": {
                      "kind": "compareFormula",
                      "left": { "kind": "currentHealth", "actor": "user" },
                      "operator": "greaterThanOrEqual",
                      "right": {
                        "kind": "divide",
                        "left": { "kind": "maxHealth", "actor": "user" },
                        "right": 2
                      }
                    }
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["probe-compare"], health: 100, force: 20, speed: 15),
                TestCombatant.Create("beta", "right", ["neutral"], ["probe-compare"], health: 100, force: 20, speed: 30),
            ],
            ["left", "right"]);

        var result = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]))
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "probe-compare", "beta"));

        var alpha = result.State.GetCombatant("alpha");
        Assert.Equal(PropertyValue.FromBoolean(true), alpha.GetProperty("ltTrue"));
        Assert.Null(alpha.GetProperty("ltEqBoundary"));
        Assert.Equal(PropertyValue.FromBoolean(true), alpha.GetProperty("lteTrue"));
        Assert.Equal(PropertyValue.FromBoolean(true), alpha.GetProperty("eqTrue"));
        Assert.Equal(PropertyValue.FromBoolean(true), alpha.GetProperty("neqTrue"));
        Assert.Null(alpha.GetProperty("neqFalseOnEqual"));
        Assert.Equal(PropertyValue.FromBoolean(true), alpha.GetProperty("gteTrue"));
        Assert.Equal(PropertyValue.FromBoolean(true), alpha.GetProperty("gtTrue"));
        Assert.Equal(PropertyValue.FromBoolean(true), alpha.GetProperty("gtAlias"));
    }

    [Fact]
    public void LastTechniqueId_tracks_executed_techniques_clones_independently_and_preserves_previous_during_current_action()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("ground")
            .AddAffinity("spark")
            .SetAffinity("spark", "ground", 0m)
            .AddToken(new TokenDefinition("stun", TokenScope.Combatant)
            {
                Effects = [EffectAtom.FailAction(EffectPhase.BeforeAction, "stun.blocked")],
            })
            .AddToken(new TokenDefinition("accuracy-ward", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAccuracy, "ward.blocked")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("echo-strike")
            {
                DisplayName = "Echo Strike",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(2m), "echo.consecutive")
                        .When(GuardExpression.LastTechniqueIs(ActorSelector.User, "echo-strike")),
                ],
            })
            .AddTechnique(new TechniqueDefinition("read-opponent-last")
            {
                DisplayName = "Read Opponent Last",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "sawEcho", PropertyValue.FromBoolean(true))
                        .When(GuardExpression.LastTechniqueIs(ActorSelector.Target, "echo-strike")),
                ],
            })
            .AddTechnique(new TechniqueDefinition("whiff-strike")
            {
                DisplayName = "Whiff Strike",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 0,
            })
            .AddTechnique(new TechniqueDefinition("spark-hex")
            {
                DisplayName = "Spark Hex",
                AffinityId = "spark",
                CheckAffinityImmunity = true,
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
            })
            .AddTechnique(new TechniqueDefinition("limited-strike")
            {
                DisplayName = "Limited Strike",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                BaseResource = 1,
                ResourceCost = 1,
            })
            .Build();

        var initial = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["echo-strike", "whiff-strike", "spark-hex", "limited-strike"], health: 200, speed: 30),
                TestCombatant.Create("alpha-reserve", "left", ["neutral"], ["jab"], health: 200, speed: 15),
                TestCombatant.Create("beta", "right", ["ground"], ["read-opponent-last", "jab"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        Assert.Null(initial.GetCombatant("alpha").LastTechniqueId);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // Turn 1: alpha uses echo-strike (first time -> NOT doubled, deals 20);
        // beta acts second in same turn and sees alpha's LastTechniqueId == "echo-strike".
        var turn1 = engine.ExecuteRound(
            initial,
            TurnChoice.UseTechnique("alpha", "echo-strike", "beta"),
            TurnChoice.UseTechnique("beta", "read-opponent-last", "alpha"));

        Assert.Null(initial.GetCombatant("alpha").LastTechniqueId); // original state untouched
        Assert.Equal("echo-strike", turn1.State.GetCombatant("alpha").LastTechniqueId);
        Assert.Equal("read-opponent-last", turn1.State.GetCombatant("beta").LastTechniqueId);
        Assert.Equal(180, turn1.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(PropertyValue.FromBoolean(true), turn1.State.GetCombatant("beta").GetProperty("sawEcho"));

        // Clone preserves LastTechniqueId independently.
        var cloned = turn1.State.Clone();
        Assert.Equal("echo-strike", cloned.GetCombatant("alpha").LastTechniqueId);

        // Turn 2: alpha uses echo-strike consecutively -> doubled to 40 damage.
        var turn2 = engine.ExecuteRound(
            turn1.State,
            TurnChoice.UseTechnique("alpha", "echo-strike", "beta"));
        Assert.Equal(140, turn2.State.GetCombatant("beta").CurrentHealth);

        // BeforeAction block (stun) does NOT overwrite LastTechniqueId.
        var stunned = turn2.State.Clone();
        stunned.GetCombatant("alpha").Tokens.Add(new StateToken("stun"));
        var stunnedResult = engine.ExecuteRound(
            stunned,
            TurnChoice.UseTechnique("alpha", "whiff-strike", "beta"));
        Assert.Equal("echo-strike", stunnedResult.State.GetCombatant("alpha").LastTechniqueId);

        // Switch does NOT clear LastTechniqueId.
        var switched = engine.ExecuteRound(
            turn2.State,
            TurnChoice.Switch("alpha", "alpha-reserve"));
        Assert.Equal("echo-strike", switched.State.GetCombatant("alpha").LastTechniqueId);

        // Miss updates LastTechniqueId because TechniqueUsed occurred.
        var missed = engine.ExecuteRound(
            turn2.State,
            TurnChoice.UseTechnique("alpha", "whiff-strike", "beta"));
        Assert.Equal("whiff-strike", missed.State.GetCombatant("alpha").LastTechniqueId);

        // Non-damaging affinity immunity updates LastTechniqueId because TechniqueUsed occurred.
        var immune = engine.ExecuteRound(
            missed.State,
            TurnChoice.UseTechnique("alpha", "spark-hex", "beta"));
        Assert.Equal("spark-hex", immune.State.GetCombatant("alpha").LastTechniqueId);

        // BeforeAccuracy block updates LastTechniqueId because TechniqueUsed occurred.
        var warded = immune.State.Clone();
        warded.GetCombatant("beta").Tokens.Add(new StateToken("accuracy-ward"));
        var wardedResult = engine.ExecuteRound(
            warded,
            TurnChoice.UseTechnique("alpha", "echo-strike", "beta"));
        Assert.Equal("echo-strike", wardedResult.State.GetCombatant("alpha").LastTechniqueId);

        // Resource exhaustion failure (resource.empty) does NOT overwrite LastTechniqueId.
        var spendOnce = engine.ExecuteRound(
            wardedResult.State,
            TurnChoice.UseTechnique("alpha", "limited-strike", "beta"));
        Assert.Equal("limited-strike", spendOnce.State.GetCombatant("alpha").LastTechniqueId);

        var switchedAfterSpend = engine.ExecuteRound(
            spendOnce.State,
            TurnChoice.UseTechnique("alpha", "whiff-strike", "beta"));
        Assert.Equal("whiff-strike", switchedAfterSpend.State.GetCombatant("alpha").LastTechniqueId);

        var emptyResourceFail = engine.ExecuteRound(
            switchedAfterSpend.State,
            TurnChoice.UseTechnique("alpha", "limited-strike", "beta"));
        Assert.Contains(emptyResourceFail.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "resource.empty");
        Assert.Equal("whiff-strike", emptyResourceFail.State.GetCombatant("alpha").LastTechniqueId);
    }

    [Fact]
    public void LastTechniqueId_records_fallback_technique_when_resource_exhaustion_substitutes_fallback()
    {
        var rules = TestRules.BasicBuilder()
            .WithResourceExhaustionPolicy(new ResourceExhaustionPolicy("desperate-hit"))
            .AddTechnique(new TechniqueDefinition("single-use")
            {
                DisplayName = "Single Use",
                CategoryId = "melee",
                Power = 15,
                Accuracy = 100,
                BaseResource = 1,
                ResourceCost = 1,
            })
            .AddTechnique(new TechniqueDefinition("desperate-hit")
            {
                DisplayName = "Desperate Hit",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                BaseResource = null,
                ResourceCost = 0,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["single-use"], health: 200, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var round1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "single-use", "beta"));
        Assert.Equal("single-use", round1.State.GetCombatant("alpha").LastTechniqueId);

        var round2 = engine.ExecuteRound(round1.State, TurnChoice.UseTechnique("alpha", "single-use", "beta"));
        Assert.Contains(round2.Messages, m => m.Kind == BattleEventKind.ResourceFallbackUsed && m.SourceId == "desperate-hit");
        Assert.Equal("desperate-hit", round2.State.GetCombatant("alpha").LastTechniqueId);
    }

    [Fact]
    public void Guard_and_formula_factories_reject_invalid_selectors_operators_and_blank_identifiers()
    {
        Assert.Throws<ArgumentException>(() => GuardExpression.ActorHasAffinity(ActorSelector.Field, "flame"));
        Assert.Throws<ArgumentException>(() => GuardExpression.ActorHasAffinity(ActorSelector.Target, " "));
        Assert.Throws<ArgumentException>(() => GuardExpression.ActorHasTraitInSlot(ActorSelector.UserSide, "passive"));
        Assert.Throws<ArgumentException>(() => GuardExpression.ActorHasTraitInSlot(ActorSelector.User, " "));
        Assert.Throws<ArgumentException>(() => GuardExpression.ActorHasTraitInSlot(ActorSelector.User, "passive", " "));
        Assert.Throws<ArgumentException>(() => GuardExpression.ActorTookDamageThisTurn(ActorSelector.TargetSide));
        Assert.Throws<ArgumentException>(() => GuardExpression.ActorTookDamageThisTurn(ActorSelector.User, " "));
        Assert.Throws<ArgumentException>(() => GuardExpression.LastTechniqueIs(ActorSelector.Field, "jab"));
        Assert.Throws<ArgumentException>(() => GuardExpression.LastTechniqueIs(ActorSelector.User, " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => GuardExpression.CompareFormula(
            FormulaExpression.Constant(1m),
            (FormulaComparisonOperator)999,
            FormulaExpression.Constant(1m)));
        Assert.Throws<ArgumentException>(() => FormulaExpression.LastDamageReceived(ActorSelector.Field));
        Assert.Throws<ArgumentException>(() => FormulaExpression.LastDamageReceived(ActorSelector.User, " "));
    }

    [Fact]
    public void Every_declared_GuardKind_and_LastDamageReceived_preserves_existing_ordinals_and_evaluates_safely()
    {
        // Preserve existing GuardKind ordinals 0..28.
        Assert.Equal(0, (int)GuardKind.Always);
        Assert.Equal(26, (int)GuardKind.PropertyEquals);
        Assert.Equal(27, (int)GuardKind.TechniquePropertyEquals);
        Assert.Equal(28, (int)GuardKind.TraitPropertyEquals);

        // Preserve existing FormulaKind ordinals 0..26 and append LastDamageReceived after BasePower.
        Assert.Equal(26, (int)FormulaKind.BasePower);
        Assert.Equal(27, (int)FormulaKind.LastDamageReceived);

        // Evaluate every GuardKind and LastDamageReceived in EndRound (where Target and Technique are null)
        // to ensure no NullReferenceException or unhandled exception occurs.
        var effects = Enum.GetValues<GuardKind>()
            .Select((kind, index) =>
                EffectAtom.SetProperty(
                    EffectPhase.EndRound,
                    ActorSelector.User,
                    $"guard_{index}",
                    FormulaExpression.LastDamageReceived(ActorSelector.Target))
                .When(new GuardExpression { Kind = kind }))
            .ToArray();

        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("probe-token", TokenScope.Combatant) { Effects = effects })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        state.GetCombatant("alpha").Tokens.Add(new StateToken("probe-token"));

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(state);
        Assert.NotNull(result);
    }

    [Theory]
    [InlineData("""{ "kind": "compareFormula", "left": 1, "operator": "=", "right": 1 }""")]
    [InlineData("""{ "kind": "compareFormula", "left": 1, "operator": "~=", "right": 1 }""")]
    [InlineData("""{ "kind": "compareFormula", "left": 1, "operator": "", "right": 1 }""")]
    [InlineData("""{ "kind": "compareFormula", "operator": "==", "right": 1 }""")]
    [InlineData("""{ "kind": "compareFormula", "left": 1, "operator": "==" }""")]
    [InlineData("""{ "kind": "actorHasAffinity", "actor": "field", "affinityId": "flame" }""")]
    [InlineData("""{ "kind": "actorHasAffinity", "actor": "target", "affinityId": "   " }""")]
    [InlineData("""{ "kind": "actorHasTraitInSlot", "actor": "userSide", "slotId": "passive" }""")]
    [InlineData("""{ "kind": "actorHasTraitInSlot", "actor": "user", "slotId": "" }""")]
    [InlineData("""{ "kind": "actorHasTraitInSlot", "actor": "user", "slotId": "passive", "traitId": "  " }""")]
    [InlineData("""{ "kind": "actorHasTraitInSlot", "actor": "user", "slotId": "passive", "traitId": 123 }""")]
    [InlineData("""{ "kind": "actorTookDamageThisTurn", "actor": "targetSide" }""")]
    [InlineData("""{ "kind": "actorTookDamageThisTurn", "actor": "user", "categoryId": "" }""")]
    [InlineData("""{ "kind": "actorTookDamageThisTurn", "actor": "user", "categoryId": 42 }""")]
    [InlineData("""{ "kind": "lastTechniqueIs", "actor": "field", "techniqueId": "jab" }""")]
    [InlineData("""{ "kind": "lastTechniqueIs", "actor": "user", "techniqueId": "  " }""")]
    public void ContentPackLoader_rejects_invalid_new_guard_definitions(string guardJson)
    {
        var json = $$"""
        {
          "id": "invalid-guard-pack",
          "ruleset": {
            "id": "invalid-guard-rules",
            "techniques": [
              {
                "id": "probe",
                "displayName": "Probe",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "heal",
                    "target": "user",
                    "amount": 5,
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

    [Theory]
    [InlineData("""{ "kind": "lastDamageReceived", "actor": "field" }""")]
    [InlineData("""{ "kind": "lastDamageReceived", "actor": "userSide" }""")]
    [InlineData("""{ "kind": "lastDamageReceived", "actor": "user", "categoryId": "" }""")]
    [InlineData("""{ "kind": "lastDamageReceived", "actor": "user", "categoryId": "   " }""")]
    [InlineData("""{ "kind": "lastDamageReceived", "actor": "user", "categoryId": 99 }""")]
    public void ContentPackLoader_rejects_invalid_lastDamageReceived_formula_definitions(string formulaJson)
    {
        var json = $$"""
        {
          "id": "invalid-formula-pack",
          "ruleset": {
            "id": "invalid-formula-rules",
            "techniques": [
              {
                "id": "probe",
                "displayName": "Probe",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": {{formulaJson}}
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
    public void ContentPackValidator_validates_new_guards_and_lastDamageReceived_in_strict_authoring_and_patch_modes()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddTrait(new TraitDefinition("iron-charm", "equipment"))
            .AddTechnique(new TechniqueDefinition("ref-check")
            {
                DisplayName = "Ref Check",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.Heal(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Constant(5))
                        .When(GuardExpression.All(
                            GuardExpression.ActorHasAffinity(ActorSelector.Target, "missing-aff"),
                            GuardExpression.ActorHasTraitInSlot(ActorSelector.Target, "missing-slot"),
                            GuardExpression.ActorHasTraitInSlot(ActorSelector.Target, "passive", "missing-trait"),
                            GuardExpression.ActorHasTraitInSlot(ActorSelector.Target, "passive", "iron-charm"),
                            GuardExpression.LastTechniqueIs(ActorSelector.User, "missing-tech"),
                            GuardExpression.CompareFormula(
                                FormulaExpression.TokenStacks(ActorSelector.User, "missing-tok"),
                                FormulaComparisonOperator.GreaterThan,
                                FormulaExpression.Stat(ActorSelector.User, "missing-stat")))),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        new FormulaExpression
                        {
                            Kind = FormulaKind.LastDamageReceived,
                            Actor = ActorSelector.Field,
                            CategoryId = "   ",
                        }),
                    EffectAtom.Heal(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Constant(1))
                        .When(new GuardExpression
                        {
                            Kind = GuardKind.CompareFormula,
                            Left = null,
                            Right = null,
                            ComparisonOperator = (FormulaComparisonOperator)999,
                        }),
                ],
            })
            .Build();

        var pack = new ContentPackDefinition("validator-pack", rules, new PresentationDefinition([], [], []), "hash");
        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.False(authoring.IsValid);

        // Reference errors in strict mode -> downgraded to warnings in authoring mode.
        string[] expectedMissingCodes =
        [
            "missing-affinity",
            "missing-trait-slot",
            "missing-trait",
            "missing-technique",
            "missing-token",
            "missing-stat",
        ];

        foreach (var code in expectedMissingCodes)
        {
            Assert.Contains(strict.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == code);
            Assert.Contains(authoring.Issues, i => i.Severity == ContentPackValidationSeverity.Warning && i.Code == code);
        }

        // Structural and slot-mismatch errors remain errors in BOTH strict and authoring modes.
        string[] expectedStructuralCodes =
        [
            "trait-slot-mismatch",
            "invalid-formula-selector",
            "invalid-category-id",
            "invalid-guard-operator",
            "invalid-guard-operand",
        ];

        foreach (var code in expectedStructuralCodes)
        {
            Assert.Contains(strict.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == code);
            Assert.Contains(authoring.Issues, i => i.Severity == ContentPackValidationSeverity.Error && i.Code == code);
        }

        // Entity patch structural validation catches malformed guards and LastDamageReceived inside addEffects.
        var basePack = new ContentPackDefinition(
            "base-pack",
            TestRules.BasicBuilder().Build(),
            new PresentationDefinition([], [], []),
            "base-hash");

        var malformedPatchPack = new ContentPackDefinition(
            "patch-pack",
            new RulesetDefinition("patch-rules"),
            new PresentationDefinition([], [], []),
            "patch-hash",
            Dependencies: [new PackDependencyDefinition("base-pack")])
        {
            Patches = new RulesetPatchSet
            {
                Techniques =
                [
                    new TechniquePatchDefinition("jab")
                    {
                        Effects = new EffectListPatch
                        {
                            Add =
                            [
                                EffectAtom.Heal(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Constant(1))
                                    .When(new GuardExpression
                                    {
                                        Kind = GuardKind.CompareFormula,
                                        Left = new FormulaExpression { Kind = FormulaKind.LastDamageReceived, Actor = ActorSelector.Field },
                                        Right = FormulaExpression.Constant(1m),
                                        ComparisonOperator = FormulaComparisonOperator.Equal,
                                    }),
                                EffectAtom.Heal(EffectPhase.AfterAction, ActorSelector.User, FormulaExpression.Constant(1))
                                    .When(new GuardExpression
                                    {
                                        Kind = GuardKind.ActorHasAffinity,
                                        Actor = ActorSelector.UserSide,
                                        AffinityId = "",
                                    }),
                            ],
                        },
                    },
                ],
            },
        };

        var composition = ContentPackValidator.ValidateComposition(basePack, malformedPatchPack);
        Assert.False(composition.IsValid);
        Assert.Contains(composition.Issues, i => i.Code == "invalid-formula-selector");
        Assert.Contains(composition.Issues, i => i.Code == "invalid-guard-selector");
        Assert.Contains(composition.Issues, i => i.Code == "invalid-affinity-id");
    }

    [Fact]
    public void New_guards_and_turn_history_preserve_deterministic_replays_with_zero_extra_rng()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("flame")
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("affinity-mastery", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(1.5m), "affinity-mastery")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.UserSharesTechniqueAffinity())),
                ],
            })
            .AddTechnique(new TechniqueDefinition("flame-jab")
            {
                DisplayName = "Flame Jab",
                AffinityId = "flame",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
            })
            .AddTechnique(new TechniqueDefinition("retaliate-strike")
            {
                DisplayName = "Retaliate Strike",
                CategoryId = "melee",
                Power = 15,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(2m), "retaliate")
                        .When(GuardExpression.All(
                            GuardExpression.ActorTookDamageThisTurn(ActorSelector.User, "melee"),
                            GuardExpression.CompareFormula(
                                FormulaExpression.LastDamageReceived(ActorSelector.User, "melee"),
                                FormulaComparisonOperator.GreaterThanOrEqual,
                                FormulaExpression.Constant(20m)))),
                ],
            })
            .Build();

        BattleState CreateInitialState() => BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["flame"],
                    ["flame-jab"],
                    health: 200,
                    speed: 30,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "affinity-mastery" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["retaliate-strike"], health: 200, speed: 10),
            ],
            ["left", "right"]);

        TurnChoice[] roundChoices =
        [
            TurnChoice.UseTechnique("alpha", "flame-jab", "beta"),
            TurnChoice.UseTechnique("beta", "retaliate-strike", "alpha"),
        ];

        var rng = new CountingRandomSource(1337);
        var round1 = new BattleEngine(rules, rng).ExecuteRound(CreateInitialState(), roundChoices);
        Assert.Equal(0, rng.CallCount);
        Assert.Equal(170, round1.State.GetCombatant("beta").CurrentHealth);  // 20 * 1.5 = 30
        Assert.Equal(170, round1.State.GetCombatant("alpha").CurrentHealth); // 15 * 2 = 30

        var manifest = BattleReplayManifest.Capture(
            rulesetVersion: "1.0.0",
            contentHash: "test-hash",
            seed: 1337,
            choices: roundChoices,
            result: round1);

        var replay = BattleReplayRunner.Run(rules, CreateInitialState(), manifest, "1.0.0", "test-hash");
        Assert.True(replay.MatchesManifest);
        Assert.Empty(replay.Mismatches);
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
