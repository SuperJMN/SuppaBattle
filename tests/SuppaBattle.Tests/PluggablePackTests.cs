using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class PluggablePackTests
{
    private static readonly string PackPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "../../../../../packs/aether-circuit/pack.json"));

    [Fact]
    public void OriginalPack_LoadsRosterTechniquesAndPresentationWithoutCodeRegistration()
    {
        var pack = ContentPackLoader.LoadFile(PackPath);
        var samePackFromDirectory = ContentPackLoader.LoadDirectory(Path.GetDirectoryName(PackPath)!);

        Assert.Equal("aether-circuit", pack.Id);
        Assert.Equal(ContentPackDefinition.CurrentSchemaVersion, pack.SchemaVersion);
        Assert.Equal(pack.ContentHash, samePackFromDirectory.ContentHash);
        Assert.True(pack.Ruleset.CombatantArchetypes.Count >= 6);
        Assert.Contains(pack.Ruleset.Techniques, t => t.Id == "phase-guard");
        Assert.Contains(pack.Ruleset.Techniques, t => t.Id == "cinder-ambush");
        Assert.Contains(pack.Ruleset.Techniques, t => t.Id == "solar-lance");
        Assert.Contains(pack.Ruleset.Techniques, t => t.Id == "relay-shift");
        Assert.Contains(pack.Presentation.Animations, a => a.Id == "solar-lance");
        Assert.Contains("hazard", pack.Ruleset.GetTechnique("scatter-caltrops").AiHints.Roles);
        Assert.Equal(12m, pack.Ruleset.GetTechnique("relay-shift").AiHints.Weights["ownHasReserves"]);
        Assert.Contains(
            pack.Presentation.GetAnimation("solar-lance").Root.BattleEventSyncs(),
            sync => sync.EventKind == BattleEventKind.DamageApplied &&
                    sync.SourceId == "solar-lance" &&
                    sync.PauseMs == 70);
        var solarLanceSequence = Assert.IsType<SequenceStep>(pack.Presentation.GetAnimation("solar-lance").Root);
        Assert.Contains(solarLanceSequence.Steps, step => step is ShakeCameraStep { Target: ActorAnchor.Scene, Magnitude: 0.25m });
        Assert.Contains(solarLanceSequence.Steps, step => step is ZoomCameraStep { Target: ActorAnchor.TargetCenter, Scale: 1.08m });
        Assert.Contains(solarLanceSequence.Steps, step => step is EmitParticlesStep
        {
            ParticleAssetId: "solar-spark-particle",
            Origin: ActorAnchor.TargetCenter,
            Count: 24
        });
        var phaseGuardOverlay = Assert.IsType<ShowTokenOverlayStep>(pack.Presentation.GetAnimation("phase-guard").Root);
        Assert.Equal("phase-guarded", phaseGuardOverlay.TokenId);
        Assert.Equal("phase-guard-overlay", phaseGuardOverlay.OverlayAssetId);
    }

    [Fact]
    public void OriginalPack_passes_strict_validation_without_issues()
    {
        var pack = ContentPackLoader.LoadFile(PackPath);

        var result = ContentPackValidator.ValidateStrict(pack);

        Assert.Empty(result.Issues);
    }

    [Fact]
    public void OriginalPack_defines_every_innate_trait_its_combatants_reference()
    {
        var pack = ContentPackLoader.LoadFile(PackPath);

        var innateTraits = pack.Ruleset.CombatantArchetypes
            .Select(x => $"{x.Id}:{x.TraitsBySlot["innate"]}:{pack.Ruleset.FindTrait(x.TraitsBySlot["innate"])?.SlotId}");

        Assert.Equal(
            [
                "cinder-kit:quick-tempered:innate",
                "relay-moth:drifting:innate",
                "bulwark-seed:rooted:innate",
                "sky-glider:airborne:innate",
                "solar-hart:radiant:innate",
                "spark-imp:volatile:innate",
            ],
            innateTraits);
    }

    [Fact]
    public void OriginalPack_CanRunReferenceEquivalentMechanicsWithOriginalCombatants()
    {
        var pack = ContentPackLoader.LoadFile(PackPath);
        var rules = pack.Ruleset;
        var engine = new BattleEngine(rules, new SequenceRandomSource([99, 0]));

        var state = BattleState.Create(
            [
                rules.CreateCombatant("left-a", "left", "cinder-kit"),
                rules.CreateCombatant("left-b", "left", "relay-moth"),
                rules.CreateCombatant("right-a", "right", "bulwark-seed"),
                rules.CreateCombatant("right-b", "right", "sky-glider"),
            ],
            ["left", "right"]);

        var guarded = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "phase-guard", "left-a"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        Assert.Equal(120, guarded.State.GetCombatant("left-a").CurrentHealth);
        Assert.Contains(guarded.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "phase-guard.block");

        var ambushed = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "cinder-ambush", "right-a"),
            TurnChoice.UseTechnique("right-a", "focus-breath", "right-a"));

        Assert.Equal(160, ambushed.State.GetCombatant("right-a").CurrentHealth);
        Assert.Contains(ambushed.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "cinder-ambush.failed");

        var caltrops = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "scatter-caltrops", "right-a"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        var groundedSwitch = engine.ExecuteRound(
            caltrops.State,
            TurnChoice.UseTechnique("left-a", "focus-breath", "left-a"),
            TurnChoice.Switch("right-a", "right-b"));

        Assert.Equal(96, groundedSwitch.State.GetCombatant("right-b").CurrentHealth);

        var relaySource = rules.CreateCombatant("left-a", "left", "relay-moth").AddToken("battle-focus");
        var relayState = BattleState.Create(
            [
                relaySource,
                rules.CreateCombatant("left-b", "left", "cinder-kit"),
                rules.CreateCombatant("right-a", "right", "bulwark-seed"),
            ],
            ["left", "right"]);

        var relayed = engine.ExecuteRound(
            relayState,
            TurnChoice.UseTechnique("left-a", "relay-shift", "left-a", incomingCombatantId: "left-b"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        Assert.Equal("left-b", relayed.State.GetSide("left").ActiveCombatantId);
        Assert.True(relayed.State.GetCombatant("left-b").HasToken("battle-focus"));
    }

    [Fact]
    public void OriginalPack_SupportsChargeSkipMultiHitCriticalAndSelfDefeatFromJson()
    {
        var pack = ContentPackLoader.LoadFile(PackPath);
        var rules = pack.Ruleset;
        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        var state = BattleState.Create(
            [
                rules.CreateCombatant("left-a", "left", "solar-hart"),
                rules.CreateCombatant("right-a", "right", "bulwark-seed"),
            ],
            ["left", "right"]);

        var charging = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "solar-lance", "right-a"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        Assert.Equal("solar-lance", charging.State.GetCombatant("left-a").PendingTechniqueId);
        Assert.Equal(160, charging.State.GetCombatant("right-a").CurrentHealth);

        var immediate = engine.ExecuteRound(
            state.AddFieldToken("radiant-field"),
            TurnChoice.UseTechnique("left-a", "solar-lance", "right-a"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        Assert.True(immediate.State.GetCombatant("right-a").CurrentHealth < 160);

        var multi = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "triple-spark", "right-a"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        Assert.Equal(3, multi.Calculations.Count(c => c.SourceId == "triple-spark" && c.Kind == CalculationKind.Damage));

        var randomMulti = new BattleEngine(rules, new SequenceRandomSource([85])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "scatter-sparks", "right-a"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        Assert.Equal(5, randomMulti.Calculations.Count(c => c.SourceId == "scatter-sparks" && c.Kind == CalculationKind.Damage));

        var critical = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "precision-cut", "right-a"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        Assert.Contains(critical.Calculations, c => c.SourceId == "precision-cut" &&
                                                   c.Modifiers.Any(m => m.Label == "critical.multiplier"));

        var overload = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("left-a", "core-overload", "right-a"),
            TurnChoice.UseTechnique("right-a", "thorn-jab", "left-a"));

        Assert.Equal(0, overload.State.GetCombatant("left-a").CurrentHealth);
        Assert.Contains(overload.Messages, m => m.Kind == BattleEventKind.CombatantDefeated && m.SubjectId == "left-a");
    }
}
