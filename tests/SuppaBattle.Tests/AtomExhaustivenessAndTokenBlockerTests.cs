using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class AtomExhaustivenessAndTokenBlockerTests
{
    [Fact]
    public void Every_declared_AtomKind_is_supported_and_handled_by_BattleEngine()
    {
        var declared = Enum.GetValues<AtomKind>();
        Assert.NotEmpty(declared);

        foreach (var kind in declared)
        {
            Assert.True(BattleEngine.IsSupportedAtomKind(kind), $"AtomKind.{kind} is not marked supported by BattleEngine.");

            var rules = TestRules.BasicBuilder()
                .AddTechnique(new TechniqueDefinition("probe")
                {
                    DisplayName = "Probe",
                    CategoryId = "utility",
                    Power = 0,
                    Accuracy = 100,
                    Effects =
                    [
                        new EffectAtom
                        {
                            Phase = EffectPhase.AfterAction,
                            Kind = kind,
                            Target = ActorSelector.Target,
                            ScriptId = "probe-script",
                            ScriptHook = "probe-hook",
                        },
                    ],
                })
                .Build();

            var state = BattleState.Create(
                [
                    TestCombatant.Create("alpha", "left", ["neutral"], ["probe"], speed: 20),
                    TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 15),
                    TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                ],
                ["left", "right"]);

            var engine = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, NoOpCustomEffectRuntime.Instance);
            var result = engine.ExecuteRound(
                state,
                TurnChoice.UseTechnique("alpha", "probe", "beta", incomingCombatantId: "gamma"));

            Assert.NotNull(result);
        }

        Assert.False(BattleEngine.IsSupportedAtomKind((AtomKind)9999));
    }

    [Theory]
    [InlineData("drain")]
    [InlineData("recoil")]
    public void ContentPackLoader_rejects_removed_drain_and_recoil_atom_kinds(string removedKind)
    {
        var json = $$"""
        {
          "id": "removed-atom-pack",
          "ruleset": {
            "id": "removed-atom-rules",
            "techniques": [
              {
                "id": "legacy-strike",
                "displayName": "Legacy Strike",
                "categoryId": "melee",
                "power": 40,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "{{removedKind}}",
                    "target": "user",
                    "amount": { "kind": "constant", "value": 10 }
                  }
                ]
              }
            ]
          }
        }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));
    }

    [Fact]
    public void BattleEngine_throws_NotSupportedException_when_executing_unsupported_AtomKind()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("broken-strike")
            {
                DisplayName = "Broken Strike",
                CategoryId = "melee",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = (AtomKind)9999,
                        Target = ActorSelector.Target,
                    },
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["broken-strike"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        Assert.Throws<NotSupportedException>(() =>
            engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "broken-strike", "beta")));
    }

    [Fact]
    public void ContentPackValidator_reports_unsupported_AtomKind_as_error_in_strict_and_authoring_modes()
    {
        var unsupportedAtom = new EffectAtom
        {
            Phase = EffectPhase.AfterAction,
            Kind = (AtomKind)9999,
            Target = ActorSelector.Target,
        };

        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("bad-token", TokenScope.Combatant) { Effects = [unsupportedAtom] })
            .AddTrait(new TraitDefinition("bad-trait", "passive") { Effects = [unsupportedAtom] })
            .AddTechnique(new TechniqueDefinition("bad-technique")
            {
                DisplayName = "Bad Technique",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects = [unsupportedAtom],
            })
            .Build();

        var pack = new ContentPackDefinition("unsupported-atom-pack", rules, new PresentationDefinition([], [], []), "hash");

        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.False(authoring.IsValid);

        foreach (var result in new[] { strict, authoring })
        {
            Assert.Contains(result.Issues, issue =>
                issue.Severity == ContentPackValidationSeverity.Error &&
                issue.Code == "unsupported-atom-kind" &&
                issue.Path == "ruleset.tokens.bad-token.effects[0].kind");
            Assert.Contains(result.Issues, issue =>
                issue.Severity == ContentPackValidationSeverity.Error &&
                issue.Code == "unsupported-atom-kind" &&
                issue.Path == "ruleset.traits.bad-trait.effects[0].kind");
            Assert.Contains(result.Issues, issue =>
                issue.Severity == ContentPackValidationSeverity.Error &&
                issue.Code == "unsupported-atom-kind" &&
                issue.Path == "ruleset.techniques.bad-technique.effects[0].kind");
        }
    }

    [Fact]
    public void ContentPackValidator_rejects_chancePercent_on_BlockTokenApplication_in_strict_and_authoring_modes()
    {
        const string json = """
        {
          "id": "probabilistic-blocker-pack",
          "ruleset": {
            "id": "probabilistic-blocker-rules",
            "traitSlots": [ { "id": "passive" } ],
            "tokens": [
              {
                "id": "chance-ward",
                "scope": "side",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "targetSide",
                    "tokenTag": "affliction",
                    "chancePercent": { "kind": "constant", "value": 30 }
                  }
                ]
              }
            ],
            "traits": [
              {
                "id": "chance-trait-ward",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "sourceOwner",
                    "tokenTag": "affliction",
                    "chancePercent": { "kind": "constant", "value": 50 }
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
        Assert.False(authoring.IsValid);

        foreach (var result in new[] { strict, authoring })
        {
            Assert.Contains(result.Issues, issue =>
                issue.Severity == ContentPackValidationSeverity.Error &&
                issue.Code == "unsupported-blocker-chance" &&
                issue.Path == "ruleset.tokens.chance-ward.effects[0].chancePercent");
            Assert.Contains(result.Issues, issue =>
                issue.Severity == ContentPackValidationSeverity.Error &&
                issue.Code == "unsupported-blocker-chance" &&
                issue.Path == "ruleset.traits.chance-trait-ward.effects[0].chancePercent");
        }
    }

    [Fact]
    public void Single_side_blocker_prevents_matching_tagged_tokens_across_afterAction_afterHit_switchIn_and_endRound()
    {
        const string json = """
        {
          "id": "cross-phase-blocker-pack",
          "ruleset": {
            "id": "cross-phase-blocker-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "melee": "force", "utility": "force" },
              "defenseByCategory": { "melee": "guard", "utility": "guard" }
            },
            "damageModel": { "kind": "powerPlusStatDelta", "criticalMultiplier": 1.5 },
            "traitSlots": [ { "id": "passive" } ],
            "tokens": [
              {
                "id": "ward-barrier",
                "scope": "side",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "targetSide",
                    "tokenTag": "affliction",
                    "when": { "kind": "sourceSideIsTargetSide" }
                  }
                ]
              },
              { "id": "affliction-mark", "scope": "combatant", "tags": [ "affliction" ] },
              { "id": "harmless-note", "scope": "combatant", "tags": [ "benign" ] },
              {
                "id": "entry-snare",
                "scope": "side",
                "effects": [
                  {
                    "phase": "switchIn",
                    "kind": "applyToken",
                    "target": "incoming",
                    "tokenId": "affliction-mark",
                    "when": { "kind": "sourceSideIsTargetSide" }
                  }
                ]
              },
              {
                "id": "end-round-miasma",
                "scope": "field",
                "effects": [
                  {
                    "phase": "endRound",
                    "kind": "applyToken",
                    "target": "user",
                    "tokenId": "affliction-mark"
                  }
                ]
              }
            ],
            "traits": [
              {
                "id": "contact-afflictor",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "afterHit",
                    "kind": "applyToken",
                    "target": "user",
                    "tokenId": "affliction-mark",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              },
              {
                "id": "entry-afflictor",
                "slotId": "passive",
                "effects": [
                  {
                    "phase": "switchIn",
                    "kind": "applyToken",
                    "target": "opponentActive",
                    "tokenId": "affliction-mark",
                    "when": { "kind": "sourceOwnerIsTarget" }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "categoryId": "melee",
                "power": 10,
                "accuracy": 100
              },
              {
                "id": "apply-mark",
                "displayName": "Apply Mark",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "affliction-mark"
                  },
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "harmless-note"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var engine = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]));

        // 1. AfterAction: blocks matching tagged token, allows non-matching tagged token.
        var afterActionState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["apply-mark"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        afterActionState.GetSide("right").Tokens.Add(new StateToken("ward-barrier"));

        var afterActionResult = engine.ExecuteRound(
            afterActionState,
            TurnChoice.UseTechnique("alpha", "apply-mark", "beta"));

        Assert.False(afterActionResult.State.GetCombatant("beta").HasToken("affliction-mark"));
        Assert.True(afterActionResult.State.GetCombatant("beta").HasToken("harmless-note"));
        Assert.Contains(afterActionResult.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "beta" &&
            m.DetailId == "affliction-mark");

        // 2. AfterHit: defender's contact trait tries to afflict attacker (User); attacker's side ward blocks it.
        var afterHitState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "contact-afflictor" }),
            ],
            ["left", "right"]);
        afterHitState.GetSide("left").Tokens.Add(new StateToken("ward-barrier"));

        var afterHitResult = engine.ExecuteRound(
            afterHitState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.False(afterHitResult.State.GetCombatant("alpha").HasToken("affliction-mark"));
        Assert.Contains(afterHitResult.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "alpha" &&
            m.DetailId == "affliction-mark");

        // 3a. SwitchIn (entry hazard -> Incoming): right side ward blocks affliction on incoming reserve.
        var switchInHazardState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create("gamma", "right", ["neutral"], ["jab"], speed: 15),
            ],
            ["left", "right"]);
        switchInHazardState.GetSide("right").Tokens.Add(new StateToken("ward-barrier"));
        switchInHazardState.GetSide("right").Tokens.Add(new StateToken("entry-snare"));

        var switchInHazardResult = engine.ExecuteRound(
            switchInHazardState,
            TurnChoice.Switch("beta", "gamma"));

        Assert.False(switchInHazardResult.State.GetCombatant("gamma").HasToken("affliction-mark"));
        Assert.Contains(switchInHazardResult.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "gamma" &&
            m.DetailId == "affliction-mark");

        // 3b. SwitchIn (incoming trait -> OpponentActive): left side ward blocks affliction targeting alpha.
        var switchInOpponentState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create(
                    "gamma",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 15,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-afflictor" }),
            ],
            ["left", "right"]);
        switchInOpponentState.GetSide("left").Tokens.Add(new StateToken("ward-barrier"));

        var switchInOpponentResult = engine.ExecuteRound(
            switchInOpponentState,
            TurnChoice.Switch("beta", "gamma"));

        Assert.False(switchInOpponentResult.State.GetCombatant("alpha").HasToken("affliction-mark"));
        Assert.Contains(switchInOpponentResult.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "alpha" &&
            m.DetailId == "affliction-mark");

        // 4. EndRound: field effect applies affliction to each active combatant (context.Target is null);
        // right side ward protects beta while unprotected alpha still receives it.
        var endRoundState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("end-round-miasma");
        endRoundState.GetSide("right").Tokens.Add(new StateToken("ward-barrier"));

        var endRoundResult = engine.ExecuteRound(endRoundState);

        Assert.True(endRoundResult.State.GetCombatant("alpha").HasToken("affliction-mark"));
        Assert.False(endRoundResult.State.GetCombatant("beta").HasToken("affliction-mark"));
        Assert.Contains(endRoundResult.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "beta" &&
            m.DetailId == "affliction-mark");
    }

    [Fact]
    public void Single_field_blocker_with_recipient_affinity_guard_evaluates_against_token_recipient_across_phases()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("sky", tags: ["airborne"])
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("affliction-mark", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddToken(new TokenDefinition("ground-sanctuary", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.Target, "affliction")
                        .When(GuardExpression.Not(GuardExpression.ActorHasAffinityTag(ActorSelector.Target, "airborne"))),
                ],
            })
            .AddToken(new TokenDefinition("end-round-miasma", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.User, "affliction-mark"),
                ],
            })
            .AddTrait(new TraitDefinition("contact-afflictor", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterHit, ActorSelector.User, "affliction-mark")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTrait(new TraitDefinition("entry-afflictor", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.SwitchIn, ActorSelector.OpponentActive, "affliction-mark")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("self-afflict-strike")
            {
                DisplayName = "Self Afflict Strike",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "affliction-mark"),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // AfterAction self-inflict: grounded User hitting airborne Target must be blocked (recipient is User, grounded).
        var selfGroundedState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["self-afflict-strike"], speed: 20),
                TestCombatant.Create("beta", "right", ["sky"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("ground-sanctuary");

        var selfGroundedResult = engine.ExecuteRound(
            selfGroundedState,
            TurnChoice.UseTechnique("alpha", "self-afflict-strike", "beta"));
        Assert.False(selfGroundedResult.State.GetCombatant("alpha").HasToken("affliction-mark"));

        // AfterAction self-inflict: airborne User hitting grounded Target must NOT be blocked (recipient is User, airborne).
        var selfAirborneState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["sky"], ["self-afflict-strike"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("ground-sanctuary");

        var selfAirborneResult = engine.ExecuteRound(
            selfAirborneState,
            TurnChoice.UseTechnique("alpha", "self-afflict-strike", "beta"));
        Assert.True(selfAirborneResult.State.GetCombatant("alpha").HasToken("affliction-mark"));

        // AfterHit reaction on grounded attacker hitting airborne defender -> blocked for grounded attacker.
        var afterHitState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["sky"],
                    ["jab"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "contact-afflictor" }),
            ],
            ["left", "right"])
            .AddFieldToken("ground-sanctuary");

        var afterHitResult = engine.ExecuteRound(afterHitState, TurnChoice.UseTechnique("alpha", "jab", "beta"));
        Assert.False(afterHitResult.State.GetCombatant("alpha").HasToken("affliction-mark"));

        // SwitchIn trait from airborne incoming targeting grounded opponent -> blocked for grounded opponent.
        var switchInState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["sky"], ["jab"], speed: 10),
                TestCombatant.Create(
                    "gamma",
                    "right",
                    ["sky"],
                    ["jab"],
                    speed: 15,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-afflictor" }),
            ],
            ["left", "right"])
            .AddFieldToken("ground-sanctuary");

        var switchInResult = engine.ExecuteRound(switchInState, TurnChoice.Switch("beta", "gamma"));
        Assert.False(switchInResult.State.GetCombatant("alpha").HasToken("affliction-mark"));

        // EndRound field miasma: blocks grounded alpha, allows airborne beta.
        var endRoundState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["sky"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("ground-sanctuary")
            .AddFieldToken("end-round-miasma");

        var endRoundResult = engine.ExecuteRound(endRoundState);
        Assert.False(endRoundResult.State.GetCombatant("alpha").HasToken("affliction-mark"));
        Assert.True(endRoundResult.State.GetCombatant("beta").HasToken("affliction-mark"));
    }

    [Fact]
    public void Single_combatant_trait_blocker_protects_owner_across_phases()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddToken(new TokenDefinition("affliction-mark", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddToken(new TokenDefinition("end-round-miasma", TokenScope.Field)
            {
                Effects = [EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.User, "affliction-mark")],
            })
            .AddTrait(new TraitDefinition("single-ward", "equipment")
            {
                Effects = [EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.SourceOwner, "affliction")],
            })
            .AddTrait(new TraitDefinition("contact-afflictor", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterHit, ActorSelector.User, "affliction-mark")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTrait(new TraitDefinition("entry-afflictor", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.SwitchIn, ActorSelector.OpponentActive, "affliction-mark")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // Protected alpha hits contact-afflictor (AfterHit), receives SwitchIn affliction, and faces EndRound miasma.
        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "single-ward" }),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "contact-afflictor" }),
                TestCombatant.Create(
                    "gamma",
                    "right",
                    ["neutral"],
                    ["jab"],
                    speed: 15,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "entry-afflictor" }),
            ],
            ["left", "right"])
            .AddFieldToken("end-round-miasma");

        var round1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));
        Assert.False(round1.State.GetCombatant("alpha").HasToken("affliction-mark"));
        Assert.True(round1.State.GetCombatant("beta").HasToken("affliction-mark"));

        var round2 = engine.ExecuteRound(round1.State, TurnChoice.Switch("beta", "gamma"));
        Assert.False(round2.State.GetCombatant("alpha").HasToken("affliction-mark"));
        Assert.True(round2.State.GetCombatant("gamma").HasToken("affliction-mark"));
    }

    [Fact]
    public void Passive_BlockTokenApplication_does_not_roll_chance_or_consume_rng_during_phase_sweeps()
    {
        var baseRules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("affliction-mark", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddToken(new TokenDefinition("noisy-blocker", TokenScope.Side)
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.TargetSide, "affliction")
                        .WithChance(FormulaExpression.Constant(50)),
                    EffectAtom.BlockTokenApplication(EffectPhase.EndRound, ActorSelector.TargetSide, "affliction")
                        .WithChance(FormulaExpression.Constant(50)),
                ],
            })
            .AddTrait(new TraitDefinition("benched-noisy-blocker", "passive")
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.EndRound, ActorSelector.SourceOwner, "affliction")
                        .WithChance(FormulaExpression.Constant(50))
                        .WithTriggerWhileBenched(),
                ],
            })
            .AddTechnique(new TechniqueDefinition("apply-mark")
            {
                DisplayName = "Apply Mark",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "affliction-mark")],
            })
            .Build();

        BattleState CreateState(bool withBlockers)
        {
            var gammaTraits = withBlockers
                ? new Dictionary<string, string> { ["passive"] = "benched-noisy-blocker" }
                : new Dictionary<string, string>();
            var state = BattleState.Create(
                [
                    TestCombatant.Create("alpha", "left", ["neutral"], ["jab", "apply-mark"], speed: 20),
                    TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 15, traitsBySlot: gammaTraits),
                    TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                ],
                ["left", "right"]);

            if (withBlockers)
            {
                state.GetSide("right").Tokens.Add(new StateToken("noisy-blocker"));
            }

            return state;
        }

        var baselineRandom = new CountingRandomSource(99);
        var baselineResult = new BattleEngine(baseRules, baselineRandom).ExecuteRound(
            CreateState(withBlockers: false),
            TurnChoice.UseTechnique("alpha", "jab", "beta"));

        var blockerRandom = new CountingRandomSource(99);
        var blockerResult = new BattleEngine(baseRules, blockerRandom).ExecuteRound(
            CreateState(withBlockers: true),
            TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(baselineRandom.CallCount, blockerRandom.CallCount);
        Assert.DoesNotContain(blockerResult.Messages, m => m.Kind == BattleEventKind.ChanceFailed);
        Assert.Equal(baselineResult.State.GetCombatant("beta").CurrentHealth, blockerResult.State.GetCombatant("beta").CurrentHealth);

        // Verify the same skipped blocker still blocks a matching tagged token when applied.
        var blockResult = new BattleEngine(baseRules, blockerRandom).ExecuteRound(
            blockerResult.State,
            TurnChoice.UseTechnique("alpha", "apply-mark", "beta"));

        Assert.False(blockResult.State.GetCombatant("beta").HasToken("affliction-mark"));
        Assert.Contains(blockResult.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "beta" &&
            m.DetailId == "affliction-mark");
        Assert.DoesNotContain(blockResult.Messages, m => m.Kind == BattleEventKind.ChanceFailed);
    }

    [Fact]
    public void Side_scoped_token_application_rebinds_Target_to_side_active_combatant_for_recipient_guards()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("sky", tags: ["airborne"])
            .AddToken(new TokenDefinition("side-hazard", TokenScope.Side) { Tags = ["hazard"] })
            .AddToken(new TokenDefinition("grounded-hazard-ward", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.TargetSide, "hazard")
                        .When(GuardExpression.Not(GuardExpression.ActorHasAffinityTag(ActorSelector.Target, "airborne"))),
                ],
            })
            .AddToken(new TokenDefinition("end-round-hazard-setter", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.UserSide, "side-hazard"),
                ],
            })
            .Build();

        // In EndRound, context.Target starts null; rebinding Target to the side's active combatant lets
        // ActorHasAffinityTag(Target, "airborne") block grounded left's side hazard while allowing airborne right's.
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["sky"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("grounded-hazard-ward")
            .AddFieldToken("end-round-hazard-setter");

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(state);

        Assert.False(result.State.GetSide("left").HasToken("side-hazard"));
        Assert.True(result.State.GetSide("right").HasToken("side-hazard"));
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "alpha" &&
            m.DetailId == "side-hazard");
    }

    [Fact]
    public void BlockTargetMatches_matches_combatants_strictly_and_allows_side_fallback_only_for_side_tokens()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("affliction-mark", TokenScope.Combatant) { Tags = ["affliction"] })
            .AddToken(new TokenDefinition("side-hazard", TokenScope.Side) { Tags = ["hazard"] })
            .AddToken(new TokenDefinition("user-only-blocker", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.User, "affliction"),
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.User, "hazard"),
                ],
            })
            .AddToken(new TokenDefinition("side-hazard-ward", TokenScope.Side)
            {
                Effects =
                [
                    EffectAtom.BlockTokenApplication(EffectPhase.AfterAction, ActorSelector.TargetSide, "hazard")
                        .When(GuardExpression.SourceSideIsTargetSide()),
                ],
            })
            .AddToken(new TokenDefinition("end-round-hazard-setter", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.EndRound, ActorSelector.UserSide, "side-hazard"),
                ],
            })
            .AddTrait(new TraitDefinition("exit-afflictor", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.SwitchOut, ActorSelector.Incoming, "affliction-mark"),
                ],
            })
            .AddTechnique(new TechniqueDefinition("place-own-hazard")
            {
                DisplayName = "Place Own Hazard",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.UserSide, "side-hazard"),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // 1. Combatant-scoped token on incoming ally gamma (same side as outgoing User alpha):
        // a blocker targeting ActorSelector.User (alpha) must NOT block gamma's combatant token.
        var switchOutState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    speed: 20,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "exit-afflictor" }),
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 15),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("user-only-blocker");

        var switchOutResult = engine.ExecuteRound(switchOutState, TurnChoice.Switch("alpha", "gamma"));
        Assert.True(switchOutResult.State.GetCombatant("gamma").HasToken("affliction-mark"));

        // 2. Side-scoped token on UserSide (left): actor selector ActorSelector.User (alpha, side left)
        // DOES fall back to matching target.SideId for side-scoped token applications.
        var sideTokenState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["place-own-hazard"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("user-only-blocker");

        var sideTokenResult = engine.ExecuteRound(
            sideTokenState,
            TurnChoice.UseTechnique("alpha", "place-own-hazard", "alpha"));
        Assert.False(sideTokenResult.State.GetSide("left").HasToken("side-hazard"));
        Assert.Contains(sideTokenResult.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.DetailId == "side-hazard");

        // 3. Side-scoped token applied during EndRound (context.Target is null): side ward with
        // TargetSide + SourceSideIsTargetSide blocks left while unprotected right receives it.
        var endRoundSideState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("end-round-hazard-setter");
        endRoundSideState.GetSide("left").Tokens.Add(new StateToken("side-hazard-ward"));

        var endRoundSideResult = engine.ExecuteRound(endRoundSideState);
        Assert.False(endRoundSideResult.State.GetSide("left").HasToken("side-hazard"));
        Assert.True(endRoundSideResult.State.GetSide("right").HasToken("side-hazard"));
    }

    private sealed class CountingRandomSource(int fixedValue) : IRandomSource
    {
        public int CallCount { get; private set; }

        public int Next(int maxExclusive)
        {
            CallCount++;
            return maxExclusive <= 0 ? 0 : Math.Min(fixedValue, maxExclusive - 1);
        }
    }
}
