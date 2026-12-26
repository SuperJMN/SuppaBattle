using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class FormulaExpressionExpansionTests
{
    [Fact]
    public void Arithmetic_and_math_formulas_compute_add_subtract_multiply_min_clamp_floor_and_ceiling()
    {
        // ((10 + 5) - 3) * 2 = 24 -> Min(24, 19.6) = 19.6 -> Floor = 19
        var floorExpr = FormulaExpression.Floor(
            FormulaExpression.Min(
                FormulaExpression.Multiply(
                    FormulaExpression.Subtract(
                        FormulaExpression.Add(FormulaExpression.Constant(10m), FormulaExpression.Constant(5m)),
                        FormulaExpression.Constant(3m)),
                    FormulaExpression.Constant(2m)),
                FormulaExpression.Constant(19.6m)));

        // Ceiling(4.2) = 5; Clamp(5, 8, 20) = 8; Clamp(25, 8, 20) = 20; Clamp(14, 8, 20) = 14
        var clampLow = FormulaExpression.Clamp(
            FormulaExpression.Ceiling(FormulaExpression.Constant(4.2m)),
            FormulaExpression.Constant(8m),
            FormulaExpression.Constant(20m));
        var clampHigh = FormulaExpression.Clamp(
            FormulaExpression.Constant(25m),
            FormulaExpression.Constant(8m),
            FormulaExpression.Constant(20m));
        var clampMid = FormulaExpression.Clamp(
            FormulaExpression.Constant(14m),
            FormulaExpression.Constant(8m),
            FormulaExpression.Constant(20m));

        // Negative Floor/Ceiling: Floor(-2.2) = -3, Ceiling(-2.2) = -2 -> -2 - (-3) = 1 -> * 7 = 7
        var negativeRounding = FormulaExpression.Multiply(
            FormulaExpression.Subtract(
                FormulaExpression.Ceiling(FormulaExpression.Constant(-2.2m)),
                FormulaExpression.Floor(FormulaExpression.Constant(-2.2m))),
            FormulaExpression.Constant(7m));

        // Dynamic inverted bounds in Clamp (min=20, max=12) should not throw and should respect upper ceiling 12.
        var dynamicInvertedClamp = FormulaExpression.Clamp(
            FormulaExpression.Constant(15m),
            FormulaExpression.Add(FormulaExpression.Constant(10m), FormulaExpression.Constant(10m)),
            FormulaExpression.Add(FormulaExpression.Constant(6m), FormulaExpression.Constant(6m)));

        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("math-probe")
            {
                DisplayName = "Math Probe",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "floorResult", floorExpr),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "clampLow", clampLow),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "clampHigh", clampHigh),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "clampMid", clampMid),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "negRound", negativeRounding),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "invClamp", dynamicInvertedClamp),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["math-probe"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "math-probe", "beta"));

        var alpha = result.State.GetCombatant("alpha");
        Assert.Equal(PropertyValue.FromNumber(19m), alpha.GetProperty("floorResult"));
        Assert.Equal(PropertyValue.FromNumber(8m), alpha.GetProperty("clampLow"));
        Assert.Equal(PropertyValue.FromNumber(20m), alpha.GetProperty("clampHigh"));
        Assert.Equal(PropertyValue.FromNumber(14m), alpha.GetProperty("clampMid"));
        Assert.Equal(PropertyValue.FromNumber(7m), alpha.GetProperty("negRound"));
        Assert.Equal(PropertyValue.FromNumber(12m), alpha.GetProperty("invClamp"));
    }

    [Fact]
    public void Formula_arithmetic_and_engine_casts_saturate_without_overflow_on_extreme_values()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("extreme-math")
            {
                DisplayName = "Extreme Math",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ModifyDamage(
                        EffectPhase.ModifyDamage,
                        FormulaExpression.Multiply(
                            FormulaExpression.Constant(decimal.MaxValue),
                            FormulaExpression.Constant(2m)),
                        "huge-scale"),
                    EffectAtom.SetProperty(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        "addOverflow",
                        FormulaExpression.Add(
                            FormulaExpression.Constant(decimal.MaxValue),
                            FormulaExpression.Constant(decimal.MaxValue))),
                    EffectAtom.SetProperty(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        "subOverflow",
                        FormulaExpression.Subtract(
                            FormulaExpression.Constant(decimal.MinValue),
                            FormulaExpression.Constant(decimal.MaxValue))),
                    EffectAtom.SetProperty(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        "powOverflow",
                        FormulaExpression.Pow(
                            FormulaExpression.Constant(10m),
                            FormulaExpression.Constant(40m))),
                    EffectAtom.SetProperty(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        "powNan",
                        FormulaExpression.Pow(
                            FormulaExpression.Constant(-4m),
                            FormulaExpression.Constant(0.5m))),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["extreme-math"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "extreme-math", "beta"));

        Assert.True(result.State.GetCombatant("beta").IsDefeated);
        var alpha = result.State.GetCombatant("alpha");
        Assert.Equal(PropertyValue.FromNumber(decimal.MaxValue), alpha.GetProperty("addOverflow"));
        Assert.Equal(PropertyValue.FromNumber(decimal.MinValue), alpha.GetProperty("subOverflow"));
        Assert.Equal(PropertyValue.FromNumber(decimal.MaxValue), alpha.GetProperty("powOverflow"));
        Assert.Equal(PropertyValue.FromNumber(0m), alpha.GetProperty("powNan"));
    }

    [Fact]
    public void Saturated_ModifyStatStage_and_SetHitCount_do_not_wrap_or_loop_indefinitely()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("stone")
            .AddAffinity("void")
            .SetAffinity("stone", "void", 0m)
            .AddTechnique(new TechniqueDefinition("extreme-stage-and-hits")
            {
                DisplayName = "Extreme Stage And Hits",
                CategoryId = "melee",
                AffinityId = "stone",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetHitCount(
                        EffectPhase.DetermineHitCount,
                        FormulaExpression.Multiply(
                            FormulaExpression.Constant(100_000m),
                            FormulaExpression.Constant(100_000m))),
                    EffectAtom.ModifyStatStage(
                        EffectPhase.AfterAction,
                        ActorSelector.User,
                        "force",
                        FormulaExpression.Multiply(
                            FormulaExpression.Constant(1_000_000m),
                            FormulaExpression.Constant(1_000_000m))),
                    EffectAtom.ModifyStatStage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        "guard",
                        FormulaExpression.Multiply(
                            FormulaExpression.Constant(-1_000_000m),
                            FormulaExpression.Constant(1_000_000m))),
                ],
            })
            .Build();

        var alpha = new CombatantState(
            "alpha",
            "alpha",
            "Alpha",
            "left",
            ["neutral"],
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["vitality"] = 100,
                ["force"] = 20,
                ["guard"] = 20,
                ["tempo"] = 20,
            },
            100,
            ["extreme-stage-and-hits"],
            new Dictionary<string, string>(),
            StatStages: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["force"] = 1 });

        var beta = new CombatantState(
            "beta",
            "beta",
            "Beta",
            "right",
            ["void"],
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["vitality"] = 100,
                ["force"] = 20,
                ["guard"] = 20,
                ["tempo"] = 10,
            },
            100,
            ["jab"],
            new Dictionary<string, string>(),
            StatStages: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["guard"] = -1 });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ExecuteRound(
                BattleState.Create([alpha, beta], ["left", "right"]),
                TurnChoice.UseTechnique("alpha", "extreme-stage-and-hits", "beta"));

        // Starting at +1 with overflowing positive delta saturates to +6 (delta +5), never wraps to -6.
        Assert.Equal(6, result.State.GetCombatant("alpha").GetStatStage("force"));
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.StatStageChanged &&
            m.SubjectId == "alpha" &&
            m.DetailId == "force" &&
            m.Value == 5);

        // Starting at -1 with overflowing negative delta saturates to -6 (delta -5), never wraps to +6.
        Assert.Equal(-6, result.State.GetCombatant("beta").GetStatStage("guard"));
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.StatStageChanged &&
            m.SubjectId == "beta" &&
            m.DetailId == "guard" &&
            m.Value == -5);

        // Overflowing SetHitCount against 0-damage immune target terminates at the defensive 100-hit engine safety cap.
        Assert.Equal(100, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(100, result.Calculations.Count);
    }

    [Fact]
    public void AfterHit_SetHitCount_still_updates_remaining_hits_during_multi_hit_loop()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("adaptive-flurry")
            {
                DisplayName = "Adaptive Flurry",
                CategoryId = "melee",
                Power = 10,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetHitCount(EffectPhase.DetermineHitCount, FormulaExpression.Constant(5m)),
                    EffectAtom.SetHitCount(EffectPhase.AfterHit, FormulaExpression.Constant(1m))
                        .When(GuardExpression.ActorHealthAtOrBelowFraction(ActorSelector.Target, 9, 10)),
                ],
            })
            .Build();

        // Each hit deals 10 + 20 - 20 = 10 damage. After hit 1, target HP drops from 100 to 90 (<= 9/10),
        // triggering AfterHit SetHitCount(1) so the multi-hit stops at 1 hit instead of 5.
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["adaptive-flurry"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "adaptive-flurry", "beta"));

        Assert.Single(result.Calculations);
        Assert.Equal(90, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void CurrentHealth_and_MissingHealth_formulas_track_live_combatant_health()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("chip")
            {
                DisplayName = "Chip",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(35m)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("vendetta")
            {
                DisplayName = "Vendetta",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "ownCur", FormulaExpression.CurrentHealth(ActorSelector.User)),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "ownMiss", FormulaExpression.MissingHealth(ActorSelector.User)),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.MissingHealth(ActorSelector.User)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["vendetta"], health: 120, speed: 10),
                TestCombatant.Create("beta", "right", ["neutral"], ["chip"], health: 120, speed: 20),
            ],
            ["left", "right"]);

        // Beta goes first and deals 35 to Alpha (120 -> 85). Alpha then deals MissingHealth(User) = 35 to Beta.
        var result = new BattleEngine(rules, new SequenceRandomSource([0, 0]))
            .ExecuteRound(
                state,
                TurnChoice.UseTechnique("alpha", "vendetta", "beta"),
                TurnChoice.UseTechnique("beta", "chip", "alpha"));

        var alpha = result.State.GetCombatant("alpha");
        var beta = result.State.GetCombatant("beta");
        Assert.Equal(85, alpha.CurrentHealth);
        Assert.Equal(PropertyValue.FromNumber(85m), alpha.GetProperty("ownCur"));
        Assert.Equal(PropertyValue.FromNumber(35m), alpha.GetProperty("ownMiss"));
        Assert.Equal(85, beta.CurrentHealth);
    }

    [Fact]
    public void Level_formula_deals_fixed_level_damage_from_damage_model_stat_derivation_and_default_level()
    {
        var fixedLevelStrike = new TechniqueDefinition("level-toss")
        {
            DisplayName = "Level Toss",
            CategoryId = "utility",
            Power = 0,
            Accuracy = 100,
            Effects =
            [
                EffectAtom.DealDamage(
                    EffectPhase.AfterAction,
                    ActorSelector.Target,
                    FormulaExpression.Level(ActorSelector.User))
                    .When(GuardExpression.ActionHit()),
            ],
        };

        // Case 1: DamageModel.LevelStatId configured and present on combatant.
        var levelRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.LevelScaled(defaultLevel: 50, levelStatId: "level"))
            .AddTechnique(fixedLevelStrike)
            .Build();

        var alpha37 = new CombatantState(
            "alpha",
            "alpha",
            "Alpha",
            "left",
            ["neutral"],
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["vitality"] = 200,
                ["force"] = 30,
                ["guard"] = 30,
                ["tempo"] = 20,
                ["level"] = 37,
            },
            200,
            ["level-toss"],
            new Dictionary<string, string>());
        var beta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, speed: 10);

        var res1 = new BattleEngine(levelRules, new SequenceRandomSource([0]))
            .ExecuteRound(BattleState.Create([alpha37, beta], ["left", "right"]), TurnChoice.UseTechnique("alpha", "level-toss", "beta"));
        Assert.Equal(163, res1.State.GetCombatant("beta").CurrentHealth);

        // Case 2: StatDerivation.LevelStatId used via preset when DamageModel.LevelStatId is null.
        var derivedRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta())
            .WithStatDerivation(StatDerivationDefinition.Scaled("rank", defaultLevel: 42))
            .AddTechnique(fixedLevelStrike)
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "striker",
                "Striker",
                ["neutral"],
                new Dictionary<string, int> { ["vitality"] = 100, ["force"] = 20, ["guard"] = 20, ["tempo"] = 20 },
                ["level-toss"],
                new Dictionary<string, string>())
            {
                BaseStats = new Dictionary<string, int> { ["vitality"] = 80, ["force"] = 60, ["guard"] = 60, ["tempo"] = 60 },
                Presets = [new CombatantPresetDefinition("p1", "P1", ["level-toss"]) { Level = 64 }],
            })
            .Build();

        var presetAlpha = derivedRules.CreateCombatant("alpha", "left", "striker", "p1");
        var res2 = new BattleEngine(derivedRules, new SequenceRandomSource([0]))
            .ExecuteRound(BattleState.Create([presetAlpha, beta], ["left", "right"]), TurnChoice.UseTechnique("alpha", "level-toss", "beta"));
        Assert.Equal(136, res2.State.GetCombatant("beta").CurrentHealth);

        // Case 3: No level stat on combatant -> falls back to DamageModel.DefaultLevel.
        var defaultLevelRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.LevelScaled(defaultLevel: 28, levelStatId: "level"))
            .AddTechnique(fixedLevelStrike)
            .Build();

        var alphaNoLevel = TestCombatant.Create("alpha", "left", ["neutral"], ["level-toss"], health: 200, speed: 20);
        var res3 = new BattleEngine(defaultLevelRules, new SequenceRandomSource([0]))
            .ExecuteRound(BattleState.Create([alphaNoLevel, beta], ["left", "right"]), TurnChoice.UseTechnique("alpha", "level-toss", "beta"));
        Assert.Equal(172, res3.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Stat_formula_reads_effective_or_raw_stat_and_drives_speed_ratio_scaling()
    {
        // Speed-ratio scaling: Clamp(Floor(25 * (Target.effectiveTempo / User.effectiveTempo) + 1), 1, 150)
        var speedRatioDamage = FormulaExpression.Clamp(
            FormulaExpression.Floor(
                FormulaExpression.Add(
                    FormulaExpression.Multiply(
                        FormulaExpression.Constant(25m),
                        FormulaExpression.Divide(
                            FormulaExpression.Stat(ActorSelector.Target, "tempo", effective: true),
                            FormulaExpression.Stat(ActorSelector.User, "tempo", effective: true))),
                    FormulaExpression.Constant(1m))),
            FormulaExpression.Constant(1m),
            FormulaExpression.Constant(150m));

        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("tempo-ratio-strike")
            {
                DisplayName = "Tempo Ratio Strike",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "targetEffTempo", FormulaExpression.Stat(ActorSelector.Target, "tempo", effective: true)),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "targetRawTempo", FormulaExpression.Stat(ActorSelector.Target, "tempo", effective: false)),
                    EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, speedRatioDamage)
                        .When(GuardExpression.ActionHit()),
                ],
            })
            .Build();

        // Target has base tempo 60 with +2 stage -> effective tempo = 60 * 4 / 2 = 120.
        // User has tempo 30 -> 25 * (120 / 30) + 1 = 101 damage.
        var slowUser = TestCombatant.Create("slow", "left", ["neutral"], ["tempo-ratio-strike"], health: 200, speed: 30);
        var fastTarget = new CombatantState(
            "fast",
            "fast",
            "Fast",
            "right",
            ["neutral"],
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["vitality"] = 200,
                ["force"] = 20,
                ["guard"] = 20,
                ["tempo"] = 60,
            },
            200,
            ["jab"],
            new Dictionary<string, string>(),
            StatStages: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["tempo"] = 2 });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ExecuteRound(
                BattleState.Create([slowUser, fastTarget], ["left", "right"]),
                TurnChoice.UseTechnique("slow", "tempo-ratio-strike", "fast"));

        var userAfter = result.State.GetCombatant("slow");
        var targetAfter = result.State.GetCombatant("fast");
        Assert.Equal(PropertyValue.FromNumber(120m), userAfter.GetProperty("targetEffTempo"));
        Assert.Equal(PropertyValue.FromNumber(60m), userAfter.GetProperty("targetRawTempo"));
        Assert.Equal(99, targetAfter.CurrentHealth);

        // Very fast target (tempo 300 vs 30 -> 25 * 10 + 1 = 251) clamps cleanly at 150.
        var hyperTarget = TestCombatant.Create("hyper", "right", ["neutral"], ["jab"], health: 200, speed: 300);
        var clampedResult = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ExecuteRound(
                BattleState.Create([slowUser, hyperTarget], ["left", "right"]),
                TurnChoice.UseTechnique("slow", "tempo-ratio-strike", "hyper"));
        Assert.Equal(50, clampedResult.State.GetCombatant("hyper").CurrentHealth);
    }

    [Fact]
    public void StatStage_StatStageSum_and_BasePower_formulas_drive_stage_sum_damage_scaling()
    {
        // BasePower = 20; ModifyDamage multiplies by (BasePower + 20 * StatStageSum(User, positiveOnly: true)) / BasePower
        var stageScalingFactor = FormulaExpression.Divide(
            FormulaExpression.Add(
                FormulaExpression.BasePower(),
                FormulaExpression.Multiply(
                    FormulaExpression.Constant(20m),
                    FormulaExpression.StatStageSum(ActorSelector.User, positiveOnly: true))),
            FormulaExpression.BasePower());

        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("stored-surge")
            {
                DisplayName = "Stored Surge",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, stageScalingFactor, "stage-sum-scale"),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "forceStage", FormulaExpression.StatStage(ActorSelector.User, "force")),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "accStage", FormulaExpression.StatStage(ActorSelector.User, "accuracy")),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "sumAll", FormulaExpression.StatStageSum(ActorSelector.User)),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "sumPos", FormulaExpression.StatStageSum(ActorSelector.User, positiveOnly: true)),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "sumNeg", FormulaExpression.StatStageSum(ActorSelector.User, negativeOnly: true)),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "basePow", FormulaExpression.BasePower()),
                ],
            })
            .Build();

        // User stages: force +2, tempo +1, accuracy +1, guard -2 => sumPos = 4, sumNeg = -2, sumAll = 2.
        // Effective force = 20 * (2 + 2) / 2 = 40; target guard = 20.
        // Base damage (powerPlusStatDelta): 20 + 40 - 20 = 40.
        // Stage scaling factor: (20 + 20 * 4) / 20 = 5 => final damage = 40 * 5 = 200.
        var boostedUser = new CombatantState(
            "alpha",
            "alpha",
            "Alpha",
            "left",
            ["neutral"],
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["vitality"] = 200,
                ["force"] = 20,
                ["guard"] = 20,
                ["tempo"] = 20,
            },
            200,
            ["stored-surge"],
            new Dictionary<string, string>(),
            StatStages: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["force"] = 2,
                ["tempo"] = 1,
                ["accuracy"] = 1,
                ["guard"] = -2,
            });
        var target = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 300, force: 20, guard: 20, speed: 10);

        var result = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ExecuteRound(
                BattleState.Create([boostedUser, target], ["left", "right"]),
                TurnChoice.UseTechnique("alpha", "stored-surge", "beta"));

        var alpha = result.State.GetCombatant("alpha");
        Assert.Equal(100, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(PropertyValue.FromNumber(2m), alpha.GetProperty("forceStage"));
        Assert.Equal(PropertyValue.FromNumber(1m), alpha.GetProperty("accStage"));
        Assert.Equal(PropertyValue.FromNumber(2m), alpha.GetProperty("sumAll"));
        Assert.Equal(PropertyValue.FromNumber(4m), alpha.GetProperty("sumPos"));
        Assert.Equal(PropertyValue.FromNumber(-2m), alpha.GetProperty("sumNeg"));
        Assert.Equal(PropertyValue.FromNumber(20m), alpha.GetProperty("basePow"));
    }

    [Fact]
    public void AffinityMultiplier_formula_drives_affinity_scaled_switch_in_hazard_damage()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("stone")
            .AddAffinity("aero")
            .AddAffinity("flame")
            .AddAffinity("iron")
            .AddAffinity("void")
            .SetAffinity("stone", "aero", 2m)
            .SetAffinity("stone", "flame", 2m)
            .SetAffinity("stone", "iron", 0.5m)
            .SetAffinity("stone", "void", 0m)
            .AddToken(new TokenDefinition("jagged-stones", TokenScope.Side)
            {
                MaxStacks = 1,
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.SwitchIn,
                        ActorSelector.Incoming,
                        FormulaExpression.Floor(
                            FormulaExpression.Multiply(
                                FormulaExpression.Divide(
                                    FormulaExpression.MaxHealth(ActorSelector.Incoming),
                                    FormulaExpression.Constant(8m)),
                                FormulaExpression.AffinityMultiplier("stone", ActorSelector.Incoming))))
                        .When(GuardExpression.SourceSideIsTargetSide()),
                ],
            })
            .Build();

        // MaxHealth = 160 => base 1/8 = 20:
        // neutral (1x) = 20, aero (2x) = 40, aero+flame (4x) = 80, iron (0.5x) = 10, void (0x) = 0.
        var cases = new (string[] Affinities, int ExpectedRemainingHealth)[]
        {
            (["neutral"], 140),
            (["aero"], 120),
            (["aero", "flame"], 80),
            (["iron"], 150),
            (["void"], 160),
        };

        foreach (var (affinities, expectedRemainingHealth) in cases)
        {
            var state = BattleState.Create(
                [
                    TestCombatant.Create("lead", "left", ["neutral"], ["jab"], health: 160, speed: 20),
                    TestCombatant.Create("reserve", "left", affinities, ["jab"], health: 160, speed: 15),
                    TestCombatant.Create("foe", "right", ["neutral"], ["jab"], health: 160, speed: 10),
                ],
                ["left", "right"]);
            state.GetSide("left").Tokens.Add(new StateToken("jagged-stones"));

            var result = new BattleEngine(rules, new SequenceRandomSource([0]))
                .ExecuteRound(state, TurnChoice.Switch("lead", "reserve"));

            Assert.Equal(expectedRemainingHealth, result.State.GetCombatant("reserve").CurrentHealth);
        }
    }

    [Fact]
    public void TokenRoundsActive_formula_drives_escalating_end_round_damage_and_reads_side_and_field_tokens()
    {
        // Escalating toxin: (MaxHealth / 16) * (TokenRoundsActive + 1) at EndRound.
        // MaxHealth = 160 => Round 1: 10 (150), Round 2: 20 (130), Round 3: 30 (100).
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("corrosive-toxin", TokenScope.Combatant)
            {
                TickWhileBenched = false,
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.EndRound,
                        ActorSelector.SourceOwner,
                        FormulaExpression.Max(
                            FormulaExpression.Constant(1m),
                            FormulaExpression.Floor(
                                FormulaExpression.Multiply(
                                    FormulaExpression.Divide(
                                        FormulaExpression.MaxHealth(ActorSelector.SourceOwner),
                                        FormulaExpression.Constant(16m)),
                                    FormulaExpression.Add(
                                        FormulaExpression.TokenRoundsActive(ActorSelector.SourceOwner, "corrosive-toxin"),
                                        FormulaExpression.Constant(1m))))))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddToken(new TokenDefinition("side-veil", TokenScope.Side))
            .AddToken(new TokenDefinition("field-aura", TokenScope.Field))
            .AddTechnique(new TechniqueDefinition("inflict-toxin")
            {
                DisplayName = "Inflict Toxin",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "corrosive-toxin"),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.UserSide, "side-veil"),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Field, "field-aura"),
                ],
            })
            .AddTechnique(new TechniqueDefinition("inspect-ages")
            {
                DisplayName = "Inspect Ages",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "sideAge", FormulaExpression.TokenRoundsActive(ActorSelector.UserSide, "side-veil")),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "fieldAge", FormulaExpression.TokenRoundsActive(ActorSelector.Field, "field-aura")),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "absentAge", FormulaExpression.TokenRoundsActive(ActorSelector.User, "corrosive-toxin")),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["inflict-toxin", "inspect-ages"], health: 160, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["inspect-ages"], health: 160, speed: 10),
                TestCombatant.Create("beta-reserve", "right", ["neutral"], ["inspect-ages"], health: 160, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0, 0, 0, 0, 0, 0, 0, 0]));

        // Round 1: alpha inflicts toxin -> EndRound deals 10 (150), then TickTokens increments RoundsActive to 1.
        var r1 = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "inflict-toxin", "beta"));
        Assert.Equal(150, r1.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(1, r1.State.GetCombatant("beta").GetToken("corrosive-toxin")!.RoundsActive);

        // Round 2: EndRound deals 20 (130); side-veil and field-aura have age 1 during action.
        var r2 = engine.ExecuteRound(r1.State, TurnChoice.UseTechnique("alpha", "inspect-ages", "beta"));
        Assert.Equal(130, r2.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(PropertyValue.FromNumber(1m), r2.State.GetCombatant("alpha").GetProperty("sideAge"));
        Assert.Equal(PropertyValue.FromNumber(1m), r2.State.GetCombatant("alpha").GetProperty("fieldAge"));
        Assert.Equal(PropertyValue.FromNumber(0m), r2.State.GetCombatant("alpha").GetProperty("absentAge"));

        // Round 3: EndRound deals 30 (100).
        var r3 = engine.ExecuteRound(r2.State, TurnChoice.UseTechnique("alpha", "inspect-ages", "beta"));
        Assert.Equal(100, r3.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(PropertyValue.FromNumber(2m), r3.State.GetCombatant("alpha").GetProperty("sideAge"));
        Assert.Equal(PropertyValue.FromNumber(2m), r3.State.GetCombatant("alpha").GetProperty("fieldAge"));

        // Round 4: Beta switches out; because TickWhileBenched is false, corrosive-toxin age pauses at 3 on bench.
        var r4 = engine.ExecuteRound(r3.State, TurnChoice.Switch("beta", "beta-reserve"));
        Assert.Equal(3, r4.State.GetCombatant("beta").GetToken("corrosive-toxin")!.RoundsActive);
        Assert.Equal(100, r4.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Combat_state_lookups_return_zero_when_target_or_technique_is_absent_in_end_round()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("stone")
            .AddToken(new TokenDefinition("probe-token", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "basePow", FormulaExpression.BasePower())
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "targetCur", FormulaExpression.CurrentHealth(ActorSelector.Target))
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "targetMiss", FormulaExpression.MissingHealth(ActorSelector.Target))
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "targetLvl", FormulaExpression.Level(ActorSelector.Target))
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "targetStat", FormulaExpression.Stat(ActorSelector.Target, "tempo"))
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "targetStage", FormulaExpression.StatStage(ActorSelector.Target, "tempo"))
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "targetStageSum", FormulaExpression.StatStageSum(ActorSelector.Target))
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "targetAff", FormulaExpression.AffinityMultiplier("stone", ActorSelector.Target))
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.SourceOwner, "targetSideAge", FormulaExpression.TokenRoundsActive(ActorSelector.TargetSide, "probe-token"))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);
        state.GetCombatant("alpha").Tokens.Add(new StateToken("probe-token"));

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(state);
        var alpha = result.State.GetCombatant("alpha");
        foreach (var key in new[]
        {
            "basePow", "targetCur", "targetMiss", "targetLvl", "targetStat",
            "targetStage", "targetStageSum", "targetAff", "targetSideAge",
        })
        {
            Assert.Equal(PropertyValue.FromNumber(0m), alpha.GetProperty(key));
        }
    }

    [Fact]
    public void Every_declared_FormulaKind_evaluates_safely_and_preserves_existing_enum_ordinals()
    {
        Assert.Equal(0, (int)FormulaKind.Constant);
        Assert.Equal(1, (int)FormulaKind.MaxHealth);
        Assert.Equal(2, (int)FormulaKind.TokenStacks);
        Assert.Equal(3, (int)FormulaKind.Divide);
        Assert.Equal(4, (int)FormulaKind.Pow);
        Assert.Equal(5, (int)FormulaKind.Max);
        Assert.Equal(6, (int)FormulaKind.DamageDealt);
        Assert.Equal(7, (int)FormulaKind.WeightedRandom);
        Assert.Equal(8, (int)FormulaKind.Property);
        Assert.Equal(9, (int)FormulaKind.TechniqueProperty);
        Assert.Equal(10, (int)FormulaKind.TraitProperty);

        foreach (var kind in Enum.GetValues<FormulaKind>())
        {
            var rules = TestRules.BasicBuilder()
                .AddTechnique(new TechniqueDefinition("probe")
                {
                    DisplayName = "Probe",
                    CategoryId = "utility",
                    Power = 0,
                    Accuracy = 100,
                    Effects =
                    [
                        EffectAtom.SetProperty(
                            EffectPhase.AfterAction,
                            ActorSelector.User,
                            "out",
                            new FormulaExpression { Kind = kind }),
                    ],
                })
                .Build();

            var state = BattleState.Create(
                [
                    TestCombatant.Create("alpha", "left", ["neutral"], ["probe"], speed: 20),
                    TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                ],
                ["left", "right"]);

            var result = new BattleEngine(rules, new SequenceRandomSource([0]))
                .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "probe", "beta"));
            Assert.True(result.State.GetCombatant("alpha").TryGetProperty("out", out _));
        }
    }

    [Fact]
    public void TokenDefinition_MaxStacks_caps_layered_side_combatant_and_field_tokens_and_token_transfers()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("ground-thorns", TokenScope.Side)
            {
                MaxStacks = 3,
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.SwitchIn,
                        ActorSelector.Incoming,
                        FormulaExpression.Multiply(
                            FormulaExpression.Constant(10m),
                            FormulaExpression.TokenStacks(ActorSelector.TargetSide, "ground-thorns")))
                        .When(GuardExpression.SourceSideIsTargetSide()),
                ],
            })
            .AddToken(new TokenDefinition("charge-counter", TokenScope.Combatant)
            {
                Tags = ["relayable"],
                MaxStacks = 2,
            })
            .AddToken(new TokenDefinition("field-surge", TokenScope.Field)
            {
                MaxStacks = 2,
            })
            .AddTechnique(new TechniqueDefinition("lay-thorns")
            {
                DisplayName = "Lay Thorns",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.TargetSide, "ground-thorns", stacks: 1),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "charge-counter", stacks: 4),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Field, "field-surge", stacks: 5),
                ],
            })
            .AddTechnique(new TechniqueDefinition("relay-charge")
            {
                DisplayName = "Relay Charge",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.SwitchActive(EffectPhase.AfterAction),
                    EffectAtom.TransferTokens(EffectPhase.AfterAction, "relayable"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["lay-thorns", "relay-charge"], health: 100, speed: 20),
                TestCombatant.Create("alpha-bench", "left", ["neutral"], ["jab"], health: 100, speed: 15),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
                TestCombatant.Create("beta-bench", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        // Pre-seed charge-counter on alpha-bench (1 stack) so relaying alpha's 2 stacks would reach 3 without cap.
        state.GetCombatant("alpha-bench").Tokens.Add(new StateToken("charge-counter", stacks: 1));

        var engine = new BattleEngine(rules, new SequenceRandomSource([0, 0, 0, 0, 0, 0]));
        var current = state;

        // Lay thorns 4 times -> side token capped at 3; combatant token applied with stacks: 4 -> capped at 2 and stays at 2;
        // field-surge applied with stacks: 5 -> capped at 2 immediately.
        for (var i = 0; i < 4; i++)
        {
            current = engine.ExecuteRound(current, TurnChoice.UseTechnique("alpha", "lay-thorns", "beta")).State;
        }

        Assert.Equal(3, current.GetSide("right").Tokens.Single(t => t.Id == "ground-thorns").Stacks);
        Assert.Equal(2, current.GetCombatant("alpha").GetToken("charge-counter")!.Stacks);
        Assert.Equal(2, current.FieldTokens.Single(t => t.Id == "field-surge").Stacks);

        // Beta switches to beta-bench -> takes 3 * 10 = 30 damage (not 40).
        var afterSwitch = engine.ExecuteRound(current, TurnChoice.Switch("beta", "beta-bench"));
        Assert.Equal(70, afterSwitch.State.GetCombatant("beta-bench").CurrentHealth);

        // Alpha relays charge-counter to alpha-bench -> capped at MaxStacks = 2.
        var afterRelay = engine.ExecuteRound(
            afterSwitch.State,
            TurnChoice.UseTechnique("alpha", "relay-charge", "alpha", incomingCombatantId: "alpha-bench"));
        Assert.Equal(2, afterRelay.State.GetCombatant("alpha-bench").GetToken("charge-counter")!.Stacks);
    }

    [Fact]
    public void JsonPackLoader_loads_all_expanded_formula_kinds_and_token_maxStacks()
    {
        var json = """
        {
          "id": "expanded-formulas-pack",
          "version": "1.0.0",
          "ruleset": {
            "id": "expanded-formulas-rules",
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "default": "force", "melee": "force", "utility": "force" },
              "defenseByCategory": { "default": "guard", "melee": "guard", "utility": "guard" }
            },
            "damageModel": {
              "kind": "levelScaled",
              "criticalMultiplier": 1.5,
              "defaultLevel": 50,
              "levelStatId": "level"
            },
            "affinities": [
              { "id": "stone" },
              { "id": "aero" }
            ],
            "affinityChart": {
              "stone": { "aero": 2.0 }
            },
            "tokens": [
              {
                "id": "sharp-layer",
                "scope": "side",
                "maxStacks": 3,
                "effects": [
                  {
                    "phase": "switchIn",
                    "kind": "dealDamage",
                    "target": "incoming",
                    "when": { "kind": "sourceSideIsTargetSide" },
                    "amount": {
                      "kind": "floor",
                      "value": {
                        "kind": "multiply",
                        "left": {
                          "kind": "divide",
                          "left": { "kind": "maxHealth", "actor": "incoming" },
                          "right": 8
                        },
                        "right": {
                          "kind": "affinityMultiplier",
                          "affinityId": "stone",
                          "actor": "incoming"
                        }
                      }
                    }
                  }
                ]
              },
              {
                "id": "decay-mark",
                "scope": "combatant",
                "effects": [
                  {
                    "phase": "endRound",
                    "kind": "dealDamage",
                    "target": "sourceOwner",
                    "when": { "kind": "sourceOwnerIsUser" },
                    "amount": {
                      "kind": "ceiling",
                      "value": {
                        "kind": "multiply",
                        "left": 5,
                        "right": {
                          "kind": "add",
                          "left": { "kind": "tokenRoundsActive", "actor": "sourceOwner", "tokenId": "decay-mark" },
                          "right": 1
                        }
                      }
                    }
                  }
                ]
              }
            ],
            "techniques": [
              {
                "id": "dynamic-strike",
                "displayName": "Dynamic Strike",
                "categoryId": "melee",
                "power": 25,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "modifyDamage",
                    "kind": "modifyDamage",
                    "detailId": "dynamic-scale",
                    "amount": {
                      "kind": "clamp",
                      "value": {
                        "kind": "divide",
                        "left": {
                          "kind": "add",
                          "left": { "kind": "basePower" },
                          "right": {
                            "kind": "multiply",
                            "left": 10,
                            "right": { "kind": "statStageSum", "actor": "user", "positiveOnly": true }
                          }
                        },
                        "right": { "kind": "basePower" }
                      },
                      "min": 1,
                      "max": 4
                    }
                  },
                  {
                    "phase": "afterAction",
                    "kind": "setProperty",
                    "target": "user",
                    "key": "snapshot",
                    "valueFormula": {
                      "kind": "min",
                      "left": {
                        "kind": "subtract",
                        "left": {
                          "kind": "add",
                          "left": { "kind": "currentHealth", "actor": "user" },
                          "right": { "kind": "missingHealth", "actor": "user" }
                        },
                        "right": { "kind": "level", "actor": "user" }
                      },
                      "right": {
                        "kind": "add",
                        "left": { "kind": "stat", "actor": "user", "statId": "tempo", "effective": false },
                        "right": { "kind": "statStage", "actor": "user", "statId": "force" }
                      }
                    }
                  }
                ]
              }
            ],
            "combatants": [
              {
                "id": "striker",
                "displayName": "Striker",
                "affinityIds": ["aero"],
                "stats": { "vitality": 160, "force": 50, "guard": 50, "tempo": 40, "level": 30 },
                "techniqueIds": ["dynamic-strike"]
              }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json);
        var validation = ContentPackValidator.ValidateStrict(pack);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => $"{e.Code}:{e.Path}:{e.Message}")));

        var sharpLayer = pack.Ruleset.FindToken("sharp-layer");
        Assert.NotNull(sharpLayer);
        Assert.Equal(3, sharpLayer.MaxStacks);

        var c1 = pack.Ruleset.CreateCombatant("a", "left", "striker");
        var c2 = pack.Ruleset.CreateCombatant("b", "right", "striker");
        var state = BattleState.Create([c1, c2], ["left", "right"]);

        var result = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]))
            .ExecuteRound(state, TurnChoice.UseTechnique("a", "dynamic-strike", "b"));

        // left = (160 + 0) - 30 = 130; right = 40 + 0 = 40 -> Min(130, 40) = 40.
        Assert.Equal(PropertyValue.FromNumber(40m), result.State.GetCombatant("a").GetProperty("snapshot"));
    }

    [Theory]
    [InlineData("""{ "kind": "add", "left": 1 }""")]
    [InlineData("""{ "kind": "subtract", "right": 1 }""")]
    [InlineData("""{ "kind": "multiply", "left": 2 }""")]
    [InlineData("""{ "kind": "min", "left": 2 }""")]
    [InlineData("""{ "kind": "floor" }""")]
    [InlineData("""{ "kind": "ceiling" }""")]
    [InlineData("""{ "kind": "clamp", "value": 5, "min": 1 }""")]
    [InlineData("""{ "kind": "clamp", "value": 5, "min": 10, "max": 2 }""")]
    [InlineData("""{ "kind": "currentHealth", "actor": "field" }""")]
    [InlineData("""{ "kind": "missingHealth", "actor": "userSide" }""")]
    [InlineData("""{ "kind": "level", "actor": "targetSide" }""")]
    [InlineData("""{ "kind": "stat", "actor": "user", "statId": "   " }""")]
    [InlineData("""{ "kind": "stat", "actor": "field", "statId": "tempo" }""")]
    [InlineData("""{ "kind": "stat", "actor": "user", "statId": "tempo", "effective": "yes" }""")]
    [InlineData("""{ "kind": "statStage", "actor": "userSide", "statId": "force" }""")]
    [InlineData("""{ "kind": "statStage", "actor": "user", "statId": "" }""")]
    [InlineData("""{ "kind": "statStageSum", "actor": "field" }""")]
    [InlineData("""{ "kind": "statStageSum", "actor": "user", "positiveOnly": true, "negativeOnly": true }""")]
    [InlineData("""{ "kind": "statStageSum", "actor": "user", "positiveOnly": "true" }""")]
    [InlineData("""{ "kind": "affinityMultiplier", "affinityId": "stone", "actor": "userSide" }""")]
    [InlineData("""{ "kind": "affinityMultiplier", "affinityId": " ", "actor": "target" }""")]
    [InlineData("""{ "kind": "tokenRoundsActive", "actor": "user", "tokenId": " " }""")]
    public void JsonPackLoader_rejects_invalid_expanded_formula_definitions(string formulaJson)
    {
        var json = $$"""
        {
          "id": "invalid-formula-pack",
          "ruleset": {
            "id": "invalid-formula-rules",
            "techniques": [
              {
                "id": "bad-tech",
                "displayName": "Bad Tech",
                "categoryId": "utility",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "dealDamage",
                    "target": "target",
                    "amount": {{formulaJson}}
                  }
                ]
              }
            ]
          }
        }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("\"three\"")]
    [InlineData("1.5")]
    public void JsonPackLoader_rejects_invalid_token_maxStacks_on_definitions_and_patches(string maxStacksJson)
    {
        var definitionJson = $$"""
        {
          "id": "bad-token-pack",
          "ruleset": {
            "id": "bad-token-rules",
            "tokens": [
              { "id": "thorns", "scope": "side", "maxStacks": {{maxStacksJson}} }
            ]
          }
        }
        """;

        var patchJson = $$"""
        {
          "id": "bad-token-patch-pack",
          "ruleset": {
            "id": "bad-token-patch-rules",
            "tokens": [
              { "id": "thorns", "mode": "patch", "maxStacks": {{maxStacksJson}} }
            ]
          }
        }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(definitionJson));
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(patchJson));
    }

    [Fact]
    public void ContentPackComposer_patches_token_maxStacks_including_null_clear_with_order_and_staging_invariance()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "pack-base",
          "version": "1.0.0",
          "ruleset": {
            "id": "rules",
            "tokens": [
              { "id": "thorns", "scope": "side", "maxStacks": 2 },
              { "id": "uncap-me", "scope": "combatant", "maxStacks": 4 }
            ]
          }
        }
        """);

        var patchA = ContentPackLoader.LoadJson("""
        {
          "id": "pack-a",
          "version": "1.0.0",
          "dependencies": [{ "id": "pack-base" }],
          "ruleset": {
            "id": "rules",
            "tokens": [
              { "id": "thorns", "mode": "patch", "maxStacks": 3 },
              { "id": "uncap-me", "mode": "patch", "addTags": ["marked"] }
            ]
          }
        }
        """);

        var patchB = ContentPackLoader.LoadJson("""
        {
          "id": "pack-b",
          "version": "1.0.0",
          "dependencies": [{ "id": "pack-a" }],
          "ruleset": {
            "id": "rules",
            "tokens": [
              { "id": "thorns", "mode": "patch", "addTags": ["hazard"] },
              { "id": "uncap-me", "mode": "patch", "maxStacks": null }
            ]
          }
        }
        """);

        var flat1 = ContentPackComposer.ComposeStrict("composed", basePack, patchA, patchB);
        var flat2 = ContentPackComposer.ComposeStrict("composed", patchB, patchA, basePack);
        var overlayBundle = ContentPackComposer.Compose("overlay-bundle", patchB, patchA);
        var staged1 = ContentPackComposer.ComposeStrict("composed", overlayBundle, basePack);
        var staged2 = ContentPackComposer.ComposeStrict("composed", basePack, overlayBundle);

        Assert.Equal(flat1.ContentHash, flat2.ContentHash);
        Assert.Equal(staged1.ContentHash, staged2.ContentHash);

        foreach (var composed in new[] { flat1, flat2, staged1, staged2 })
        {
            var thorns = composed.Ruleset.FindToken("thorns")!;
            Assert.Equal(3, thorns.MaxStacks);
            Assert.Contains("hazard", thorns.Tags, StringComparer.OrdinalIgnoreCase);

            var uncapMe = composed.Ruleset.FindToken("uncap-me")!;
            Assert.Null(uncapMe.MaxStacks);
            Assert.Contains("marked", uncapMe.Tags, StringComparer.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ContentPackValidator_validates_expanded_formulas_and_token_maxStacks_in_strict_authoring_and_patch_modes()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("bad-cap", TokenScope.Side) { MaxStacks = 0 })
            .AddTechnique(new TechniqueDefinition("invalid-formulas")
            {
                DisplayName = "Invalid Formulas",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        new FormulaExpression
                        {
                            Kind = FormulaKind.Clamp,
                            Operand = new FormulaExpression { Kind = FormulaKind.CurrentHealth, Actor = ActorSelector.Field },
                            MinBound = FormulaExpression.Constant(10m),
                            MaxBound = FormulaExpression.Constant(5m),
                        }),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        new FormulaExpression
                        {
                            Kind = FormulaKind.StatStageSum,
                            Actor = ActorSelector.User,
                            PositiveOnly = true,
                            NegativeOnly = true,
                        }),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        new FormulaExpression
                        {
                            Kind = FormulaKind.Add,
                            Left = new FormulaExpression { Kind = FormulaKind.Floor, Operand = null },
                            Right = null,
                        }),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.AffinityMultiplier("ghost-affinity", ActorSelector.Target)),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.TokenRoundsActive(ActorSelector.Target, "ghost-token")),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.Stat(ActorSelector.User, "ghost-stat")),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.StatStage(ActorSelector.User, "accuracy")),
                    EffectAtom.DealDamage(
                        EffectPhase.AfterAction,
                        ActorSelector.Target,
                        FormulaExpression.StatStage(ActorSelector.User, "ghost-stage-stat")),
                ],
            })
            .Build();

        var pack = new ContentPackDefinition("bad-pack", rules, new PresentationDefinition([], [], []), "hash")
        {
            Patches = new RulesetPatchSet
            {
                Tokens =
                [
                    new TokenPatchDefinition("bad-cap")
                    {
                        MaxStacks = OptionalPatch<int?>.Set(0),
                        Effects = new EffectListPatch
                        {
                            Add =
                            [
                                EffectAtom.DealDamage(
                                    EffectPhase.EndRound,
                                    ActorSelector.Target,
                                    new FormulaExpression { Kind = FormulaKind.Level, Actor = ActorSelector.Field }),
                            ],
                        },
                    },
                ],
            },
        };

        var strict = ContentPackValidator.ValidateStrict(pack);
        var authoring = ContentPackValidator.ValidateAuthoring(pack);

        Assert.False(strict.IsValid);
        Assert.False(authoring.IsValid);

        // Structural errors stay Errors in BOTH strict and authoring modes.
        foreach (var result in new[] { strict, authoring })
        {
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-token-max-stacks" &&
                i.Path == "ruleset.tokens.bad-cap.maxStacks");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-formula-bounds" &&
                i.Path == "ruleset.techniques.invalid-formulas.effects[0].amount");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-formula-selector" &&
                i.Path == "ruleset.techniques.invalid-formulas.effects[0].amount.value.actor");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-stat-stage-filter" &&
                i.Path == "ruleset.techniques.invalid-formulas.effects[1].amount");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-formula-operand" &&
                i.Path == "ruleset.techniques.invalid-formulas.effects[2].amount.left.value");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-formula-operand" &&
                i.Path == "ruleset.techniques.invalid-formulas.effects[2].amount.right");
            Assert.Contains(result.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error &&
                i.Code == "invalid-formula-selector" &&
                i.Path == "ruleset.tokens.bad-cap.effects[0].amount.actor");

            // Built-in stage stat "accuracy" must NOT trigger missing-stat.
            Assert.DoesNotContain(result.Issues, i =>
                i.Path == "ruleset.techniques.invalid-formulas.effects[6].amount.statId");
        }

        // Cross-entity references are Errors in strict mode and Warnings in authoring mode.
        foreach (var (code, path) in new[]
        {
            ("missing-affinity", "ruleset.techniques.invalid-formulas.effects[3].amount.affinityId"),
            ("missing-token", "ruleset.techniques.invalid-formulas.effects[4].amount.tokenId"),
            ("missing-stat", "ruleset.techniques.invalid-formulas.effects[5].amount.statId"),
            ("missing-stat", "ruleset.techniques.invalid-formulas.effects[7].amount.statId"),
        })
        {
            Assert.Contains(strict.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Error && i.Code == code && i.Path == path);
            Assert.Contains(authoring.Issues, i =>
                i.Severity == ContentPackValidationSeverity.Warning && i.Code == code && i.Path == path);
        }
    }

    [Fact]
    public void Expanded_formulas_and_capped_tokens_produce_deterministic_replays_with_zero_extra_rng()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("stone")
            .AddAffinity("aero")
            .SetAffinity("stone", "aero", 2m)
            .AddToken(new TokenDefinition("thorns", TokenScope.Side)
            {
                MaxStacks = 2,
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.SwitchIn,
                        ActorSelector.Incoming,
                        FormulaExpression.Floor(
                            FormulaExpression.Multiply(
                                FormulaExpression.Multiply(
                                    FormulaExpression.Constant(10m),
                                    FormulaExpression.TokenStacks(ActorSelector.TargetSide, "thorns")),
                                FormulaExpression.AffinityMultiplier("stone", ActorSelector.Incoming))))
                        .When(GuardExpression.SourceSideIsTargetSide()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("lay-thorns")
            {
                DisplayName = "Lay Thorns",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.TargetSide, "thorns")],
            })
            .Build();

        var initial = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["lay-thorns"], health: 100, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
                TestCombatant.Create("beta-wing", "right", ["aero"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var rng = new CountingRandomSource();
        var engine = new BattleEngine(rules, rng);
        var afterRound1 = engine.ExecuteRound(initial, TurnChoice.UseTechnique("alpha", "lay-thorns", "beta"));
        var afterRound2 = engine.ExecuteRound(afterRound1.State, TurnChoice.UseTechnique("alpha", "lay-thorns", "beta"));
        var finalChoices = new[]
        {
            TurnChoice.UseTechnique("alpha", "lay-thorns", "beta"),
            TurnChoice.Switch("beta", "beta-wing"),
        };
        var afterRound3 = engine.ExecuteRound(afterRound2.State, finalChoices);

        // Capped at 2 stacks * 10 * 2x affinity = 40 damage -> 60 HP remaining; zero RNG draws consumed.
        Assert.Equal(60, afterRound3.State.GetCombatant("beta-wing").CurrentHealth);
        Assert.Equal(0, rng.Calls);

        var manifest = BattleReplayManifest.Capture(
            "test-ruleset",
            "content-hash",
            seed: 42,
            finalChoices,
            afterRound3);
        var replay = BattleReplayRunner.Run(
            rules,
            afterRound2.State,
            manifest,
            "test-ruleset",
            "content-hash");
        Assert.True(replay.MatchesManifest, string.Join("; ", replay.Mismatches));
        Assert.Equal(60, replay.Result.State.GetCombatant("beta-wing").CurrentHealth);
    }

    private sealed class CountingRandomSource : IRandomSource
    {
        public int Calls { get; private set; }

        public int Next(int maxExclusive)
        {
            Calls++;
            return 0;
        }
    }
}
