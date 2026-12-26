using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Content;

public static class ContentPackLoader
{
    /// <summary>
    /// Loads a pack manifest file. Declared <c>scripts</c> are read relative to the manifest's directory; script files
    /// that do not exist load with a <see langword="null"/> <see cref="PackScriptDefinition.Source"/> and are reported by
    /// <see cref="ContentPackValidator"/>.
    /// </summary>
    public static ContentPackDefinition LoadFile(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
        return LoadJson(File.ReadAllText(path), relativePath => ReadScriptFile(directory, relativePath));
    }

    public static ContentPackDefinition LoadDirectory(string directory)
    {
        return LoadFile(Path.Combine(directory, "pack.json"));
    }

    /// <summary>
    /// Loads a pack manifest from JSON text. Declared <c>scripts</c> are left unresolved
    /// (<see cref="PackScriptDefinition.Source"/> is <see langword="null"/>); use
    /// <see cref="LoadJson(string, Func{string, string?})"/> to supply script sources.
    /// </summary>
    public static ContentPackDefinition LoadJson(string json)
    {
        return LoadJsonCore(json, scriptSourceResolver: null);
    }

    /// <summary>
    /// Loads a pack manifest from JSON text, resolving declared <c>scripts</c> through
    /// <paramref name="scriptSourceResolver"/>. The resolver receives the normalized pack-relative path
    /// (<c>/</c>-separated, without <c>.</c> segments) and returns the script text, or <see langword="null"/> when it
    /// does not exist.
    /// </summary>
    public static ContentPackDefinition LoadJson(string json, Func<string, string?> scriptSourceResolver)
    {
        ArgumentNullException.ThrowIfNull(scriptSourceResolver);
        return LoadJsonCore(json, scriptSourceResolver);
    }

    /// <summary>
    /// Checks a manifest's <c>schemaVersion</c> without loading the rest of the pack and without throwing, so hosts can
    /// report an unsupported manifest generation as an <c>unsupported-schema-version</c>
    /// <see cref="ContentPackValidationIssue"/> (see <see cref="PackSchemaVersionCheck.ToValidationIssue"/>) and skip
    /// the pack. Text that is not a JSON object is <see cref="PackSchemaVersionStatus.Unreadable"/>; loading it reports
    /// the actual error. Applies the same rules as <see cref="LoadJson(string)"/>.
    /// </summary>
    public static PackSchemaVersionCheck CheckSchemaVersion(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException)
        {
            return new PackSchemaVersionCheck(PackSchemaVersionStatus.Unreadable, null, null);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new PackSchemaVersionCheck(PackSchemaVersionStatus.Unreadable, null, null);
            }

