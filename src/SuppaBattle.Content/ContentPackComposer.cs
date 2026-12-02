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

        var orderedPacks = PackDependencyGraph.OrderTopologically(packs);
        var ruleset = ComposeRuleset(id, orderedPacks, out var declaredPolicies);
        var presentation = ComposePresentation(orderedPacks.Select(x => x.Presentation));
        presentation.Validate();

        return new ContentPackDefinition(id, ruleset, presentation, ComputeHash(id, orderedPacks))
        {
            DeclaredRulesetPolicies = declaredPolicies,
        };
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
        out RulesetPolicyFlags declaredPolicies)
    {
        var affinities = new Dictionary<string, AffinityDefinition>(StringComparer.OrdinalIgnoreCase);
        var tokens = new Dictionary<string, TokenDefinition>(StringComparer.OrdinalIgnoreCase);
        var traitSlots = new Dictionary<string, TraitSlotDefinition>(StringComparer.OrdinalIgnoreCase);
        var traits = new Dictionary<string, TraitDefinition>(StringComparer.OrdinalIgnoreCase);
        var techniques = new Dictionary<string, TechniqueDefinition>(StringComparer.OrdinalIgnoreCase);
        var combatants = new Dictionary<string, CombatantArchetypeDefinition>(StringComparer.OrdinalIgnoreCase);
        var statProfiles = new Dictionary<string, StatProfileDefinition>(StringComparer.OrdinalIgnoreCase);
        var chart = new AffinityChart();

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
            }
        }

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
            switchOutCleanup);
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
