using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class ContentPackPatchingTests
{
    [Fact]
    public void Two_independent_overlay_packs_patching_different_combatant_aspects_compose_cleanly_in_every_permutation()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base-roster",
          "version": "1.0.0",
          "ruleset": {
            "affinities": [
              { "id": "spark" },
              { "id": "steel" }
            ],
            "traitSlots": [
              { "id": "passive" },
              { "id": "equipment" }
            ],
            "traits": [
              { "id": "static-coat", "slotId": "passive" },
              { "id": "focus-lens", "slotId": "equipment" }
            ],
            "techniques": [
              { "id": "arc-strike", "affinityId": "spark", "categoryId": "default", "power": 50 },
              { "id": "volt-dash", "affinityId": "spark", "categoryId": "default", "power": 40, "priority": 1 },
              { "id": "iron-shell", "affinityId": "steel", "categoryId": "utility", "power": 0 }
            ],
            "combatants": [
              {
                "id": "volt-runner",
                "displayName": "Volt Runner",
                "displayNames": { "en": "Volt Runner" },
                "affinityIds": [ "spark" ],
                "stats": { "health": 100, "attack": 60, "defense": 50, "speed": 70 },
                "baseStats": { "health": 70, "attack": 60, "defense": 50, "speed": 70 },
                "techniqueIds": [ "arc-strike" ],
                "techniquePoolIds": [ "arc-strike" ],
                "traitsBySlot": { "passive": "static-coat" },
                "presets": [
                  { "id": "standard", "displayName": "Standard", "techniqueIds": [ "arc-strike" ] }
                ]
              }
            ]
          }
        }
        """);

        var overlayA = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-techniques",
          "dependencies": [ { "id": "base-roster" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "volt-runner",
                "mode": "patch",
                "displayNames": { "es": "Corredor Voltio" },
                "addTechniquePoolIds": [ "volt-dash" ],
                "addPresets": [
                  { "id": "skirmisher", "displayName": "Skirmisher", "techniqueIds": [ "arc-strike", "volt-dash" ] }
                ]
              }
            ]
          }
        }
        """);

        var overlayB = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-loadout",
          "dependencies": [ { "id": "base-roster" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "volt-runner",
                "mode": "patch",
                "addAffinityIds": [ "steel" ],
                "stats": { "speed": 85 },
                "baseStats": { "speed": 85 },
                "addTechniqueIds": [ "iron-shell" ],
                "addTechniquePoolIds": [ "iron-shell" ],
                "traitsBySlot": { "equipment": "focus-lens" }
              }
            ]
          }
        }
        """);

        ContentPackDefinition[][] permutations =
        [
            [basePack, overlayA, overlayB],
            [basePack, overlayB, overlayA],
            [overlayA, basePack, overlayB],
            [overlayA, overlayB, basePack],
            [overlayB, basePack, overlayA],
            [overlayB, overlayA, basePack],
        ];

        var baseline = ContentPackComposer.ComposeStrict("composed-arena", permutations[0]);
        var runner = baseline.Ruleset.GetCombatantArchetype("volt-runner");

        Assert.Equal("Volt Runner", runner.GetDisplayName("en"));
        Assert.Equal("Corredor Voltio", runner.GetDisplayName("es"));
        Assert.Equal(["spark", "steel"], runner.AffinityIds);
        Assert.Equal(100, runner.Stats["health"]);
        Assert.Equal(60, runner.Stats["attack"]);
        Assert.Equal(50, runner.Stats["defense"]);
        Assert.Equal(85, runner.Stats["speed"]);
        Assert.Equal(85, runner.BaseStats["speed"]);
        Assert.Equal(["arc-strike", "iron-shell"], runner.TechniqueIds);
        Assert.Equal(["arc-strike", "iron-shell", "volt-dash"], runner.TechniquePoolIds);
        Assert.Equal("static-coat", runner.TraitsBySlot["passive"]);
        Assert.Equal("focus-lens", runner.TraitsBySlot["equipment"]);
        Assert.Equal(["standard", "skirmisher"], runner.Presets.Select(p => p.Id).ToArray());

        // Source packs remain unmutated.
        var originalRunner = basePack.Ruleset.GetCombatantArchetype("volt-runner");
        Assert.Equal(["arc-strike"], originalRunner.TechniqueIds);
        Assert.Equal(["arc-strike"], originalRunner.TechniquePoolIds);
        Assert.Equal(70, originalRunner.Stats["speed"]);
        Assert.Single(originalRunner.TraitsBySlot);
        Assert.Single(originalRunner.Presets);

        foreach (var permutation in permutations.Skip(1))
        {
            var composed = ContentPackComposer.ComposeStrict("composed-arena", permutation);
            var permutedRunner = composed.Ruleset.GetCombatantArchetype("volt-runner");
            Assert.Equal(baseline.ContentHash, composed.ContentHash);
            Assert.Equal(runner.TechniqueIds, permutedRunner.TechniqueIds);
            Assert.Equal(runner.TechniquePoolIds, permutedRunner.TechniquePoolIds);
            Assert.Equal(runner.Stats["speed"], permutedRunner.Stats["speed"]);
            Assert.Equal(runner.TraitsBySlot["passive"], permutedRunner.TraitsBySlot["passive"]);
            Assert.Equal(runner.TraitsBySlot["equipment"], permutedRunner.TraitsBySlot["equipment"]);
            Assert.Equal(runner.Presets.Select(p => p.Id), permutedRunner.Presets.Select(p => p.Id));
        }
    }

    [Fact]
    public void Combatant_patch_supports_removals_preset_patching_and_clearing_nullable_fields()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "affinities": [ { "id": "spark" }, { "id": "stone" } ],
            "statProfiles": [
              { "id": "nimble", "statMultipliers": { "speed": 1.1 } },
              { "id": "sturdy", "statMultipliers": { "defense": 1.1 } }
            ],
            "traitSlots": [ { "id": "passive" }, { "id": "equipment" } ],
            "traits": [
              { "id": "static-coat", "slotId": "passive" },
              { "id": "focus-lens", "slotId": "equipment" }
            ],
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "hero",
                "displayName": "Hero",
                "displayNames": { "en": "Hero", "fr": "Héros" },
                "affinityIds": [ "spark", "stone" ],
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1", "t2" ],
                "techniquePoolIds": [ "t1", "t2", "t3" ],
                "traitsBySlot": { "passive": "static-coat", "equipment": "focus-lens" },
                "portraitAssetId": "hero-portrait",
                "presets": [
                  {
                    "id": "alpha",
                    "displayName": "Alpha",
                    "displayNames": { "en": "Alpha" },
                    "techniqueIds": [ "t1" ],
                    "statProfileId": "nimble",
                    "level": 50,
                    "individualValues": { "attack": 10, "speed": 15 },
                    "effortValues": { "attack": 100, "speed": 200 }
                  },
                  {
                    "id": "obsolete",
                    "displayName": "Obsolete",
                    "techniqueIds": [ "t2" ]
                  }
                ]
              }
            ]
          },
          "presentation": {
            "assets": [
              { "id": "hero-portrait", "path": "portraits/hero.png", "kind": "sprite" }
            ]
          }
        }
        """);

        var patchPack = ContentPackLoader.LoadJson("""
        {
          "id": "patch",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "displayName": "Apex Hero",
                "removeDisplayNames": [ "fr" ],
                "removeAffinityIds": [ "STONE" ],
                "removeTechniqueIds": [ "t1" ],
                "addTechniqueIds": [ "t2", "t3" ],
                "removeTechniquePoolIds": [ "t1" ],
                "removeTraitsBySlot": [ "equipment" ],
                "portraitAssetId": null,
                "removePresetIds": [ "obsolete" ],
                "patchPresets": [
                  {
                    "id": "alpha",
                    "displayNames": { "es": "Alfa" },
                    "addTechniqueIds": [ "t3" ],
                    "statProfileId": "sturdy",
                    "level": 60,
                    "effortValues": { "defense": 120 },
                    "removeEffortValues": [ "attack" ]
                  }
                ]
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("patched-hero", basePack, patchPack);
        var hero = composed.Ruleset.GetCombatantArchetype("hero");

        Assert.Equal("Apex Hero", hero.DisplayName);
        Assert.False(hero.DisplayNames.ContainsKey("fr"));
        Assert.Equal("Hero", hero.DisplayNames["en"]);
        Assert.Equal(["spark"], hero.AffinityIds);
        Assert.Equal(["t2", "t3"], hero.TechniqueIds);
        Assert.Equal(["t2", "t3"], hero.TechniquePoolIds);
        Assert.Single(hero.TraitsBySlot);
        Assert.Equal("static-coat", hero.TraitsBySlot["passive"]);
        Assert.Null(hero.PortraitAssetId);

        var preset = Assert.Single(hero.Presets);
        Assert.Equal("alpha", preset.Id);
        Assert.Equal("Alpha", preset.GetDisplayName("en"));
        Assert.Equal("Alfa", preset.GetDisplayName("es"));
        Assert.Equal(["t1", "t3"], preset.TechniqueIds);
        Assert.Equal("sturdy", preset.StatProfileId);
        Assert.Equal(60, preset.Level);
        Assert.Equal(10, preset.IndividualValues["attack"]);
        Assert.False(preset.EffortValues.ContainsKey("attack"));
        Assert.Equal(200, preset.EffortValues["speed"]);
        Assert.Equal(120, preset.EffortValues["defense"]);
    }

    [Fact]
    public void Technique_token_trait_and_affinity_patches_merge_non_destructively()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "affinities": [
              { "id": "spark", "tags": [ "energy" ], "displayNames": { "en": "Spark" } },
              { "id": "stone" }
            ],
            "traitSlots": [
              { "id": "passive" },
              { "id": "innate" }
            ],
            "tokens": [
              {
                "id": "charged",
                "scope": "combatant",
                "tags": [ "buff" ],
                "displayNames": { "en": "Charged" },
                "effects": [
                  { "phase": "modifyDamage", "kind": "modifyDamage", "amount": 1.1, "detailId": "base.charge" }
                ]
              }
            ],
            "traits": [
              {
                "id": "conductor",
                "slotId": "passive",
                "tags": [ "electric" ],
                "displayNames": { "en": "Conductor" },
                "effects": [
                  { "phase": "switchIn", "kind": "activateTrait" }
                ]
              }
            ],
            "techniques": [
              {
                "id": "arc-strike",
                "displayName": "Arc Strike",
                "displayNames": { "en": "Arc Strike" },
                "descriptions": { "en": "Strikes with an arc." },
                "affinityId": "spark",
                "affinityOverrides": { "stone": 1.0 },
                "categoryId": "default",
                "power": 50,
                "accuracy": 95,
                "baseResource": 10,
                "tags": [ "ranged" ],
                "aiHints": { "roles": [ "finisher" ], "weights": { "base": 10 } },
                "effects": [
                  { "phase": "afterHit", "kind": "applyToken", "target": "user", "tokenId": "charged", "duration": 2 }
                ]
              }
            ]
          }
        }
        """);

        var overlayPack = ContentPackLoader.LoadJson("""
        {
          "id": "overlay",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "affinities": [
              {
                "id": "spark",
                "mode": "patch",
                "addTags": [ "conductive" ],
                "displayNames": { "es": "Chispa" }
              }
            ],
            "tokens": [
              {
                "id": "charged",
                "mode": "patch",
                "addTags": [ "volatile" ],
                "displayNames": { "es": "Cargado" },
                "tickWhileBenched": true,
                "clearOnSwitchOut": true,
                "addEffects": [
                  { "phase": "endRound", "kind": "heal", "target": "sourceOwner", "amount": 5 }
                ]
              }
            ],
            "traits": [
              {
                "id": "conductor",
                "mode": "patch",
                "slotId": "innate",
                "addTags": [ "aura" ],
                "removeTags": [ "electric" ],
                "displayNames": { "es": "Conductor" },
                "addEffects": [
                  { "phase": "switchIn", "kind": "applyToken", "target": "sourceOwner", "tokenId": "charged", "duration": 1 }
                ]
              }
            ],
            "techniques": [
              {
                "id": "arc-strike",
                "mode": "patch",
                "displayNames": { "es": "Golpe Arco" },
                "descriptions": { "es": "Golpea con un arco." },
                "power": 65,
                "checkAffinityImmunity": true,
                "baseResource": null,
                "addTags": [ "signature" ],
                "removeTags": [ "ranged" ],
                "affinityOverrides": { "spark": 0.5 },
                "removeAffinityOverrides": [ "stone" ],
                "aiHints": {
                  "addRoles": [ "setup" ],
                  "weights": { "opening": 5 },
                  "removeWeights": [ "base" ]
                },
                "addEffects": [
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "speed", "amount": 1 }
                ]
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("patched-entities", basePack, overlayPack);

        var spark = composed.Ruleset.FindAffinity("spark")!;
        Assert.Equal(["energy", "conductive"], spark.Tags.ToArray());
        Assert.Equal("Spark", spark.GetDisplayName("en"));
        Assert.Equal("Chispa", spark.GetDisplayName("es"));

        var charged = composed.Ruleset.FindToken("charged")!;
        Assert.Equal(TokenScope.Combatant, charged.Scope);
        Assert.Equal(["buff", "volatile"], charged.Tags.ToArray());
        Assert.Equal("Charged", charged.GetDisplayName("en"));
        Assert.Equal("Cargado", charged.GetDisplayName("es"));
        Assert.True(charged.TickWhileBenched);
        Assert.True(charged.ClearOnSwitchOut);
        Assert.Equal(2, charged.Effects.Count);
        Assert.Equal(AtomKind.ModifyDamage, charged.Effects[0].Kind);
        Assert.Equal(AtomKind.Heal, charged.Effects[1].Kind);

        var conductor = composed.Ruleset.FindTrait("conductor")!;
        Assert.Equal("innate", conductor.SlotId);
        Assert.Equal(["aura"], conductor.Tags.ToArray());
        Assert.Equal("Conductor", conductor.GetDisplayName("es"));
        Assert.Equal(2, conductor.Effects.Count);

        var arcStrike = composed.Ruleset.GetTechnique("arc-strike");
        Assert.Equal("Arc Strike", arcStrike.GetDisplayName("en"));
        Assert.Equal("Golpe Arco", arcStrike.GetDisplayName("es"));
        Assert.Equal("Strikes with an arc.", arcStrike.GetDescription("en"));
        Assert.Equal("Golpea con un arco.", arcStrike.GetDescription("es"));
        Assert.Equal("spark", arcStrike.AffinityId);
        Assert.Equal(65, arcStrike.Power);
        Assert.Equal(95, arcStrike.Accuracy);
        Assert.True(arcStrike.CheckAffinityImmunity);
        Assert.Null(arcStrike.BaseResource);
        Assert.Equal(["signature"], arcStrike.Tags.ToArray());
        Assert.False(arcStrike.AffinityMultiplierOverrides.ContainsKey("stone"));
        Assert.Equal(0.5m, arcStrike.AffinityMultiplierOverrides["spark"]);
        Assert.Equal(["finisher", "setup"], arcStrike.AiHints.Roles.ToArray());
        Assert.False(arcStrike.AiHints.Weights.ContainsKey("base"));
        Assert.Equal(5m, arcStrike.AiHints.Weights["opening"]);
        Assert.Equal(2, arcStrike.Effects.Count);
    }

    [Fact]
    public void Entities_without_patch_mode_preserve_full_replacement_backwards_compatibility()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "hero",
                "displayNames": { "en": "Hero", "es": "Héroe" },
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ],
                "presets": [
                  { "id": "base-preset", "techniqueIds": [ "t1" ] }
                ]
              }
            ]
          }
        }
        """);

        var replacePack = ContentPackLoader.LoadJson("""
        {
          "id": "replace-layer",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "replace",
                "stats": { "health": 130, "attack": 70, "defense": 60, "speed": 80 },
                "techniqueIds": [ "t2" ]
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("replaced", basePack, replacePack);
        var hero = composed.Ruleset.GetCombatantArchetype("hero");

        Assert.Equal(130, hero.Stats["health"]);
        Assert.Equal(["t2"], hero.TechniqueIds);
        Assert.Empty(hero.Presets);
        Assert.Empty(hero.DisplayNames);
    }

    [Fact]
    public void Dangling_patch_targets_are_warnings_in_authoring_and_errors_in_strict_and_composition_validation()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "combatants": [
              {
                "id": "existing-hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 }
              }
            ]
          }
        }
        """);

        var danglingOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "dangling-overlay",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "affinities": [
              { "id": "missing-affinity", "mode": "patch", "addTags": [ "x" ] }
            ],
            "tokens": [
              { "id": "missing-token", "mode": "patch", "addTags": [ "x" ] }
            ],
            "traits": [
              { "id": "missing-trait", "mode": "patch", "addTags": [ "x" ] }
            ],
            "techniques": [
              { "id": "missing-technique", "mode": "patch", "power": 70 }
            ],
            "combatants": [
              { "id": "missing-hero", "mode": "patch", "stats": { "speed": 90 } },
              {
                "id": "existing-hero",
                "mode": "patch",
                "patchPresets": [
                  { "id": "missing-preset", "level": 60 }
                ]
              }
            ]
          }
        }
        """);

        var authoring = ContentPackValidator.ValidateAuthoring(danglingOverlay);
        Assert.True(authoring.IsValid);
        Assert.Contains(authoring.Issues, issue =>
            issue.Severity == ContentPackValidationSeverity.Warning &&
            issue.Code == "missing-patch-target" &&
            issue.Path == "ruleset.combatants.missing-hero");

        var singleStrict = ContentPackValidator.ValidateStrict(danglingOverlay);
        Assert.False(singleStrict.IsValid);
        Assert.Contains(singleStrict.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.combatants.missing-hero");

        var composition = ContentPackValidator.ValidateComposition(basePack, danglingOverlay);
        Assert.False(composition.IsValid);
        Assert.Contains(composition.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.affinities.missing-affinity");
        Assert.Contains(composition.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.tokens.missing-token");
        Assert.Contains(composition.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.traits.missing-trait");
        Assert.Contains(composition.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.techniques.missing-technique");
        Assert.Contains(composition.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.combatants.missing-hero");
        Assert.Contains(composition.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.combatants.existing-hero.patchPresets.missing-preset");

        var composed = ContentPackComposer.Compose("non-strict-composed", basePack, danglingOverlay);
        var postComposeStrict = ContentPackValidator.ValidateStrict(composed);
        Assert.False(postComposeStrict.IsValid);
        Assert.Contains(postComposeStrict.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.combatants.missing-hero");
        Assert.Contains(postComposeStrict.Errors, issue => issue.Code == "missing-patch-target" && issue.Path == "ruleset.combatants.existing-hero.patchPresets.missing-preset");

        Assert.Throws<ContentValidationException>(() => ContentPackComposer.ComposeStrict("strict-composed", basePack, danglingOverlay));
    }

    [Fact]
    public void Patch_ordered_before_its_base_pack_without_dependency_is_rejected_as_dangling()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "z-base",
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 }
              }
            ]
          }
        }
        """);

        var earlyOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "a-overlay",
          "ruleset": {
            "combatants": [
              { "id": "hero", "mode": "patch", "stats": { "speed": 99 } }
            ]
          }
        }
        """);

        var composition = ContentPackValidator.ValidateComposition(basePack, earlyOverlay);
        Assert.False(composition.IsValid);
        Assert.Contains(composition.Errors, issue =>
            issue.Code == "missing-patch-target" &&
            issue.Path == "ruleset.combatants.hero" &&
            issue.Message.Contains("z-base", StringComparison.Ordinal));

        var composed = ContentPackComposer.Compose("wrong-order", basePack, earlyOverlay);
        var strictAfterCompose = ContentPackValidator.ValidateStrict(composed);
        Assert.False(strictAfterCompose.IsValid);
        Assert.Contains(strictAfterCompose.Errors, issue =>
            issue.Code == "missing-patch-target" &&
            issue.Path == "ruleset.combatants.hero");
    }

    [Fact]
    public void Malformed_patches_are_errors_in_both_authoring_and_strict_validation()
    {
        var malformedPack = ContentPackLoader.LoadJson("""
        {
          "id": "malformed-overlay",
          "ruleset": {
            "affinities": [
              { "id": "spark", "mode": "patch" }
            ],
            "tokens": [
              { "id": "storm", "mode": "patch", "scope": "field", "clearOnSwitchOut": true }
            ],
            "techniques": [
              {
                "id": "arc-strike",
                "mode": "patch",
                "tags": [ "a" ],
                "addTags": [ "b" ]
              }
            ],
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "addTechniqueIds": [ "t1" ],
                "removeTechniqueIds": [ "T1" ]
              }
            ]
          }
        }
        """);

        var authoring = ContentPackValidator.ValidateAuthoring(malformedPack);
        Assert.False(authoring.IsValid);
        Assert.Contains(authoring.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.affinities.spark");
        Assert.Contains(authoring.Errors, issue => issue.Code == "invalid-token-switch-cleanup" && issue.Path == "ruleset.tokens.storm.clearOnSwitchOut");
        Assert.Contains(authoring.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.techniques.arc-strike.tags");
        Assert.Contains(authoring.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.combatants.hero.techniqueIds");

        var strict = ContentPackValidator.ValidateStrict(malformedPack);
        Assert.False(strict.IsValid);
        Assert.Contains(strict.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.affinities.spark");
        Assert.Contains(strict.Errors, issue => issue.Code == "invalid-token-switch-cleanup" && issue.Path == "ruleset.tokens.storm.clearOnSwitchOut");
        Assert.Contains(strict.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.techniques.arc-strike.tags");
        Assert.Contains(strict.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.combatants.hero.techniqueIds");
    }

    [Theory]
    [InlineData("""{ "id": "bad", "ruleset": { "combatants": [ { "id": "hero", "mode": "merge", "stats": { "speed": 10 } } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "combatants": [ { "id": "hero", "mode": true, "stats": { "speed": 10 } } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "combatants": [ { "id": "hero", "mode": "patch", "unknownField": 123 } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "combatants": [ { "id": "hero", "mode": "patch", "AddTechniqueIds": [ "t1" ] } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "combatants": [ { "id": "hero", "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 }, "addTechniqueIds": [ "t1" ] } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "techniques": [ { "id": "t1", "aiHints": { "addRoles": [ "setup" ] } } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "techniques": [ { "id": "t1", "mode": "patch", "power": "high" } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "combatants": [ { "id": "hero", "mode": "patch", "stats": null } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "combatants": [ { "id": "hero", "mode": "patch", "stats": { "speed": 10.5 } } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "affinities": [ { "id": "spark", "mode": "patch", "displayNames": { "en": "A", "EN": "B" } } ] } }""")]
    [InlineData("""{ "id": "bad", "ruleset": { "combatants": [ { "id": "hero", "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 } }, { "id": "hero", "mode": "patch", "stats": { "speed": 90 } } ] } }""")]
    public void Json_loader_rejects_structurally_invalid_patch_declarations(string invalidJson)
    {
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(invalidJson));
    }

    [Fact]
    public void Staged_composition_preserves_pending_patches_and_applies_them_when_base_is_composed()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base-core",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var overlayA = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-a",
          "ruleset": {
            "combatants": [
              { "id": "hero", "mode": "patch", "addTechniqueIds": [ "t2" ] }
            ]
          }
        }
        """);

        var overlayB = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-b",
          "ruleset": {
            "combatants": [
              { "id": "hero", "mode": "patch", "addTechniqueIds": [ "t3" ], "stats": { "speed": 80 } }
            ]
          }
        }
        """);

        var overlayBundle = ContentPackComposer.Compose("overlay-bundle", overlayB, overlayA);
        Assert.Equal(2, overlayBundle.Patches.Combatants.Count);

        var finalPack = ContentPackComposer.ComposeStrict("final-pack", basePack, overlayBundle);
        Assert.True(finalPack.Patches.IsEmpty);

        var hero = finalPack.Ruleset.GetCombatantArchetype("hero");
        Assert.Equal(["t1", "t2", "t3"], hero.TechniqueIds);
        Assert.Equal(80, hero.Stats["speed"]);
    }

    [Fact]
    public void Chained_replace_and_patch_layers_follow_topological_dependency_order()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "layer-1-base",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 30 },
              { "id": "t2", "categoryId": "default", "power": 40 },
              { "id": "t3", "categoryId": "default", "power": 50 },
              { "id": "t4", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var patchBeforeReplace = ContentPackLoader.LoadJson("""
        {
          "id": "layer-2-patch",
          "dependencies": [ { "id": "layer-1-base" } ],
          "ruleset": {
            "combatants": [
              { "id": "hero", "mode": "patch", "addTechniqueIds": [ "t2" ] }
            ]
          }
        }
        """);

        var replaceLayer = ContentPackLoader.LoadJson("""
        {
          "id": "layer-3-replace",
          "dependencies": [ { "id": "layer-2-patch" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 120, "attack": 65, "defense": 55, "speed": 75 },
                "techniqueIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var patchAfterReplace = ContentPackLoader.LoadJson("""
        {
          "id": "layer-4-patch",
          "dependencies": [ { "id": "layer-3-replace" } ],
          "ruleset": {
            "combatants": [
              { "id": "hero", "mode": "patch", "addTechniqueIds": [ "t4" ] }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict(
            "chained",
            patchAfterReplace,
            replaceLayer,
            patchBeforeReplace,
            basePack);

        var hero = composed.Ruleset.GetCombatantArchetype("hero");
        Assert.Equal(120, hero.Stats["health"]);
        Assert.Equal(["t3", "t4"], hero.TechniqueIds);
    }

    [Fact]
    public void Chained_preset_addition_removal_and_patching_are_tracked_across_layers()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ],
                "presets": [
                  { "id": "legacy", "techniqueIds": [ "t1" ] }
                ]
              }
            ]
          }
        }
        """);

        var addPresetOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-1",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "removePresetIds": [ "legacy" ],
                "addPresets": [
                  { "id": "modern", "techniqueIds": [ "t1" ], "level": 50 }
                ]
              }
            ]
          }
        }
        """);

        var patchAddedPresetOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-2",
          "dependencies": [ { "id": "overlay-1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "patchPresets": [
                  { "id": "modern", "addTechniqueIds": [ "t2" ], "level": 55 }
                ]
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("preset-chain", patchAddedPresetOverlay, addPresetOverlay, basePack);
        var preset = Assert.Single(composed.Ruleset.GetCombatantArchetype("hero").Presets);
        Assert.Equal("modern", preset.Id);
        Assert.Equal(["t1", "t2"], preset.TechniqueIds);
        Assert.Equal(55, preset.Level);

        var danglingAfterDeleteOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-bad",
          "dependencies": [ { "id": "overlay-1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "patchPresets": [
                  { "id": "legacy", "level": 60 }
                ]
              }
            ]
          }
        }
        """);

        var validation = ContentPackValidator.ValidateComposition(basePack, addPresetOverlay, danglingAfterDeleteOverlay);
        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, issue =>
            issue.Code == "missing-patch-target" &&
            issue.Path == "ruleset.combatants.hero.patchPresets.legacy");
    }

    [Fact]
    public void Explicit_empty_list_replacement_clears_effects_tags_and_presets()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "tokens": [
              { "id": "charged", "scope": "combatant" }
            ],
            "techniques": [
              {
                "id": "arc-strike",
                "categoryId": "default",
                "power": 50,
                "tags": [ "ranged", "energy" ],
                "effects": [
                  { "phase": "afterHit", "kind": "applyToken", "target": "user", "tokenId": "charged" }
                ]
              }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "arc-strike" ],
                "presets": [
                  { "id": "default", "techniqueIds": [ "arc-strike" ] }
                ]
              }
            ]
          }
        }
        """);

        var clearOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "clear-overlay",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "techniques": [
              {
                "id": "arc-strike",
                "mode": "patch",
                "tags": [],
                "effects": []
              }
            ],
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "presets": []
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("cleared", basePack, clearOverlay);
        var technique = composed.Ruleset.GetTechnique("arc-strike");
        Assert.Empty(technique.Tags);
        Assert.Empty(technique.Effects);
        Assert.Empty(composed.Ruleset.GetCombatantArchetype("hero").Presets);
    }

    [Fact]
    public void Post_compose_strict_validation_catches_invalid_references_and_token_cleanup_introduced_by_patches()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "tokens": [
              { "id": "field-storm", "scope": "field" }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 }
              }
            ]
          }
        }
        """);

        var badOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "bad-overlay",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "tokens": [
              { "id": "field-storm", "mode": "patch", "clearOnSwitchOut": true }
            ],
            "combatants": [
              { "id": "hero", "mode": "patch", "addTechniqueIds": [ "ghost-technique" ] }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.Compose("bad-composed", basePack, badOverlay);
        var strict = ContentPackValidator.ValidateStrict(composed);

        Assert.False(strict.IsValid);
        Assert.Contains(strict.Errors, issue =>
            issue.Code == "invalid-token-switch-cleanup" &&
            issue.Path == "ruleset.tokens.field-storm.clearOnSwitchOut");
        Assert.Contains(strict.Errors, issue =>
            issue.Code == "missing-technique" &&
            issue.Path == "ruleset.combatants.hero.techniqueIds[0]");

        Assert.Throws<ContentValidationException>(() => ContentPackComposer.ComposeStrict("bad-strict", basePack, badOverlay));
    }

    [Fact]
    public void Authoring_and_strict_validation_catch_programmatic_malformed_patches_and_patch_effect_or_ai_hint_issues()
    {
        var pack = new ContentPackDefinition(
            "programmatic-bad",
            new RulesetDefinition("programmatic-bad"),
            new PresentationDefinition([], [], []),
            "hash-prog-bad")
        {
            Patches = new RulesetPatchSet
            {
                Techniques =
                [
                    new TechniquePatchDefinition("arc-strike")
                    {
                        Power = 70,
                        AiHints = new AiHintPatchDefinition(),
                        Effects = new EffectListPatch
                        {
                            Add =
                            [
                                EffectAtom.BlockTokenApplication(EffectPhase.BeforeAction, ActorSelector.User, "status")
                                    .WithChance(FormulaExpression.Constant(50m)),
                            ],
                        },
                    },
                    new TechniquePatchDefinition("hint-warn")
                    {
                        AiHints = new AiHintPatchDefinition
                        {
                            Roles = new StringListPatch { Add = ["unknown-role"] },
                            Weights = new MapPatch<decimal>
                            {
                                Set = new Dictionary<string, decimal> { ["unknownWeight"] = 2m },
                            },
                        },
                    },
                ],
                Combatants =
                [
                    new CombatantArchetypePatchDefinition("hero")
                    {
                        TraitsBySlot = new MapPatch<string>
                        {
                            Set = new Dictionary<string, string> { ["passive"] = "   ", ["equipment"] = "lens" },
                            Delete = ["EQUIPMENT"],
                        },
                        AddPresets = [new CombatantPresetDefinition("p1", "P1", [])],
                        DeletePresetIds = ["P1"],
                    },
                ],
            },
        };

        var authoring = ContentPackValidator.ValidateAuthoring(pack);
        Assert.False(authoring.IsValid);
        Assert.Contains(authoring.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.techniques.arc-strike.aiHints");
        Assert.Contains(authoring.Errors, issue => issue.Code == "unsupported-blocker-chance" && issue.Path == "ruleset.techniques.arc-strike.effects[0].chancePercent");
        Assert.Contains(authoring.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.combatants.hero.traitsBySlot.passive");
        Assert.Contains(authoring.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.combatants.hero.traitsBySlot");
        Assert.Contains(authoring.Errors, issue => issue.Code == "malformed-patch" && issue.Path == "ruleset.combatants.hero.presets");
        Assert.Contains(authoring.Issues, issue =>
            issue.Severity == ContentPackValidationSeverity.Warning &&
            issue.Code == "unknown-ai-hint-role" &&
            issue.Path == "ruleset.techniques.hint-warn.aiHints.roles[0]");
        Assert.Contains(authoring.Issues, issue =>
            issue.Severity == ContentPackValidationSeverity.Warning &&
            issue.Code == "unknown-ai-hint-weight" &&
            issue.Path == "ruleset.techniques.hint-warn.aiHints.weights.unknownWeight");
    }

    [Fact]
    public void Patched_combatants_and_techniques_execute_cleanly_in_battle_engine()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "battle-base",
          "ruleset": {
            "techniques": [
              { "id": "strike", "categoryId": "default", "power": 20 }
            ],
            "combatants": [
              {
                "id": "alpha",
                "stats": { "health": 100, "attack": 20, "defense": 10, "speed": 10 },
                "techniqueIds": [ "strike" ]
              },
              {
                "id": "beta",
                "stats": { "health": 100, "attack": 20, "defense": 10, "speed": 15 },
                "techniqueIds": [ "strike" ]
              }
            ]
          }
        }
        """);

        var balanceOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "battle-balance",
          "dependencies": [ { "id": "battle-base" } ],
          "ruleset": {
            "techniques": [
              { "id": "strike", "mode": "patch", "power": 35 }
            ],
            "combatants": [
              { "id": "alpha", "mode": "patch", "stats": { "speed": 30 } }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("battle-composed", basePack, balanceOverlay);
        var ruleset = composed.Ruleset;
        var state = BattleState.Create(
            [
                ruleset.CreateCombatant("a1", "left", "alpha"),
                ruleset.CreateCombatant("b1", "right", "beta"),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(ruleset, new SequenceRandomSource([0, 0, 0, 0]));
        var result = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("a1", "strike", "b1"),
            TurnChoice.UseTechnique("b1", "strike", "a1"));

        // Patched speed makes alpha act first, and patched power (35 + 20 - 10 = 45) applies.
        var firstUsed = result.Messages.First(e => e.Kind == BattleEventKind.TechniqueUsed);
        Assert.Equal("a1", firstUsed.SubjectId);
        Assert.Equal(55, result.State.GetCombatant("b1").CurrentHealth);
    }

    [Fact]
    public void Combatant_patch_keeps_implicit_technique_pool_and_base_stats_in_sync_until_explicitly_overridden()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base-implicit",
          "ruleset": {
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50
            },
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 55 }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ],
                "presets": [
                  { "id": "std", "techniqueIds": [ "t1" ], "level": 50 }
                ]
              }
            ]
          }
        }
        """);

        var overlayPack = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-implicit",
          "dependencies": [ { "id": "base-implicit" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "addTechniqueIds": [ "t2" ],
                "stats": { "speed": 80 }
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("implicit-sync", basePack, overlayPack);
        var hero = composed.Ruleset.GetCombatantArchetype("hero");

        Assert.Equal(["t1", "t2"], hero.TechniqueIds);
        Assert.Equal(["t1", "t2"], hero.TechniquePoolIds);
        Assert.Equal(80, hero.Stats["speed"]);
        Assert.Equal(80, hero.BaseStats["speed"]);

        // Runtime selection from the implicit pool succeeds for newly added techniques.
        var created = composed.Ruleset.CreateCombatant("h1", "left", "hero", ["t2"]);
        Assert.Equal(["t2"], created.TechniqueIds);
        Assert.Equal(["t1", "t2"], created.TechniquePoolIds);

        // Stat derivation reads the updated implicit BaseStats (floor((2 * 80) * 50 / 100) + 5 = 85).
        var derived = composed.Ruleset.CreateCombatant("h2", "left", "hero", "std");
        Assert.Equal(85, derived.Stats["speed"]);
    }

    [Fact]
    public void Single_patch_and_independent_overlays_on_implicit_pool_and_base_stats_compose_identically_in_either_id_order()
    {
        const string baseJson = """
        {
          "id": "base-implicit",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """;

        var basePack = ContentPackLoader.LoadJson(baseJson);

        // Failure A: single patch touches both techniqueIds/techniquePoolIds and stats/baseStats on an implicit base.
        var combinedOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "combined-overlay",
          "dependencies": [ { "id": "base-implicit" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "addTechniqueIds": [ "t2" ],
                "addTechniquePoolIds": [ "t3" ],
                "stats": { "speed": 80 },
                "baseStats": { "attack": 70 }
              }
            ]
          }
        }
        """);

        var singleComposed = ContentPackComposer.ComposeStrict("single-combined", basePack, combinedOverlay);
        var singleHero = singleComposed.Ruleset.GetCombatantArchetype("hero");
        Assert.Equal(["t1", "t2"], singleHero.TechniqueIds);
        Assert.Equal(["t1", "t2", "t3"], singleHero.TechniquePoolIds);
        Assert.Equal(80, singleHero.Stats["speed"]);
        Assert.Equal(50, singleHero.Stats["attack"]);
        Assert.Equal(80, singleHero.BaseStats["speed"]);
        Assert.Equal(70, singleHero.BaseStats["attack"]);
        Assert.Equal(["t2"], singleComposed.Ruleset.CreateCombatant("h1", "left", "hero", ["t2"]).TechniqueIds);
        Assert.Equal(["t3"], singleComposed.Ruleset.CreateCombatant("h2", "left", "hero", ["t3"]).TechniqueIds);

        // Failure B: two independent overlays in both ID orderings (pool/baseStats before loadout/stats, and vice versa).
        var poolFirst = ContentPackLoader.LoadJson("""
        {
          "id": "a-pool-and-base",
          "dependencies": [ { "id": "base-implicit" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "addTechniquePoolIds": [ "t3" ],
                "baseStats": { "attack": 70 }
              }
            ]
          }
        }
        """);

        var loadoutSecond = ContentPackLoader.LoadJson("""
        {
          "id": "z-loadout-and-stats",
          "dependencies": [ { "id": "base-implicit" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "addTechniqueIds": [ "t2" ],
                "stats": { "speed": 80 }
              }
            ]
          }
        }
        """);

        var loadoutFirst = ContentPackLoader.LoadJson("""
        {
          "id": "a-loadout-and-stats",
          "dependencies": [ { "id": "base-implicit" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "addTechniqueIds": [ "t2" ],
                "stats": { "speed": 80 }
              }
            ]
          }
        }
        """);

        var poolSecond = ContentPackLoader.LoadJson("""
        {
          "id": "z-pool-and-base",
          "dependencies": [ { "id": "base-implicit" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "addTechniquePoolIds": [ "t3" ],
                "baseStats": { "attack": 70 }
              }
            ]
          }
        }
        """);

        var poolFirstComposed = ContentPackComposer.ComposeStrict("order-pool-first", basePack, poolFirst, loadoutSecond);
        var loadoutFirstComposed = ContentPackComposer.ComposeStrict("order-loadout-first", basePack, loadoutFirst, poolSecond);

        foreach (var composed in new[] { poolFirstComposed, loadoutFirstComposed })
        {
            var hero = composed.Ruleset.GetCombatantArchetype("hero");
            Assert.Equal(["t1", "t2"], hero.TechniqueIds);
            Assert.Equal(["t1", "t2", "t3"], hero.TechniquePoolIds);
            Assert.Equal(80, hero.Stats["speed"]);
            Assert.Equal(50, hero.Stats["attack"]);
            Assert.Equal(80, hero.BaseStats["speed"]);
            Assert.Equal(70, hero.BaseStats["attack"]);
            Assert.Equal(["t2"], composed.Ruleset.CreateCombatant("h-t2", "left", "hero", ["t2"]).TechniqueIds);
            Assert.Equal(["t3"], composed.Ruleset.CreateCombatant("h-t3", "left", "hero", ["t3"]).TechniqueIds);
        }
    }

    [Fact]
    public void Staged_composition_carries_forward_external_dependencies_so_bundle_sorts_after_later_base_id()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "zz-base",
          "version": "2.0.0",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 55 },
              { "id": "t3", "categoryId": "default", "power": 65 }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var overlayA = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-a",
          "dependencies": [ { "id": "zz-base", "minVersion": "1.0.0", "optional": true } ],
          "ruleset": {
            "combatants": [
              { "id": "hero", "mode": "patch", "addTechniqueIds": [ "t2" ] }
            ]
          }
        }
        """);

        var overlayB = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-b",
          "dependencies": [ { "id": "zz-base", "minVersion": "1.5.0" } ],
          "ruleset": {
            "combatants": [
              { "id": "hero", "mode": "patch", "addTechniqueIds": [ "t3" ] }
            ]
          }
        }
        """);

        // Bundle id ("addons") sorts lexicographically BEFORE "zz-base".
        var bundle = ContentPackComposer.Compose("addons", overlayB, overlayA);
        var carriedDep = Assert.Single(bundle.Dependencies);
        Assert.Equal("zz-base", carriedDep.Id);
        Assert.Equal("1.5.0", carriedDep.MinVersion);
        Assert.False(carriedDep.Optional);

        var finalPack = ContentPackComposer.ComposeStrict("final-staged", basePack, bundle);
        Assert.Empty(finalPack.Dependencies);
        Assert.True(finalPack.Patches.IsEmpty);
        Assert.Equal(["t1", "t2", "t3"], finalPack.Ruleset.GetCombatantArchetype("hero").TechniqueIds);
    }

    [Fact]
    public void Pack_that_both_patches_and_defines_same_entity_is_rejected_and_not_silently_clobbered()
    {
        var baseWithPreset = ContentPackLoader.LoadJson("""
        {
          "id": "base-with-preset",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 }
            ],
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ],
                "presets": [
                  { "id": "p", "techniqueIds": [ "t1" ], "level": 50 }
                ]
              }
            ]
          }
        }
        """);

        var packA = ContentPackLoader.LoadJson("""
        {
          "id": "pack-a",
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "stats": { "health": 120, "attack": 60, "defense": 50, "speed": 70 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var packB = ContentPackLoader.LoadJson("""
        {
          "id": "pack-b",
          "dependencies": [ { "id": "pack-a" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "patchPresets": [
                  { "id": "p", "level": 60 }
                ]
              }
            ]
          }
        }
        """);

        // Bundle C defines hero (without preset p) and retains residual patchPresets[p].
        var bundleC = ContentPackComposer.Compose("z-bundle", packA, packB);

        var composition = ContentPackValidator.ValidateComposition(baseWithPreset, bundleC);
        Assert.False(composition.IsValid);
        Assert.Contains(composition.Errors, issue =>
            issue.Code == "malformed-patch" &&
            issue.Path == "ruleset.combatants.hero");

        Assert.Throws<ContentValidationException>(() => ContentPackComposer.ComposeStrict("final", baseWithPreset, bundleC));

        // Even non-strict Compose + ValidateStrict(final) catches the residual unapplied preset patch.
        var nonStrictFinal = ContentPackComposer.Compose("final-non-strict", baseWithPreset, bundleC);
        var postStrict = ContentPackValidator.ValidateStrict(nonStrictFinal);
        Assert.False(postStrict.IsValid);
        Assert.Contains(postStrict.Errors, issue =>
            issue.Code == "missing-patch-target" &&
            issue.Path == "ruleset.combatants.hero.patchPresets.p");
    }

    [Fact]
    public void Staged_composition_matches_flat_composition_for_implicit_base_stats_and_technique_pool()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50
            },
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "c",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ],
                "presets": [
                  { "id": "std", "techniqueIds": [ "t1" ], "level": 50 }
                ]
              }
            ]
          }
        }
        """);

        var o1 = ContentPackLoader.LoadJson("""
        {
          "id": "o1",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "baseStats": { "attack": 40 },
                "addTechniquePoolIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var o2 = ContentPackLoader.LoadJson("""
        {
          "id": "o2",
          "dependencies": [ { "id": "o1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "stats": { "health": 200 },
                "addTechniqueIds": [ "t2" ]
              }
            ]
          }
        }
        """);

        var flat = ContentPackComposer.ComposeStrict("final", basePack, o1, o2);
        var stage1 = ContentPackComposer.ComposeStrict("o1", basePack, o1);
        var staged = ContentPackComposer.ComposeStrict("final", stage1, o2);
        var bundledOverlays = ContentPackComposer.Compose("o1-o2-bundle", o1, o2);
        var stagedFromBundle = ContentPackComposer.ComposeStrict("final", basePack, bundledOverlays);

        // Intermediate pack remains immediately usable with materialized baseStats / techniquePoolIds.
        var midCombatant = stage1.Ruleset.GetCombatantArchetype("c");
        Assert.Equal(100, midCombatant.BaseStats["health"]);
        Assert.Equal(40, midCombatant.BaseStats["attack"]);
        Assert.Equal(["t1", "t3"], midCombatant.TechniquePoolIds);

        var flatCombatant = flat.Ruleset.GetCombatantArchetype("c");
        foreach (var composed in new[] { staged, stagedFromBundle })
        {
            var combatant = composed.Ruleset.GetCombatantArchetype("c");
            Assert.Equal(flatCombatant.Stats["health"], combatant.Stats["health"]);
            Assert.Equal(flatCombatant.Stats["attack"], combatant.Stats["attack"]);
            Assert.Equal(200, combatant.BaseStats["health"]);
            Assert.Equal(40, combatant.BaseStats["attack"]);
            Assert.Equal(flatCombatant.BaseStats["health"], combatant.BaseStats["health"]);
            Assert.Equal(flatCombatant.BaseStats["attack"], combatant.BaseStats["attack"]);
            Assert.Equal(["t1", "t2"], combatant.TechniqueIds);
            Assert.Equal(["t1", "t2", "t3"], combatant.TechniquePoolIds);
            Assert.Equal(flatCombatant.TechniquePoolIds, combatant.TechniquePoolIds);

            // Runtime pool validation and stat derivation reflect the synced BaseStats / TechniquePoolIds.
            Assert.Equal(["t2"], composed.Ruleset.CreateCombatant("c1", "left", "c", ["t2"]).TechniqueIds);
            Assert.Equal(["t3"], composed.Ruleset.CreateCombatant("c2", "left", "c", ["t3"]).TechniqueIds);
            var derived = composed.Ruleset.CreateCombatant("c3", "left", "c", "std");
            var flatDerived = flat.Ruleset.CreateCombatant("c3", "left", "c", "std");
            Assert.Equal(flatDerived.Stats["health"], derived.Stats["health"]);
            Assert.Equal(flatDerived.Stats["attack"], derived.Stats["attack"]);
        }
    }

    [Fact]
    public void Multi_stage_composition_preserves_deferred_deltas_across_neutral_stages_without_mutating_intermediates()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 },
              { "id": "t4", "categoryId": "default", "power": 70 },
              { "id": "t5", "categoryId": "default", "power": 80 }
            ],
            "combatants": [
              {
                "id": "c",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var o1 = ContentPackLoader.LoadJson("""
        {
          "id": "o1",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "baseStats": { "attack": 40 },
                "addTechniquePoolIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var o2Neutral = ContentPackLoader.LoadJson("""
        {
          "id": "o2",
          "dependencies": [ { "id": "o1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "displayName": "Renamed C"
              }
            ]
          }
        }
        """);

        var o3 = ContentPackLoader.LoadJson("""
        {
          "id": "o3",
          "dependencies": [ { "id": "o2" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "stats": { "health": 200 },
                "baseStats": { "speed": 90 },
                "addTechniqueIds": [ "t2" ],
                "removeTechniquePoolIds": [ "t1" ],
                "addTechniquePoolIds": [ "t4" ]
              }
            ]
          }
        }
        """);

        var o4 = ContentPackLoader.LoadJson("""
        {
          "id": "o4",
          "dependencies": [ { "id": "o3" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "stats": { "defense": 75 },
                "addTechniqueIds": [ "t5" ]
              }
            ]
          }
        }
        """);

        var altBranchOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "alt",
          "dependencies": [ { "id": "o1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "stats": { "health": 150 },
                "addTechniqueIds": [ "t5" ]
              }
            ]
          }
        }
        """);

        var flat = ContentPackComposer.ComposeStrict("flat", basePack, o1, o2Neutral, o3, o4);
        var s1 = ContentPackComposer.ComposeStrict("o1", basePack, o1);
        var s2 = ContentPackComposer.ComposeStrict("o2", s1, o2Neutral);
        var s3 = ContentPackComposer.ComposeStrict("o3", s2, o3);
        var s4 = ContentPackComposer.ComposeStrict("s4", s3, o4);

        // Reusing s1 in another independent branch must not see o3's deferred deltas.
        var altBranch = ContentPackComposer.ComposeStrict("alt-branch", s1, altBranchOverlay);

        var flatHero = flat.Ruleset.GetCombatantArchetype("c");
        var stagedHero = s4.Ruleset.GetCombatantArchetype("c");
        Assert.Equal("Renamed C", stagedHero.DisplayName);
        Assert.Equal(200, stagedHero.BaseStats["health"]);
        Assert.Equal(40, stagedHero.BaseStats["attack"]);
        Assert.Equal(75, stagedHero.BaseStats["defense"]);
        Assert.Equal(90, stagedHero.BaseStats["speed"]);
        Assert.Equal(flatHero.BaseStats["health"], stagedHero.BaseStats["health"]);
        Assert.Equal(flatHero.BaseStats["attack"], stagedHero.BaseStats["attack"]);
        Assert.Equal(flatHero.BaseStats["defense"], stagedHero.BaseStats["defense"]);
        Assert.Equal(flatHero.BaseStats["speed"], stagedHero.BaseStats["speed"]);
        Assert.Equal(["t1", "t2", "t5"], stagedHero.TechniqueIds);
        Assert.Equal(["t2", "t5", "t3", "t4"], stagedHero.TechniquePoolIds);
        Assert.Equal(flatHero.TechniquePoolIds, stagedHero.TechniquePoolIds);

        var altHero = altBranch.Ruleset.GetCombatantArchetype("c");
        Assert.Equal(150, altHero.BaseStats["health"]);
        Assert.Equal(40, altHero.BaseStats["attack"]);
        Assert.Equal(60, altHero.BaseStats["speed"]);
        Assert.Equal(["t1", "t5", "t3"], altHero.TechniquePoolIds);
    }

    [Fact]
    public void Staged_explicit_technique_pool_replacement_decouples_pool_while_keeping_implicit_base_stats_in_sync()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "c",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var o1 = ContentPackLoader.LoadJson("""
        {
          "id": "o1",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "baseStats": { "attack": 40 },
                "addTechniquePoolIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var o2ReplacePool = ContentPackLoader.LoadJson("""
        {
          "id": "o2",
          "dependencies": [ { "id": "o1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "techniquePoolIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var o3 = ContentPackLoader.LoadJson("""
        {
          "id": "o3",
          "dependencies": [ { "id": "o2" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "stats": { "health": 200 },
                "addTechniqueIds": [ "t2" ]
              }
            ]
          }
        }
        """);

        var flat = ContentPackComposer.ComposeStrict("flat", basePack, o1, o2ReplacePool, o3);
        var s1 = ContentPackComposer.ComposeStrict("o1", basePack, o1);
        var s2 = ContentPackComposer.ComposeStrict("o2", s1, o2ReplacePool);
        var staged = ContentPackComposer.ComposeStrict("staged", s2, o3);

        var flatHero = flat.Ruleset.GetCombatantArchetype("c");
        var stagedHero = staged.Ruleset.GetCombatantArchetype("c");

        Assert.Equal(["t1", "t2"], stagedHero.TechniqueIds);
        Assert.Equal(["t3"], stagedHero.TechniquePoolIds);
        Assert.Equal(flatHero.TechniquePoolIds, stagedHero.TechniquePoolIds);
        Assert.Equal(200, stagedHero.BaseStats["health"]);
        Assert.Equal(40, stagedHero.BaseStats["attack"]);
        Assert.Equal(flatHero.BaseStats["health"], stagedHero.BaseStats["health"]);
        Assert.Equal(flatHero.BaseStats["attack"], stagedHero.BaseStats["attack"]);
    }

    [Fact]
    public void Staged_full_combatant_replacement_resets_carried_implicit_deferred_patches()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "c",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var o1 = ContentPackLoader.LoadJson("""
        {
          "id": "o1",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "baseStats": { "attack": 40 },
                "addTechniquePoolIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var o2ReplaceCombatant = ContentPackLoader.LoadJson("""
        {
          "id": "o2",
          "dependencies": [ { "id": "o1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "replace",
                "stats": { "health": 120, "attack": 80, "defense": 70, "speed": 90 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var o3 = ContentPackLoader.LoadJson("""
        {
          "id": "o3",
          "dependencies": [ { "id": "o2" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "stats": { "health": 250 },
                "addTechniqueIds": [ "t2" ]
              }
            ]
          }
        }
        """);

        var flat = ContentPackComposer.ComposeStrict("flat", basePack, o1, o2ReplaceCombatant, o3);
        var s1 = ContentPackComposer.ComposeStrict("o1", basePack, o1);
        var s2 = ContentPackComposer.ComposeStrict("o2", s1, o2ReplaceCombatant);
        var staged = ContentPackComposer.ComposeStrict("staged", s2, o3);

        var flatHero = flat.Ruleset.GetCombatantArchetype("c");
        var stagedHero = staged.Ruleset.GetCombatantArchetype("c");

        Assert.Equal(250, stagedHero.BaseStats["health"]);
        Assert.Equal(80, stagedHero.BaseStats["attack"]);
        Assert.Equal(["t1", "t2"], stagedHero.TechniquePoolIds);
        Assert.Equal(flatHero.BaseStats["health"], stagedHero.BaseStats["health"]);
        Assert.Equal(flatHero.BaseStats["attack"], stagedHero.BaseStats["attack"]);
        Assert.Equal(flatHero.TechniquePoolIds, stagedHero.TechniquePoolIds);
    }

    [Fact]
    public void Explicit_base_stats_and_technique_pool_reusing_same_reference_are_not_treated_as_implicit()
    {
        var sharedStats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["health"] = 100,
            ["attack"] = 50,
            ["defense"] = 40,
            ["speed"] = 60,
        };
        var sharedTechniques = new[] { "t1" };

        var explicitArchetype = new CombatantArchetypeDefinition(
            "c",
            "C",
            [],
            sharedStats,
            sharedTechniques,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))
        {
            BaseStats = sharedStats,
            TechniquePoolIds = sharedTechniques,
        };

        var implicitArchetype = new CombatantArchetypeDefinition(
            "c-implicit",
            "C Implicit",
            [],
            sharedStats,
            sharedTechniques,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        Assert.True(explicitArchetype.HasExplicitBaseStats);
        Assert.True(explicitArchetype.HasExplicitTechniquePoolIds);
        Assert.False(implicitArchetype.HasExplicitBaseStats);
        Assert.False(implicitArchetype.HasExplicitTechniquePoolIds);

        var basePack = new ContentPackDefinition(
            "base",
            new RulesetDefinition(
                "base",
                [],
                new AffinityChart(),
                techniques:
                [
                    new TechniqueDefinition("t1") { Power = 40 },
                    new TechniqueDefinition("t2") { Power = 50 },
                    new TechniqueDefinition("t3") { Power = 60 },
                ],
                combatantArchetypes: [explicitArchetype]),
            new PresentationDefinition([], [], []),
            "hash-base");

        var o1 = ContentPackLoader.LoadJson("""
        {
          "id": "o1",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "baseStats": { "attack": 40 },
                "addTechniquePoolIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var o2 = ContentPackLoader.LoadJson("""
        {
          "id": "o2",
          "dependencies": [ { "id": "o1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "stats": { "health": 200 },
                "addTechniqueIds": [ "t2" ]
              }
            ]
          }
        }
        """);

        var flat = ContentPackComposer.ComposeStrict("flat", basePack, o1, o2);
        var s1 = ContentPackComposer.ComposeStrict("o1", basePack, o1);
        var staged = ContentPackComposer.ComposeStrict("staged", s1, o2);

        foreach (var composed in new[] { flat, staged })
        {
            var hero = composed.Ruleset.GetCombatantArchetype("c");
            Assert.Equal(200, hero.Stats["health"]);
            Assert.Equal(100, hero.BaseStats["health"]);
            Assert.Equal(40, hero.BaseStats["attack"]);
            Assert.Equal(["t1", "t2"], hero.TechniqueIds);
            Assert.Equal(["t1", "t3"], hero.TechniquePoolIds);
        }
    }

    [Fact]
    public void Staged_composition_matches_flat_permutations_with_case_insensitive_combatant_ids()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "Hero",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var o1 = ContentPackLoader.LoadJson("""
        {
          "id": "a-pool-and-base",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "hero",
                "mode": "patch",
                "baseStats": { "attack": 40 },
                "addTechniquePoolIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var o2 = ContentPackLoader.LoadJson("""
        {
          "id": "z-loadout-and-stats",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "HERO",
                "mode": "patch",
                "stats": { "health": 200 },
                "addTechniqueIds": [ "t2" ]
              }
            ]
          }
        }
        """);

        ContentPackDefinition[][] permutations =
        [
            [basePack, o1, o2],
            [basePack, o2, o1],
            [o1, basePack, o2],
            [o1, o2, basePack],
            [o2, basePack, o1],
            [o2, o1, basePack],
        ];

        var baseline = ContentPackComposer.ComposeStrict("final", permutations[0]);
        var baselineHero = baseline.Ruleset.GetCombatantArchetype("Hero");

        foreach (var permutation in permutations.Skip(1))
        {
            var composed = ContentPackComposer.ComposeStrict("final", permutation);
            var hero = composed.Ruleset.GetCombatantArchetype("Hero");
            Assert.Equal(baseline.ContentHash, composed.ContentHash);
            Assert.Equal(baselineHero.BaseStats["health"], hero.BaseStats["health"]);
            Assert.Equal(baselineHero.BaseStats["attack"], hero.BaseStats["attack"]);
            Assert.Equal(baselineHero.TechniquePoolIds, hero.TechniquePoolIds);
        }

        // Stage o1 first, then o2; and stage o2 first, then o1.
        var stagedO1First = ContentPackComposer.ComposeStrict(
            "final",
            ContentPackComposer.ComposeStrict("base", basePack, o1),
            o2);
        var stagedO2First = ContentPackComposer.ComposeStrict(
            "final",
            ContentPackComposer.ComposeStrict("base", basePack, o2),
            o1);

        foreach (var staged in new[] { stagedO1First, stagedO2First })
        {
            var hero = staged.Ruleset.GetCombatantArchetype("Hero");
            Assert.Equal(200, hero.BaseStats["health"]);
            Assert.Equal(40, hero.BaseStats["attack"]);
            Assert.Equal(["t1", "t2", "t3"], hero.TechniquePoolIds);
        }
    }

    [Fact]
    public void Replacing_ruleset_on_composed_pack_clears_carried_implicit_combatant_state()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "t1", "categoryId": "default", "power": 40 },
              { "id": "t2", "categoryId": "default", "power": 50 },
              { "id": "t3", "categoryId": "default", "power": 60 }
            ],
            "combatants": [
              {
                "id": "c",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "t1" ]
              }
            ]
          }
        }
        """);

        var o1 = ContentPackLoader.LoadJson("""
        {
          "id": "o1",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "baseStats": { "attack": 40 },
                "addTechniquePoolIds": [ "t3" ]
              }
            ]
          }
        }
        """);

        var o2 = ContentPackLoader.LoadJson("""
        {
          "id": "o2",
          "dependencies": [ { "id": "o1" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "c",
                "mode": "patch",
                "stats": { "health": 200 },
                "addTechniqueIds": [ "t2" ]
              }
            ]
          }
        }
        """);

        var stage1 = ContentPackComposer.ComposeStrict("o1", basePack, o1);
        var originalCombatant = stage1.Ruleset.GetCombatantArchetype("c");

        // Cloning metadata without replacing Ruleset keeps deferred implicit state intact.
        var retagged = stage1 with { Version = "1.1.0" };
        var fromRetagged = ContentPackComposer.ComposeStrict("from-retagged", retagged, o2);
        var retaggedHero = fromRetagged.Ruleset.GetCombatantArchetype("c");
        Assert.Equal(200, retaggedHero.BaseStats["health"]);
        Assert.Equal(40, retaggedHero.BaseStats["attack"]);
        Assert.Equal(["t1", "t2", "t3"], retaggedHero.TechniquePoolIds);

        // Replacing Ruleset via record 'with' drops stale carried state so explicit edits survive.
        var explicitEdit = originalCombatant with
        {
            BaseStats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["health"] = 999,
                ["attack"] = 1,
                ["defense"] = 40,
                ["speed"] = 60,
            },
            TechniquePoolIds = ["t3"],
        };
        var editedRuleset = new RulesetDefinition(
            stage1.Ruleset.Id,
            stage1.Ruleset.Affinities,
            stage1.Ruleset.AffinityChart,
            stage1.Ruleset.StatSchema,
            stage1.Ruleset.DamageModel,
            stage1.Ruleset.StatDerivation,
            stage1.Ruleset.StatProfiles,
            stage1.Ruleset.TraitSlots,
            stage1.Ruleset.Tokens,
            stage1.Ruleset.Traits,
            stage1.Ruleset.Techniques,
            [explicitEdit],
            stage1.Ruleset.ResourceExhaustion,
            stage1.Ruleset.SwitchOutCleanup);
        var editedPack = stage1 with { Ruleset = editedRuleset };

        var composedAfterEdit = ContentPackComposer.ComposeStrict("after-edit", editedPack, o2);
        var editedHero = composedAfterEdit.Ruleset.GetCombatantArchetype("c");
        Assert.Equal(200, editedHero.Stats["health"]);
        Assert.Equal(999, editedHero.BaseStats["health"]);
        Assert.Equal(1, editedHero.BaseStats["attack"]);
        Assert.Equal(["t1", "t2"], editedHero.TechniqueIds);
        Assert.Equal(["t3"], editedHero.TechniquePoolIds);
    }
}
