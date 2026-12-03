using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Content;

public static class ContentPackValidator
{
    private static readonly HashSet<string> KnownAiHintRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "setup",
        "control",
        "hazard",
        "defense",
        "recovery",
        "pivot",
        "finisher",
        "risk",
        "weather",
        "utility",
    };

    private static readonly HashSet<string> KnownAiHintWeights = new(StringComparer.OrdinalIgnoreCase)
    {
        "base",
        "opening",
        "lowHealth",
        "highHealth",
        "opponentLowHealth",
        "ownHasReserves",
        "opponentHasReserves",
        "damage",
        "utility",
        "refresh",
        "stack",
        "maxStacks",
    };

    private static readonly HashSet<string> KnownBattleTextPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "subject",
        "target",
        "technique",
        "token",
        "trait",
        "value",
    };

    public static ContentPackValidationResult ValidateAuthoring(ContentPackDefinition pack)
    {
        var strict = ValidateStrict(pack);
        var issues = strict.Issues
            .Select(issue => issue.Code.StartsWith("missing-", StringComparison.Ordinal)
                ? issue with { Severity = ContentPackValidationSeverity.Warning }
                : issue)
            .ToList();

        ValidateAiHints(pack.Ruleset, issues);
        ValidatePatchAiHints(pack.Patches, issues);
        ValidateInterceptionAuthoringGuidance(pack.Ruleset, issues);
        return new ContentPackValidationResult(issues);
    }

    public static ContentPackValidationResult ValidateStrict(ContentPackDefinition pack)
    {
        ArgumentNullException.ThrowIfNull(pack);

        return ValidateStrict([pack]);
    }

    public static ContentPackValidationResult ValidateStrict(params ContentPackDefinition[] packs)
    {
        ArgumentNullException.ThrowIfNull(packs);
        PackDependencyGraph.ValidateNonNullElements(packs);

        var issues = new List<ContentPackValidationIssue>();
        var scriptIds = CollectScriptIds(packs);
        foreach (var pack in packs)
        {
            ValidatePack(pack, scriptIds, issues);
        }

        ValidateDependencies(packs, issues);
        ValidateBaseRulesetConflicts(packs, issues);
        ValidatePatches(packs, issues);

        return new ContentPackValidationResult(issues);
    }

    public static ContentPackValidationResult ValidateDependencyMetadata(params ContentPackDefinition[] packs)
    {
        ArgumentNullException.ThrowIfNull(packs);
        PackDependencyGraph.ValidateNonNullElements(packs);

        var issues = new List<ContentPackValidationIssue>();
        ValidateDependencies(packs, issues);
        return new ContentPackValidationResult(issues);
    }

    public static ContentPackValidationResult ValidateComposition(params ContentPackDefinition[] packs)
    {
        ArgumentNullException.ThrowIfNull(packs);
        PackDependencyGraph.ValidateNonNullElements(packs);

        var issues = new List<ContentPackValidationIssue>();
        foreach (var pack in packs)
        {
            ValidateSchemaVersion(pack, issues);
        }

        ValidateDependencies(packs, issues);
        ValidateBaseRulesetConflicts(packs, issues);
        ValidatePatches(packs, issues);
        return new ContentPackValidationResult(issues);
    }

    internal static void ValidateSchemaVersion(
        ContentPackDefinition pack,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (pack.SchemaVersion < ContentPackDefinition.MinimumSupportedSchemaVersion)
        {
            AddError(
                "unsupported-schema-version",
                "schemaVersion",
                $"Pack '{pack.Id}' declares unsupported schemaVersion {pack.SchemaVersion}; minimum supported schemaVersion is {ContentPackDefinition.MinimumSupportedSchemaVersion} (current: {ContentPackDefinition.CurrentSchemaVersion}).",
                issues);
        }
        else if (pack.SchemaVersion > ContentPackDefinition.CurrentSchemaVersion)
        {
            AddError(
                "unsupported-schema-version",
                "schemaVersion",
                $"Pack '{pack.Id}' declares unsupported future schemaVersion {pack.SchemaVersion}; maximum supported schemaVersion is {ContentPackDefinition.CurrentSchemaVersion}.",
                issues);
        }
    }

    private static HashSet<string> CollectScriptIds(IReadOnlyList<ContentPackDefinition> packs)
    {
        var scriptIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in packs)
        {
            foreach (var script in pack.Scripts)
            {
                if (!string.IsNullOrWhiteSpace(script?.Id))
                {
                    scriptIds.Add(script.Id.Trim());
                }
            }
        }

        return scriptIds;
    }

    private static void ValidateScripts(
        ContentPackDefinition pack,
        ICollection<ContentPackValidationIssue> issues)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < pack.Scripts.Count; index++)
        {
            var script = pack.Scripts[index];
            if (script is null || string.IsNullOrWhiteSpace(script.Id))
            {
                AddError(
                    "invalid-script",
                    $"scripts[{index}].id",
                    $"Pack '{pack.Id}' declares a script without an id.",
                    issues);
                continue;
            }

            var id = script.Id.Trim();
            if (!seen.Add(id))
            {
                AddError(
                    "invalid-script",
                    $"scripts.{id}",
                    $"Pack '{pack.Id}' declares script '{id}' more than once.",
                    issues);
                continue;
            }

            if (string.IsNullOrWhiteSpace(script.Path))
            {
                AddError(
                    "invalid-script",
                    $"scripts.{id}.path",
                    $"Script '{id}' does not declare a path.",
                    issues);
                continue;
            }

            if (script.Source is null)
            {
                AddError(
                    "unresolved-script-source",
                    $"scripts.{id}",
                    $"Script '{id}' source '{script.Path}' could not be resolved.",
                    issues);
            }
        }
    }

    private static void ValidatePack(
        ContentPackDefinition pack,
        ISet<string> scriptIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        ValidateSchemaVersion(pack, issues);
        ValidateScripts(pack, issues);

        var ruleset = pack.Ruleset;
        var affinityIds = ruleset.Affinities.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tokenIds = ruleset.Tokens.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var traitSlotIds = ruleset.TraitSlots.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var traitIds = ruleset.Traits.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var traitsById = ruleset.Traits.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var techniqueIds = ruleset.Techniques.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var statProfileIds = ruleset.StatProfiles.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var assetIds = pack.Presentation.Assets.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var formulaContext = BuildFormulaValidationContext(ruleset, tokenIds, affinityIds);
        var effectContext = new EffectValidationContext(formulaContext, traitSlotIds, traitIds, traitsById, techniqueIds, scriptIds);

        ValidateAffinityChart(ruleset, affinityIds, issues);
        ValidateDamageModel(ruleset, issues);
        ValidateResourceExhaustion(ruleset, techniqueIds, issues);
        ValidateStatProfiles(ruleset, issues);
        ValidateTraits(ruleset, effectContext, issues);
        ValidateTechniques(ruleset, affinityIds, effectContext, issues);
        foreach (var hook in ruleset.ScriptHooks)
        {
            ValidateEffect(hook.Atom, $"ruleset.scriptHooks.{hook.Id}", effectContext, issues);
        }

        ValidateCombatants(ruleset, affinityIds, traitSlotIds, traitIds, traitsById, techniqueIds, statProfileIds, assetIds, issues);
        ValidatePresentation(pack.Presentation, assetIds, tokenIds, traitIds, affinityIds, issues);
    }

    private static FormulaValidationContext BuildFormulaValidationContext(
        RulesetDefinition ruleset,
        ISet<string> tokenIds,
        ISet<string> affinityIds)
    {
        var statIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ruleset.StatSchema.Health,
            ruleset.StatSchema.Action,
        };

        foreach (var statId in ruleset.StatSchema.OffenseByCategory.Values)
        {
            statIds.Add(statId);
        }

        foreach (var statId in ruleset.StatSchema.DefenseByCategory.Values)
        {
            statIds.Add(statId);
        }

        if (!string.IsNullOrWhiteSpace(ruleset.DamageModel.LevelStatId))
        {
            statIds.Add(ruleset.DamageModel.LevelStatId);
        }

        if (!string.IsNullOrWhiteSpace(ruleset.StatDerivation?.LevelStatId))
        {
            statIds.Add(ruleset.StatDerivation.LevelStatId);
        }

        foreach (var combatant in ruleset.CombatantArchetypes)
        {
            foreach (var statId in combatant.Stats.Keys)
            {
                statIds.Add(statId);
            }

            foreach (var statId in combatant.BaseStats.Keys)
            {
                statIds.Add(statId);
            }
        }

        foreach (var profile in ruleset.StatProfiles)
        {
            foreach (var statId in profile.StatMultipliers.Keys)
            {
                statIds.Add(statId);
            }
        }

        var stageStatIds = new HashSet<string>(statIds, StringComparer.OrdinalIgnoreCase)
        {
            "accuracy",
            "evasion",
        };

        return new FormulaValidationContext(tokenIds, affinityIds, statIds, stageStatIds);
    }

    private static void ValidateDependencies(
        IReadOnlyList<ContentPackDefinition> packs,
        ICollection<ContentPackValidationIssue> issues)
    {
        var byId = new Dictionary<string, ContentPackDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in packs)
        {
            byId[pack.Id] = pack;
        }

        foreach (var pack in packs)
        {
            foreach (var dependency in pack.Dependencies)
            {
                if (!byId.TryGetValue(dependency.Id, out var resolved))
                {
                    if (!dependency.Optional)
                    {
                        AddError(
                            "missing-dependency",
                            $"dependencies.{dependency.Id}",
                            $"Pack '{pack.Id}' requires missing pack '{dependency.Id}'.",
                            issues);
                    }

                    continue;
                }

                if (!string.IsNullOrWhiteSpace(dependency.MinVersion)
                    && !IsVersionAtLeast(resolved.Version, dependency.MinVersion))
                {
                    AddError(
                        "outdated-dependency",
                        $"dependencies.{dependency.Id}.minVersion",
                        $"Pack '{pack.Id}' requires pack '{dependency.Id}' >= {dependency.MinVersion}, but version {resolved.Version} was provided.",
                        issues);
                }
            }
        }

        foreach (var cycle in PackDependencyGraph.FindCycles(packs))
        {
            issues.Add(PackDependencyGraph.CreateCycleIssue(cycle));
        }
    }

    private static void ValidatePatchAiHints(
        RulesetPatchSet patches,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var patch in patches.Techniques)
        {
            if (string.IsNullOrWhiteSpace(patch.Id) || patch.AiHints is null || patch.AiHints.IsEmpty)
            {
                continue;
            }

            var rolesToCheck = patch.AiHints.Roles.Replace ?? patch.AiHints.Roles.Add;
            for (var index = 0; index < rolesToCheck.Count; index++)
            {
                var role = rolesToCheck[index];
                if (!string.IsNullOrWhiteSpace(role) && !KnownAiHintRoles.Contains(role))
                {
                    AddWarning(
                        "unknown-ai-hint-role",
                        $"ruleset.techniques.{patch.Id}.aiHints.roles[{index}]",
                        $"Technique patch '{patch.Id}' declares unknown AI hint role '{role}'.",
                        issues);
                }
            }

            foreach (var weight in patch.AiHints.Weights.Set.Keys)
            {
                if (!string.IsNullOrWhiteSpace(weight) && !KnownAiHintWeights.Contains(weight))
                {
                    AddWarning(
                        "unknown-ai-hint-weight",
                        $"ruleset.techniques.{patch.Id}.aiHints.weights.{weight}",
                        $"Technique patch '{patch.Id}' declares unknown AI hint weight '{weight}'.",
                        issues);
                }
            }
        }
    }

    private static void ValidatePatches(
        IReadOnlyList<ContentPackDefinition> packs,
        ICollection<ContentPackValidationIssue> issues)
    {
        var hasAnyPatches = false;
        foreach (var pack in packs)
        {
            if (!pack.Patches.IsEmpty)
            {
                hasAnyPatches = true;
                ValidatePatchStructure(pack, issues);
            }
        }

        if (!hasAnyPatches)
        {
            return;
        }

        ValidatePatchTargets(packs, issues);
    }

    private static void ValidatePatchStructure(
        ContentPackDefinition pack,
        ICollection<ContentPackValidationIssue> issues)
    {
        var patches = pack.Patches;

        foreach (var patch in patches.Affinities)
        {
            if (string.IsNullOrWhiteSpace(patch.Id))
            {
                AddError("malformed-patch", "ruleset.affinities", "Affinity patch must declare a non-empty 'id'.", issues);
                continue;
            }

            var path = $"ruleset.affinities.{patch.Id}";
            if (patch.IsEmpty)
            {
                AddError("malformed-patch", path, $"Affinity patch '{patch.Id}' does not declare any patch operations.", issues);
            }

            ValidateStringListPatch(patch.Tags, $"{path}.tags", issues);
            ValidateMapPatch(patch.DisplayNames, $"{path}.displayNames", requireNonWhitespaceValues: false, issues);
        }

        foreach (var patch in patches.Tokens)
        {
            if (string.IsNullOrWhiteSpace(patch.Id))
            {
                AddError("malformed-patch", "ruleset.tokens", "Token patch must declare a non-empty 'id'.", issues);
                continue;
            }

            var path = $"ruleset.tokens.{patch.Id}";
            if (patch.IsEmpty)
            {
                AddError("malformed-patch", path, $"Token patch '{patch.Id}' does not declare any patch operations.", issues);
            }

            if (patch.ClearOnSwitchOut == true && patch.Scope is { } scope && scope != TokenScope.Combatant)
            {
                AddError(
                    "invalid-token-switch-cleanup",
                    $"{path}.clearOnSwitchOut",
                    $"Token patch '{patch.Id}' sets 'clearOnSwitchOut' with scope '{scope}'; only combatant-scoped tokens can clear on switch-out.",
                    issues);
            }

            if (patch.MaxStacks.IsSet && patch.MaxStacks.Value is < 1)
            {
                AddError(
                    "invalid-token-max-stacks",
                    $"{path}.maxStacks",
                    $"Token patch '{patch.Id}' sets 'maxStacks' to {patch.MaxStacks.Value}; maxStacks must be at least 1 when specified.",
                    issues);
            }

            if (patch.ExclusiveTag.IsSet && patch.ExclusiveTag.Value is not null && string.IsNullOrWhiteSpace(patch.ExclusiveTag.Value))
            {
                AddError(
                    "malformed-patch",
                    $"{path}.exclusiveTag",
                    $"Token patch '{patch.Id}' cannot set a blank 'exclusiveTag' (use null to clear).",
                    issues);
            }

            ValidateStringListPatch(patch.Tags, $"{path}.tags", issues);
            ValidateMapPatch(patch.DisplayNames, $"{path}.displayNames", requireNonWhitespaceValues: false, issues);
            ValidateEffectListPatch(patch.Effects, $"{path}.effects", issues);
            ValidatePropertyMapPatch(patch.Properties, $"{path}.properties", issues);
        }

        foreach (var patch in patches.Traits)
        {
            if (string.IsNullOrWhiteSpace(patch.Id))
            {
                AddError("malformed-patch", "ruleset.traits", "Trait patch must declare a non-empty 'id'.", issues);
                continue;
            }

            var path = $"ruleset.traits.{patch.Id}";
            if (patch.IsEmpty)
            {
                AddError("malformed-patch", path, $"Trait patch '{patch.Id}' does not declare any patch operations.", issues);
            }

            if (patch.SlotId is not null && string.IsNullOrWhiteSpace(patch.SlotId))
            {
                AddError("malformed-patch", $"{path}.slotId", $"Trait patch '{patch.Id}' cannot set a blank 'slotId'.", issues);
            }

            ValidateStringListPatch(patch.Tags, $"{path}.tags", issues);
            ValidateMapPatch(patch.DisplayNames, $"{path}.displayNames", requireNonWhitespaceValues: false, issues);
            ValidateEffectListPatch(patch.Effects, $"{path}.effects", issues);
            ValidatePropertyMapPatch(patch.Properties, $"{path}.properties", issues);
        }

        foreach (var patch in patches.Techniques)
        {
            if (string.IsNullOrWhiteSpace(patch.Id))
            {
                AddError("malformed-patch", "ruleset.techniques", "Technique patch must declare a non-empty 'id'.", issues);
                continue;
            }

            var path = $"ruleset.techniques.{patch.Id}";
            if (patch.IsEmpty)
            {
                AddError("malformed-patch", path, $"Technique patch '{patch.Id}' does not declare any patch operations.", issues);
            }

            if (patch.DisplayName is not null && string.IsNullOrWhiteSpace(patch.DisplayName))
            {
                AddError("malformed-patch", $"{path}.displayName", $"Technique patch '{patch.Id}' cannot set a blank 'displayName'.", issues);
            }

            if (patch.CategoryId is not null && string.IsNullOrWhiteSpace(patch.CategoryId))
            {
                AddError("malformed-patch", $"{path}.categoryId", $"Technique patch '{patch.Id}' cannot set a blank 'categoryId'.", issues);
            }

            if (patch.AffinityId.IsSet && patch.AffinityId.Value is not null && string.IsNullOrWhiteSpace(patch.AffinityId.Value))
            {
                AddError("malformed-patch", $"{path}.affinityId", $"Technique patch '{patch.Id}' cannot set a blank 'affinityId'.", issues);
            }

            ValidateMapPatch(patch.DisplayNames, $"{path}.displayNames", requireNonWhitespaceValues: false, issues);
            ValidateMapPatch(patch.Descriptions, $"{path}.descriptions", requireNonWhitespaceValues: false, issues);
            ValidateMapPatch(patch.AffinityMultiplierOverrides, $"{path}.affinityOverrides", issues);
            ValidateStringListPatch(patch.Tags, $"{path}.tags", issues);

            if (patch.AiHints is { } aiHints)
            {
                if (!patch.IsEmpty && aiHints.IsEmpty)
                {
                    AddError("malformed-patch", $"{path}.aiHints", $"Technique patch '{patch.Id}' declares an empty 'aiHints' patch.", issues);
                }

                ValidateStringListPatch(aiHints.Roles, $"{path}.aiHints.roles", issues);
                ValidateMapPatch(aiHints.Weights, $"{path}.aiHints.weights", issues);
            }

            ValidateEffectListPatch(patch.Effects, $"{path}.effects", issues);
            ValidatePropertyMapPatch(patch.Properties, $"{path}.properties", issues);
        }

        foreach (var patch in patches.Combatants)
        {
            if (string.IsNullOrWhiteSpace(patch.Id))
            {
                AddError("malformed-patch", "ruleset.combatants", "Combatant patch must declare a non-empty 'id'.", issues);
                continue;
            }

            var path = $"ruleset.combatants.{patch.Id}";
            if (patch.IsEmpty)
            {
                AddError("malformed-patch", path, $"Combatant patch '{patch.Id}' does not declare any patch operations.", issues);
            }

            if (patch.DisplayName is not null && string.IsNullOrWhiteSpace(patch.DisplayName))
            {
                AddError("malformed-patch", $"{path}.displayName", $"Combatant patch '{patch.Id}' cannot set a blank 'displayName'.", issues);
            }

            if (patch.PortraitAssetId.IsSet && patch.PortraitAssetId.Value is not null && string.IsNullOrWhiteSpace(patch.PortraitAssetId.Value))
            {
                AddError("malformed-patch", $"{path}.portraitAssetId", $"Combatant patch '{patch.Id}' cannot set a blank 'portraitAssetId'.", issues);
            }

            ValidateMapPatch(patch.DisplayNames, $"{path}.displayNames", requireNonWhitespaceValues: false, issues);
            ValidateStringListPatch(patch.AffinityIds, $"{path}.affinityIds", issues);
            ValidateMapPatch(patch.Stats, $"{path}.stats", issues);
            ValidateMapPatch(patch.BaseStats, $"{path}.baseStats", issues);
            ValidateStringListPatch(patch.TechniqueIds, $"{path}.techniqueIds", issues);
            ValidateStringListPatch(patch.TechniquePoolIds, $"{path}.techniquePoolIds", issues);
            ValidateMapPatch(patch.TraitsBySlot, $"{path}.traitsBySlot", requireNonWhitespaceValues: true, issues);
            ValidatePropertyMapPatch(patch.Properties, $"{path}.properties", issues);
            ValidateCombatantPresetsPatch(patch, path, issues);
        }
    }

    private static void ValidateCombatantPresetsPatch(
        CombatantArchetypePatchDefinition patch,
        string combatantPath,
        ICollection<ContentPackValidationIssue> issues)
    {
        var presetsPath = $"{combatantPath}.presets";
        if (patch.Presets is not null &&
            (patch.AddPresets.Count > 0 || patch.DeletePresetIds.Count > 0 || patch.PatchPresets.Count > 0))
        {
            AddError(
                "malformed-patch",
                presetsPath,
                $"Combatant patch '{patch.Id}' cannot combine full 'presets' replacement with incremental preset operations.",
                issues);
        }

        if (patch.Presets is not null)
        {
            var seenReplace = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < patch.Presets.Count; index++)
            {
                var preset = patch.Presets[index];
                if (preset is null || string.IsNullOrWhiteSpace(preset.Id))
                {
                    AddError("malformed-patch", $"{presetsPath}[{index}]", $"Combatant patch '{patch.Id}' contains a preset with a blank id.", issues);
                    continue;
                }

                if (!seenReplace.Add(preset.Id))
                {
                    AddError("malformed-patch", $"{presetsPath}[{index}]", $"Combatant patch '{patch.Id}' declares duplicate preset id '{preset.Id}'.", issues);
                }
            }
        }

        var addIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < patch.AddPresets.Count; index++)
        {
            var preset = patch.AddPresets[index];
            if (preset is null || string.IsNullOrWhiteSpace(preset.Id))
            {
                AddError("malformed-patch", $"{combatantPath}.addPresets[{index}]", $"Combatant patch '{patch.Id}' contains an added preset with a blank id.", issues);
                continue;
            }

            if (!addIds.Add(preset.Id))
            {
                AddError("malformed-patch", $"{combatantPath}.addPresets[{index}]", $"Combatant patch '{patch.Id}' adds duplicate preset id '{preset.Id}'.", issues);
            }
        }

        var deleteIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < patch.DeletePresetIds.Count; index++)
        {
            var presetId = patch.DeletePresetIds[index];
            if (string.IsNullOrWhiteSpace(presetId))
            {
                AddError("malformed-patch", $"{combatantPath}.removePresetIds[{index}]", $"Combatant patch '{patch.Id}' contains a blank preset id in 'removePresetIds'.", issues);
                continue;
            }

            deleteIds.Add(presetId);
        }

        var patchIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < patch.PatchPresets.Count; index++)
        {
            var presetPatch = patch.PatchPresets[index];
            if (presetPatch is null || string.IsNullOrWhiteSpace(presetPatch.Id))
            {
                AddError("malformed-patch", $"{combatantPath}.patchPresets[{index}]", $"Combatant patch '{patch.Id}' contains a preset patch with a blank id.", issues);
                continue;
            }

            var presetPatchPath = $"{combatantPath}.patchPresets.{presetPatch.Id}";
            if (!patchIds.Add(presetPatch.Id))
            {
                AddError("malformed-patch", presetPatchPath, $"Combatant patch '{patch.Id}' patches duplicate preset id '{presetPatch.Id}'.", issues);
            }

            if (presetPatch.IsEmpty)
            {
                AddError("malformed-patch", presetPatchPath, $"Preset patch '{presetPatch.Id}' on combatant '{patch.Id}' does not declare any patch operations.", issues);
            }

            if (presetPatch.DisplayName is not null && string.IsNullOrWhiteSpace(presetPatch.DisplayName))
            {
                AddError("malformed-patch", $"{presetPatchPath}.displayName", $"Preset patch '{presetPatch.Id}' cannot set a blank 'displayName'.", issues);
            }

            if (presetPatch.StatProfileId.IsSet && presetPatch.StatProfileId.Value is not null && string.IsNullOrWhiteSpace(presetPatch.StatProfileId.Value))
            {
                AddError("malformed-patch", $"{presetPatchPath}.statProfileId", $"Preset patch '{presetPatch.Id}' cannot set a blank 'statProfileId'.", issues);
            }

            ValidateMapPatch(presetPatch.DisplayNames, $"{presetPatchPath}.displayNames", requireNonWhitespaceValues: false, issues);
            ValidateStringListPatch(presetPatch.TechniqueIds, $"{presetPatchPath}.techniqueIds", issues);
            ValidateMapPatch(presetPatch.IndividualValues, $"{presetPatchPath}.individualValues", issues);
            ValidateMapPatch(presetPatch.EffortValues, $"{presetPatchPath}.effortValues", issues);
            ValidateMapPatch(presetPatch.TraitsBySlot, $"{presetPatchPath}.traitsBySlot", requireNonWhitespaceValues: true, issues);
        }

        foreach (var id in addIds)
        {
            if (deleteIds.Contains(id))
            {
                AddError("malformed-patch", presetsPath, $"Combatant patch '{patch.Id}' both adds and removes preset '{id}'.", issues);
            }

            if (patchIds.Contains(id))
            {
                AddError("malformed-patch", presetsPath, $"Combatant patch '{patch.Id}' both adds and patches preset '{id}'.", issues);
            }
        }

        foreach (var id in patchIds)
        {
            if (deleteIds.Contains(id))
            {
                AddError("malformed-patch", presetsPath, $"Combatant patch '{patch.Id}' both patches and removes preset '{id}'.", issues);
            }
        }
    }

    private static void ValidateStringListPatch(
        StringListPatch patch,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (patch.IsEmpty)
        {
            return;
        }

        if (patch.Replace is not null && (patch.Add.Count > 0 || patch.Delete.Count > 0))
        {
            AddError(
                "malformed-patch",
                path,
                $"Patch at '{path}' cannot combine full replacement with add/remove operations.",
                issues);
        }

        if (patch.Replace is not null)
        {
            for (var index = 0; index < patch.Replace.Count; index++)
            {
                if (string.IsNullOrWhiteSpace(patch.Replace[index]))
                {
                    AddError("malformed-patch", $"{path}[{index}]", $"Patch at '{path}' contains a blank value.", issues);
                }
            }
        }

        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < patch.Add.Count; index++)
        {
            var value = patch.Add[index];
            if (string.IsNullOrWhiteSpace(value))
            {
                AddError("malformed-patch", $"{path}[{index}]", $"Patch at '{path}' contains a blank added value.", issues);
                continue;
            }

            added.Add(value);
        }

        for (var index = 0; index < patch.Delete.Count; index++)
        {
            var value = patch.Delete[index];
            if (string.IsNullOrWhiteSpace(value))
            {
                AddError("malformed-patch", $"{path}[{index}]", $"Patch at '{path}' contains a blank removed value.", issues);
                continue;
            }

            if (added.Contains(value))
            {
                AddError("malformed-patch", path, $"Patch at '{path}' both adds and removes '{value}'.", issues);
            }
        }
    }

    private static void ValidatePropertyMapPatch(
        MapPatch<PropertyValue> patch,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (patch.IsEmpty)
        {
            return;
        }

        var setKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in patch.Set.Keys)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                AddError("malformed-patch", path, $"Patch at '{path}' contains a blank key.", issues);
                continue;
            }

            var trimmed = key.Trim();
            if (!setKeys.Add(trimmed))
            {
                AddError("malformed-patch", path, $"Patch at '{path}' contains duplicate key '{trimmed}'.", issues);
            }
        }

        for (var index = 0; index < patch.Delete.Count; index++)
        {
            var key = patch.Delete[index];
            if (string.IsNullOrWhiteSpace(key))
            {
                AddError("malformed-patch", $"{path}[{index}]", $"Patch at '{path}' contains a blank removed key.", issues);
                continue;
            }

            var trimmed = key.Trim();
            if (setKeys.Contains(trimmed))
            {
                AddError("malformed-patch", path, $"Patch at '{path}' both sets and removes key '{trimmed}'.", issues);
            }
        }
    }

    private static void ValidateMapPatch<TValue>(
        MapPatch<TValue> patch,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (patch.IsEmpty)
        {
            return;
        }

        var setKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in patch.Set.Keys)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                AddError("malformed-patch", path, $"Patch at '{path}' contains a blank key.", issues);
                continue;
            }

            setKeys.Add(key);
        }

        for (var index = 0; index < patch.Delete.Count; index++)
        {
            var key = patch.Delete[index];
            if (string.IsNullOrWhiteSpace(key))
            {
                AddError("malformed-patch", $"{path}[{index}]", $"Patch at '{path}' contains a blank removed key.", issues);
                continue;
            }

            if (setKeys.Contains(key))
            {
                AddError("malformed-patch", path, $"Patch at '{path}' both sets and removes key '{key}'.", issues);
            }
        }
    }

    private static void ValidateMapPatch(
        MapPatch<string> patch,
        string path,
        bool requireNonWhitespaceValues,
        ICollection<ContentPackValidationIssue> issues)
    {
        ValidateMapPatch<string>(patch, path, issues);

        if (!requireNonWhitespaceValues)
        {
            return;
        }

        foreach (var (key, value) in patch.Set)
        {
            if (!string.IsNullOrWhiteSpace(key) && string.IsNullOrWhiteSpace(value))
            {
                AddError("malformed-patch", $"{path}.{key}", $"Patch at '{path}.{key}' cannot set a blank value.", issues);
            }
        }
    }

    private static void ValidateEffectListPatch(
        EffectListPatch patch,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (patch.IsEmpty)
        {
            return;
        }

        if (patch.Replace is not null && patch.Add.Count > 0)
        {
            AddError(
                "malformed-patch",
                path,
                $"Patch at '{path}' cannot combine full 'effects' replacement with 'addEffects'.",
                issues);
        }

        if (patch.Replace is not null)
        {
            ValidatePatchEffectAtoms(patch.Replace, path, issues);
        }

        if (patch.Add.Count > 0)
        {
            ValidatePatchEffectAtoms(patch.Add, path, issues);
        }
    }

    private static void ValidatePatchEffectAtoms(
        IReadOnlyList<EffectAtom> effects,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        for (var index = 0; index < effects.Count; index++)
        {
            var effect = effects[index];
            var effectPath = $"{path}[{index}]";
            if (effect is null)
            {
                AddError("malformed-patch", effectPath, $"Patch at '{effectPath}' contains a null effect.", issues);
                continue;
            }

            if (!BattleEngine.IsSupportedAtomKind(effect.Kind))
            {
                AddError(
                    "unsupported-atom-kind",
                    $"{effectPath}.kind",
                    $"Effect uses unsupported atom kind '{effect.Kind}'.",
                    issues);
            }

            ValidateScriptAtomStructure(effect, effectPath, issues);

            if (effect.Kind == AtomKind.BlockTokenApplication)
            {
                if (string.IsNullOrWhiteSpace(effect.TokenTag))
                {
                    AddError(
                        "missing-token-tag",
                        $"{effectPath}.tokenTag",
                        "Token application blockers require 'tokenTag'.",
                        issues);
                }

                if (effect.ChancePercent is not null)
                {
                    AddError(
                        "unsupported-blocker-chance",
                        $"{effectPath}.chancePercent",
                        "Token application blockers do not support 'chancePercent'.",
                        issues);
                }
            }

            ValidatePropertyAtom(effect, effectPath, issues);
            ValidateInterceptionAndSourceTagAtom(effect, effectPath, issues);
            ValidateCombatMutationAtomStructure(effect, effectPath, issues);
            ValidateFormulaStructure(effect.Amount, $"{effectPath}.amount", issues);
            ValidateFormulaStructure(effect.ChancePercent, $"{effectPath}.chancePercent", issues);
            ValidateGuardStructure(effect.Guard, $"{effectPath}.guard", issues);
        }
    }

    private static void ValidatePatchTargets(
        IReadOnlyList<ContentPackDefinition> packs,
        ICollection<ContentPackValidationIssue> issues)
    {
        var hasCycles = PackDependencyGraph.FindCycles(packs).Count > 0;
        var orderedPacks = hasCycles ? packs : PackDependencyGraph.OrderTopologically(packs);

        var allAffinityDeclarers = BuildFirstDeclarerMap(orderedPacks, p => p.Ruleset.Affinities.Select(x => x.Id));
        var allTokenDeclarers = BuildFirstDeclarerMap(orderedPacks, p => p.Ruleset.Tokens.Select(x => x.Id));
        var allTraitDeclarers = BuildFirstDeclarerMap(orderedPacks, p => p.Ruleset.Traits.Select(x => x.Id));
        var allTechniqueDeclarers = BuildFirstDeclarerMap(orderedPacks, p => p.Ruleset.Techniques.Select(x => x.Id));
        var allCombatantDeclarers = BuildFirstDeclarerMap(orderedPacks, p => p.Ruleset.CombatantArchetypes.Select(x => x.Id));

        if (hasCycles)
        {
            // When cycles prevent topological ordering, still report genuinely missing targets.
            var affinityDeclarers = BuildDeclarerIndexMap(orderedPacks, p => p.Ruleset.Affinities.Select(x => x.Id));
            var tokenDeclarers = BuildDeclarerIndexMap(orderedPacks, p => p.Ruleset.Tokens.Select(x => x.Id));
            var traitDeclarers = BuildDeclarerIndexMap(orderedPacks, p => p.Ruleset.Traits.Select(x => x.Id));
            var techniqueDeclarers = BuildDeclarerIndexMap(orderedPacks, p => p.Ruleset.Techniques.Select(x => x.Id));
            var combatantDeclarers = BuildDeclarerIndexMap(orderedPacks, p => p.Ruleset.CombatantArchetypes.Select(x => x.Id));

            for (var packIndex = 0; packIndex < orderedPacks.Count; packIndex++)
            {
                var pack = orderedPacks[packIndex];
                if (pack.Patches.IsEmpty)
                {
                    continue;
                }

                ValidateCyclicTargets(pack.Id, packIndex, pack.Patches.Affinities.Select(x => x.Id), "affinity", "ruleset.affinities", affinityDeclarers, issues);
                ValidateCyclicTargets(pack.Id, packIndex, pack.Patches.Tokens.Select(x => x.Id), "token", "ruleset.tokens", tokenDeclarers, issues);
                ValidateCyclicTargets(pack.Id, packIndex, pack.Patches.Traits.Select(x => x.Id), "trait", "ruleset.traits", traitDeclarers, issues);
                ValidateCyclicTargets(pack.Id, packIndex, pack.Patches.Techniques.Select(x => x.Id), "technique", "ruleset.techniques", techniqueDeclarers, issues);
                ValidateCyclicTargets(pack.Id, packIndex, pack.Patches.Combatants.Select(x => x.Id), "combatant", "ruleset.combatants", combatantDeclarers, issues);
            }

            return;
        }

        var definedAffinities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definedTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definedTraits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definedTechniques = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definedCombatants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var combatantPresets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var pack in orderedPacks)
        {
            var packPatches = pack.Patches;
            if (!packPatches.IsEmpty)
            {
                var ownAffinities = packPatches.Affinities.Count > 0
                    ? pack.Ruleset.Affinities.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Affinities)
                {
                    if (ValidatePatchTarget(pack.Id, patch.Id, "affinity", "ruleset.affinities", definedAffinities, allAffinityDeclarers, issues) &&
                        ownAffinities is not null &&
                        ownAffinities.Contains(patch.Id))
                    {
                        AddSamePackClobberError(pack.Id, patch.Id, "affinity", "ruleset.affinities", issues);
                    }
                }

                var ownTokens = packPatches.Tokens.Count > 0
                    ? pack.Ruleset.Tokens.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Tokens)
                {
                    if (ValidatePatchTarget(pack.Id, patch.Id, "token", "ruleset.tokens", definedTokens, allTokenDeclarers, issues) &&
                        ownTokens is not null &&
                        ownTokens.Contains(patch.Id))
                    {
                        AddSamePackClobberError(pack.Id, patch.Id, "token", "ruleset.tokens", issues);
                    }
                }

                var ownTraits = packPatches.Traits.Count > 0
                    ? pack.Ruleset.Traits.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Traits)
                {
                    if (ValidatePatchTarget(pack.Id, patch.Id, "trait", "ruleset.traits", definedTraits, allTraitDeclarers, issues) &&
                        ownTraits is not null &&
                        ownTraits.Contains(patch.Id))
                    {
                        AddSamePackClobberError(pack.Id, patch.Id, "trait", "ruleset.traits", issues);
                    }
                }

                var ownTechniques = packPatches.Techniques.Count > 0
                    ? pack.Ruleset.Techniques.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Techniques)
                {
                    if (ValidatePatchTarget(pack.Id, patch.Id, "technique", "ruleset.techniques", definedTechniques, allTechniqueDeclarers, issues) &&
                        ownTechniques is not null &&
                        ownTechniques.Contains(patch.Id))
                    {
                        AddSamePackClobberError(pack.Id, patch.Id, "technique", "ruleset.techniques", issues);
                    }
                }

                var ownCombatants = packPatches.Combatants.Count > 0
                    ? pack.Ruleset.CombatantArchetypes.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Combatants)
                {
                    if (!definedCombatants.Contains(patch.Id))
                    {
                        if (!TryReportResidualPresetPatchTargets(pack, patch, issues))
                        {
                            ValidatePatchTarget(pack.Id, patch.Id, "combatant", "ruleset.combatants", definedCombatants, allCombatantDeclarers, issues);
                        }

                        continue;
                    }

                    if (ownCombatants is not null && ownCombatants.Contains(patch.Id))
                    {
                        AddSamePackClobberError(pack.Id, patch.Id, "combatant", "ruleset.combatants", issues);
                        continue;
                    }

                    var presetIds = combatantPresets[patch.Id];
                    if (patch.Presets is not null)
                    {
                        presetIds.Clear();
                        foreach (var preset in patch.Presets)
                        {
                            if (preset is not null && !string.IsNullOrWhiteSpace(preset.Id))
                            {
                                presetIds.Add(preset.Id);
                            }
                        }

                        continue;
                    }

                    foreach (var deleteId in patch.DeletePresetIds)
                    {
                        presetIds.Remove(deleteId);
                    }

                    foreach (var presetPatch in patch.PatchPresets)
                    {
                        if (presetPatch is null || string.IsNullOrWhiteSpace(presetPatch.Id))
                        {
                            continue;
                        }

                        if (!presetIds.Contains(presetPatch.Id))
                        {
                            AddError(
                                "missing-patch-target",
                                $"ruleset.combatants.{patch.Id}.patchPresets.{presetPatch.Id}",
                                $"Patch for combatant '{patch.Id}' in pack '{pack.Id}' targets missing preset '{presetPatch.Id}'.",
                                issues);
                        }
                    }

                    foreach (var added in patch.AddPresets)
                    {
                        if (added is not null && !string.IsNullOrWhiteSpace(added.Id))
                        {
                            presetIds.Add(added.Id);
                        }
                    }
                }
            }

            foreach (var affinity in pack.Ruleset.Affinities)
            {
                definedAffinities.Add(affinity.Id);
            }

            foreach (var token in pack.Ruleset.Tokens)
            {
                definedTokens.Add(token.Id);
            }

            foreach (var trait in pack.Ruleset.Traits)
            {
                definedTraits.Add(trait.Id);
            }

            foreach (var technique in pack.Ruleset.Techniques)
            {
                definedTechniques.Add(technique.Id);
            }

            foreach (var combatant in pack.Ruleset.CombatantArchetypes)
            {
                definedCombatants.Add(combatant.Id);
                combatantPresets[combatant.Id] = combatant.Presets
                    .Select(p => p.Id)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    private static Dictionary<string, string> BuildFirstDeclarerMap(
        IReadOnlyList<ContentPackDefinition> orderedPacks,
        Func<ContentPackDefinition, IEnumerable<string>> getIds)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in orderedPacks)
        {
            foreach (var id in getIds(pack))
            {
                map.TryAdd(id, pack.Id);
            }
        }

        return map;
    }

    private static bool ValidatePatchTarget(
        string packId,
        string targetId,
        string entityKind,
        string pathPrefix,
        ISet<string> definedSoFar,
        IReadOnlyDictionary<string, string> allDeclarers,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(targetId))
        {
            return false;
        }

        if (definedSoFar.Contains(targetId))
        {
            return true;
        }

        var path = $"{pathPrefix}.{targetId}";
        if (allDeclarers.TryGetValue(targetId, out var laterPackId) &&
            !string.Equals(laterPackId, packId, StringComparison.OrdinalIgnoreCase))
        {
            AddError(
                "missing-patch-target",
                path,
                $"Patch for {entityKind} '{targetId}' in pack '{packId}' cannot be applied because '{targetId}' is not defined by any preceding pack (defined later by pack '{laterPackId}'; declare a dependency on '{laterPackId}').",
                issues);
        }
        else
        {
            AddError(
                "missing-patch-target",
                path,
                $"Patch for {entityKind} '{targetId}' in pack '{packId}' targets missing {entityKind} '{targetId}'.",
                issues);
        }

        return false;
    }

    private static void AddSamePackClobberError(
        string packId,
        string targetId,
        string entityKind,
        string pathPrefix,
        ICollection<ContentPackValidationIssue> issues)
    {
        AddError(
            "malformed-patch",
            $"{pathPrefix}.{targetId}",
            $"Pack '{packId}' cannot both patch and define {entityKind} '{targetId}' (the patch would be overwritten by the pack's own definition).",
            issues);
    }

    private static bool TryReportResidualPresetPatchTargets(
        ContentPackDefinition pack,
        CombatantArchetypePatchDefinition patch,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(patch.Id) || !IsPresetPatchOnly(patch))
        {
            return false;
        }

        var localCombatant = pack.Ruleset.CombatantArchetypes.FirstOrDefault(
            c => string.Equals(c.Id, patch.Id, StringComparison.OrdinalIgnoreCase));
        if (localCombatant is null)
        {
            return false;
        }

        var localPresetIds = localCombatant.Presets
            .Select(p => p.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var reportedMissingPreset = false;
        var hasPresentPreset = false;
        foreach (var presetPatch in patch.PatchPresets)
        {
            if (presetPatch is null || string.IsNullOrWhiteSpace(presetPatch.Id))
            {
                continue;
            }

            if (!localPresetIds.Contains(presetPatch.Id))
            {
                AddError(
                    "missing-patch-target",
                    $"ruleset.combatants.{patch.Id}.patchPresets.{presetPatch.Id}",
                    $"Patch for combatant '{patch.Id}' in pack '{pack.Id}' targets missing preset '{presetPatch.Id}'.",
                    issues);
                reportedMissingPreset = true;
            }
            else
            {
                hasPresentPreset = true;
            }
        }

        return reportedMissingPreset && !hasPresentPreset;
    }

    private static bool IsPresetPatchOnly(CombatantArchetypePatchDefinition patch)
    {
        return patch.PatchPresets.Count > 0 &&
               patch.DisplayName is null &&
               patch.DisplayNames.IsEmpty &&
               patch.AffinityIds.IsEmpty &&
               patch.Stats.IsEmpty &&
               patch.BaseStats.IsEmpty &&
               patch.TechniqueIds.IsEmpty &&
               patch.TechniquePoolIds.IsEmpty &&
               patch.TraitsBySlot.IsEmpty &&
               !patch.PortraitAssetId.IsSet &&
               patch.Presets is null &&
               patch.AddPresets.Count == 0 &&
               patch.DeletePresetIds.Count == 0;
    }

    private static Dictionary<string, HashSet<int>> BuildDeclarerIndexMap(
        IReadOnlyList<ContentPackDefinition> packs,
        Func<ContentPackDefinition, IEnumerable<string>> getIds)
    {
        var map = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < packs.Count; i++)
        {
            foreach (var id in getIds(packs[i]))
            {
                if (!map.TryGetValue(id, out var set))
                {
                    set = [];
                    map[id] = set;
                }

                set.Add(i);
            }
        }

        return map;
    }

    private static void ValidateCyclicTargets(
        string packId,
        int packIndex,
        IEnumerable<string> patchTargetIds,
        string entityKind,
        string pathPrefix,
        IReadOnlyDictionary<string, HashSet<int>> declarersByTarget,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var targetId in patchTargetIds)
        {
            if (string.IsNullOrWhiteSpace(targetId))
            {
                continue;
            }

            var definedByOtherPack = declarersByTarget.TryGetValue(targetId, out var indices) &&
                                     indices.Any(index => index != packIndex);
            if (!definedByOtherPack)
            {
                AddError(
                    "missing-patch-target",
                    $"{pathPrefix}.{targetId}",
                    $"Patch for {entityKind} '{targetId}' in pack '{packId}' targets missing {entityKind} '{targetId}'.",
                    issues);
            }
        }
    }

    private static void ValidateBaseRulesetConflicts(
        IReadOnlyList<ContentPackDefinition> packs,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (packs.Count <= 1)
        {
            return;
        }

        var ancestors = PackDependencyGraph.BuildAncestors(packs);

        ValidateBaseRulesetPolicyConflict(
            packs,
            ancestors,
            RulesetPolicyFlags.StatSchema,
            "statSchema",
            pack => pack.Ruleset.StatSchema,
            issues);
        ValidateBaseRulesetPolicyConflict(
            packs,
            ancestors,
            RulesetPolicyFlags.DamageModel,
            "damageModel",
            pack => pack.Ruleset.DamageModel,
            issues);
        ValidateBaseRulesetPolicyConflict(
            packs,
            ancestors,
            RulesetPolicyFlags.StatDerivation,
            "statDerivation",
            pack => pack.Ruleset.StatDerivation,
            issues);
        ValidateBaseRulesetPolicyConflict(
            packs,
            ancestors,
            RulesetPolicyFlags.ResourceExhaustion,
            "resourceExhaustion",
            pack => pack.Ruleset.ResourceExhaustion,
            issues);
        ValidateBaseRulesetPolicyConflict(
            packs,
            ancestors,
            RulesetPolicyFlags.SwitchOutCleanup,
            "switchOutCleanup",
            pack => pack.Ruleset.SwitchOutCleanup,
            issues);
    }

    private static void ValidateBaseRulesetPolicyConflict<TPolicy>(
        IReadOnlyList<ContentPackDefinition> packs,
        HashSet<int>[] ancestors,
        RulesetPolicyFlags flag,
        string propertyName,
        Func<ContentPackDefinition, TPolicy> selector,
        ICollection<ContentPackValidationIssue> issues)
    {
        var declarers = new List<int>();
        for (var i = 0; i < packs.Count; i++)
        {
            if (packs[i].DeclaredRulesetPolicies.HasFlag(flag))
            {
                declarers.Add(i);
            }
        }

        if (declarers.Count <= 1)
        {
            return;
        }

        var maximalDeclarers = new List<int>();
        foreach (var candidate in declarers)
        {
            var superseded = declarers.Any(other =>
                other != candidate &&
                ancestors[other].Contains(candidate) &&
                !ancestors[candidate].Contains(other));
            if (!superseded)
            {
                maximalDeclarers.Add(candidate);
            }
        }

        if (maximalDeclarers.Count <= 1)
        {
            return;
        }

        var comparer = EqualityComparer<TPolicy>.Default;
        var referenceValue = selector(packs[maximalDeclarers[0]]);
        var hasConflict = maximalDeclarers.Skip(1).Any(index => !comparer.Equals(referenceValue, selector(packs[index])));
        if (!hasConflict)
        {
            return;
        }

        var conflictingPackIds = maximalDeclarers
            .Select(index => packs[index].Id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.Ordinal)
            .Select(id => $"'{id}'")
            .ToArray();

        AddError(
            "conflicting-base-ruleset",
            $"ruleset.{propertyName}",
            $"Multiple packs declare conflicting '{propertyName}' policies without a dependency ordering: {string.Join(", ", conflictingPackIds)}.",
            issues);
    }

    internal static bool IsVersionAtLeast(string actual, string required)
    {
        if (Version.TryParse(actual, out var actualVersion)
            && Version.TryParse(required, out var requiredVersion))
        {
            return actualVersion >= requiredVersion;
        }

        return string.Compare(actual, required, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void ValidateAffinityChart(
        RulesetDefinition ruleset,
        ISet<string> affinityIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var (attackAffinityId, row) in ruleset.AffinityChart.Values)
        {
            RequireKnown(
                affinityIds,
                attackAffinityId,
                "missing-affinity",
                $"ruleset.affinityChart.{attackAffinityId}",
                $"Affinity chart attack affinity '{attackAffinityId}' is not defined.",
                issues);

            foreach (var defenseAffinityId in row.Keys)
            {
                RequireKnown(
                    affinityIds,
                    defenseAffinityId,
                    "missing-affinity",
                    $"ruleset.affinityChart.{attackAffinityId}.{defenseAffinityId}",
                    $"Affinity chart defense affinity '{defenseAffinityId}' is not defined.",
                    issues);
            }
        }
    }

    private static void ValidateDamageModel(
        RulesetDefinition ruleset,
        ICollection<ContentPackValidationIssue> issues)
    {
        var damageModel = ruleset.DamageModel;
        for (var index = 0; index < damageModel.CriticalStageChances.Count; index++)
        {
            var chance = damageModel.CriticalStageChances[index];
            if (chance < 0 || chance > 100)
            {
                AddError(
                    "invalid-critical-stage-chance",
                    $"ruleset.damageModel.criticalStageChances[{index}]",
                    $"Critical stage chance '{chance}' must be between 0 and 100.",
                    issues);
            }
        }

        if (damageModel.RandomDamageMin.HasValue != damageModel.RandomDamageMax.HasValue)
        {
            var missingPath = damageModel.RandomDamageMin.HasValue
                ? "ruleset.damageModel.randomDamageMax"
                : "ruleset.damageModel.randomDamageMin";
            AddError(
                "invalid-damage-variance",
                missingPath,
                "Damage variance requires both 'randomDamageMin' and 'randomDamageMax' to be specified.",
                issues);
        }

        if (damageModel.RandomDamageMin is < 0m)
        {
            AddError(
                "invalid-damage-variance",
                "ruleset.damageModel.randomDamageMin",
                $"Damage variance minimum '{damageModel.RandomDamageMin.Value}' must be non-negative.",
                issues);
        }

        if (damageModel.RandomDamageMax is < 0m)
        {
            AddError(
                "invalid-damage-variance",
                "ruleset.damageModel.randomDamageMax",
                $"Damage variance maximum '{damageModel.RandomDamageMax.Value}' must be non-negative.",
                issues);
        }

        if (damageModel.RandomDamageMin is { } min && damageModel.RandomDamageMax is { } max && min > max)
        {
            AddError(
                "invalid-damage-variance",
                "ruleset.damageModel.randomDamageMin",
                $"Damage variance minimum '{min}' cannot exceed maximum '{max}'.",
                issues);
        }
    }

    private static void ValidateResourceExhaustion(
        RulesetDefinition ruleset,
        ISet<string> techniqueIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (ruleset.ResourceExhaustion.FallbackTechniqueId is not { } fallbackTechniqueId)
        {
            return;
        }

        RequireKnown(
            techniqueIds,
            fallbackTechniqueId,
            "missing-technique",
            "ruleset.resourceExhaustion.fallbackTechniqueId",
            $"Resource exhaustion fallback references missing technique '{fallbackTechniqueId}'.",
            issues);
    }

    private static void ValidateStatProfiles(
        RulesetDefinition ruleset,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var profile in ruleset.StatProfiles)
        {
            ValidatePropertyBag(profile.Properties, $"ruleset.statProfiles.{profile.Id}.properties", $"Stat profile '{profile.Id}'", issues);
        }
    }

    private static void ValidateTraits(
        RulesetDefinition ruleset,
        EffectValidationContext effectContext,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var token in ruleset.Tokens)
        {
            if (token.ClearOnSwitchOut && token.Scope != TokenScope.Combatant)
            {
                AddError(
                    "invalid-token-switch-cleanup",
                    $"ruleset.tokens.{token.Id}.clearOnSwitchOut",
                    $"Token '{token.Id}' sets 'clearOnSwitchOut' but has scope '{token.Scope}'; only combatant-scoped tokens can clear on switch-out.",
                    issues);
            }

            if (token.MaxStacks is < 1)
            {
                AddError(
                    "invalid-token-max-stacks",
                    $"ruleset.tokens.{token.Id}.maxStacks",
                    $"Token '{token.Id}' sets 'maxStacks' to {token.MaxStacks.Value}; maxStacks must be at least 1 when specified.",
                    issues);
            }

            if (token.ExclusiveTag is not null && string.IsNullOrWhiteSpace(token.ExclusiveTag))
            {
                AddError(
                    "invalid-token-exclusive-tag",
                    $"ruleset.tokens.{token.Id}.exclusiveTag",
                    $"Token '{token.Id}' cannot specify a blank 'exclusiveTag'.",
                    issues);
            }

            ValidatePropertyBag(token.Properties, $"ruleset.tokens.{token.Id}.properties", $"Token '{token.Id}'", issues);

            ValidateEffects(
                token.Effects,
                $"ruleset.tokens.{token.Id}.effects",
                effectContext,
                issues);
        }

        foreach (var trait in ruleset.Traits)
        {
            if (effectContext.TraitSlotIds.Count > 0)
            {
                RequireKnown(
                    effectContext.TraitSlotIds,
                    trait.SlotId,
                    "missing-trait-slot",
                    $"ruleset.traits.{trait.Id}.slotId",
                    $"Trait '{trait.Id}' references missing slot '{trait.SlotId}'.",
                    issues);
            }

            ValidatePropertyBag(trait.Properties, $"ruleset.traits.{trait.Id}.properties", $"Trait '{trait.Id}'", issues);

            ValidateEffects(
                trait.Effects,
                $"ruleset.traits.{trait.Id}.effects",
                effectContext,
                issues);
        }
    }

    private static void ValidateTechniques(
        RulesetDefinition ruleset,
        ISet<string> affinityIds,
        EffectValidationContext effectContext,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var technique in ruleset.Techniques)
        {
            if (!string.IsNullOrWhiteSpace(technique.AffinityId))
            {
                RequireKnown(
                    affinityIds,
                    technique.AffinityId,
                    "missing-affinity",
                    $"ruleset.techniques.{technique.Id}.affinityId",
                    $"Technique '{technique.Id}' references missing affinity '{technique.AffinityId}'.",
                    issues);
            }

            foreach (var defenderAffinityId in technique.AffinityMultiplierOverrides.Keys)
            {
                RequireKnown(
                    affinityIds,
                    defenderAffinityId,
                    "missing-affinity",
                    $"ruleset.techniques.{technique.Id}.affinityOverrides.{defenderAffinityId}",
                    $"Technique '{technique.Id}' overrides missing defender affinity '{defenderAffinityId}'.",
                    issues);
            }

            ValidatePropertyBag(technique.Properties, $"ruleset.techniques.{technique.Id}.properties", $"Technique '{technique.Id}'", issues);

            ValidateEffects(
                technique.Effects,
                $"ruleset.techniques.{technique.Id}.effects",
                effectContext,
                issues);
        }
    }

    private static void ValidateInterceptionAuthoringGuidance(
        RulesetDefinition ruleset,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var token in ruleset.Tokens)
        {
            if (!string.IsNullOrWhiteSpace(token.ExclusiveTag) && token.MaxStacks is > 1)
            {
                AddWarning(
                    "exclusive-token-max-stacks",
                    $"ruleset.tokens.{token.Id}.maxStacks",
                    $"Token '{token.Id}' declares both 'exclusiveTag' and 'maxStacks' > 1; same-id re-application is blocked by 'exclusiveTag'.",
                    issues);
            }
        }

        foreach (var technique in ruleset.Techniques)
        {
            for (var index = 0; index < technique.Effects.Count; index++)
            {
                var phase = technique.Effects[index].Phase;
                if (phase is EffectPhase.BeforeDirectDamage or
                    EffectPhase.BeforeStatStageChange or
                    EffectPhase.BeforeTokenApply or
                    EffectPhase.OnFaint or
                    EffectPhase.OnTokenExpired)
                {
                    AddWarning(
                        "unused-technique-effect-phase",
                        $"ruleset.techniques.{technique.Id}.effects[{index}].phase",
                        $"Technique '{technique.Id}' declares an effect on phase '{phase}', which is evaluated only on traits and tokens.",
                        issues);
                }
            }
        }
    }

    private static void ValidateAiHints(
        RulesetDefinition ruleset,
        ICollection<ContentPackValidationIssue> issues)
    {
        var techniques = ruleset.Techniques.ToArray();
        if (techniques.Length == 0)
        {
            return;
        }

        var hinted = 0;
        var candidates = 0;
        foreach (var technique in techniques)
        {
            var hasHints = technique.AiHints.Roles.Count > 0 || technique.AiHints.Weights.Count > 0;
            if (hasHints)
            {
                hinted++;
                ValidateKnownAiHints(technique, issues);
                ValidateRedundantAiHints(technique, issues);
            }
            else if (IsStrategicHintCandidate(technique))
            {
                candidates++;
                AddWarning(
                    "candidate-ai-hint",
                    $"ruleset.techniques.{technique.Id}.aiHints",
                    $"Technique '{technique.Id}' has strategic non-damage effects and may benefit from generic aiHints.",
                    issues);
            }
        }

        AddInfo(
            "ai-hint-coverage",
            "ruleset.techniques.aiHints",
            $"AI hint coverage: {hinted}/{techniques.Length} techniques annotated; {candidates} unannotated strategic candidates.",
            issues);
    }

    private static void ValidateKnownAiHints(
        TechniqueDefinition technique,
        ICollection<ContentPackValidationIssue> issues)
    {
        var roles = technique.AiHints.Roles.ToArray();
        for (var index = 0; index < roles.Length; index++)
        {
            if (!KnownAiHintRoles.Contains(roles[index]))
            {
                AddWarning(
                    "unknown-ai-hint-role",
                    $"ruleset.techniques.{technique.Id}.aiHints.roles[{index}]",
                    $"Technique '{technique.Id}' declares unknown AI hint role '{roles[index]}'.",
                    issues);
            }
        }

        foreach (var weight in technique.AiHints.Weights.Keys)
        {
            if (!KnownAiHintWeights.Contains(weight))
            {
                AddWarning(
                    "unknown-ai-hint-weight",
                    $"ruleset.techniques.{technique.Id}.aiHints.weights.{weight}",
                    $"Technique '{technique.Id}' declares unknown AI hint weight '{weight}'.",
                    issues);
            }
        }
    }

    private static void ValidateRedundantAiHints(
        TechniqueDefinition technique,
        ICollection<ContentPackValidationIssue> issues)
    {
        var roles = technique.AiHints.Roles.ToArray();
        for (var index = 0; index < roles.Length; index++)
        {
            var role = roles[index];
            if (string.Equals(role, "hazard", StringComparison.OrdinalIgnoreCase)
                && !TechniqueAppliesTokenToSideOrField(technique))
            {
                AddWarning(
                    "redundant-ai-hint-role",
                    $"ruleset.techniques.{technique.Id}.aiHints.roles[{index}]",
                    $"Technique '{technique.Id}' declares hazard intent but does not apply a side or field token.",
                    issues);
            }

            if (string.Equals(role, "recovery", StringComparison.OrdinalIgnoreCase)
                && !technique.Effects.Any(effect => effect.Kind == AtomKind.Heal))
            {
                AddWarning(
                    "redundant-ai-hint-role",
                    $"ruleset.techniques.{technique.Id}.aiHints.roles[{index}]",
                    $"Technique '{technique.Id}' declares recovery intent but does not heal.",
                    issues);
            }
        }
    }

    private static bool IsStrategicHintCandidate(TechniqueDefinition technique)
    {
        if (technique.DealsDamage)
        {
            return false;
        }

        return technique.Effects.Any(effect => effect.Kind is
            AtomKind.ApplyToken or
            AtomKind.ClearToken or
            AtomKind.ClearTokensByTag or
            AtomKind.BlockTokenApplication or
            AtomKind.Heal or
            AtomKind.ModifyStatStage or
            AtomKind.ResetStatStages or
            AtomKind.ModifyAccuracy or
            AtomKind.ModifyActionStat or
            AtomKind.PreserveHealthFloor or
            AtomKind.QueueContinuation or
            AtomKind.SwitchActive or
            AtomKind.ForceSwitch or
            AtomKind.TransferTokens or
            AtomKind.SetTraitSlot or
            AtomKind.SwapTraitSlot or
            AtomKind.SetAffinities or
            AtomKind.AddAffinity or
            AtomKind.ClearAffinity or
            AtomKind.ModifyResource or
            AtomKind.TransferStatStages or
            AtomKind.CopyStatStages or
            AtomKind.StealPositiveStatStages or
            AtomKind.ReverseActionOrder);
    }

    private static bool TechniqueAppliesTokenToSideOrField(TechniqueDefinition technique)
    {
        return technique.Effects.Any(effect =>
            effect.Kind == AtomKind.ApplyToken &&
            effect.Target is ActorSelector.TargetSide or ActorSelector.UserSide or ActorSelector.Field);
    }

    private static void ValidateCombatants(
        RulesetDefinition ruleset,
        ISet<string> affinityIds,
        ISet<string> traitSlotIds,
        ISet<string> traitIds,
        IReadOnlyDictionary<string, TraitDefinition> traitsById,
        ISet<string> techniqueIds,
        ISet<string> statProfileIds,
        ISet<string> assetIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var combatant in ruleset.CombatantArchetypes)
        {
            ValidateCombatantStats(ruleset.StatSchema, combatant, issues);
            ValidatePropertyBag(combatant.Properties, $"ruleset.combatants.{combatant.Id}.properties", $"Combatant '{combatant.Id}'", issues);

            for (var index = 0; index < combatant.AffinityIds.Count; index++)
            {
                var affinityId = combatant.AffinityIds[index];
                RequireKnown(
                    affinityIds,
                    affinityId,
                    "missing-affinity",
                    $"ruleset.combatants.{combatant.Id}.affinityIds[{index}]",
                    $"Combatant '{combatant.Id}' references missing affinity '{affinityId}'.",
                    issues);
            }

            ValidateTechniqueList(
                combatant.TechniqueIds,
                techniqueIds,
                $"ruleset.combatants.{combatant.Id}.techniqueIds",
                $"Combatant '{combatant.Id}'",
                issues);

            ValidateTechniqueList(
                combatant.TechniquePoolIds,
                techniqueIds,
                $"ruleset.combatants.{combatant.Id}.techniquePoolIds",
                $"Combatant '{combatant.Id}' technique pool",
                issues);

            ValidateTraitsBySlot(
                combatant.TraitsBySlot,
                traitSlotIds,
                traitIds,
                traitsById,
                $"ruleset.combatants.{combatant.Id}.traitsBySlot",
                $"Combatant '{combatant.Id}'",
                issues);

            if (!string.IsNullOrWhiteSpace(combatant.PortraitAssetId))
            {
                RequireKnown(
                    assetIds,
                    combatant.PortraitAssetId,
                    "missing-asset",
                    $"ruleset.combatants.{combatant.Id}.portraitAssetId",
                    $"Combatant '{combatant.Id}' references missing portrait asset '{combatant.PortraitAssetId}'.",
                    issues);
            }

            ValidatePresets(combatant, traitSlotIds, traitIds, traitsById, techniqueIds, statProfileIds, issues);
        }
    }

    private static void ValidateTraitsBySlot(
        IReadOnlyDictionary<string, string> traitsBySlot,
        ISet<string> traitSlotIds,
        ISet<string> traitIds,
        IReadOnlyDictionary<string, TraitDefinition> traitsById,
        string path,
        string owner,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var (slotId, traitId) in traitsBySlot)
        {
            if (string.IsNullOrWhiteSpace(slotId))
            {
                AddError(
                    "invalid-trait-assignment",
                    path,
                    $"{owner} contains a blank trait slot id.",
                    issues);
                continue;
            }

            if (string.IsNullOrWhiteSpace(traitId))
            {
                AddError(
                    "invalid-trait-assignment",
                    $"{path}.{slotId}",
                    $"{owner} slot '{slotId}' cannot assign a blank trait id.",
                    issues);
                continue;
            }

            if (traitSlotIds.Count > 0)
            {
                RequireKnown(
                    traitSlotIds,
                    slotId,
                    "missing-trait-slot",
                    $"{path}.{slotId}",
                    $"{owner} uses missing trait slot '{slotId}'.",
                    issues);
            }

            RequireKnown(
                traitIds,
                traitId,
                "missing-trait",
                $"{path}.{slotId}",
                $"{owner} slot '{slotId}' references missing trait '{traitId}'.",
                issues);

            if (traitsById.TryGetValue(traitId, out var trait) &&
                !string.Equals(trait.SlotId, slotId, StringComparison.OrdinalIgnoreCase))
            {
                AddError(
                    "trait-slot-mismatch",
                    $"{path}.{slotId}",
                    $"{owner} assigns trait '{traitId}' to slot '{slotId}', but the trait belongs to slot '{trait.SlotId}'.",
                    issues);
            }
        }
    }

    private static void ValidateCombatantStats(
        StatSchema statSchema,
        CombatantArchetypeDefinition combatant,
        ICollection<ContentPackValidationIssue> issues)
    {
        RequireStat(statSchema.Health, combatant, $"ruleset.combatants.{combatant.Id}.stats.{statSchema.Health}", issues);
        RequireStat(statSchema.Action, combatant, $"ruleset.combatants.{combatant.Id}.stats.{statSchema.Action}", issues);

        foreach (var (categoryId, statId) in statSchema.OffenseByCategory)
        {
            RequireStat(statId, combatant, $"ruleset.combatants.{combatant.Id}.stats.{statId}", issues, categoryId);
        }

        foreach (var (categoryId, statId) in statSchema.DefenseByCategory)
        {
            RequireStat(statId, combatant, $"ruleset.combatants.{combatant.Id}.stats.{statId}", issues, categoryId);
        }
    }

    private static void ValidatePresets(
        CombatantArchetypeDefinition combatant,
        ISet<string> traitSlotIds,
        ISet<string> traitIds,
        IReadOnlyDictionary<string, TraitDefinition> traitsById,
        ISet<string> techniqueIds,
        ISet<string> statProfileIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        for (var presetIndex = 0; presetIndex < combatant.Presets.Count; presetIndex++)
        {
            var preset = combatant.Presets[presetIndex];
            ValidateTechniqueList(
                preset.TechniqueIds,
                techniqueIds,
                $"ruleset.combatants.{combatant.Id}.presets[{presetIndex}].techniqueIds",
                $"Combatant '{combatant.Id}' preset '{preset.Id}'",
                issues);

            if (!string.IsNullOrWhiteSpace(preset.StatProfileId))
            {
                RequireKnown(
                    statProfileIds,
                    preset.StatProfileId,
                    "missing-stat-profile",
                    $"ruleset.combatants.{combatant.Id}.presets[{presetIndex}].statProfileId",
                    $"Combatant '{combatant.Id}' preset '{preset.Id}' references missing stat profile '{preset.StatProfileId}'.",
                    issues);
            }

            foreach (var statId in preset.IndividualValues.Keys)
            {
                if (!combatant.BaseStats.ContainsKey(statId) && !combatant.Stats.ContainsKey(statId))
                {
                    AddError(
                        "missing-stat",
                        $"ruleset.combatants.{combatant.Id}.presets[{presetIndex}].individualValues.{statId}",
                        $"Combatant '{combatant.Id}' preset '{preset.Id}' references missing stat '{statId}'.",
                        issues);
                }
            }

            foreach (var statId in preset.EffortValues.Keys)
            {
                if (!combatant.BaseStats.ContainsKey(statId) && !combatant.Stats.ContainsKey(statId))
                {
                    AddError(
                        "missing-stat",
                        $"ruleset.combatants.{combatant.Id}.presets[{presetIndex}].effortValues.{statId}",
                        $"Combatant '{combatant.Id}' preset '{preset.Id}' references missing stat '{statId}'.",
                        issues);
                }
            }

            ValidateTraitsBySlot(
                preset.TraitsBySlot,
                traitSlotIds,
                traitIds,
                traitsById,
                $"ruleset.combatants.{combatant.Id}.presets[{presetIndex}].traitsBySlot",
                $"Combatant '{combatant.Id}' preset '{preset.Id}'",
                issues);
        }
    }

    private static void ValidatePresentation(
        PresentationDefinition presentation,
        ISet<string> assetIds,
        ISet<string> tokenIds,
        ISet<string> traitIds,
        ISet<string> affinityIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        var animationIds = presentation.Animations.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var audioCategoryIds = presentation.AudioCategories.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var assetRootIds = presentation.AssetRoots.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var asset in presentation.Assets)
        {
            if (!string.IsNullOrWhiteSpace(asset.AudioCategoryId))
            {
                RequireKnown(
                    audioCategoryIds,
                    asset.AudioCategoryId,
                    "missing-audio-category",
                    $"presentation.assets.{asset.Id}.audioCategoryId",
                    $"Asset '{asset.Id}' references missing audio category '{asset.AudioCategoryId}'.",
                    issues);
            }

            if (!string.IsNullOrWhiteSpace(asset.AssetRootId))
            {
                RequireKnown(
                    assetRootIds,
                    asset.AssetRootId,
                    "missing-asset-root",
                    $"presentation.assets.{asset.Id}.assetRootId",
                    $"Asset '{asset.Id}' references missing asset root '{asset.AssetRootId}'.",
                    issues);
            }
        }

        foreach (var animation in presentation.Animations)
        {
            var index = 0;
            foreach (var assetId in animation.Root.ReferencedAssetIds())
            {
                RequireKnown(
                    assetIds,
                    assetId,
                    "missing-asset",
                    $"presentation.animations.{animation.Id}.assetRefs[{index}]",
                    $"Animation '{animation.Id}' references missing asset '{assetId}'.",
                    issues);
                index++;
            }

            index = 0;
            foreach (var tokenId in animation.Root.ReferencedTokenIds())
            {
                RequireKnown(
                    tokenIds,
                    tokenId,
                    "missing-token",
                    $"presentation.animations.{animation.Id}.tokenRefs[{index}]",
                    $"Animation '{animation.Id}' references missing token '{tokenId}'.",
                    issues);
                index++;
            }
        }

        foreach (var attachment in presentation.VisualAttachments)
        {
            foreach (var assetId in attachment.ReferencedAssetIds())
            {
                RequireKnown(
                    assetIds,
                    assetId,
                    "missing-asset",
                    $"presentation.visualAttachments.{attachment.Id}.assetRef",
                    $"Visual attachment '{attachment.Id}' references missing asset '{assetId}'.",
                    issues);
            }

            foreach (var animationId in attachment.ReferencedAnimationIds())
            {
                RequireKnown(
                    animationIds,
                    animationId,
                    "missing-animation",
                    $"presentation.visualAttachments.{attachment.Id}.animationRef",
                    $"Visual attachment '{attachment.Id}' references missing animation '{animationId}'.",
                    issues);
            }

            RequireKnown(
                tokenIds,
                attachment.TokenId,
                "missing-token",
                $"presentation.visualAttachments.{attachment.Id}.tokenRef",
                $"Visual attachment '{attachment.Id}' references missing token '{attachment.TokenId}'.",
                issues);
        }

        foreach (var style in presentation.AffinityStyles)
        {
            RequireKnown(
                affinityIds,
                style.AffinityId,
                "missing-affinity",
                $"presentation.affinityStyles.{style.AffinityId}.affinityId",
                $"Affinity style references missing affinity '{style.AffinityId}'.",
                issues);

            ValidateColor(
                style.AccentColor,
                $"presentation.affinityStyles.{style.AffinityId}.accentColor",
                issues);

            if (!string.IsNullOrWhiteSpace(style.ForegroundColor))
            {
                ValidateColor(
                    style.ForegroundColor,
                    $"presentation.affinityStyles.{style.AffinityId}.foregroundColor",
                    issues);
            }
        }

        if (!string.IsNullOrWhiteSpace(presentation.MainMenuThemeAssetId))
        {
            RequireKnown(
                assetIds,
                presentation.MainMenuThemeAssetId,
                "missing-asset",
                "presentation.mainMenuThemeAssetId",
                $"Main menu theme references missing asset '{presentation.MainMenuThemeAssetId}'.",
                issues);
        }

        if (!string.IsNullOrWhiteSpace(presentation.BattleThemeAssetId))
        {
            RequireKnown(
                assetIds,
                presentation.BattleThemeAssetId,
                "missing-asset",
                "presentation.battleThemeAssetId",
                $"Battle theme references missing asset '{presentation.BattleThemeAssetId}'.",
                issues);
        }

        if (!string.IsNullOrWhiteSpace(presentation.BattleBackgroundAssetId))
        {
            RequireKnown(
                assetIds,
                presentation.BattleBackgroundAssetId,
                "missing-asset",
                "presentation.battleBackgroundAssetId",
                $"Battle background references missing asset '{presentation.BattleBackgroundAssetId}'.",
                issues);
        }

        ValidateBattleText(presentation.BattleText, tokenIds, traitIds, issues);
    }

    private static void ValidateBattleText(
        BattleTextDefinition? battleText,
        ISet<string> tokenIds,
        ISet<string> traitIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (battleText is null)
        {
            return;
        }

        foreach (var (tokenId, text) in battleText.Tokens)
        {
            RequireKnown(
                tokenIds,
                tokenId,
                "missing-token",
                $"presentation.battleText.tokens.{tokenId}",
                $"Battle text references missing token '{tokenId}'.",
                issues);
            ValidateLocalizedBattleText(text.Applied, $"presentation.battleText.tokens.{tokenId}.applied", issues);
            ValidateLocalizedBattleText(text.Cleared, $"presentation.battleText.tokens.{tokenId}.cleared", issues);
            ValidateLocalizedBattleText(text.Blocked, $"presentation.battleText.tokens.{tokenId}.blocked", issues);
        }

        foreach (var (traitId, text) in battleText.Traits)
        {
            RequireKnown(
                traitIds,
                traitId,
                "missing-trait",
                $"presentation.battleText.traits.{traitId}",
                $"Battle text references missing trait '{traitId}'.",
                issues);
            ValidateLocalizedBattleText(text.Activated, $"presentation.battleText.traits.{traitId}.activated", issues);
        }

        foreach (var (detailId, localizedText) in battleText.Failures)
        {
            ValidateLocalizedBattleText(localizedText, $"presentation.battleText.failures.{detailId}", issues);
        }
    }

    private static void ValidateLocalizedBattleText(
        IReadOnlyDictionary<string, string> localizedText,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var (locale, text) in localizedText)
        {
            foreach (var placeholder in ExtractPlaceholders(text))
            {
                if (!KnownBattleTextPlaceholders.Contains(placeholder))
                {
                    AddError(
                        "unknown-placeholder",
                        $"{path}.{locale}",
                        $"Battle text placeholder '{placeholder}' is not supported.",
                        issues);
                }
            }
        }
    }

    private static IEnumerable<string> ExtractPlaceholders(string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            var open = text.IndexOf('{', index);
            if (open < 0)
            {
                yield break;
            }

            var close = text.IndexOf('}', open + 1);
            if (close < 0)
            {
                yield break;
            }

            yield return text.Substring(open + 1, close - open - 1);
            index = close + 1;
        }
    }

    private static void ValidateColor(
        string color,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (IsHexColor(color))
        {
            return;
        }

        AddError(
            "invalid-color",
            path,
            $"Color '{color}' must be a hex value in #RRGGBB or #AARRGGBB format.",
            issues);
    }

    private static bool IsHexColor(string color)
    {
        if (color.Length is not 7 and not 9 || color[0] != '#')
        {
            return false;
        }

        return color.Skip(1).All(Uri.IsHexDigit);
    }

    private static void ValidateTechniqueList(
        IReadOnlyList<string> references,
        ISet<string> techniqueIds,
        string path,
        string owner,
        ICollection<ContentPackValidationIssue> issues)
    {
        for (var index = 0; index < references.Count; index++)
        {
            var techniqueId = references[index];
            RequireKnown(
                techniqueIds,
                techniqueId,
                "missing-technique",
                $"{path}[{index}]",
                $"{owner} references missing technique '{techniqueId}'.",
                issues);
        }
    }

    private static void ValidateEffects(
        IReadOnlyList<EffectAtom> effects,
        string path,
        EffectValidationContext effectContext,
        ICollection<ContentPackValidationIssue> issues)
    {
        for (var index = 0; index < effects.Count; index++)
        {
            ValidateEffect(effects[index], $"{path}[{index}]", effectContext, issues);
        }
    }

    private static void ValidateEffect(
        EffectAtom effect,
        string path,
        EffectValidationContext effectContext,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (!BattleEngine.IsSupportedAtomKind(effect.Kind))
        {
            AddError(
                "unsupported-atom-kind",
                $"{path}.kind",
                $"Effect uses unsupported atom kind '{effect.Kind}'.",
                issues);
        }

        if (!string.IsNullOrWhiteSpace(effect.TokenId))
        {
            RequireKnown(
                effectContext.FormulaContext.TokenIds,
                effect.TokenId,
                "missing-token",
                $"{path}.tokenId",
                $"Effect references missing token '{effect.TokenId}'.",
                issues);
        }

        if (!string.IsNullOrWhiteSpace(effect.ContinuationTechniqueId))
        {
            RequireKnown(
                effectContext.TechniqueIds,
                effect.ContinuationTechniqueId,
                "missing-technique",
                $"{path}.continuationTechniqueId",
                $"Effect references missing continuation technique '{effect.ContinuationTechniqueId}'.",
                issues);
        }

        if (effectContext.TraitSlotIds.Count > 0 && !string.IsNullOrWhiteSpace(effect.TraitSlotId))
        {
            RequireKnown(
                effectContext.TraitSlotIds,
                effect.TraitSlotId.Trim(),
                "missing-trait-slot",
                $"{path}.traitSlotId",
                $"Effect references missing trait slot '{effect.TraitSlotId}'.",
                issues);
        }

        if (effect.Kind == AtomKind.BlockTokenApplication)
        {
            if (string.IsNullOrWhiteSpace(effect.TokenTag))
            {
                AddError(
                    "missing-token-tag",
                    $"{path}.tokenTag",
                    "Token application blockers require 'tokenTag'.",
                    issues);
            }

            if (effect.ChancePercent is not null)
            {
                AddError(
                    "unsupported-blocker-chance",
                    $"{path}.chancePercent",
                    "Token application blockers do not support 'chancePercent'.",
                    issues);
            }
        }

        if (ValidateScriptAtomStructure(effect, path, issues) &&
            effect.Kind == AtomKind.InvokeScript &&
            !effectContext.ScriptIds.Contains(effect.ScriptId!.Trim()))
        {
            AddError(
                "missing-script",
                $"{path}.scriptId",
                $"Effect references missing script '{effect.ScriptId}'.",
                issues);
        }

        ValidatePropertyAtom(effect, path, issues);
        ValidateInterceptionAndSourceTagAtom(effect, path, issues);
        ValidateCombatMutationAtomStructure(effect, path, issues);
        ValidateCombatMutationAtomReferences(effect, path, effectContext, issues);
        ValidateFormula(effect.Amount, $"{path}.amount", effectContext.FormulaContext, issues);
        ValidateFormula(effect.ChancePercent, $"{path}.chancePercent", effectContext.FormulaContext, issues);
        ValidateGuard(effect.Guard, $"{path}.guard", effectContext, issues);
    }

    /// <summary>
    /// Validates <c>invokeScript</c> fields. Returns <see langword="true"/> when the atom's script fields are
    /// structurally valid (including non-script atoms that carry no script fields).
    /// </summary>
    private static bool ValidateScriptAtomStructure(
        EffectAtom effect,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (effect.Kind != AtomKind.InvokeScript)
        {
            if (effect.ScriptId is null && effect.ScriptHook is null && effect.ScriptStage == EffectExecutionStage.Standard)
            {
                return true;
            }

            AddError(
                "invalid-script-hook",
                $"{path}.kind",
                $"Effect kind '{effect.Kind}' cannot declare script fields; only '{nameof(AtomKind.InvokeScript)}' atoms invoke scripts.",
                issues);
            return false;
        }

        var valid = true;
        if (string.IsNullOrWhiteSpace(effect.ScriptId))
        {
            AddError("invalid-script-hook", $"{path}.scriptId", "Script hooks require a non-blank 'scriptId'.", issues);
            valid = false;
        }

        if (string.IsNullOrWhiteSpace(effect.ScriptHook))
        {
            AddError("invalid-script-hook", $"{path}.hook", "Script hooks require a non-blank 'hook'.", issues);
            valid = false;
        }

        if (!Enum.IsDefined(effect.ScriptStage))
        {
            AddError("invalid-script-hook", $"{path}.stage", $"Script hook stage '{effect.ScriptStage}' is not supported.", issues);
            valid = false;
        }

        return valid;
    }

    private static void ValidatePropertyBag(
        IReadOnlyDictionary<string, PropertyValue> properties,
        string path,
        string owner,
        ICollection<ContentPackValidationIssue> issues)
    {
        foreach (var key in properties.Keys)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                AddError(
                    "invalid-property-key",
                    path,
                    $"{owner} contains a blank property key.",
                    issues);
            }
        }
    }

    private static void ValidatePropertyAtom(
        EffectAtom effect,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (effect.Kind == AtomKind.SetProperty)
        {
            if (string.IsNullOrWhiteSpace(effect.PropertyKey))
            {
                AddError(
                    "invalid-property-key",
                    $"{path}.key",
                    "SetProperty effect requires a non-empty 'key'.",
                    issues);
            }

            if (effect.Amount is null && !effect.PropertyValue.HasValue)
            {
                AddError(
                    "invalid-property-value",
                    $"{path}.value",
                    "SetProperty effect requires a formula ('amount'/'valueFormula') or literal 'value'.",
                    issues);
            }
            else if (effect.Amount is not null && effect.PropertyValue.HasValue)
            {
                AddError(
                    "invalid-property-value",
                    $"{path}.value",
                    "SetProperty effect cannot specify both a formula and a literal property value.",
                    issues);
            }

            return;
        }

        if (effect.Kind == AtomKind.ClearProperty)
        {
            if (string.IsNullOrWhiteSpace(effect.PropertyKey))
            {
                AddError(
                    "invalid-property-key",
                    $"{path}.key",
                    "ClearProperty effect requires a non-empty 'key'.",
                    issues);
            }

            if (effect.Amount is not null || effect.PropertyValue.HasValue)
            {
                AddError(
                    "invalid-property-atom",
                    $"{path}.value",
                    "ClearProperty effect does not support a value or formula.",
                    issues);
            }

            return;
        }

        if (effect.PropertyKey is not null || effect.PropertyValue.HasValue)
        {
            AddError(
                "invalid-property-atom",
                $"{path}.key",
                $"Effect kind '{effect.Kind}' does not support property fields.",
                issues);
        }
    }

    private static void ValidateInterceptionAndSourceTagAtom(
        EffectAtom effect,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (effect.Kind == AtomKind.CancelProposal)
        {
            if (effect.Phase is not (EffectPhase.BeforeDirectDamage or EffectPhase.BeforeStatStageChange or EffectPhase.BeforeTokenApply))
            {
                AddError(
                    "invalid-proposal-atom-phase",
                    $"{path}.phase",
                    $"CancelProposal effect requires a Before* interception phase, not '{effect.Phase}'.",
                    issues);
            }

            if (effect.Amount is not null)
            {
                AddError(
                    "invalid-proposal-atom",
                    $"{path}.amount",
                    "CancelProposal effect does not support 'amount'.",
                    issues);
            }

            if (effect.TokenId is not null)
            {
                AddError(
                    "invalid-proposal-atom",
                    $"{path}.tokenId",
                    "CancelProposal effect does not support 'tokenId'.",
                    issues);
            }
        }
        else if (effect.Kind == AtomKind.ModifyStatStageDelta)
        {
            if (effect.Phase != EffectPhase.BeforeStatStageChange)
            {
                AddError(
                    "invalid-proposal-atom-phase",
                    $"{path}.phase",
                    $"ModifyStatStageDelta effect requires phase 'BeforeStatStageChange', not '{effect.Phase}'.",
                    issues);
            }

            if (effect.Amount is null)
            {
                AddError(
                    "invalid-proposal-atom",
                    $"{path}.amount",
                    "ModifyStatStageDelta effect requires an 'amount' formula.",
                    issues);
            }

            if (effect.TokenId is not null)
            {
                AddError(
                    "invalid-proposal-atom",
                    $"{path}.tokenId",
                    "ModifyStatStageDelta effect does not support 'tokenId'.",
                    issues);
            }
        }

        if (effect.SourceTags.Count > 0)
        {
            if (effect.Kind is not (AtomKind.DealDamage or AtomKind.DamageAndFailAction))
            {
                AddError(
                    "invalid-source-tags",
                    $"{path}.sourceTags",
                    $"Effect kind '{effect.Kind}' does not support 'sourceTags'.",
                    issues);
            }
            else
            {
                for (var index = 0; index < effect.SourceTags.Count; index++)
                {
                    if (string.IsNullOrWhiteSpace(effect.SourceTags[index]))
                    {
                        AddError(
                            "invalid-source-tag",
                            $"{path}.sourceTags[{index}]",
                            "Damage 'sourceTags' cannot contain a blank tag.",
                            issues);
                    }
                }
            }
        }
    }

    private static void ValidateCombatMutationAtomStructure(
        EffectAtom effect,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        switch (effect.Kind)
        {
            case AtomKind.SetTraitSlot:
                ValidateCombatantOrTeamAtomSelector(effect.Target, $"{path}.target", effect.Kind, issues);
                if (string.IsNullOrWhiteSpace(effect.TraitSlotId))
                {
                    AddError("invalid-trait-slot-id", $"{path}.traitSlotId", "SetTraitSlot effect requires a non-empty 'traitSlotId'.", issues);
                }

                var hasTraitId = !string.IsNullOrWhiteSpace(effect.TraitId);
                var hasSource = effect.SourceActor.HasValue;
                if (hasTraitId == hasSource)
                {
                    AddError("invalid-trait-atom", path, "SetTraitSlot effect requires either 'traitId' or 'sourceActor' (and not both).", issues);
                }

                if (effect.SourceActor is { } setTraitSource)
                {
                    ValidateSingleCombatantAtomSelector(setTraitSource, $"{path}.sourceActor", effect.Kind, issues);
                }

                break;

            case AtomKind.SwapTraitSlot:
                ValidateSingleCombatantAtomSelector(effect.Target, $"{path}.target", effect.Kind, issues);
                if (effect.SourceActor is { } swapSource)
                {
                    ValidateSingleCombatantAtomSelector(swapSource, $"{path}.sourceActor", effect.Kind, issues);
                }

                if (string.IsNullOrWhiteSpace(effect.TraitSlotId))
                {
                    AddError("invalid-trait-slot-id", $"{path}.traitSlotId", "SwapTraitSlot effect requires a non-empty 'traitSlotId'.", issues);
                }

                break;

            case AtomKind.SuppressTraits:
                if (effect.Target != ActorSelector.Field && !FormulaExpression.IsCombatantSelector(effect.Target))
                {
                    AddError(
                        "invalid-atom-selector",
                        $"{path}.target",
                        $"SuppressTraits effect requires a single combatant selector or 'Field', not '{effect.Target}'.",
                        issues);
                }

                if (effect.TraitSlotId is not null && string.IsNullOrWhiteSpace(effect.TraitSlotId))
                {
                    AddError("invalid-trait-slot-id", $"{path}.traitSlotId", "SuppressTraits effect cannot specify a blank 'traitSlotId'.", issues);
                }

                if (effect.TraitTag is not null && string.IsNullOrWhiteSpace(effect.TraitTag))
                {
                    AddError("invalid-trait-tag", $"{path}.traitTag", "SuppressTraits effect cannot specify a blank 'traitTag'.", issues);
                }

                break;

            case AtomKind.SetAffinities:
                ValidateCombatantOrTeamAtomSelector(effect.Target, $"{path}.target", effect.Kind, issues);
                var hasAffinities = effect.AffinityIds.Count > 0;
                var hasAffSource = effect.SourceActor.HasValue;
                if (hasAffinities == hasAffSource)
                {
                    AddError("invalid-affinity-atom", path, "SetAffinities effect requires either non-empty 'affinityIds' or 'sourceActor' (and not both).", issues);
                }

                for (var index = 0; index < effect.AffinityIds.Count; index++)
                {
                    if (string.IsNullOrWhiteSpace(effect.AffinityIds[index]))
                    {
                        AddError("invalid-affinity-id", $"{path}.affinityIds[{index}]", "SetAffinities effect cannot contain a blank affinity id.", issues);
                    }
                }

                if (effect.SourceActor is { } affSource)
                {
                    ValidateSingleCombatantAtomSelector(affSource, $"{path}.sourceActor", effect.Kind, issues);
                }

                break;

            case AtomKind.AddAffinity:
            case AtomKind.ClearAffinity:
                ValidateCombatantOrTeamAtomSelector(effect.Target, $"{path}.target", effect.Kind, issues);
                if (string.IsNullOrWhiteSpace(effect.AffinityId))
                {
                    AddError("invalid-affinity-id", $"{path}.affinityId", $"{effect.Kind} effect requires a non-empty 'affinityId'.", issues);
                }

                break;

            case AtomKind.ModifyResource:
                ValidateCombatantOrTeamAtomSelector(effect.Target, $"{path}.target", effect.Kind, issues);
                if (effect.Amount is null)
                {
                    AddError("invalid-resource-atom", $"{path}.amount", "ModifyResource effect requires an 'amount' formula.", issues);
                }

                if (!Enum.IsDefined(effect.ResourceScope))
                {
                    AddError("invalid-resource-atom", $"{path}.techniqueScope", $"ModifyResource uses undefined techniqueScope '{effect.ResourceScope}'.", issues);
                }
                else if (effect.ResourceScope == ResourceTechniqueScope.Specific && string.IsNullOrWhiteSpace(effect.TechniqueId))
                {
                    AddError("invalid-technique-id", $"{path}.techniqueId", "ModifyResource with techniqueScope 'Specific' requires a non-empty 'techniqueId'.", issues);
                }
                else if (effect.ResourceScope != ResourceTechniqueScope.Specific && effect.TechniqueId is not null)
                {
                    AddError("invalid-resource-atom", $"{path}.techniqueId", $"ModifyResource cannot specify 'techniqueId' when techniqueScope is '{effect.ResourceScope}'.", issues);
                }

                break;

            case AtomKind.ModifyResourceCost:
                if (effect.Phase != EffectPhase.BeforeAction)
                {
                    AddError("invalid-atom-phase", $"{path}.phase", $"ModifyResourceCost effect requires phase 'BeforeAction', not '{effect.Phase}'.", issues);
                }

                if (effect.Amount is null)
                {
                    AddError("invalid-resource-atom", $"{path}.amount", "ModifyResourceCost effect requires an 'amount' formula.", issues);
                }

                break;

            case AtomKind.TransferStatStages:
            case AtomKind.CopyStatStages:
            case AtomKind.StealPositiveStatStages:
                ValidateSingleCombatantAtomSelector(effect.Target, $"{path}.target", effect.Kind, issues);
                if (effect.SourceActor is { } stageSource)
                {
                    ValidateSingleCombatantAtomSelector(stageSource, $"{path}.sourceActor", effect.Kind, issues);
                }

                break;

            case AtomKind.ModifyChance:
                if (effect.Phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.ModifyDamage or EffectPhase.AfterHit or EffectPhase.AfterAction))
                {
                    AddError("invalid-atom-phase", $"{path}.phase", $"ModifyChance effect requires an action phase, not '{effect.Phase}'.", issues);
                }

                if (effect.Amount is null)
                {
                    AddError("invalid-chance-atom", $"{path}.amount", "ModifyChance effect requires an 'amount' formula.", issues);
                }

                break;

            case AtomKind.ModifyBasePower:
                if (effect.Phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
                {
                    AddError(
                        "invalid-atom-phase",
                        $"{path}.phase",
                        $"ModifyBasePower effect requires phase BeforeAction, BeforeAccuracy, DetermineHitCount, or AfterHit, not '{effect.Phase}'.",
                        issues);
                }

                if (effect.Amount is null)
                {
                    AddError("invalid-base-power-atom", $"{path}.amount", "ModifyBasePower effect requires an 'amount' formula.", issues);
                }

                break;

            case AtomKind.OverrideTechniqueAffinity:
                if (effect.Phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
                {
                    AddError(
                        "invalid-atom-phase",
                        $"{path}.phase",
                        $"OverrideTechniqueAffinity effect requires phase BeforeAction, BeforeAccuracy, DetermineHitCount, or AfterHit, not '{effect.Phase}'.",
                        issues);
                }

                var hasOverrideAffinity = !string.IsNullOrWhiteSpace(effect.AffinityId);
                var hasOverrideSource = effect.SourceActor.HasValue;
                if (hasOverrideAffinity == hasOverrideSource)
                {
                    AddError("invalid-affinity-atom", path, "OverrideTechniqueAffinity effect requires either 'affinityId' or 'sourceActor' (and not both).", issues);
                }

                if (effect.SourceActor is { } overrideAffSource)
                {
                    ValidateSingleCombatantAtomSelector(overrideAffSource, $"{path}.sourceActor", effect.Kind, issues);
                }

                break;

            case AtomKind.OverrideOffenseStat:
            case AtomKind.OverrideDefenseStat:
                if (effect.Phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.AfterHit))
                {
                    AddError(
                        "invalid-atom-phase",
                        $"{path}.phase",
                        $"{effect.Kind} effect requires phase BeforeAction, BeforeAccuracy, DetermineHitCount, or AfterHit, not '{effect.Phase}'.",
                        issues);
                }

                if (string.IsNullOrWhiteSpace(effect.StatId))
                {
                    AddError("invalid-stat-id", $"{path}.statId", $"{effect.Kind} effect requires a non-empty 'statId'.", issues);
                }

                if (effect.SourceActor is { } overrideStatSource)
                {
                    ValidateSingleCombatantAtomSelector(overrideStatSource, $"{path}.sourceActor", effect.Kind, issues);
                }

                break;

            case AtomKind.BypassTokenTag:
                if (effect.Phase is not (EffectPhase.BeforeAction or EffectPhase.BeforeAccuracy or EffectPhase.DetermineHitCount or EffectPhase.ModifyDamage))
                {
                    AddError(
                        "invalid-atom-phase",
                        $"{path}.phase",
                        $"BypassTokenTag effect requires phase BeforeAction, BeforeAccuracy, DetermineHitCount, or ModifyDamage, not '{effect.Phase}'.",
                        issues);
                }

                if (string.IsNullOrWhiteSpace(effect.TokenTag))
                {
                    AddError("invalid-token-tag", $"{path}.tokenTag", "BypassTokenTag effect requires a non-empty 'tokenTag'.", issues);
                }

                break;

            case AtomKind.ReverseActionOrder:
                if (effect.Phase != EffectPhase.PlanPriority)
                {
                    AddError("invalid-atom-phase", $"{path}.phase", $"ReverseActionOrder effect requires phase 'PlanPriority', not '{effect.Phase}'.", issues);
                }

                break;

            case AtomKind.PreserveHealthFloor:
            case AtomKind.ActivateTrait:
            case AtomKind.SetTechniqueLock:
            case AtomKind.ForceSwitch:
            case AtomKind.BlockTokenApplication:
                if (FormulaExpression.IsMultiCombatantSelector(effect.Target))
                {
                    AddError(
                        "invalid-atom-selector",
                        $"{path}.target",
                        $"Effect kind '{effect.Kind}' does not support multi-combatant selector '{effect.Target}'.",
                        issues);
                }

                break;
        }
    }

    private static void ValidateCombatMutationAtomReferences(
        EffectAtom effect,
        string path,
        EffectValidationContext effectContext,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (effect.Kind == AtomKind.SetTraitSlot && !string.IsNullOrWhiteSpace(effect.TraitId))
        {
            var trimmedTraitId = effect.TraitId.Trim();
            RequireKnown(
                effectContext.TraitIds,
                trimmedTraitId,
                "missing-trait",
                $"{path}.traitId",
                $"Effect references missing trait '{effect.TraitId}'.",
                issues);

            if (!string.IsNullOrWhiteSpace(effect.TraitSlotId) &&
                effectContext.TraitsById.TryGetValue(trimmedTraitId, out var trait) &&
                !string.Equals(trait.SlotId, effect.TraitSlotId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                AddError(
                    "trait-slot-mismatch",
                    $"{path}.traitId",
                    $"Effect assigns trait '{trimmedTraitId}' to slot '{effect.TraitSlotId}', but the trait belongs to slot '{trait.SlotId}'.",
                    issues);
            }
        }

        if (effect.Kind == AtomKind.SetAffinities)
        {
            for (var index = 0; index < effect.AffinityIds.Count; index++)
            {
                var affinityId = effect.AffinityIds[index];
                if (!string.IsNullOrWhiteSpace(affinityId))
                {
                    RequireKnown(
                        effectContext.FormulaContext.AffinityIds,
                        affinityId.Trim(),
                        "missing-affinity",
                        $"{path}.affinityIds[{index}]",
                        $"Effect references missing affinity '{affinityId}'.",
                        issues);
                }
            }
        }

        if (effect.Kind is AtomKind.AddAffinity or AtomKind.ClearAffinity or AtomKind.OverrideTechniqueAffinity &&
            !string.IsNullOrWhiteSpace(effect.AffinityId))
        {
            RequireKnown(
                effectContext.FormulaContext.AffinityIds,
                effect.AffinityId.Trim(),
                "missing-affinity",
                $"{path}.affinityId",
                $"Effect references missing affinity '{effect.AffinityId}'.",
                issues);
        }

        if (effect.Kind == AtomKind.ModifyResource &&
            effect.ResourceScope == ResourceTechniqueScope.Specific &&
            !string.IsNullOrWhiteSpace(effect.TechniqueId))
        {
            RequireKnown(
                effectContext.TechniqueIds,
                effect.TechniqueId.Trim(),
                "missing-technique",
                $"{path}.techniqueId",
                $"Effect references missing technique '{effect.TechniqueId}'.",
                issues);
        }

        if (effect.Kind is AtomKind.OverrideOffenseStat or AtomKind.OverrideDefenseStat &&
            !string.IsNullOrWhiteSpace(effect.StatId))
        {
            RequireKnown(
                effectContext.FormulaContext.StatIds,
                effect.StatId.Trim(),
                "missing-stat",
                $"{path}.statId",
                $"Effect references unknown stat '{effect.StatId}'.",
                issues);
        }
    }

    private static void ValidateSingleCombatantAtomSelector(
        ActorSelector selector,
        string path,
        AtomKind kind,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (!FormulaExpression.IsCombatantSelector(selector))
        {
            AddError(
                "invalid-atom-selector",
                path,
                $"Effect kind '{kind}' requires a single combatant selector, not '{selector}'.",
                issues);
        }
    }

    private static void ValidateCombatantOrTeamAtomSelector(
        ActorSelector selector,
        string path,
        AtomKind kind,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (!FormulaExpression.IsCombatantSelector(selector) && !FormulaExpression.IsMultiCombatantSelector(selector))
        {
            AddError(
                "invalid-atom-selector",
                path,
                $"Effect kind '{kind}' requires a combatant or team selector, not '{selector}'.",
                issues);
        }
    }

    private static void ValidateFormulaStructure(
        FormulaExpression? formula,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (formula is null)
        {
            return;
        }

        ValidateFormulaNodeStructure(formula, path, issues);
        ValidateFormulaStructure(formula.Left, $"{path}.left", issues);
        ValidateFormulaStructure(formula.Right, $"{path}.right", issues);
        ValidateFormulaStructure(formula.Operand, $"{path}.value", issues);
        ValidateFormulaStructure(formula.MinBound, $"{path}.min", issues);
        ValidateFormulaStructure(formula.MaxBound, $"{path}.max", issues);
        ValidateFormulaStructure(formula.Fallback, $"{path}.fallback", issues);
    }

    private static void ValidateFormulaNodeStructure(
        FormulaExpression formula,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (!Enum.IsDefined(formula.Kind))
        {
            AddError(
                "invalid-formula-kind",
                $"{path}.kind",
                $"Formula uses unsupported kind '{formula.Kind}'.",
                issues);
            return;
        }

        switch (formula.Kind)
        {
            case FormulaKind.Property:
                if (FormulaExpression.IsMultiCombatantSelector(formula.Actor))
                {
                    AddError(
                        "invalid-formula-selector",
                        $"{path}.actor",
                        $"Formula kind '{formula.Kind}' does not support multi-combatant selector '{formula.Actor}'.",
                        issues);
                }

                if (string.IsNullOrWhiteSpace(formula.PropertyKey))
                {
                    AddError(
                        "invalid-property-key",
                        $"{path}.key",
                        $"Formula kind '{formula.Kind}' requires a non-empty 'key'.",
                        issues);
                }

                break;

            case FormulaKind.TechniqueProperty:
            case FormulaKind.TraitProperty:
                if (string.IsNullOrWhiteSpace(formula.PropertyKey))
                {
                    AddError(
                        "invalid-property-key",
                        $"{path}.key",
                        $"Formula kind '{formula.Kind}' requires a non-empty 'key'.",
                        issues);
                }

                break;

            case FormulaKind.MaxHealth:
            case FormulaKind.TokenStacks:
                if (FormulaExpression.IsMultiCombatantSelector(formula.Actor))
                {
                    AddError(
                        "invalid-formula-selector",
                        $"{path}.actor",
                        $"Formula kind '{formula.Kind}' does not support multi-combatant selector '{formula.Actor}'.",
                        issues);
                }

                break;

            case FormulaKind.Add:
            case FormulaKind.Subtract:
            case FormulaKind.Multiply:
            case FormulaKind.Min:
                if (formula.Left is null)
                {
                    AddError(
                        "invalid-formula-operand",
                        $"{path}.left",
                        $"Formula kind '{formula.Kind}' requires a 'left' operand.",
                        issues);
                }

                if (formula.Right is null)
                {
                    AddError(
                        "invalid-formula-operand",
                        $"{path}.right",
                        $"Formula kind '{formula.Kind}' requires a 'right' operand.",
                        issues);
                }

                break;

            case FormulaKind.Floor:
            case FormulaKind.Ceiling:
                if (formula.Operand is null)
                {
                    AddError(
                        "invalid-formula-operand",
                        $"{path}.value",
                        $"Formula kind '{formula.Kind}' requires a 'value' operand.",
                        issues);
                }

                break;

            case FormulaKind.Clamp:
                if (formula.Operand is null)
                {
                    AddError(
                        "invalid-formula-operand",
                        $"{path}.value",
                        "Formula kind 'Clamp' requires a 'value' operand.",
                        issues);
                }

                if (formula.MinBound is null)
                {
                    AddError(
                        "invalid-formula-operand",
                        $"{path}.min",
                        "Formula kind 'Clamp' requires a 'min' bound.",
                        issues);
                }

                if (formula.MaxBound is null)
                {
                    AddError(
                        "invalid-formula-operand",
                        $"{path}.max",
                        "Formula kind 'Clamp' requires a 'max' bound.",
                        issues);
                }

                if (formula.MinBound?.Kind == FormulaKind.Constant &&
                    formula.MaxBound?.Kind == FormulaKind.Constant &&
                    formula.MinBound.Value > formula.MaxBound.Value)
                {
                    AddError(
                        "invalid-formula-bounds",
                        path,
                        $"Clamp formula minimum bound ({formula.MinBound.Value}) cannot exceed maximum bound ({formula.MaxBound.Value}).",
                        issues);
                }

                break;

            case FormulaKind.CurrentHealth:
            case FormulaKind.MissingHealth:
            case FormulaKind.Level:
                ValidateCombatantFormulaSelector(formula, path, issues);
                break;

            case FormulaKind.Stat:
            case FormulaKind.StatStage:
                ValidateCombatantFormulaSelector(formula, path, issues);
                if (string.IsNullOrWhiteSpace(formula.StatId))
                {
                    AddError(
                        "invalid-stat-id",
                        $"{path}.statId",
                        $"Formula kind '{formula.Kind}' requires a non-empty 'statId'.",
                        issues);
                }

                break;

            case FormulaKind.StatStageSum:
                ValidateCombatantFormulaSelector(formula, path, issues);
                if (formula.PositiveOnly && formula.NegativeOnly)
                {
                    AddError(
                        "invalid-stat-stage-filter",
                        path,
                        "Formula kind 'StatStageSum' cannot set both 'positiveOnly' and 'negativeOnly' to true.",
                        issues);
                }

                break;

            case FormulaKind.AffinityMultiplier:
                ValidateCombatantFormulaSelector(formula, path, issues);
                if (string.IsNullOrWhiteSpace(formula.AffinityId))
                {
                    AddError(
                        "invalid-affinity-id",
                        $"{path}.affinityId",
                        "Formula kind 'AffinityMultiplier' requires a non-empty 'affinityId'.",
                        issues);
                }

                break;

            case FormulaKind.TokenRoundsActive:
                if (!Enum.IsDefined(formula.Actor))
                {
                    AddError(
                        "invalid-formula-selector",
                        $"{path}.actor",
                        $"Formula kind '{formula.Kind}' uses undefined actor selector '{formula.Actor}'.",
                        issues);
                }
                else if (FormulaExpression.IsMultiCombatantSelector(formula.Actor))
                {
                    AddError(
                        "invalid-formula-selector",
                        $"{path}.actor",
                        $"Formula kind '{formula.Kind}' does not support multi-combatant selector '{formula.Actor}'.",
                        issues);
                }

                if (string.IsNullOrWhiteSpace(formula.TokenId))
                {
                    AddError(
                        "invalid-token-id",
                        $"{path}.tokenId",
                        $"Formula kind '{formula.Kind}' requires a non-empty 'tokenId'.",
                        issues);
                }

                break;

            case FormulaKind.LastDamageReceived:
                ValidateCombatantFormulaSelector(formula, path, issues);
                if (formula.CategoryId is not null && string.IsNullOrWhiteSpace(formula.CategoryId))
                {
                    AddError(
                        "invalid-category-id",
                        $"{path}.categoryId",
                        "Formula kind 'LastDamageReceived' cannot specify a blank 'categoryId'.",
                        issues);
                }

                break;
        }
    }

    private static void ValidateCombatantFormulaSelector(
        FormulaExpression formula,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (!FormulaExpression.IsCombatantSelector(formula.Actor))
        {
            AddError(
                "invalid-formula-selector",
                $"{path}.actor",
                $"Formula kind '{formula.Kind}' requires a combatant actor selector, but '{formula.Actor}' is not a combatant selector.",
                issues);
        }
    }

    private static void ValidateCombatantGuardSelector(
        GuardExpression guard,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (!FormulaExpression.IsCombatantSelector(guard.Actor))
        {
            AddError(
                "invalid-guard-selector",
                $"{path}.actor",
                $"Guard kind '{guard.Kind}' requires a combatant actor selector, but '{guard.Actor}' is not a combatant selector.",
                issues);
        }
    }

    private static void ValidateGuardStructure(
        GuardExpression? guard,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (guard is null)
        {
            return;
        }

        ValidateGuardNodeStructure(guard, path, issues);
        if (guard.Kind == GuardKind.CompareFormula)
        {
            ValidateFormulaStructure(guard.Left, $"{path}.left", issues);
            ValidateFormulaStructure(guard.Right, $"{path}.right", issues);
        }

        for (var index = 0; index < guard.Children.Count; index++)
        {
            ValidateGuardStructure(guard.Children[index], $"{path}.children[{index}]", issues);
        }
    }

    private static void ValidateGuardNodeStructure(
        GuardExpression guard,
        string path,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (!Enum.IsDefined(guard.Kind))
        {
            AddError(
                "invalid-guard-kind",
                $"{path}.kind",
                $"Guard uses unsupported kind '{guard.Kind}'.",
                issues);
            return;
        }

        switch (guard.Kind)
        {
            case GuardKind.PropertyEquals:
                if (FormulaExpression.IsMultiCombatantSelector(guard.Actor))
                {
                    AddError(
                        "invalid-guard-selector",
                        $"{path}.actor",
                        $"Guard kind '{guard.Kind}' does not support multi-combatant selector '{guard.Actor}'.",
                        issues);
                }

                if (string.IsNullOrWhiteSpace(guard.PropertyKey))
                {
                    AddError(
                        "invalid-property-key",
                        $"{path}.key",
                        $"Guard kind '{guard.Kind}' requires a non-empty 'key'.",
                        issues);
                }

                if (!guard.PropertyValue.HasValue)
                {
                    AddError(
                        "invalid-property-value",
                        $"{path}.value",
                        $"Guard kind '{guard.Kind}' requires a 'value'.",
                        issues);
                }

                break;

            case GuardKind.TechniquePropertyEquals:
            case GuardKind.TraitPropertyEquals:
                if (string.IsNullOrWhiteSpace(guard.PropertyKey))
                {
                    AddError(
                        "invalid-property-key",
                        $"{path}.key",
                        $"Guard kind '{guard.Kind}' requires a non-empty 'key'.",
                        issues);
                }

                if (!guard.PropertyValue.HasValue)
                {
                    AddError(
                        "invalid-property-value",
                        $"{path}.value",
                        $"Guard kind '{guard.Kind}' requires a 'value'.",
                        issues);
                }

                break;

            case GuardKind.ActorHealthAtOrBelowFraction:
            case GuardKind.ActorHealthAtOrAboveFraction:
            case GuardKind.ActorReceivedTokenThisAction:
            case GuardKind.ActorHadStatStageLoweredThisAction:
            case GuardKind.TechniqueLockMismatch:
                if (FormulaExpression.IsMultiCombatantSelector(guard.Actor))
                {
                    AddError(
                        "invalid-guard-selector",
                        $"{path}.actor",
                        $"Guard kind '{guard.Kind}' does not support multi-combatant selector '{guard.Actor}'.",
                        issues);
                }

                break;

            case GuardKind.CompareFormula:
                if (!Enum.IsDefined(guard.ComparisonOperator))
                {
                    AddError(
                        "invalid-guard-operator",
                        $"{path}.operator",
                        $"Guard kind 'CompareFormula' uses undefined comparison operator '{guard.ComparisonOperator}'.",
                        issues);
                }

                if (guard.Left is null)
                {
                    AddError(
                        "invalid-guard-operand",
                        $"{path}.left",
                        "Guard kind 'CompareFormula' requires a 'left' formula operand.",
                        issues);
                }

                if (guard.Right is null)
                {
                    AddError(
                        "invalid-guard-operand",
                        $"{path}.right",
                        "Guard kind 'CompareFormula' requires a 'right' formula operand.",
                        issues);
                }

                break;

            case GuardKind.ActorHasAffinity:
                ValidateCombatantGuardSelector(guard, path, issues);
                if (string.IsNullOrWhiteSpace(guard.AffinityId))
                {
                    AddError(
                        "invalid-affinity-id",
                        $"{path}.affinityId",
                        "Guard kind 'ActorHasAffinity' requires a non-empty 'affinityId'.",
                        issues);
                }

                break;

            case GuardKind.ActorHasTraitInSlot:
                ValidateCombatantGuardSelector(guard, path, issues);
                if (string.IsNullOrWhiteSpace(guard.TraitSlotId))
                {
                    AddError(
                        "invalid-trait-slot-id",
                        $"{path}.slotId",
                        "Guard kind 'ActorHasTraitInSlot' requires a non-empty 'slotId'.",
                        issues);
                }

                if (guard.TraitId is not null && string.IsNullOrWhiteSpace(guard.TraitId))
                {
                    AddError(
                        "invalid-trait-id",
                        $"{path}.traitId",
                        "Guard kind 'ActorHasTraitInSlot' cannot specify a blank 'traitId'.",
                        issues);
                }

                break;

            case GuardKind.ActorTookDamageThisTurn:
                ValidateCombatantGuardSelector(guard, path, issues);
                if (guard.CategoryId is not null && string.IsNullOrWhiteSpace(guard.CategoryId))
                {
                    AddError(
                        "invalid-category-id",
                        $"{path}.categoryId",
                        "Guard kind 'ActorTookDamageThisTurn' cannot specify a blank 'categoryId'.",
                        issues);
                }

                break;

            case GuardKind.LastTechniqueIs:
                ValidateCombatantGuardSelector(guard, path, issues);
                if (string.IsNullOrWhiteSpace(guard.TechniqueId))
                {
                    AddError(
                        "invalid-technique-id",
                        $"{path}.techniqueId",
                        "Guard kind 'LastTechniqueIs' requires a non-empty 'techniqueId'.",
                        issues);
                }

                break;

            case GuardKind.DamageHasSourceTag:
                if (string.IsNullOrWhiteSpace(guard.Tag))
                {
                    AddError(
                        "invalid-source-tag",
                        $"{path}.tag",
                        "Guard kind 'DamageHasSourceTag' requires a non-empty 'tag'.",
                        issues);
                }

                break;

            case GuardKind.ProposedStatIs:
                if (string.IsNullOrWhiteSpace(guard.StatId))
                {
                    AddError(
                        "invalid-stat-id",
                        $"{path}.statId",
                        "Guard kind 'ProposedStatIs' requires a non-empty 'statId'.",
                        issues);
                }

                break;

            case GuardKind.EventTokenIs:
                if (string.IsNullOrWhiteSpace(guard.TokenId))
                {
                    AddError(
                        "invalid-token-id",
                        $"{path}.tokenId",
                        "Guard kind 'EventTokenIs' requires a non-empty 'tokenId'.",
                        issues);
                }

                break;

            case GuardKind.EventTokenHasTag:
                if (string.IsNullOrWhiteSpace(guard.Tag))
                {
                    AddError(
                        "invalid-token-tag",
                        $"{path}.tag",
                        "Guard kind 'EventTokenHasTag' requires a non-empty 'tag'.",
                        issues);
                }

                break;
        }
    }

    private static void ValidateFormula(
        FormulaExpression? formula,
        string path,
        FormulaValidationContext context,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (formula is null)
        {
            return;
        }

        ValidateFormulaNodeStructure(formula, path, issues);

        if ((formula.Kind is FormulaKind.TokenStacks or FormulaKind.TokenRoundsActive or FormulaKind.Property) &&
            !string.IsNullOrWhiteSpace(formula.TokenId))
        {
            RequireKnown(
                context.TokenIds,
                formula.TokenId.Trim(),
                "missing-token",
                $"{path}.tokenId",
                $"Formula references missing token '{formula.TokenId}'.",
                issues);
        }

        if (formula.Kind == FormulaKind.AffinityMultiplier &&
            !string.IsNullOrWhiteSpace(formula.AffinityId))
        {
            RequireKnown(
                context.AffinityIds,
                formula.AffinityId.Trim(),
                "missing-affinity",
                $"{path}.affinityId",
                $"Formula references missing affinity '{formula.AffinityId}'.",
                issues);
        }

        if (formula.Kind == FormulaKind.Stat &&
            !string.IsNullOrWhiteSpace(formula.StatId))
        {
            RequireKnown(
                context.StatIds,
                formula.StatId.Trim(),
                "missing-stat",
                $"{path}.statId",
                $"Formula references unknown stat '{formula.StatId}'.",
                issues);
        }

        if (formula.Kind == FormulaKind.StatStage &&
            !string.IsNullOrWhiteSpace(formula.StatId))
        {
            RequireKnown(
                context.StageStatIds,
                formula.StatId.Trim(),
                "missing-stat",
                $"{path}.statId",
                $"Formula references unknown stat '{formula.StatId}'.",
                issues);
        }

        ValidateFormula(formula.Left, $"{path}.left", context, issues);
        ValidateFormula(formula.Right, $"{path}.right", context, issues);
        ValidateFormula(formula.Operand, $"{path}.value", context, issues);
        ValidateFormula(formula.MinBound, $"{path}.min", context, issues);
        ValidateFormula(formula.MaxBound, $"{path}.max", context, issues);
        ValidateFormula(formula.Fallback, $"{path}.fallback", context, issues);
    }

    private sealed record FormulaValidationContext(
        ISet<string> TokenIds,
        ISet<string> AffinityIds,
        ISet<string> StatIds,
        ISet<string> StageStatIds);

    private sealed record EffectValidationContext(
        FormulaValidationContext FormulaContext,
        ISet<string> TraitSlotIds,
        ISet<string> TraitIds,
        IReadOnlyDictionary<string, TraitDefinition> TraitsById,
        ISet<string> TechniqueIds,
        ISet<string> ScriptIds);

    private static void ValidateGuard(
        GuardExpression? guard,
        string path,
        EffectValidationContext context,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (guard is null)
        {
            return;
        }

        ValidateGuardNodeStructure(guard, path, issues);

        if ((guard.Kind is GuardKind.ActorHasToken or GuardKind.ActorReceivedTokenThisAction or GuardKind.PropertyEquals or GuardKind.EventTokenIs) &&
            !string.IsNullOrWhiteSpace(guard.TokenId))
        {
            RequireKnown(
                context.FormulaContext.TokenIds,
                guard.TokenId.Trim(),
                "missing-token",
                $"{path}.tokenId",
                $"Guard references missing token '{guard.TokenId}'.",
                issues);
        }

        if (guard.Kind == GuardKind.ProposedStatIs && !string.IsNullOrWhiteSpace(guard.StatId))
        {
            RequireKnown(
                context.FormulaContext.StageStatIds,
                guard.StatId.Trim(),
                "missing-stat",
                $"{path}.statId",
                $"Guard references unknown stat '{guard.StatId}'.",
                issues);
        }

        if (guard.Kind == GuardKind.CompareFormula)
        {
            ValidateFormula(guard.Left, $"{path}.left", context.FormulaContext, issues);
            ValidateFormula(guard.Right, $"{path}.right", context.FormulaContext, issues);
        }

        if (guard.Kind == GuardKind.ActorHasAffinity && !string.IsNullOrWhiteSpace(guard.AffinityId))
        {
            RequireKnown(
                context.FormulaContext.AffinityIds,
                guard.AffinityId.Trim(),
                "missing-affinity",
                $"{path}.affinityId",
                $"Guard references missing affinity '{guard.AffinityId}'.",
                issues);
        }

        if (guard.Kind == GuardKind.ActorHasTraitInSlot)
        {
            if (context.TraitSlotIds.Count > 0 && !string.IsNullOrWhiteSpace(guard.TraitSlotId))
            {
                RequireKnown(
                    context.TraitSlotIds,
                    guard.TraitSlotId.Trim(),
                    "missing-trait-slot",
                    $"{path}.slotId",
                    $"Guard references missing trait slot '{guard.TraitSlotId}'.",
                    issues);
            }

            if (!string.IsNullOrWhiteSpace(guard.TraitId))
            {
                var trimmedTraitId = guard.TraitId.Trim();
                RequireKnown(
                    context.TraitIds,
                    trimmedTraitId,
                    "missing-trait",
                    $"{path}.traitId",
                    $"Guard references missing trait '{guard.TraitId}'.",
                    issues);

                if (!string.IsNullOrWhiteSpace(guard.TraitSlotId) &&
                    context.TraitsById.TryGetValue(trimmedTraitId, out var trait) &&
                    !string.Equals(trait.SlotId, guard.TraitSlotId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    AddError(
                        "trait-slot-mismatch",
                        $"{path}.traitId",
                        $"Guard checks trait '{trimmedTraitId}' in slot '{guard.TraitSlotId}', but the trait belongs to slot '{trait.SlotId}'.",
                        issues);
                }
            }
        }

        if (guard.Kind == GuardKind.LastTechniqueIs && !string.IsNullOrWhiteSpace(guard.TechniqueId))
        {
            RequireKnown(
                context.TechniqueIds,
                guard.TechniqueId.Trim(),
                "missing-technique",
                $"{path}.techniqueId",
                $"Guard references missing technique '{guard.TechniqueId}'.",
                issues);
        }

        for (var index = 0; index < guard.Children.Count; index++)
        {
            ValidateGuard(guard.Children[index], $"{path}.children[{index}]", context, issues);
        }
    }

    private static void RequireStat(
        string statId,
        CombatantArchetypeDefinition combatant,
        string path,
        ICollection<ContentPackValidationIssue> issues,
        string? categoryId = null)
    {
        if (combatant.Stats.ContainsKey(statId))
        {
            return;
        }

        var categoryText = categoryId is null ? string.Empty : $" for category '{categoryId}'";
        AddError(
            "missing-stat",
            path,
            $"Combatant '{combatant.Id}' does not define stat '{statId}'{categoryText}.",
            issues);
    }

    private static void RequireKnown(
        ISet<string> knownIds,
        string id,
        string code,
        string path,
        string message,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (!knownIds.Contains(id))
        {
            AddError(code, path, message, issues);
        }
    }

    private static void AddError(
        string code,
        string path,
        string message,
        ICollection<ContentPackValidationIssue> issues)
    {
        AddIssue(ContentPackValidationSeverity.Error, code, path, message, issues);
    }

    private static void AddWarning(
        string code,
        string path,
        string message,
        ICollection<ContentPackValidationIssue> issues)
    {
        AddIssue(ContentPackValidationSeverity.Warning, code, path, message, issues);
    }

    private static void AddInfo(
        string code,
        string path,
        string message,
        ICollection<ContentPackValidationIssue> issues)
    {
        AddIssue(ContentPackValidationSeverity.Info, code, path, message, issues);
    }

    private static void AddIssue(
        ContentPackValidationSeverity severity,
        string code,
        string path,
        string message,
        ICollection<ContentPackValidationIssue> issues)
    {
        issues.Add(new ContentPackValidationIssue(severity, code, path, message));
    }
}

public sealed record ContentPackValidationResult(IReadOnlyList<ContentPackValidationIssue> Issues)
{
    public bool IsValid => Issues.All(x => x.Severity != ContentPackValidationSeverity.Error);

    public IReadOnlyList<ContentPackValidationIssue> Errors =>
        Issues.Where(x => x.Severity == ContentPackValidationSeverity.Error).ToArray();

    public void ThrowIfInvalid()
    {
        if (IsValid)
        {
            return;
        }

        throw new ContentValidationException(string.Join(Environment.NewLine, Errors.Select(x => x.ToString())));
    }
}

public sealed record ContentPackValidationIssue(
    ContentPackValidationSeverity Severity,
    string Code,
    string Path,
    string Message)
{
    public override string ToString()
    {
        return $"{Severity} {Code} at {Path}: {Message}";
    }
}

public enum ContentPackValidationSeverity
{
    Info,
    Warning,
    Error,
}
