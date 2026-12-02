using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Content;

public static class ContentPackLoader
{
    public static ContentPackDefinition LoadFile(string path)
    {
        return LoadJson(File.ReadAllText(path));
    }

    public static ContentPackDefinition LoadDirectory(string directory)
    {
        return LoadFile(Path.Combine(directory, "pack.json"));
    }

    public static ContentPackDefinition LoadJson(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = doc.RootElement;
        var packId = RequiredString(root, "id");
        var declaredPolicies = RulesetPolicyFlags.None;
        var ruleset = root.TryGetProperty("ruleset", out var rulesetElement) && rulesetElement.ValueKind != JsonValueKind.Null
            ? LoadRuleset(rulesetElement, packId, out declaredPolicies)
            : new RulesetDefinition(packId);
        var presentation = root.TryGetProperty("presentation", out var presentationElement)
            ? LoadPresentation(presentationElement)
            : new PresentationDefinition([], [], []);

        return new ContentPackDefinition(
            packId,
            ruleset,
            presentation,
            ComputeHash(json),
            OptionalString(root, "version") ?? "0.0.0",
            OptionalArray(root, "dependencies").Select(LoadDependency).ToArray())
        {
            DeclaredRulesetPolicies = declaredPolicies,
        };
    }

    private static PackDependencyDefinition LoadDependency(JsonElement element)
    {
        return new PackDependencyDefinition(
            RequiredString(element, "id"),
            OptionalString(element, "minVersion"),
            OptionalBool(element, "optional", false));
    }

