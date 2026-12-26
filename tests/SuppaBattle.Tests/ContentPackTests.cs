using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class ContentPackTests
{
    [Fact]
    public void JsonPackLoader_LoadsRulesetPresentationAndStableContentHash()
    {
        const string json = """
        {
          "id": "demo-pack",
          "ruleset": {
            "id": "demo-rules",
            "affinities": [
              { "id": "spark", "displayNames": { "en": "Electric", "es": "Eléctrico" }, "tags": [ "energy" ] },
              { "id": "shell" }
            ],
            "affinityChart": {
              "spark": { "shell": 2.0 }
            },
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "ranged": "force" },
              "defenseByCategory": { "ranged": "guard" }
            },
            "damageModel": {
              "kind": "powerPlusStatDelta",
              "criticalMultiplier": 1.5
            },
            "resourceExhaustion": {
              "fallbackTechniqueId": "last-resort"
            },
            "statDerivation": {
              "kind": "scaled",
              "levelStatId": "level",
              "defaultLevel": 10,
              "defaultIndividualValue": 1
            },
            "statProfiles": [
              { "id": "hasty", "statMultipliers": { "tempo": 1.1, "guard": 0.9 } }
            ],
            "tokens": [
              { "id": "barrier", "scope": "combatant", "tags": [ "defensive" ] }
            ],
            "techniques": [
              {
                "id": "spark-bolt",
                "displayName": "Spark Bolt",
                "displayNames": { "en": "Spark Bolt", "es": "Rayo Chispa" },
                "descriptions": { "en": "A crackling bolt.", "es": "Un rayo crepitante." },
                "affinityId": "spark",
                "categoryId": "ranged",
                "power": 50,
                "accuracy": 100,
                "bypassAccuracyCheck": true,
                "baseResource": 12,
                "aiHints": {
                  "roles": [ "setup", "control" ],
                  "weights": {
                    "base": 12.5,
                    "opening": 8
                  }
                },
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "user", "tokenId": "barrier", "duration": 1 },
                  { "phase": "afterAction", "kind": "modifyStatStage", "target": "user", "statId": "force", "amount": 1 }
                ]
              },
              {
                "id": "last-resort",
                "categoryId": "ranged",
                "power": 30,
                "resourceCost": 0
              }
            ],
            "combatants": [
              {
                "id": "demo-critter",
                "displayName": "Demo Critter",
                "displayNames": { "en": "Demo Critter", "es": "Criatura Demo" },
                "affinityIds": [ "spark" ],
                "stats": { "vitality": 100, "force": 30, "guard": 20, "tempo": 40 },
                "techniqueIds": [ "spark-bolt" ],
                "baseStats": { "vitality": 70, "force": 30, "guard": 20, "tempo": 40 },
                "presets": [
                  {
                    "id": "fast-caster",
                    "name": "Fast Caster",
                    "techniqueIds": [ "spark-bolt" ],
                    "level": 10,
                    "statProfileId": "hasty",
                    "individualValues": { "vitality": 1, "force": 1, "guard": 1, "tempo": 1 },
                    "effortValues": { "vitality": 4, "force": 252, "guard": 0, "tempo": 252 }
                  }
                ]
              }
            ]
          },
          "presentation": {
            "mainMenuThemeAssetId": "main-menu-theme",
            "battleThemeAssetId": "main-battle-theme",
            "battleBackgroundAssetId": "battle-field",
            "techniqueResourceStyle": {
              "shortNames": { "en": "EP", "es": "PE" },
              "displayNames": { "en": "Energy Points", "es": "Puntos de energia" }
            },
            "affinityStyles": [
              { "affinityId": "spark", "accentColor": "#F2C94C", "foregroundColor": "#141414" }
            ],
            "animations": [
              {
                "id": "spark-bolt",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "playSound", "soundId": "spark-bolt" },
                    { "kind": "spawnProjectile", "spriteKey": "spark", "origin": "user", "destination": "target", "durationMs": 250 }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "main-menu-theme", "path": "audio/menu.mp3", "kind": "music" },
              { "id": "main-battle-theme", "path": "audio/battle.mp3", "kind": "music" },
              { "id": "battle-field", "path": "background/field.png", "kind": "background" },
              { "id": "spark-bolt", "path": "audio/spark-bolt.wav", "kind": "sound" },
              { "id": "spark", "path": "effects/spark.png", "kind": "sprite" }
            ]
          }
        }
        """;

        var first = ContentPackLoader.LoadJson(json);
        var second = ContentPackLoader.LoadJson(json);

        Assert.Equal("demo-pack", first.Id);
        Assert.Equal(first.ContentHash, second.ContentHash);
        Assert.Equal("Rayo Chispa", first.Ruleset.GetTechnique("spark-bolt").GetDisplayName("es"));
        Assert.Equal("last-resort", first.Ruleset.ResourceExhaustion.FallbackTechniqueId);
        Assert.True(first.Ruleset.GetTechnique("spark-bolt").BypassAccuracyCheck);
        Assert.Equal(12, first.Ruleset.GetTechnique("spark-bolt").BaseResource);
        Assert.Contains("setup", first.Ruleset.GetTechnique("spark-bolt").AiHints.Roles);
        Assert.Equal(12.5m, first.Ruleset.GetTechnique("spark-bolt").AiHints.Weights["base"]);
        Assert.Contains(first.Ruleset.GetTechnique("spark-bolt").Effects, effect =>
            effect.Kind == AtomKind.ModifyStatStage &&
            effect.StatId == "force");
        Assert.Equal("Un rayo crepitante.", first.Ruleset.GetTechnique("spark-bolt").GetDescription("es"));
        Assert.Equal("Electric", first.Ruleset.FindAffinity("spark")!.GetDisplayName("en"));
        var demoCritter = first.Ruleset.GetCombatantArchetype("demo-critter");
        Assert.Equal("Criatura Demo", demoCritter.GetDisplayName("es"));
        Assert.Equal(70, demoCritter.BaseStats["vitality"]);
        var preset = Assert.Single(demoCritter.Presets);
        Assert.Equal("fast-caster", preset.Id);
        Assert.Equal("Fast Caster", preset.DisplayName);
        Assert.Equal("hasty", preset.StatProfileId);
        Assert.Equal(10, preset.Level);
        Assert.Equal(1, preset.IndividualValues["tempo"]);
        Assert.Equal(["spark-bolt"], preset.TechniqueIds);
        Assert.Equal(252, preset.EffortValues["tempo"]);
        Assert.Equal("level", first.Ruleset.StatDerivation!.LevelStatId);
        Assert.Equal(1.1m, Assert.Single(first.Ruleset.StatProfiles, x => x.Id == "hasty").StatMultipliers["tempo"]);
        Assert.Equal(34, first.Ruleset.CreateCombatant("derived-demo", "left", "demo-critter", "fast-caster").Stats["vitality"]);
        Assert.Equal(20, first.Ruleset.CreateCombatant("derived-demo-2", "left", "demo-critter", "fast-caster").Stats["tempo"]);
        Assert.Equal("main-menu-theme", first.Presentation.MainMenuThemeAssetId);
        Assert.Equal("main-battle-theme", first.Presentation.BattleThemeAssetId);
        Assert.Equal("battle-field", first.Presentation.BattleBackgroundAssetId);
        Assert.Equal("EP", first.Presentation.TechniqueResourceStyle!.GetShortName("en"));
        Assert.Equal("Puntos de energia", first.Presentation.TechniqueResourceStyle.GetDisplayName("es"));
        var style = Assert.Single(first.Presentation.AffinityStyles);
        Assert.Equal("spark", style.AffinityId);
        Assert.Equal("#F2C94C", style.AccentColor);
        Assert.Equal("#141414", style.ForegroundColor);
        Assert.IsType<SequenceStep>(first.Presentation.GetAnimation("spark-bolt").Root);
    }

    [Fact]
    public void JsonPackLoader_LoadsBattleTextPresentation()
    {
        const string json = """
        {
          "id": "battle-text-pack",
          "ruleset": {
            "id": "battle-text-pack",
            "tokens": [
              { "id": "stunned", "scope": "combatant" }
            ],
            "traitSlots": [
              { "id": "passive" }
            ],
            "traits": [
              { "id": "steady", "slotId": "passive" }
            ]
          },
          "presentation": {
            "battleText": {
              "tokens": {
                "stunned": {
                  "applied": { "en": "{subject} is stunned.", "es": "{subject} queda aturdido." },
                  "blocked": { "en": "{subject} cannot move.", "es": "{subject} no puede moverse." }
                }
              },
              "traits": {
                "steady": {
                  "activated": { "en": "{trait} steadied {subject}.", "es": "{trait} mantuvo firme a {subject}." }
                }
              },
              "failures": {
                "guard.block": {
                  "en": "{target} blocked the action.",
                  "es": "{target} bloqueó la acción."
                }
              }
            }
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);

        var battleText = Assert.IsType<BattleTextDefinition>(pack.Presentation.BattleText);
        Assert.Equal("{subject} is stunned.", battleText.Tokens["stunned"].Applied["en"]);
        Assert.Equal("{subject} no puede moverse.", battleText.Tokens["stunned"].Blocked["es"]);
        Assert.Equal("{trait} steadied {subject}.", battleText.Traits["steady"].Activated["en"]);
        Assert.Equal("{target} bloqueó la acción.", battleText.Failures["guard.block"]["es"]);
    }

    [Fact]
    public void StrictValidation_ReportsBattleTextReferenceAndPlaceholderIssues()
    {
        const string json = """
        {
          "id": "bad-battle-text-pack",
          "presentation": {
            "battleText": {
              "tokens": {
                "missing-token": {
                  "applied": { "en": "{subject} has {unknown}." }
                }
              },
              "traits": {
                "missing-trait": {
                  "activated": { "en": "{trait} activates." }
                }
              }
            }
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var result = ContentPackValidator.ValidateStrict(pack);

        Assert.Contains(result.Issues, HasIssue("missing-token", "presentation.battleText.tokens.missing-token"));
        Assert.Contains(result.Issues, HasIssue("missing-trait", "presentation.battleText.traits.missing-trait"));
        Assert.Contains(result.Issues, HasIssue("unknown-placeholder", "presentation.battleText.tokens.missing-token.applied.en"));
    }

    [Fact]
    public void ContentPackComposer_PreservesTechniqueAiHintsFromLaterPacks()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "techniques": [
              { "id": "calm", "categoryId": "utility", "power": 0 }
            ]
          }
        }
        """);
        var overlayPack = ContentPackLoader.LoadJson("""
        {
          "id": "overlay",
          "ruleset": {
            "techniques": [
              {
                "id": "calm",
                "categoryId": "utility",
                "power": 0,
                "aiHints": {
                  "roles": [ "setup" ],
                  "weights": { "base": 30 }
                }
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.Compose("composed", basePack, overlayPack);

        var calm = composed.Ruleset.GetTechnique("calm");
        Assert.Equal(["setup"], calm.AiHints.Roles);
        Assert.Equal(30m, calm.AiHints.Weights["base"]);
    }

    [Fact]
    public void ContentPackComposer_PreservesLatestAffinityStyleFromPresentationPacks()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "affinities": [
              { "id": "spark" }
            ]
          },
          "presentation": {
            "affinityStyles": [
              { "affinityId": "spark", "accentColor": "#111111", "foregroundColor": "#EEEEEE" }
            ]
          }
        }
        """);
        var overlayPack = ContentPackLoader.LoadJson("""
        {
          "id": "overlay",
          "presentation": {
            "affinityStyles": [
              { "affinityId": "spark", "accentColor": "#F2C94C", "foregroundColor": "#141414" }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.Compose("composed", basePack, overlayPack);

        var style = Assert.Single(composed.Presentation.AffinityStyles);
        Assert.Equal("spark", style.AffinityId);
        Assert.Equal("#F2C94C", style.AccentColor);
        Assert.Equal("#141414", style.ForegroundColor);
    }

    [Fact]
    public void ContentPackComposer_PreservesLatestTechniqueResourceStyleFromPresentationPacks()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "presentation": {
            "techniqueResourceStyle": {
              "shortNames": { "en": "Uses" },
              "displayNames": { "en": "Technique uses" }
            }
          }
        }
        """);
        var overlayPack = ContentPackLoader.LoadJson("""
        {
          "id": "overlay",
          "presentation": {
            "techniqueResourceStyle": {
              "shortNames": { "en": "CHG", "es": "CRG" },
              "displayNames": { "en": "Charges", "es": "Cargas" }
            }
          }
        }
        """);

        var composed = ContentPackComposer.Compose("composed", basePack, overlayPack);

        Assert.NotNull(composed.Presentation.TechniqueResourceStyle);
        Assert.Equal("CHG", composed.Presentation.TechniqueResourceStyle!.GetShortName("en"));
        Assert.Equal("Cargas", composed.Presentation.TechniqueResourceStyle.GetDisplayName("es"));
    }

    [Fact]
    public void StrictValidation_RejectsAffinityStylesForMissingAffinities()
    {
        var pack = ContentPackLoader.LoadJson("""
        {
          "id": "bad-style",
          "presentation": {
            "affinityStyles": [
              { "affinityId": "spark", "accentColor": "#F2C94C" }
            ]
          }
        }
        """);

        var result = ContentPackValidator.ValidateStrict(pack);

        var issue = Assert.Single(result.Issues, x => x.Code == "missing-affinity");
        Assert.Equal("presentation.affinityStyles.spark.affinityId", issue.Path);
    }

    [Fact]
    public void StrictValidation_RejectsAudioAssetsWithMissingCategories()
    {
        var pack = ContentPackLoader.LoadJson("""
        {
          "id": "bad-audio-category",
          "presentation": {
            "assets": [
              { "id": "hit", "path": "audio/hit.wav", "kind": "sound", "audioCategoryId": "impact" }
            ]
          }
        }
        """);

        var result = ContentPackValidator.ValidateStrict(pack);

        var issue = Assert.Single(result.Issues, x => x.Code == "missing-audio-category");
        Assert.Equal("presentation.assets.hit.audioCategoryId", issue.Path);
    }

    [Fact]
    public void StrictValidation_RejectsAssetsWithMissingAssetRoots()
    {
        var pack = ContentPackLoader.LoadJson("""
        {
          "id": "bad-asset-root",
          "presentation": {
            "assets": [
              { "id": "hit", "path": "audio/hit.wav", "kind": "sound", "assetRootId": "shared-audio" }
            ]
          }
        }
        """);

        var result = ContentPackValidator.ValidateStrict(pack);

        var issue = Assert.Single(result.Issues, x => x.Code == "missing-asset-root");
        Assert.Equal("presentation.assets.hit.assetRootId", issue.Path);
    }

    [Fact]
    public void PresentationDefinition_RejectsMissingAssetReferences()
    {
        var presentation = new PresentationDefinition(
            Animations:
            [
                new AnimationDefinition(
                    "missing-projectile",
                    new SpawnProjectileStep("unknown", ActorAnchor.User, ActorAnchor.Target, DurationMs: 120)),
            ],
            Assets: [],
            VisualAttachments: []);

        var error = Assert.Throws<ContentValidationException>(() => presentation.Validate());
        Assert.Contains("unknown", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PresentationDefinition_RejectsMissingSoundAssetReferences()
    {
        var presentation = new PresentationDefinition(
            Animations:
            [
                new AnimationDefinition("missing-sound", new PlaySoundStep("unknown-sound")),
            ],
            Assets: [],
            VisualAttachments: []);

        var error = Assert.Throws<ContentValidationException>(() => presentation.Validate());
        Assert.Contains("unknown-sound", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PresentationDefinition_RejectsMissingBattleThemeAssetReferences()
    {
        var presentation = new PresentationDefinition(
            Animations: [],
            Assets: [],
            VisualAttachments: [],
            BattleThemeAssetId: "missing-theme");

        var error = Assert.Throws<ContentValidationException>(() => presentation.Validate());
        Assert.Contains("missing-theme", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PresentationDefinition_RejectsMissingBattleBackgroundAssetReferences()
    {
        var presentation = new PresentationDefinition(
            Animations: [],
            Assets: [],
            VisualAttachments: [],
            BattleBackgroundAssetId: "missing-background");

        var error = Assert.Throws<ContentValidationException>(() => presentation.Validate());
        Assert.Contains("missing-background", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void JsonPackLoader_LoadsFeatureGateSteps()
    {
        const string json = """
        {
          "id": "feature-pack",
          "presentation": {
            "animations": [
              {
                "id": "gated-impact",
                "root": {
                  "kind": "featureGate",
                  "feature": "gpuEffects",
                  "step": { "kind": "playSpriteAnimation", "spriteKey": "premium-impact", "target": "target", "frameCount": 4, "frameDurationMs": 60 },
                  "fallback": { "kind": "playSound", "soundId": "fallback-impact" }
                }
              }
            ],
            "assets": [
              { "id": "premium-impact", "path": "effects/premium.png", "kind": "animatedSprite" },
              { "id": "fallback-impact", "path": "audio/fallback.wav", "kind": "sound" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);

        var gate = Assert.IsType<FeatureGateStep>(pack.Presentation.GetAnimation("gated-impact").Root);
        Assert.Equal(PresentationFeature.GpuEffects, gate.Feature);
        Assert.IsType<PlaySpriteAnimationStep>(gate.Step);
        Assert.IsType<PlaySoundStep>(gate.Fallback);
    }

    [Fact]
    public void PresentationDefinition_RejectsMissingFeatureGateAssetReferences()
    {
        var presentation = new PresentationDefinition(
            Animations:
            [
                new AnimationDefinition(
                    "gated-impact",
                    new FeatureGateStep(
                        PresentationFeature.GpuEffects,
                        new PlaySpriteAnimationStep("premium-impact", ActorAnchor.Target, 0, 4, 60, false),
                        new PlaySoundStep("missing-fallback"))),
            ],
            Assets: [new AssetDefinition("premium-impact", "effects/premium.png", "animatedSprite")],
            VisualAttachments: []);

        var error = Assert.Throws<ContentValidationException>(() => presentation.Validate());
        Assert.Contains("missing-fallback", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void JsonPackLoader_LoadsMotionAndActorImpactSteps()
    {
        const string json = """
        {
          "id": "motion-pack",
          "presentation": {
            "animations": [
              {
                "id": "motion-demo",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "wait", "durationMs": 45 },
                    {
                      "kind": "lunge",
                      "actor": "user",
                      "distance": 42.5,
                      "durationMs": 120,
                      "easing": "cubicEaseIn"
                    },
                    {
                      "kind": "shiftActor",
                      "actor": "target",
                      "forwardOffset": -12,
                      "verticalOffset": 8,
                      "durationMs": 90,
                      "easing": "linear"
                    },
                    {
                      "kind": "shakeActor",
                      "target": "target",
                      "amplitude": 7.5,
                      "oscillations": 4,
                      "durationMs": 180
                    },
                    {
                      "kind": "returnActor",
                      "actor": "user",
                      "durationMs": 150,
                      "easing": "cubicEaseOut"
                    }
                  ]
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("motion-demo").Root);

        var wait = Assert.IsType<WaitStep>(sequence.Steps[0]);
        Assert.Equal(45, wait.DurationMs);

        var lunge = Assert.IsType<LungeActorStep>(sequence.Steps[1]);
        Assert.Equal(ActorAnchor.User, lunge.Actor);
        Assert.Equal(42.5m, lunge.Distance);
        Assert.Equal(120, lunge.DurationMs);
        Assert.Equal(AnimationEasing.CubicEaseIn, lunge.Easing);

        var shift = Assert.IsType<ShiftActorStep>(sequence.Steps[2]);
        Assert.Equal(ActorAnchor.Target, shift.Actor);
        Assert.Equal(-12m, shift.ForwardOffset);
        Assert.Equal(8m, shift.VerticalOffset);
        Assert.Equal(90, shift.DurationMs);
        Assert.Equal(AnimationEasing.Linear, shift.Easing);

        var shake = Assert.IsType<ShakeActorStep>(sequence.Steps[3]);
        Assert.Equal(ActorAnchor.Target, shake.Target);
        Assert.Equal(7.5m, shake.Amplitude);
        Assert.Equal(4, shake.Oscillations);
        Assert.Equal(180, shake.DurationMs);

        var returnActor = Assert.IsType<ReturnActorStep>(sequence.Steps[4]);
        Assert.Equal(ActorAnchor.User, returnActor.Actor);
        Assert.Equal(150, returnActor.DurationMs);
        Assert.Equal(AnimationEasing.CubicEaseOut, returnActor.Easing);
    }

    [Fact]
    public void JsonPackLoader_LoadsLifecycleTransformSteps()
    {
        const string json = """
        {
          "id": "lifecycle-pack",
          "presentation": {
            "animations": [
              {
                "id": "entry-and-faint",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "prepareEntryPose",
                      "actor": "user",
                      "backOffset": 48,
                      "verticalOffset": 12,
                      "scale": 0.85,
                      "opacity": 0.25
                    },
                    {
                      "kind": "fadeActor",
                      "actor": "user",
                      "opacity": 1,
                      "durationMs": 180,
                      "easing": "cubicEaseOut"
                    },
                    {
                      "kind": "scaleActor",
                      "actor": "target",
                      "scale": 0.6,
                      "scaleX": 0.35,
                      "scaleY": 1.8,
                      "durationMs": 220,
                      "easing": "cubicEaseIn"
                    },
                    {
                      "kind": "blinkActor",
                      "actor": "target",
                      "blinks": 3,
                      "durationMs": 360,
                      "minimumOpacity": 0.15
                    },
                    { "kind": "resetActorVisual", "actor": "target" }
                  ]
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("entry-and-faint").Root);

        var prepare = Assert.IsType<PrepareEntryPoseStep>(sequence.Steps[0]);
        Assert.Equal(ActorAnchor.User, prepare.Actor);
        Assert.Equal(48m, prepare.BackOffset);
        Assert.Equal(12m, prepare.VerticalOffset);
        Assert.Equal(0.85m, prepare.Scale);
        Assert.Equal(0.25m, prepare.Opacity);

        var fade = Assert.IsType<FadeActorStep>(sequence.Steps[1]);
        Assert.Equal(ActorAnchor.User, fade.Actor);
        Assert.Equal(1m, fade.Opacity);
        Assert.Equal(180, fade.DurationMs);
        Assert.Equal(AnimationEasing.CubicEaseOut, fade.Easing);

        var scale = Assert.IsType<ScaleActorStep>(sequence.Steps[2]);
        Assert.Equal(ActorAnchor.Target, scale.Actor);
        Assert.Equal(0.6m, scale.Scale);
        Assert.Equal(0.35m, scale.ScaleX);
        Assert.Equal(1.8m, scale.ScaleY);
        Assert.Equal(220, scale.DurationMs);
        Assert.Equal(AnimationEasing.CubicEaseIn, scale.Easing);

        var blink = Assert.IsType<BlinkActorStep>(sequence.Steps[3]);
        Assert.Equal(ActorAnchor.Target, blink.Actor);
        Assert.Equal(3, blink.Blinks);
        Assert.Equal(360, blink.DurationMs);
        Assert.Equal(0.15m, blink.MinimumOpacity);

        Assert.IsType<ResetActorVisualStep>(sequence.Steps[4]);
    }

    [Fact]
    public void JsonPackLoader_LoadsActorAnimationPauseSteps()
    {
        const string json = """
        {
          "id": "animation-pause-pack",
          "presentation": {
            "animations": [
              {
                "id": "status-pause",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "setActorAnimationPaused",
                      "actor": "target",
                      "isPaused": true
                    },
                    {
                      "kind": "setActorAnimationPaused",
                      "actor": "user",
                      "isPaused": false
                    }
                  ]
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("status-pause").Root);

        var pause = Assert.IsType<SetActorAnimationPausedStep>(sequence.Steps[0]);
        Assert.Equal(ActorAnchor.Target, pause.Actor);
        Assert.True(pause.IsPaused);

        var resume = Assert.IsType<SetActorAnimationPausedStep>(sequence.Steps[1]);
        Assert.Equal(ActorAnchor.User, resume.Actor);
        Assert.False(resume.IsPaused);
    }

    [Fact]
    public void JsonPackLoader_LoadsSoundStepPitch()
    {
        const string json = """
        {
          "id": "sound-pack",
          "presentation": {
            "animations": [
              {
                "id": "low-hit",
                "root": {
                  "kind": "playSound",
                  "soundId": "hit",
                  "pitch": 0.8
                }
              }
            ],
            "assets": [
              { "id": "hit", "path": "audio/hit.wav", "kind": "sound" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var root = Assert.IsType<PlaySoundStep>(pack.Presentation.GetAnimation("low-hit").Root);

        Assert.Equal("hit", root.SoundId);
        Assert.Equal(0.8m, root.Pitch);
    }

    [Fact]
    public void JsonPackLoader_LoadsAudioCategoriesAndSoundStepTiming()
    {
        const string json = """
        {
          "id": "sound-pack",
          "presentation": {
            "audioCategories": [
              { "id": "impact", "role": "soundEffect", "volume": 0.9, "duckMusicTo": 0.25, "duckReleaseMs": 220 }
            ],
            "animations": [
              {
                "id": "heavy-hit",
                "root": {
                  "kind": "playSound",
                  "soundId": "hit",
                  "pitch": 0.8,
                  "volume": 0.55,
                  "delayMs": 120
                }
              }
            ],
            "assets": [
              { "id": "hit", "path": "audio/hit.wav", "kind": "sound", "audioCategoryId": "impact" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);

        var category = Assert.Single(pack.Presentation.AudioCategories);
        Assert.Equal("impact", category.Id);
        Assert.Equal(AudioCategoryRole.SoundEffect, category.Role);
        Assert.Equal(0.9m, category.Volume);
        Assert.Equal(0.25m, category.DuckMusicTo);
        Assert.Equal(220, category.DuckReleaseMs);
        var asset = Assert.Single(pack.Presentation.Assets);
        Assert.Equal("impact", asset.AudioCategoryId);
        var root = Assert.IsType<PlaySoundStep>(pack.Presentation.GetAnimation("heavy-hit").Root);
        Assert.Equal("hit", root.SoundId);
        Assert.Equal(0.8m, root.Pitch);
        Assert.Equal(0.55m, root.Volume);
        Assert.Equal(120, root.DelayMs);
    }

    [Fact]
    public void JsonPackLoader_LoadsAssetRootsAndAssetRootReferences()
    {
        const string json = """
        {
          "id": "shared-assets-pack",
          "presentation": {
            "assetRoots": [
              { "id": "shared-audio", "path": "../shared/audio" }
            ],
            "assets": [
              { "id": "hit", "path": "hit.wav", "kind": "sound", "assetRootId": "shared-audio" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);

        var assetRoot = Assert.Single(pack.Presentation.AssetRoots);
        Assert.Equal("shared-audio", assetRoot.Id);
        Assert.Equal("../shared/audio", assetRoot.Path);
        var asset = Assert.Single(pack.Presentation.Assets);
        Assert.Equal("shared-audio", asset.AssetRootId);
    }

    [Fact]
    public void JsonPackLoader_LoadsPackVersionAndDependencies()
    {
        const string json = """
        {
          "id": "roster-pack",
          "version": "1.2.0",
          "dependencies": [
            { "id": "rules-core", "minVersion": "1.1.0" },
            { "id": "optional-audio", "minVersion": "2.0.0", "optional": true }
          ]
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);

        Assert.Equal("1.2.0", pack.Version);
        Assert.Collection(
            pack.Dependencies,
            dependency =>
            {
                Assert.Equal("rules-core", dependency.Id);
                Assert.Equal("1.1.0", dependency.MinVersion);
                Assert.False(dependency.Optional);
            },
            dependency =>
            {
                Assert.Equal("optional-audio", dependency.Id);
                Assert.Equal("2.0.0", dependency.MinVersion);
                Assert.True(dependency.Optional);
            });
    }

    [Fact]
    public void JsonPackLoader_LoadsActorSoundStep()
    {
        const string json = """
        {
          "id": "actor-sound-pack",
          "presentation": {
            "animations": [
              {
                "id": "ko",
                "root": {
                  "kind": "playActorSound",
                  "actor": "user",
                  "soundId": "{archetype}-cry",
                  "pitch": 0.65
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var root = pack.Presentation.GetAnimation("ko").Root;

        Assert.Equal("PlayActorSoundStep", root.GetType().Name);
        Assert.Equal(ActorAnchor.User, (ActorAnchor)root.GetType().GetProperty("Actor")!.GetValue(root)!);
        Assert.Equal("{archetype}-cry", (string)root.GetType().GetProperty("SoundId")!.GetValue(root)!);
        Assert.Equal(0.65m, (decimal)root.GetType().GetProperty("Pitch")!.GetValue(root)!);
    }

    [Fact]
    public void JsonPackLoader_LoadsBattleLayoutAnchorsForPresentationSteps()
    {
        const string json = """
        {
          "id": "anchor-pack",
          "presentation": {
            "animations": [
              {
                "id": "anchor-demo",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "spawnProjectile",
                      "spriteKey": "bolt",
                      "origin": "userBack",
                      "destination": "targetCenter",
                      "durationMs": 180,
                      "sizePixels": 126
                    },
                    {
                      "kind": "flash",
                      "target": "field",
                      "color": "#ffffff",
                      "opacity": 0.2,
                      "durationMs": 80
                    }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "bolt", "path": "effects/bolt.png", "kind": "sprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("anchor-demo").Root);

        var projectile = Assert.IsType<SpawnProjectileStep>(sequence.Steps[0]);
        Assert.Equal("UserBack", projectile.Origin.ToString());
        Assert.Equal("TargetCenter", projectile.Destination.ToString());
        Assert.Equal(126m, projectile.SizePixels);

        var flash = Assert.IsType<FlashStep>(sequence.Steps[1]);
        Assert.Equal("Field", flash.Target.ToString());
        Assert.Equal(0.2m, flash.Opacity);
    }

    [Fact]
    public void JsonPackLoader_LoadsSpriteFrameAndAnimatedSpritePlaybackSteps()
    {
        const string json = """
        {
          "id": "sprite-pack",
          "presentation": {
            "animations": [
              {
                "id": "sprite-demo",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "showSpriteFrame",
                      "spriteKey": "caster-sheet",
                      "target": "userFront",
                      "frameIndex": 2,
                      "durationMs": 90
                    },
                    {
                      "kind": "playSpriteAnimation",
                      "spriteKey": "caster-run",
                      "target": "targetBack",
                      "startFrame": 1,
                      "frameCount": 4,
                      "frameDurationMs": 75,
                      "loop": true,
                      "layer": "topOverlay"
                    }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "caster-sheet", "path": "combatants/caster/sheet.png", "kind": "spriteSheet" },
              { "id": "caster-run", "path": "combatants/caster/run.gif", "kind": "animatedSprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("sprite-demo").Root);

        var frame = Assert.IsType<ShowSpriteFrameStep>(sequence.Steps[0]);
        Assert.Equal("caster-sheet", frame.SpriteKey);
        Assert.Equal(ActorAnchor.UserFront, frame.Target);
        Assert.Equal(2, frame.FrameIndex);
        Assert.Equal(90, frame.DurationMs);

        var animation = Assert.IsType<PlaySpriteAnimationStep>(sequence.Steps[1]);
        Assert.Equal("caster-run", animation.SpriteKey);
        Assert.Equal(ActorAnchor.TargetBack, animation.Target);
        Assert.Equal(1, animation.StartFrame);
        Assert.Equal(4, animation.FrameCount);
        Assert.Equal(75, animation.FrameDurationMs);
        Assert.True(animation.Loop);
        Assert.Equal("topOverlay", animation.Layer);

        Assert.Equal(["caster-sheet", "caster-run"], sequence.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsConvergingSpritePairSteps()
    {
        const string json = """
        {
          "id": "sprite-pair-pack",
          "presentation": {
            "animations": [
              {
                "id": "clamp-demo",
                "root": {
                  "kind": "convergeSpritePair",
                  "firstSpriteKey": "upper-clamp",
                  "secondSpriteKey": "lower-clamp",
                  "target": "targetCenter",
                  "axis": "vertical",
                  "sizePixels": 96,
                  "openOffsetPixels": 42,
                  "closedOffsetPixels": 4,
                  "durationMs": 500,
                  "layer": "effect"
                }
              }
            ],
            "assets": [
              { "id": "upper-clamp", "path": "effects/upper.png", "kind": "sprite" },
              { "id": "lower-clamp", "path": "effects/lower.png", "kind": "sprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var pair = pack.Presentation.GetAnimation("clamp-demo").Root;

        Assert.Equal("ConvergeSpritePairStep", pair.GetType().Name);
        Assert.Equal(["upper-clamp", "lower-clamp"], pair.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsActorBurrowEmergeAndVisibilitySteps()
    {
        const string json = """
        {
          "id": "actor-transition-pack",
          "presentation": {
            "animations": [
              {
                "id": "subsurface-demo",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "burrowActor",
                      "actor": "user",
                      "surfaceAssetId": "soil",
                      "surfaceSizePixels": 84,
                      "durationMs": 420,
                      "easing": "cubicEaseIn",
                      "layer": "front-actor"
                    },
                    {
                      "kind": "setActorVisibility",
                      "actor": "user",
                      "isVisible": false
                    },
                    {
                      "kind": "setActorVisibility",
                      "actor": "user",
                      "isVisible": true,
                      "opacity": 0
                    },
                    {
                      "kind": "emergeActor",
                      "actor": "user",
                      "surfaceAssetId": "soil",
                      "surfaceSizePixels": 84,
                      "durationMs": 360,
                      "easing": "cubicEaseOut",
                      "layer": "front-actor"
                    }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "soil", "path": "effects/soil.png", "kind": "sprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("subsurface-demo").Root);

        var burrow = sequence.Steps[0];
        Assert.Equal("BurrowActorStep", burrow.GetType().Name);
        Assert.Equal(ActorAnchor.User, StepProperty<ActorAnchor>(burrow, "Actor"));
        Assert.Equal("soil", StepProperty<string>(burrow, "SurfaceAssetId"));
        Assert.Equal(84m, StepProperty<decimal>(burrow, "SurfaceSizePixels"));
        Assert.Equal(420, StepProperty<int>(burrow, "DurationMs"));
        Assert.Equal(AnimationEasing.CubicEaseIn, StepProperty<AnimationEasing>(burrow, "Easing"));
        Assert.Equal("front-actor", StepProperty<string>(burrow, "Layer"));

        var hide = sequence.Steps[1];
        Assert.Equal("SetActorVisibilityStep", hide.GetType().Name);
        Assert.Equal(ActorAnchor.User, StepProperty<ActorAnchor>(hide, "Actor"));
        Assert.False(StepProperty<bool>(hide, "IsVisible"));
        Assert.Null(StepProperty<decimal?>(hide, "Opacity"));

        var show = sequence.Steps[2];
        Assert.Equal("SetActorVisibilityStep", show.GetType().Name);
        Assert.True(StepProperty<bool>(show, "IsVisible"));
        Assert.Equal(0m, StepProperty<decimal?>(show, "Opacity"));

        var emerge = sequence.Steps[3];
        Assert.Equal("EmergeActorStep", emerge.GetType().Name);
        Assert.Equal(ActorAnchor.User, StepProperty<ActorAnchor>(emerge, "Actor"));
        Assert.Equal("soil", StepProperty<string>(emerge, "SurfaceAssetId"));
        Assert.Equal(360, StepProperty<int>(emerge, "DurationMs"));
        Assert.Equal(AnimationEasing.CubicEaseOut, StepProperty<AnimationEasing>(emerge, "Easing"));

        Assert.Equal(["soil", "soil"], sequence.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsBattleEventSyncStepsForImpactFrames()
    {
        const string json = """
        {
          "id": "impact-pack",
          "presentation": {
            "animations": [
              {
                "id": "impact-demo",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "spawnProjectile",
                      "spriteKey": "bolt",
                      "origin": "user",
                      "destination": "target",
                      "durationMs": 180
                    },
                    {
                      "kind": "syncBattleEvent",
                      "eventKind": "damageApplied",
                      "sourceId": "impact-demo",
                      "occurrence": 1,
                      "pauseMs": 60
                    },
                    {
                      "kind": "flash",
                      "target": "target",
                      "color": "#ffffff",
                      "durationMs": 80
                    }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "bolt", "path": "effects/bolt.png", "kind": "sprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("impact-demo").Root);

        var sync = Assert.IsType<SyncBattleEventStep>(sequence.Steps[1]);
        Assert.Equal(BattleEventKind.DamageApplied, sync.EventKind);
        Assert.Equal("impact-demo", sync.SourceId);
        Assert.Equal(1, sync.Occurrence);
        Assert.Equal(60, sync.PauseMs);
        Assert.Equal([sync], sequence.BattleEventSyncs());
        Assert.Equal(["bolt"], sequence.ReferencedAssetIds());
    }

    [Fact]
    public void JsonPackLoader_LoadsCalculationSwitchStepsForDamageResponses()
    {
        const string json = """
        {
          "id": "calculation-response-pack",
          "presentation": {
            "animations": [
              {
                "id": "strike",
                "root": {
                  "kind": "calculationSwitch",
                  "modifierLabel": "affinity.multiplier",
                  "branches": [
                    {
                      "comparison": "lessThan",
                      "value": 1,
                      "step": { "kind": "playSound", "soundId": "soft-impact" }
                    },
                    {
                      "comparison": "greaterThan",
                      "value": 1,
                      "step": { "kind": "playSound", "soundId": "hard-impact" }
                    }
                  ],
                  "default": { "kind": "flash", "target": "target", "color": "#ffffff", "durationMs": 80 }
                }
              }
            ],
            "assets": [
              { "id": "soft-impact", "path": "audio/soft-impact.wav", "kind": "sound" },
              { "id": "hard-impact", "path": "audio/hard-impact.wav", "kind": "sound" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var switchStep = Assert.IsType<CalculationSwitchStep>(pack.Presentation.GetAnimation("strike").Root);

        Assert.Equal("affinity.multiplier", switchStep.ModifierLabel);
        Assert.Collection(
            switchStep.Branches,
            branch =>
            {
                Assert.Equal(CalculationComparison.LessThan, branch.Comparison);
                Assert.Equal(1m, branch.Value);
                var sound = Assert.IsType<PlaySoundStep>(branch.Step);
                Assert.Equal("soft-impact", sound.SoundId);
            },
            branch =>
            {
                Assert.Equal(CalculationComparison.GreaterThan, branch.Comparison);
                Assert.Equal(1m, branch.Value);
                var sound = Assert.IsType<PlaySoundStep>(branch.Step);
                Assert.Equal("hard-impact", sound.SoundId);
            });
        Assert.IsType<FlashStep>(switchStep.Default);
        Assert.Equal(["soft-impact", "hard-impact"], switchStep.ReferencedAssetIds());

        var selected = switchStep.SelectStep(
            [
                new CalculationTrace(
                    CalculationKind.Damage,
                    "actor",
                    "target",
                    "strike",
                    20m,
                    40m,
                    [new CalculationModifier("affinity.multiplier", 20m, 40m, 2m)])
            ],
            "actor",
            "target",
            "strike");

        var selectedSound = Assert.IsType<PlaySoundStep>(selected);
        Assert.Equal("hard-impact", selectedSound.SoundId);
    }

    [Fact]
    public void JsonPackLoader_LoadsCameraShakeAndZoomSteps()
    {
        const string json = """
        {
          "id": "camera-pack",
          "presentation": {
            "animations": [
              {
                "id": "camera-demo",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "shakeCamera",
                      "target": "scene",
                      "magnitude": 0.35,
                      "durationMs": 120
                    },
                    {
                      "kind": "zoomCamera",
                      "target": "targetCenter",
                      "scale": 1.18,
                      "durationMs": 160
                    }
                  ]
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("camera-demo").Root);

        var shake = Assert.IsType<ShakeCameraStep>(sequence.Steps[0]);
        Assert.Equal(ActorAnchor.Scene, shake.Target);
        Assert.Equal(0.35m, shake.Magnitude);
        Assert.Equal(120, shake.DurationMs);

        var zoom = Assert.IsType<ZoomCameraStep>(sequence.Steps[1]);
        Assert.Equal(ActorAnchor.TargetCenter, zoom.Target);
        Assert.Equal(1.18m, zoom.Scale);
        Assert.Equal(160, zoom.DurationMs);
        Assert.Empty(sequence.ReferencedAssetIds());
    }

    [Fact]
    public void JsonPackLoader_LoadsTokenOverlaySteps()
    {
        const string json = """
        {
          "id": "overlay-pack",
          "ruleset": {
            "tokens": [
              { "id": "burning", "scope": "combatant" }
            ]
          },
          "presentation": {
            "animations": [
              {
                "id": "burning-overlay",
                "root": {
                  "kind": "showTokenOverlay",
                  "tokenId": "burning",
                  "overlayAssetId": "burning-aura",
                  "target": "targetCenter",
                  "layer": "status",
                  "durationMs": 240,
                  "loop": true
                }
              }
            ],
            "assets": [
              { "id": "burning-aura", "path": "overlays/burning-aura.gif", "kind": "animatedSprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var overlay = Assert.IsType<ShowTokenOverlayStep>(pack.Presentation.GetAnimation("burning-overlay").Root);

        Assert.Equal("burning", overlay.TokenId);
        Assert.Equal("burning-aura", overlay.OverlayAssetId);
        Assert.Equal(ActorAnchor.TargetCenter, overlay.Target);
        Assert.Equal("status", overlay.Layer);
        Assert.Equal(240, overlay.DurationMs);
        Assert.True(overlay.Loop);
        Assert.Equal("burning-aura", overlay.ReferencedAssetIds().Single());
        Assert.Equal("burning", overlay.ReferencedTokenIds().Single());
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void JsonPackLoader_LoadsPersistentVisualAttachments()
    {
        const string json = """
        {
          "id": "attachment-pack",
          "ruleset": {
            "tokens": [
              { "id": "burning", "scope": "combatant" }
            ]
          },
          "presentation": {
            "visualAttachments": [
              {
                "id": "burning-aura",
                "tokenId": "burning",
                "scope": "combatant",
                "target": "targetCenter",
                "layer": "status",
                "loop": true,
                "visual": {
                  "kind": "asset",
                  "assetId": "burning-aura"
                }
              }
            ],
            "assets": [
              { "id": "burning-aura", "path": "overlays/burning-aura.gif", "kind": "animatedSprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var attachment = Assert.Single(pack.Presentation.VisualAttachments);

        Assert.Equal("burning-aura", attachment.Id);
        Assert.Equal("burning", attachment.TokenId);
        Assert.Equal(VisualAttachmentScope.Combatant, attachment.Scope);
        Assert.Equal("burning-aura", attachment.AssetId);
        Assert.Equal(VisualAttachmentKind.Asset, attachment.Kind);
        Assert.Equal(ActorAnchor.TargetCenter, attachment.Target);
        Assert.Equal("status", attachment.Layer);
        Assert.True(attachment.Loop);
        Assert.Equal("burning-aura", attachment.ReferencedAssetIds().Single());
        Assert.Equal("burning", attachment.ReferencedTokenIds().Single());
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void JsonPackLoader_LoadsShieldVisualAttachments()
    {
        const string json = """
        {
          "id": "shield-attachment-pack",
          "ruleset": {
            "tokens": [
              { "id": "protected", "scope": "combatant" }
            ]
          },
          "presentation": {
            "visualAttachments": [
              {
                "id": "protected-shield",
                "tokenId": "protected",
                "scope": "combatant",
                "target": "userFront",
                "layer": "status",
                "loop": true,
                "visual": {
                  "kind": "shield",
                  "color": "#FFDD44",
                  "opacity": 0.62
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var attachment = Assert.Single(pack.Presentation.VisualAttachments);

        Assert.Equal("protected-shield", attachment.Id);
        Assert.Equal("protected", attachment.TokenId);
        Assert.Equal(VisualAttachmentScope.Combatant, attachment.Scope);
        Assert.Equal(VisualAttachmentKind.Shield, attachment.Kind);
        Assert.Null(attachment.AssetId);
        Assert.Equal(ActorAnchor.UserFront, attachment.Target);
        Assert.Equal("status", attachment.Layer);
        Assert.True(attachment.Loop);
        Assert.Equal("#FFDD44", attachment.Color);
        Assert.Equal(0.62m, attachment.Opacity);
        Assert.Empty(attachment.ReferencedAssetIds());
        Assert.Equal("protected", attachment.ReferencedTokenIds().Single());
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void JsonPackLoader_RejectsFlatVisualAttachmentVisuals()
    {
        const string json = """
        {
          "id": "flat-attachment-pack",
          "ruleset": {
            "tokens": [
              { "id": "burning", "scope": "combatant" }
            ]
          },
          "presentation": {
            "visualAttachments": [
              {
                "id": "burning-aura",
                "tokenId": "burning",
                "scope": "combatant",
                "assetId": "burning-aura",
                "target": "targetCenter",
                "layer": "status",
                "loop": true
              }
            ],
            "assets": [
              { "id": "burning-aura", "path": "overlays/burning-aura.gif", "kind": "animatedSprite" }
            ]
          }
        }
        """;

        var exception = Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));

        Assert.Contains("visual", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void JsonPackLoader_LoadsAnimationVisualAttachments()
    {
        const string json = """
        {
          "id": "animation-attachment-pack",
          "ruleset": {
            "tokens": [
              { "id": "protected", "scope": "combatant" }
            ]
          },
          "presentation": {
            "animations": [
              {
                "id": "protect-shield-loop",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    { "kind": "wait", "durationMs": 240 }
                  ]
                }
              }
            ],
            "visualAttachments": [
              {
                "id": "protected-shield",
                "tokenId": "protected",
                "scope": "combatant",
                "target": "userFront",
                "layer": "status",
                "loop": true,
                "visual": {
                  "kind": "animation",
                  "animationId": "protect-shield-loop"
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var attachment = Assert.Single(pack.Presentation.VisualAttachments);

        Assert.Equal(VisualAttachmentKind.Animation, attachment.Kind);
        Assert.Equal("protect-shield-loop", attachment.AnimationId);
        Assert.Null(attachment.AssetId);
        Assert.Empty(attachment.ReferencedAssetIds());
        Assert.Equal("protect-shield-loop", attachment.ReferencedAnimationIds().Single());
        Assert.Equal("protected", attachment.ReferencedTokenIds().Single());
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void JsonPackLoader_LoadsSpriteClusterVisualAttachments()
    {
        const string json = """
        {
          "id": "sprite-cluster-attachment-pack",
          "ruleset": {
            "tokens": [
              { "id": "seeded", "scope": "combatant" }
            ]
          },
          "presentation": {
            "visualAttachments": [
              {
                "id": "seeded-cluster",
                "tokenId": "seeded",
                "scope": "combatant",
                "target": "user",
                "layer": "status",
                "loop": true,
                "visual": {
                  "kind": "spriteCluster",
                  "assetId": "seed",
                  "sizePixels": 14,
                  "opacity": 0.84,
                  "bobPixels": 2.5,
                  "bobDurationMs": 1300,
                  "sprites": [
                    { "offsetX": -18, "offsetY": -8, "scale": 0.9, "phase": 0.15 },
                    { "offsetX": 12, "offsetY": 6, "scale": 1.1, "phase": 0.65 }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "seed", "path": "overlays/seed.png", "kind": "sprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var attachment = Assert.Single(pack.Presentation.VisualAttachments);

        Assert.Equal(VisualAttachmentKind.SpriteCluster, attachment.Kind);
        Assert.Equal("seed", attachment.AssetId);
        var cluster = attachment.SpriteCluster;
        Assert.NotNull(cluster);
        Assert.Equal(14m, cluster!.SizePixels);
        Assert.Equal(0.84m, cluster.Opacity);
        Assert.Equal(2.5m, cluster.BobPixels);
        Assert.Equal(1300, cluster.BobDurationMs);
        Assert.Equal("seed", attachment.ReferencedAssetIds().Single());
        var sprites = cluster.Sprites.ToArray();
        Assert.Equal(2, sprites.Length);
        Assert.Equal(-18m, sprites[0].OffsetX);
        Assert.Equal(-8m, sprites[0].OffsetY);
        Assert.Equal(0.9m, sprites[0].Scale);
        Assert.Equal(0.15m, sprites[0].Phase);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void JsonPackLoader_LoadsParticleEmissionSteps()
    {
        const string json = """
        {
          "id": "particle-pack",
          "presentation": {
            "animations": [
              {
                "id": "particle-demo",
                "root": {
                  "kind": "emitParticles",
                  "particleAssetId": "spark-particle",
                  "origin": "targetCenter",
                  "count": 18,
                  "spreadRadius": 28.5,
                  "durationMs": 140,
                  "particleLifetimeMs": 420,
                  "layer": "impact"
                }
              }
            ],
            "assets": [
              { "id": "spark-particle", "path": "effects/spark-particle.png", "kind": "particleSprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var particles = Assert.IsType<EmitParticlesStep>(pack.Presentation.GetAnimation("particle-demo").Root);

        Assert.Equal("spark-particle", particles.ParticleAssetId);
        Assert.Equal(ActorAnchor.TargetCenter, particles.Origin);
        Assert.Equal(18, particles.Count);
        Assert.Equal(28.5m, particles.SpreadRadius);
        Assert.Equal(140, particles.DurationMs);
        Assert.Equal(420, particles.ParticleLifetimeMs);
        Assert.Equal("impact", particles.Layer);
        Assert.Equal("spark-particle", particles.ReferencedAssetIds().Single());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsDirectionalBarrageAndSparkleBurstSteps()
    {
        const string json = """
        {
          "id": "drain-presentation-pack",
          "presentation": {
            "animations": [
              {
                "id": "drain-demo",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "projectileBarrage",
                      "origin": "targetCenter",
                      "destination": "user",
                      "particleAssetId": "drain-orb",
                      "count": 14,
                      "sizePixels": 10,
                      "spread": 45,
                      "staggerDelayMs": 75,
                      "travelDurationMs": 600,
                      "easing": "cubicEaseIn",
                      "color": "#22FF22",
                      "layer": "effect"
                    },
                    {
                      "kind": "sparkleBurst",
                      "target": "user",
                      "count": 11,
                      "sizePixels": 16,
                      "spreadRadius": 34,
                      "durationMs": 900,
                      "staggerDelayMs": 45,
                      "color": "#CCFFDD",
                      "layer": "effect"
                    }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "drain-orb", "path": "effects/drain-orb.png", "kind": "particleSprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("drain-demo").Root);

        var barrage = Assert.IsType<ProjectileBarrageStep>(sequence.Steps[0]);
        Assert.Equal("drain-orb", barrage.ParticleAssetId);
        Assert.Equal(ActorAnchor.TargetCenter, barrage.Origin);
        Assert.Equal(ActorAnchor.User, barrage.Destination);
        Assert.Equal(14, barrage.Count);
        Assert.Equal(10m, barrage.SizePixels);
        Assert.Equal(45m, barrage.Spread);
        Assert.Equal(75, barrage.StaggerDelayMs);
        Assert.Equal(600, barrage.TravelDurationMs);
        Assert.Equal(AnimationEasing.CubicEaseIn, barrage.Easing);
        Assert.Equal("#22FF22", barrage.Color);
        Assert.Equal("effect", barrage.Layer);

        var sparkle = Assert.IsType<SparkleBurstStep>(sequence.Steps[1]);
        Assert.Equal(ActorAnchor.User, sparkle.Target);
        Assert.Equal(11, sparkle.Count);
        Assert.Equal(16m, sparkle.SizePixels);
        Assert.Equal(34m, sparkle.SpreadRadius);
        Assert.Equal(900, sparkle.DurationMs);
        Assert.Equal(45, sparkle.StaggerDelayMs);
        Assert.Equal("#CCFFDD", sparkle.Color);
        Assert.Equal("effect", sparkle.Layer);

        Assert.Equal(["drain-orb"], sequence.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_AllowsProceduralDirectionalBarrageWithoutParticleAsset()
    {
        const string json = """
        {
          "id": "procedural-drain-pack",
          "presentation": {
            "animations": [
              {
                "id": "drain-demo",
                "root": {
                  "kind": "projectileBarrage",
                  "origin": "targetCenter",
                  "destination": "user",
                  "count": 6,
                  "color": "#44DD44"
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var barrage = Assert.IsType<ProjectileBarrageStep>(pack.Presentation.GetAnimation("drain-demo").Root);

        Assert.Null(barrage.ParticleAssetId);
        Assert.Equal(ActorAnchor.TargetCenter, barrage.Origin);
        Assert.Equal(ActorAnchor.User, barrage.Destination);
        Assert.Equal(6, barrage.Count);
        Assert.Equal("#44DD44", barrage.Color);
        Assert.Empty(barrage.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsParticleShaderOnArcProjectileBarrage()
    {
        const string json = """
        {
          "id": "shader-barrage-pack",
          "presentation": {
            "animations": [
              {
                "id": "sludge-demo",
                "root": {
                  "kind": "arcProjectileBarrage",
                  "spriteKey": "sludge-fallback",
                  "particleShaderAssetId": "sludge-glob-shader",
                  "origin": "projectileOrigin",
                  "destination": "targetCenter",
                  "count": 7,
                  "sizePixels": 34,
                  "particleHeightRatio": 1.42,
                  "arcHeight": 72,
                  "spread": 16,
                  "launchWindowMs": 180,
                  "travelDurationMs": 610,
                  "easing": "linear",
                  "particleShaderUniforms": {
                    "intensity": 1.0,
                    "seed": 2.0
                  },
                  "layer": "effect"
                }
              }
            ],
            "assets": [
              { "id": "sludge-fallback", "path": "effects/sludge.png", "kind": "sprite" },
              { "id": "sludge-glob-shader", "path": "shaders/sludge-glob.sksl", "kind": "shader" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var barrage = Assert.IsType<ArcProjectileBarrageStep>(pack.Presentation.GetAnimation("sludge-demo").Root);

        Assert.Equal("sludge-fallback", barrage.SpriteKey);
        Assert.Equal("sludge-glob-shader", barrage.ParticleShaderAssetId);
        Assert.Equal(1.42m, barrage.ParticleHeightRatio);
        var uniforms = barrage.ParticleShaderUniforms ?? throw new InvalidOperationException("Expected particle shader uniforms.");
        Assert.Equal(1.0m, Assert.IsType<ShaderUniformValue.Number>(uniforms["intensity"]).Value);
        Assert.Equal(2.0m, Assert.IsType<ShaderUniformValue.Number>(uniforms["seed"]).Value);
        Assert.Equal(["sludge-fallback", "sludge-glob-shader"], barrage.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsReferencePresentationPrimitives()
    {
        const string json = """
        {
          "id": "reference-primitive-pack",
          "presentation": {
            "animations": [
              {
                "id": "reference-suite",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "repeat",
                      "count": 3,
                      "step": {
                        "kind": "rotateActor",
                        "actor": "user",
                        "degrees": 18,
                        "durationMs": 120,
                        "easing": "cubicEaseOut"
                      }
                    },
                    {
                      "kind": "tintActor",
                      "target": "target",
                      "color": "#88CCFF",
                      "opacity": 0.42,
                      "durationMs": 500,
                      "fadeInMs": 120,
                      "fadeOutMs": 180
                    },
                    {
                      "kind": "screenTint",
                      "target": "field",
                      "color": "#112244",
                      "opacity": 0.25,
                      "fadeInMs": 100,
                      "holdMs": 400,
                      "fadeOutMs": 120,
                      "layer": "sceneOverlay"
                    },
                    {
                      "kind": "beam",
                      "origin": "projectileOrigin",
                      "destination": "targetCenter",
                      "color": "#88CCFF",
                      "widthPixels": 16,
                      "durationMs": 620,
                      "layer": "effect"
                    },
                    {
                      "kind": "arcProjectile",
                      "spriteKey": "icicle",
                      "origin": "projectileOrigin",
                      "destination": "targetCenter",
                      "sizePixels": 22,
                      "arcHeight": 58,
                      "durationMs": 460,
                      "rotateAlongTrajectory": true,
                      "rotationOffsetDegrees": 90,
                      "layer": "effect"
                    },
                    {
                      "kind": "arcProjectileBarrage",
                      "spriteKey": "rock",
                      "origin": "field",
                      "destination": "targetCenter",
                      "count": 5,
                      "sizePixels": 34,
                      "arcHeight": 86,
                      "spread": 44,
                      "launchWindowMs": 180,
                      "travelDurationMs": 520,
                      "easing": "cubicEaseIn",
                      "rotateAlongTrajectory": true,
                      "rotationOffsetDegrees": 12,
                      "rotationJitterDegrees": 24,
                      "seed": 7.5,
                      "layer": "effect"
                    },
                    {
                      "kind": "fallingSprites",
                      "spriteKey": "water-drop",
                      "target": "targetCenter",
                      "count": 6,
                      "sizePixels": 14,
                      "spreadX": 80,
                      "fallDistance": 70,
                      "durationMs": 900,
                      "staggerDelayMs": 45,
                      "layer": "effect"
                    },
                    {
                      "kind": "orbitSprites",
                      "spriteKey": "sword",
                      "target": "user",
                      "count": 3,
                      "sizePixels": 48,
                      "radiusX": 24,
                      "radiusY": 10,
                      "orbits": 1.5,
                      "durationMs": 1200,
                      "layer": "effect"
                    }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "icicle", "path": "effects/icicle.png", "kind": "sprite" },
              { "id": "rock", "path": "effects/rock.png", "kind": "sprite" },
              { "id": "water-drop", "path": "effects/water-drop.png", "kind": "sprite" },
              { "id": "sword", "path": "effects/sword.png", "kind": "sprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("reference-suite").Root);

        Assert.Equal(
            [
                "RepeatStep",
                "TintActorStep",
                "ScreenTintStep",
                "BeamStep",
                "ArcProjectileStep",
                "ArcProjectileBarrageStep",
                "FallingSpritesStep",
                "OrbitSpritesStep",
            ],
            sequence.Steps.Select(step => step.GetType().Name).ToArray());
        Assert.Equal(["icicle", "rock", "water-drop", "sword"], sequence.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsShaderEffectSteps()
    {
        const string json = """
        {
          "id": "shader-pack",
          "presentation": {
            "animations": [
              {
                "id": "laser",
                "root": {
                  "kind": "shaderEffect",
                  "shaderAssetId": "laser-shader",
                  "origin": "projectileOrigin",
                  "destination": "targetCenter",
                  "durationMs": 720,
                  "easing": "linear",
                  "layer": "effect",
                  "uniforms": {
                    "intensity": 0.85,
                    "widthRatio": 0.12,
                    "color": "#FF6600",
                    "jitter": [0.1, 0.3]
                  }
                }
              }
            ],
            "assets": [
              { "id": "laser-shader", "path": "shaders/laser.sksl", "kind": "shader" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var step = Assert.IsType<ShaderEffectStep>(pack.Presentation.GetAnimation("laser").Root);

        Assert.Equal("laser-shader", step.ShaderAssetId);
        Assert.Equal(ActorAnchor.ProjectileOrigin, step.Origin);
        Assert.Equal(ActorAnchor.TargetCenter, step.Destination);
        Assert.Equal(720, step.DurationMs);
        Assert.Equal(AnimationEasing.Linear, step.Easing);
        Assert.Equal("effect", step.Layer);
        Assert.Equal(["laser-shader"], step.ReferencedAssetIds());
        Assert.Equal(0.85m, Assert.IsType<ShaderUniformValue.Number>(step.Uniforms["intensity"]).Value);
        Assert.Equal("#FF6600", Assert.IsType<ShaderUniformValue.Color>(step.Uniforms["color"]).Value);
        Assert.Equal([0.1m, 0.3m], Assert.IsType<ShaderUniformValue.Vector>(step.Uniforms["jitter"]).Values);
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsTrailSteps()
    {
        const string json = """
        {
          "id": "trail-pack",
          "presentation": {
            "animations": [
              {
                "id": "quick-slash",
                "root": {
                  "kind": "trail",
                  "origin": "projectileOrigin",
                  "destination": "targetCenter",
                  "color": "#88CCFF",
                  "widthPixels": 18,
                  "durationMs": 540,
                  "tailLength": 0.42,
                  "segmentCount": 7,
                  "layer": "between-actors"
                }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var step = Assert.IsType<TrailStep>(pack.Presentation.GetAnimation("quick-slash").Root);

        Assert.Equal(ActorAnchor.ProjectileOrigin, step.Origin);
        Assert.Equal(ActorAnchor.TargetCenter, step.Destination);
        Assert.Equal("#88CCFF", step.Color);
        Assert.Equal(18m, step.WidthPixels);
        Assert.Equal(540, step.DurationMs);
        Assert.Equal(0.42m, step.TailLength);
        Assert.Equal(7, step.SegmentCount);
        Assert.Equal("between-actors", step.Layer);
        Assert.Empty(step.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void JsonPackLoader_LoadsFlockAndRisingParticlePrimitives()
    {
        const string json = """
        {
          "id": "reference-particle-pack",
          "presentation": {
            "animations": [
              {
                "id": "particle-suite",
                "root": {
                  "kind": "sequence",
                  "steps": [
                    {
                      "kind": "projectileFlock",
                      "spriteKey": "icicle",
                      "origin": "projectileOrigin",
                      "destination": "targetCenter",
                      "count": 14,
                      "sizePixels": 30,
                      "spread": 70,
                      "launchWindowMs": 220,
                      "travelDurationMs": 780,
                      "easing": "cubicEaseIn",
                      "rotateAlongTrajectory": true,
                      "rotationOffsetDegrees": -90,
                      "rotationJitterDegrees": 18,
                      "seed": 3,
                      "layer": "effect"
                    },
                    {
                      "kind": "risingParticles",
                      "particleAssetId": "bubble",
                      "target": "targetCenter",
                      "count": 10,
                      "sizePixels": 13,
                      "spreadX": 70,
                      "riseDistance": 92,
                      "durationMs": 1050,
                      "staggerDelayMs": 55,
                      "color": "#B044C8",
                      "layer": "effect"
                    }
                  ]
                }
              }
            ],
            "assets": [
              { "id": "icicle", "path": "effects/icicle.png", "kind": "sprite" },
              { "id": "bubble", "path": "effects/bubble.png", "kind": "sprite" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var sequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("particle-suite").Root);

        var flock = Assert.IsType<ProjectileFlockStep>(sequence.Steps[0]);
        Assert.Equal("icicle", flock.SpriteKey);
        Assert.Equal(14, flock.Count);
        Assert.Equal(70m, flock.Spread);
        Assert.Equal(220, flock.LaunchWindowMs);
        Assert.Equal(780, flock.TravelDurationMs);
        Assert.True(flock.RotateAlongTrajectory);
        Assert.Equal(-90m, flock.RotationOffsetDegrees);
        Assert.Equal(18m, flock.RotationJitterDegrees);
        Assert.Equal(3m, flock.Seed);

        var bubbles = Assert.IsType<RisingParticlesStep>(sequence.Steps[1]);
        Assert.Equal("bubble", bubbles.ParticleAssetId);
        Assert.Equal(ActorAnchor.TargetCenter, bubbles.Target);
        Assert.Equal(10, bubbles.Count);
        Assert.Equal(92m, bubbles.RiseDistance);
        Assert.Equal("#B044C8", bubbles.Color);

        Assert.Equal(["icicle", "bubble"], sequence.ReferencedAssetIds());
        pack.Presentation.Validate();
    }

    [Fact]
    public void ContentPackValidator_StrictModeReportsMissingTokenOverlayReferences()
    {
        const string json = """
        {
          "id": "missing-overlay-token",
          "presentation": {
            "animations": [
              {
                "id": "bad-overlay",
                "root": {
                  "kind": "showTokenOverlay",
                  "tokenId": "missing-token",
                  "overlayAssetId": "burning-aura",
                  "target": "targetCenter"
                }
              }
            ],
            "assets": [
              { "id": "burning-aura", "path": "overlays/burning-aura.gif", "kind": "animatedSprite" }
            ]
          }
        }
        """;

        var result = ContentPackValidator.ValidateStrict(ContentPackLoader.LoadJson(json));

        Assert.Contains(result.Issues, HasIssue("missing-token", "presentation.animations.bad-overlay.tokenRefs[0]"));
    }

    [Fact]
    public void ContentPackValidator_StrictModeReportsMissingVisualAttachmentReferences()
    {
        const string json = """
        {
          "id": "bad-attachment-pack",
          "presentation": {
            "visualAttachments": [
              {
                "id": "missing-aura",
                "tokenId": "missing-token",
                "scope": "combatant",
                "visual": {
                  "kind": "asset",
                  "assetId": "missing-asset"
                }
              },
              {
                "id": "missing-animation-aura",
                "tokenId": "missing-token",
                "scope": "combatant",
                "visual": {
                  "kind": "animation",
                  "animationId": "missing-animation"
                }
              }
            ]
          }
        }
        """;

        var result = ContentPackValidator.ValidateStrict(ContentPackLoader.LoadJson(json));

        Assert.Contains(result.Issues, HasIssue("missing-asset", "presentation.visualAttachments.missing-aura.assetRef"));
        Assert.Contains(result.Issues, HasIssue("missing-animation", "presentation.visualAttachments.missing-animation-aura.animationRef"));
        Assert.Contains(result.Issues, HasIssue("missing-token", "presentation.visualAttachments.missing-aura.tokenRef"));
    }

    [Fact]
    public void ContentPackValidator_AuthoringModeReportsUnresolvedPartialReferencesAsWarnings()
    {
        const string json = """
        {
          "id": "partial-authoring-pack",
          "ruleset": {
            "combatants": [
              {
                "id": "draft-fighter",
                "stats": { "health": 100, "attack": 30, "defense": 20, "speed": 15 },
                "techniquePoolIds": [ "future-technique" ]
              }
            ]
          }
        }
        """;
        var pack = ContentPackLoader.LoadJson(json);

        var authoring = ContentPackValidator.ValidateAuthoring(pack);
        var strict = ContentPackValidator.ValidateStrict(pack);

        Assert.True(authoring.IsValid);
        var warning = Assert.Single(authoring.Issues);
        Assert.Equal(ContentPackValidationSeverity.Warning, warning.Severity);
        Assert.Equal("missing-technique", warning.Code);
        Assert.Equal("ruleset.combatants.draft-fighter.techniquePoolIds[0]", warning.Path);

        var strictIssue = Assert.Single(strict.Issues);
        Assert.Equal(ContentPackValidationSeverity.Error, strictIssue.Severity);
        Assert.Equal(warning.Code, strictIssue.Code);
        Assert.Equal(warning.Path, strictIssue.Path);
    }

    [Fact]
    public void ContentPackValidator_AuthoringModeReportsMissingPackDependenciesAsWarnings()
    {
        const string json = """
        {
          "id": "roster-pack",
          "dependencies": [
            { "id": "rules-core", "minVersion": "1.1.0" }
          ]
        }
        """;

        var result = ContentPackValidator.ValidateAuthoring(ContentPackLoader.LoadJson(json));

        Assert.True(result.IsValid);
        var warning = Assert.Single(result.Issues);
        Assert.Equal(ContentPackValidationSeverity.Warning, warning.Severity);
        Assert.Equal("missing-dependency", warning.Code);
        Assert.Equal("dependencies.rules-core", warning.Path);
    }

    [Fact]
    public void ContentPackValidator_AuthoringModeReportsUnknownAiHintRolesAndWeights()
    {
        const string json = """
        {
          "id": "bad-ai-hints",
          "ruleset": {
            "techniques": [
              {
                "id": "calm",
                "categoryId": "status",
                "power": 0,
                "aiHints": {
                  "roles": [ "setup", "scripted" ],
                  "weights": { "base": 4, "sourceCombo": 20 }
                }
              }
            ]
          }
        }
        """;

        var result = ContentPackValidator.ValidateAuthoring(ContentPackLoader.LoadJson(json));

        Assert.Contains(result.Issues, HasWarning("unknown-ai-hint-role", "ruleset.techniques.calm.aiHints.roles[1]"));
        Assert.Contains(result.Issues, HasWarning("unknown-ai-hint-weight", "ruleset.techniques.calm.aiHints.weights.sourceCombo"));
    }

    [Fact]
    public void ContentPackValidator_AuthoringModeSuggestsHintsForStrategicTechniqueCandidates()
    {
        const string json = """
        {
          "id": "candidate-ai-hints",
          "ruleset": {
            "tokens": [
              { "id": "screen", "scope": "side" }
            ],
            "techniques": [
              {
                "id": "raise-screen",
                "categoryId": "status",
                "power": 0,
                "targeting": "self",
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "userSide", "tokenId": "screen", "duration": 5 }
                ]
              }
            ]
          }
        }
        """;

        var result = ContentPackValidator.ValidateAuthoring(ContentPackLoader.LoadJson(json));

        Assert.Contains(result.Issues, HasWarning("candidate-ai-hint", "ruleset.techniques.raise-screen.aiHints"));
    }

    [Fact]
    public void ContentPackValidator_AuthoringModeReportsAiHintCoverageAndRedundantRoles()
    {
        const string json = """
        {
          "id": "ai-hint-coverage",
          "ruleset": {
            "techniques": [
              {
                "id": "plain-hit",
                "categoryId": "physical",
                "power": 30
              },
              {
                "id": "fake-hazard",
                "categoryId": "status",
                "power": 0,
                "aiHints": {
                  "roles": [ "hazard" ],
                  "weights": { "base": 8 }
                }
              }
            ]
          }
        }
        """;

        var result = ContentPackValidator.ValidateAuthoring(ContentPackLoader.LoadJson(json));

        Assert.Contains(result.Issues, HasInfo("ai-hint-coverage", "ruleset.techniques.aiHints"));
        Assert.Contains(result.Issues, HasWarning("redundant-ai-hint-role", "ruleset.techniques.fake-hazard.aiHints.roles[0]"));
    }

    [Fact]
    public void ContentPackValidator_StrictModeReportsMissingResourceFallbackTechnique()
    {
        const string json = """
        {
          "id": "missing-resource-fallback",
          "ruleset": {
            "resourceExhaustion": {
              "fallbackTechniqueId": "not-loaded-yet"
            }
          }
        }
        """;

        var result = ContentPackValidator.ValidateStrict(ContentPackLoader.LoadJson(json));

        Assert.Contains(result.Issues, HasIssue("missing-technique", "ruleset.resourceExhaustion.fallbackTechniqueId"));
    }

    [Fact]
    public void JsonPackLoader_LoadsTraitSlotsAndSlotEffects()
    {
        const string json = """
        {
          "id": "slot-pack",
          "ruleset": {
            "id": "slot-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack" },
              "defenseByCategory": { "physical": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [
              { "id": "passive", "displayNames": { "en": "Passive" }, "tags": [ "passive" ] },
              { "id": "equipment", "displayNames": { "en": "Equipment" }, "tags": [ "equipment" ] }
            ],
            "tokens": [
              { "id": "burn", "scope": "combatant", "tags": [ "major-status" ] }
            ],
            "traits": [
              {
                "id": "purge-charm",
                "slotId": "equipment",
                "effects": [
                  { "phase": "endRound", "kind": "activateTrait", "target": "sourceOwner" },
                  { "phase": "endRound", "kind": "clearTokensByTag", "target": "sourceOwner", "tokenTag": "major-status" },
                  { "phase": "endRound", "kind": "clearTraitSlot", "target": "sourceOwner", "traitSlotId": "equipment" }
                ]
              }
            ],
            "techniques": [
              { "id": "jab", "categoryId": "melee", "power": 40 }
            ],
            "combatants": [
              {
                "id": "fighter",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 50, "defense": 40, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "traitsBySlot": { "equipment": "purge-charm" }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);

        Assert.Equal("Equipment", pack.Ruleset.GetTraitSlot("equipment").GetDisplayName("en"));
        Assert.Contains(pack.Ruleset.GetTraitSlot("equipment").Tags, tag => tag == "equipment");
        var trait = Assert.Single(pack.Ruleset.Traits, t => t.Id == "purge-charm");
        Assert.Contains(trait.Effects, effect => effect.Kind == AtomKind.ActivateTrait);
        Assert.Contains(trait.Effects, effect =>
            effect.Kind == AtomKind.ClearTokensByTag &&
            effect.TokenTag == "major-status");
        Assert.Contains(trait.Effects, effect =>
            effect.Kind == AtomKind.ClearTraitSlot &&
            effect.TraitSlotId == "equipment");
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void ContentPackValidator_StrictModeReportsTraitSlotMismatches()
    {
        const string json = """
        {
          "id": "invalid-slots",
          "ruleset": {
            "id": "invalid-slots",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack" },
              "defenseByCategory": { "physical": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [
              { "id": "passive" },
              { "id": "equipment" }
            ],
            "traits": [
              { "id": "shock-skin", "slotId": "passive" },
              { "id": "orphan", "slotId": "missing-slot" }
            ],
            "techniques": [
              { "id": "jab", "categoryId": "melee", "power": 40 }
            ],
            "combatants": [
              {
                "id": "fighter",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 50, "defense": 40, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "traitsBySlot": {
                  "equipment": "shock-skin",
                  "unknown-slot": "shock-skin"
                }
              }
            ]
          }
        }
        """;

        var result = ContentPackValidator.ValidateStrict(ContentPackLoader.LoadJson(json));

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, HasIssue("missing-trait-slot", "ruleset.traits.orphan.slotId"));
        Assert.Contains(result.Issues, HasIssue("trait-slot-mismatch", "ruleset.combatants.fighter.traitsBySlot.equipment"));
        Assert.Contains(result.Issues, HasIssue("missing-trait-slot", "ruleset.combatants.fighter.traitsBySlot.unknown-slot"));
    }

    [Fact]
    public void JsonPackLoader_AllowsCombatantTechniqueReferencesFromFuturePacks()
    {
        const string json = """
        {
          "id": "roster-pack",
          "ruleset": {
            "id": "roster-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack" },
              "defenseByCategory": { "physical": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "combatants": [
              {
                "id": "roster-entry",
                "displayName": "Roster Entry",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 50, "defense": 40, "speed": 90 },
                "techniqueIds": [ "not-loaded-yet" ],
                "techniquePoolIds": [ "not-loaded-yet", "future-technique" ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var archetype = pack.Ruleset.GetCombatantArchetype("roster-entry");

        Assert.Equal(["not-loaded-yet"], archetype.TechniqueIds);
        Assert.Equal(["not-loaded-yet", "future-technique"], archetype.TechniquePoolIds);
    }

    [Fact]
    public void JsonPackLoader_LoadsStatusEffectPrimitives()
    {
        const string json = """
        {
          "id": "status-pack",
          "ruleset": {
            "id": "status-rules",
            "tokens": [
              {
                "id": "burn",
                "scope": "combatant",
                "tags": [ "major-status" ],
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 0.5,
                    "detailId": "burn.physical-damage",
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsUser" },
                        { "kind": "techniqueCategoryIs", "categories": [ "physical" ] }
                      ]
                    }
                  },
                  {
                    "phase": "endRound",
                    "kind": "dealDamage",
                    "target": "sourceOwner",
                    "amount": {
                      "kind": "divide",
                      "left": { "kind": "maxHealth", "actor": "sourceOwner" },
                      "right": 16
                    },
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              },
              {
                "id": "freeze",
                "scope": "combatant",
                "tags": [ "major-status" ],
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "clearToken",
                    "target": "user",
                    "tokenId": "freeze",
                    "chancePercent": 20,
                    "when": { "kind": "actorHasTokenTag", "actor": "user", "tag": "major-status" }
                  }
                ]
              },
              {
                "id": "confusion",
                "scope": "combatant",
                "tags": [ "volatile" ],
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "damageAndFailAction",
                    "target": "user",
                    "amount": {
                      "kind": "divide",
                      "left": { "kind": "maxHealth", "actor": "user" },
                      "right": 8
                    },
                    "detailId": "confusion",
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              },
              {
                "id": "leech-seed",
                "scope": "combatant",
                "tags": [ "volatile" ],
                "effects": [
                  {
                    "phase": "endRound",
                    "kind": "heal",
                    "target": "tokenSource",
                    "amount": {
                      "kind": "divide",
                      "left": { "kind": "maxHealth", "actor": "sourceOwner" },
                      "right": 8
                    },
                    "when": { "kind": "sourceOwnerIsUser" }
                  }
                ]
              },
              {
                "id": "trapped",
                "scope": "combatant",
                "tags": [ "volatile" ],
                "effects": [
                  {
                    "phase": "beforeAction",
                    "kind": "failAction",
                    "detailId": "trapped",
                    "when": { "kind": "isSwitchAction" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "ember",
                "categoryId": "special",
                "power": 40,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "burn",
                    "chancePercent": 10,
                    "when": { "kind": "damageDealt" }
                  }
                ]
              },
              {
                "id": "drowse-dust",
                "categoryId": "status",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "freeze",
                    "duration": 3,
                    "when": { "kind": "actionHit" }
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var burn = pack.Ruleset.FindToken("burn")!;
        var freeze = pack.Ruleset.FindToken("freeze")!;
        var confusion = pack.Ruleset.FindToken("confusion")!;
        var leechSeed = pack.Ruleset.FindToken("leech-seed")!;
        var trapped = pack.Ruleset.FindToken("trapped")!;
        var ember = pack.Ruleset.GetTechnique("ember");
        var drowseDust = pack.Ruleset.GetTechnique("drowse-dust");

        Assert.Contains("major-status", burn.Tags);
        Assert.Contains(burn.Effects, effect =>
            effect.Kind == AtomKind.ModifyDamage &&
            effect.Amount!.Value == 0.5m &&
            effect.Guard!.Kind == GuardKind.All);
        Assert.Contains(burn.Effects, effect =>
            effect.Kind == AtomKind.DealDamage &&
            effect.Target == ActorSelector.SourceOwner &&
            effect.Guard!.Kind == GuardKind.SourceOwnerIsUser);
        Assert.Contains(freeze.Effects, effect =>
            effect.Kind == AtomKind.ClearToken &&
            effect.ChancePercent!.Value == 20 &&
            effect.Guard!.Kind == GuardKind.ActorHasTokenTag);
        Assert.Contains(confusion.Effects, effect =>
            effect.Kind == AtomKind.DamageAndFailAction &&
            effect.Target == ActorSelector.User &&
            effect.DetailId == "confusion");
        Assert.Contains(leechSeed.Effects, effect =>
            effect.Kind == AtomKind.Heal &&
            effect.Target == ActorSelector.TokenSource);
        Assert.Contains(trapped.Effects, effect =>
            effect.Kind == AtomKind.FailAction &&
            effect.Guard!.Kind == GuardKind.IsSwitchAction);
        Assert.Contains(ember.Effects, effect =>
            effect.Kind == AtomKind.ApplyToken &&
            effect.Guard!.Kind == GuardKind.DamageDealt);
        Assert.Contains(drowseDust.Effects, effect =>
            effect.Kind == AtomKind.ApplyToken &&
            effect.Guard!.Kind == GuardKind.ActionHit);
    }

    [Fact]
    public void JsonPackLoader_LoadsWeightedRandomHitCountFormulas()
    {
        const string json = """
        {
          "id": "multi-hit-pack",
          "ruleset": {
            "id": "multi-hit-rules",
            "techniques": [
              {
                "id": "scatter-sparks",
                "categoryId": "ranged",
                "power": 10,
                "effects": [
                  {
                    "phase": "determineHitCount",
                    "kind": "setHitCount",
                    "amount": {
                      "kind": "weightedRandom",
                      "choices": [
                        { "value": 2, "weight": 35 },
                        { "value": 3, "weight": 35 },
                        { "value": 4, "weight": 15 },
                        { "value": 5, "weight": 15 }
                      ]
                    }
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var effect = Assert.Single(pack.Ruleset.GetTechnique("scatter-sparks").Effects);

        Assert.Equal(AtomKind.SetHitCount, effect.Kind);
        Assert.Equal(FormulaKind.WeightedRandom, effect.Amount!.Kind);
        Assert.Equal(
            [new WeightedFormulaChoice(2, 35), new WeightedFormulaChoice(3, 35), new WeightedFormulaChoice(4, 15), new WeightedFormulaChoice(5, 15)],
            effect.Amount.Choices);
    }

    [Fact]
    public void JsonPackLoader_LoadsForceSwitchEffects()
    {
        const string json = """
        {
          "id": "force-switch-pack",
          "ruleset": {
            "id": "force-switch-rules",
            "techniques": [
              {
                "id": "drag-away",
                "categoryId": "utility",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "forceSwitch",
                    "target": "target"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var effect = Assert.Single(pack.Ruleset.GetTechnique("drag-away").Effects);

        Assert.Equal(AtomKind.ForceSwitch, effect.Kind);
        Assert.Equal(ActorSelector.Target, effect.Target);
        Assert.Equal(ForceSwitchReplacementPolicy.FirstLiving, effect.ReplacementPolicy);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void JsonPackLoader_LoadsForceSwitchReplacementPolicy()
    {
        const string json = """
        {
          "id": "force-switch-pack",
          "ruleset": {
            "id": "force-switch-rules",
            "techniques": [
              {
                "id": "drag-away",
                "categoryId": "utility",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "forceSwitch",
                    "target": "target",
                    "replacementPolicy": "randomLiving"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var effect = Assert.Single(pack.Ruleset.GetTechnique("drag-away").Effects);

        Assert.Equal(ForceSwitchReplacementPolicy.RandomLiving, effect.ReplacementPolicy);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void JsonPackLoader_LoadsTokenApplicationBlockers()
    {
        const string json = """
        {
          "id": "token-application-block-pack",
          "ruleset": {
            "id": "token-application-block-rules",
            "tokens": [
              {
                "id": "safeguard",
                "scope": "side",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "targetSide",
                    "tokenTag": "major-status"
                  }
                ]
              },
              { "id": "sleep", "scope": "combatant", "tags": [ "major-status" ] }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var token = Assert.Single(pack.Ruleset.Tokens, x => x.Id == "safeguard");
        var effect = Assert.Single(token.Effects);

        Assert.Equal(AtomKind.BlockTokenApplication, effect.Kind);
        Assert.Equal(ActorSelector.TargetSide, effect.Target);
        Assert.Equal("major-status", effect.TokenTag);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void ContentPackComposer_MergesRulesTechniqueRosterAndPresentationPacks()
    {
        var rulesPack = ContentPackLoader.LoadJson("""
        {
          "id": "rules-pack",
          "ruleset": {
            "id": "composed",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack" },
              "defenseByCategory": { "physical": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 }
          }
        }
        """);

        var techniquePack = ContentPackLoader.LoadJson("""
        {
          "id": "technique-pack",
          "ruleset": {
            "id": "composed",
            "techniques": [
              { "id": "jab", "displayName": "Jab", "categoryId": "physical", "power": 40 }
            ]
          }
        }
        """);

        var rosterPack = ContentPackLoader.LoadJson("""
        {
          "id": "roster-pack",
          "ruleset": {
            "id": "composed",
            "combatants": [
              {
                "id": "fighter",
                "displayName": "Fighter",
                "affinityIds": [ "neutral" ],
                "stats": { "hp": 100, "attack": 50, "defense": 40, "speed": 90 },
                "techniqueIds": [ "jab" ],
                "techniquePoolIds": [ "jab", "future-technique" ],
                "portraitAssetId": "fighter-front"
              }
            ]
          },
          "presentation": {
            "assets": [
              { "id": "fighter-front", "path": "../assets/fighter/front.png", "kind": "sprite" }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.Compose("composed-pack", rulesPack, techniquePack, rosterPack);

        Assert.Equal("jab", composed.Ruleset.GetTechnique("jab").Id);
        Assert.Equal("future-technique", composed.Ruleset.GetCombatantArchetype("fighter").TechniquePoolIds[1]);
        Assert.Contains(composed.Presentation.Assets, asset => asset.Id == "fighter-front");
    }

    [Fact]
    public void ContentPackValidator_StrictModeReportsUnresolvedComposedReferences()
    {
        var pack = ContentPackLoader.LoadJson("""
        {
          "id": "invalid-pack",
          "ruleset": {
            "id": "invalid",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "hp",
              "action": "speed",
              "offenseByCategory": { "physical": "attack" },
              "defenseByCategory": { "physical": "defense" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "tokens": [
              { "id": "known-token", "scope": "combatant" }
            ],
            "traits": [
              {
                "id": "volatile-trait",
                "slotId": "passive",
                "effects": [
                  { "phase": "switchIn", "kind": "applyToken", "target": "user", "tokenId": "missing-trait-token" }
                ]
              }
            ],
            "techniques": [
              {
                "id": "broken-technique",
                "affinityId": "missing-technique-affinity",
                "affinityOverrides": { "missing-override-affinity": 2.0 },
                "categoryId": "physical",
                "power": 40,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "missing-effect-token" },
                  { "phase": "beforeAction", "kind": "queueContinuation", "continuationTechniqueId": "missing-continuation", "detailId": "charge" },
                  { "phase": "beforeAction", "kind": "dealDamage", "amount": { "kind": "tokenStacks", "actor": "target", "tokenId": "missing-formula-token" } }
                ]
              }
            ],
            "combatants": [
              {
                "id": "broken-combatant",
                "affinityIds": [ "missing-combatant-affinity" ],
                "stats": { "hp": 100, "attack": 50, "defense": 40, "speed": 90 },
                "techniqueIds": [ "missing-active-technique" ],
                "techniquePoolIds": [ "missing-pool-technique" ],
                "traitsBySlot": { "passive": "missing-trait" },
                "portraitAssetId": "missing-portrait",
                "presets": [
                  {
                    "id": "broken-preset",
                    "techniqueIds": [],
                    "statProfileId": "missing-profile",
                    "individualValues": { "missing-individual-stat": 31 }
                  }
                ]
              }
            ]
          },
          "presentation": {
            "assets": []
          }
        }
        """);

        var result = ContentPackValidator.ValidateStrict(pack);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, HasIssue("missing-affinity", "ruleset.techniques.broken-technique.affinityId"));
        Assert.Contains(result.Issues, HasIssue("missing-affinity", "ruleset.techniques.broken-technique.affinityOverrides.missing-override-affinity"));
        Assert.Contains(result.Issues, HasIssue("missing-token", "ruleset.techniques.broken-technique.effects[0].tokenId"));
        Assert.Contains(result.Issues, HasIssue("missing-technique", "ruleset.techniques.broken-technique.effects[1].continuationTechniqueId"));
        Assert.Contains(result.Issues, HasIssue("missing-token", "ruleset.techniques.broken-technique.effects[2].amount.tokenId"));
        Assert.Contains(result.Issues, HasIssue("missing-affinity", "ruleset.combatants.broken-combatant.affinityIds[0]"));
        Assert.Contains(result.Issues, HasIssue("missing-technique", "ruleset.combatants.broken-combatant.techniqueIds[0]"));
        Assert.Contains(result.Issues, HasIssue("missing-technique", "ruleset.combatants.broken-combatant.techniquePoolIds[0]"));
        Assert.Contains(result.Issues, HasIssue("missing-trait", "ruleset.combatants.broken-combatant.traitsBySlot.passive"));
        Assert.Contains(result.Issues, HasIssue("missing-asset", "ruleset.combatants.broken-combatant.portraitAssetId"));
        Assert.Contains(result.Issues, HasIssue("missing-stat-profile", "ruleset.combatants.broken-combatant.presets[0].statProfileId"));
        Assert.Contains(result.Issues, HasIssue("missing-stat", "ruleset.combatants.broken-combatant.presets[0].individualValues.missing-individual-stat"));
        Assert.Contains(result.Issues, HasIssue("missing-token", "ruleset.traits.volatile-trait.effects[0].tokenId"));
    }

    [Fact]
    public void ContentPackValidator_StrictCollectionReportsMissingAndOutdatedPackDependencies()
    {
        var dependent = ContentPackLoader.LoadJson("""
        {
          "id": "roster-pack",
          "dependencies": [
            { "id": "rules-core", "minVersion": "2.0.0" },
            { "id": "missing-pack", "minVersion": "1.0.0" },
            { "id": "optional-missing-pack", "optional": true }
          ]
        }
        """);
        var rules = ContentPackLoader.LoadJson("""
        {
          "id": "rules-core",
          "version": "1.5.0"
        }
        """);

        var result = ContentPackValidator.ValidateStrict(dependent, rules);

        Assert.Contains(result.Issues, HasIssue("outdated-dependency", "dependencies.rules-core.minVersion"));
        Assert.Contains(result.Issues, HasIssue("missing-dependency", "dependencies.missing-pack"));
        Assert.DoesNotContain(result.Issues, issue => issue.Code == "missing-dependency" && issue.Path == "dependencies.optional-missing-pack");
    }

    [Fact]
    public void ContentPackComposer_ComposeStrictRejectsUnsatisfiedPackDependencies()
    {
        var pack = ContentPackLoader.LoadJson("""
        {
          "id": "roster-pack",
          "dependencies": [
            { "id": "rules-core", "minVersion": "1.0.0" }
          ]
        }
        """);

        var exception = Assert.Throws<ContentValidationException>(() => ContentPackComposer.ComposeStrict("composed-pack", pack));

        Assert.Contains("missing-dependency", exception.Message);
        Assert.Contains("rules-core", exception.Message);
    }

    [Fact]
    public void JsonPackLoader_AndComposer_LoadAndPreserveEligibilityAndBenchTickingFlags()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base-eligibility",
          "ruleset": {
            "traitSlots": [
              { "id": "passive" }
            ],
            "tokens": [
              { "id": "active-only-token", "scope": "combatant" },
              {
                "id": "bench-tick-token",
                "scope": "combatant",
                "tickWhileBenched": true,
                "effects": [
                  {
                    "phase": "endRound",
                    "kind": "heal",
                    "target": "user",
                    "amount": 5,
                    "triggerWhileBenched": true
                  }
                ]
              }
            ],
            "traits": [
              {
                "id": "aftermath-trait",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "afterHit",
                    "kind": "dealDamage",
                    "target": "user",
                    "amount": 10,
                    "triggerWhileDefeated": true
                  },
                  {
                    "phase": "endRound",
                    "kind": "activateTrait",
                    "triggerWhileBenched": true,
                    "triggerWhileDefeated": true
                  },
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "amount": 1.2,
                    "detailId": "default-flags"
                  }
                ]
              }
            ]
          }
        }
        """);

        var overlayPack = ContentPackLoader.LoadJson("""
        {
          "id": "overlay-eligibility",
          "ruleset": {
            "tokens": [
              {
                "id": "overlay-bench-token",
                "scope": "combatant",
                "tickWhileBenched": true
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("composed-eligibility", basePack, overlayPack);

        Assert.False(composed.Ruleset.FindToken("active-only-token")!.TickWhileBenched);
        var benchTickToken = composed.Ruleset.FindToken("bench-tick-token")!;
        Assert.True(benchTickToken.TickWhileBenched);
        Assert.True(benchTickToken.Effects[0].TriggerWhileBenched);
        Assert.False(benchTickToken.Effects[0].TriggerWhileDefeated);

        Assert.True(composed.Ruleset.FindToken("overlay-bench-token")!.TickWhileBenched);

        var aftermathTrait = composed.Ruleset.FindTrait("aftermath-trait")!;
        Assert.False(aftermathTrait.Effects[0].TriggerWhileBenched);
        Assert.True(aftermathTrait.Effects[0].TriggerWhileDefeated);
        Assert.True(aftermathTrait.Effects[1].TriggerWhileBenched);
        Assert.True(aftermathTrait.Effects[1].TriggerWhileDefeated);
        Assert.False(aftermathTrait.Effects[2].TriggerWhileBenched);
        Assert.False(aftermathTrait.Effects[2].TriggerWhileDefeated);
    }

    [Fact]
    public void JsonPackLoader_LoadsSwitchOutCleanupPolicyClearOnSwitchOutAndResetStatStagesAtom()
    {
        var explicitPack = ContentPackLoader.LoadJson("""
        {
          "id": "switch-cleanup-pack",
          "ruleset": {
            "id": "switch-cleanup-rules",
            "switchOutCleanup": {
              "resetStatStages": false,
              "clearMarkedTokens": true
            },
            "tokens": [
              {
                "id": "volatile-hex",
                "scope": "combatant",
                "clearOnSwitchOut": true
              },
              {
                "id": "persistent-mark",
                "scope": "combatant"
              }
            ],
            "techniques": [
              {
                "id": "clear-aura",
                "displayName": "Clear Aura",
                "categoryId": "utility",
                "power": 0,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "resetStatStages",
                    "target": "target"
                  }
                ]
              }
            ]
          }
        }
        """);

        Assert.False(explicitPack.Ruleset.SwitchOutCleanup.ResetStatStages);
        Assert.True(explicitPack.Ruleset.SwitchOutCleanup.ClearMarkedTokens);
        Assert.True(explicitPack.Ruleset.FindToken("volatile-hex")!.ClearOnSwitchOut);
        Assert.False(explicitPack.Ruleset.FindToken("persistent-mark")!.ClearOnSwitchOut);

        var clearAura = explicitPack.Ruleset.GetTechnique("clear-aura");
        var resetEffect = Assert.Single(clearAura.Effects);
        Assert.Equal(EffectPhase.AfterAction, resetEffect.Phase);
        Assert.Equal(AtomKind.ResetStatStages, resetEffect.Kind);
        Assert.Equal(ActorSelector.Target, resetEffect.Target);
        Assert.True(ContentPackValidator.ValidateStrict(explicitPack).IsValid);

        var defaultPack = ContentPackLoader.LoadJson("""
        {
          "id": "default-switch-cleanup-pack",
          "ruleset": {
            "id": "default-switch-cleanup-rules"
          }
        }
        """);

        Assert.Equal(SwitchOutCleanupPolicy.Default, defaultPack.Ruleset.SwitchOutCleanup);
        Assert.True(defaultPack.Ruleset.SwitchOutCleanup.ResetStatStages);
        Assert.True(defaultPack.Ruleset.SwitchOutCleanup.ClearMarkedTokens);

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson("""
        {
          "id": "invalid-switch-cleanup-shape",
          "ruleset": {
            "switchOutCleanup": "invalid"
          }
        }
        """));
    }

    [Fact]
    public void ContentPackComposer_PreservesLastExplicitSwitchOutCleanupPolicyAcrossPartialPacks()
    {
        var baseRulesPack = ContentPackLoader.LoadJson("""
        {
          "id": "base-rules",
          "ruleset": {
            "id": "base",
            "switchOutCleanup": {
              "resetStatStages": false,
              "clearMarkedTokens": false
            }
          }
        }
        """);

        var rosterOverlayPack = ContentPackLoader.LoadJson("""
        {
          "id": "roster-overlay",
          "ruleset": {
            "tokens": [
              { "id": "volatile-hex", "scope": "combatant", "clearOnSwitchOut": true }
            ]
          }
        }
        """);

        var explicitOverridePack = ContentPackLoader.LoadJson("""
        {
          "id": "policy-override",
          "dependencies": [
            { "id": "preserved" }
          ],
          "ruleset": {
            "switchOutCleanup": {
              "resetStatStages": true,
              "clearMarkedTokens": true
            }
          }
        }
        """);

        var defaultOnlyPack = ContentPackLoader.LoadJson("""
        {
          "id": "default-only",
          "ruleset": {}
        }
        """);

        var composedPreserved = ContentPackComposer.Compose("preserved", baseRulesPack, rosterOverlayPack);
        Assert.False(composedPreserved.Ruleset.SwitchOutCleanup.ResetStatStages);
        Assert.False(composedPreserved.Ruleset.SwitchOutCleanup.ClearMarkedTokens);
        Assert.True(composedPreserved.Ruleset.FindToken("volatile-hex")!.ClearOnSwitchOut);

        var composedOverridden = ContentPackComposer.Compose("overridden", composedPreserved, explicitOverridePack, rosterOverlayPack);
        Assert.True(composedOverridden.Ruleset.SwitchOutCleanup.ResetStatStages);
        Assert.True(composedOverridden.Ruleset.SwitchOutCleanup.ClearMarkedTokens);

        var composedDefault = ContentPackComposer.Compose("defaults", defaultOnlyPack, rosterOverlayPack);
        Assert.Equal(SwitchOutCleanupPolicy.Default, composedDefault.Ruleset.SwitchOutCleanup);
    }

    [Fact]
    public void ContentPackValidator_RejectsClearOnSwitchOutOnNonCombatantTokens_AndFlagsResetStatStagesAsAiHintCandidate()
    {
        var invalidPack = ContentPackLoader.LoadJson("""
        {
          "id": "invalid-switch-cleanup-pack",
          "ruleset": {
            "id": "invalid-switch-cleanup-rules",
            "tokens": [
              { "id": "side-hazard", "scope": "side", "clearOnSwitchOut": true },
              { "id": "field-storm", "scope": "field", "clearOnSwitchOut": true },
              { "id": "battle-flag", "scope": "battle", "clearOnSwitchOut": true },
              { "id": "volatile-mark", "scope": "combatant", "clearOnSwitchOut": true }
            ],
            "techniques": [
              {
                "id": "clear-aura",
                "displayName": "Clear Aura",
                "categoryId": "utility",
                "power": 0,
                "effects": [
                  { "phase": "afterAction", "kind": "resetStatStages", "target": "target" }
                ]
              }
            ]
          }
        }
        """);

        var strictResult = ContentPackValidator.ValidateStrict(invalidPack);
        Assert.False(strictResult.IsValid);
        Assert.Contains(strictResult.Issues, HasIssue("invalid-token-switch-cleanup", "ruleset.tokens.side-hazard.clearOnSwitchOut"));
        Assert.Contains(strictResult.Issues, HasIssue("invalid-token-switch-cleanup", "ruleset.tokens.field-storm.clearOnSwitchOut"));
        Assert.Contains(strictResult.Issues, HasIssue("invalid-token-switch-cleanup", "ruleset.tokens.battle-flag.clearOnSwitchOut"));
        Assert.DoesNotContain(strictResult.Issues, issue => issue.Path == "ruleset.tokens.volatile-mark.clearOnSwitchOut");

        var authoringResult = ContentPackValidator.ValidateAuthoring(invalidPack);
        Assert.False(authoringResult.IsValid);
        Assert.Contains(authoringResult.Issues, HasIssue("invalid-token-switch-cleanup", "ruleset.tokens.side-hazard.clearOnSwitchOut"));
        Assert.Contains(authoringResult.Issues, HasWarning("candidate-ai-hint", "ruleset.techniques.clear-aura.aiHints"));
    }

    [Fact]
    public void JsonPackLoader_AndComposer_LoadAndPreserveCriticalPolicyDamageVarianceAndAffinityImmunity()
    {
        var rulesPack = ContentPackLoader.LoadJson("""
        {
          "id": "damage-policy-rules-pack",
          "ruleset": {
            "id": "damage-policy-rules",
            "affinities": [
              { "id": "spark" },
              { "id": "earth" }
            ],
            "affinityChart": {
              "spark": { "earth": 0 }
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
            }
          }
        }
        """);

        var techniquesPack = ContentPackLoader.LoadJson("""
        {
          "id": "damage-policy-techniques-pack",
          "ruleset": {
            "techniques": [
              {
                "id": "static-jolt",
                "affinityId": "spark",
                "categoryId": "utility",
                "power": 0,
                "checkAffinityImmunity": true
              },
              {
                "id": "plain-boost",
                "categoryId": "utility",
                "power": 0
              }
            ]
          }
        }
        """);

        var composed = ContentPackComposer.ComposeStrict("composed-damage-policy", rulesPack, techniquesPack);
        var model = composed.Ruleset.DamageModel;

        Assert.Equal(0, model.DefaultCriticalStage);
        Assert.Equal([4, 12, 50, 100], model.CriticalStageChances);
        Assert.True(model.CriticalIgnoresUnfavorableStages);
        Assert.Equal(0.85m, model.RandomDamageMin);
        Assert.Equal(1.00m, model.RandomDamageMax);
        Assert.True(composed.Ruleset.GetTechnique("static-jolt").CheckAffinityImmunity);
        Assert.False(composed.Ruleset.GetTechnique("plain-boost").CheckAffinityImmunity);

        var defaultPack = ContentPackLoader.LoadJson("""
        {
          "id": "default-damage-policy-pack",
          "ruleset": {
            "damageModel": {
              "kind": "powerPlusStatDelta",
              "defaultCriticalStage": null,
              "criticalStageChances": null,
              "randomDamageMin": null,
              "randomDamageMax": null
            }
          }
        }
        """);

        Assert.Equal(DamageModel.PowerPlusStatDelta(), defaultPack.Ruleset.DamageModel);
        Assert.Equal(-1, defaultPack.Ruleset.DamageModel.DefaultCriticalStage);
        Assert.Equal([4, 12, 50, 100], defaultPack.Ruleset.DamageModel.CriticalStageChances);
        Assert.False(defaultPack.Ruleset.DamageModel.CriticalIgnoresUnfavorableStages);
        Assert.Null(defaultPack.Ruleset.DamageModel.RandomDamageMin);
        Assert.Null(defaultPack.Ruleset.DamageModel.RandomDamageMax);
    }

    [Theory]
    [InlineData(""" "not-an-object" """)]
    [InlineData("""{ "kind": "powerPlusStatDelta", "defaultCriticalStage": 1.5 }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "defaultCriticalStage": "zero" }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "criticalStageChances": "not-an-array" }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "criticalStageChances": 42 }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "criticalStageChances": {} }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "criticalStageChances": [4, 12.5] }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "criticalStageChances": [-1, 50] }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "criticalStageChances": [4, 101] }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "randomDamageMin": 0.85 }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "randomDamageMax": 1.00 }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "randomDamageMin": -0.1, "randomDamageMax": 1.00 }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "randomDamageMin": 0.85, "randomDamageMax": -0.1 }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "randomDamageMin": 1.05, "randomDamageMax": 0.85 }""")]
    [InlineData("""{ "kind": "powerPlusStatDelta", "randomDamageMin": "0.85", "randomDamageMax": 1.00 }""")]
    public void JsonPackLoader_RejectsInvalidCriticalStageChancesAndDamageVariance(string damageModelJson)
    {
        var json = $$"""
        {
          "id": "invalid-damage-model-pack",
          "ruleset": {
            "damageModel": {{damageModelJson}}
          }
        }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));
    }

    [Fact]
    public void ContentPackValidator_RejectsInvalidConstructedDamageModelsInStrictAndAuthoringModes()
    {
        var outOfRangeCritPack = new ContentPackDefinition(
            "bad-crit-chances",
            new RulesetDefinition(
                "bad-crit-chances",
                damageModel: DamageModel.PowerPlusStatDelta() with { CriticalStageChances = [-5, 50, 105] }),
            new PresentationDefinition([], [], []),
            "hash-1");

        var critStrict = ContentPackValidator.ValidateStrict(outOfRangeCritPack);
        Assert.False(critStrict.IsValid);
        Assert.Contains(critStrict.Issues, HasIssue("invalid-critical-stage-chance", "ruleset.damageModel.criticalStageChances[0]"));
        Assert.Contains(critStrict.Issues, HasIssue("invalid-critical-stage-chance", "ruleset.damageModel.criticalStageChances[2]"));
        Assert.False(ContentPackValidator.ValidateAuthoring(outOfRangeCritPack).IsValid);

        var partialVariancePack = new ContentPackDefinition(
            "partial-variance",
            new RulesetDefinition(
                "partial-variance",
                damageModel: DamageModel.PowerPlusStatDelta() with { RandomDamageMin = 0.85m }),
            new PresentationDefinition([], [], []),
            "hash-2");

        var partialStrict = ContentPackValidator.ValidateStrict(partialVariancePack);
        Assert.False(partialStrict.IsValid);
        Assert.Contains(partialStrict.Issues, HasIssue("invalid-damage-variance", "ruleset.damageModel.randomDamageMax"));

        var invertedVariancePack = new ContentPackDefinition(
            "inverted-variance",
            new RulesetDefinition(
                "inverted-variance",
                damageModel: DamageModel.PowerPlusStatDelta() with { RandomDamageMin = 1.1m, RandomDamageMax = 0.9m }),
            new PresentationDefinition([], [], []),
            "hash-3");

        var invertedStrict = ContentPackValidator.ValidateStrict(invertedVariancePack);
        Assert.False(invertedStrict.IsValid);
        Assert.Contains(invertedStrict.Issues, HasIssue("invalid-damage-variance", "ruleset.damageModel.randomDamageMin"));

        var negativeVariancePack = new ContentPackDefinition(
            "negative-variance",
            new RulesetDefinition(
                "negative-variance",
                damageModel: DamageModel.PowerPlusStatDelta() with { RandomDamageMin = -0.2m, RandomDamageMax = -0.1m }),
            new PresentationDefinition([], [], []),
            "hash-4");

        var negativeStrict = ContentPackValidator.ValidateStrict(negativeVariancePack);
        Assert.False(negativeStrict.IsValid);
        Assert.Contains(negativeStrict.Issues, HasIssue("invalid-damage-variance", "ruleset.damageModel.randomDamageMin"));
        Assert.Contains(negativeStrict.Issues, HasIssue("invalid-damage-variance", "ruleset.damageModel.randomDamageMax"));
    }

    private static Predicate<ContentPackValidationIssue> HasIssue(string code, string path)
    {
        return issue => issue.Severity == ContentPackValidationSeverity.Error
                        && issue.Code == code
                        && issue.Path == path;
    }

    private static T? StepProperty<T>(AnimationStep step, string propertyName)
    {
        var property = step.GetType().GetProperty(propertyName)
                       ?? throw new InvalidOperationException($"Step property '{propertyName}' was not found.");
        return (T?)property.GetValue(step);
    }

    private static Predicate<ContentPackValidationIssue> HasWarning(string code, string path)
    {
        return issue => issue.Severity == ContentPackValidationSeverity.Warning
                        && issue.Code == code
                        && issue.Path == path;
    }

    private static Predicate<ContentPackValidationIssue> HasInfo(string code, string path)
    {
        return issue => issue.Severity == ContentPackValidationSeverity.Info
                        && issue.Code == code
                        && issue.Path == path;
    }
}
