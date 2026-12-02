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
        foreach (var pack in packs)
        {
            ValidatePack(pack, issues);
        }

        ValidateDependencies(packs, issues);
        ValidateBaseRulesetConflicts(packs, issues);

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
        ValidateDependencies(packs, issues);
        ValidateBaseRulesetConflicts(packs, issues);
        return new ContentPackValidationResult(issues);
    }

    private static void ValidatePack(
        ContentPackDefinition pack,
        ICollection<ContentPackValidationIssue> issues)
    {
        var ruleset = pack.Ruleset;
        var affinityIds = ruleset.Affinities.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tokenIds = ruleset.Tokens.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var traitSlotIds = ruleset.TraitSlots.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var traitIds = ruleset.Traits.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var traitsById = ruleset.Traits.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var techniqueIds = ruleset.Techniques.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var statProfileIds = ruleset.StatProfiles.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var assetIds = pack.Presentation.Assets.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        ValidateAffinityChart(ruleset, affinityIds, issues);
        ValidateDamageModel(ruleset, issues);
        ValidateResourceExhaustion(ruleset, techniqueIds, issues);
        ValidateTraits(ruleset, traitSlotIds, tokenIds, techniqueIds, issues);
        ValidateTechniques(ruleset, affinityIds, traitSlotIds, tokenIds, techniqueIds, issues);
        ValidateCombatants(ruleset, affinityIds, traitSlotIds, traitIds, traitsById, techniqueIds, statProfileIds, assetIds, issues);
        ValidatePresentation(pack.Presentation, assetIds, tokenIds, traitIds, affinityIds, issues);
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

    private static bool IsVersionAtLeast(string actual, string required)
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

    private static void ValidateTraits(
        RulesetDefinition ruleset,
        ISet<string> traitSlotIds,
        ISet<string> tokenIds,
        ISet<string> techniqueIds,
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

            ValidateEffects(
                token.Effects,
                $"ruleset.tokens.{token.Id}.effects",
                traitSlotIds,
                tokenIds,
                techniqueIds,
                issues);
        }

        foreach (var trait in ruleset.Traits)
        {
            if (traitSlotIds.Count > 0)
            {
                RequireKnown(
                    traitSlotIds,
                    trait.SlotId,
                    "missing-trait-slot",
                    $"ruleset.traits.{trait.Id}.slotId",
                    $"Trait '{trait.Id}' references missing slot '{trait.SlotId}'.",
                    issues);
            }

            ValidateEffects(
                trait.Effects,
                $"ruleset.traits.{trait.Id}.effects",
                traitSlotIds,
                tokenIds,
                techniqueIds,
                issues);
        }
    }

    private static void ValidateTechniques(
        RulesetDefinition ruleset,
        ISet<string> affinityIds,
        ISet<string> traitSlotIds,
        ISet<string> tokenIds,
        ISet<string> techniqueIds,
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

            ValidateEffects(
                technique.Effects,
                $"ruleset.techniques.{technique.Id}.effects",
                traitSlotIds,
                tokenIds,
                techniqueIds,
                issues);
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
            AtomKind.TransferTokens);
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

            foreach (var (slotId, traitId) in combatant.TraitsBySlot)
            {
                if (traitSlotIds.Count > 0)
                {
                    RequireKnown(
                        traitSlotIds,
                        slotId,
                        "missing-trait-slot",
                        $"ruleset.combatants.{combatant.Id}.traitsBySlot.{slotId}",
                        $"Combatant '{combatant.Id}' uses missing trait slot '{slotId}'.",
                        issues);
                }

                RequireKnown(
                    traitIds,
                    traitId,
                    "missing-trait",
                    $"ruleset.combatants.{combatant.Id}.traitsBySlot.{slotId}",
                    $"Combatant '{combatant.Id}' slot '{slotId}' references missing trait '{traitId}'.",
                    issues);

                if (traitsById.TryGetValue(traitId, out var trait) &&
                    !string.Equals(trait.SlotId, slotId, StringComparison.OrdinalIgnoreCase))
                {
                    AddError(
                        "trait-slot-mismatch",
                        $"ruleset.combatants.{combatant.Id}.traitsBySlot.{slotId}",
                        $"Combatant '{combatant.Id}' assigns trait '{traitId}' to slot '{slotId}', but the trait belongs to slot '{trait.SlotId}'.",
                        issues);
                }
            }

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

            ValidatePresets(combatant, techniqueIds, statProfileIds, issues);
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
        ISet<string> traitSlotIds,
        ISet<string> tokenIds,
        ISet<string> techniqueIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        for (var index = 0; index < effects.Count; index++)
        {
            ValidateEffect(effects[index], $"{path}[{index}]", traitSlotIds, tokenIds, techniqueIds, issues);
        }
    }

    private static void ValidateEffect(
        EffectAtom effect,
        string path,
        ISet<string> traitSlotIds,
        ISet<string> tokenIds,
        ISet<string> techniqueIds,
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
                tokenIds,
                effect.TokenId,
                "missing-token",
                $"{path}.tokenId",
                $"Effect references missing token '{effect.TokenId}'.",
                issues);
        }

        if (!string.IsNullOrWhiteSpace(effect.ContinuationTechniqueId))
        {
            RequireKnown(
                techniqueIds,
                effect.ContinuationTechniqueId,
                "missing-technique",
                $"{path}.continuationTechniqueId",
                $"Effect references missing continuation technique '{effect.ContinuationTechniqueId}'.",
                issues);
        }

        if (traitSlotIds.Count > 0 && !string.IsNullOrWhiteSpace(effect.TraitSlotId))
        {
            RequireKnown(
                traitSlotIds,
                effect.TraitSlotId,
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

        ValidateFormula(effect.Amount, $"{path}.amount", tokenIds, issues);
        ValidateFormula(effect.ChancePercent, $"{path}.chancePercent", tokenIds, issues);
        ValidateGuard(effect.Guard, $"{path}.guard", tokenIds, issues);
    }

    private static void ValidateFormula(
        FormulaExpression? formula,
        string path,
        ISet<string> tokenIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (formula is null)
        {
            return;
        }

        if (formula.Kind == FormulaKind.TokenStacks && !string.IsNullOrWhiteSpace(formula.TokenId))
        {
            RequireKnown(
                tokenIds,
                formula.TokenId,
                "missing-token",
                $"{path}.tokenId",
                $"Formula references missing token '{formula.TokenId}'.",
                issues);
        }

        ValidateFormula(formula.Left, $"{path}.left", tokenIds, issues);
        ValidateFormula(formula.Right, $"{path}.right", tokenIds, issues);
    }

    private static void ValidateGuard(
        GuardExpression? guard,
        string path,
        ISet<string> tokenIds,
        ICollection<ContentPackValidationIssue> issues)
    {
        if (guard is null)
        {
            return;
        }

        if ((guard.Kind is GuardKind.ActorHasToken or GuardKind.ActorReceivedTokenThisAction) &&
            !string.IsNullOrWhiteSpace(guard.TokenId))
        {
            RequireKnown(
                tokenIds,
                guard.TokenId,
                "missing-token",
                $"{path}.tokenId",
                $"Guard references missing token '{guard.TokenId}'.",
                issues);
        }

        for (var index = 0; index < guard.Children.Count; index++)
        {
            ValidateGuard(guard.Children[index], $"{path}.children[{index}]", tokenIds, issues);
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
