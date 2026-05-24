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

        var ruleset = ComposeRuleset(id, packs.Select(x => x.Ruleset));
        var presentation = ComposePresentation(packs.Select(x => x.Presentation));
        presentation.Validate();

        return new ContentPackDefinition(id, ruleset, presentation, ComputeHash(id, packs));
    }

    public static ContentPackDefinition ComposeStrict(string id, params ContentPackDefinition[] packs)
    {
        var composed = Compose(id, packs);
        ContentPackValidator.ValidateStrict(composed).ThrowIfInvalid();
        return composed;
    }

    private static RulesetDefinition ComposeRuleset(string id, IEnumerable<RulesetDefinition> rulesets)
    {
        var ordered = rulesets.ToArray();
        var baseRuleset = ordered.FirstOrDefault() ?? new RulesetDefinition(id);
        var affinities = new Dictionary<string, AffinityDefinition>(StringComparer.OrdinalIgnoreCase);
        var tokens = new Dictionary<string, TokenDefinition>(StringComparer.OrdinalIgnoreCase);
        var traitSlots = new Dictionary<string, TraitSlotDefinition>(StringComparer.OrdinalIgnoreCase);
        var traits = new Dictionary<string, TraitDefinition>(StringComparer.OrdinalIgnoreCase);
        var techniques = new Dictionary<string, TechniqueDefinition>(StringComparer.OrdinalIgnoreCase);
        var combatants = new Dictionary<string, CombatantArchetypeDefinition>(StringComparer.OrdinalIgnoreCase);
        var statProfiles = new Dictionary<string, StatProfileDefinition>(StringComparer.OrdinalIgnoreCase);
        var chart = new AffinityChart();
        var resourceExhaustion = ordered
            .LastOrDefault(ruleset => ruleset.ResourceExhaustion.FallbackTechniqueId is not null)
            ?.ResourceExhaustion ?? baseRuleset.ResourceExhaustion;

        foreach (var ruleset in ordered)
        {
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
            baseRuleset.StatSchema,
            baseRuleset.DamageModel,
            baseRuleset.StatDerivation,
            statProfiles.Values.ToArray(),
            traitSlots.Values.ToArray(),
            tokens.Values.ToArray(),
            traits.Values.ToArray(),
            techniques.Values.ToArray(),
            combatants.Values.ToArray(),
            resourceExhaustion);
    }

    private static PresentationDefinition ComposePresentation(IEnumerable<PresentationDefinition> presentations)
    {
        var animations = new Dictionary<string, AnimationDefinition>(StringComparer.OrdinalIgnoreCase);
        var assets = new Dictionary<string, AssetDefinition>(StringComparer.OrdinalIgnoreCase);
        var visualAttachments = new Dictionary<string, VisualAttachmentDefinition>(StringComparer.OrdinalIgnoreCase);
        var affinityStyles = new Dictionary<string, AffinityStyleDefinition>(StringComparer.OrdinalIgnoreCase);
        TechniqueResourceStyleDefinition? techniqueResourceStyle = null;
        string? battleThemeAssetId = null;
        string? battleBackgroundAssetId = null;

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

            foreach (var attachment in presentation.VisualAttachments)
            {
                visualAttachments[attachment.Id] = attachment;
            }

            foreach (var style in presentation.AffinityStyles)
            {
                affinityStyles[style.AffinityId] = style;
            }

            if (presentation.TechniqueResourceStyle is not null)
            {
                techniqueResourceStyle = presentation.TechniqueResourceStyle;
            }

            if (!string.IsNullOrWhiteSpace(presentation.BattleThemeAssetId))
            {
                battleThemeAssetId = presentation.BattleThemeAssetId;
            }

            if (!string.IsNullOrWhiteSpace(presentation.BattleBackgroundAssetId))
            {
                battleBackgroundAssetId = presentation.BattleBackgroundAssetId;
            }
        }

        return new PresentationDefinition(
            animations.Values.ToArray(),
            assets.Values.ToArray(),
            visualAttachments.Values.ToArray(),
            battleThemeAssetId,
            battleBackgroundAssetId,
            affinityStyles.Values.ToArray(),
            techniqueResourceStyle);
    }

    private static string ComputeHash(string id, IReadOnlyCollection<ContentPackDefinition> packs)
    {
        var input = string.Join('\n', packs.Select(x => x.ContentHash).Prepend(id));
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
