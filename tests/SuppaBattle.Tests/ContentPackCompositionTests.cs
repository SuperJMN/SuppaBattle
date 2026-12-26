using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class ContentPackCompositionTests
{
    [Fact]
    public void Packs_with_declared_dependencies_compose_identically_in_every_permutation()
    {
        var rulesPack = ContentPackLoader.LoadJson("""
        {
          "id": "rules-core",
          "version": "1.0.0",
          "ruleset": {
            "id": "rules-core",
            "affinities": [
              { "id": "spark" },
              { "id": "stone" }
            ],
            "affinityChart": {
              "spark": { "stone": 0.5 }
            },
            "statSchema": {
              "health": "vitality",
              "action": "agility",
              "offenseByCategory": { "strike": "power" },
              "defenseByCategory": { "strike": "guard" }
            },
            "damageModel": {
              "kind": "levelScaled",
              "criticalMultiplier": 1.5,
              "sameAffinityMultiplier": 1.5,
              "defaultLevel": 50,
              "levelStatId": "level",
              "defaultCriticalStage": 0,
              "criticalStageChances": [5, 15, 50, 100],
              "criticalIgnoresUnfavorableStages": true,
              "randomDamageMin": 0.85,
              "randomDamageMax": 1.00
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50,
              "defaultIndividualValue": 15
            },
            "resourceExhaustion": {
              "fallbackTechniqueId": "last-stand"
            },
            "switchOutCleanup": {
              "resetStatStages": false,
              "clearMarkedTokens": true
            }
          },
          "presentation": {
            "assets": [
              { "id": "theme-base", "path": "audio/base.ogg", "kind": "music" }
            ],
            "battleThemeAssetId": "theme-base"
          }
        }
        """);

        var techniquesPack = ContentPackLoader.LoadJson("""
        {
          "id": "techniques-pack",
          "version": "1.0.0",
          "dependencies": [
            { "id": "rules-core", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "techniques": [
              { "id": "arc-strike", "affinityId": "spark", "categoryId": "strike", "power": 60 },
              { "id": "last-stand", "categoryId": "strike", "power": 25, "resourceCost": 0 }
            ]
          },
          "presentation": {
            "assets": [
              { "id": "theme-override", "path": "audio/override.ogg", "kind": "music" }
            ],
            "battleThemeAssetId": "theme-override"
          }
        }
        """);

        var rosterPack = ContentPackLoader.LoadJson("""
        {
          "id": "roster-pack",
          "version": "1.0.0",
          "dependencies": [
            { "id": "techniques-pack", "minVersion": "1.0.0" }
          ],
          "ruleset": {
            "techniques": [
              { "id": "arc-strike", "affinityId": "spark", "categoryId": "strike", "power": 75 }
            ],
            "combatants": [
              {
                "id": "volt-runner",
                "affinityIds": [ "spark" ],
                "stats": { "vitality": 100, "power": 60, "guard": 50, "agility": 80 },
                "techniqueIds": [ "arc-strike" ]
              }
            ]
          }
        }
        """);

        ContentPackDefinition[][] permutations =
        [
            [rulesPack, techniquesPack, rosterPack],
            [rulesPack, rosterPack, techniquesPack],
            [techniquesPack, rulesPack, rosterPack],
            [techniquesPack, rosterPack, rulesPack],
            [rosterPack, rulesPack, techniquesPack],
            [rosterPack, techniquesPack, rulesPack],
        ];

        var baseline = ContentPackComposer.ComposeStrict("composed-game", permutations[0]);

        Assert.Equal("vitality", baseline.Ruleset.StatSchema.Health);
        Assert.Equal("levelScaled", baseline.Ruleset.DamageModel.Kind);
        Assert.Equal(0, baseline.Ruleset.DamageModel.DefaultCriticalStage);
        Assert.Equal([5, 15, 50, 100], baseline.Ruleset.DamageModel.CriticalStageChances);
        Assert.True(baseline.Ruleset.DamageModel.CriticalIgnoresUnfavorableStages);
        Assert.Equal(0.85m, baseline.Ruleset.DamageModel.RandomDamageMin);
        Assert.Equal(1.00m, baseline.Ruleset.DamageModel.RandomDamageMax);
        Assert.Equal("level", baseline.Ruleset.StatDerivation!.LevelStatId);
        Assert.Equal("last-stand", baseline.Ruleset.ResourceExhaustion.FallbackTechniqueId);
        Assert.False(baseline.Ruleset.SwitchOutCleanup.ResetStatStages);
        Assert.True(baseline.Ruleset.SwitchOutCleanup.ClearMarkedTokens);
        Assert.Equal(75, baseline.Ruleset.GetTechnique("arc-strike").Power);
        Assert.Equal("theme-override", baseline.Presentation.BattleThemeAssetId);

        foreach (var permutation in permutations.Skip(1))
        {
            var composed = ContentPackComposer.ComposeStrict("composed-game", permutation);
            Assert.Equal(baseline.ContentHash, composed.ContentHash);
            Assert.Equal(baseline.Ruleset.StatSchema, composed.Ruleset.StatSchema);
            Assert.Equal(baseline.Ruleset.DamageModel, composed.Ruleset.DamageModel);
            Assert.Equal(baseline.Ruleset.StatDerivation, composed.Ruleset.StatDerivation);
            Assert.Equal(baseline.Ruleset.ResourceExhaustion, composed.Ruleset.ResourceExhaustion);
            Assert.Equal(baseline.Ruleset.SwitchOutCleanup, composed.Ruleset.SwitchOutCleanup);
            Assert.Equal(75, composed.Ruleset.GetTechnique("arc-strike").Power);
            Assert.Equal("theme-override", composed.Presentation.BattleThemeAssetId);
        }
    }

    [Fact]
    public void Present_optional_and_case_insensitive_dependencies_determine_order()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "Base-Core",
          "ruleset": {
            "techniques": [
              { "id": "pulse", "categoryId": "default", "power": 40 }
            ]
          }
        }
        """);

        var middlePack = ContentPackLoader.LoadJson("""
        {
          "id": "Mid-Layer",
          "dependencies": [
            { "id": "base-core" },
            { "id": "BASE-CORE" },
            { "id": "absent-optional", "optional": true }
          ],
          "ruleset": {
            "techniques": [
              { "id": "pulse", "categoryId": "default", "power": 55 }
            ]
          }
        }
        """);

        var topPack = ContentPackLoader.LoadJson("""
        {
          "id": "Top-Layer",
          "dependencies": [
            { "id": "mid-layer", "optional": true }
          ],
          "ruleset": {
            "techniques": [
              { "id": "pulse", "categoryId": "default", "power": 70 }
            ]
          }
        }
        """);

        var forward = ContentPackComposer.ComposeStrict("layered", basePack, middlePack, topPack);
        var reversed = ContentPackComposer.ComposeStrict("layered", topPack, middlePack, basePack);

        Assert.Equal(70, forward.Ruleset.GetTechnique("pulse").Power);
        Assert.Equal(70, reversed.Ruleset.GetTechnique("pulse").Power);
        Assert.Equal(forward.ContentHash, reversed.ContentHash);
    }

    [Fact]
    public void Fan_out_sibling_packs_compose_identically_across_every_permutation()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "pulse", "categoryId": "default", "power": 10 }
            ]
          }
        }
        """);

        var expansionX = ContentPackLoader.LoadJson("""
        {
          "id": "exp-x",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "techniques": [
              { "id": "pulse", "categoryId": "default", "power": 20 },
              { "id": "x-only", "categoryId": "default", "power": 45 }
            ]
          }
        }
        """);

        var expansionY = ContentPackLoader.LoadJson("""
        {
          "id": "exp-y",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "techniques": [
              { "id": "pulse", "categoryId": "default", "power": 30 },
              { "id": "y-only", "categoryId": "default", "power": 55 }
            ]
          }
        }
        """);

        ContentPackDefinition[][] permutations =
        [
            [basePack, expansionX, expansionY],
            [basePack, expansionY, expansionX],
            [expansionX, basePack, expansionY],
            [expansionX, expansionY, basePack],
            [expansionY, basePack, expansionX],
            [expansionY, expansionX, basePack],
        ];

        var baseline = ContentPackComposer.ComposeStrict("fanout-game", permutations[0]);

        Assert.Equal(30, baseline.Ruleset.GetTechnique("pulse").Power);
        Assert.Equal(45, baseline.Ruleset.GetTechnique("x-only").Power);
        Assert.Equal(55, baseline.Ruleset.GetTechnique("y-only").Power);

        foreach (var permutation in permutations.Skip(1))
        {
            var composed = ContentPackComposer.ComposeStrict("fanout-game", permutation);
            Assert.Equal(baseline.ContentHash, composed.ContentHash);
            Assert.Equal(30, composed.Ruleset.GetTechnique("pulse").Power);
            Assert.Equal(45, composed.Ruleset.GetTechnique("x-only").Power);
            Assert.Equal(55, composed.Ruleset.GetTechnique("y-only").Power);
        }
    }

    [Fact]
    public void Independent_packs_tie_break_canonically_by_pack_id_and_duplicate_ids_preserve_input_order()
    {
        var zPack = ContentPackLoader.LoadJson("""
        {
          "id": "z-pack",
          "ruleset": {
            "techniques": [
              { "id": "slash", "categoryId": "default", "power": 65 }
            ]
          }
        }
        """);

        var aPack = ContentPackLoader.LoadJson("""
        {
          "id": "a-pack",
          "ruleset": {
            "techniques": [
              { "id": "slash", "categoryId": "default", "power": 40 }
            ]
          }
        }
        """);

        var order1 = ContentPackComposer.Compose("canonical", zPack, aPack);
        var order2 = ContentPackComposer.Compose("canonical", aPack, zPack);

        Assert.Equal(order1.ContentHash, order2.ContentHash);
        Assert.Equal(65, order1.Ruleset.GetTechnique("slash").Power);
        Assert.Equal(65, order2.Ruleset.GetTechnique("slash").Power);

        var dupFirst = ContentPackLoader.LoadJson("""
        {
          "id": "same-id",
          "ruleset": {
            "techniques": [
              { "id": "slash", "categoryId": "default", "power": 20 }
            ]
          }
        }
        """);

        var dupSecond = ContentPackLoader.LoadJson("""
        {
          "id": "same-id",
          "ruleset": {
            "techniques": [
              { "id": "slash", "categoryId": "default", "power": 80 }
            ]
          }
        }
        """);

        var dupComposed = ContentPackComposer.Compose("dup", dupFirst, dupSecond);
        Assert.Equal(80, dupComposed.Ruleset.GetTechnique("slash").Power);
    }

    [Fact]
    public void Two_pack_dependency_cycle_produces_dependency_cycle_error_and_blocks_composition()
    {
        var packA = ContentPackLoader.LoadJson("""
        {
          "id": "pack-a",
          "dependencies": [
            { "id": "pack-b" }
          ]
        }
        """);

        var packB = ContentPackLoader.LoadJson("""
        {
          "id": "pack-b",
          "dependencies": [
            { "id": "pack-a" }
          ]
        }
        """);

        var metadataForward = ContentPackValidator.ValidateDependencyMetadata(packA, packB);
        var metadataReversed = ContentPackValidator.ValidateDependencyMetadata(packB, packA);
        var strict = ContentPackValidator.ValidateStrict(packA, packB);

        Assert.False(metadataForward.IsValid);
        var issueForward = Assert.Single(metadataForward.Errors, issue => issue.Code == "dependency-cycle");
        var issueReversed = Assert.Single(metadataReversed.Errors, issue => issue.Code == "dependency-cycle");
        Assert.Equal("dependencies.pack-a", issueForward.Path);
        Assert.Equal(issueForward.Path, issueReversed.Path);
        Assert.Equal(issueForward.Message, issueReversed.Message);
        Assert.Contains("'pack-a' -> 'pack-b' -> 'pack-a'", issueForward.Message);
        Assert.Contains(strict.Errors, issue => issue.Code == "dependency-cycle");

        var composeEx = Assert.Throws<ContentValidationException>(() => ContentPackComposer.Compose("cyclic", packA, packB));
        Assert.Contains("dependency-cycle", composeEx.Message);

        var strictEx = Assert.Throws<ContentValidationException>(() => ContentPackComposer.ComposeStrict("cyclic", packA, packB));
        Assert.Contains("dependency-cycle", strictEx.Message);
    }

    [Fact]
    public void Three_pack_cycle_with_non_cyclic_dependent_reports_exact_cycle()
    {
        var entry = ContentPackLoader.LoadJson("""
        {
          "id": "entry-pack",
          "dependencies": [
            { "id": "alpha" }
          ]
        }
        """);

        var alpha = ContentPackLoader.LoadJson("""
        {
          "id": "alpha",
          "dependencies": [
            { "id": "beta" }
          ]
        }
        """);

        var beta = ContentPackLoader.LoadJson("""
        {
          "id": "beta",
          "dependencies": [
            { "id": "gamma" }
          ]
        }
        """);

        var gamma = ContentPackLoader.LoadJson("""
        {
          "id": "gamma",
          "dependencies": [
            { "id": "alpha" }
          ]
        }
        """);

        var result = ContentPackValidator.ValidateDependencyMetadata(entry, gamma, beta, alpha);

        Assert.False(result.IsValid);
        var cycleIssue = Assert.Single(result.Errors, issue => issue.Code == "dependency-cycle");
        Assert.Equal("dependencies.alpha", cycleIssue.Path);
        Assert.Contains("'alpha' -> 'beta' -> 'gamma' -> 'alpha'", cycleIssue.Message);
        Assert.DoesNotContain("entry-pack", cycleIssue.Message);
    }

    [Fact]
    public void Self_dependency_is_an_error_in_authoring_strict_and_composer()
    {
        var selfPack = ContentPackLoader.LoadJson("""
        {
          "id": "self-pack",
          "dependencies": [
            { "id": "SELF-PACK" }
          ]
        }
        """);

        var authoring = ContentPackValidator.ValidateAuthoring(selfPack);
        var strict = ContentPackValidator.ValidateStrict(selfPack);

        Assert.False(authoring.IsValid);
        Assert.Contains(authoring.Errors, issue => issue.Code == "dependency-cycle" && issue.Path == "dependencies.self-pack");
        Assert.False(strict.IsValid);
        Assert.Contains(strict.Errors, issue => issue.Code == "dependency-cycle" && issue.Path == "dependencies.self-pack");
        Assert.Throws<ContentValidationException>(() => ContentPackComposer.Compose("self", selfPack));
    }

    [Fact]
    public void Optional_dependency_cycle_is_rejected_only_when_both_packs_are_present()
    {
        var packA = ContentPackLoader.LoadJson("""
        {
          "id": "pack-a",
          "dependencies": [
            { "id": "pack-b", "optional": true }
          ]
        }
        """);

        var packB = ContentPackLoader.LoadJson("""
        {
          "id": "pack-b",
          "dependencies": [
            { "id": "pack-a" }
          ]
        }
        """);

        Assert.True(ContentPackValidator.ValidateDependencyMetadata(packA).IsValid);

        var bothResult = ContentPackValidator.ValidateDependencyMetadata(packA, packB);
        Assert.False(bothResult.IsValid);
        Assert.Contains(bothResult.Errors, issue => issue.Code == "dependency-cycle");
    }

    [Fact]
    public void Ruleset_pack_loaded_after_partial_pack_never_drops_any_base_policy()
    {
        var partialRosterPack = ContentPackLoader.LoadJson("""
        {
          "id": "aaa-roster",
          "ruleset": {
            "techniques": [
              { "id": "last-resort", "categoryId": "physical", "power": 30, "resourceCost": 0 }
            ]
          }
        }
        """);

        var rulesPack = ContentPackLoader.LoadJson("""
        {
          "id": "zzz-rules",
          "ruleset": {
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "atk" },
              "defenseByCategory": { "physical": "def" }
            },
            "damageModel": {
              "kind": "levelScaled",
              "criticalMultiplier": 2.0,
              "sameAffinityMultiplier": 1.5,
              "defaultLevel": 50,
              "levelStatId": "level",
              "defaultCriticalStage": 0,
              "criticalStageChances": [6, 12, 50, 100],
              "criticalIgnoresUnfavorableStages": true,
              "randomDamageMin": 0.85,
              "randomDamageMax": 1.00
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50
            },
            "resourceExhaustion": {
              "fallbackTechniqueId": "last-resort"
            },
            "switchOutCleanup": {
              "resetStatStages": false,
              "clearMarkedTokens": false
            }
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("composed", partialRosterPack, rulesPack);

        Assert.Equal("hp", composed.Ruleset.StatSchema.Health);
        Assert.Equal("atk", composed.Ruleset.StatSchema.GetOffenseStat("physical"));
        Assert.Equal("levelScaled", composed.Ruleset.DamageModel.Kind);
        Assert.Equal(2.0m, composed.Ruleset.DamageModel.CriticalMultiplier);
        Assert.Equal(0, composed.Ruleset.DamageModel.DefaultCriticalStage);
        Assert.Equal([6, 12, 50, 100], composed.Ruleset.DamageModel.CriticalStageChances);
        Assert.True(composed.Ruleset.DamageModel.CriticalIgnoresUnfavorableStages);
        Assert.Equal(0.85m, composed.Ruleset.DamageModel.RandomDamageMin);
        Assert.Equal(1.00m, composed.Ruleset.DamageModel.RandomDamageMax);
        Assert.NotNull(composed.Ruleset.StatDerivation);
        Assert.Equal("level", composed.Ruleset.StatDerivation!.LevelStatId);
        Assert.Equal("last-resort", composed.Ruleset.ResourceExhaustion.FallbackTechniqueId);
        Assert.False(composed.Ruleset.SwitchOutCleanup.ResetStatStages);
        Assert.False(composed.Ruleset.SwitchOutCleanup.ClearMarkedTokens);
    }

    [Fact]
    public void Dependent_pack_can_explicitly_override_base_policies_with_default_values()
    {
        var baseRulesPack = ContentPackLoader.LoadJson("""
        {
          "id": "base-rules",
          "ruleset": {
            "damageModel": {
              "kind": "levelScaled",
              "criticalMultiplier": 2.0,
              "defaultCriticalStage": 0,
              "criticalIgnoresUnfavorableStages": true,
              "randomDamageMin": 0.85,
              "randomDamageMax": 1.00
            },
            "resourceExhaustion": {
              "fallbackTechniqueId": "fallback-strike"
            },
            "switchOutCleanup": {
              "resetStatStages": false,
              "clearMarkedTokens": false
            },
            "techniques": [
              { "id": "fallback-strike", "categoryId": "default", "power": 20 }
            ]
          }
        }
        """);

        var resetOverridePack = ContentPackLoader.LoadJson("""
        {
          "id": "reset-override",
          "dependencies": [
            { "id": "base-rules" }
          ],
          "ruleset": {
            "damageModel": {
              "kind": "powerPlusStatDelta"
            },
            "resourceExhaustion": {},
            "switchOutCleanup": {
              "resetStatStages": true,
              "clearMarkedTokens": true
            }
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("reset", resetOverridePack, baseRulesPack);

        Assert.Equal(DamageModel.PowerPlusStatDelta(), composed.Ruleset.DamageModel);
        Assert.Null(composed.Ruleset.ResourceExhaustion.FallbackTechniqueId);
        Assert.Equal(SwitchOutCleanupPolicy.Default, composed.Ruleset.SwitchOutCleanup);
    }

    [Fact]
    public void Programmatic_pack_with_only_new_damage_model_fields_is_preserved_after_default_pack()
    {
        var emptyPack = new ContentPackDefinition(
            "empty",
            new RulesetDefinition("empty"),
            new PresentationDefinition([], [], []),
            "hash-empty");

        var variancePack = new ContentPackDefinition(
            "variance",
            new RulesetDefinition(
                "variance",
                damageModel: DamageModel.PowerPlusStatDelta() with
                {
                    DefaultCriticalStage = 0,
                    CriticalStageChances = [8, 25, 100],
                    CriticalIgnoresUnfavorableStages = true,
                    RandomDamageMin = 0.90m,
                    RandomDamageMax = 1.00m,
                }),
            new PresentationDefinition([], [], []),
            "hash-variance");

        var composed = ContentPackComposer.Compose("composed", emptyPack, variancePack);

        Assert.Equal(0, composed.Ruleset.DamageModel.DefaultCriticalStage);
        Assert.Equal([8, 25, 100], composed.Ruleset.DamageModel.CriticalStageChances);
        Assert.True(composed.Ruleset.DamageModel.CriticalIgnoresUnfavorableStages);
        Assert.Equal(0.90m, composed.Ruleset.DamageModel.RandomDamageMin);
        Assert.Equal(1.00m, composed.Ruleset.DamageModel.RandomDamageMax);
    }

    [Fact]
    public void Unrelated_packs_with_conflicting_base_policies_report_conflicting_base_ruleset_in_strict_validation()
    {
        var packA = ContentPackLoader.LoadJson("""
        {
          "id": "rules-a",
          "ruleset": {
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "default": "atk" },
              "defenseByCategory": { "default": "def" }
            },
            "damageModel": {
              "kind": "powerPlusStatDelta",
              "defaultCriticalStage": 0,
              "randomDamageMin": 0.85,
              "randomDamageMax": 1.00
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 50
            },
            "resourceExhaustion": {
              "fallbackTechniqueId": "fallback-a"
            },
            "switchOutCleanup": {
              "resetStatStages": false,
              "clearMarkedTokens": true
            },
            "techniques": [
              { "id": "fallback-a", "categoryId": "default", "power": 20 }
            ]
          }
        }
        """);

        var packB = ContentPackLoader.LoadJson("""
        {
          "id": "rules-b",
          "ruleset": {
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "default": "force" },
              "defenseByCategory": { "default": "guard" }
            },
            "damageModel": {
              "kind": "powerPlusStatDelta",
              "defaultCriticalStage": 1,
              "randomDamageMin": 0.85,
              "randomDamageMax": 1.00
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 100
            },
            "resourceExhaustion": {
              "fallbackTechniqueId": "fallback-b"
            },
            "switchOutCleanup": {
              "resetStatStages": true,
              "clearMarkedTokens": false
            },
            "techniques": [
              { "id": "fallback-b", "categoryId": "default", "power": 20 }
            ]
          }
        }
        """);

        var strict = ContentPackValidator.ValidateStrict(packA, packB);

        Assert.False(strict.IsValid);
        Assert.Contains(strict.Errors, issue => issue.Code == "conflicting-base-ruleset" && issue.Path == "ruleset.statSchema");
        Assert.Contains(strict.Errors, issue => issue.Code == "conflicting-base-ruleset" && issue.Path == "ruleset.damageModel");
        Assert.Contains(strict.Errors, issue => issue.Code == "conflicting-base-ruleset" && issue.Path == "ruleset.statDerivation");
        Assert.Contains(strict.Errors, issue => issue.Code == "conflicting-base-ruleset" && issue.Path == "ruleset.resourceExhaustion");
        Assert.Contains(strict.Errors, issue => issue.Code == "conflicting-base-ruleset" && issue.Path == "ruleset.switchOutCleanup");

        var strictComposeEx = Assert.Throws<ContentValidationException>(() => ContentPackComposer.ComposeStrict("conflict", packA, packB));
        Assert.Contains("conflicting-base-ruleset", strictComposeEx.Message);
    }

    [Fact]
    public void Unrelated_packs_declaring_identical_base_policies_do_not_conflict()
    {
        const string sharedRules = """
        {
          "statSchema": {
            "health": "hp",
            "action": "speed",
            "offenseByCategory": { "physical": "atk" },
            "defenseByCategory": { "physical": "def" }
          },
          "damageModel": {
            "kind": "levelScaled",
            "criticalMultiplier": 1.5,
            "sameAffinityMultiplier": 1.5,
            "defaultLevel": 50,
            "defaultCriticalStage": 0,
            "criticalStageChances": [4, 12, 50, 100],
            "criticalIgnoresUnfavorableStages": true,
            "randomDamageMin": 0.85,
            "randomDamageMax": 1.00
          },
          "statDerivation": {
            "kind": "scaled",
            "levelStatId": "level",
            "defaultLevel": 50
          },
          "resourceExhaustion": {
            "fallbackTechniqueId": "shared-fallback"
          },
          "switchOutCleanup": {
            "resetStatStages": false,
            "clearMarkedTokens": true
          },
          "techniques": [
            { "id": "shared-fallback", "categoryId": "physical", "power": 25 }
          ]
        }
        """;

        var packA = ContentPackLoader.LoadJson($$"""{ "id": "same-a", "ruleset": {{sharedRules}} }""");
        var packB = ContentPackLoader.LoadJson($$"""{ "id": "same-b", "ruleset": {{sharedRules}} }""");

        var strict = ContentPackValidator.ValidateStrict(packA, packB);
        Assert.True(strict.IsValid);

        var composed = ContentPackComposer.ComposeStrict("same", packA, packB);
        Assert.Equal("hp", composed.Ruleset.StatSchema.Health);
    }

    [Fact]
    public void Dependent_pack_overriding_base_policies_transitively_has_no_conflict()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "damageModel": { "kind": "powerPlusStatDelta", "randomDamageMin": 0.85, "randomDamageMax": 1.00 },
            "switchOutCleanup": { "resetStatStages": false, "clearMarkedTokens": false }
          }
        }
        """);

        var middlePack = ContentPackLoader.LoadJson("""
        {
          "id": "middle",
          "dependencies": [ { "id": "base" } ]
        }
        """);

        var overridePack = ContentPackLoader.LoadJson("""
        {
          "id": "override",
          "dependencies": [ { "id": "middle" } ],
          "ruleset": {
            "damageModel": { "kind": "levelScaled", "randomDamageMin": 0.90, "randomDamageMax": 1.00 },
            "switchOutCleanup": { "resetStatStages": true, "clearMarkedTokens": true }
          }
        }
        """);

        var strict = ContentPackValidator.ValidateStrict(overridePack, middlePack, basePack);
        Assert.True(strict.IsValid);

        var composed = ContentPackComposer.ComposeStrict("transitive", overridePack, middlePack, basePack);
        Assert.Equal("levelScaled", composed.Ruleset.DamageModel.Kind);
        Assert.Equal(0.90m, composed.Ruleset.DamageModel.RandomDamageMin);
        Assert.True(composed.Ruleset.SwitchOutCleanup.ResetStatStages);
    }

    [Fact]
    public void Resolution_pack_depending_on_conflicting_packs_resolves_base_ruleset_conflict()
    {
        var packA = ContentPackLoader.LoadJson("""
        {
          "id": "rules-a",
          "ruleset": {
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 }
          }
        }
        """);

        var packB = ContentPackLoader.LoadJson("""
        {
          "id": "rules-b",
          "ruleset": {
            "damageModel": { "kind": "levelScaled", "criticalMultiplier": 2.0 }
          }
        }
        """);

        var resolver = ContentPackLoader.LoadJson("""
        {
          "id": "rules-resolver",
          "dependencies": [
            { "id": "rules-a" },
            { "id": "rules-b" }
          ],
          "ruleset": {
            "damageModel": { "kind": "levelScaled", "criticalMultiplier": 1.75 }
          }
        }
        """);

        var strict = ContentPackValidator.ValidateStrict(resolver, packB, packA);
        Assert.True(strict.IsValid);

        var composed = ContentPackComposer.ComposeStrict("resolved", resolver, packB, packA);
        Assert.Equal(1.75m, composed.Ruleset.DamageModel.CriticalMultiplier);
    }

    [Fact]
    public void StatSchema_normalizes_category_maps_case_insensitively_at_runtime_and_for_equality()
    {
        var sourceOffense = new Dictionary<string, string>(StringComparer.Ordinal) { ["SPECIAL"] = "SPATK", ["Physical"] = "ATK" };
        var sourceDefense = new Dictionary<string, string>(StringComparer.Ordinal) { ["Special"] = "SPDEF", ["physical"] = "def" };

        var left = new StatSchema(
            "hp",
            "speed",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["physical"] = "atk", ["special"] = "spAtk" },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["physical"] = "def", ["special"] = "spDef" });

        var right = new StatSchema("HP", "SPEED", sourceOffense, sourceDefense);

        sourceOffense["Physical"] = "MUTATED";

        var different = new StatSchema(
            "hp",
            "speed",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["physical"] = "power" },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["physical"] = "def" });

        Assert.Equal(left, right);
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        Assert.Equal("ATK", right.GetOffenseStat("physical"));
        Assert.Equal("SPDEF", right.GetDefenseStat("SPECIAL"));
        Assert.NotEqual(left, different);

        Assert.Throws<ArgumentException>(() => new StatSchema(
            "hp",
            "speed",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["default"] = "atk", ["Default"] = "power" },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["default"] = "def" }));
    }

    [Fact]
    public void ContentPackDefinition_with_ruleset_reinfers_policies_unless_explicitly_set()
    {
        var programmatic = new ContentPackDefinition(
            "prog",
            new RulesetDefinition("prog"),
            new PresentationDefinition([], [], []),
            "hash-prog");

        Assert.Equal(RulesetPolicyFlags.None, programmatic.DeclaredRulesetPolicies);

        var updated = programmatic with
        {
            Ruleset = new RulesetDefinition(
                "prog",
                damageModel: DamageModel.PowerPlusStatDelta() with { DefaultCriticalStage = 0 }),
        };

        Assert.Equal(RulesetPolicyFlags.DamageModel, updated.DeclaredRulesetPolicies);

        var explicitNone = programmatic with { DeclaredRulesetPolicies = RulesetPolicyFlags.None };
        Assert.Equal(programmatic, explicitNone);
        Assert.Equal(programmatic.GetHashCode(), explicitNone.GetHashCode());
    }

    [Fact]
    public void Json_loader_tracks_declared_policy_flags_treats_null_as_absent_and_rejects_non_objects()
    {
        var nullPoliciesPack = ContentPackLoader.LoadJson("""
        {
          "id": "null-policies",
          "ruleset": {
            "statSchema": null,
            "damageModel": null,
            "statDerivation": null,
            "resourceExhaustion": null,
            "switchOutCleanup": null
          }
        }
        """);

        Assert.Equal(RulesetPolicyFlags.None, nullPoliciesPack.DeclaredRulesetPolicies);

        var explicitDefaultPack = ContentPackLoader.LoadJson("""
        {
          "id": "explicit-defaults",
          "ruleset": {
            "statSchema": {
              "health": "health",
              "action": "speed",
              "offenseByCategory": { "default": "attack" },
              "defenseByCategory": { "default": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta" },
            "statDerivation": { "kind": "scaled", "levelStatId": "level" },
            "resourceExhaustion": {},
            "switchOutCleanup": {}
          }
        }
        """);

        Assert.Equal(
            RulesetPolicyFlags.StatSchema |
            RulesetPolicyFlags.DamageModel |
            RulesetPolicyFlags.StatDerivation |
            RulesetPolicyFlags.ResourceExhaustion |
            RulesetPolicyFlags.SwitchOutCleanup,
            explicitDefaultPack.DeclaredRulesetPolicies);

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson("""{ "id": "bad", "ruleset": "nope" }"""));
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson("""{ "id": "bad", "ruleset": { "statSchema": 123 } }"""));
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson("""{ "id": "bad", "ruleset": { "statDerivation": [] } }"""));
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson("""{ "id": "bad", "ruleset": { "resourceExhaustion": true } }"""));
    }

    [Fact]
    public void Recomposing_a_composed_pack_preserves_declared_base_policies()
    {
        var rulesPack = ContentPackLoader.LoadJson("""
        {
          "id": "rules",
          "ruleset": {
            "damageModel": {
              "kind": "levelScaled",
              "defaultCriticalStage": 0,
              "randomDamageMin": 0.85,
              "randomDamageMax": 1.00
            },
            "switchOutCleanup": {
              "resetStatStages": false,
              "clearMarkedTokens": false
            }
          }
        }
        """);

        var partialPack = ContentPackLoader.LoadJson("""
        {
          "id": "partial",
          "ruleset": {
            "affinities": [ { "id": "spark" } ]
          }
        }
        """);

        var anotherEmptyPack = ContentPackLoader.LoadJson("""
        {
          "id": "extra-empty",
          "ruleset": {}
        }
        """);

        var firstComposed = ContentPackComposer.Compose("first", rulesPack, partialPack);
        var secondComposed = ContentPackComposer.Compose("second", anotherEmptyPack, firstComposed);

        Assert.Equal(RulesetPolicyFlags.DamageModel | RulesetPolicyFlags.SwitchOutCleanup, firstComposed.DeclaredRulesetPolicies);
        Assert.Equal(RulesetPolicyFlags.DamageModel | RulesetPolicyFlags.SwitchOutCleanup, secondComposed.DeclaredRulesetPolicies);
        Assert.Equal("levelScaled", secondComposed.Ruleset.DamageModel.Kind);
        Assert.Equal(0, secondComposed.Ruleset.DamageModel.DefaultCriticalStage);
        Assert.Equal(0.85m, secondComposed.Ruleset.DamageModel.RandomDamageMin);
        Assert.False(secondComposed.Ruleset.SwitchOutCleanup.ResetStatStages);
        Assert.False(secondComposed.Ruleset.SwitchOutCleanup.ClearMarkedTokens);
    }

    [Fact]
    public void ValidateComposition_checks_dependencies_and_policy_conflicts_for_partial_packs()
    {
        var rulesPack = ContentPackLoader.LoadJson("""
        {
          "id": "rules-pack",
          "ruleset": {
            "affinities": [ { "id": "spark" } ],
            "damageModel": { "kind": "levelScaled", "defaultCriticalStage": 0 }
          }
        }
        """);

        var partialTechniquesPack = ContentPackLoader.LoadJson("""
        {
          "id": "techniques-pack",
          "dependencies": [ { "id": "rules-pack" } ],
          "ruleset": {
            "techniques": [
              { "id": "spark-bolt", "affinityId": "spark", "categoryId": "default", "power": 50 }
            ]
          }
        }
        """);

        var conflictingPartialPack = ContentPackLoader.LoadJson("""
        {
          "id": "other-rules",
          "ruleset": {
            "damageModel": { "kind": "levelScaled", "defaultCriticalStage": 1 }
          }
        }
        """);

        Assert.True(ContentPackValidator.ValidateComposition(partialTechniquesPack, rulesPack).IsValid);

        var conflictResult = ContentPackValidator.ValidateComposition(rulesPack, partialTechniquesPack, conflictingPartialPack);
        Assert.False(conflictResult.IsValid);
        Assert.Single(conflictResult.Errors, issue => issue.Code == "conflicting-base-ruleset" && issue.Path == "ruleset.damageModel");
        Assert.DoesNotContain(conflictResult.Errors, issue => issue.Code == "missing-affinity");
    }

    [Theory]
    [InlineData("""{ "kind": "powerPlusStatDelta", "defaultCriticalStage": 0 }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "criticalStageChances": [5, 15, 50, 100] }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "criticalIgnoresUnfavorableStages": true }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "randomDamageMin": 0.85, "randomDamageMax": 1.00 }""")]
    public void DamageModel_conflicts_and_preservation_cover_each_critical_and_variance_field(string alternateDamageModelJson)
    {
        var defaultExplicitPack = ContentPackLoader.LoadJson("""
        {
          "id": "base-damage",
          "ruleset": {
            "damageModel": { "kind": "powerPlusStatDelta" }
          }
        }
        """);

        var alternatePack = ContentPackLoader.LoadJson($$"""
        {
          "id": "alt-damage",
          "ruleset": {
            "damageModel": {{alternateDamageModelJson}}
          }
        }
        """);

        var emptyPack = ContentPackLoader.LoadJson("""{ "id": "empty", "ruleset": {} }""");

        var conflict = ContentPackValidator.ValidateComposition(defaultExplicitPack, alternatePack);
        Assert.False(conflict.IsValid);
        Assert.Contains(conflict.Errors, issue => issue.Code == "conflicting-base-ruleset" && issue.Path == "ruleset.damageModel");

        var preserved = ContentPackComposer.Compose("preserved", emptyPack, alternatePack);
        Assert.Equal(alternatePack.Ruleset.DamageModel, preserved.Ruleset.DamageModel);
    }

    [Fact]
    public void Disjoint_dependency_cycles_are_all_reported_deterministically()
    {
        var a = ContentPackLoader.LoadJson("""{ "id": "cycle-a", "dependencies": [ { "id": "cycle-b" } ] }""");
        var b = ContentPackLoader.LoadJson("""{ "id": "cycle-b", "dependencies": [ { "id": "cycle-a" } ] }""");
        var c = ContentPackLoader.LoadJson("""{ "id": "cycle-c", "dependencies": [ { "id": "cycle-d" } ] }""");
        var d = ContentPackLoader.LoadJson("""{ "id": "cycle-d", "dependencies": [ { "id": "cycle-c" } ] }""");

        var result = ContentPackValidator.ValidateDependencyMetadata(d, b, c, a);

        var cycleIssues = result.Errors.Where(issue => issue.Code == "dependency-cycle").ToArray();
        Assert.Equal(2, cycleIssues.Length);
        Assert.Contains(cycleIssues, issue => issue.Path == "dependencies.cycle-a" && issue.Message.Contains("'cycle-a' -> 'cycle-b' -> 'cycle-a'"));
        Assert.Contains(cycleIssues, issue => issue.Path == "dependencies.cycle-c" && issue.Message.Contains("'cycle-c' -> 'cycle-d' -> 'cycle-c'"));
    }

    [Fact]
    public void Empty_pack_set_and_null_pack_elements_are_handled_cleanly()
    {
        var emptyComposed = ContentPackComposer.Compose("empty-composed");
        Assert.Equal("empty-composed", emptyComposed.Id);
        Assert.Equal(RulesetPolicyFlags.None, emptyComposed.DeclaredRulesetPolicies);
        Assert.Equal(StatSchema.Default, emptyComposed.Ruleset.StatSchema);
        Assert.Equal(DamageModel.PowerPlusStatDelta(), emptyComposed.Ruleset.DamageModel);
        Assert.True(ContentPackValidator.ValidateComposition().IsValid);

        var validPack = ContentPackLoader.LoadJson("""{ "id": "valid" }""");
        Assert.Throws<ArgumentNullException>(() => ContentPackComposer.Compose("null-element", validPack, null!));
        Assert.Throws<ArgumentNullException>(() => ContentPackValidator.ValidateStrict(validPack, null!));
        Assert.Throws<ArgumentNullException>(() => ContentPackValidator.ValidateDependencyMetadata(validPack, null!));
        Assert.Throws<ArgumentNullException>(() => ContentPackValidator.ValidateComposition(validPack, null!));
    }
}
