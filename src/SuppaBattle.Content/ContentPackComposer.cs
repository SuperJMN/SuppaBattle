using System.Security.Cryptography;
using System.Text;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Content;

public static class ContentPackComposer
{
    public static ContentPackDefinition Compose(string id, params ContentPackDefinition[] packs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(packs);
        PackDependencyGraph.ValidateNonNullElements(packs);

        var schemaIssues = new List<ContentPackValidationIssue>();
        foreach (var pack in packs)
        {
            ContentPackValidator.ValidateSchemaVersion(pack, schemaIssues);
        }

        if (schemaIssues.Count > 0)
        {
            new ContentPackValidationResult(schemaIssues).ThrowIfInvalid();
        }

        var orderedPacks = PackDependencyGraph.OrderTopologically(packs);
        var ruleset = ComposeRuleset(
            id,
            orderedPacks,
            out var declaredPolicies,
            out var unappliedPatches,
            out var implicitCombatantStates);
        var presentation = ComposePresentation(orderedPacks.Select(x => x.Presentation));
        presentation.Validate();
        var externalDependencies = ComposeExternalDependencies(orderedPacks);

        return new ContentPackDefinition(
            id,
            ruleset,
            presentation,
            ComputeHash(id, orderedPacks),
            Dependencies: externalDependencies)
        {
            SchemaVersion = ContentPackDefinition.CurrentSchemaVersion,
            Scripts = ComposeScripts(orderedPacks),
            DeclaredRulesetPolicies = declaredPolicies,
            Patches = unappliedPatches,
            ImplicitCombatantStates = implicitCombatantStates,
        };
    }

    /// <summary>
    /// Returns <paramref name="sources"/> in exactly the order <see cref="Compose"/> applies their packs, so hosts can
    /// resolve pack-relative files (assets, host catalogs) with the same precedence as the composed content: a later
    /// source overrides an earlier one. Dependencies come first; ties among ready packs break by canonical pack id
    /// (<c>OrdinalIgnoreCase</c>, then <c>Ordinal</c>, then input index). <paramref name="packSelector"/> is called
    /// once per source.
    /// </summary>
    /// <exception cref="ContentValidationException">The packs contain a dependency cycle.</exception>
    public static TSource[] OrderForComposition<TSource>(
        IReadOnlyList<TSource> sources,
        Func<TSource, ContentPackDefinition> packSelector)
    {
        var packs = SelectPacks(sources, packSelector);
        if (!PackDependencyGraph.TryOrderIndices(packs, out var order))
        {
            PackDependencyGraph.ThrowCycleException(packs);
        }

        return order.Select(index => sources[index]).ToArray();
    }

    /// <summary>
    /// Non-throwing variant of <see cref="OrderForComposition{TSource}"/>: returns <see langword="false"/> and an empty
    /// <paramref name="ordered"/> array when the packs contain a dependency cycle.
    /// </summary>
    public static bool TryOrderForComposition<TSource>(
        IReadOnlyList<TSource> sources,
        Func<TSource, ContentPackDefinition> packSelector,
        out TSource[] ordered)
    {
        var packs = SelectPacks(sources, packSelector);
        if (!PackDependencyGraph.TryOrderIndices(packs, out var order))
        {
            ordered = [];
            return false;
        }

        ordered = order.Select(index => sources[index]).ToArray();
        return true;
    }

    private static ContentPackDefinition[] SelectPacks<TSource>(
        IReadOnlyList<TSource> sources,
        Func<TSource, ContentPackDefinition> packSelector)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(packSelector);

        var packs = new ContentPackDefinition[sources.Count];
        for (var i = 0; i < sources.Count; i++)
        {
            packs[i] = packSelector(sources[i])
                ?? throw new ArgumentNullException(nameof(packSelector), $"The pack selected for source {i} cannot be null.");
        }

