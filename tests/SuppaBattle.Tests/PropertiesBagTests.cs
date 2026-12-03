using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class PropertiesBagTests
{
    [Fact]
    public void PropertyValue_preserves_number_string_and_boolean_kinds_with_typed_equality()
    {
        PropertyValue numA = 10m;
        PropertyValue numB = PropertyValue.FromNumber(10.00m);
        PropertyValue intNum = 10;
        PropertyValue textUpper = "Heavy";
        PropertyValue textLower = PropertyValue.FromString("heavy");
        PropertyValue flagTrue = true;
        PropertyValue flagFalse = PropertyValue.FromBoolean(false);
        PropertyValue defaultVal = default;

        Assert.Equal(PropertyValueKind.Number, numA.Kind);
        Assert.Equal(10m, numA.NumberValue);
        Assert.True(numA.TryGetNumber(out var n) && n == 10m);
        Assert.False(numA.TryGetString(out _));
        Assert.False(numA.TryGetBoolean(out _));
        Assert.Throws<InvalidOperationException>(() => _ = numA.StringValue);
        Assert.Throws<InvalidOperationException>(() => _ = numA.BooleanValue);

        Assert.Equal(numA, numB);
        Assert.Equal(numA, intNum);
        Assert.Equal(numA.GetHashCode(), numB.GetHashCode());

        Assert.Equal(PropertyValueKind.String, textUpper.Kind);
        Assert.Equal("Heavy", textUpper.StringValue);
        Assert.True(textUpper.TryGetString(out var s) && s == "Heavy");
        Assert.Throws<InvalidOperationException>(() => _ = textUpper.NumberValue);
        Assert.NotEqual(textUpper, textLower);
        Assert.True(textUpper.Equals(textLower, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(PropertyValueKind.Boolean, flagTrue.Kind);
        Assert.True(flagTrue.BooleanValue);
        Assert.True(flagTrue.TryGetBoolean(out var b) && b);
        Assert.Throws<InvalidOperationException>(() => _ = flagTrue.NumberValue);
        Assert.NotEqual(flagTrue, flagFalse);

        // Cross-kind values are never equal.
        Assert.NotEqual(PropertyValue.FromNumber(1m), PropertyValue.FromBoolean(true));
        Assert.NotEqual(PropertyValue.FromNumber(0m), PropertyValue.FromBoolean(false));
        Assert.NotEqual(PropertyValue.FromNumber(1m), PropertyValue.FromString("1"));

        // Default struct equals numeric 0.
        Assert.Equal(PropertyValue.FromNumber(0m), defaultVal);
        Assert.Equal(PropertyValue.FromNumber(0m).GetHashCode(), defaultVal.GetHashCode());

        Assert.Throws<ArgumentNullException>(() => PropertyValue.FromString(null!));
    }

    [Fact]
    public void BattleState_Clone_independently_copies_battle_side_combatant_and_token_properties()
    {
        var combatant = TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]);
        combatant.SetProperty("Mass", 85.5m);
        combatant.SetProperty("Stance", "grounded");
        var combatantToken = new StateToken("decoy");
        combatantToken.SetProperty("ShieldHp", 40m);
        combatant.Tokens.Add(combatantToken);

        var opponent = TestCombatant.Create("beta", "right", ["neutral"], ["jab"]);
        var state = BattleState.Create([combatant, opponent], ["left", "right"]);
        state.SetProperty("GravityLevel", 2m);
        state.SetProperty("ArenaMode", "standard");

        var side = state.GetSide("left");
        side.SetProperty("BarrierActive", true);
        var sideToken = new StateToken("ward");
        sideToken.SetProperty("LayerPower", 12m);
        side.Tokens.Add(sideToken);

        var fieldToken = new StateToken("storm");
        fieldToken.SetProperty("Intensity", 3m);
        state.FieldTokens.Add(fieldToken);

        var clone = state.Clone();

        // Case-insensitive reads work on clone.
        Assert.Equal(PropertyValue.FromNumber(2m), clone.GetProperty("gravitylevel"));
        Assert.Equal(PropertyValue.FromBoolean(true), clone.GetSide("left").GetProperty("barrieractive"));
        Assert.Equal(PropertyValue.FromNumber(85.5m), clone.GetCombatant("alpha").GetProperty("MASS"));
        Assert.Equal(PropertyValue.FromNumber(40m), clone.GetCombatant("alpha").GetToken("decoy")!.GetProperty("shieldhp"));
        Assert.Equal(PropertyValue.FromNumber(12m), clone.GetSide("left").Tokens[0].GetProperty("layerpower"));
        Assert.Equal(PropertyValue.FromNumber(3m), clone.FieldTokens[0].GetProperty("intensity"));

        // Mutate and clear every level on clone.
        clone.SetProperty("gravityLevel", 9m);
        clone.ClearProperty("arenaMode");
        clone.GetSide("left").SetProperty("barrierActive", false);
        clone.GetCombatant("alpha").SetProperty("mass", 10m);
        clone.GetCombatant("alpha").ClearProperty("stance");
        clone.GetCombatant("alpha").GetToken("decoy")!.SetProperty("shieldHp", 5m);
        clone.GetSide("left").Tokens[0].ClearProperty("layerPower");
        clone.FieldTokens[0].SetProperty("intensity", 99m);

        // Original state remains untouched.
        Assert.Equal(PropertyValue.FromNumber(2m), state.GetProperty("gravityLevel"));
        Assert.Equal(PropertyValue.FromString("standard"), state.GetProperty("arenaMode"));
        Assert.Equal(PropertyValue.FromBoolean(true), state.GetSide("left").GetProperty("barrierActive"));
        Assert.Equal(PropertyValue.FromNumber(85.5m), state.GetCombatant("alpha").GetProperty("mass"));
        Assert.Equal(PropertyValue.FromString("grounded"), state.GetCombatant("alpha").GetProperty("stance"));
        Assert.Equal(PropertyValue.FromNumber(40m), state.GetCombatant("alpha").GetToken("decoy")!.GetProperty("shieldHp"));
        Assert.Equal(PropertyValue.FromNumber(12m), state.GetSide("left").Tokens[0].GetProperty("layerPower"));
        Assert.Equal(PropertyValue.FromNumber(3m), state.FieldTokens[0].GetProperty("intensity"));
    }

    [Fact]
    public void TransferTokens_preserves_and_merges_dynamic_StateToken_properties()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("decoy", TokenScope.Combatant) { Tags = ["passable"] })
            .AddTechnique(new TechniqueDefinition("relay")
            {
                DisplayName = "Relay",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.TransferTokens(EffectPhase.AfterAction, "passable"),
                    EffectAtom.SwitchActive(EffectPhase.AfterAction),
                ],
            })
            .Build();

        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["relay", "jab"], speed: 30);
        var decoy = new StateToken("decoy");
        decoy.SetProperty("shieldHp", 35m);
        decoy.SetProperty("label", "active");
        alpha.Tokens.Add(decoy);

        var gamma = TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], speed: 20);
        var beta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10);
        var state = BattleState.Create([alpha, gamma, beta], ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "relay", "beta", incomingCombatantId: "gamma"));

        var transferred = result.State.GetCombatant("gamma").GetToken("decoy");
        Assert.NotNull(transferred);
        Assert.Equal(PropertyValue.FromNumber(35m), transferred.GetProperty("shieldHp"));
        Assert.Equal(PropertyValue.FromString("active"), transferred.GetProperty("label"));
        // Original state's token properties were not mutated.
        Assert.Equal(PropertyValue.FromNumber(35m), state.GetCombatant("alpha").GetToken("decoy")!.GetProperty("shieldHp"));
    }

    [Fact]
    public void Property_formula_checks_dynamic_state_first_falls_back_to_static_archetype_and_then_fallback()
    {
        var rules = TestRules.BasicBuilder()
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "titan",
                "Titan",
                ["neutral"],
                new Dictionary<string, int> { ["vitality"] = 200, ["force"] = 20, ["guard"] = 20, ["tempo"] = 10 },
                ["jab"],
                new Dictionary<string, string>())
            {
                Properties = new Dictionary<string, PropertyValue>
                {
                    ["mass"] = 30m,
                    ["size"] = "huge",
                    ["armored"] = true,
                },
            })
            .AddTechnique(new TechniqueDefinition("mass-crush")
            {
                DisplayName = "Mass Crush",
                CategoryId = "utility",
                Power = 0,
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.Property(ActorSelector.Target, "mass", fallback: 5m)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("non-numeric-fallback")
            {
                DisplayName = "Non-Numeric Fallback",
                CategoryId = "utility",
                Power = 0,
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.Property(
                            ActorSelector.Target,
                            "armored",
                            fallback: FormulaExpression.Constant(7m))),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.Property(
                            ActorSelector.Target,
                            "size",
                            fallback: FormulaExpression.Constant(3m))),
                ],
            })
            .AddTechnique(new TechniqueDefinition("lighten")
            {
                DisplayName = "Lighten",
                CategoryId = "utility",
                Effects = [EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.Target, "mass", FormulaExpression.Constant(12m))],
            })
            .AddTechnique(new TechniqueDefinition("restore-mass")
            {
                DisplayName = "Restore Mass",
                CategoryId = "utility",
                Effects = [EffectAtom.ClearProperty(EffectPhase.AfterAction, ActorSelector.Target, "mass")],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var attacker = TestCombatant.Create("alpha", "left", ["neutral"], ["mass-crush", "non-numeric-fallback", "lighten", "restore-mass"], speed: 40);
        var titan = rules.CreateCombatant("beta", "right", "titan");
        var state = BattleState.Create([attacker, titan], ["left", "right"]);

        // 1. Static archetype property drives damage (30).
        var r1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "mass-crush", "beta"));
        Assert.Equal(170, r1.State.GetCombatant("beta").CurrentHealth);
        Assert.Empty(r1.State.GetCombatant("beta").Properties);

        // 2. Dynamic SetProperty overrides static archetype property (12).
        var r2 = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "lighten", "beta"));
        Assert.Equal(PropertyValue.FromNumber(12m), r2.State.GetCombatant("beta").GetProperty("mass"));
        var r3 = engine.ExecuteRound(r2.State, TurnChoice.UseTechnique("alpha", "mass-crush", "beta"));
        Assert.Equal(158, r3.State.GetCombatant("beta").CurrentHealth);

        // 3. ClearProperty removes dynamic override and restores static archetype fallback (30).
        var r4 = engine.ExecuteRound(r3.State, TurnChoice.UseTechnique("alpha", "restore-mass", "beta"));
        Assert.Null(r4.State.GetCombatant("beta").GetProperty("mass"));
        var r5 = engine.ExecuteRound(r4.State, TurnChoice.UseTechnique("alpha", "mass-crush", "beta"));
        Assert.Equal(128, r5.State.GetCombatant("beta").CurrentHealth);

        // 4. Non-numeric properties (bool and string) do not coerce; they evaluate fallback (7 + 3 = 10).
        var r6 = engine.ExecuteRound(r5.State, TurnChoice.UseTechnique("alpha", "non-numeric-fallback", "beta"));
        Assert.Equal(118, r6.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Property_formula_reads_side_field_and_token_properties_with_static_token_fallback()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("decoy", TokenScope.Combatant)
            {
                Properties = new Dictionary<string, PropertyValue> { ["absorb"] = 15m },
            })
            .AddTechnique(new TechniqueDefinition("probe-scopes")
            {
                DisplayName = "Probe Scopes",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.Property(ActorSelector.TargetSide, "sideBonus", fallback: 1m)),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.Property(ActorSelector.Field, "fieldBonus", fallback: 2m)),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.Property(ActorSelector.Target, "absorb", fallback: 4m, tokenId: "decoy")),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        // Without decoy token or dynamic side/field properties: uses fallbacks 1 + 2 + 4 = 7.
        var baseState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["probe-scopes"], speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var fallbackResult = engine.ExecuteRound(baseState, TurnChoice.UseTechnique("alpha", "probe-scopes", "beta"));
        Assert.Equal(93, fallbackResult.State.GetCombatant("beta").CurrentHealth);

        // With side/field dynamic properties and decoy token (static token fallback 15): 6 + 9 + 15 = 30.
        var staticTokenState = baseState.Clone();
        staticTokenState.GetSide("right").SetProperty("sideBonus", 6m);
        staticTokenState.SetProperty("fieldBonus", 9m);
        staticTokenState.GetCombatant("beta").Tokens.Add(new StateToken("decoy"));

        var staticTokenResult = engine.ExecuteRound(staticTokenState, TurnChoice.UseTechnique("alpha", "probe-scopes", "beta"));
        Assert.Equal(70, staticTokenResult.State.GetCombatant("beta").CurrentHealth);

        // With dynamic override on decoy StateToken (25 overrides static 15): 6 + 9 + 25 = 40.
        var dynamicTokenState = staticTokenState.Clone();
        dynamicTokenState.GetCombatant("beta").GetToken("decoy")!.SetProperty("absorb", 25m);

        var dynamicTokenResult = engine.ExecuteRound(dynamicTokenState, TurnChoice.UseTechnique("alpha", "probe-scopes", "beta"));
        Assert.Equal(60, dynamicTokenResult.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void TechniqueProperty_formula_reads_numeric_technique_property_and_uses_fallback_when_absent_or_non_numeric()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("end-round-probe", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.EndRound,
                        ActorSelector.User,
                        FormulaExpression.TechniqueProperty("bonus", fallback: 3m)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("calibrated-hit")
            {
                DisplayName = "Calibrated Hit",
                CategoryId = "utility",
                Properties = new Dictionary<string, PropertyValue>
                {
                    ["bonus"] = 18m,
                    ["mode"] = "pierce",
                },
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.TechniqueProperty("bonus", fallback: 1m)),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.TechniqueProperty("mode", fallback: 2m)),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.TechniqueProperty("missingKey", fallback: 4m)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["calibrated-hit"], health: 100, speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("end-round-probe");

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "calibrated-hit", "beta"));

        // Beta takes 18 (numeric) + 2 (string fallback) + 4 (missing fallback) + 3 (endRound no-technique fallback) = 27.
        Assert.Equal(73, result.State.GetCombatant("beta").CurrentHealth);
        // Alpha takes 3 from endRound probe where Action.Technique is null.
        Assert.Equal(97, result.State.GetCombatant("alpha").CurrentHealth);
    }

    [Fact]
    public void TraitProperty_formula_and_TraitPropertyEquals_guard_read_owning_trait_properties()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("thorn-shell", "passive")
            {
                Properties = new Dictionary<string, PropertyValue>
                {
                    ["counterDamage"] = 14m,
                    ["triggerMode"] = "Contact",
                },
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.AfterHit,
                        ActorSelector.User,
                        FormulaExpression.TraitProperty("counterDamage", fallback: 1m))
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.TraitPropertyEquals("triggerMode", "contact"))),
                ],
            })
            .AddTechnique(new TechniqueDefinition("non-trait-probe")
            {
                DisplayName = "Non-Trait Probe",
                CategoryId = "utility",
                Effects =
                [
                    // Outside a trait effect, TraitProperty uses fallback and TraitPropertyEquals is false.
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.TraitProperty("counterDamage", fallback: 4m)),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.Constant(50m))
                        .When(GuardExpression.TraitPropertyEquals("triggerMode", "contact")),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab", "non-trait-probe"], health: 100, speed: 30),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "thorn-shell" }),
            ],
            ["left", "right"]);

        // Trait effect reads its own counterDamage (14) gated on triggerMode == "contact".
        var r1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));
        Assert.Equal(86, r1.State.GetCombatant("alpha").CurrentHealth);

        // Technique effect has no owning trait: uses fallback (4) and skips guarded 50 damage.
        var r2 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "non-trait-probe", "beta"));
        Assert.Equal(96, r2.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void PropertyEquals_matches_typed_values_and_dynamic_precedence()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("decoy", TokenScope.Combatant)
            {
                Properties = new Dictionary<string, PropertyValue> { ["intact"] = true },
            })
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "golem",
                "Golem",
                ["neutral"],
                new Dictionary<string, int> { ["vitality"] = 100, ["force"] = 20, ["guard"] = 20, ["tempo"] = 10 },
                ["jab"],
                new Dictionary<string, string>())
            {
                Properties = new Dictionary<string, PropertyValue>
                {
                    ["size"] = "Large",
                    ["mass"] = 50m,
                },
            })
            .AddTechnique(new TechniqueDefinition("check-size")
            {
                DisplayName = "Check Size",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(10m))
                        .When(GuardExpression.PropertyEquals(ActorSelector.Target, "size", "large")),
                ],
            })
            .AddTechnique(new TechniqueDefinition("check-mass")
            {
                DisplayName = "Check Mass",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(10m))
                        .When(GuardExpression.PropertyEquals(ActorSelector.Target, "mass", 50.00m)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("check-technique-prop")
            {
                DisplayName = "Check Technique Prop",
                CategoryId = "utility",
                Properties = new Dictionary<string, PropertyValue> { ["pierces"] = true },
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(10m))
                        .When(GuardExpression.TechniquePropertyEquals("pierces", true)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("check-token-prop")
            {
                DisplayName = "Check Token Prop",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(10m))
                        .When(GuardExpression.PropertyEquals(ActorSelector.Target, "intact", true, tokenId: "decoy")),
                ],
            })
            .Build();

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var alpha = TestCombatant.Create(
            "alpha",
            "left",
            ["neutral"],
            ["check-size", "check-mass", "check-technique-prop", "check-token-prop"],
            speed: 30);
        var golem = rules.CreateCombatant("beta", "right", "golem");
        var state = BattleState.Create([alpha, golem], ["left", "right"]);

        // Static string match is case-insensitive.
        Assert.Equal(90, engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "check-size", "beta")).State.GetCombatant("beta").CurrentHealth);
        // Numeric match compares value (50 == 50.00m).
        Assert.Equal(90, engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "check-mass", "beta")).State.GetCombatant("beta").CurrentHealth);
        // TechniquePropertyEquals matches bool.
        Assert.Equal(90, engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "check-technique-prop", "beta")).State.GetCombatant("beta").CurrentHealth);
        // Token property does not match when token is absent, matches static fallback when held.
        Assert.Equal(100, engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "check-token-prop", "beta")).State.GetCombatant("beta").CurrentHealth);

        var withDynamic = state.Clone();
        withDynamic.GetCombatant("beta").SetProperty("size", "small");
        withDynamic.GetCombatant("beta").Tokens.Add(new StateToken("decoy"));
        Assert.Equal(100, engine.ExecuteRound(withDynamic, TurnChoice.UseTechnique("alpha", "check-size", "beta")).State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(90, engine.ExecuteRound(withDynamic, TurnChoice.UseTechnique("alpha", "check-token-prop", "beta")).State.GetCombatant("beta").CurrentHealth);
    }

    public static TheoryData<string, PropertyValue> NonMatchingPropertyGuardCases() => new()
    {
        { "nonexistent", PropertyValue.FromBoolean(false) },
        { "nonexistent", PropertyValue.FromNumber(0m) },
        { "nonexistent", PropertyValue.FromString(string.Empty) },
        { "mass", PropertyValue.FromString("50") },
        { "armored", PropertyValue.FromNumber(0m) },
    };

    [Theory]
    [MemberData(nameof(NonMatchingPropertyGuardCases))]
    public void PropertyEquals_rejects_missing_properties_and_kind_mismatches(string key, PropertyValue expected)
    {
        var rules = TestRules.BasicBuilder()
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "golem",
                "Golem",
                ["neutral"],
                new Dictionary<string, int> { ["vitality"] = 100, ["force"] = 20, ["guard"] = 20, ["tempo"] = 10 },
                ["jab"],
                new Dictionary<string, string>())
            {
                Properties = new Dictionary<string, PropertyValue>
                {
                    ["mass"] = 50m,
                    ["armored"] = false,
                },
            })
            .AddTechnique(new TechniqueDefinition("probe")
            {
                DisplayName = "Probe",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(25m))
                        .When(GuardExpression.PropertyEquals(ActorSelector.Target, key, expected)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["probe"], speed: 30),
                rules.CreateCombatant("beta", "right", "golem"),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "probe", "beta"));

        Assert.Equal(100, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void SetProperty_and_ClearProperty_mutate_state_within_the_same_phase_and_ignore_null_TargetSide()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("decoy", TokenScope.Combatant))
            .AddToken(new TokenDefinition("end-round-null-target-side", TokenScope.Field)
            {
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.TargetSide, "leaked", true),
                    EffectAtom.ClearProperty(EffectPhase.EndRound, ActorSelector.TargetSide, "keepMe"),
                ],
            })
            .AddTechnique(new TechniqueDefinition("raise-decoy")
            {
                DisplayName = "Raise Decoy",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "decoy"),
                    EffectAtom.SetProperty(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        "shieldHp",
                        FormulaExpression.Divide(FormulaExpression.MaxHealth(ActorSelector.User), FormulaExpression.Constant(4m)),
                        tokenId: "decoy"),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "stance", "fortified"),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.Field, "arenaFlag", true),
                    // Immediately visible to a subsequent atom in the same phase.
                    EffectAtom.Heal(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        FormulaExpression.Property(ActorSelector.User, "shieldHp", tokenId: "decoy"))
                        .When(GuardExpression.All(
                            GuardExpression.PropertyEquals(ActorSelector.User, "stance", "fortified"),
                            GuardExpression.PropertyEquals(ActorSelector.Field, "arenaFlag", true))),
                ],
            })
            .Build();

        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["raise-decoy"], health: 100, speed: 30);
        alpha.ApplyDamage(40); // HP = 60
        var beta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10);
        var state = BattleState.Create([alpha, beta], ["left", "right"])
            .AddFieldToken("end-round-null-target-side");
        state.GetSide("left").SetProperty("keepMe", "yes");

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "raise-decoy", "beta"));

        var updatedAlpha = result.State.GetCombatant("alpha");
        Assert.Equal(PropertyValue.FromNumber(25m), updatedAlpha.GetToken("decoy")!.GetProperty("shieldHp"));
        Assert.Equal(PropertyValue.FromString("fortified"), updatedAlpha.GetProperty("stance"));
        Assert.Equal(PropertyValue.FromBoolean(true), result.State.GetProperty("arenaFlag"));
        // Same-phase heal read shieldHp (25) gated on stance == "fortified" && arenaFlag == true: 60 + 25 = 85.
        Assert.Equal(85, updatedAlpha.CurrentHealth);

        // EndRound TargetSide atoms did NOT mutate UserSide when context.Target is null.
        Assert.Null(result.State.GetSide("left").GetProperty("leaked"));
        Assert.Null(result.State.GetSide("right").GetProperty("leaked"));
        Assert.Equal(PropertyValue.FromString("yes"), result.State.GetSide("left").GetProperty("keepMe"));
    }

    [Fact]
    public void JsonPackLoader_loads_properties_on_all_five_static_definitions_and_dsl_primitives()
    {
        const string json = """
        {
          "id": "properties-pack",
          "schemaVersion": 1,
          "ruleset": {
            "id": "properties-rules",
            "affinities": [ { "id": "neutral" } ],
            "statSchema": {
              "health": "health",
              "action": "speed",
              "offenseByCategory": { "melee": "attack", "utility": "attack" },
              "defenseByCategory": { "melee": "defense", "utility": "defense" }
            },
            "statProfiles": [
              {
                "id": "heavy-build",
                "statMultipliers": { "attack": 1.1 },
                "properties": { "tier": 2, "tag": "heavy", "experimental": false }
              }
            ],
            "traitSlots": [ { "id": "passive" } ],
            "tokens": [
              {
                "id": "shell",
                "scope": "combatant",
                "properties": { "durability": 15, "material": "alloy", "intact": true }
              }
            ],
            "traits": [
              {
                "id": "fortify",
                "slotId": "passive",
                "properties": { "rank": 3, "label": "bulwark", "enabled": true },
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "heal",
                    "target": "sourceOwner",
                    "amount": { "kind": "traitProperty", "key": "rank", "fallback": 0 },
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "sourceOwnerIsTarget" },
                        { "kind": "traitPropertyEquals", "key": "label", "value": "BULWARK" }
                      ]
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "scale-strike",
                "displayName": "Scale Strike",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "properties": { "factor": 2, "channel": "kinetic", "pierce": true },
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "charged",
                    "value": true
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "lastPower",
                    "valueFormula": {
                      "kind": "property",
                      "target": "target",
                      "key": "mass",
                      "fallback": 10
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": {
                      "kind": "divide",
                      "left": { "kind": "property", "actor": "user", "key": "lastPower", "fallback": 0 },
                      "right": { "kind": "techniqueProperty", "key": "factor", "fallback": 1 }
                    },
                    "when": {
                      "kind": "all",
                      "children": [
                        { "kind": "propertyEquals", "actor": "user", "key": "charged", "value": true },
                        { "kind": "propertyEquals", "target": "target", "key": "size", "value": "colossal" },
                        { "kind": "techniquePropertyEquals", "key": "pierce", "value": true }
                      ]
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "clearProperty",
                    "target": "user",
                    "key": "charged"
                  }
                ]
              }
            ],
            "combatants": [
              {
                "id": "colossus",
                "displayName": "Colossus",
                "affinityIds": [ "neutral" ],
                "stats": { "health": 100, "attack": 20, "defense": 20, "speed": 10 },
                "techniqueIds": [ "scale-strike" ],
                "traitsBySlot": { "passive": "fortify" },
                "properties": { "mass": 40, "size": "Colossal", "armored": true }
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var validation = ContentPackValidator.ValidateStrict(pack);
        Assert.True(validation.IsValid, string.Join(Environment.NewLine, validation.Errors));

        // Verify all 5 static definitions loaded typed Properties.
        var profile = pack.Ruleset.FindStatProfile("heavy-build")!;
        Assert.Equal(PropertyValue.FromNumber(2m), profile.Properties["tier"]);
        Assert.Equal(PropertyValue.FromString("heavy"), profile.Properties["tag"]);
        Assert.Equal(PropertyValue.FromBoolean(false), profile.Properties["experimental"]);

        var token = pack.Ruleset.FindToken("shell")!;
        Assert.Equal(PropertyValue.FromNumber(15m), token.Properties["durability"]);
        Assert.Equal(PropertyValue.FromString("alloy"), token.Properties["material"]);
        Assert.Equal(PropertyValue.FromBoolean(true), token.Properties["intact"]);

        var trait = pack.Ruleset.FindTrait("fortify")!;
        Assert.Equal(PropertyValue.FromNumber(3m), trait.Properties["rank"]);
        Assert.Equal(PropertyValue.FromString("bulwark"), trait.Properties["label"]);
        Assert.Equal(PropertyValue.FromBoolean(true), trait.Properties["enabled"]);

        var technique = pack.Ruleset.GetTechnique("scale-strike");
        Assert.Equal(PropertyValue.FromNumber(2m), technique.Properties["factor"]);
        Assert.Equal(PropertyValue.FromString("kinetic"), technique.Properties["channel"]);
        Assert.Equal(PropertyValue.FromBoolean(true), technique.Properties["pierce"]);

        var archetype = pack.Ruleset.GetCombatantArchetype("colossus");
        Assert.Equal(PropertyValue.FromNumber(40m), archetype.Properties["mass"]);
        Assert.Equal(PropertyValue.FromString("Colossal"), archetype.Properties["size"]);
        Assert.Equal(PropertyValue.FromBoolean(true), archetype.Properties["armored"]);

        // Execute a real battle round using the loaded JSON DSL.
        var state = BattleState.Create(
            [
                pack.Ruleset.CreateCombatant("alpha", "left", "colossus"),
                pack.Ruleset.CreateCombatant("beta", "right", "colossus"),
            ],
            ["left", "right"]);

        var result = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "scale-strike", "beta"));

        // lastPower = 40 (from beta's static mass), factor = 2 => 40 / 2 = 20 damage;
        // fortify trait heals beta by its own traitProperty 'rank' (3) => 100 - 20 + 3 = 83; charged cleared afterward.
        Assert.Equal(83, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(PropertyValue.FromNumber(40m), result.State.GetCombatant("alpha").GetProperty("lastPower"));
        Assert.Null(result.State.GetCombatant("alpha").GetProperty("charged"));
    }

    [Fact]
    public void JsonPackLoader_normalizes_whitespace_padded_property_keys_and_rejects_padded_duplicates()
    {
        const string baseJson = """
        {
          "id": "padded-base",
          "ruleset": {
            "affinities": [ { "id": "neutral" } ],
            "techniques": [
              {
                "id": "weight-hit",
                "displayName": "Weight Hit",
                "categoryId": "utility",
                "properties": { " bonus ": 5 },
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": { "kind": "property", "actor": "target", "key": "mass", "fallback": 1 }
                  }
                ]
              }
            ],
            "combatants": [
              {
                "id": "padded",
                "stats": { "health": 100, "attack": 20, "defense": 20, "speed": 10 },
                "techniqueIds": [ "weight-hit" ],
                "properties": { " mass ": 24, " temp ": true }
              }
            ]
          }
        }
        """;

        const string patchJson = """
        {
          "id": "padded-overlay",
          "dependencies": [ { "id": "padded-base" } ],
          "ruleset": {
            "combatants": [
              {
                "id": "padded",
                "mode": "patch",
                "removeProperties": [ " temp " ]
              }
            ]
          }
        }
        """;

        var basePack = ContentPackLoader.LoadJson(baseJson);
        var overlayPack = ContentPackLoader.LoadJson(patchJson);
        var composed = ContentPackComposer.ComposeStrict("composed", basePack, overlayPack);

        var archetype = composed.Ruleset.GetCombatantArchetype("padded");
        Assert.Equal(PropertyValue.FromNumber(24m), archetype.Properties["mass"]);
        Assert.False(archetype.Properties.ContainsKey("temp"));
        Assert.Equal(PropertyValue.FromNumber(5m), composed.Ruleset.GetTechnique("weight-hit").Properties["bonus"]);

        var state = BattleState.Create(
            [
                composed.Ruleset.CreateCombatant("alpha", "left", "padded"),
                composed.Ruleset.CreateCombatant("beta", "right", "padded"),
            ],
            ["left", "right"]);

        var result = new BattleEngine(composed.Ruleset, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "weight-hit", "beta"));
        Assert.Equal(76, result.State.GetCombatant("beta").CurrentHealth);

        // Padded duplicate keys in JSON are rejected.
        const string duplicateJson = """
        {
          "id": "padded-dup",
          "ruleset": {
            "tokens": [
              { "id": "t", "scope": "combatant", "properties": { "mass": 1, " mass ": 2 } }
            ]
          }
        }
        """;
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(duplicateJson));

        // C# init normalizes padded keys and rejects blank or colliding padded keys.
        var tech = new TechniqueDefinition("trim-test")
        {
            Properties = new Dictionary<string, PropertyValue> { [" scale "] = 2m },
        };
        Assert.Equal(PropertyValue.FromNumber(2m), tech.Properties["scale"]);
        Assert.Throws<ArgumentException>(() => new TechniqueDefinition("blank-key")
        {
            Properties = new Dictionary<string, PropertyValue> { ["   "] = 1m },
        });
        Assert.Throws<ArgumentException>(() => new TechniqueDefinition("dup-key")
        {
            Properties = new Dictionary<string, PropertyValue> { ["mass"] = 1m, [" mass "] = 2m },
        });
    }

    [Fact]
    public void JsonPackLoader_ignores_stray_property_fields_on_non_property_atoms_for_backwards_compatibility()
    {
        const string json = """
        {
          "id": "legacy-extra-fields",
          "ruleset": {
            "techniques": [
              {
                "id": "legacy-hit",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": 10,
                    "key": "authoring-note",
                    "value": "ignored"
                  }
                ]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var effect = Assert.Single(pack.Ruleset.GetTechnique("legacy-hit").Effects);
        Assert.Equal(AtomKind.DealDamage, effect.Kind);
        Assert.Null(effect.PropertyKey);
        Assert.Null(effect.PropertyValue);
    }

    [Theory]
    [InlineData("""{ "id": "p", "ruleset": { "tokens": [ { "id": "t", "scope": "combatant", "properties": "bad" } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "tokens": [ { "id": "t", "scope": "combatant", "properties": { " ": 1 } } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "tokens": [ { "id": "t", "scope": "combatant", "properties": { "a": 1, "A": 2 } } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "tokens": [ { "id": "t", "scope": "combatant", "properties": { "a": null } } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "tokens": [ { "id": "t", "scope": "combatant", "properties": { "a": [1, 2] } } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "tokens": [ { "id": "t", "scope": "combatant", "properties": { "a": { "nested": true } } } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "setProperty", "target": "user", "value": 1 } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "setProperty", "target": "user", "key": "k" } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "setProperty", "target": "user", "key": "k", "value": null } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "setProperty", "target": "user", "key": "k", "value": 1, "valueFormula": 2 } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "clearProperty", "target": "user" } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "clearProperty", "target": "user", "key": "k", "value": 1 } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": { "kind": "property", "actor": "target", "target": "user", "key": "k" } } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": { "kind": "property", "actor": "target", "key": " " } } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": { "kind": "property", "actor": "target", "key": "k", "fallback": "bad" } } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": { "kind": "traitProperty", "key": " " } } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 5, "when": { "kind": "propertyEquals", "actor": "target", "key": "k", "value": null } } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 5, "when": { "kind": "propertyEquals", "actor": "target", "target": "user", "key": "k", "value": 1 } } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 5, "when": { "kind": "techniquePropertyEquals", "key": "k" } } ] } ] } }""")]
    [InlineData("""{ "id": "p", "ruleset": { "techniques": [ { "id": "x", "effects": [ { "phase": "afterAction", "kind": "dealDamage", "target": "target", "amount": 5, "when": { "kind": "traitPropertyEquals", "key": "k" } } ] } ] } }""")]
    public void JsonPackLoader_rejects_malformed_properties_and_property_dsl_expressions(string invalidJson)
    {
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(invalidJson));
    }

    [Fact]
    public void ContentPackComposer_patches_properties_preserves_unpatched_properties_and_is_order_and_staging_invariant()
    {
        const string baseJson = """
        {
          "id": "base-pack",
          "ruleset": {
            "affinities": [ { "id": "neutral" } ],
            "traitSlots": [ { "id": "passive" } ],
            "tokens": [
              {
                "id": "shell",
                "scope": "combatant",
                "properties": { "durability": 10, "obsolete": true }
              }
            ],
            "traits": [
              {
                "id": "fortify",
                "slotId": "passive",
                "properties": { "rank": 1, "legacy": "old" }
              }
            ],
            "techniques": [
              {
                "id": "jab",
                "displayName": "Jab",
                "power": 10,
                "properties": { "weightClass": "light", "bonus": 2 }
              }
            ],
            "combatants": [
              {
                "id": "runner",
                "stats": { "health": 100, "attack": 20, "defense": 20, "speed": 30 },
                "techniqueIds": [ "jab" ],
                "traitsBySlot": { "passive": "fortify" },
                "properties": { "mass": 25, "size": "small", "dropMe": true }
              }
            ]
          }
        }
        """;

        const string patchAJson = """
        {
          "id": "overlay-a",
          "dependencies": [ { "id": "base-pack" } ],
          "ruleset": {
            "tokens": [
              { "id": "shell", "mode": "patch", "properties": { "durability": 20 }, "removeProperties": [ "obsolete" ] }
            ],
            "traits": [
              { "id": "fortify", "mode": "patch", "addTags": [ "defensive" ] }
            ],
            "techniques": [
              { "id": "jab", "mode": "patch", "properties": { "bonus": 5, "channel": "kinetic" } }
            ],
            "combatants": [
              { "id": "runner", "mode": "patch", "properties": { "mass": 30 }, "removeProperties": [ "dropMe" ] }
            ]
          }
        }
        """;

        const string patchBJson = """
        {
          "id": "overlay-b",
          "dependencies": [ { "id": "overlay-a" } ],
          "ruleset": {
            "traits": [
              { "id": "fortify", "mode": "patch", "properties": { "rank": 2 }, "removeProperties": [ "legacy" ] }
            ],
            "combatants": [
              { "id": "runner", "mode": "patch", "properties": { "size": "medium" } }
            ]
          }
        }
        """;

        var basePack = ContentPackLoader.LoadJson(baseJson);
        var patchA = ContentPackLoader.LoadJson(patchAJson);
        var patchB = ContentPackLoader.LoadJson(patchBJson);

        var flat1 = ContentPackComposer.ComposeStrict("composed", basePack, patchA, patchB);
        var flat2 = ContentPackComposer.ComposeStrict("composed", patchB, basePack, patchA);
        var overlayBundle = ContentPackComposer.Compose("overlay-bundle", patchB, patchA);
        var staged1 = ContentPackComposer.ComposeStrict("composed", overlayBundle, basePack);
        var staged2 = ContentPackComposer.ComposeStrict("composed", basePack, overlayBundle);

        Assert.Equal(flat1.ContentHash, flat2.ContentHash);
        Assert.Equal(staged1.ContentHash, staged2.ContentHash);

        foreach (var composed in new[] { flat1, flat2, staged1, staged2 })
        {
            var token = composed.Ruleset.FindToken("shell")!;
            Assert.Equal(PropertyValue.FromNumber(20m), token.Properties["durability"]);
            Assert.False(token.Properties.ContainsKey("obsolete"));

            // Trait kept its existing properties across patchA (which only patched tags) and applied patchB.
            var trait = composed.Ruleset.FindTrait("fortify")!;
            Assert.Equal(PropertyValue.FromNumber(2m), trait.Properties["rank"]);
            Assert.False(trait.Properties.ContainsKey("legacy"));

            var technique = composed.Ruleset.GetTechnique("jab");
            Assert.Equal(PropertyValue.FromString("light"), technique.Properties["weightClass"]);
            Assert.Equal(PropertyValue.FromNumber(5m), technique.Properties["bonus"]);
            Assert.Equal(PropertyValue.FromString("kinetic"), technique.Properties["channel"]);

            var combatant = composed.Ruleset.GetCombatantArchetype("runner");
            Assert.Equal(PropertyValue.FromNumber(30m), combatant.Properties["mass"]);
            Assert.Equal(PropertyValue.FromString("medium"), combatant.Properties["size"]);
            Assert.False(combatant.Properties.ContainsKey("dropMe"));
        }
    }

    [Fact]
    public void ContentPackValidator_validates_property_definitions_atoms_formulas_guards_and_tokens_in_strict_and_authoring_modes()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("bad-prop-tech")
            {
                DisplayName = "Bad Prop Tech",
                CategoryId = "utility",
                Effects =
                [
                    new EffectAtom { Phase = EffectPhase.AfterAction, Kind = AtomKind.SetProperty, Target = ActorSelector.User },
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = AtomKind.SetProperty,
                        Target = ActorSelector.User,
                        PropertyKey = "k",
                        Amount = FormulaExpression.Constant(1m),
                        PropertyValue = PropertyValue.FromNumber(2m),
                    },
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = AtomKind.ClearProperty,
                        Target = ActorSelector.User,
                        PropertyKey = "k",
                        PropertyValue = PropertyValue.FromBoolean(true),
                    },
                    new EffectAtom
                    {
                        Phase = EffectPhase.AfterAction,
                        Kind = AtomKind.DealDamage,
                        Target = ActorSelector.Target,
                        Amount = FormulaExpression.Constant(5m),
                        PropertyKey = "stray",
                    },
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        new FormulaExpression
                        {
                            Kind = FormulaKind.Property,
                            Actor = ActorSelector.Target,
                            PropertyKey = " ",
                            TokenId = "ghost-token",
                            Fallback = new FormulaExpression
                            {
                                Kind = FormulaKind.TraitProperty,
                                PropertyKey = "",
                            },
                        })
                        .When(new GuardExpression
                        {
                            Kind = GuardKind.PropertyEquals,
                            Actor = ActorSelector.Target,
                            PropertyKey = "",
                            TokenId = "ghost-token-2",
                        }),
                ],
            })
            .Build();

        var pack = new ContentPackDefinition("bad-props-pack", rules, new PresentationDefinition([], [], []), "hash")
        {
            Patches = new RulesetPatchSet
            {
                Techniques =
                [
                    new TechniquePatchDefinition("bad-prop-tech")
                    {
                        Properties = new MapPatch<PropertyValue>
                        {
                            Set = new Dictionary<string, PropertyValue> { [" mass "] = 10m },
                            Delete = ["mass"],
                        },
                    },
                ],
            },
        };

        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.False(authoring.IsValid);

        // Structural property errors remain Errors in BOTH strict and authoring modes.
        foreach (var result in new[] { strict, authoring })
        {
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "malformed-patch" &&
                i.Path == "ruleset.techniques.bad-prop-tech.properties");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-key" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[0].key");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-value" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[0].value");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-value" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[1].value");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-atom" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[2].value");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-atom" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[3].key");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-key" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[4].amount.key");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-key" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[4].amount.fallback.key");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-key" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[4].guard.key");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-property-value" &&
                i.Path == "ruleset.techniques.bad-prop-tech.effects[4].guard.value");
        }

        // Cross-entity token references are errors in strict mode and warnings in authoring mode.
        Assert.Contains(strict.Issues, i =>
            i.Severity == ContentPackValidationSeverity.Error &&
            i.Code == "missing-token" &&
            i.Path == "ruleset.techniques.bad-prop-tech.effects[4].amount.tokenId");
        Assert.Contains(strict.Issues, i =>
            i.Severity == ContentPackValidationSeverity.Error &&
            i.Code == "missing-token" &&
            i.Path == "ruleset.techniques.bad-prop-tech.effects[4].guard.tokenId");
        Assert.Contains(authoring.Issues, i =>
            i.Severity == ContentPackValidationSeverity.Warning &&
            i.Code == "missing-token" &&
            i.Path == "ruleset.techniques.bad-prop-tech.effects[4].amount.tokenId");
        Assert.Contains(authoring.Issues, i =>
            i.Severity == ContentPackValidationSeverity.Warning &&
            i.Code == "missing-token" &&
            i.Path == "ruleset.techniques.bad-prop-tech.effects[4].guard.tokenId");
    }

    [Fact]
    public void Properties_support_preserves_deterministic_replay_manifest_and_consumes_zero_extra_rng()
    {
        var baselineRules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("strike")
            {
                DisplayName = "Strike",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(1.5m), "scale"),
                ],
            })
            .Build();

        var propertyRules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("strike")
            {
                DisplayName = "Strike",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Properties = new Dictionary<string, PropertyValue> { ["scale"] = 1.5m },
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.BeforeAction, ActorSelector.User, "focused", true),
                    EffectAtom.ModifyDamage(
                        EffectPhase.ModifyDamage,
                        FormulaExpression.TechniqueProperty("scale", fallback: 1m),
                        "scale")
                        .When(GuardExpression.PropertyEquals(ActorSelector.User, "focused", true)),
                ],
            })
            .Build();

        var initialState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["strike"], speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        TurnChoice[] choices =
        [
            TurnChoice.UseTechnique("alpha", "strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"),
        ];

        var baselineRng = new CountingRandomSource(42);
        var baselineResult = new BattleEngine(baselineRules, baselineRng).ExecuteRound(initialState, choices);

        var propertyRng = new CountingRandomSource(42);
        var propertyResult = new BattleEngine(propertyRules, propertyRng).ExecuteRound(initialState, choices);

        Assert.Equal(baselineRng.CallCount, propertyRng.CallCount);
        Assert.Equal(baselineResult.State.GetCombatant("beta").CurrentHealth, propertyResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(PropertyValue.FromBoolean(true), propertyResult.State.GetCombatant("alpha").GetProperty("focused"));

        var manifest = BattleReplayManifest.Capture("test-rules-v1", "content-hash-1", 42, choices, propertyResult);
        var replay = BattleReplayRunner.Run(propertyRules, initialState, manifest, "test-rules-v1", "content-hash-1");
        Assert.True(replay.MatchesManifest);
        Assert.Equal(propertyResult.State.GetCombatant("beta").CurrentHealth, replay.Result.State.GetCombatant("beta").CurrentHealth);
    }

    private sealed class CountingRandomSource(int seed) : IRandomSource
    {
        private readonly SeededRandomSource inner = new(seed);

        public int CallCount { get; private set; }

        public int Next(int maxExclusive)
        {
            CallCount++;
            return inner.Next(maxExclusive);
        }
    }
}