    private static RulesetDefinition LoadRuleset(
        JsonElement element,
        string fallbackId,
        out RulesetPolicyFlags declaredPolicies)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException("Pack property 'ruleset' must be an object.");
        }

        var affinities = OptionalArray(element, "affinities")
            .Select(a => new AffinityDefinition(RequiredString(a, "id"), OptionalStringArray(a, "tags"))
            {
                DisplayNames = ReadDisplayNames(a),
            })
            .ToArray();

        var chart = new AffinityChart(ReadNestedDecimalMap(OptionalObject(element, "affinityChart")));
        declaredPolicies = RulesetPolicyFlags.None;

        var statSchema = StatSchema.Default;
        if (TryGetPolicyObject(element, "statSchema", out var statSchemaElement))
        {
            statSchema = LoadStatSchema(statSchemaElement);
            declaredPolicies |= RulesetPolicyFlags.StatSchema;
        }

        var damage = DamageModel.PowerPlusStatDelta();
        if (TryGetPolicyObject(element, "damageModel", out var damageElement))
        {
            damage = LoadDamageModel(damageElement);
            declaredPolicies |= RulesetPolicyFlags.DamageModel;
        }

        var resourceExhaustion = new ResourceExhaustionPolicy();
        if (TryGetPolicyObject(element, "resourceExhaustion", out var resourceExhaustionElement))
        {
            resourceExhaustion = LoadResourceExhaustionPolicy(resourceExhaustionElement);
            declaredPolicies |= RulesetPolicyFlags.ResourceExhaustion;
        }

        SwitchOutCleanupPolicy? switchOutCleanup = null;
        if (TryGetPolicyObject(element, "switchOutCleanup", out var switchOutCleanupElement))
        {
            switchOutCleanup = LoadSwitchOutCleanupPolicy(switchOutCleanupElement);
            declaredPolicies |= RulesetPolicyFlags.SwitchOutCleanup;
        }

        StatDerivationDefinition? statDerivation = null;
        if (TryGetPolicyObject(element, "statDerivation", out var derivationElement))
        {
            statDerivation = LoadStatDerivation(derivationElement);
            declaredPolicies |= RulesetPolicyFlags.StatDerivation;
        }

        var statProfiles = OptionalArray(element, "statProfiles").Select(LoadStatProfile).ToArray();
        var traitSlots = OptionalArray(element, "traitSlots").Select(LoadTraitSlot).ToArray();
        var tokens = OptionalArray(element, "tokens").Select(LoadToken).ToArray();
        var traits = OptionalArray(element, "traits").Select(LoadTrait).ToArray();
        var techniques = OptionalArray(element, "techniques").Select(LoadTechnique).ToArray();
        var combatants = OptionalArray(element, "combatants").Select(LoadCombatantArchetype).ToArray();

        var ruleset = new RulesetDefinition(
            OptionalString(element, "id") ?? fallbackId,
            affinities,
            chart,
            statSchema,
            damage,
            statDerivation,
            statProfiles,
            traitSlots,
            tokens,
            traits,
            techniques,
            combatants,
            resourceExhaustion,
            switchOutCleanup);
        return ruleset;
    }

    private static bool TryGetPolicyObject(JsonElement element, string property, out JsonElement policyElement)
    {
        if (!element.TryGetProperty(property, out policyElement) || policyElement.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        if (policyElement.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException($"Ruleset property '{property}' must be an object.");
        }

        return true;
    }

    private static StatSchema LoadStatSchema(JsonElement element)
    {
        return new StatSchema(
            RequiredString(element, "health"),
            RequiredString(element, "action"),
            ReadStringMap(RequiredObject(element, "offenseByCategory")),
            ReadStringMap(RequiredObject(element, "defenseByCategory")));
    }

    private static DamageModel LoadDamageModel(JsonElement element)
    {
        var defaultCriticalStage = ReadOptionalInt(element, "defaultCriticalStage", -1);
        var criticalStageChances = ReadOptionalCriticalStageChances(element);
        var criticalIgnoresUnfavorableStages = OptionalBool(element, "criticalIgnoresUnfavorableStages", false);
        var randomDamageMin = ReadOptionalNullableDecimal(element, "randomDamageMin");
        var randomDamageMax = ReadOptionalNullableDecimal(element, "randomDamageMax");

        if (randomDamageMin.HasValue != randomDamageMax.HasValue)
        {
            throw new ContentValidationException(
                "Damage model properties 'randomDamageMin' and 'randomDamageMax' must either both be specified or both be omitted.");
        }

        if (randomDamageMin is < 0m || randomDamageMax is < 0m)
        {
            throw new ContentValidationException(
                "Damage model properties 'randomDamageMin' and 'randomDamageMax' must be non-negative.");
        }

        if (randomDamageMin is { } min && randomDamageMax is { } max && min > max)
        {
            throw new ContentValidationException(
                "Damage model property 'randomDamageMin' cannot be greater than 'randomDamageMax'.");
        }

        return new DamageModel(
            RequiredString(element, "kind"),
            OptionalDecimal(element, "criticalMultiplier", 1.5m),
            OptionalDecimal(element, "sameAffinityMultiplier", 1m),
            OptionalInt(element, "defaultLevel", 50),
            OptionalString(element, "levelStatId") ?? OptionalString(element, "levelStat"))
        {
            DefaultCriticalStage = defaultCriticalStage,
            CriticalStageChances = criticalStageChances,
            CriticalIgnoresUnfavorableStages = criticalIgnoresUnfavorableStages,
            RandomDamageMin = randomDamageMin,
            RandomDamageMax = randomDamageMax,
        };
    }

    private static int ReadOptionalInt(JsonElement element, string property, int fallback)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return fallback;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
        {
            throw new ContentValidationException($"Damage model property '{property}' must be an integer.");
        }

        return parsed;
    }

    private static IReadOnlyList<int> ReadOptionalCriticalStageChances(JsonElement element)
    {
        if (!element.TryGetProperty("criticalStageChances", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return DamageModel.DefaultCriticalStageChances;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException(
                "Damage model property 'criticalStageChances' must be an array of integers between 0 and 100.");
        }

        var result = new List<int>();
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var chance))
            {
                throw new ContentValidationException(
                    $"Damage model property 'criticalStageChances[{index}]' must be an integer between 0 and 100.");
            }

            if (chance < 0 || chance > 100)
            {
                throw new ContentValidationException(
                    $"Damage model property 'criticalStageChances[{index}]' must be between 0 and 100.");
            }

            result.Add(chance);
            index++;
        }

        return result;
    }

    private static decimal? ReadOptionalNullableDecimal(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var parsed))
        {
            throw new ContentValidationException($"Damage model property '{property}' must be a number.");
        }

        return parsed;
    }

    private static ResourceExhaustionPolicy LoadResourceExhaustionPolicy(JsonElement element)
    {
        return new ResourceExhaustionPolicy(OptionalString(element, "fallbackTechniqueId"));
    }

    private static SwitchOutCleanupPolicy LoadSwitchOutCleanupPolicy(JsonElement policyElement)
    {
        return new SwitchOutCleanupPolicy(
            OptionalBool(policyElement, "resetStatStages", true),
            OptionalBool(policyElement, "clearMarkedTokens", true));
    }

    private static StatDerivationDefinition LoadStatDerivation(JsonElement element)
    {
        var kind = OptionalString(element, "kind") ?? "scaled";
        return Normalize(kind) switch
        {
            "scaled" => StatDerivationDefinition.Scaled(
                RequiredString(element, "levelStatId"),
                OptionalInt(element, "defaultLevel", 50),
                OptionalInt(element, "defaultIndividualValue", 0),
                OptionalInt(element, "effortDivisor", 4),
                OptionalInt(element, "scaleDivisor", 100),
                OptionalInt(element, "healthLevelBonus", 10),
                OptionalInt(element, "otherStatBonus", 5)),
            _ => throw new ContentValidationException($"Stat derivation kind '{kind}' is not supported."),
        };
    }

    private static StatProfileDefinition LoadStatProfile(JsonElement element)
    {
        return new StatProfileDefinition(RequiredString(element, "id"))
        {
            StatMultipliers = ReadDecimalMap(element, "statMultipliers"),
        };
    }

    private static TokenDefinition LoadToken(JsonElement element)
    {
        return new TokenDefinition(
            RequiredString(element, "id"),
            ParseEnum<TokenScope>(RequiredString(element, "scope")))
        {
            Tags = OptionalStringArray(element, "tags"),
            DisplayNames = ReadDisplayNames(element),
            Effects = OptionalArray(element, "effects").Select(LoadEffect).ToArray(),
            TickWhileBenched = OptionalBool(element, "tickWhileBenched", false),
            ClearOnSwitchOut = OptionalBool(element, "clearOnSwitchOut", false),
        };
    }

    private static TraitSlotDefinition LoadTraitSlot(JsonElement element)
    {
        return new TraitSlotDefinition(RequiredString(element, "id"))
        {
            Tags = OptionalStringArray(element, "tags"),
            DisplayNames = ReadDisplayNames(element),
        };
    }

    private static TraitDefinition LoadTrait(JsonElement element)
    {
        return new TraitDefinition(
            RequiredString(element, "id"),
            RequiredString(element, "slotId"))
        {
            Tags = OptionalStringArray(element, "tags"),
            DisplayNames = ReadDisplayNames(element),
            Effects = OptionalArray(element, "effects").Select(LoadEffect).ToArray(),
        };
    }

    private static TechniqueDefinition LoadTechnique(JsonElement element)
    {
        return new TechniqueDefinition(RequiredString(element, "id"))
        {
            DisplayName = OptionalString(element, "displayName") ?? RequiredString(element, "id"),
            DisplayNames = ReadDisplayNames(element),
            Descriptions = ReadStringMap(element, "descriptions"),
            AffinityId = OptionalString(element, "affinityId"),
            AffinityMultiplierOverrides = ReadDecimalMap(element, "affinityOverrides"),
            CheckAffinityImmunity = OptionalBool(element, "checkAffinityImmunity", false),
            CategoryId = OptionalString(element, "categoryId") ?? "default",
            Power = OptionalInt(element, "power", 0),
            Accuracy = OptionalInt(element, "accuracy", 100),
            BypassAccuracyCheck = OptionalBool(element, "bypassAccuracyCheck", false),
            Priority = OptionalInt(element, "priority", 0),
            ResourceCost = OptionalInt(element, "resourceCost", 1),
            BaseResource = OptionalNullableInt(element, "baseResource"),
            Targeting = OptionalString(element, "targeting") is { } targeting
                ? ParseEnum<TargetPolicy>(targeting)
                : TargetPolicy.Opponent,
            Tags = OptionalStringArray(element, "tags"),
            AiHints = LoadAiHints(OptionalObject(element, "aiHints")),
            Effects = OptionalArray(element, "effects").Select(LoadEffect).ToArray(),
        };
    }

    private static AiHintDefinition LoadAiHints(JsonElement? element)
    {
        if (element is null)
        {
            return AiHintDefinition.None;
        }

        return new AiHintDefinition(
            OptionalStringArray(element.Value, "roles"),
            ReadDecimalMap(element.Value, "weights"));
    }

    private static CombatantArchetypeDefinition LoadCombatantArchetype(JsonElement element)
    {
        var stats = ReadIntMap(element.GetProperty("stats"));
        var techniquePoolIds = OptionalStringArray(element, "techniquePoolIds");

        return new CombatantArchetypeDefinition(
            RequiredString(element, "id"),
            OptionalString(element, "displayName") ?? RequiredString(element, "id"),
            OptionalStringArray(element, "affinityIds"),
            stats,
            OptionalStringArray(element, "techniqueIds"),
            element.TryGetProperty("traitsBySlot", out var traits)
                ? ReadStringMap(traits)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            OptionalString(element, "portraitAssetId"))
        {
            DisplayNames = ReadDisplayNames(element),
            BaseStats = element.TryGetProperty("baseStats", out var baseStats) && baseStats.ValueKind == JsonValueKind.Object
                ? ReadIntMap(baseStats)
                : stats,
            Presets = OptionalArray(element, "presets").Select(LoadCombatantPreset).ToArray(),
            TechniquePoolIds = techniquePoolIds.Any()
                ? techniquePoolIds
                : OptionalStringArray(element, "techniqueIds"),
        };
    }

    private static CombatantPresetDefinition LoadCombatantPreset(JsonElement element)
    {
        var id = OptionalString(element, "id")
                 ?? OptionalString(element, "name")
                 ?? OptionalString(element, "displayName")
                 ?? throw new ContentValidationException("Combatant preset requires 'id', 'name', or 'displayName'.");

        return new CombatantPresetDefinition(
            id,
            OptionalString(element, "displayName") ?? OptionalString(element, "name") ?? id,
            OptionalStringArray(element, "techniqueIds"))
        {
            DisplayNames = ReadDisplayNames(element),
            StatProfileId = OptionalString(element, "statProfileId"),
            Level = OptionalNullableInt(element, "level"),
            IndividualValues = element.TryGetProperty("individualValues", out var individualValues) && individualValues.ValueKind == JsonValueKind.Object
                ? ReadIntMap(individualValues)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            EffortValues = element.TryGetProperty("effortValues", out var effortValues) && effortValues.ValueKind == JsonValueKind.Object
                ? ReadIntMap(effortValues)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
        };
    }

    private static EffectAtom LoadEffect(JsonElement element)
    {
        var atom = new EffectAtom
        {
            Phase = ParseEnum<EffectPhase>(RequiredString(element, "phase")),
            Kind = ParseEnum<AtomKind>(RequiredString(element, "kind")),
            Target = OptionalString(element, "target") is { } target
                ? ParseEnum<ActorSelector>(target)
                : ActorSelector.Target,
            Amount = element.TryGetProperty("amount", out var amount)
                ? LoadFormula(amount)
                : null,
            TokenId = OptionalString(element, "tokenId"),
            StatId = OptionalString(element, "statId"),
            Duration = OptionalNullableInt(element, "duration"),
            Stacks = OptionalInt(element, "stacks", 1),
            DetailId = OptionalString(element, "detailId"),
            ContinuationTechniqueId = OptionalString(element, "continuationTechniqueId"),
            TokenTag = OptionalString(element, "tokenTag"),
            TraitSlotId = OptionalString(element, "traitSlotId"),
            LockId = OptionalString(element, "lockId"),
            ReplacementPolicy = OptionalString(element, "replacementPolicy") is { } replacementPolicy
                ? ParseEnum<ForceSwitchReplacementPolicy>(replacementPolicy)
                : ForceSwitchReplacementPolicy.FirstLiving,
        };

        if (element.TryGetProperty("when", out var guard) || element.TryGetProperty("guard", out guard))
        {
            atom.When(LoadGuard(guard));
        }

        if (element.TryGetProperty("chancePercent", out var chance))
        {
            atom.WithChance(LoadFormula(chance));
        }

        if (OptionalBool(element, "triggerWhileBenched", false))
        {
            atom.WithTriggerWhileBenched();
        }

        if (OptionalBool(element, "triggerWhileDefeated", false))
        {
            atom.WithTriggerWhileDefeated();
        }

        return atom;
    }

    private static GuardExpression LoadGuard(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException("Guard expression must be an object.");
        }

        return Normalize(RequiredString(element, "kind")) switch
        {
            "always" => GuardExpression.Always(),
            "all" => GuardExpression.All(OptionalArray(element, "children").Select(LoadGuard).ToArray()),
            "any" => GuardExpression.Any(OptionalArray(element, "children").Select(LoadGuard).ToArray()),
            "not" => GuardExpression.Not(element.TryGetProperty("child", out var child)
                ? LoadGuard(child)
                : LoadGuard(OptionalArray(element, "children").First())),
            "sourceowneristarget" => GuardExpression.SourceOwnerIsTarget(),
            "sourceownerisuser" => GuardExpression.SourceOwnerIsUser(),
            "sourcesideistargetside" => GuardExpression.SourceSideIsTargetSide(),
            "techniquehastag" => GuardExpression.TechniqueHasTag(RequiredString(element, "tag")),
            "techniquecategoryis" => GuardExpression.TechniqueCategoryIs(OptionalStringArray(element, "categories")),
            "techniqueaffinityis" => GuardExpression.TechniqueAffinityIs(OptionalStringArray(element, "affinities")),
            "targetalreadyacted" => GuardExpression.TargetAlreadyActed(),
            "targetplannedcategoryis" => GuardExpression.TargetPlannedCategoryIs(OptionalStringArray(element, "categories")),
            "actorhasaffinitytag" => GuardExpression.ActorHasAffinityTag(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                RequiredString(element, "tag")),
            "actorhastoken" => new GuardExpression
            {
                Kind = GuardKind.ActorHasToken,
                Actor = ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                TokenId = RequiredString(element, "tokenId"),
            },
            "actorhastokentag" => GuardExpression.ActorHasTokenTag(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                RequiredString(element, "tag")),
            "actorhastraittag" => GuardExpression.ActorHasTraitTag(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                RequiredString(element, "tag")),
            "actorhealthatorbelowfraction" => GuardExpression.ActorHealthAtOrBelowFraction(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                OptionalInt(element, "numerator", 1),
                OptionalInt(element, "denominator", 1)),
            "actorhealthatorabovefraction" => GuardExpression.ActorHealthAtOrAboveFraction(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                OptionalInt(element, "numerator", 1),
                OptionalInt(element, "denominator", 1)),
            "actorreceivedtokenthisaction" => GuardExpression.ActorReceivedTokenThisAction(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                RequiredString(element, "tokenId")),
            "actorhadstatstageloweredthisaction" => GuardExpression.ActorHadStatStageLoweredThisAction(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                OptionalString(element, "statId")),
            "fieldhastoken" => GuardExpression.FieldHasToken(RequiredString(element, "tokenId")),
            "activetraithastag" => GuardExpression.ActiveTraitHasTag(RequiredString(element, "tag")),
            "actionhit" => GuardExpression.ActionHit(),
            "damagedealt" => GuardExpression.DamageDealt(),
            "isswitchaction" => GuardExpression.IsSwitchAction(),
            "iscontinuationrelease" => GuardExpression.IsContinuationRelease(),
            "techniquelockmismatch" => GuardExpression.TechniqueLockMismatch(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                RequiredString(element, "lockId")),
            _ => throw new ContentValidationException($"Guard kind '{RequiredString(element, "kind")}' is not supported."),
        };
    }

    private static FormulaExpression LoadFormula(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return FormulaExpression.Constant(element.GetDecimal());
        }

        var kind = RequiredString(element, "kind");
        return Normalize(kind) switch
        {
            "constant" => FormulaExpression.Constant(OptionalDecimal(element, "value", 0m)),
            "maxhealth" => FormulaExpression.MaxHealth(ParseEnum<ActorSelector>(RequiredString(element, "actor"))),
            "tokenstacks" => FormulaExpression.TokenStacks(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                RequiredString(element, "tokenId")),
            "divide" => FormulaExpression.Divide(
                LoadFormula(element.GetProperty("left")),
                LoadFormula(element.GetProperty("right"))),
            "pow" => FormulaExpression.Pow(
                LoadFormula(element.GetProperty("left")),
                LoadFormula(element.GetProperty("right"))),
            "max" => FormulaExpression.Max(
                LoadFormula(element.GetProperty("left")),
                LoadFormula(element.GetProperty("right"))),
            "damagedealt" => FormulaExpression.DamageDealt(),
            "weightedrandom" => FormulaExpression.WeightedRandom(
                OptionalArray(element, "choices").Select(LoadWeightedFormulaChoice).ToArray()),
            _ => throw new ContentValidationException($"Formula kind '{kind}' is not supported."),
        };
    }

    private static WeightedFormulaChoice LoadWeightedFormulaChoice(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException("Weighted formula choice must be an object.");
        }

        var value = OptionalDecimal(element, "value", 0m);
        var weight = OptionalIntAtLeast(element, "weight", 1, 1);
        return new WeightedFormulaChoice(value, weight);
    }

    private static PresentationDefinition LoadPresentation(JsonElement element)
    {
        return new PresentationDefinition(
            OptionalArray(element, "animations").Select(LoadAnimation).ToArray(),
            OptionalArray(element, "assets")
                .Select(a => new AssetDefinition(
                    RequiredString(a, "id"),
                    RequiredString(a, "path"),
                    RequiredString(a, "kind"),
                    OptionalString(a, "audioCategoryId"),
                    OptionalString(a, "assetRootId")))
                .ToArray(),
            OptionalArray(element, "visualAttachments").Select(LoadVisualAttachment).ToArray(),
            OptionalString(element, "battleThemeAssetId"),
            OptionalString(element, "battleBackgroundAssetId"),
            OptionalArray(element, "affinityStyles").Select(LoadAffinityStyle).ToArray(),
            LoadTechniqueResourceStyle(OptionalObject(element, "techniqueResourceStyle")),
            LoadBattleText(OptionalObject(element, "battleText")),
            OptionalArray(element, "audioCategories").Select(LoadAudioCategory).ToArray(),
            OptionalArray(element, "assetRoots").Select(LoadAssetRoot).ToArray())
        {
            MainMenuThemeAssetId = OptionalString(element, "mainMenuThemeAssetId"),
        };
    }

    private static AnimationDefinition LoadAnimation(JsonElement element)
    {
        return new AnimationDefinition(RequiredString(element, "id"), LoadStep(element.GetProperty("root")));
    }

    private static AudioCategoryDefinition LoadAudioCategory(JsonElement element)
    {
        return new AudioCategoryDefinition(
            RequiredString(element, "id"),
            ParseEnum<AudioCategoryRole>(OptionalString(element, "role") ?? "soundEffect"),
            OptionalDecimalAtLeast(element, "volume", 1m, 0m),
            OptionalNullableDecimalAtLeast(element, "duckMusicTo", 0m),
            OptionalIntAtLeast(element, "duckReleaseMs", 0, 0));
    }

    private static AssetRootDefinition LoadAssetRoot(JsonElement element)
    {
        return new AssetRootDefinition(
            RequiredString(element, "id"),
            RequiredString(element, "path"));
    }

    private static TechniqueResourceStyleDefinition? LoadTechniqueResourceStyle(JsonElement? element)
    {
        return element is null
            ? null
            : new TechniqueResourceStyleDefinition(
                ReadStringMap(element.Value, "shortNames"),
                ReadStringMap(element.Value, "displayNames"));
    }

    private static BattleTextDefinition? LoadBattleText(JsonElement? element)
    {
        return element is null
            ? null
            : new BattleTextDefinition(
                ReadBattleTokenTextMap(OptionalObject(element.Value, "tokens")),
                ReadBattleTraitTextMap(OptionalObject(element.Value, "traits")),
                ReadLocalizedTextMap(OptionalObject(element.Value, "failures")));
    }

    private static IReadOnlyDictionary<string, BattleTokenTextDefinition> ReadBattleTokenTextMap(JsonElement? element)
    {
        if (element is null)
        {
            return new Dictionary<string, BattleTokenTextDefinition>(StringComparer.OrdinalIgnoreCase);
        }

        return element.Value.EnumerateObject()
            .ToDictionary(
                x => x.Name,
                x => new BattleTokenTextDefinition(
                    ReadStringMap(x.Value, "applied"),
                    ReadStringMap(x.Value, "cleared"),
                    ReadStringMap(x.Value, "blocked")),
                StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, BattleTraitTextDefinition> ReadBattleTraitTextMap(JsonElement? element)
    {
        if (element is null)
        {
            return new Dictionary<string, BattleTraitTextDefinition>(StringComparer.OrdinalIgnoreCase);
        }

        return element.Value.EnumerateObject()
            .ToDictionary(
                x => x.Name,
                x => new BattleTraitTextDefinition(ReadStringMap(x.Value, "activated")),
                StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ReadLocalizedTextMap(JsonElement? element)
    {
        if (element is null)
        {
            return new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        }

        return element.Value.EnumerateObject()
            .ToDictionary(
                x => x.Name,
                x => (IReadOnlyDictionary<string, string>)ReadStringMap(x.Value),
                StringComparer.OrdinalIgnoreCase);
    }

    private static AffinityStyleDefinition LoadAffinityStyle(JsonElement element)
    {
        return new AffinityStyleDefinition(
            RequiredString(element, "affinityId"),
            RequiredString(element, "accentColor"),
            OptionalString(element, "foregroundColor"));
    }

    private static VisualAttachmentDefinition LoadVisualAttachment(JsonElement element)
    {
        return new VisualAttachmentDefinition(
            RequiredString(element, "id"),
            RequiredString(element, "tokenId"),
            ParseEnum<VisualAttachmentScope>(OptionalString(element, "scope") ?? "combatant"),
            ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "targetCenter"),
            OptionalString(element, "layer") ?? "status",
            OptionalBool(element, "loop", true),
            LoadVisualAttachmentVisual(element));
    }

    private static VisualAttachmentVisualDefinition LoadVisualAttachmentVisual(JsonElement element)
    {
        var visualElement = RequiredObject(element, "visual");
        var kind = ParseEnum<VisualAttachmentKind>(RequiredString(visualElement, "kind"));
        var assetId = OptionalString(visualElement, "assetId");
        var animationId = OptionalString(visualElement, "animationId");

        if (kind == VisualAttachmentKind.Asset && string.IsNullOrWhiteSpace(assetId))
        {
            throw new ContentValidationException("Asset visual attachments require 'assetId'.");
        }

        if (kind == VisualAttachmentKind.Animation && string.IsNullOrWhiteSpace(animationId))
        {
            throw new ContentValidationException("Animation visual attachments require 'animationId'.");
        }

        var spriteCluster = kind == VisualAttachmentKind.SpriteCluster
            ? LoadSpriteClusterVisual(visualElement, assetId)
            : null;

        return new VisualAttachmentVisualDefinition(
            kind,
            assetId,
            animationId,
            OptionalString(visualElement, "color") ?? "#FFDD44",
            OptionalDecimalAtLeast(visualElement, "opacity", 0.58m, 0m),
            spriteCluster);
    }

    private static SpriteClusterVisualDefinition LoadSpriteClusterVisual(JsonElement visualElement, string? assetId)
    {
        if (string.IsNullOrWhiteSpace(assetId))
        {
            throw new ContentValidationException("Sprite cluster visual attachments require 'assetId'.");
        }

        var sprites = OptionalArray(visualElement, "sprites")
            .Select(LoadSpriteClusterSprite)
            .ToArray();
        if (sprites.Length == 0)
        {
            throw new ContentValidationException("Sprite cluster visual attachments require at least one sprite.");
        }

        return new SpriteClusterVisualDefinition(
            OptionalDecimalAtLeast(visualElement, "sizePixels", 14m, 0.01m),
            OptionalDecimalAtLeast(visualElement, "opacity", 0.9m, 0m),
            OptionalDecimalAtLeast(visualElement, "bobPixels", 0m, 0m),
            OptionalIntAtLeast(visualElement, "bobDurationMs", 0, 0),
            sprites);
    }

    private static SpriteClusterSpriteDefinition LoadSpriteClusterSprite(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException("Sprite cluster entries must be objects.");
        }

        return new SpriteClusterSpriteDefinition(
            OptionalDecimal(element, "offsetX", 0m),
            OptionalDecimal(element, "offsetY", 0m),
            OptionalDecimalAtLeast(element, "scale", 1m, 0.01m),
            OptionalDecimal(element, "phase", 0m));
    }

    private static AnimationStep LoadStep(JsonElement element)
    {
        var kind = RequiredString(element, "kind");
        return Normalize(kind) switch
        {
            "sequence" => new SequenceStep(OptionalArray(element, "steps").Select(LoadStep).ToArray()),
            "parallel" => new ParallelStep(OptionalArray(element, "steps").Select(LoadStep).ToArray()),
            "repeat" => new RepeatStep(
                LoadStep(element.GetProperty("step")),
                OptionalIntAtLeast(element, "count", 1, 1)),
            "featuregate" => new FeatureGateStep(
                ParseEnum<PresentationFeature>(RequiredString(element, "feature")),
                LoadStep(element.GetProperty("step")),
                element.TryGetProperty("fallback", out var fallback) ? LoadStep(fallback) : null),
            "wait" => new WaitStep(OptionalIntAtLeast(element, "durationMs", 0, 0)),
            "playsound" => new PlaySoundStep(
                RequiredString(element, "soundId"),
                OptionalDecimalAtLeast(element, "pitch", 1m, 0m),
                OptionalDecimalAtLeast(element, "volume", 1m, 0m),
                OptionalIntAtLeast(element, "delayMs", 0, 0)),
            "playactorsound" => new PlayActorSoundStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "actor") ?? "user"),
                RequiredString(element, "soundId"),
                OptionalDecimalAtLeast(element, "pitch", 1m, 0m),
                OptionalDecimalAtLeast(element, "volume", 1m, 0m),
                OptionalIntAtLeast(element, "delayMs", 0, 0)),
            "lunge" => new LungeActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalDecimalAtLeast(element, "distance", 0m, 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "linear")),
            "shiftactor" => new ShiftActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalDecimal(element, "forwardOffset", 0m),
                OptionalDecimal(element, "verticalOffset", 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "linear")),
            "returnactor" => new ReturnActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "linear")),
            "fadeactor" => new FadeActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalDecimalAtLeast(element, "opacity", 1m, 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "linear")),
            "scaleactor" => new ScaleActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalDecimalAtLeast(element, "scale", 1m, 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "linear"),
                OptionalNullableDecimalAtLeast(element, "scaleX", 0m),
                OptionalNullableDecimalAtLeast(element, "scaleY", 0m)),
            "rotateactor" => new RotateActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalDecimal(element, "degrees", 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "linear")),
            "blinkactor" => new BlinkActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalIntAtLeast(element, "blinks", 2, 1),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                OptionalDecimalAtLeast(element, "minimumOpacity", 0m, 0m)),
            "resetactorvisual" => new ResetActorVisualStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor"))),
            "setactorvisibility" => new SetActorVisibilityStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalBool(element, "isVisible", true),
                OptionalNullableDecimalAtLeast(element, "opacity", 0m)),
            "setactoranimationpaused" => new SetActorAnimationPausedStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalBool(element, "isPaused", true)),
            "prepareentrypose" => new PrepareEntryPoseStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                OptionalDecimalAtLeast(element, "backOffset", 44m, 0m),
                OptionalDecimal(element, "verticalOffset", 0m),
                OptionalDecimalAtLeast(element, "scale", 0.92m, 0m),
                OptionalDecimalAtLeast(element, "opacity", 0m, 0m)),
            "shakeactor" => new ShakeActorStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "target"),
                OptionalDecimalAtLeast(element, "amplitude", 0m, 0m),
                OptionalIntAtLeast(element, "oscillations", 1, 1),
                OptionalIntAtLeast(element, "durationMs", 0, 0)),
            "tintactor" => new TintActorStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "target"),
                OptionalString(element, "color") ?? "#FFFFFF",
                OptionalDecimalAtLeast(element, "opacity", 0.5m, 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                OptionalIntAtLeast(element, "fadeInMs", 0, 0),
                OptionalIntAtLeast(element, "fadeOutMs", 0, 0)),
            "burrowactor" => new BurrowActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                RequiredString(element, "surfaceAssetId"),
                OptionalDecimalAtLeast(element, "surfaceSizePixels", 84m, 0m),
                OptionalIntAtLeast(element, "durationMs", 420, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "cubicEaseIn"),
                OptionalString(element, "layer") ?? "front-actor"),
            "emergeactor" => new EmergeActorStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "actor")),
                RequiredString(element, "surfaceAssetId"),
                OptionalDecimalAtLeast(element, "surfaceSizePixels", 84m, 0m),
                OptionalIntAtLeast(element, "durationMs", 360, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "cubicEaseOut"),
                OptionalString(element, "layer") ?? "front-actor"),
            "spawnprojectile" => new SpawnProjectileStep(
                RequiredString(element, "spriteKey"),
                ParseEnum<ActorAnchor>(RequiredString(element, "origin")),
                ParseEnum<ActorAnchor>(RequiredString(element, "destination")),
                OptionalInt(element, "durationMs", 0),
                OptionalDecimalAtLeast(element, "sizePixels", 42m, 0m)),
            "projectilebarrage" => new ProjectileBarrageStep(
                OptionalString(element, "particleAssetId"),
                ParseEnum<ActorAnchor>(RequiredString(element, "origin")),
                ParseEnum<ActorAnchor>(RequiredString(element, "destination")),
                OptionalIntAtLeast(element, "count", 1, 1),
                OptionalDecimalAtLeast(element, "sizePixels", 10m, 0m),
                OptionalDecimalAtLeast(element, "spread", 30m, 0m),
                OptionalIntAtLeast(element, "staggerDelayMs", 75, 0),
                OptionalIntAtLeast(element, "travelDurationMs", 600, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "cubicEaseIn"),
                OptionalString(element, "color") ?? "#44DD44",
                OptionalString(element, "layer") ?? "effect",
                OptionalString(element, "particleShaderAssetId"),
                LoadShaderUniforms(OptionalObject(element, "particleShaderUniforms")),
                OptionalDecimalAtLeast(element, "particleHeightRatio", 1m, 0.01m)),
            "arcprojectile" => new ArcProjectileStep(
                RequiredString(element, "spriteKey"),
                ParseEnum<ActorAnchor>(RequiredString(element, "origin")),
                ParseEnum<ActorAnchor>(RequiredString(element, "destination")),
                OptionalDecimalAtLeast(element, "sizePixels", 16m, 0m),
                OptionalDecimalAtLeast(element, "arcHeight", 48m, 0m),
                OptionalIntAtLeast(element, "durationMs", 500, 0),
                OptionalBool(element, "rotateAlongTrajectory", false),
                OptionalDecimal(element, "rotationOffsetDegrees", 0m),
                OptionalString(element, "layer") ?? "effect"),
            "arcprojectilebarrage" => new ArcProjectileBarrageStep(
                RequiredString(element, "spriteKey"),
                ParseEnum<ActorAnchor>(RequiredString(element, "origin")),
                ParseEnum<ActorAnchor>(RequiredString(element, "destination")),
                OptionalIntAtLeast(element, "count", 1, 1),
                OptionalDecimalAtLeast(element, "sizePixels", 16m, 0m),
                OptionalDecimalAtLeast(element, "arcHeight", 48m, 0m),
                OptionalDecimalAtLeast(element, "spread", 24m, 0m),
                OptionalIntAtLeast(element, "launchWindowMs", 160, 0),
                OptionalIntAtLeast(element, "travelDurationMs", 500, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "linear"),
                OptionalBool(element, "rotateAlongTrajectory", false),
                OptionalDecimal(element, "rotationOffsetDegrees", 0m),
                OptionalDecimalAtLeast(element, "rotationJitterDegrees", 0m, 0m),
                OptionalDecimal(element, "seed", 0m),
                OptionalString(element, "layer") ?? "effect",
                OptionalString(element, "particleShaderAssetId"),
                LoadShaderUniforms(OptionalObject(element, "particleShaderUniforms")),
                OptionalDecimalAtLeast(element, "particleHeightRatio", 1m, 0.01m)),
            "projectileflock" => new ProjectileFlockStep(
                RequiredString(element, "spriteKey"),
                ParseEnum<ActorAnchor>(RequiredString(element, "origin")),
                ParseEnum<ActorAnchor>(RequiredString(element, "destination")),
                OptionalIntAtLeast(element, "count", 1, 1),
                OptionalDecimalAtLeast(element, "sizePixels", 24m, 0m),
                OptionalDecimalAtLeast(element, "spread", 60m, 0m),
                OptionalIntAtLeast(element, "launchWindowMs", 160, 0),
                OptionalIntAtLeast(element, "travelDurationMs", 500, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "cubicEaseIn"),
                OptionalBool(element, "rotateAlongTrajectory", false),
                OptionalDecimal(element, "rotationOffsetDegrees", 0m),
                OptionalDecimalAtLeast(element, "rotationJitterDegrees", 0m, 0m),
                OptionalDecimal(element, "seed", 0m),
                OptionalString(element, "layer") ?? "effect"),
            "showspriteframe" => new ShowSpriteFrameStep(
                RequiredString(element, "spriteKey"),
                ParseEnum<ActorAnchor>(RequiredString(element, "target")),
                OptionalInt(element, "frameIndex", 0),
                OptionalInt(element, "durationMs", 0)),
            "playspriteanimation" => new PlaySpriteAnimationStep(
                RequiredString(element, "spriteKey"),
                ParseEnum<ActorAnchor>(RequiredString(element, "target")),
                OptionalInt(element, "startFrame", 0),
                OptionalInt(element, "frameCount", 0),
                OptionalInt(element, "frameDurationMs", 0),
                OptionalBool(element, "loop", false),
                OptionalString(element, "layer") ?? "effect"),
            "convergespritepair" => new ConvergeSpritePairStep(
                RequiredString(element, "firstSpriteKey"),
                RequiredString(element, "secondSpriteKey"),
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "targetCenter"),
                ParseEnum<SpritePairAxis>(OptionalString(element, "axis") ?? "vertical"),
                OptionalDecimalAtLeast(element, "sizePixels", 88m, 0m),
                OptionalDecimalAtLeast(element, "openOffsetPixels", 32m, 0m),
                OptionalDecimalAtLeast(element, "closedOffsetPixels", 0m, 0m),
                OptionalIntAtLeast(element, "durationMs", 500, 0),
                OptionalString(element, "layer") ?? "effect"),
            "syncbattleevent" => new SyncBattleEventStep(
                ParseEnum<BattleEventKind>(RequiredString(element, "eventKind")),
                OptionalString(element, "sourceId"),
                OptionalString(element, "detailId"),
                OptionalIntAtLeast(element, "occurrence", 1, 1),
                OptionalIntAtLeast(element, "pauseMs", 0, 0)),
            "calculationswitch" => new CalculationSwitchStep(
                RequiredString(element, "modifierLabel"),
                OptionalArray(element, "branches").Select(LoadCalculationSwitchBranch).ToArray(),
                element.TryGetProperty("default", out var defaultStep) ? LoadStep(defaultStep) : null),
            "shakecamera" => new ShakeCameraStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "scene"),
                OptionalDecimalAtLeast(element, "magnitude", 0m, 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0)),
            "zoomcamera" => new ZoomCameraStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "scene"),
                OptionalDecimalAtLeast(element, "scale", 1m, 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0)),
            "showtokenoverlay" => new ShowTokenOverlayStep(
                RequiredString(element, "tokenId"),
                RequiredString(element, "overlayAssetId"),
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "target"),
                OptionalString(element, "layer") ?? "status",
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                OptionalBool(element, "loop", false)),
            "emitparticles" => new EmitParticlesStep(
                RequiredString(element, "particleAssetId"),
                ParseEnum<ActorAnchor>(OptionalString(element, "origin") ?? "target"),
                OptionalIntAtLeast(element, "count", 1, 1),
                OptionalDecimalAtLeast(element, "spreadRadius", 0m, 0m),
                OptionalIntAtLeast(element, "durationMs", 0, 0),
                OptionalIntAtLeast(element, "particleLifetimeMs", 0, 0),
                OptionalString(element, "layer") ?? "effect"),
            "sparkleburst" => new SparkleBurstStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "user"),
                OptionalIntAtLeast(element, "count", 11, 1),
                OptionalDecimalAtLeast(element, "sizePixels", 16m, 0m),
                OptionalDecimalAtLeast(element, "spreadRadius", 34m, 0m),
                OptionalIntAtLeast(element, "durationMs", 900, 0),
                OptionalIntAtLeast(element, "staggerDelayMs", 45, 0),
                OptionalString(element, "color") ?? "#CCFFDD",
                OptionalString(element, "layer") ?? "effect"),
            "risingparticles" => new RisingParticlesStep(
                OptionalString(element, "particleAssetId"),
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "targetCenter"),
                OptionalIntAtLeast(element, "count", 1, 1),
                OptionalDecimalAtLeast(element, "sizePixels", 12m, 0m),
                OptionalDecimalAtLeast(element, "spreadX", 58m, 0m),
                OptionalDecimalAtLeast(element, "riseDistance", 82m, 0m),
                OptionalIntAtLeast(element, "durationMs", 700, 0),
                OptionalIntAtLeast(element, "staggerDelayMs", 45, 0),
                OptionalString(element, "color") ?? "#B044C8",
                OptionalString(element, "layer") ?? "effect"),
            "fallingsprites" => new FallingSpritesStep(
                RequiredString(element, "spriteKey"),
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "targetCenter"),
                OptionalIntAtLeast(element, "count", 1, 1),
                OptionalDecimalAtLeast(element, "sizePixels", 16m, 0m),
                OptionalDecimalAtLeast(element, "spreadX", 48m, 0m),
                OptionalDecimalAtLeast(element, "fallDistance", 64m, 0m),
                OptionalIntAtLeast(element, "durationMs", 600, 0),
                OptionalIntAtLeast(element, "staggerDelayMs", 40, 0),
                OptionalString(element, "layer") ?? "effect"),
            "orbitsprites" => new OrbitSpritesStep(
                RequiredString(element, "spriteKey"),
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "user"),
                OptionalIntAtLeast(element, "count", 1, 1),
                OptionalDecimalAtLeast(element, "sizePixels", 32m, 0m),
                OptionalDecimalAtLeast(element, "radiusX", 36m, 0m),
                OptionalDecimalAtLeast(element, "radiusY", 14m, 0m),
                OptionalDecimalAtLeast(element, "orbits", 1m, 0m),
                OptionalIntAtLeast(element, "durationMs", 900, 0),
                OptionalString(element, "layer") ?? "effect"),
            "beam" => new BeamStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "origin") ?? "projectileOrigin"),
                ParseEnum<ActorAnchor>(OptionalString(element, "destination") ?? "targetCenter"),
                OptionalString(element, "color") ?? "#FFFFFF",
                OptionalDecimalAtLeast(element, "widthPixels", 12m, 0m),
                OptionalIntAtLeast(element, "durationMs", 600, 0),
                OptionalString(element, "layer") ?? "effect"),
            "trail" => new TrailStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "origin") ?? "projectileOrigin"),
                ParseEnum<ActorAnchor>(OptionalString(element, "destination") ?? "targetCenter"),
                OptionalString(element, "color") ?? "#FFFFFF",
                OptionalDecimalAtLeast(element, "widthPixels", 14m, 0m),
                OptionalIntAtLeast(element, "durationMs", 500, 0),
                OptionalDecimalAtLeast(element, "tailLength", 0.35m, 0.01m),
                OptionalIntAtLeast(element, "segmentCount", 5, 1),
                OptionalString(element, "layer") ?? "effect"),
            "shadereffect" => new ShaderEffectStep(
                RequiredString(element, "shaderAssetId"),
                ParseEnum<ActorAnchor>(OptionalString(element, "origin") ?? "projectileOrigin"),
                ParseEnum<ActorAnchor>(OptionalString(element, "destination") ?? "targetCenter"),
                OptionalIntAtLeast(element, "durationMs", 600, 0),
                ParseEnum<AnimationEasing>(OptionalString(element, "easing") ?? "linear"),
                OptionalString(element, "layer") ?? "effect",
                LoadShaderUniforms(OptionalObject(element, "uniforms"))),
            "screentint" => new ScreenTintStep(
                ParseEnum<ActorAnchor>(OptionalString(element, "target") ?? "field"),
                OptionalString(element, "color") ?? "#000000",
                OptionalDecimalAtLeast(element, "opacity", 0.25m, 0m),
                OptionalIntAtLeast(element, "fadeInMs", 0, 0),
                OptionalIntAtLeast(element, "holdMs", 0, 0),
                OptionalIntAtLeast(element, "fadeOutMs", 0, 0),
                OptionalString(element, "layer") ?? "sceneOverlay"),
            "flash" => new FlashStep(
                ParseEnum<ActorAnchor>(RequiredString(element, "target")),
                RequiredString(element, "color"),
                OptionalInt(element, "durationMs", 0),
                OptionalDecimalAtLeast(element, "opacity", 0.7m, 0m)),
            _ => throw new ContentValidationException($"Animation step kind '{kind}' is not supported."),
        };
    }

    private static CalculationSwitchBranch LoadCalculationSwitchBranch(JsonElement element)
    {
        return new CalculationSwitchBranch(
            ParseEnum<CalculationComparison>(RequiredString(element, "comparison")),
            OptionalDecimal(element, "value", 0m),
            LoadStep(element.GetProperty("step")));
    }

    private static IReadOnlyDictionary<string, ShaderUniformValue> LoadShaderUniforms(JsonElement? element)
    {
        if (element is null)
        {
            return new Dictionary<string, ShaderUniformValue>(StringComparer.OrdinalIgnoreCase);
        }

        return element.Value.EnumerateObject()
            .ToDictionary(
                property => property.Name,
                property => LoadShaderUniformValue(property.Name, property.Value),
                StringComparer.OrdinalIgnoreCase);
    }

    private static ShaderUniformValue LoadShaderUniformValue(string name, JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Number => new ShaderUniformValue.Number(value.GetDecimal()),
            JsonValueKind.String => new ShaderUniformValue.Color(value.GetString() ?? string.Empty),
            JsonValueKind.Array => new ShaderUniformValue.Vector(
                value.EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.Number
                        ? item.GetDecimal()
                        : throw new ContentValidationException($"Shader uniform '{name}' vector values must be numbers."))
                    .ToArray()),
            _ => throw new ContentValidationException($"Shader uniform '{name}' must be a number, color string, or number array."),
        };
    }

    private static string ComputeHash(string json)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static IReadOnlyDictionary<string, string> ReadStringMap(JsonElement element)
    {
        return element.EnumerateObject()
            .ToDictionary(x => x.Name, x => x.Value.GetString() ?? string.Empty, StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, string> ReadDisplayNames(JsonElement element)
    {
        return ReadStringMap(element, "displayNames");
    }

    private static IReadOnlyDictionary<string, string> ReadStringMap(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Object
            ? ReadStringMap(value)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, decimal> ReadDecimalMap(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            return new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        }

        return value.EnumerateObject()
            .ToDictionary(x => x.Name, x => x.Value.GetDecimal(), StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, int> ReadIntMap(JsonElement element)
    {
        return element.EnumerateObject()
            .ToDictionary(x => x.Name, x => x.Value.GetInt32(), StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, decimal>> ReadNestedDecimalMap(JsonElement? element)
    {
        if (element is null)
        {
            return new Dictionary<string, IReadOnlyDictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
        }

        return element.Value.EnumerateObject()
            .ToDictionary(
                row => row.Name,
                row => (IReadOnlyDictionary<string, decimal>)row.Value.EnumerateObject()
                    .ToDictionary(cell => cell.Name, cell => cell.Value.GetDecimal(), StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);
    }

    private static JsonElement? OptionalObject(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;
    }

    private static JsonElement RequiredObject(JsonElement element, string property)
    {
        return OptionalObject(element, property)
               ?? throw new ContentValidationException($"Required property '{property}' is missing.");
    }

    private static IEnumerable<JsonElement> OptionalArray(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : [];
    }

    private static IReadOnlyList<string> OptionalStringArray(JsonElement element, string property)
    {
        return OptionalArray(element, property).Select(x => x.GetString() ?? string.Empty).ToArray();
    }

    private static string RequiredString(JsonElement element, string property)
    {
        return OptionalString(element, property)
               ?? throw new ContentValidationException($"Required property '{property}' is missing.");
    }

    private static string? OptionalString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int OptionalInt(JsonElement element, string property, int fallback)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : fallback;
    }

    private static int OptionalIntAtLeast(JsonElement element, string property, int fallback, int minimum)
    {
        var value = OptionalInt(element, property, fallback);
        if (value < minimum)
        {
            throw new ContentValidationException($"Property '{property}' must be at least {minimum}.");
        }

        return value;
    }

    private static bool OptionalBool(JsonElement element, string property, bool fallback)
    {
        return element.TryGetProperty(property, out var value) && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False)
            ? value.GetBoolean()
            : fallback;
    }

    private static int? OptionalNullableInt(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;
    }

    private static decimal OptionalDecimal(JsonElement element, string property, decimal fallback)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDecimal()
            : fallback;
    }

    private static decimal OptionalDecimalAtLeast(JsonElement element, string property, decimal fallback, decimal minimum)
    {
        var value = OptionalDecimal(element, property, fallback);
        if (value < minimum)
        {
            throw new ContentValidationException($"Property '{property}' must be at least {minimum}.");
        }

        return value;
    }

    private static decimal? OptionalNullableDecimalAtLeast(JsonElement element, string property, decimal minimum)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        var decimalValue = value.GetDecimal();
        if (decimalValue < minimum)
        {
            throw new ContentValidationException($"Property '{property}' must be at least {minimum}.");
        }

        return decimalValue;
    }

    private static T ParseEnum<T>(string value) where T : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<T>())
        {
            if (string.Equals(Normalize(candidate.ToString()), Normalize(value), StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        throw new ContentValidationException($"Value '{value}' is not valid for {typeof(T).Name}.");
    }

    private static string Normalize(string value)
    {
        return value.Replace("_", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .ToLowerInvariant();
    }

}

[Flags]
public enum RulesetPolicyFlags
{
    None = 0,
    StatSchema = 1 << 0,
    DamageModel = 1 << 1,
    StatDerivation = 1 << 2,
    ResourceExhaustion = 1 << 3,
    SwitchOutCleanup = 1 << 4,
}

public sealed record ContentPackDefinition(
    string Id,
    RulesetDefinition Ruleset,
    PresentationDefinition Presentation,
    string ContentHash,
    string Version = "0.0.0",
    IReadOnlyList<PackDependencyDefinition>? Dependencies = null)
{
    private readonly RulesetPolicyFlags? declaredRulesetPolicies;

    public IReadOnlyList<PackDependencyDefinition> Dependencies { get; init; } = Dependencies?.ToArray() ?? [];

    public RulesetPolicyFlags DeclaredRulesetPolicies
    {
        get => declaredRulesetPolicies ?? InferDeclaredRulesetPolicies(Ruleset);
        init => declaredRulesetPolicies = value;
    }

    public bool Equals(ContentPackDefinition? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return string.Equals(Id, other.Id, StringComparison.Ordinal) &&
               EqualityComparer<RulesetDefinition>.Default.Equals(Ruleset, other.Ruleset) &&
               EqualityComparer<PresentationDefinition>.Default.Equals(Presentation, other.Presentation) &&
               string.Equals(ContentHash, other.ContentHash, StringComparison.Ordinal) &&
               string.Equals(Version, other.Version, StringComparison.Ordinal) &&
               EqualityComparer<IReadOnlyList<PackDependencyDefinition>>.Default.Equals(Dependencies, other.Dependencies) &&
               DeclaredRulesetPolicies == other.DeclaredRulesetPolicies;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(
            Id,
            Ruleset,
            Presentation,
            ContentHash,
            Version,
            Dependencies,
            DeclaredRulesetPolicies);
    }

    private static RulesetPolicyFlags InferDeclaredRulesetPolicies(RulesetDefinition? ruleset)
    {
        if (ruleset is null)
        {
            return RulesetPolicyFlags.None;
        }

        var flags = RulesetPolicyFlags.None;
        if (ruleset.StatSchema != StatSchema.Default)
        {
            flags |= RulesetPolicyFlags.StatSchema;
        }

        if (ruleset.DamageModel != DamageModel.PowerPlusStatDelta())
        {
            flags |= RulesetPolicyFlags.DamageModel;
        }

        if (ruleset.StatDerivation is not null)
        {
            flags |= RulesetPolicyFlags.StatDerivation;
        }

        if (ruleset.ResourceExhaustion.FallbackTechniqueId is not null)
        {
            flags |= RulesetPolicyFlags.ResourceExhaustion;
        }

        if (ruleset.SwitchOutCleanup != SwitchOutCleanupPolicy.Default)
        {
            flags |= RulesetPolicyFlags.SwitchOutCleanup;
        }

        return flags;
    }
}

public sealed record PackDependencyDefinition(
    string Id,
    string? MinVersion = null,
    bool Optional = false);