        return packs;
    }

    /// <summary>
    /// Unions declared scripts across packs; a later pack in topological order replaces a script with the same id
    /// (case-insensitive). The result is ordered by id so flat and staged compositions match.
    /// </summary>
    private static PackScriptDefinition[] ComposeScripts(IReadOnlyList<ContentPackDefinition> orderedPacks)
    {
        var scripts = new Dictionary<string, PackScriptDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in orderedPacks)
        {
            foreach (var script in pack.Scripts)
            {
                scripts[script.Id?.Trim() ?? string.Empty] = script;
            }
        }

        return scripts.Values
            .OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public static ContentPackDefinition ComposeStrict(string id, params ContentPackDefinition[] packs)
    {
        ContentPackValidator.ValidateComposition(packs).ThrowIfInvalid();
        var composed = Compose(id, packs);
        ContentPackValidator.ValidateStrict(composed).ThrowIfInvalid();
        return composed;
    }

    private static RulesetDefinition ComposeRuleset(
        string id,
        IReadOnlyList<ContentPackDefinition> orderedPacks,
        out RulesetPolicyFlags declaredPolicies,
        out RulesetPatchSet unappliedPatches,
        out IReadOnlyDictionary<string, CombatantImplicitPatchState> implicitCombatantStates)
    {
        var affinities = new Dictionary<string, AffinityDefinition>(StringComparer.OrdinalIgnoreCase);
        var tokens = new Dictionary<string, TokenDefinition>(StringComparer.OrdinalIgnoreCase);
        var traitSlots = new Dictionary<string, TraitSlotDefinition>(StringComparer.OrdinalIgnoreCase);
        var traits = new Dictionary<string, TraitDefinition>(StringComparer.OrdinalIgnoreCase);
        var techniques = new Dictionary<string, TechniqueDefinition>(StringComparer.OrdinalIgnoreCase);
        var combatants = new Dictionary<string, CombatantArchetypeDefinition>(StringComparer.OrdinalIgnoreCase);
        var combatantTracks = new Dictionary<string, ImplicitCombatantTrack>(StringComparer.OrdinalIgnoreCase);
        var statProfiles = new Dictionary<string, StatProfileDefinition>(StringComparer.OrdinalIgnoreCase);
        var scriptHooks = new Dictionary<string, RulesetScriptHook>(StringComparer.OrdinalIgnoreCase);
        var chart = new AffinityChart();

        var unappliedAffinities = new List<AffinityPatchDefinition>();
        var unappliedTokens = new List<TokenPatchDefinition>();
        var unappliedTraits = new List<TraitPatchDefinition>();
        var unappliedTechniques = new List<TechniquePatchDefinition>();
        var unappliedCombatants = new List<CombatantArchetypePatchDefinition>();

        declaredPolicies = RulesetPolicyFlags.None;
        StatSchema? statSchema = null;
        DamageModel? damageModel = null;
        StatDerivationDefinition? statDerivation = null;
        ResourceExhaustionPolicy? resourceExhaustion = null;
        SwitchOutCleanupPolicy? switchOutCleanup = null;

        foreach (var pack in orderedPacks)
        {
            var ruleset = pack.Ruleset;
            var policies = pack.DeclaredRulesetPolicies;
            declaredPolicies |= policies;

            if (policies.HasFlag(RulesetPolicyFlags.StatSchema))
            {
                statSchema = ruleset.StatSchema;
            }

            if (policies.HasFlag(RulesetPolicyFlags.DamageModel))
            {
                damageModel = ruleset.DamageModel;
            }

            if (policies.HasFlag(RulesetPolicyFlags.StatDerivation))
            {
                statDerivation = ruleset.StatDerivation;
            }

            if (policies.HasFlag(RulesetPolicyFlags.ResourceExhaustion))
            {
                resourceExhaustion = ruleset.ResourceExhaustion;
            }

            if (policies.HasFlag(RulesetPolicyFlags.SwitchOutCleanup))
            {
                switchOutCleanup = ruleset.SwitchOutCleanup;
            }

            // Apply patches first against entities defined by preceding packs.
            // If this pack also defines the same entity id in its own ruleset, keep the patch
            // unapplied so it is never silently clobbered by the pack's own definition.
            var packPatches = pack.Patches;
            if (!packPatches.IsEmpty)
            {
                var ownAffinities = packPatches.Affinities.Count > 0
                    ? ruleset.Affinities.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Affinities)
                {
                    if ((ownAffinities is null || !ownAffinities.Contains(patch.Id)) &&
                        affinities.TryGetValue(patch.Id, out var existing))
                    {
                        affinities[existing.Id] = ApplyAffinityPatch(existing, patch);
                    }
                    else
                    {
                        unappliedAffinities.Add(patch);
                    }
                }

                var ownTokens = packPatches.Tokens.Count > 0
                    ? ruleset.Tokens.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Tokens)
                {
                    if ((ownTokens is null || !ownTokens.Contains(patch.Id)) &&
                        tokens.TryGetValue(patch.Id, out var existing))
                    {
                        tokens[existing.Id] = ApplyTokenPatch(existing, patch);
                    }
                    else
                    {
                        unappliedTokens.Add(patch);
                    }
                }

                var ownTraits = packPatches.Traits.Count > 0
                    ? ruleset.Traits.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Traits)
                {
                    if ((ownTraits is null || !ownTraits.Contains(patch.Id)) &&
                        traits.TryGetValue(patch.Id, out var existing))
                    {
                        traits[existing.Id] = ApplyTraitPatch(existing, patch);
                    }
                    else
                    {
                        unappliedTraits.Add(patch);
                    }
                }

                var ownTechniques = packPatches.Techniques.Count > 0
                    ? ruleset.Techniques.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Techniques)
                {
                    if ((ownTechniques is null || !ownTechniques.Contains(patch.Id)) &&
                        techniques.TryGetValue(patch.Id, out var existing))
                    {
                        techniques[existing.Id] = ApplyTechniquePatch(existing, patch);
                    }
                    else
                    {
                        unappliedTechniques.Add(patch);
                    }
                }

                var ownCombatants = packPatches.Combatants.Count > 0
                    ? ruleset.CombatantArchetypes.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : null;
                foreach (var patch in packPatches.Combatants)
                {
                    if ((ownCombatants is null || !ownCombatants.Contains(patch.Id)) &&
                        combatants.TryGetValue(patch.Id, out var existing))
                    {
                        var track = combatantTracks[existing.Id];
                        combatants[existing.Id] = ApplyCombatantPatch(existing, patch, track, out var residualPatch);
                        if (residualPatch is not null)
                        {
                            unappliedCombatants.Add(residualPatch);
                        }
                    }
                    else
                    {
                        unappliedCombatants.Add(patch);
                    }
                }
            }

            foreach (var affinity in ruleset.Affinities)
            {
                affinities[affinity.Id] = affinity;
            }

            foreach (var row in ruleset.AffinityChart.Values)
            {
                foreach (var cell in row.Value)
                {
                    chart.Set(row.Key, cell.Key, cell.Value);
                }
            }

            foreach (var token in ruleset.Tokens)
            {
                tokens[token.Id] = token;
            }

            foreach (var slot in ruleset.TraitSlots)
            {
                traitSlots[slot.Id] = slot;
            }

            foreach (var trait in ruleset.Traits)
            {
                traits[trait.Id] = trait;
            }

            foreach (var profile in ruleset.StatProfiles)
            {
                statProfiles[profile.Id] = profile;
            }

            foreach (var technique in ruleset.Techniques)
            {
                techniques[technique.Id] = technique;
            }

            foreach (var combatant in ruleset.CombatantArchetypes)
            {
                combatants[combatant.Id] = combatant;
                combatantTracks[combatant.Id] = ImplicitCombatantTrack.FromPack(pack, combatant);
            }

            foreach (var hook in ruleset.ScriptHooks)
            {
                scriptHooks[hook.Id] = hook;
            }
        }

        Dictionary<string, CombatantImplicitPatchState>? carriedImplicitStates = null;
        foreach (var (combatantId, track) in combatantTracks)
        {
            if (track.HasDeferredPatches)
            {
                carriedImplicitStates ??= new Dictionary<string, CombatantImplicitPatchState>(StringComparer.OrdinalIgnoreCase);
                carriedImplicitStates[combatantId] = track.ToState();
            }
        }

        implicitCombatantStates = carriedImplicitStates ?? ContentPackDefinition.EmptyImplicitCombatantStates;

        unappliedPatches = unappliedAffinities.Count == 0 &&
                           unappliedTokens.Count == 0 &&
                           unappliedTraits.Count == 0 &&
                           unappliedTechniques.Count == 0 &&
                           unappliedCombatants.Count == 0
            ? RulesetPatchSet.Empty
            : new RulesetPatchSet
            {
                Affinities = unappliedAffinities,
                Tokens = unappliedTokens,
                Traits = unappliedTraits,
                Techniques = unappliedTechniques,
                Combatants = unappliedCombatants,
            };

        return new RulesetDefinition(
            id,
            affinities.Values.ToArray(),
            chart,
            statSchema,
            damageModel,
            statDerivation,
            statProfiles.Values.ToArray(),
            traitSlots.Values.ToArray(),
            tokens.Values.ToArray(),
            traits.Values.ToArray(),
            techniques.Values.ToArray(),
            combatants.Values.ToArray(),
            resourceExhaustion,
            switchOutCleanup,
            scriptHooks.Values.ToArray());
    }

    private static AffinityDefinition ApplyAffinityPatch(AffinityDefinition current, AffinityPatchDefinition patch)
    {
        return current with
        {
            Tags = ApplyStringListPatch(current.Tags.ToArray(), patch.Tags),
            DisplayNames = ApplyMapPatch(current.DisplayNames, patch.DisplayNames),
        };
    }

    private static TokenDefinition ApplyTokenPatch(TokenDefinition current, TokenPatchDefinition patch)
    {
        return new TokenDefinition(current.Id, patch.Scope ?? current.Scope)
        {
            Tags = ApplyStringListPatch(current.Tags.ToArray(), patch.Tags),
            DisplayNames = ApplyMapPatch(current.DisplayNames, patch.DisplayNames),
            Effects = ApplyEffectListPatch(current.Effects, patch.Effects),
            Properties = ApplyPropertyMapPatch(current.Properties, patch.Properties),
            TickWhileBenched = patch.TickWhileBenched ?? current.TickWhileBenched,
            ClearOnSwitchOut = patch.ClearOnSwitchOut ?? current.ClearOnSwitchOut,
            MaxStacks = patch.MaxStacks.IsSet ? patch.MaxStacks.Value : current.MaxStacks,
            ExclusiveTag = patch.ExclusiveTag.IsSet ? patch.ExclusiveTag.Value?.Trim() : current.ExclusiveTag,
        };
    }

    private static TraitDefinition ApplyTraitPatch(TraitDefinition current, TraitPatchDefinition patch)
    {
        return new TraitDefinition(current.Id, patch.SlotId ?? current.SlotId)
        {
            Tags = ApplyStringListPatch(current.Tags.ToArray(), patch.Tags),
            DisplayNames = ApplyMapPatch(current.DisplayNames, patch.DisplayNames),
            Effects = ApplyEffectListPatch(current.Effects, patch.Effects),
            Properties = ApplyPropertyMapPatch(current.Properties, patch.Properties),
        };
    }

    private static TechniqueDefinition ApplyTechniquePatch(TechniqueDefinition current, TechniquePatchDefinition patch)
    {
        return new TechniqueDefinition(current.Id)
        {
            DisplayName = patch.DisplayName ?? current.DisplayName,
            DisplayNames = ApplyMapPatch(current.DisplayNames, patch.DisplayNames),
            Descriptions = ApplyMapPatch(current.Descriptions, patch.Descriptions),
            AffinityId = patch.AffinityId.IsSet ? patch.AffinityId.Value : current.AffinityId,
            AffinityMultiplierOverrides = ApplyMapPatch(current.AffinityMultiplierOverrides, patch.AffinityMultiplierOverrides),
            CheckAffinityImmunity = patch.CheckAffinityImmunity ?? current.CheckAffinityImmunity,
            CategoryId = patch.CategoryId ?? current.CategoryId,
            Power = patch.Power ?? current.Power,
            Accuracy = patch.Accuracy ?? current.Accuracy,
            BypassAccuracyCheck = patch.BypassAccuracyCheck ?? current.BypassAccuracyCheck,
            Priority = patch.Priority ?? current.Priority,
            ResourceCost = patch.ResourceCost ?? current.ResourceCost,
            BaseResource = patch.BaseResource.IsSet ? patch.BaseResource.Value : current.BaseResource,
            Targeting = patch.Targeting ?? current.Targeting,
            Tags = ApplyStringListPatch(current.Tags.ToArray(), patch.Tags),
            AiHints = ApplyAiHintPatch(current.AiHints, patch.AiHints),
            Effects = ApplyEffectListPatch(current.Effects, patch.Effects),
            Properties = ApplyPropertyMapPatch(current.Properties, patch.Properties),
        };
    }

    private static AiHintDefinition ApplyAiHintPatch(AiHintDefinition current, AiHintPatchDefinition? patch)
    {
        if (patch is null || patch.IsEmpty)
        {
            return current;
        }

        return new AiHintDefinition(
            ApplyStringListPatch(current.Roles.ToArray(), patch.Roles),
            ApplyMapPatch(current.Weights, patch.Weights));
    }

    private static CombatantArchetypeDefinition ApplyCombatantPatch(
        CombatantArchetypeDefinition current,
        CombatantArchetypePatchDefinition patch,
        ImplicitCombatantTrack track,
        out CombatantArchetypePatchDefinition? residualPatch)
    {
        var updatedPresets = ApplyPresetsPatch(current.Presets, patch, out var unappliedPresetPatches);
        residualPatch = unappliedPresetPatches.Count > 0
            ? new CombatantArchetypePatchDefinition(patch.Id) { PatchPresets = unappliedPresetPatches }
            : null;

        var updatedStats = ApplyMapPatch(current.Stats, patch.Stats);
        var updatedTechniqueIds = ApplyStringListPatch(current.TechniqueIds, patch.TechniqueIds);

        var updated = current with
        {
            DisplayName = patch.DisplayName ?? current.DisplayName,
            DisplayNames = ApplyMapPatch(current.DisplayNames, patch.DisplayNames),
            AffinityIds = ApplyStringListPatch(current.AffinityIds, patch.AffinityIds),
            Stats = updatedStats,
            TechniqueIds = updatedTechniqueIds,
            TraitsBySlot = ApplyMapPatch(current.TraitsBySlot, patch.TraitsBySlot),
            Properties = ApplyPropertyMapPatch(current.Properties, patch.Properties),
            PortraitAssetId = patch.PortraitAssetId.IsSet ? patch.PortraitAssetId.Value : current.PortraitAssetId,
            Presets = updatedPresets,
        };

        if (!patch.BaseStats.IsEmpty)
        {
            if (track.HasExplicitBaseStats)
            {
                updated = updated with { BaseStats = ApplyMapPatch(current.BaseStats, patch.BaseStats) };
            }
            else
            {
                track.DeferredBaseStatsPatches.Add(patch.BaseStats);
                updated = updated with { BaseStats = ReplayMapPatches(updatedStats, track.DeferredBaseStatsPatches) };
            }
        }
        else if (!track.HasExplicitBaseStats && track.DeferredBaseStatsPatches.Count > 0 && !patch.Stats.IsEmpty)
        {
            updated = updated with { BaseStats = ReplayMapPatches(updatedStats, track.DeferredBaseStatsPatches) };
        }

        if (!patch.TechniquePoolIds.IsEmpty)
        {
            if (patch.TechniquePoolIds.Replace is not null)
            {
                track.HasExplicitTechniquePoolIds = true;
                track.DeferredTechniquePoolPatches.Clear();
                updated = updated with { TechniquePoolIds = patch.TechniquePoolIds.Replace.ToArray() };
            }
            else if (track.HasExplicitTechniquePoolIds)
            {
                updated = updated with { TechniquePoolIds = ApplyStringListPatch(current.TechniquePoolIds, patch.TechniquePoolIds) };
            }
            else
            {
                track.DeferredTechniquePoolPatches.Add(patch.TechniquePoolIds);
                updated = updated with { TechniquePoolIds = ReplayStringListPatches(updatedTechniqueIds, track.DeferredTechniquePoolPatches) };
            }
        }
        else if (!track.HasExplicitTechniquePoolIds && track.DeferredTechniquePoolPatches.Count > 0 && !patch.TechniqueIds.IsEmpty)
        {
            updated = updated with { TechniquePoolIds = ReplayStringListPatches(updatedTechniqueIds, track.DeferredTechniquePoolPatches) };
        }

        return updated;
    }

    private static IReadOnlyDictionary<string, TValue> ReplayMapPatches<TValue>(
        IReadOnlyDictionary<string, TValue> seed,
        IReadOnlyList<MapPatch<TValue>> patches)
    {
        var current = seed;
        foreach (var patch in patches)
        {
            current = ApplyMapPatch(current, patch);
        }

        return current;
    }

    private static IReadOnlyList<string> ReplayStringListPatches(
        IReadOnlyList<string> seed,
        IReadOnlyList<StringListPatch> patches)
    {
        var current = seed;
        foreach (var patch in patches)
        {
            current = ApplyStringListPatch(current, patch);
        }

        return current;
    }

    private sealed class ImplicitCombatantTrack
    {
        public bool HasExplicitBaseStats { get; set; }

        public bool HasExplicitTechniquePoolIds { get; set; }

        public List<MapPatch<int>> DeferredBaseStatsPatches { get; } = [];

        public List<StringListPatch> DeferredTechniquePoolPatches { get; } = [];

        public bool HasDeferredPatches =>
            DeferredBaseStatsPatches.Count > 0 || DeferredTechniquePoolPatches.Count > 0;

        public static ImplicitCombatantTrack FromPack(
            ContentPackDefinition pack,
            CombatantArchetypeDefinition archetype)
        {
            if (pack.ImplicitCombatantStates.TryGetValue(archetype.Id, out var carried))
            {
                var track = new ImplicitCombatantTrack
                {
                    HasExplicitBaseStats = carried.HasExplicitBaseStats,
                    HasExplicitTechniquePoolIds = carried.HasExplicitTechniquePoolIds,
                };
                track.DeferredBaseStatsPatches.AddRange(carried.DeferredBaseStatsPatches);
                track.DeferredTechniquePoolPatches.AddRange(carried.DeferredTechniquePoolPatches);
                return track;
            }

            return new ImplicitCombatantTrack
            {
                HasExplicitBaseStats = archetype.HasExplicitBaseStats,
                HasExplicitTechniquePoolIds = archetype.HasExplicitTechniquePoolIds,
            };
        }

        public CombatantImplicitPatchState ToState()
        {
            return new CombatantImplicitPatchState
            {
                HasExplicitBaseStats = HasExplicitBaseStats,
                HasExplicitTechniquePoolIds = HasExplicitTechniquePoolIds,
                DeferredBaseStatsPatches = DeferredBaseStatsPatches,
                DeferredTechniquePoolPatches = DeferredTechniquePoolPatches,
            };
        }
    }

    private static IReadOnlyList<CombatantPresetDefinition> ApplyPresetsPatch(
        IReadOnlyList<CombatantPresetDefinition> current,
        CombatantArchetypePatchDefinition patch,
        out List<CombatantPresetPatchDefinition> unappliedPresetPatches)
    {
        unappliedPresetPatches = [];
        if (patch.Presets is not null)
        {
            return patch.Presets.ToArray();
        }

        if (patch.DeletePresetIds.Count == 0 && patch.PatchPresets.Count == 0 && patch.AddPresets.Count == 0)
        {
            return current;
        }

        var list = current.ToList();

        if (patch.DeletePresetIds.Count > 0)
        {
            var deleteSet = patch.DeletePresetIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            list.RemoveAll(preset => deleteSet.Contains(preset.Id));
        }

        foreach (var presetPatch in patch.PatchPresets)
        {
            var index = list.FindIndex(preset => string.Equals(preset.Id, presetPatch.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                list[index] = ApplyPresetPatch(list[index], presetPatch);
            }
            else
            {
                unappliedPresetPatches.Add(presetPatch);
            }
        }

        foreach (var addedPreset in patch.AddPresets)
        {
            var index = list.FindIndex(preset => string.Equals(preset.Id, addedPreset.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                list[index] = addedPreset;
            }
            else
            {
                list.Add(addedPreset);
            }
        }

        return list;
    }

    private static CombatantPresetDefinition ApplyPresetPatch(
        CombatantPresetDefinition current,
        CombatantPresetPatchDefinition patch)
    {
        return current with
        {
            DisplayName = patch.DisplayName ?? current.DisplayName,
            DisplayNames = ApplyMapPatch(current.DisplayNames, patch.DisplayNames),
            TechniqueIds = ApplyStringListPatch(current.TechniqueIds, patch.TechniqueIds),
            StatProfileId = patch.StatProfileId.IsSet ? patch.StatProfileId.Value : current.StatProfileId,
            Level = patch.Level.IsSet ? patch.Level.Value : current.Level,
            IndividualValues = ApplyMapPatch(current.IndividualValues, patch.IndividualValues),
            EffortValues = ApplyMapPatch(current.EffortValues, patch.EffortValues),
            TraitsBySlot = ApplyMapPatch(current.TraitsBySlot, patch.TraitsBySlot),
        };
    }

    private static PackDependencyDefinition[] ComposeExternalDependencies(IReadOnlyList<ContentPackDefinition> orderedPacks)
    {
        if (orderedPacks.Count == 0)
        {
            return [];
        }

        var includedIds = orderedPacks
            .Select(pack => pack.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var merged = new Dictionary<string, PackDependencyDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in orderedPacks)
        {
            foreach (var dependency in pack.Dependencies)
            {
                if (includedIds.Contains(dependency.Id))
                {
                    continue;
                }

                if (!merged.TryGetValue(dependency.Id, out var existing))
                {
                    merged[dependency.Id] = dependency;
                    continue;
                }

                merged[dependency.Id] = new PackDependencyDefinition(
                    existing.Id,
                    SelectStricterMinVersion(existing.MinVersion, dependency.MinVersion),
                    existing.Optional && dependency.Optional);
            }
        }

        if (merged.Count == 0)
        {
            return [];
        }

        return merged.Values
            .OrderBy(dep => dep.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(dep => dep.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private static string? SelectStricterMinVersion(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left))
        {
            return right;
        }

        if (string.IsNullOrWhiteSpace(right))
        {
            return left;
        }

        return ContentPackValidator.IsVersionAtLeast(right, left) ? right : left;
    }

    private static IReadOnlyList<string> ApplyStringListPatch(IReadOnlyList<string> current, StringListPatch patch)
    {
        if (patch.IsEmpty)
        {
            return current;
        }

        if (patch.Replace is not null)
        {
            return patch.Replace.ToArray();
        }

        var toDelete = patch.Delete.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(current.Count + patch.Add.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in current)
        {
            if (toDelete.Contains(item))
            {
                continue;
            }

            result.Add(item);
            seen.Add(item);
        }

        foreach (var item in patch.Add)
        {
            if (seen.Add(item))
            {
                result.Add(item);
            }
        }

        return result;
    }

    private static IReadOnlyDictionary<string, PropertyValue> ApplyPropertyMapPatch(
        IReadOnlyDictionary<string, PropertyValue> current,
        MapPatch<PropertyValue> patch)
    {
        if (patch.IsEmpty)
        {
            return current;
        }

        var merged = new Dictionary<string, PropertyValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in current)
        {
            merged[key.Trim()] = value;
        }

        foreach (var key in patch.Delete)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                merged.Remove(key.Trim());
            }
        }

        foreach (var (key, value) in patch.Set)
        {
            merged[key.Trim()] = value;
        }

        return merged;
    }

    private static IReadOnlyDictionary<string, TValue> ApplyMapPatch<TValue>(
        IReadOnlyDictionary<string, TValue> current,
        MapPatch<TValue> patch)
    {
        if (patch.IsEmpty)
        {
            return current;
        }

        var merged = new Dictionary<string, TValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in current)
        {
            merged[key] = value;
        }

        foreach (var key in patch.Delete)
        {
            merged.Remove(key);
        }

        foreach (var (key, value) in patch.Set)
        {
            merged[key] = value;
        }

        return merged;
    }

    private static IReadOnlyList<EffectAtom> ApplyEffectListPatch(
        IReadOnlyList<EffectAtom> current,
        EffectListPatch patch)
    {
        if (patch.IsEmpty)
        {
            return current;
        }

        if (patch.Replace is not null)
        {
            return patch.Replace.ToArray();
        }

        var result = new List<EffectAtom>(current.Count + patch.Add.Count);
        result.AddRange(current);
        result.AddRange(patch.Add);
        return result;
    }

    private static PresentationDefinition ComposePresentation(IEnumerable<PresentationDefinition> presentations)
    {
        var animations = new Dictionary<string, AnimationDefinition>(StringComparer.OrdinalIgnoreCase);
        var assets = new Dictionary<string, AssetDefinition>(StringComparer.OrdinalIgnoreCase);
        var assetRoots = new Dictionary<string, AssetRootDefinition>(StringComparer.OrdinalIgnoreCase);
        var visualAttachments = new Dictionary<string, VisualAttachmentDefinition>(StringComparer.OrdinalIgnoreCase);
        var affinityStyles = new Dictionary<string, AffinityStyleDefinition>(StringComparer.OrdinalIgnoreCase);
        var audioCategories = new Dictionary<string, AudioCategoryDefinition>(StringComparer.OrdinalIgnoreCase);
        TechniqueResourceStyleDefinition? techniqueResourceStyle = null;
        string? mainMenuThemeAssetId = null;
        string? battleThemeAssetId = null;
        string? battleBackgroundAssetId = null;
        BattleTextDefinition? battleText = null;

        foreach (var presentation in presentations)
        {
            foreach (var animation in presentation.Animations)
            {
                animations[animation.Id] = animation;
            }

            foreach (var asset in presentation.Assets)
            {
                assets[asset.Id] = asset;
            }

            foreach (var assetRoot in presentation.AssetRoots)
            {
                assetRoots[assetRoot.Id] = assetRoot;
            }

            foreach (var attachment in presentation.VisualAttachments)
            {
                visualAttachments[attachment.Id] = attachment;
            }

            foreach (var style in presentation.AffinityStyles)
            {
                affinityStyles[style.AffinityId] = style;
            }

            foreach (var category in presentation.AudioCategories)
            {
                audioCategories[category.Id] = category;
            }

            if (presentation.TechniqueResourceStyle is not null)
            {
                techniqueResourceStyle = presentation.TechniqueResourceStyle;
            }

            if (!string.IsNullOrWhiteSpace(presentation.MainMenuThemeAssetId))
            {
                mainMenuThemeAssetId = presentation.MainMenuThemeAssetId;
            }

            if (!string.IsNullOrWhiteSpace(presentation.BattleThemeAssetId))
            {
                battleThemeAssetId = presentation.BattleThemeAssetId;
            }

            if (!string.IsNullOrWhiteSpace(presentation.BattleBackgroundAssetId))
            {
                battleBackgroundAssetId = presentation.BattleBackgroundAssetId;
            }

            battleText = MergeBattleText(battleText, presentation.BattleText);
        }

        return new PresentationDefinition(
            animations.Values.ToArray(),
            assets.Values.ToArray(),
            visualAttachments.Values.ToArray(),
            battleThemeAssetId,
            battleBackgroundAssetId,
            affinityStyles.Values.ToArray(),
            techniqueResourceStyle,
            battleText,
            audioCategories.Values.ToArray(),
            assetRoots.Values.ToArray())
        {
            MainMenuThemeAssetId = mainMenuThemeAssetId,
        };
    }

    private static BattleTextDefinition? MergeBattleText(BattleTextDefinition? current, BattleTextDefinition? overlay)
    {
        if (overlay is null)
        {
            return current;
        }

        if (current is null)
        {
            return overlay;
        }

        return new BattleTextDefinition(
            MergeTextMap(current.Tokens, overlay.Tokens, MergeTokenText),
            MergeTextMap(current.Traits, overlay.Traits, MergeTraitText),
            MergeLocalizedMaps(current.Failures, overlay.Failures));
    }

    private static IReadOnlyDictionary<string, T> MergeTextMap<T>(
        IReadOnlyDictionary<string, T> current,
        IReadOnlyDictionary<string, T> overlay,
        Func<T, T, T> merge)
    {
        var result = new Dictionary<string, T>(current, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overlay)
        {
            result[key] = result.TryGetValue(key, out var existing) ? merge(existing, value) : value;
        }

        return result;
    }

    private static BattleTokenTextDefinition MergeTokenText(BattleTokenTextDefinition current, BattleTokenTextDefinition overlay)
    {
        return new BattleTokenTextDefinition(
            MergeLocalizedMap(current.Applied, overlay.Applied),
            MergeLocalizedMap(current.Cleared, overlay.Cleared),
            MergeLocalizedMap(current.Blocked, overlay.Blocked));
    }

    private static BattleTraitTextDefinition MergeTraitText(BattleTraitTextDefinition current, BattleTraitTextDefinition overlay)
    {
        return new BattleTraitTextDefinition(MergeLocalizedMap(current.Activated, overlay.Activated));
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> MergeLocalizedMaps(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> current,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> overlay)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(current, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overlay)
        {
            result[key] = result.TryGetValue(key, out var existing)
                ? MergeLocalizedMap(existing, value)
                : value;
        }

        return result;
    }

    private static IReadOnlyDictionary<string, string> MergeLocalizedMap(
        IReadOnlyDictionary<string, string> current,
        IReadOnlyDictionary<string, string> overlay)
    {
        var result = new Dictionary<string, string>(current, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overlay)
        {
            result[key] = value;
        }

        return result;
    }

    private static string ComputeHash(string id, IReadOnlyCollection<ContentPackDefinition> packs)
    {
        var input = string.Join('\n', packs.Select(x => x.ContentHash).Prepend(id));
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
