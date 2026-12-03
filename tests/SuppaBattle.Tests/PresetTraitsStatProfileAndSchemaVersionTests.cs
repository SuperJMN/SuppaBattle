using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class PresetTraitsStatProfileAndSchemaVersionTests
{
    [Fact]
    public void Preset_overrides_specified_trait_slots_and_inherits_unspecified_archetype_slots()
    {
        var rules = new RulesetBuilder("preset-traits-rules")
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddTraitSlot(new TraitSlotDefinition("innate"))
            .AddTrait(new TraitDefinition("static-coat", "passive"))
            .AddTrait(new TraitDefinition("shell-plate", "equipment"))
            .AddTrait(new TraitDefinition("focus-lens", "equipment"))
            .AddTrait(new TraitDefinition("core-spark", "innate"))
            .AddTechnique(new TechniqueDefinition("spark-bolt") { Power = 40 })
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "runner",
                "Runner",
                ["spark"],
                new Dictionary<string, int>
                {
                    ["health"] = 100,
                    ["attack"] = 60,
                    ["defense"] = 50,
                    ["speed"] = 70,
                },
                ["spark-bolt"],
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["passive"] = "static-coat",
                    ["equipment"] = "shell-plate",
                })
            {
                Presets =
                [
                    new CombatantPresetDefinition("sniper", "Sniper", ["spark-bolt"])
                    {
                        TraitsBySlot = new Dictionary<string, string>
                        {
                            ["EQUIPMENT"] = "focus-lens",
                            ["innate"] = "core-spark",
                        },
                    },
                    new CombatantPresetDefinition("default-loadout", "Default Loadout", ["spark-bolt"]),
                ],
            })
            .Build();

        var fromPreset = rules.CreateCombatant("alpha", "left", "runner", "sniper");
        var fromDefaultPreset = rules.CreateCombatant("beta", "left", "runner", "default-loadout");
        var fromArchetype = rules.CreateCombatant("gamma", "left", "runner");

        Assert.Equal(3, fromPreset.TraitsBySlot.Count);
        Assert.Equal("static-coat", fromPreset.TraitsBySlot["passive"]);
        Assert.Equal("focus-lens", fromPreset.TraitsBySlot["equipment"]);
        Assert.Equal("core-spark", fromPreset.TraitsBySlot["innate"]);

        Assert.Equal(2, fromDefaultPreset.TraitsBySlot.Count);
        Assert.Equal("static-coat", fromDefaultPreset.TraitsBySlot["passive"]);
        Assert.Equal("shell-plate", fromDefaultPreset.TraitsBySlot["equipment"]);

        Assert.Equal(2, fromArchetype.TraitsBySlot.Count);
        Assert.Equal("static-coat", fromArchetype.TraitsBySlot["passive"]);
        Assert.Equal("shell-plate", fromArchetype.TraitsBySlot["equipment"]);

        // Neither archetype nor preset definitions are mutated.
        var archetype = rules.GetCombatantArchetype("runner");
        Assert.Equal(2, archetype.TraitsBySlot.Count);
        Assert.Equal("shell-plate", archetype.TraitsBySlot["equipment"]);
        Assert.Equal(2, archetype.Presets[0].TraitsBySlot.Count);
        Assert.Equal("focus-lens", archetype.Presets[0].TraitsBySlot["equipment"]);
    }

    [Fact]
    public void Preset_overridden_trait_executes_in_battle_while_inherited_slot_remains_active()
    {
        var rules = new RulesetBuilder("preset-battle-traits")
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddToken(new TokenDefinition("base-aura", TokenScope.Combatant))
            .AddToken(new TokenDefinition("preset-aura", TokenScope.Combatant))
            .AddToken(new TokenDefinition("gear-ready", TokenScope.Combatant))
            .AddTrait(new TraitDefinition("base-passive", "passive")
            {
                Effects =
                [
                    new EffectAtom
                    {
                        Phase = EffectPhase.EndRound,
                        Kind = AtomKind.ApplyToken,
                        Target = ActorSelector.SourceOwner,
                        TokenId = "base-aura",
                    },
                ],
            })
            .AddTrait(new TraitDefinition("override-passive", "passive")
            {
                Effects =
                [
                    new EffectAtom
                    {
                        Phase = EffectPhase.EndRound,
                        Kind = AtomKind.ApplyToken,
                        Target = ActorSelector.SourceOwner,
                        TokenId = "preset-aura",
                    },
                ],
            })
            .AddTrait(new TraitDefinition("inherited-gear", "equipment")
            {
                Effects =
                [
                    new EffectAtom
                    {
                        Phase = EffectPhase.EndRound,
                        Kind = AtomKind.ApplyToken,
                        Target = ActorSelector.SourceOwner,
                        TokenId = "gear-ready",
                    },
                ],
            })
            .AddTechnique(new TechniqueDefinition("tap") { Power = 10 })
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "duelist",
                "Duelist",
                ["neutral"],
                new Dictionary<string, int>
                {
                    ["health"] = 100,
                    ["attack"] = 30,
                    ["defense"] = 20,
                    ["speed"] = 40,
                },
                ["tap"],
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["passive"] = "base-passive",
                    ["equipment"] = "inherited-gear",
                })
            {
                Presets =
                [
                    new CombatantPresetDefinition("alt-passive", "Alt Passive", ["tap"])
                    {
                        TraitsBySlot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["passive"] = "override-passive",
                        },
                    },
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                rules.CreateCombatant("left-a", "left", "duelist", "alt-passive"),
                rules.CreateCombatant("right-a", "right", "duelist"),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SeededRandomSource(7)).ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "tap", "right-a"),
            TurnChoice.UseTechnique("right-a", "tap", "left-a"));

        var left = result.State.GetCombatant("left-a");
        var right = result.State.GetCombatant("right-a");

        Assert.True(left.HasToken("preset-aura"));
        Assert.False(left.HasToken("base-aura"));
        Assert.True(left.HasToken("gear-ready"));

        Assert.True(right.HasToken("base-aura"));
        Assert.False(right.HasToken("preset-aura"));
        Assert.True(right.HasToken("gear-ready"));
    }

    [Fact]
    public void JsonPackLoader_loads_preset_traitsBySlot_and_rejects_malformed_values()
    {
        const string validJson = """
        {
          "id": "preset-traits-pack",
          "schemaVersion": 1,
          "ruleset": {
            "traitSlots": [
              { "id": "passive" },
              { "id": "equipment" }
            ],
            "traits": [
              { "id": "static-coat", "slotId": "passive" },
              { "id": "volt-surge", "slotId": "passive" },
              { "id": "focus-lens", "slotId": "equipment" }
            ],
            "techniques": [
              { "id": "arc-strike", "power": 40 }
            ],
            "combatants": [
              {
                "id": "runner",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "arc-strike" ],
                "traitsBySlot": { "passive": "static-coat" },
                "presets": [
                  {
                    "id": "aggressive",
                    "displayName": "Aggressive",
                    "techniqueIds": [ "arc-strike" ],
                    "traitsBySlot": {
                      "passive": "volt-surge",
                      "equipment": "focus-lens"
                    }
                  },
                  {
                    "id": "plain",
                    "displayName": "Plain",
                    "techniqueIds": [ "arc-strike" ],
                    "traitsBySlot": null
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(validJson);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);

        var combatant = pack.Ruleset.CreateCombatant("a", "left", "runner", "aggressive");
        Assert.Equal("volt-surge", combatant.TraitsBySlot["passive"]);
        Assert.Equal("focus-lens", combatant.TraitsBySlot["equipment"]);

        var plainCombatant = pack.Ruleset.CreateCombatant("b", "left", "runner", "plain");
        Assert.Single(plainCombatant.TraitsBySlot);
        Assert.Equal("static-coat", plainCombatant.TraitsBySlot["passive"]);

        string[] malformedPresets =
        [
            """{ "id": "p", "techniqueIds": [], "traitsBySlot": "not-an-object" }""",
            """{ "id": "p", "techniqueIds": [], "traitsBySlot": { "equipment": 123 } }""",
            """{ "id": "p", "techniqueIds": [], "traitsBySlot": { "equipment": null } }""",
            """{ "id": "p", "techniqueIds": [], "traitsBySlot": { "equipment": "   " } }""",
            """{ "id": "p", "techniqueIds": [], "traitsBySlot": { " ": "focus-lens" } }""",
            """{ "id": "p", "techniqueIds": [], "traitsBySlot": { "equipment": "focus-lens", "EQUIPMENT": "focus-lens" } }""",
        ];

        foreach (var badPreset in malformedPresets)
        {
            var badJson = $$"""
            {
              "id": "bad-preset",
              "ruleset": {
                "combatants": [
                  {
                    "id": "runner",
                    "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                    "presets": [ {{badPreset}} ]
                  }
                ]
              }
            }
            """;

            Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(badJson));
        }
    }

    [Fact]
    public void ContentPackValidator_validates_preset_traitsBySlot_in_strict_and_authoring_modes()
    {
        const string json = """
        {
          "id": "preset-trait-validation",
          "ruleset": {
            "traitSlots": [
              { "id": "passive" },
              { "id": "equipment" }
            ],
            "traits": [
              { "id": "static-coat", "slotId": "passive" }
            ],
            "techniques": [
              { "id": "arc-strike", "power": 40 }
            ],
            "combatants": [
              {
                "id": "runner",
                "stats": { "health": 100, "attack": 50, "defense": 40, "speed": 60 },
                "techniqueIds": [ "arc-strike" ],
                "presets": [
                  {
                    "id": "broken",
                    "displayName": "Broken",
                    "techniqueIds": [ "arc-strike" ],
                    "traitsBySlot": {
                      "unknown-slot": "static-coat",
                      "passive": "missing-passive",
                      "equipment": "static-coat"
                    }
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.Contains(strict.Errors, issue =>
            issue.Code == "missing-trait-slot" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot.unknown-slot");
        Assert.Contains(strict.Errors, issue =>
            issue.Code == "missing-trait" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot.passive");
        Assert.Contains(strict.Errors, issue =>
            issue.Code == "trait-slot-mismatch" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot.equipment");

        // Authoring mode downgrades missing-* references to warnings, while keeping slot mismatch as an error.
        Assert.False(authoring.IsValid);
        Assert.Contains(authoring.Issues, issue =>
            issue.Severity == ContentPackValidationSeverity.Warning &&
            issue.Code == "missing-trait-slot" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot.unknown-slot");
        Assert.Contains(authoring.Issues, issue =>
            issue.Severity == ContentPackValidationSeverity.Warning &&
            issue.Code == "missing-trait" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot.passive");
        Assert.Contains(authoring.Errors, issue =>
            issue.Code == "trait-slot-mismatch" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot.equipment");
    }

    [Fact]
    public void ContentPackValidator_rejects_blank_programmatic_preset_trait_assignments_in_strict_and_authoring_modes()
    {
        var rules = new RulesetBuilder("blank-preset-trait")
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("static-coat", "passive"))
            .AddTechnique(new TechniqueDefinition("tap") { Power = 10 })
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "runner",
                "Runner",
                [],
                new Dictionary<string, int> { ["health"] = 100, ["attack"] = 50, ["defense"] = 40, ["speed"] = 60 },
                ["tap"],
                new Dictionary<string, string>())
            {
                Presets =
                [
                    new CombatantPresetDefinition("bad-blank", "Bad Blank", ["tap"])
                    {
                        TraitsBySlot = new Dictionary<string, string>
                        {
                            [" "] = "static-coat",
                            ["passive"] = "  ",
                        },
                    },
                ],
            })
            .Build();

        var pack = new ContentPackDefinition("blank-preset-trait", rules, new PresentationDefinition([], [], []), "hash");

        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.False(authoring.IsValid);
        Assert.Contains(strict.Errors, issue =>
            issue.Code == "invalid-trait-assignment" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot");
        Assert.Contains(strict.Errors, issue =>
            issue.Code == "invalid-trait-assignment" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot.passive");
        Assert.Contains(authoring.Errors, issue =>
            issue.Code == "invalid-trait-assignment" &&
            issue.Path == "ruleset.combatants.runner.presets[0].traitsBySlot.passive");
    }

    [Fact]
    public void Combatant_preset_patch_supports_traitsBySlot_and_removeTraitsBySlot()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base-pack",
          "ruleset": {
            "traitSlots": [
              { "id": "passive" },
              { "id": "equipment" }
            ],
            "traits": [
              { "id": "static-coat", "slotId": "passive" },
              { "id": "volt-surge", "slotId": "passive" },
              { "id": "shell-plate", "slotId": "equipment" },
              { "id": "focus-lens", "slotId": "equipment" }
            ],
            "techniques": [
              { "id": "arc-strike", "power": 50 }
            ],
            "combatants": [
              {
                "id": "volt-runner",
                "stats": { "health": 100, "attack": 60, "defense": 50, "speed": 70 },
                "techniqueIds": [ "arc-strike" ],
                "traitsBySlot": { "passive": "static-coat" },
                "presets": [
                  {
                    "id": "skirmisher",
                    "displayName": "Skirmisher",
                    "techniqueIds": [ "arc-strike" ],
                    "traitsBySlot": {
                      "passive": "volt-surge",
                      "equipment": "shell-plate"
                    }
                  }
                ]
              }
            ]
          }
        }
        """);

        var overlayPack = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-pack",
          "dependencies": [ { "id": "base-pack" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "volt-runner",
                "mode": "patch",
                "patchPresets": [
                  {
                    "id": "skirmisher",
                    "traitsBySlot": { "equipment": "focus-lens" },
                    "removeTraitsBySlot": [ "passive" ]
                  }
                ]
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("composed", overlayPack, basePack);
        var preset = Assert.Single(composed.Ruleset.GetCombatantArchetype("volt-runner").Presets);

        Assert.Single(preset.TraitsBySlot);
        Assert.Equal("focus-lens", preset.TraitsBySlot["equipment"]);

        // Removing the preset passive override restores inheritance of the archetype's passive slot.
        var combatant = composed.Ruleset.CreateCombatant("alpha", "left", "volt-runner", "skirmisher");
        Assert.Equal("static-coat", combatant.TraitsBySlot["passive"]);
        Assert.Equal("focus-lens", combatant.TraitsBySlot["equipment"]);

        var conflictingOverlay = ContentPackLoader.LoadJson("""
        {
          "id": "conflict-overlay",
          "dependencies": [ { "id": "base-pack" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "volt-runner",
                "mode": "patch",
                "patchPresets": [
                  {
                    "id": "skirmisher",
                    "traitsBySlot": { "equipment": "focus-lens" },
                    "removeTraitsBySlot": [ "equipment" ]
                  }
                ]
              }
            ]
          }
        }
        """);

        var conflictResult = ContentPackValidator.ValidateComposition(basePack, conflictingOverlay);
        Assert.False(conflictResult.IsValid);
        Assert.Contains(conflictResult.Errors, issue =>
            issue.Code == "malformed-patch" &&
            issue.Path == "ruleset.combatants.volt-runner.patchPresets.skirmisher.traitsBySlot");
    }

    [Fact]
    public void StatProfileDefinition_resolves_exact_neutral_english_and_id_fallback_display_names()
    {
        var localized = new StatProfileDefinition("fast-fragile")
        {
            DisplayNames = new Dictionary<string, string>
            {
                ["en"] = "Hasty",
                ["es"] = "Activa",
                ["es-MX"] = "Veloz",
                ["fr"] = "   ",
            },
            StatMultipliers = new Dictionary<string, decimal>
            {
                ["speed"] = 1.1m,
                ["defense"] = 0.9m,
            },
        };

        Assert.Equal("Veloz", localized.GetDisplayName("es-MX"));
        Assert.Equal("Veloz", localized.GetDisplayName("es-mx"));
        Assert.Equal("Activa", localized.GetDisplayName("es-ES"));
        Assert.Equal("Activa", localized.GetDisplayName("es_AR"));
        Assert.Equal("Hasty", localized.GetDisplayName("fr"));
        Assert.Equal("Hasty", localized.GetDisplayName("de"));
        Assert.Equal("Hasty", localized.GetDisplayName(null));
        Assert.Equal("Hasty", localized.GetDisplayName("  "));

        var noEnglish = new StatProfileDefinition("bold-guard")
        {
            DisplayNames = new Dictionary<string, string>
            {
                ["es"] = "Audaz",
            },
        };

        Assert.Equal("Audaz", noEnglish.GetDisplayName("es"));
        Assert.Equal("bold-guard", noEnglish.GetDisplayName("en"));
        Assert.Equal("bold-guard", noEnglish.GetDisplayName("ja"));

        var unnamed = new StatProfileDefinition("neutral-profile");
        Assert.Equal("neutral-profile", unnamed.GetDisplayName("en"));
        Assert.Equal("neutral-profile", unnamed.GetDisplayName(null));
    }

    [Fact]
    public void JsonPackLoader_loads_stat_profile_displayNames_preserves_in_composition_and_rejects_malformed()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "profiles-pack",
          "ruleset": {
            "statProfiles": [
              {
                "id": "swift",
                "displayNames": {
                  "en": "Swift",
                  "es": "Veloz"
                },
                "statMultipliers": { "speed": 1.1, "defense": 0.9 }
              },
              {
                "id": "balanced",
                "displayNames": null,
                "statMultipliers": {}
              }
            ]
          }
        }
        """);

        var swift = basePack.Ruleset.FindStatProfile("swift");
        Assert.NotNull(swift);
        Assert.Equal("Swift", swift.GetDisplayName("en"));
        Assert.Equal("Veloz", swift.GetDisplayName("es-ES"));

        var balanced = basePack.Ruleset.FindStatProfile("balanced");
        Assert.NotNull(balanced);
        Assert.Equal("balanced", balanced.GetDisplayName("en"));

        var composed = ContentPackComposer.ComposeStrict("composed-profiles", basePack);
        Assert.Equal("Veloz", composed.Ruleset.FindStatProfile("swift")!.GetDisplayName("es"));

        string[] malformedProfiles =
        [
            """{ "id": "bad", "displayNames": "Swift" }""",
            """{ "id": "bad", "displayNames": { "en": 42 } }""",
            """{ "id": "bad", "displayNames": { "en": "Swift", "EN": "Fast" } }""",
        ];

        foreach (var badProfile in malformedProfiles)
        {
            var badJson = $$"""
            {
              "id": "bad-profile-pack",
              "ruleset": {
                "statProfiles": [ {{badProfile}} ]
              }
            }
            """;

            Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(badJson));
        }
    }

    [Fact]
    public void JsonPackLoader_parses_current_schemaVersion_defaults_when_omitted_and_keeps_versioning_surfaces_separate()
    {
        const string explicitJson = """
        {
          "id": "versioned-pack",
          "schemaVersion": 1,
          "version": "2.4.0"
        }
        """;

        const string omittedJson = """
        {
          "id": "legacy-pack",
          "version": "1.0.0"
        }
        """;

        var explicitPack = ContentPackLoader.LoadJson(explicitJson);
        var omittedPack = ContentPackLoader.LoadJson(omittedJson);

        Assert.Equal(ContentPackDefinition.CurrentSchemaVersion, explicitPack.SchemaVersion);
        Assert.Equal("2.4.0", explicitPack.Version);
        Assert.True(ContentPackValidator.ValidateStrict(explicitPack).IsValid);
        Assert.True(ContentPackValidator.ValidateAuthoring(explicitPack).IsValid);

        Assert.Equal(ContentPackDefinition.CurrentSchemaVersion, omittedPack.SchemaVersion);
        Assert.Equal("1.0.0", omittedPack.Version);
        Assert.True(ContentPackValidator.ValidateStrict(omittedPack).IsValid);
        Assert.True(ContentPackValidator.ValidateAuthoring(omittedPack).IsValid);
        Assert.NotEqual(explicitPack.ContentHash, omittedPack.ContentHash);
    }

    [Fact]
    public void JsonPackLoader_rejects_future_old_and_non_integer_schemaVersion_before_parsing_ruleset()
    {
        // Future schemaVersion with an unrecognizable ruleset shape must fail specifically on schemaVersion.
        const string futureJson = """
        {
          "id": "future-pack",
          "schemaVersion": 2,
          "ruleset": "future-schema-payload"
        }
        """;

        var futureEx = Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(futureJson));
        Assert.Contains("schemaVersion", futureEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("2", futureEx.Message, StringComparison.Ordinal);

        const string zeroJson = """
        {
          "id": "zero-pack",
          "schemaVersion": 0
        }
        """;

        var zeroEx = Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(zeroJson));
        Assert.Contains("schemaVersion", zeroEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("0", zeroEx.Message, StringComparison.Ordinal);

        const string negativeJson = """
        {
          "id": "negative-pack",
          "schemaVersion": -3
        }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(negativeJson));

        string[] nonIntegerValues = ["\"1\"", "1.5", "true", "null", "{}", "[]", "999999999999999"];
        foreach (var rawValue in nonIntegerValues)
        {
            var badJson = $$"""
            {
              "id": "bad-schema-type",
              "schemaVersion": {{rawValue}}
            }
            """;

            var ex = Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(badJson));
            Assert.Contains("schemaVersion", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ContentPackValidator_and_Composer_reject_programmatic_unsupported_schemaVersion()
    {
        var emptyRules = new RulesetDefinition("prog-pack");
        var emptyPresentation = new PresentationDefinition([], [], []);

        var currentPack = new ContentPackDefinition("prog-pack", emptyRules, emptyPresentation, "hash");
        var futurePack = currentPack with { SchemaVersion = ContentPackDefinition.CurrentSchemaVersion + 1 };
        var oldPack = currentPack with { SchemaVersion = ContentPackDefinition.MinimumSupportedSchemaVersion - 1 };

        Assert.NotEqual(currentPack, futurePack);

        foreach (var invalidPack in new[] { futurePack, oldPack })
        {
            var strict = ContentPackValidator.ValidateStrict(invalidPack);
            Assert.False(strict.IsValid);
            Assert.Contains(strict.Errors, issue =>
                issue.Code == "unsupported-schema-version" &&
                issue.Path == "schemaVersion");

            var authoring = ContentPackValidator.ValidateAuthoring(invalidPack);
            Assert.False(authoring.IsValid);
            Assert.Contains(authoring.Errors, issue =>
                issue.Code == "unsupported-schema-version" &&
                issue.Path == "schemaVersion");

            var composition = ContentPackValidator.ValidateComposition(invalidPack);
            Assert.False(composition.IsValid);
            Assert.Contains(composition.Errors, issue =>
                issue.Code == "unsupported-schema-version" &&
                issue.Path == "schemaVersion");

            Assert.Throws<ContentValidationException>(() => ContentPackComposer.ComposeStrict("composed", invalidPack));
            Assert.Throws<ContentValidationException>(() => ContentPackComposer.Compose("composed", invalidPack));
        }
    }
}