            var (status, schemaVersion) = PackSchemaVersionRules.Read(root);
            return new PackSchemaVersionCheck(status, OptionalString(root, "id"), schemaVersion);
        }
    }

    private static ContentPackDefinition LoadJsonCore(string json, Func<string, string?>? scriptSourceResolver)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException("Pack root must be a JSON object.");
        }

        var packLabel = OptionalString(root, "id") ?? "<unknown>";
        var schemaVersion = ReadSchemaVersion(root, packLabel);
        var packId = RequiredString(root, "id");
        var scripts = LoadScripts(root, packId, scriptSourceResolver);
        var declaredPolicies = RulesetPolicyFlags.None;
        var patches = RulesetPatchSet.Empty;
        var ruleset = root.TryGetProperty("ruleset", out var rulesetElement) && rulesetElement.ValueKind != JsonValueKind.Null
            ? LoadRuleset(rulesetElement, packId, out declaredPolicies, out patches)
            : new RulesetDefinition(packId);
        var presentation = root.TryGetProperty("presentation", out var presentationElement)
            ? LoadPresentation(presentationElement)
            : new PresentationDefinition([], [], []);

        return new ContentPackDefinition(
            packId,
            ruleset,
            presentation,
            ComputeContentHash(json, scripts),
            OptionalString(root, "version") ?? "0.0.0",
            OptionalArray(root, "dependencies").Select(LoadDependency).ToArray())
        {
            SchemaVersion = schemaVersion,
            Scripts = scripts,
            DeclaredRulesetPolicies = declaredPolicies,
            Patches = patches,
        };
    }

    private static int ReadSchemaVersion(JsonElement root, string packLabel)
    {
        var (status, schemaVersion) = PackSchemaVersionRules.Read(root);
        if (status != PackSchemaVersionStatus.Supported)
        {
            throw new ContentValidationException(PackSchemaVersionRules.FormatMessage(status, packLabel, schemaVersion));
        }

        return schemaVersion ?? ContentPackDefinition.CurrentSchemaVersion;
    }

    private static readonly HashSet<string> ScriptAllowedProperties = new(StringComparer.Ordinal) { "id", "path" };

    private static PackScriptDefinition[] LoadScripts(
        JsonElement root,
        string packId,
        Func<string, string?>? scriptSourceResolver)
    {
        if (!root.TryGetProperty("scripts", out var scriptsElement))
        {
            return [];
        }

        if (scriptsElement.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException($"Pack '{packId}' property 'scripts' must be an array.");
        }

        var scripts = new List<PackScriptDefinition>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in scriptsElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new ContentValidationException($"Pack '{packId}' script entries must be objects.");
            }

            foreach (var property in element.EnumerateObject())
            {
                if (!ScriptAllowedProperties.Contains(property.Name))
                {
                    throw new ContentValidationException(
                        $"Pack '{packId}' script entries do not support property '{property.Name}'.");
                }
            }

            var id = RequiredNonWhitespaceString(element, "id");
            if (!seen.Add(id))
            {
                throw new ContentValidationException($"Pack '{packId}' declares script '{id}' more than once.");
            }

            var path = NormalizeScriptPath(RequiredString(element, "path"), packId, id);
            scripts.Add(new PackScriptDefinition(id, path, scriptSourceResolver?.Invoke(path)));
        }

        return scripts.ToArray();
    }

    private static string NormalizeScriptPath(string path, string packId, string scriptId)
    {
        string Fail(string reason) => throw new ContentValidationException(
            $"Pack '{packId}' script '{scriptId}' path '{path}' {reason}.");

        if (string.IsNullOrWhiteSpace(path))
        {
            return Fail("cannot be blank");
        }

        if (path[0] is '/' or '\\' || path.Contains(':', StringComparison.Ordinal))
        {
            return Fail("must be relative to the pack directory");
        }

        var segments = new List<string>();
        foreach (var segment in path.Split('/', '\\'))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                return Fail("cannot leave the pack directory");
            }

            if (string.IsNullOrWhiteSpace(segment))
            {
                return Fail("cannot contain empty path segments");
            }

            if (segment.Trim().Length != segment.Length)
            {
                return Fail("cannot contain path segments with leading or trailing whitespace");
            }

            segments.Add(segment);
        }

        return segments.Count == 0 ? Fail("must name a file") : string.Join('/', segments);
    }

    private static string? ReadScriptFile(string directory, string relativePath)
    {
        var fullPath = Path.Combine(directory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(fullPath) ? File.ReadAllText(fullPath) : null;
    }

    private static PackDependencyDefinition LoadDependency(JsonElement element)
    {
        return new PackDependencyDefinition(
            RequiredString(element, "id"),
            OptionalString(element, "minVersion"),
            OptionalBool(element, "optional", false));
    }

    private static readonly HashSet<string> AffinityPatchAllowedProperties = new(StringComparer.Ordinal)
    {
        "id",
        "mode",
        "tags",
        "addTags",
        "removeTags",
        "displayNames",
        "removeDisplayNames",
    };

    private static readonly HashSet<string> AffinityPatchOnlyProperties = new(StringComparer.Ordinal)
    {
        "addTags",
        "removeTags",
        "removeDisplayNames",
    };

    private static readonly HashSet<string> TokenPatchAllowedProperties = new(StringComparer.Ordinal)
    {
        "id",
        "mode",
        "scope",
        "tags",
        "addTags",
        "removeTags",
        "displayNames",
        "removeDisplayNames",
        "effects",
        "addEffects",
        "properties",
        "removeProperties",
        "tickWhileBenched",
        "clearOnSwitchOut",
        "maxStacks",
        "exclusiveTag",
    };

    private static readonly HashSet<string> TokenPatchOnlyProperties = new(StringComparer.Ordinal)
    {
        "addTags",
        "removeTags",
        "removeDisplayNames",
        "addEffects",
        "removeProperties",
    };

    private static readonly HashSet<string> TraitPatchAllowedProperties = new(StringComparer.Ordinal)
    {
        "id",
        "mode",
        "slotId",
        "tags",
        "addTags",
        "removeTags",
        "displayNames",
        "removeDisplayNames",
        "effects",
        "addEffects",
        "properties",
        "removeProperties",
    };

    private static readonly HashSet<string> TraitPatchOnlyProperties = new(StringComparer.Ordinal)
    {
        "addTags",
        "removeTags",
        "removeDisplayNames",
        "addEffects",
        "removeProperties",
    };

    private static readonly HashSet<string> TechniquePatchAllowedProperties = new(StringComparer.Ordinal)
    {
        "id",
        "mode",
        "displayName",
        "displayNames",
        "removeDisplayNames",
        "descriptions",
        "removeDescriptions",
        "affinityId",
        "affinityOverrides",
        "removeAffinityOverrides",
        "checkAffinityImmunity",
        "categoryId",
        "power",
        "accuracy",
        "bypassAccuracyCheck",
        "priority",
        "resourceCost",
        "baseResource",
        "targeting",
        "tags",
        "addTags",
        "removeTags",
        "aiHints",
        "effects",
        "addEffects",
        "properties",
        "removeProperties",
    };

    private static readonly HashSet<string> TechniquePatchOnlyProperties = new(StringComparer.Ordinal)
    {
        "removeDisplayNames",
        "removeDescriptions",
        "removeAffinityOverrides",
        "addTags",
        "removeTags",
        "addEffects",
        "removeProperties",
    };

    private static readonly HashSet<string> AiHintPatchAllowedProperties = new(StringComparer.Ordinal)
    {
        "roles",
        "addRoles",
        "removeRoles",
        "weights",
        "removeWeights",
    };

    private static readonly HashSet<string> AiHintPatchOnlyProperties = new(StringComparer.Ordinal)
    {
        "addRoles",
        "removeRoles",
        "removeWeights",
    };

    private static readonly HashSet<string> CombatantPatchAllowedProperties = new(StringComparer.Ordinal)
    {
        "id",
        "mode",
        "displayName",
        "displayNames",
        "removeDisplayNames",
        "affinityIds",
        "addAffinityIds",
        "removeAffinityIds",
        "stats",
        "removeStats",
        "baseStats",
        "removeBaseStats",
        "techniqueIds",
        "addTechniqueIds",
        "removeTechniqueIds",
        "techniquePoolIds",
        "addTechniquePoolIds",
        "removeTechniquePoolIds",
        "traitsBySlot",
        "removeTraitsBySlot",
        "properties",
        "removeProperties",
        "portraitAssetId",
        "presets",
        "addPresets",
        "removePresetIds",
        "patchPresets",
    };

    private static readonly HashSet<string> CombatantPatchOnlyProperties = new(StringComparer.Ordinal)
    {
        "removeDisplayNames",
        "addAffinityIds",
        "removeAffinityIds",
        "removeStats",
        "removeBaseStats",
        "addTechniqueIds",
        "removeTechniqueIds",
        "addTechniquePoolIds",
        "removeTechniquePoolIds",
        "removeTraitsBySlot",
        "removeProperties",
        "addPresets",
        "removePresetIds",
        "patchPresets",
    };

    private static readonly HashSet<string> PresetPatchAllowedProperties = new(StringComparer.Ordinal)
    {
        "id",
        "displayName",
        "displayNames",
        "removeDisplayNames",
        "techniqueIds",
        "addTechniqueIds",
        "removeTechniqueIds",
        "statProfileId",
        "level",
        "individualValues",
        "removeIndividualValues",
        "effortValues",
        "removeEffortValues",
        "traitsBySlot",
        "removeTraitsBySlot",
    };

    private static RulesetDefinition LoadRuleset(
        JsonElement element,
        string fallbackId,
        out RulesetPolicyFlags declaredPolicies,
        out RulesetPatchSet patches)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException("Pack property 'ruleset' must be an object.");
        }

        LoadEntitiesAndPatches(
            element,
            "affinities",
            AffinityPatchOnlyProperties,
            LoadAffinity,
            LoadAffinityPatch,
            x => x.Id,
            x => x.Id,
            out var affinities,
            out var affinityPatches);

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
        LoadEntitiesAndPatches(
            element,
            "tokens",
            TokenPatchOnlyProperties,
            LoadToken,
            LoadTokenPatch,
            x => x.Id,
            x => x.Id,
            out var tokens,
            out var tokenPatches);
        LoadEntitiesAndPatches(
            element,
            "traits",
            TraitPatchOnlyProperties,
            LoadTrait,
            LoadTraitPatch,
            x => x.Id,
            x => x.Id,
            out var traits,
            out var traitPatches);
        LoadEntitiesAndPatches(
            element,
            "techniques",
            TechniquePatchOnlyProperties,
            LoadTechnique,
            LoadTechniquePatch,
            x => x.Id,
            x => x.Id,
            out var techniques,
            out var techniquePatches);
        LoadEntitiesAndPatches(
            element,
            "combatants",
            CombatantPatchOnlyProperties,
            LoadCombatantArchetype,
            LoadCombatantArchetypePatch,
            x => x.Id,
            x => x.Id,
            out var combatants,
            out var combatantPatches);

        patches = affinityPatches.Length == 0 &&
                  tokenPatches.Length == 0 &&
                  traitPatches.Length == 0 &&
                  techniquePatches.Length == 0 &&
                  combatantPatches.Length == 0
            ? RulesetPatchSet.Empty
            : new RulesetPatchSet
            {
                Affinities = affinityPatches,
                Tokens = tokenPatches,
                Traits = traitPatches,
                Techniques = techniquePatches,
                Combatants = combatantPatches,
            };

        var scriptHooks = LoadRulesetScriptHooks(element);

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
            switchOutCleanup,
            scriptHooks);
        return ruleset;
    }

    private static RulesetScriptHook[] LoadRulesetScriptHooks(JsonElement rulesetElement)
    {
        if (!rulesetElement.TryGetProperty("scriptHooks", out var hooksElement))
        {
            return [];
        }

        if (hooksElement.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException("Ruleset property 'scriptHooks' must be an array.");
        }

        var hooks = new List<RulesetScriptHook>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hookElement in hooksElement.EnumerateArray())
        {
            if (hookElement.ValueKind != JsonValueKind.Object)
            {
                throw new ContentValidationException("Ruleset 'scriptHooks' entries must be objects.");
            }

            var id = RequiredNonWhitespaceString(hookElement, "id");
            if (hookElement.TryGetProperty("mode", out _))
            {
                throw new ContentValidationException($"Ruleset script hook '{id}' does not support 'mode'; hooks are replaced by id.");
            }

            if (!seen.Add(id))
            {
                throw new ContentValidationException($"Ruleset declares script hook '{id}' more than once.");
            }

            var atom = LoadEffect(hookElement);
            if (atom.Kind != AtomKind.InvokeScript)
            {
                throw new ContentValidationException(
                    $"Ruleset script hook '{id}' must use kind 'invokeScript', not '{atom.Kind}'.");
            }

            if (atom.TriggerWhileBenched || atom.TriggerWhileDefeated)
            {
                throw new ContentValidationException(
                    $"Ruleset script hook '{id}' has no source owner and does not support 'triggerWhileBenched' or 'triggerWhileDefeated'.");
            }

            hooks.Add(new RulesetScriptHook(id, atom));
        }

        return hooks.ToArray();
    }

    private static AffinityDefinition LoadAffinity(JsonElement element)
    {
        return new AffinityDefinition(RequiredString(element, "id"), OptionalStringArray(element, "tags"))
        {
            DisplayNames = ReadDisplayNames(element),
        };
    }

    private static void LoadEntitiesAndPatches<TEntity, TPatch>(
        JsonElement rulesetElement,
        string propertyName,
        HashSet<string> patchOnlyProperties,
        Func<JsonElement, TEntity> loadEntity,
        Func<JsonElement, TPatch> loadPatch,
        Func<TEntity, string> getEntityId,
        Func<TPatch, string> getPatchId,
        out TEntity[] entities,
        out TPatch[] patches)
    {
        var entityList = new List<TEntity>();
        var patchList = new List<TPatch>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in OptionalArray(rulesetElement, propertyName))
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new ContentValidationException($"Ruleset '{propertyName}' entries must be objects.");
            }

            var mode = ReadEntityMergeMode(item, propertyName);
            if (mode == EntityMergeMode.Patch)
            {
                var patch = loadPatch(item);
                var patchId = getPatchId(patch);
                if (!seenIds.Add(patchId))
                {
                    throw new ContentValidationException(
                        $"Ruleset '{propertyName}' cannot declare multiple entries or combine definitions and patches for id '{patchId}' in the same pack.");
                }

                patchList.Add(patch);
            }
            else
            {
                RejectPatchOnlyProperties(item, propertyName, patchOnlyProperties);
                var entity = loadEntity(item);
                var entityId = getEntityId(entity);
                if (!seenIds.Add(entityId))
                {
                    throw new ContentValidationException(
                        $"Ruleset '{propertyName}' cannot declare multiple entries or combine definitions and patches for id '{entityId}' in the same pack.");
                }

                entityList.Add(entity);
            }
        }

        entities = entityList.ToArray();
        patches = patchList.ToArray();
    }

    private static EntityMergeMode ReadEntityMergeMode(JsonElement element, string collectionName)
    {
        if (!element.TryGetProperty("mode", out var modeElement) || modeElement.ValueKind == JsonValueKind.Null)
        {
            return EntityMergeMode.Replace;
        }

        if (modeElement.ValueKind != JsonValueKind.String)
        {
            throw new ContentValidationException($"Ruleset '{collectionName}' entry property 'mode' must be a string ('replace' or 'patch').");
        }

        var modeText = modeElement.GetString() ?? string.Empty;
        return ParseEnum<EntityMergeMode>(modeText);
    }

    private static void RejectPatchOnlyProperties(JsonElement element, string collectionName, HashSet<string> patchOnlyProperties)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (patchOnlyProperties.Contains(property.Name))
            {
                throw new ContentValidationException(
                    $"Ruleset '{collectionName}' property '{property.Name}' requires '\"mode\": \"patch\"'.");
            }
        }
    }

    private static void ValidateAllowedPatchProperties(JsonElement element, string context, HashSet<string> allowedProperties)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!allowedProperties.Contains(property.Name))
            {
                throw new ContentValidationException($"{context} contains unsupported patch property '{property.Name}'.");
            }
        }
    }

    private static AffinityPatchDefinition LoadAffinityPatch(JsonElement element)
    {
        var id = RequiredNonWhitespaceString(element, "id");
        ValidateAllowedPatchProperties(element, $"Affinity patch '{id}'", AffinityPatchAllowedProperties);

        return new AffinityPatchDefinition(id)
        {
            Tags = ReadStringListPatch(element, "tags", "addTags", "removeTags", $"Affinity patch '{id}'"),
            DisplayNames = ReadStringMapPatch(element, "displayNames", "removeDisplayNames", $"Affinity patch '{id}'"),
        };
    }

    private static TokenPatchDefinition LoadTokenPatch(JsonElement element)
    {
        var id = RequiredNonWhitespaceString(element, "id");
        ValidateAllowedPatchProperties(element, $"Token patch '{id}'", TokenPatchAllowedProperties);
        var maxStacks = ReadOptionalPatchNullableInt(element, "maxStacks", $"Token patch '{id}'");
        if (maxStacks.IsSet && maxStacks.Value is < 1)
        {
            throw new ContentValidationException($"Token patch '{id}' property 'maxStacks' must be at least 1 when specified.");
        }

        var exclusiveTag = ReadOptionalPatchNullableString(element, "exclusiveTag", $"Token patch '{id}'");
        if (exclusiveTag.IsSet && exclusiveTag.Value is not null)
        {
            exclusiveTag = OptionalPatch<string?>.Set(exclusiveTag.Value.Trim());
        }

        return new TokenPatchDefinition(id)
        {
            Scope = ReadOptionalPatchEnum<TokenScope>(element, "scope", $"Token patch '{id}'"),
            Tags = ReadStringListPatch(element, "tags", "addTags", "removeTags", $"Token patch '{id}'"),
            DisplayNames = ReadStringMapPatch(element, "displayNames", "removeDisplayNames", $"Token patch '{id}'"),
            Effects = ReadEffectListPatch(element, "effects", "addEffects", $"Token patch '{id}'"),
            Properties = ReadPropertyMapPatch(element, "properties", "removeProperties", $"Token patch '{id}'"),
            TickWhileBenched = ReadOptionalPatchBool(element, "tickWhileBenched", $"Token patch '{id}'"),
            ClearOnSwitchOut = ReadOptionalPatchBool(element, "clearOnSwitchOut", $"Token patch '{id}'"),
            MaxStacks = maxStacks,
            ExclusiveTag = exclusiveTag,
        };
    }

    private static TraitPatchDefinition LoadTraitPatch(JsonElement element)
    {
        var id = RequiredNonWhitespaceString(element, "id");
        ValidateAllowedPatchProperties(element, $"Trait patch '{id}'", TraitPatchAllowedProperties);

        return new TraitPatchDefinition(id)
        {
            SlotId = ReadOptionalPatchNonWhitespaceString(element, "slotId", $"Trait patch '{id}'"),
            Tags = ReadStringListPatch(element, "tags", "addTags", "removeTags", $"Trait patch '{id}'"),
            DisplayNames = ReadStringMapPatch(element, "displayNames", "removeDisplayNames", $"Trait patch '{id}'"),
            Effects = ReadEffectListPatch(element, "effects", "addEffects", $"Trait patch '{id}'"),
            Properties = ReadPropertyMapPatch(element, "properties", "removeProperties", $"Trait patch '{id}'"),
        };
    }

    private static TechniquePatchDefinition LoadTechniquePatch(JsonElement element)
    {
        var id = RequiredNonWhitespaceString(element, "id");
        ValidateAllowedPatchProperties(element, $"Technique patch '{id}'", TechniquePatchAllowedProperties);

        return new TechniquePatchDefinition(id)
        {
            DisplayName = ReadOptionalPatchNonWhitespaceString(element, "displayName", $"Technique patch '{id}'"),
            DisplayNames = ReadStringMapPatch(element, "displayNames", "removeDisplayNames", $"Technique patch '{id}'"),
            Descriptions = ReadStringMapPatch(element, "descriptions", "removeDescriptions", $"Technique patch '{id}'"),
            AffinityId = ReadOptionalPatchNullableString(element, "affinityId", $"Technique patch '{id}'"),
            AffinityMultiplierOverrides = ReadDecimalMapPatch(element, "affinityOverrides", "removeAffinityOverrides", $"Technique patch '{id}'"),
            CheckAffinityImmunity = ReadOptionalPatchBool(element, "checkAffinityImmunity", $"Technique patch '{id}'"),
            CategoryId = ReadOptionalPatchNonWhitespaceString(element, "categoryId", $"Technique patch '{id}'"),
            Power = ReadOptionalPatchInt(element, "power", $"Technique patch '{id}'"),
            Accuracy = ReadOptionalPatchInt(element, "accuracy", $"Technique patch '{id}'"),
            BypassAccuracyCheck = ReadOptionalPatchBool(element, "bypassAccuracyCheck", $"Technique patch '{id}'"),
            Priority = ReadOptionalPatchInt(element, "priority", $"Technique patch '{id}'"),
            ResourceCost = ReadOptionalPatchInt(element, "resourceCost", $"Technique patch '{id}'"),
            BaseResource = ReadOptionalPatchNullableInt(element, "baseResource", $"Technique patch '{id}'"),
            Targeting = ReadOptionalPatchEnum<TargetPolicy>(element, "targeting", $"Technique patch '{id}'"),
            Tags = ReadStringListPatch(element, "tags", "addTags", "removeTags", $"Technique patch '{id}'"),
            AiHints = ReadOptionalAiHintPatch(element, $"Technique patch '{id}'"),
            Effects = ReadEffectListPatch(element, "effects", "addEffects", $"Technique patch '{id}'"),
            Properties = ReadPropertyMapPatch(element, "properties", "removeProperties", $"Technique patch '{id}'"),
        };
    }

    private static AiHintPatchDefinition? ReadOptionalAiHintPatch(JsonElement element, string context)
    {
        if (!element.TryGetProperty("aiHints", out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException($"{context} property 'aiHints' must be an object.");
        }

        ValidateAllowedPatchProperties(value, $"{context} 'aiHints'", AiHintPatchAllowedProperties);

        return new AiHintPatchDefinition
        {
            Roles = ReadStringListPatch(value, "roles", "addRoles", "removeRoles", $"{context} 'aiHints'"),
            Weights = ReadDecimalMapPatch(value, "weights", "removeWeights", $"{context} 'aiHints'"),
        };
    }

    private static CombatantArchetypePatchDefinition LoadCombatantArchetypePatch(JsonElement element)
    {
        var id = RequiredNonWhitespaceString(element, "id");
        ValidateAllowedPatchProperties(element, $"Combatant patch '{id}'", CombatantPatchAllowedProperties);

        return new CombatantArchetypePatchDefinition(id)
        {
            DisplayName = ReadOptionalPatchNonWhitespaceString(element, "displayName", $"Combatant patch '{id}'"),
            DisplayNames = ReadStringMapPatch(element, "displayNames", "removeDisplayNames", $"Combatant patch '{id}'"),
            AffinityIds = ReadStringListPatch(element, "affinityIds", "addAffinityIds", "removeAffinityIds", $"Combatant patch '{id}'"),
            Stats = ReadIntMapPatch(element, "stats", "removeStats", $"Combatant patch '{id}'"),
            BaseStats = ReadIntMapPatch(element, "baseStats", "removeBaseStats", $"Combatant patch '{id}'"),
            TechniqueIds = ReadStringListPatch(element, "techniqueIds", "addTechniqueIds", "removeTechniqueIds", $"Combatant patch '{id}'"),
            TechniquePoolIds = ReadStringListPatch(element, "techniquePoolIds", "addTechniquePoolIds", "removeTechniquePoolIds", $"Combatant patch '{id}'"),
            TraitsBySlot = ReadStringMapPatch(element, "traitsBySlot", "removeTraitsBySlot", $"Combatant patch '{id}'"),
            Properties = ReadPropertyMapPatch(element, "properties", "removeProperties", $"Combatant patch '{id}'"),
            PortraitAssetId = ReadOptionalPatchNullableString(element, "portraitAssetId", $"Combatant patch '{id}'"),
            Presets = ReadOptionalPresetArray(element, "presets", $"Combatant patch '{id}'"),
            AddPresets = ReadOptionalPresetArray(element, "addPresets", $"Combatant patch '{id}'") ?? [],
            DeletePresetIds = ReadOptionalStrictStringArray(element, "removePresetIds", $"Combatant patch '{id}'") ?? [],
            PatchPresets = ReadOptionalPresetPatchArray(element, "patchPresets", $"Combatant patch '{id}'"),
        };
    }

    private static CombatantPresetDefinition[]? ReadOptionalPresetArray(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an array.");
        }

        var result = new List<CombatantPresetDefinition>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new ContentValidationException($"{context} property '{property}' entries must be objects.");
            }

            result.Add(LoadCombatantPreset(item));
        }

        return result.ToArray();
    }

    private static CombatantPresetPatchDefinition[] ReadOptionalPresetPatchArray(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an array.");
        }

        var result = new List<CombatantPresetPatchDefinition>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new ContentValidationException($"{context} property '{property}' entries must be objects.");
            }

            var presetId = RequiredNonWhitespaceString(item, "id");
            var presetContext = $"{context} preset patch '{presetId}'";
            ValidateAllowedPatchProperties(item, presetContext, PresetPatchAllowedProperties);

            result.Add(new CombatantPresetPatchDefinition(presetId)
            {
                DisplayName = ReadOptionalPatchNonWhitespaceString(item, "displayName", presetContext),
                DisplayNames = ReadStringMapPatch(item, "displayNames", "removeDisplayNames", presetContext),
                TechniqueIds = ReadStringListPatch(item, "techniqueIds", "addTechniqueIds", "removeTechniqueIds", presetContext),
                StatProfileId = ReadOptionalPatchNullableString(item, "statProfileId", presetContext),
                Level = ReadOptionalPatchNullableInt(item, "level", presetContext),
                IndividualValues = ReadIntMapPatch(item, "individualValues", "removeIndividualValues", presetContext),
                EffortValues = ReadIntMapPatch(item, "effortValues", "removeEffortValues", presetContext),
                TraitsBySlot = ReadStringMapPatch(item, "traitsBySlot", "removeTraitsBySlot", presetContext),
            });
        }

        return result.ToArray();
    }

    private static StringListPatch ReadStringListPatch(
        JsonElement element,
        string replaceProperty,
        string addProperty,
        string removeProperty,
        string context)
    {
        var replace = ReadOptionalStrictStringArray(element, replaceProperty, context);
        var add = ReadOptionalStrictStringArray(element, addProperty, context);
        var delete = ReadOptionalStrictStringArray(element, removeProperty, context);

        if (replace is null && add is null && delete is null)
        {
            return StringListPatch.Empty;
        }

        return new StringListPatch
        {
            Replace = replace,
            Add = add ?? [],
            Delete = delete ?? [],
        };
    }

    private static MapPatch<string> ReadStringMapPatch(
        JsonElement element,
        string setProperty,
        string removeProperty,
        string context)
    {
        var set = ReadOptionalStrictStringMap(element, setProperty, context);
        var delete = ReadOptionalStrictStringArray(element, removeProperty, context);
        if (set is null && delete is null)
        {
            return MapPatch<string>.Empty;
        }

        return new MapPatch<string>
        {
            Set = set ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            Delete = delete ?? [],
        };
    }

    private static MapPatch<int> ReadIntMapPatch(
        JsonElement element,
        string setProperty,
        string removeProperty,
        string context)
    {
        var set = ReadOptionalStrictIntMap(element, setProperty, context);
        var delete = ReadOptionalStrictStringArray(element, removeProperty, context);
        if (set is null && delete is null)
        {
            return MapPatch<int>.Empty;
        }

        return new MapPatch<int>
        {
            Set = set ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            Delete = delete ?? [],
        };
    }

    private static MapPatch<decimal> ReadDecimalMapPatch(
        JsonElement element,
        string setProperty,
        string removeProperty,
        string context)
    {
        var set = ReadOptionalStrictDecimalMap(element, setProperty, context);
        var delete = ReadOptionalStrictStringArray(element, removeProperty, context);
        if (set is null && delete is null)
        {
            return MapPatch<decimal>.Empty;
        }

        return new MapPatch<decimal>
        {
            Set = set ?? new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase),
            Delete = delete ?? [],
        };
    }

    private static MapPatch<PropertyValue> ReadPropertyMapPatch(
        JsonElement element,
        string setProperty,
        string removeProperty,
        string context)
    {
        var set = ReadOptionalStrictPropertyMap(element, setProperty, context);
        var delete = ReadOptionalStrictStringArray(element, removeProperty, context);
        if (set is null && delete is null)
        {
            return MapPatch<PropertyValue>.Empty;
        }

        return new MapPatch<PropertyValue>
        {
            Set = set ?? new Dictionary<string, PropertyValue>(StringComparer.OrdinalIgnoreCase),
            Delete = delete?.Select(key => string.IsNullOrWhiteSpace(key) ? key : key.Trim()).ToArray() ?? [],
        };
    }

    private static Dictionary<string, PropertyValue>? ReadOptionalStrictPropertyMap(
        JsonElement element,
        string property,
        string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an object of numbers, strings, or booleans.");
        }

        return ReadPropertyMapObject(value, property, context);
    }

    private static IReadOnlyDictionary<string, PropertyValue> ReadOptionalNullablePropertyMap(
        JsonElement element,
        string property,
        string context)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return new Dictionary<string, PropertyValue>(StringComparer.OrdinalIgnoreCase);
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an object of numbers, strings, or booleans.");
        }

        return ReadPropertyMapObject(value, property, context);
    }

    private static Dictionary<string, PropertyValue> ReadPropertyMapObject(
        JsonElement value,
        string property,
        string context)
    {
        var result = new Dictionary<string, PropertyValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in value.EnumerateObject())
        {
            var key = entry.Name.Trim();
            if (key.Length == 0)
            {
                throw new ContentValidationException($"{context} property '{property}' cannot contain a blank key.");
            }

            var parsed = ReadPropertyValue(entry.Value, $"{context} property '{property}.{key}'");
            if (!result.TryAdd(key, parsed))
            {
                throw new ContentValidationException($"{context} property '{property}' contains duplicate key '{entry.Name}'.");
            }
        }

        return result;
    }

    private static PropertyValue ReadPropertyValue(JsonElement value, string context)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDecimal(out var number)
                ? PropertyValue.FromNumber(number)
                : throw new ContentValidationException($"{context} numeric value is outside the supported decimal range."),
            JsonValueKind.String => PropertyValue.FromString(value.GetString() ?? string.Empty),
            JsonValueKind.True => PropertyValue.FromBoolean(true),
            JsonValueKind.False => PropertyValue.FromBoolean(false),
            _ => throw new ContentValidationException($"{context} must be a number, string, or boolean."),
        };
    }

    private static string? ReadOptionalNonWhitespaceTokenId(JsonElement element, string context) =>
        ReadOptionalNonWhitespaceString(element, "tokenId", context);

    private static string? ReadOptionalNonWhitespaceString(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ContentValidationException($"{context} property '{property}' must be a string.");
        }

        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ContentValidationException($"{context} property '{property}' cannot be empty or whitespace.");
        }

        return text.Trim();
    }

    private static ActorSelector ReadRequiredActorOrTargetSelector(JsonElement element, string context)
    {
        var hasActor = element.TryGetProperty("actor", out var actorElement) && actorElement.ValueKind != JsonValueKind.Null;
        var hasTarget = element.TryGetProperty("target", out var targetElement) && targetElement.ValueKind != JsonValueKind.Null;

        if (hasActor && hasTarget)
        {
            throw new ContentValidationException($"{context} cannot specify both 'actor' and 'target'.");
        }

        if (!hasActor && !hasTarget)
        {
            throw new ContentValidationException($"{context} requires 'actor' (or 'target').");
        }

        var selectorElement = hasActor ? actorElement : targetElement;
        var propertyName = hasActor ? "actor" : "target";
        if (selectorElement.ValueKind != JsonValueKind.String)
        {
            throw new ContentValidationException($"{context} property '{propertyName}' must be a string.");
        }

        return ParseEnum<ActorSelector>(selectorElement.GetString() ?? string.Empty);
    }

    private static EffectListPatch ReadEffectListPatch(
        JsonElement element,
        string replaceProperty,
        string addProperty,
        string context)
    {
        var replace = ReadOptionalStrictEffectsArray(element, replaceProperty, context);
        var add = ReadOptionalStrictEffectsArray(element, addProperty, context);
        if (replace is null && add is null)
        {
            return EffectListPatch.Empty;
        }

        return new EffectListPatch
        {
            Replace = replace,
            Add = add ?? [],
        };
    }

    private static EffectAtom[]? ReadOptionalStrictEffectsArray(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an array.");
        }

        var result = new List<EffectAtom>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new ContentValidationException($"{context} property '{property}' entries must be objects.");
            }

            result.Add(LoadEffect(item));
        }

        return result.ToArray();
    }

    private static string[]? ReadOptionalStrictStringArray(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an array of strings.");
        }

        var result = new List<string>();
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new ContentValidationException($"{context} property '{property}[{index}]' must be a string.");
            }

            result.Add(item.GetString() ?? string.Empty);
            index++;
        }

        return result.ToArray();
    }

    private static Dictionary<string, string>? ReadOptionalStrictStringMap(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an object of strings.");
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in value.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.String)
            {
                throw new ContentValidationException($"{context} property '{property}.{entry.Name}' must be a string.");
            }

            if (!result.TryAdd(entry.Name, entry.Value.GetString() ?? string.Empty))
            {
                throw new ContentValidationException($"{context} property '{property}' contains duplicate key '{entry.Name}'.");
            }
        }

        return result;
    }

    private static Dictionary<string, int>? ReadOptionalStrictIntMap(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an object of integers.");
        }

        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in value.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Number || !entry.Value.TryGetInt32(out var parsed))
            {
                throw new ContentValidationException($"{context} property '{property}.{entry.Name}' must be an integer.");
            }

            if (!result.TryAdd(entry.Name, parsed))
            {
                throw new ContentValidationException($"{context} property '{property}' contains duplicate key '{entry.Name}'.");
            }
        }

        return result;
    }

    private static Dictionary<string, decimal>? ReadOptionalStrictDecimalMap(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an object of numbers.");
        }

        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in value.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Number || !entry.Value.TryGetDecimal(out var parsed))
            {
                throw new ContentValidationException($"{context} property '{property}.{entry.Name}' must be a number.");
            }

            if (!result.TryAdd(entry.Name, parsed))
            {
                throw new ContentValidationException($"{context} property '{property}' contains duplicate key '{entry.Name}'.");
            }
        }

        return result;
    }

    private static string RequiredNonWhitespaceString(JsonElement element, string property)
    {
        var value = RequiredString(element, property);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ContentValidationException($"Property '{property}' cannot be empty or whitespace.");
        }

        return value.Trim();
    }

    private static string? ReadOptionalPatchNonWhitespaceString(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ContentValidationException($"{context} property '{property}' must be a string.");
        }

        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ContentValidationException($"{context} property '{property}' cannot be empty or whitespace.");
        }

        return text;
    }

    private static OptionalPatch<string?> ReadOptionalPatchNullableString(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return OptionalPatch<string?>.Unchanged;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return OptionalPatch<string?>.Set(null);
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ContentValidationException($"{context} property '{property}' must be a string or null.");
        }

        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ContentValidationException($"{context} property '{property}' cannot be empty or whitespace (use null to clear).");
        }

        return OptionalPatch<string?>.Set(text);
    }

    private static int? ReadOptionalPatchInt(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
        {
            throw new ContentValidationException($"{context} property '{property}' must be an integer.");
        }

        return parsed;
    }

    private static OptionalPatch<int?> ReadOptionalPatchNullableInt(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return OptionalPatch<int?>.Unchanged;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return OptionalPatch<int?>.Set(null);
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
        {
            throw new ContentValidationException($"{context} property '{property}' must be an integer or null.");
        }

        return OptionalPatch<int?>.Set(parsed);
    }

    private static bool? ReadOptionalPatchBool(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind is not JsonValueKind.True and not JsonValueKind.False)
        {
            throw new ContentValidationException($"{context} property '{property}' must be a boolean.");
        }

        return value.GetBoolean();
    }

    private static T? ReadOptionalPatchEnum<T>(JsonElement element, string property, string context) where T : struct, Enum
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ContentValidationException($"{context} property '{property}' must be a string.");
        }

        return ParseEnum<T>(value.GetString() ?? string.Empty);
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
        var id = RequiredString(element, "id");
        return new StatProfileDefinition(id)
        {
            DisplayNames = ReadOptionalNullableStrictStringMap(element, "displayNames", $"Stat profile '{id}'"),
            StatMultipliers = ReadDecimalMap(element, "statMultipliers"),
            Properties = ReadOptionalNullablePropertyMap(element, "properties", $"Stat profile '{id}'"),
        };
    }

    private static TokenDefinition LoadToken(JsonElement element)
    {
        var id = RequiredString(element, "id");
        return new TokenDefinition(
            id,
            ParseEnum<TokenScope>(RequiredString(element, "scope")))
        {
            Tags = OptionalStringArray(element, "tags"),
            DisplayNames = ReadDisplayNames(element),
            Effects = OptionalArray(element, "effects").Select(LoadEffect).ToArray(),
            Properties = ReadOptionalNullablePropertyMap(element, "properties", $"Token '{id}'"),
            TickWhileBenched = OptionalBool(element, "tickWhileBenched", false),
            ClearOnSwitchOut = OptionalBool(element, "clearOnSwitchOut", false),
            MaxStacks = ReadOptionalPositiveNullableInt(element, "maxStacks", $"Token '{id}'"),
            ExclusiveTag = ReadOptionalNonWhitespaceString(element, "exclusiveTag", $"Token '{id}'"),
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
        var id = RequiredString(element, "id");
        return new TraitDefinition(
            id,
            RequiredString(element, "slotId"))
        {
            Tags = OptionalStringArray(element, "tags"),
            DisplayNames = ReadDisplayNames(element),
            Effects = OptionalArray(element, "effects").Select(LoadEffect).ToArray(),
            Properties = ReadOptionalNullablePropertyMap(element, "properties", $"Trait '{id}'"),
        };
    }

    private static TechniqueDefinition LoadTechnique(JsonElement element)
    {
        var id = RequiredString(element, "id");
        return new TechniqueDefinition(id)
        {
            DisplayName = OptionalString(element, "displayName") ?? id,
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
            Properties = ReadOptionalNullablePropertyMap(element, "properties", $"Technique '{id}'"),
        };
    }

    private static AiHintDefinition LoadAiHints(JsonElement? element)
    {
        if (element is null)
        {
            return AiHintDefinition.None;
        }

        RejectPatchOnlyProperties(element.Value, "techniques.aiHints", AiHintPatchOnlyProperties);

        return new AiHintDefinition(
            OptionalStringArray(element.Value, "roles"),
            ReadDecimalMap(element.Value, "weights"));
    }

    private static CombatantArchetypeDefinition LoadCombatantArchetype(JsonElement element)
    {
        var id = RequiredString(element, "id");
        var stats = ReadIntMap(element.GetProperty("stats"));
        var techniquePoolIds = OptionalStringArray(element, "techniquePoolIds");

        var archetype = new CombatantArchetypeDefinition(
            id,
            OptionalString(element, "displayName") ?? id,
            OptionalStringArray(element, "affinityIds"),
            stats,
            OptionalStringArray(element, "techniqueIds"),
            element.TryGetProperty("traitsBySlot", out var traits)
                ? ReadStringMap(traits)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            OptionalString(element, "portraitAssetId"))
        {
            DisplayNames = ReadDisplayNames(element),
            Presets = OptionalArray(element, "presets").Select(LoadCombatantPreset).ToArray(),
            Properties = ReadOptionalNullablePropertyMap(element, "properties", $"Combatant '{id}'"),
        };

        if (element.TryGetProperty("baseStats", out var baseStats) && baseStats.ValueKind == JsonValueKind.Object)
        {
            archetype = archetype with { BaseStats = ReadIntMap(baseStats) };
        }

        if (techniquePoolIds.Count > 0)
        {
            archetype = archetype with { TechniquePoolIds = techniquePoolIds };
        }

        return archetype;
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
            TraitsBySlot = ReadOptionalNullableStrictStringMap(
                element,
                "traitsBySlot",
                $"Combatant preset '{id}'",
                requireNonWhitespaceEntries: true),
        };
    }

    private static IReadOnlyDictionary<string, string> ReadOptionalNullableStrictStringMap(
        JsonElement element,
        string property,
        string context,
        bool requireNonWhitespaceEntries = false)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an object of strings.");
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in value.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                throw new ContentValidationException($"{context} property '{property}' cannot contain a blank key.");
            }

            if (entry.Value.ValueKind != JsonValueKind.String)
            {
                throw new ContentValidationException($"{context} property '{property}.{entry.Name}' must be a string.");
            }

            var text = entry.Value.GetString() ?? string.Empty;
            if (requireNonWhitespaceEntries && string.IsNullOrWhiteSpace(text))
            {
                throw new ContentValidationException($"{context} property '{property}.{entry.Name}' cannot be empty or whitespace.");
            }

            if (!result.TryAdd(entry.Name, text))
            {
                throw new ContentValidationException($"{context} property '{property}' contains duplicate key '{entry.Name}'.");
            }
        }

        return result;
    }

    private static EffectAtom LoadEffect(JsonElement element)
    {
        var phase = ParseEnum<EffectPhase>(RequiredString(element, "phase"));
        var kind = ParseAtomKind(RequiredString(element, "kind"));
        var hasExplicitTarget = element.TryGetProperty("target", out var targetProp) && targetProp.ValueKind != JsonValueKind.Null;
        ActorSelector target;
        if (hasExplicitTarget)
        {
            if (targetProp.ValueKind != JsonValueKind.String)
            {
                throw new ContentValidationException("Effect property 'target' must be a string.");
            }

            target = ParseEnum<ActorSelector>(targetProp.GetString() ?? string.Empty);
        }
        else
        {
            target = DefaultTargetFor(kind);
        }

        ActorSelector? sourceActor = null;
        FormulaExpression? amount = null;
        string? propertyKey = null;
        PropertyValue? propertyValue = null;
        string? tokenId = null;
        string? statId = null;
        string? detailId = null;
        string? tokenTag = null;
        string? traitSlotId = null;
        string? traitId = null;
        string? traitTag = null;
        string? affinityId = null;
        IReadOnlyList<string> affinityIds = [];
        string? techniqueId = null;
        var resourceScope = ResourceTechniqueScope.Current;
        IReadOnlyList<string> sourceTags = [];
        string? scriptId = null;
        string? scriptHook = null;
        var scriptStage = EffectExecutionStage.Standard;

        if (kind != AtomKind.InvokeScript)
        {
            foreach (var scriptProperty in (ReadOnlySpan<string>)["scriptId", "hook", "stage"])
            {
                if (element.TryGetProperty(scriptProperty, out _))
                {
                    throw new ContentValidationException(
                        $"{kind} effect does not support '{scriptProperty}'; it is only valid on 'invokeScript' effects.");
                }
            }
        }

        if (kind == AtomKind.InvokeScript)
        {
            const string ctx = "InvokeScript effect";
            RejectExplicitTarget(hasExplicitTarget, ctx);
            RejectNonNullProperty(element, "sourceActor", ctx);
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
            scriptId = RequiredNonWhitespaceString(element, "scriptId");
            scriptHook = RequiredNonWhitespaceString(element, "hook");
            if (element.TryGetProperty("stage", out var stageElement))
            {
                if (stageElement.ValueKind != JsonValueKind.String)
                {
                    throw new ContentValidationException($"{ctx} property 'stage' must be a string.");
                }

                scriptStage = ParseEnum<EffectExecutionStage>(stageElement.GetString() ?? string.Empty);
            }
        }
        else if (kind == AtomKind.SetProperty)
        {
            propertyKey = RequiredNonWhitespaceString(element, "key");
            tokenId = ReadOptionalNonWhitespaceTokenId(element, "SetProperty effect");

            var hasValue = element.TryGetProperty("value", out var valueElement);
            var hasValueFormula = element.TryGetProperty("valueFormula", out var valueFormulaElement);
            var hasAmount = element.TryGetProperty("amount", out var amountElement);
            var valueSourceCount = (hasValue ? 1 : 0) + (hasValueFormula ? 1 : 0) + (hasAmount ? 1 : 0);

            if (valueSourceCount == 0)
            {
                throw new ContentValidationException("SetProperty effect requires 'value', 'valueFormula', or 'amount'.");
            }

            if (valueSourceCount > 1)
            {
                throw new ContentValidationException("SetProperty effect cannot combine 'value', 'valueFormula', and 'amount'.");
            }

            if (hasValue)
            {
                if (valueElement.ValueKind == JsonValueKind.Object)
                {
                    amount = LoadFormula(valueElement);
                }
                else
                {
                    propertyValue = ReadPropertyValue(valueElement, "SetProperty effect 'value'");
                }
            }
            else if (hasValueFormula)
            {
                amount = LoadFormula(valueFormulaElement);
            }
            else
            {
                amount = LoadFormula(amountElement);
            }
        }
        else if (kind == AtomKind.ClearProperty)
        {
            propertyKey = RequiredNonWhitespaceString(element, "key");
            tokenId = ReadOptionalNonWhitespaceTokenId(element, "ClearProperty effect");
            if (element.TryGetProperty("value", out _) ||
                element.TryGetProperty("valueFormula", out _) ||
                element.TryGetProperty("amount", out _))
            {
                throw new ContentValidationException("ClearProperty effect does not support 'value', 'valueFormula', or 'amount'.");
            }
        }
        else if (kind == AtomKind.CancelProposal)
        {
            if (phase is not (EffectPhase.BeforeDirectDamage or EffectPhase.BeforeStatStageChange or EffectPhase.BeforeTokenApply))
            {
                throw new ContentValidationException(
                    $"CancelProposal effect requires a Before* interception phase (BeforeDirectDamage, BeforeStatStageChange, or BeforeTokenApply), not '{phase}'.");
            }

            RejectNonNullProperty(element, "amount", "CancelProposal effect");
            RejectNonNullProperty(element, "tokenId", "CancelProposal effect");
            detailId = OptionalString(element, "detailId");
        }
        else if (kind == AtomKind.ModifyStatStageDelta)
        {
            if (phase != EffectPhase.BeforeStatStageChange)
            {
                throw new ContentValidationException(
                    $"ModifyStatStageDelta effect requires phase 'BeforeStatStageChange', not '{phase}'.");
            }

            RejectNonNullProperty(element, "tokenId", "ModifyStatStageDelta effect");
            amount = RequiredFormula(element, "amount", "ModifyStatStageDelta effect");
            detailId = OptionalString(element, "detailId");
        }
        else if (kind == AtomKind.SetTraitSlot)
        {
            const string ctx = "SetTraitSlot effect";
            ValidateCombatantOrTeamSelector(target, "target", ctx);
            traitSlotId = ReadRequiredSlotId(element, ctx);
            traitId = ReadOptionalNonWhitespaceString(element, "traitId", ctx);
            sourceActor = ReadOptionalSingleCombatantSelector(element, "sourceActor", ctx);
            if ((traitId is null) == (sourceActor is null))
            {
                throw new ContentValidationException($"{ctx} requires either 'traitId' or 'sourceActor' (and not both).");
            }

            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.SwapTraitSlot)
        {
            const string ctx = "SwapTraitSlot effect";
            ValidateSingleCombatantSelector(target, "target", ctx);
            traitSlotId = ReadRequiredSlotId(element, ctx);
            sourceActor = ReadOptionalSingleCombatantSelector(element, "sourceActor", ctx) ?? ActorSelector.User;
            RejectNonNullProperty(element, "traitId", ctx);
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.SuppressTraits)
        {
            const string ctx = "SuppressTraits effect";
            if (target != ActorSelector.Field && !FormulaExpression.IsCombatantSelector(target))
            {
                throw new ContentValidationException(
                    $"{ctx} property 'target' requires a single combatant selector or 'field', not '{target}'.");
            }

            traitSlotId = ReadOptionalSlotId(element, ctx);
            traitTag = ReadOptionalTraitTag(element, ctx);
            RejectNonNullProperty(element, "traitId", ctx);
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.SetAffinities)
        {
            const string ctx = "SetAffinities effect";
            ValidateCombatantOrTeamSelector(target, "target", ctx);
            var hasAffinityIds = element.TryGetProperty("affinityIds", out var affinityIdsProp) && affinityIdsProp.ValueKind != JsonValueKind.Null;
            sourceActor = ReadOptionalSingleCombatantSelector(element, "sourceActor", ctx);
            if (hasAffinityIds == (sourceActor is not null))
            {
                throw new ContentValidationException($"{ctx} requires either 'affinityIds' or 'sourceActor' (and not both).");
            }

            if (hasAffinityIds)
            {
                affinityIds = ReadNonEmptyNormalizedIdArray(affinityIdsProp, "affinityIds", ctx);
            }

            RejectNonNullProperty(element, "affinityId", ctx);
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind is AtomKind.AddAffinity or AtomKind.ClearAffinity)
        {
            var ctx = $"{kind} effect";
            ValidateCombatantOrTeamSelector(target, "target", ctx);
            affinityId = RequiredNonWhitespaceString(element, "affinityId");
            RejectNonNullProperty(element, "affinityIds", ctx);
            RejectNonNullProperty(element, "sourceActor", ctx);
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.ModifyResource)
        {
            const string ctx = "ModifyResource effect";
            ValidateCombatantOrTeamSelector(target, "target", ctx);
            amount = RequiredFormula(element, "amount", ctx);
            techniqueId = ReadOptionalNonWhitespaceString(element, "techniqueId", ctx);
            var scopeText = ReadOptionalNonWhitespaceString(element, "techniqueScope", ctx);
            resourceScope = scopeText is not null
                ? ParseEnum<ResourceTechniqueScope>(scopeText)
                : techniqueId is not null
                    ? ResourceTechniqueScope.Specific
                    : ResourceTechniqueScope.Current;

            if (resourceScope == ResourceTechniqueScope.Specific && techniqueId is null)
            {
                throw new ContentValidationException($"{ctx} with techniqueScope 'specific' requires 'techniqueId'.");
            }

            if (resourceScope != ResourceTechniqueScope.Specific && techniqueId is not null)
            {
                throw new ContentValidationException($"{ctx} cannot specify 'techniqueId' when techniqueScope is '{resourceScope}'.");
            }

            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.ModifyResourceCost)
        {
            const string ctx = "ModifyResourceCost effect";
            if (phase != EffectPhase.BeforeAction)
            {
                throw new ContentValidationException($"{ctx} requires phase 'BeforeAction', not '{phase}'.");
            }

            RejectExplicitTarget(hasExplicitTarget, ctx);
            RejectNonNullProperty(element, "sourceActor", ctx);
            amount = RequiredFormula(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind is AtomKind.TransferStatStages or AtomKind.CopyStatStages or AtomKind.StealPositiveStatStages)
        {
            var ctx = $"{kind} effect";
            ValidateSingleCombatantSelector(target, "target", ctx);
            var defaultSource = kind == AtomKind.TransferStatStages ? ActorSelector.User : ActorSelector.Target;
            sourceActor = ReadOptionalSingleCombatantSelector(element, "sourceActor", ctx) ?? defaultSource;
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
            RejectNonNullProperty(element, "statId", ctx);
        }
        else if (kind == AtomKind.ModifyChance)
        {
            const string ctx = "ModifyChance effect";
            if (phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.ModifyDamage or EffectPhase.AfterHit or EffectPhase.AfterAction))
            {
                throw new ContentValidationException($"{ctx} requires an action phase, not '{phase}'.");
            }

            RejectExplicitTarget(hasExplicitTarget, ctx);
            RejectNonNullProperty(element, "sourceActor", ctx);
            amount = RequiredFormula(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.ModifyBasePower)
        {
            const string ctx = "ModifyBasePower effect";
            if (phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
            {
                throw new ContentValidationException(
                    $"{ctx} requires a pre-damage or per-hit phase (BeforeAction, BeforeAccuracy, DetermineHitCount, or AfterHit), not '{phase}'.");
            }

            RejectExplicitTarget(hasExplicitTarget, ctx);
            RejectNonNullProperty(element, "sourceActor", ctx);
            amount = RequiredFormula(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.OverrideTechniqueAffinity)
        {
            const string ctx = "OverrideTechniqueAffinity effect";
            if (phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
            {
                throw new ContentValidationException(
                    $"{ctx} requires a pre-damage or per-hit phase (BeforeAction, BeforeAccuracy, DetermineHitCount, or AfterHit), not '{phase}'.");
            }

            RejectExplicitTarget(hasExplicitTarget, ctx);
            affinityId = ReadOptionalNonWhitespaceString(element, "affinityId", ctx);
            sourceActor = ReadOptionalSingleCombatantSelector(element, "sourceActor", ctx);
            if ((affinityId is null) == (sourceActor is null))
            {
                throw new ContentValidationException($"{ctx} requires either 'affinityId' or 'sourceActor' (and not both).");
            }

            RejectNonNullProperty(element, "affinityIds", ctx);
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind is AtomKind.OverrideOffenseStat or AtomKind.OverrideDefenseStat)
        {
            var ctx = $"{kind} effect";
            if (phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
            {
                throw new ContentValidationException(
                    $"{ctx} requires a pre-damage or per-hit phase (BeforeAction, BeforeAccuracy, DetermineHitCount, or AfterHit), not '{phase}'.");
            }

            RejectExplicitTarget(hasExplicitTarget, ctx);
            statId = RequiredNonWhitespaceString(element, "statId");
            var defaultSource = kind == AtomKind.OverrideOffenseStat ? ActorSelector.User : ActorSelector.Target;
            sourceActor = ReadOptionalSingleCombatantSelector(element, "sourceActor", ctx) ?? defaultSource;
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.BypassTokenTag)
        {
            const string ctx = "BypassTokenTag effect";
            if (phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.ModifyDamage))
            {
                throw new ContentValidationException(
                    $"{ctx} requires phase BeforeAction, BeforeAccuracy, DetermineHitCount, or ModifyDamage, not '{phase}'.");
            }

            RejectExplicitTarget(hasExplicitTarget, ctx);
            RejectNonNullProperty(element, "sourceActor", ctx);
            tokenTag = RequiredNonWhitespaceString(element, "tokenTag");
            var hasDamageMultiplier = element.TryGetProperty("damageMultiplier", out var multProp) && multProp.ValueKind != JsonValueKind.Null;
            var hasAmount = element.TryGetProperty("amount", out var amountProp) && amountProp.ValueKind != JsonValueKind.Null;
            if (hasDamageMultiplier && hasAmount)
            {
                throw new ContentValidationException($"{ctx} cannot specify both 'damageMultiplier' and 'amount'.");
            }

            amount = hasDamageMultiplier ? LoadFormula(multProp) : hasAmount ? LoadFormula(amountProp) : null;
            detailId = ReadOptionalNonWhitespaceString(element, "detailId", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else if (kind == AtomKind.ReverseActionOrder)
        {
            const string ctx = "ReverseActionOrder effect";
            if (phase != EffectPhase.PlanPriority)
            {
                throw new ContentValidationException($"{ctx} requires phase 'PlanPriority', not '{phase}'.");
            }

            RejectExplicitTarget(hasExplicitTarget, ctx);
            RejectNonNullProperty(element, "sourceActor", ctx);
            RejectNonNullProperty(element, "amount", ctx);
            RejectNonNullProperty(element, "tokenId", ctx);
        }
        else
        {
            amount = element.TryGetProperty("amount", out var amountElement)
                ? LoadFormula(amountElement)
                : null;
            tokenId = OptionalString(element, "tokenId");
            statId = OptionalString(element, "statId");
            detailId = OptionalString(element, "detailId");
            tokenTag = OptionalString(element, "tokenTag");
            traitSlotId = OptionalString(element, "traitSlotId");
            if (kind is AtomKind.DealDamage or AtomKind.DamageAndFailAction)
            {
                sourceTags = ReadOptionalSourceTags(element, $"{kind} effect");
            }
        }

        var atom = new EffectAtom
        {
            Phase = phase,
            Kind = kind,
            Target = target,
            SourceActor = sourceActor,
            Amount = amount,
            TokenId = tokenId,
            StatId = statId,
            Duration = OptionalNullableInt(element, "duration"),
            Stacks = OptionalInt(element, "stacks", 1),
            DetailId = detailId,
            ContinuationTechniqueId = OptionalString(element, "continuationTechniqueId"),
            TokenTag = tokenTag,
            TraitSlotId = traitSlotId,
            TraitId = traitId,
            TraitTag = traitTag,
            AffinityId = affinityId,
            AffinityIds = affinityIds,
            TechniqueId = techniqueId,
            ResourceScope = resourceScope,
            LockId = OptionalString(element, "lockId"),
            PropertyKey = propertyKey,
            PropertyValue = propertyValue,
            ReplacementPolicy = OptionalString(element, "replacementPolicy") is { } replacementPolicy
                ? ParseEnum<ForceSwitchReplacementPolicy>(replacementPolicy)
                : ForceSwitchReplacementPolicy.FirstLiving,
            SourceTags = sourceTags,
            ScriptId = scriptId,
            ScriptHook = scriptHook,
            ScriptStage = scriptStage,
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

    private static AtomKind ParseAtomKind(string value)
    {
        if (string.Equals(Normalize(value), "removeaffinity", StringComparison.Ordinal))
        {
            return AtomKind.ClearAffinity;
        }

        return ParseEnum<AtomKind>(value);
    }

    private static ActorSelector DefaultTargetFor(AtomKind kind)
    {
        return kind switch
        {
            AtomKind.TransferStatStages => ActorSelector.Incoming,
            AtomKind.CopyStatStages or AtomKind.StealPositiveStatStages => ActorSelector.User,
            _ => ActorSelector.Target,
        };
    }

    private static void RejectExplicitTarget(bool hasExplicitTarget, string context)
    {
        if (hasExplicitTarget)
        {
            throw new ContentValidationException($"{context} does not support 'target'.");
        }
    }

    private static void RejectNonNullProperty(JsonElement element, string property, string context)
    {
        if (element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null)
        {
            throw new ContentValidationException($"{context} does not support '{property}'.");
        }
    }

    private static void ValidateSingleCombatantSelector(ActorSelector selector, string property, string context)
    {
        if (!FormulaExpression.IsCombatantSelector(selector))
        {
            throw new ContentValidationException(
                $"{context} property '{property}' requires a single combatant selector, not '{selector}'.");
        }
    }

    private static void ValidateCombatantOrTeamSelector(ActorSelector selector, string property, string context)
    {
        if (!FormulaExpression.IsCombatantSelector(selector) && !FormulaExpression.IsMultiCombatantSelector(selector))
        {
            throw new ContentValidationException(
                $"{context} property '{property}' requires a combatant or team selector, not '{selector}'.");
        }
    }

    private static ActorSelector? ReadOptionalSingleCombatantSelector(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ContentValidationException($"{context} property '{property}' must be a string.");
        }

        var selector = ParseEnum<ActorSelector>(value.GetString() ?? string.Empty);
        ValidateSingleCombatantSelector(selector, property, context);
        return selector;
    }

    private static string ReadRequiredSlotId(JsonElement element, string context)
    {
        return ReadOptionalSlotId(element, context)
               ?? throw new ContentValidationException($"{context} requires 'traitSlotId' (or 'slotId').");
    }

    private static string? ReadOptionalSlotId(JsonElement element, string context)
    {
        var traitSlotId = ReadOptionalNonWhitespaceString(element, "traitSlotId", context);
        var slotId = ReadOptionalNonWhitespaceString(element, "slotId", context);
        if (traitSlotId is not null && slotId is not null)
        {
            throw new ContentValidationException($"{context} cannot specify both 'traitSlotId' and 'slotId'.");
        }

        return traitSlotId ?? slotId;
    }

    private static string? ReadOptionalTraitTag(JsonElement element, string context)
    {
        var traitTag = ReadOptionalNonWhitespaceString(element, "traitTag", context);
        var tag = ReadOptionalNonWhitespaceString(element, "tag", context);
        if (traitTag is not null && tag is not null)
        {
            throw new ContentValidationException($"{context} cannot specify both 'traitTag' and 'tag'.");
        }

        return traitTag ?? tag;
    }

    private static IReadOnlyList<string> ReadNonEmptyNormalizedIdArray(JsonElement value, string property, string context)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException($"{context} property '{property}' must be an array of non-empty strings.");
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new ContentValidationException($"{context} property '{property}[{index}]' must be a string.");
            }

            var text = item.GetString();
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new ContentValidationException($"{context} property '{property}[{index}]' cannot be empty or whitespace.");
            }

            var trimmed = text.Trim();
            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }

            index++;
        }

        if (result.Count == 0)
        {
            throw new ContentValidationException($"{context} property '{property}' must contain at least one identifier.");
        }

        return result.ToArray();
    }

    private static IReadOnlyList<string> ReadOptionalSourceTags(JsonElement element, string context)
    {
        if (!element.TryGetProperty("sourceTags", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new ContentValidationException($"{context} property 'sourceTags' must be an array of non-empty strings.");
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new ContentValidationException($"{context} property 'sourceTags[{index}]' must be a string.");
            }

            var text = item.GetString();
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new ContentValidationException($"{context} property 'sourceTags[{index}]' cannot be empty or whitespace.");
            }

            var trimmed = text.Trim();
            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }

            index++;
        }

        return result.Count == 0 ? [] : result.ToArray();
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
            "propertyequals" => LoadPropertyEqualsGuard(element),
            "techniquepropertyequals" => LoadTechniquePropertyEqualsGuard(element),
            "traitpropertyequals" => LoadTraitPropertyEqualsGuard(element),
            "compareformula" => LoadCompareFormulaGuard(element),
            "actorhasaffinity" => GuardExpression.ActorHasAffinity(
                ReadRequiredCombatantSelector(element, "ActorHasAffinity guard"),
                RequiredNonWhitespaceString(element, "affinityId")),
            "actorhastraitinslot" => GuardExpression.ActorHasTraitInSlot(
                ReadRequiredCombatantSelector(element, "ActorHasTraitInSlot guard"),
                RequiredNonWhitespaceString(element, "slotId"),
                ReadOptionalNonWhitespaceString(element, "traitId", "ActorHasTraitInSlot guard")),
            "usersharestechniqueaffinity" => GuardExpression.UserSharesTechniqueAffinity(),
            "actortookdamagethisturn" => GuardExpression.ActorTookDamageThisTurn(
                ReadRequiredCombatantSelector(element, "ActorTookDamageThisTurn guard"),
                ReadOptionalNonWhitespaceString(element, "categoryId", "ActorTookDamageThisTurn guard")),
            "lasttechniqueis" => GuardExpression.LastTechniqueIs(
                ReadRequiredCombatantSelector(element, "LastTechniqueIs guard"),
                RequiredNonWhitespaceString(element, "techniqueId")),
            "damagehassourcetag" => GuardExpression.DamageHasSourceTag(
                RequiredNonWhitespaceString(element, "tag")),
            "proposedstatis" => GuardExpression.ProposedStatIs(
                RequiredNonWhitespaceString(element, "statId")),
            "eventtokenis" => GuardExpression.EventTokenIs(
                RequiredNonWhitespaceString(element, "tokenId")),
            "eventtokenhastag" => GuardExpression.EventTokenHasTag(
                RequiredNonWhitespaceString(element, "tag")),
            _ => throw new ContentValidationException($"Guard kind '{RequiredString(element, "kind")}' is not supported."),
        };
    }

    private static GuardExpression LoadCompareFormulaGuard(JsonElement element)
    {
        var left = RequiredFormula(element, "left", "CompareFormula guard");
        var op = ParseFormulaComparisonOperator(RequiredString(element, "operator"));
        var right = RequiredFormula(element, "right", "CompareFormula guard");
        return GuardExpression.CompareFormula(left, op, right);
    }

    private static FormulaComparisonOperator ParseFormulaComparisonOperator(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ContentValidationException("CompareFormula guard property 'operator' cannot be empty or whitespace.");
        }

        var trimmed = value.Trim();
        return trimmed switch
        {
            "<" => FormulaComparisonOperator.LessThan,
            "<=" => FormulaComparisonOperator.LessThanOrEqual,
            "==" => FormulaComparisonOperator.Equal,
            "!=" => FormulaComparisonOperator.NotEqual,
            ">=" => FormulaComparisonOperator.GreaterThanOrEqual,
            ">" => FormulaComparisonOperator.GreaterThan,
            _ => Normalize(trimmed) switch
            {
                "lt" or "lessthan" => FormulaComparisonOperator.LessThan,
                "lte" or "le" or "lessthanorequal" => FormulaComparisonOperator.LessThanOrEqual,
                "eq" or "equal" or "equals" => FormulaComparisonOperator.Equal,
                "ne" or "neq" or "notequal" or "notequals" => FormulaComparisonOperator.NotEqual,
                "gte" or "ge" or "greaterthanorequal" => FormulaComparisonOperator.GreaterThanOrEqual,
                "gt" or "greaterthan" => FormulaComparisonOperator.GreaterThan,
                _ => throw new ContentValidationException($"CompareFormula guard operator '{value}' is not supported."),
            },
        };
    }

    private static GuardExpression LoadPropertyEqualsGuard(JsonElement element)
    {
        var actor = ReadRequiredActorOrTargetSelector(element, "PropertyEquals guard");
        var key = RequiredNonWhitespaceString(element, "key");
        if (!element.TryGetProperty("value", out var valueElement))
        {
            throw new ContentValidationException("PropertyEquals guard requires 'value'.");
        }

        var value = ReadPropertyValue(valueElement, "PropertyEquals guard 'value'");
        var tokenId = ReadOptionalNonWhitespaceTokenId(element, "PropertyEquals guard");
        return GuardExpression.PropertyEquals(actor, key, value, tokenId);
    }

    private static GuardExpression LoadTechniquePropertyEqualsGuard(JsonElement element)
    {
        var key = RequiredNonWhitespaceString(element, "key");
        if (!element.TryGetProperty("value", out var valueElement))
        {
            throw new ContentValidationException("TechniquePropertyEquals guard requires 'value'.");
        }

        var value = ReadPropertyValue(valueElement, "TechniquePropertyEquals guard 'value'");
        return GuardExpression.TechniquePropertyEquals(key, value);
    }

    private static GuardExpression LoadTraitPropertyEqualsGuard(JsonElement element)
    {
        var key = RequiredNonWhitespaceString(element, "key");
        if (!element.TryGetProperty("value", out var valueElement))
        {
            throw new ContentValidationException("TraitPropertyEquals guard requires 'value'.");
        }

        var value = ReadPropertyValue(valueElement, "TraitPropertyEquals guard 'value'");
        return GuardExpression.TraitPropertyEquals(key, value);
    }

    private static FormulaExpression LoadFormula(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.TryGetDecimal(out var number)
                ? FormulaExpression.Constant(number)
                : throw new ContentValidationException("Formula numeric constant is outside the supported decimal range.");
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ContentValidationException("Formula expression must be a number or an object.");
        }

        var kind = RequiredString(element, "kind");
        return Normalize(kind) switch
        {
            "constant" => FormulaExpression.Constant(OptionalDecimal(element, "value", 0m)),
            "maxhealth" => FormulaExpression.MaxHealth(ParseEnum<ActorSelector>(RequiredString(element, "actor"))),
            "currenthealth" => FormulaExpression.CurrentHealth(ReadRequiredCombatantSelector(element, "CurrentHealth formula")),
            "missinghealth" => FormulaExpression.MissingHealth(ReadRequiredCombatantSelector(element, "MissingHealth formula")),
            "level" => FormulaExpression.Level(ReadRequiredCombatantSelector(element, "Level formula")),
            "stat" => LoadStatFormula(element),
            "statstage" => FormulaExpression.StatStage(
                ReadRequiredCombatantSelector(element, "StatStage formula"),
                RequiredNonWhitespaceString(element, "statId")),
            "statstagesum" => LoadStatStageSumFormula(element),
            "affinitymultiplier" => FormulaExpression.AffinityMultiplier(
                RequiredNonWhitespaceString(element, "affinityId"),
                ReadRequiredCombatantSelector(element, "AffinityMultiplier formula")),
            "tokenstacks" => FormulaExpression.TokenStacks(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                RequiredString(element, "tokenId")),
            "tokenroundsactive" => FormulaExpression.TokenRoundsActive(
                ParseEnum<ActorSelector>(RequiredString(element, "actor")),
                RequiredNonWhitespaceString(element, "tokenId")),
            "basepower" => FormulaExpression.BasePower(),
            "add" => FormulaExpression.Add(
                RequiredFormula(element, "left", "Add formula"),
                RequiredFormula(element, "right", "Add formula")),
            "subtract" => FormulaExpression.Subtract(
                RequiredFormula(element, "left", "Subtract formula"),
                RequiredFormula(element, "right", "Subtract formula")),
            "multiply" => FormulaExpression.Multiply(
                RequiredFormula(element, "left", "Multiply formula"),
                RequiredFormula(element, "right", "Multiply formula")),
            "divide" => FormulaExpression.Divide(
                RequiredFormula(element, "left", "Divide formula"),
                RequiredFormula(element, "right", "Divide formula")),
            "pow" => FormulaExpression.Pow(
                RequiredFormula(element, "left", "Pow formula"),
                RequiredFormula(element, "right", "Pow formula")),
            "max" => FormulaExpression.Max(
                RequiredFormula(element, "left", "Max formula"),
                RequiredFormula(element, "right", "Max formula")),
            "min" => FormulaExpression.Min(
                RequiredFormula(element, "left", "Min formula"),
                RequiredFormula(element, "right", "Min formula")),
            "clamp" => LoadClampFormula(element),
            "floor" => FormulaExpression.Floor(RequiredFormula(element, "value", "Floor formula")),
            "ceiling" => FormulaExpression.Ceiling(RequiredFormula(element, "value", "Ceiling formula")),
            "damagedealt" => FormulaExpression.DamageDealt(),
            "lastdamagereceived" => FormulaExpression.LastDamageReceived(
                ReadRequiredCombatantSelector(element, "LastDamageReceived formula"),
                ReadOptionalNonWhitespaceString(element, "categoryId", "LastDamageReceived formula")),
            "proposeddamage" => FormulaExpression.ProposedDamage(),
            "proposedstatstagedelta" => FormulaExpression.ProposedStatStageDelta(),
            "weightedrandom" => FormulaExpression.WeightedRandom(
                OptionalArray(element, "choices").Select(LoadWeightedFormulaChoice).ToArray()),
            "property" => LoadPropertyFormula(element),
            "techniqueproperty" => LoadTechniquePropertyFormula(element),
            "traitproperty" => LoadTraitPropertyFormula(element),
            _ => throw new ContentValidationException($"Formula kind '{kind}' is not supported."),
        };
    }

    private static FormulaExpression LoadStatFormula(JsonElement element)
    {
        var actor = ReadRequiredCombatantSelector(element, "Stat formula");
        var statId = RequiredNonWhitespaceString(element, "statId");
        var effective = ReadOptionalNullableStrictBool(element, "effective", "Stat formula", fallback: true);
        return FormulaExpression.Stat(actor, statId, effective);
    }

    private static FormulaExpression LoadStatStageSumFormula(JsonElement element)
    {
        var actor = ReadRequiredCombatantSelector(element, "StatStageSum formula");
        var positiveOnly = ReadOptionalNullableStrictBool(element, "positiveOnly", "StatStageSum formula", fallback: false);
        var negativeOnly = ReadOptionalNullableStrictBool(element, "negativeOnly", "StatStageSum formula", fallback: false);
        if (positiveOnly && negativeOnly)
        {
            throw new ContentValidationException("StatStageSum formula cannot set both 'positiveOnly' and 'negativeOnly' to true.");
        }

        return FormulaExpression.StatStageSum(actor, positiveOnly, negativeOnly);
    }

    private static bool ReadOptionalNullableStrictBool(JsonElement element, string property, string context, bool fallback)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return fallback;
        }

        if (value.ValueKind is not JsonValueKind.True and not JsonValueKind.False)
        {
            throw new ContentValidationException($"{context} property '{property}' must be a boolean or null.");
        }

        return value.GetBoolean();
    }

    private static FormulaExpression LoadClampFormula(JsonElement element)
    {
        var value = RequiredFormula(element, "value", "Clamp formula");
        var min = RequiredFormula(element, "min", "Clamp formula");
        var max = RequiredFormula(element, "max", "Clamp formula");
        if (min.Kind == FormulaKind.Constant && max.Kind == FormulaKind.Constant && min.Value > max.Value)
        {
            throw new ContentValidationException($"Clamp formula minimum bound ({min.Value}) cannot exceed maximum bound ({max.Value}).");
        }

        return FormulaExpression.Clamp(value, min, max);
    }

    private static FormulaExpression RequiredFormula(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            throw new ContentValidationException($"{context} requires '{property}'.");
        }

        return LoadFormula(value);
    }

    private static ActorSelector ReadRequiredCombatantSelector(JsonElement element, string context)
    {
        var selector = ParseEnum<ActorSelector>(RequiredString(element, "actor"));
        if (!FormulaExpression.IsCombatantSelector(selector))
        {
            throw new ContentValidationException(
                $"{context} requires a combatant actor selector, but '{selector}' is not a combatant selector.");
        }

        return selector;
    }

    private static int? ReadOptionalPositiveNullableInt(JsonElement element, string property, string context)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed))
        {
            throw new ContentValidationException($"{context} property '{property}' must be an integer or null.");
        }

        if (parsed < 1)
        {
            throw new ContentValidationException($"{context} property '{property}' must be at least 1.");
        }

        return parsed;
    }

    private static FormulaExpression LoadPropertyFormula(JsonElement element)
    {
        var actor = ReadRequiredActorOrTargetSelector(element, "Property formula");
        var key = RequiredNonWhitespaceString(element, "key");
        var tokenId = ReadOptionalNonWhitespaceTokenId(element, "Property formula");
        var fallback = element.TryGetProperty("fallback", out var fallbackElement) && fallbackElement.ValueKind != JsonValueKind.Null
            ? LoadFormula(fallbackElement)
            : null;
        return fallback is null
            ? FormulaExpression.Property(actor, key, tokenId: tokenId)
            : FormulaExpression.Property(actor, key, fallback, tokenId);
    }

    private static FormulaExpression LoadTechniquePropertyFormula(JsonElement element)
    {
        var key = RequiredNonWhitespaceString(element, "key");
        var fallback = element.TryGetProperty("fallback", out var fallbackElement) && fallbackElement.ValueKind != JsonValueKind.Null
            ? LoadFormula(fallbackElement)
            : null;
        return fallback is null
            ? FormulaExpression.TechniqueProperty(key)
            : FormulaExpression.TechniqueProperty(key, fallback);
    }

    private static FormulaExpression LoadTraitPropertyFormula(JsonElement element)
    {
        var key = RequiredNonWhitespaceString(element, "key");
        var fallback = element.TryGetProperty("fallback", out var fallbackElement) && fallbackElement.ValueKind != JsonValueKind.Null
            ? LoadFormula(fallbackElement)
            : null;
        return fallback is null
            ? FormulaExpression.TraitProperty(key)
            : FormulaExpression.TraitProperty(key, fallback);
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

    /// <summary>
    /// Packs without scripts hash their raw JSON exactly as before. Packs with scripts hash a canonical JSON document
    /// holding the raw-JSON hash and, ordered by script id, each script's id, normalized path and source hash
    /// (<see langword="null"/> when unresolved).
    /// </summary>
    private static string ComputeContentHash(string json, IReadOnlyList<PackScriptDefinition> scripts)
    {
        var jsonHash = ComputeHash(json);
        if (scripts.Count == 0)
        {
            return jsonHash;
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("pack", jsonHash);
            writer.WriteStartArray("scripts");
            foreach (var script in scripts
                         .OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(x => x.Id, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("id", script.Id);
                writer.WriteString("path", script.Path);
                if (script.Source is null)
                {
                    writer.WriteNull("sha256");
                }
                else
                {
                    writer.WriteString("sha256", ComputeHash(script.Source));
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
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
    public const int MinimumSupportedSchemaVersion = 1;
    public const int CurrentSchemaVersion = 1;

    internal static readonly IReadOnlyDictionary<string, CombatantImplicitPatchState> EmptyImplicitCombatantStates =
        new Dictionary<string, CombatantImplicitPatchState>(StringComparer.OrdinalIgnoreCase);

    private readonly RulesetDefinition ruleset = Ruleset;
    private readonly RulesetPolicyFlags? declaredRulesetPolicies;
    private readonly RulesetPatchSet patches = RulesetPatchSet.Empty;
    private readonly IReadOnlyList<PackScriptDefinition> scripts = [];
    private readonly IReadOnlyDictionary<string, CombatantImplicitPatchState> implicitCombatantStates =
        EmptyImplicitCombatantStates;

    public RulesetDefinition Ruleset
    {
        get => ruleset;
        init
        {
            if (!ReferenceEquals(ruleset, value))
            {
                implicitCombatantStates = EmptyImplicitCombatantStates;
            }

            ruleset = value;
        }
    }

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public IReadOnlyList<PackDependencyDefinition> Dependencies { get; init; } = Dependencies?.ToArray() ?? [];

    /// <summary>
    /// Script files declared by the pack manifest (or, for composed packs, the union of source-pack scripts ordered by
    /// id). Script contents participate in <see cref="ContentHash"/> when declared through
    /// <see cref="ContentPackLoader"/>.
    /// </summary>
    public IReadOnlyList<PackScriptDefinition> Scripts
    {
        get => scripts;
        init
        {
            var copy = value?.ToArray() ?? [];
            if (Array.IndexOf(copy, null) >= 0)
            {
                throw new ArgumentException("Scripts cannot contain null entries.", nameof(Scripts));
            }

            scripts = copy;
        }
    }

    /// <summary>
    /// Finds a declared script by id (case-insensitive).
    /// </summary>
    public PackScriptDefinition? FindScript(string scriptId)
    {
        ArgumentNullException.ThrowIfNull(scriptId);
        var normalized = scriptId.Trim();
        foreach (var script in scripts)
        {
            if (string.Equals(script.Id?.Trim(), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return script;
            }
        }

        return null;
    }

    public RulesetPolicyFlags DeclaredRulesetPolicies
    {
        get => declaredRulesetPolicies ?? InferDeclaredRulesetPolicies(Ruleset);
        init => declaredRulesetPolicies = value;
    }

    public RulesetPatchSet Patches
    {
        get => patches;
        init => patches = value ?? RulesetPatchSet.Empty;
    }

    internal IReadOnlyDictionary<string, CombatantImplicitPatchState> ImplicitCombatantStates
    {
        get => implicitCombatantStates;
        init => implicitCombatantStates = CopyImplicitCombatantStates(value);
    }

    /// <summary>
    /// Compares pack metadata, declared scripts, ruleset, presentation, pending patches, and any in-memory
    /// deferred implicit-combatant composition state carried across staged compositions.
    /// </summary>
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
               SchemaVersion == other.SchemaVersion &&
               Scripts.SequenceEqual(other.Scripts) &&
               DeclaredRulesetPolicies == other.DeclaredRulesetPolicies &&
               Patches.Equals(other.Patches) &&
               PatchEquality.MapEquals(ImplicitCombatantStates, other.ImplicitCombatantStates);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Id, StringComparer.Ordinal);
        hash.Add(Ruleset);
        hash.Add(Presentation);
        hash.Add(ContentHash, StringComparer.Ordinal);
        hash.Add(Version, StringComparer.Ordinal);
        hash.Add(Dependencies);
        hash.Add(SchemaVersion);
        foreach (var script in Scripts)
        {
            hash.Add(script);
        }

        hash.Add(DeclaredRulesetPolicies);
        hash.Add(Patches);
        PatchEquality.AddMapHash(ref hash, ImplicitCombatantStates);
        return hash.ToHashCode();
    }

    private static IReadOnlyDictionary<string, CombatantImplicitPatchState> CopyImplicitCombatantStates(
        IReadOnlyDictionary<string, CombatantImplicitPatchState>? source)
    {
        if (source is null || source.Count == 0)
        {
            return EmptyImplicitCombatantStates;
        }

        var copy = new Dictionary<string, CombatantImplicitPatchState>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            if (!copy.TryAdd(key, value))
            {
                throw new ArgumentException($"Duplicate combatant id '{key}' in implicit combatant states.", nameof(source));
            }
        }

        return copy;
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

/// <summary>
/// Script file declared in a pack manifest's <c>scripts</c> array.
/// </summary>
/// <param name="Id">Script identifier referenced by <c>invokeScript</c> effects (case-insensitive).</param>
/// <param name="Path">Normalized pack-relative path (<c>/</c>-separated).</param>
/// <param name="Source">Script text, or <see langword="null"/> when the file could not be resolved.</param>
public sealed record PackScriptDefinition(string Id, string Path, string? Source);

public sealed record PackDependencyDefinition(
    string Id,
    string? MinVersion = null,
    bool Optional = false);
