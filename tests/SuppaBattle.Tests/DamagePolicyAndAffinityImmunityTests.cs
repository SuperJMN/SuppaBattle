using SuppaBattle.Content;
using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class DamagePolicyAndAffinityImmunityTests
{
    [Fact]
    public void DefaultCriticalStage_EnablesBaseCriticalChanceWithoutTechniqueAtoms()
    {
        var rules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta(criticalMultiplier: 1.5m) with
            {
                DefaultCriticalStage = 0,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        // Default stage 0 = 4%: roll 3 crits (20 * 1.5 = 30), roll 4 does not crit (20).
        var critRng = new RecordingRandomSource([3, 4]);
        var result = new BattleEngine(rules, critRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(70, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(80, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal([100, 100], critRng.ExclusiveMaxCalls);
        Assert.Contains(result.Calculations, c =>
            c.SubjectId == "alpha" &&
            c.FinalValue == 30 &&
            c.Modifiers.Any(m => m.Label == "critical.multiplier" && m.Operand == 1.5m));
        Assert.DoesNotContain(result.Calculations, c =>
            c.SubjectId == "beta" &&
            c.Modifiers.Any(m => m.Label == "critical.multiplier"));

        // Default -1 critical stage never crits and consumes no RNG.
        var noCritRules = TestRules.BasicBuilder().Build();
        var noCritRng = new RecordingRandomSource([0, 0]);
        var noCritResult = new BattleEngine(noCritRules, noCritRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(80, noCritResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(80, noCritResult.State.GetCombatant("alpha").CurrentHealth);
        Assert.Empty(noCritRng.ExclusiveMaxCalls);
    }

    [Fact]
    public void CustomCriticalStageChances_DriveStageLookupClampingEmptyTableAndGuaranteedThreshold()
    {
        var rules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta(criticalMultiplier: 2m) with
            {
                DefaultCriticalStage = 0,
                CriticalStageChances = [10, 40, 80],
            })
            .AddTechnique(new TechniqueDefinition("sharp-jab")
            {
                CategoryId = "melee",
                Power = 20,
                Effects = [EffectAtom.ModifyCriticalStage(EffectPhase.BeforeAction, FormulaExpression.Constant(1))],
            })
            .AddTechnique(new TechniqueDefinition("overdrive-jab")
            {
                CategoryId = "melee",
                Power = 20,
                Effects = [EffectAtom.ModifyCriticalStage(EffectPhase.BeforeAction, FormulaExpression.Constant(5))],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab", "sharp-jab", "overdrive-jab"], health: 200, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        // Stage 0 -> 10%: roll 9 crits (40 dmg). Beta stage 0 -> roll 10 does not crit (20 dmg).
        var stage0Result = new BattleEngine(rules, new RecordingRandomSource([9, 10])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(160, stage0Result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(180, stage0Result.State.GetCombatant("alpha").CurrentHealth);

        // Stage 1 -> 40%: roll 39 crits.
        var stage1Result = new BattleEngine(rules, new RecordingRandomSource([39, 99])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "sharp-jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(160, stage1Result.State.GetCombatant("beta").CurrentHealth);

        // Stage 5 clamps to last entry (80%): roll 79 crits, roll 80 does not crit.
        var clampedCritResult = new BattleEngine(rules, new RecordingRandomSource([79, 99])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "overdrive-jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(160, clampedCritResult.State.GetCombatant("beta").CurrentHealth);

        var clampedMissResult = new BattleEngine(rules, new RecordingRandomSource([80, 99])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "overdrive-jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(180, clampedMissResult.State.GetCombatant("beta").CurrentHealth);

        // Empty CriticalStageChances disables crits without consuming RNG even at high stage.
        var emptyRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta(criticalMultiplier: 2m) with
            {
                DefaultCriticalStage = 0,
                CriticalStageChances = [],
            })
            .AddTechnique(new TechniqueDefinition("overdrive-jab")
            {
                CategoryId = "melee",
                Power = 20,
                Effects = [EffectAtom.ModifyCriticalStage(EffectPhase.BeforeAction, FormulaExpression.Constant(5))],
            })
            .Build();
        var emptyRng = new RecordingRandomSource([0, 0]);
        var emptyResult = new BattleEngine(emptyRules, emptyRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "overdrive-jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(180, emptyResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Empty(emptyRng.ExclusiveMaxCalls);

        // 100% entry crits without consuming RNG.
        var guaranteedRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta(criticalMultiplier: 2m) with
            {
                DefaultCriticalStage = 0,
                CriticalStageChances = [100],
            })
            .Build();
        var guaranteedRng = new RecordingRandomSource([99, 99]);
        var guaranteedResult = new BattleEngine(guaranteedRules, guaranteedRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(160, guaranteedResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Empty(guaranteedRng.ExclusiveMaxCalls);
    }

    [Fact]
    public void CriticalIgnoresUnfavorableStages_IgnoresNegativeOffenseAndPositiveDefenseWhilePreservingFavorableStages()
    {
        var ignoreCritRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta(criticalMultiplier: 1.5m) with
            {
                DefaultCriticalStage = 0,
                CriticalStageChances = [50],
                CriticalIgnoresUnfavorableStages = true,
            })
            .Build();

        var keepStagesRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta(criticalMultiplier: 1.5m) with
            {
                DefaultCriticalStage = 0,
                CriticalStageChances = [50],
                CriticalIgnoresUnfavorableStages = false,
            })
            .Build();

        // Scenario 1: Unfavorable stages (attacker force -2 -> 10 from base 20; defender guard +2 -> 40 from base 20).
        // Power = 30 -> with stages: max(1, 30 + 10 - 40) = 1. Ignoring unfavorable stages: 30 + 20 - 20 = 30 -> crit 45.
        var unfavorableRules = TestRules.BasicBuilder()
            .WithDamageModel(ignoreCritRules.DamageModel)
            .AddTechnique(new TechniqueDefinition("strike")
            {
                CategoryId = "melee",
                Power = 30,
            })
            .Build();
        var unfavorableKeepRules = TestRules.BasicBuilder()
            .WithDamageModel(keepStagesRules.DamageModel)
            .AddTechnique(new TechniqueDefinition("strike")
            {
                CategoryId = "melee",
                Power = 30,
            })
            .Build();

        var unfavorableAlpha = TestCombatant.Create("alpha", "left", ["neutral"], ["strike"], health: 100, force: 20, guard: 20, speed: 20);
        unfavorableAlpha.ChangeStatStage("force", -2);
        var unfavorableBeta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10);
        unfavorableBeta.ChangeStatStage("guard", 2);
        var unfavorableState = BattleState.Create([unfavorableAlpha, unfavorableBeta], ["left", "right"]);

        // Crit with CriticalIgnoresUnfavorableStages = true -> baseDamage 30, crit 45.
        var critIgnoreResult = new BattleEngine(unfavorableRules, new RecordingRandomSource([0, 99])).ExecuteRound(
            unfavorableState,
            TurnChoice.UseTechnique("alpha", "strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(55, critIgnoreResult.State.GetCombatant("beta").CurrentHealth);

        // Non-crit with CriticalIgnoresUnfavorableStages = true -> still uses unfavorable stages (1 dmg).
        var nonCritIgnoreResult = new BattleEngine(unfavorableRules, new RecordingRandomSource([99, 99])).ExecuteRound(
            unfavorableState,
            TurnChoice.UseTechnique("alpha", "strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(99, nonCritIgnoreResult.State.GetCombatant("beta").CurrentHealth);

        // Crit with CriticalIgnoresUnfavorableStages = false -> uses unfavorable stages (base 1, crit floor(1.5) = 1).
        var critKeepResult = new BattleEngine(unfavorableKeepRules, new RecordingRandomSource([0, 99])).ExecuteRound(
            unfavorableState,
            TurnChoice.UseTechnique("alpha", "strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(99, critKeepResult.State.GetCombatant("beta").CurrentHealth);

        // Scenario 2: Favorable stages (attacker force +2 -> 40 from base 20; defender guard -2 -> 10 from base 20).
        // Power = 30 -> favorable stages: 30 + 40 - 10 = 60 -> crit 90 (preserved, NOT reset to 30 -> 45).
        var favorableAlpha = TestCombatant.Create("alpha", "left", ["neutral"], ["strike"], health: 100, force: 20, guard: 20, speed: 20);
        favorableAlpha.ChangeStatStage("force", 2);
        var favorableBeta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10);
        favorableBeta.ChangeStatStage("guard", -2);
        var favorableState = BattleState.Create([favorableAlpha, favorableBeta], ["left", "right"]);

        var favorableCritResult = new BattleEngine(unfavorableRules, new RecordingRandomSource([0, 99])).ExecuteRound(
            favorableState,
            TurnChoice.UseTechnique("alpha", "strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));
        Assert.Equal(10, favorableCritResult.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void DamageVariance_RollsDeterministicDiscreteStepsRecordsTraceAndSkipsRngWhenMinEqualsMax()
    {
        var rules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 0.85m,
                RandomDamageMax = 1.00m,
            })
            .AddTechnique(new TechniqueDefinition("heavy")
            {
                CategoryId = "melee",
                Power = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["heavy"], health: 200, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["heavy"], health: 200, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        // 0.85..1.00 at 0.01 step = 16 steps: roll 0 -> 0.85 (85 dmg), roll 15 -> 1.00 (100 dmg).
        var rng = new RecordingRandomSource([0, 15]);
        var result = new BattleEngine(rules, rng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy", "beta"),
            TurnChoice.UseTechnique("beta", "heavy", "alpha"));

        Assert.Equal([16, 16], rng.ExclusiveMaxCalls);
        Assert.Equal(115, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(100, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(result.Calculations, c =>
            c.SubjectId == "alpha" &&
            c.FinalValue == 85 &&
            c.Modifiers.Any(m => m.Label == "damage.variance" && m.PreviousValue == 100 && m.ResultValue == 85 && m.Operand == 0.85m));
        Assert.Contains(result.Calculations, c =>
            c.SubjectId == "beta" &&
            c.FinalValue == 100 &&
            c.Modifiers.Any(m => m.Label == "damage.variance" && m.PreviousValue == 100 && m.ResultValue == 100 && m.Operand == 1.00m));

        // Finer precision (0.875..1.000 -> 0.001 granularity = 126 steps): roll 1 -> 0.876 -> floor(100 * 0.876) = 87.
        var fineRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 0.875m,
                RandomDamageMax = 1.000m,
            })
            .AddTechnique(new TechniqueDefinition("heavy") { CategoryId = "melee", Power = 100 })
            .Build();
        var fineRng = new RecordingRandomSource([1, 125]);
        var fineResult = new BattleEngine(fineRules, fineRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy", "beta"),
            TurnChoice.UseTechnique("beta", "heavy", "alpha"));

        Assert.Equal([126, 126], fineRng.ExclusiveMaxCalls);
        Assert.Equal(113, fineResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(fineResult.Calculations, c =>
            c.SubjectId == "alpha" &&
            c.Modifiers.Any(m => m.Label == "damage.variance" && m.Operand == 0.876m));

        // 4-decimal precision (0.8505..0.8510 -> 0.0001 granularity = 6 steps): roll 3 -> 0.8508.
        var ultraFineRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 0.8505m,
                RandomDamageMax = 0.8510m,
            })
            .AddTechnique(new TechniqueDefinition("heavy") { CategoryId = "melee", Power = 100 })
            .Build();
        var ultraFineRng = new RecordingRandomSource([3]);
        var ultraFineResult = new BattleEngine(ultraFineRules, ultraFineRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy", "beta"));

        Assert.Equal([6], ultraFineRng.ExclusiveMaxCalls);
        Assert.Contains(ultraFineResult.Calculations, c =>
            c.SubjectId == "alpha" &&
            c.Modifiers.Any(m => m.Label == "damage.variance" && m.Operand == 0.8508m));

        // Trailing zeros (0.8500..1.0000) keep default 0.01 granularity (16 steps).
        var trailingZeroRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 0.8500m,
                RandomDamageMax = 1.0000m,
            })
            .AddTechnique(new TechniqueDefinition("heavy") { CategoryId = "melee", Power = 100 })
            .Build();
        var trailingZeroRng = new RecordingRandomSource([0]);
        new BattleEngine(trailingZeroRules, trailingZeroRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy", "beta"));
        Assert.Equal([16], trailingZeroRng.ExclusiveMaxCalls);

        // Equal bounds (min == max) apply the factor and record damage.variance without consuming RNG.
        var fixedRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 0.90m,
                RandomDamageMax = 0.90m,
            })
            .AddTechnique(new TechniqueDefinition("heavy") { CategoryId = "melee", Power = 100 })
            .Build();
        var fixedRng = new RecordingRandomSource([0, 0]);
        var fixedResult = new BattleEngine(fixedRules, fixedRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy", "beta"),
            TurnChoice.UseTechnique("beta", "heavy", "alpha"));

        Assert.Empty(fixedRng.ExclusiveMaxCalls);
        Assert.Equal(110, fixedResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(fixedResult.Calculations, c =>
            c.SubjectId == "alpha" &&
            c.Modifiers.Any(m => m.Label == "damage.variance" && m.Operand == 0.90m && m.ResultValue == 90));
    }

    [Fact]
    public void DamageVariance_PreservesMinimumOneDamageOnPositiveFactor_AndSkipsImmuneHits()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("void")
            .AddAffinity("shell")
            .SetAffinity("void", "shell", 0m)
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 0.50m,
                RandomDamageMax = 1.00m,
            })
            .AddTechnique(new TechniqueDefinition("poke")
            {
                CategoryId = "melee",
                Power = 1,
            })
            .AddTechnique(new TechniqueDefinition("void-beam")
            {
                AffinityId = "void",
                CategoryId = "ranged",
                Power = 50,
            })
            .Build();

        // Base damage = max(1, 1 + 20 - 20) = 1; variance 0.50 must preserve minimum 1 damage.
        var minDamageState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["poke"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var minDamageResult = new BattleEngine(rules, new RecordingRandomSource([0, 0])).ExecuteRound(
            minDamageState,
            TurnChoice.UseTechnique("alpha", "poke", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(99, minDamageResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(minDamageResult.Calculations, c =>
            c.SubjectId == "alpha" &&
            c.FinalValue == 1 &&
            c.Modifiers.Any(m => m.Label == "damage.variance" && m.PreviousValue == 1 && m.ResultValue == 1 && m.Operand == 0.50m));

        // Immune hit deals 0 damage, records no damage.variance modifier, and does not consume variance RNG.
        var immuneState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["void"], ["void-beam"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["shell"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var immuneRng = new RecordingRandomSource([0]);
        var immuneResult = new BattleEngine(rules, immuneRng).ExecuteRound(
            immuneState,
            TurnChoice.UseTechnique("alpha", "void-beam", "beta"));

        Assert.Equal(100, immuneResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Empty(immuneRng.ExclusiveMaxCalls);
        Assert.DoesNotContain(immuneResult.Calculations, c => c.Modifiers.Any(m => m.Label == "damage.variance"));
        Assert.Contains(immuneResult.Messages, m =>
            m.Kind == BattleEventKind.TechniqueHadNoEffect &&
            m.SubjectId == "alpha" &&
            m.TargetId == "beta" &&
            m.SourceId == "void-beam");

        // Zero variance factor (0.00..0.00) yields 0 damage and records damage.variance.
        var zeroVarianceRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 0m,
                RandomDamageMax = 0m,
            })
            .Build();
        var zeroVarianceResult = new BattleEngine(zeroVarianceRules, new RecordingRandomSource([])).ExecuteRound(
            minDamageState,
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(100, zeroVarianceResult.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(zeroVarianceResult.Calculations, c =>
            c.SubjectId == "beta" &&
            c.FinalValue == 0 &&
            c.Modifiers.Any(m => m.Label == "damage.variance" && m.Operand == 0m && m.ResultValue == 0));
        Assert.Contains(zeroVarianceResult.Messages, m =>
            m.Kind == BattleEventKind.TechniqueHadNoEffect &&
            m.SubjectId == "beta" &&
            m.TargetId == "alpha" &&
            m.SourceId == "jab");

        // Large variance factor (20 * 200_000_000 > int.MaxValue) saturates at int.MaxValue instead of throwing OverflowException.
        var hugeVarianceRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 200_000_000m,
                RandomDamageMax = 200_000_000m,
            })
            .Build();
        var hugeVarianceResult = new BattleEngine(hugeVarianceRules, new RecordingRandomSource([])).ExecuteRound(
            minDamageState,
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(0, hugeVarianceResult.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(hugeVarianceResult.Calculations, c =>
            c.SubjectId == "beta" &&
            c.FinalValue == int.MaxValue &&
            c.Modifiers.Any(m => m.Label == "damage.variance" && m.ResultValue == int.MaxValue));

        // Programmatically misconfigured partial variance fails loudly at runtime.
        var misconfiguredRules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta() with
            {
                RandomDamageMin = 0.85m,
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() =>
            new BattleEngine(misconfiguredRules, new RecordingRandomSource([])).ExecuteRound(
                minDamageState,
                TurnChoice.UseTechnique("beta", "jab", "alpha")));
    }

    [Fact]
    public void NonDamagingTechnique_WithCheckAffinityImmunity_EmitsNoEffectSkipsAccuracyAndTechniqueEffectsAndRunsObservers()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("spark")
            .AddAffinity("earth")
            .AddAffinity("metal")
            .SetAffinity("spark", "earth", 0m)
            .SetAffinity("spark", "metal", 0.5m)
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("stunned", TokenScope.Combatant))
            .AddTrait(new TraitDefinition("after-action-watcher", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.AfterAction)
                        .When(GuardExpression.Not(GuardExpression.ActionHit())),
                ],
            })
            .AddTechnique(new TechniqueDefinition("static-jolt")
            {
                AffinityId = "spark",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 50,
                BaseResource = 5,
                ResourceCost = 1,
                CheckAffinityImmunity = true,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "stunned"),
                ],
            })
            .AddTechnique(new TechniqueDefinition("legacy-jolt")
            {
                AffinityId = "spark",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                CheckAffinityImmunity = false,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "stunned"),
                ],
            })
            .AddTechnique(new TechniqueDefinition("piercing-jolt")
            {
                AffinityId = "spark",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                CheckAffinityImmunity = true,
                AffinityMultiplierOverrides = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
                {
                    ["earth"] = 1m,
                },
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "stunned"),
                ],
            })
            .AddTechnique(new TechniqueDefinition("charged-jolt")
            {
                AffinityId = "spark",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 50,
                CheckAffinityImmunity = true,
                Effects =
                [
                    EffectAtom.QueueContinuation(EffectPhase.BeforeAction, "charged-jolt", "charging")
                        .When(GuardExpression.Not(GuardExpression.IsContinuationRelease())),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "stunned"),
                ],
            })
            .Build();

        var earthTarget = TestCombatant.Create(
            "beta",
            "right",
            ["metal", "earth"],
            ["jab"],
            speed: 10,
            traitsBySlot: new Dictionary<string, string> { ["passive"] = "after-action-watcher" });
        var alpha = TestCombatant.Create("alpha", "left", ["spark"], ["static-jolt", "legacy-jolt", "piercing-jolt", "charged-jolt"], speed: 20);
        var state = BattleState.Create([alpha, earthTarget], ["left", "right"]);

        // 1. CheckAffinityImmunity = true against dual-affinity [metal, earth] (0.5 * 0 = 0):
        // Emits TechniqueHadNoEffect, skips accuracy roll (no RNG), spends resource, skips technique AfterAction, runs observer with ActionHit == false.
        var immuneRng = new RecordingRandomSource([99]);
        var immuneResult = new BattleEngine(rules, immuneRng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "static-jolt", "beta"));

        Assert.Empty(immuneRng.ExclusiveMaxCalls);
        Assert.Equal(4, immuneResult.State.GetCombatant("alpha").GetTechniqueResource("static-jolt"));
        Assert.False(immuneResult.State.GetCombatant("beta").HasToken("stunned"));
        Assert.Contains(immuneResult.Messages, m =>
            m.Kind == BattleEventKind.TechniqueHadNoEffect &&
            m.SubjectId == "alpha" &&
            m.TargetId == "beta" &&
            m.SourceId == "static-jolt");
        Assert.DoesNotContain(immuneResult.Messages, m => m.Kind == BattleEventKind.TechniqueMissed);
        Assert.Contains(immuneResult.Messages, m =>
            m.Kind == BattleEventKind.TraitActivated &&
            m.SubjectId == "beta" &&
            m.SourceId == "after-action-watcher");

        // 2. CheckAffinityImmunity = false (default) bypasses affinity immunity.
        var legacyResult = new BattleEngine(rules, new RecordingRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "legacy-jolt", "beta"));
        Assert.True(legacyResult.State.GetCombatant("beta").HasToken("stunned"));
        Assert.DoesNotContain(legacyResult.Messages, m => m.Kind == BattleEventKind.TechniqueHadNoEffect);

        // 3. AffinityMultiplierOverrides = { earth: 1 } overrides chart 0m so technique succeeds.
        var overrideResult = new BattleEngine(rules, new RecordingRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "piercing-jolt", "beta"));
        Assert.True(overrideResult.State.GetCombatant("beta").HasToken("stunned"));
        Assert.DoesNotContain(overrideResult.Messages, m => m.Kind == BattleEventKind.TechniqueHadNoEffect);

        // 4. Non-zero resistance (spark -> metal = 0.5) is not immune and succeeds normally.
        var metalState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["spark"], ["static-jolt"], speed: 20),
                TestCombatant.Create("gamma", "right", ["metal"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        var resistedResult = new BattleEngine(rules, new RecordingRandomSource([0])).ExecuteRound(
            metalState,
            TurnChoice.UseTechnique("alpha", "static-jolt", "gamma"));
        Assert.True(resistedResult.State.GetCombatant("gamma").HasToken("stunned"));
        Assert.DoesNotContain(resistedResult.Messages, m => m.Kind == BattleEventKind.TechniqueHadNoEffect);

        // 5. Continuation release hitting an immune target clears PendingTechniqueId.
        var chargeRound = new BattleEngine(rules, new RecordingRandomSource([])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "charged-jolt", "beta"));
        Assert.Equal("charged-jolt", chargeRound.State.GetCombatant("alpha").PendingTechniqueId);

        var releaseRng = new RecordingRandomSource([99]);
        var releaseRound = new BattleEngine(rules, releaseRng).ExecuteRound(
            chargeRound.State,
            TurnChoice.UseTechnique("alpha", "charged-jolt", "beta"));
        Assert.Null(releaseRound.State.GetCombatant("alpha").PendingTechniqueId);
        Assert.Empty(releaseRng.ExclusiveMaxCalls);
        Assert.False(releaseRound.State.GetCombatant("beta").HasToken("stunned"));
        Assert.Contains(releaseRound.Messages, m => m.Kind == BattleEventKind.TechniqueHadNoEffect && m.SourceId == "charged-jolt");

        // 6. BeforeAccuracy blockers still take precedence over non-damaging affinity immunity.
        var guardedRules = TestRules.BasicBuilder()
            .AddAffinity("spark")
            .AddAffinity("earth")
            .SetAffinity("spark", "earth", 0m)
            .AddToken(new TokenDefinition("ward", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAccuracy, "ward.blocked")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("static-jolt")
            {
                AffinityId = "spark",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 50,
                CheckAffinityImmunity = true,
            })
            .Build();
        var wardedState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["spark"], ["static-jolt"], speed: 20),
                TestCombatant.Create("beta", "right", ["earth"], ["jab"], speed: 10).AddToken("ward"),
            ],
            ["left", "right"]);
        var wardedResult = new BattleEngine(guardedRules, new RecordingRandomSource([])).ExecuteRound(
            wardedState,
            TurnChoice.UseTechnique("alpha", "static-jolt", "beta"));

        Assert.Contains(wardedResult.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "ward.blocked");
        Assert.DoesNotContain(wardedResult.Messages, m => m.Kind == BattleEventKind.TechniqueHadNoEffect);
    }

    [Fact]
    public void RulesetOmittingNewFields_PreservesDefaultReplayHashAndZeroExtraRng()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "legacy-pack",
          "ruleset": {
            "id": "legacy-rules",
            "affinities": [
              { "id": "spark" },
              { "id": "earth" }
            ],
            "affinityChart": {
              "spark": { "earth": 0 }
            },
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "default": "force", "melee": "force", "utility": "force" },
              "defenseByCategory": { "default": "guard", "melee": "guard", "utility": "guard" }
            },
            "damageModel": {
              "kind": "powerPlusStatDelta",
              "criticalMultiplier": 1.5
            },
            "tokens": [
              { "id": "marked", "scope": "combatant" }
            ],
            "techniques": [
              {
                "id": "jab",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "tag-pulse",
                "affinityId": "spark",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "marked" }
                ]
              }
            ]
          }
        }
        """);

        var explicitDefaultsPack = ContentPackLoader.LoadJson("""
        {
          "id": "explicit-defaults-pack",
          "ruleset": {
            "id": "legacy-rules",
            "affinities": [
              { "id": "spark" },
              { "id": "earth" }
            ],
            "affinityChart": {
              "spark": { "earth": 0 }
            },
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "default": "force", "melee": "force", "utility": "force" },
              "defenseByCategory": { "default": "guard", "melee": "guard", "utility": "guard" }
            },
            "damageModel": {
              "kind": "powerPlusStatDelta",
              "criticalMultiplier": 1.5,
              "defaultCriticalStage": -1,
              "criticalStageChances": [4, 12, 50, 100],
              "criticalIgnoresUnfavorableStages": false
            },
            "tokens": [
              { "id": "marked", "scope": "combatant" }
            ],
            "techniques": [
              {
                "id": "jab",
                "categoryId": "melee",
                "power": 20,
                "accuracy": 100
              },
              {
                "id": "tag-pulse",
                "affinityId": "spark",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "checkAffinityImmunity": false,
                "effects": [
                  { "phase": "afterAction", "kind": "applyToken", "target": "target", "tokenId": "marked" }
                ]
              }
            ]
          }
        }
        """);

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["spark"], ["jab", "tag-pulse"], health: 100, force: 25, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["earth"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        TurnChoice[] choices =
        [
            TurnChoice.UseTechnique("alpha", "tag-pulse", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"),
        ];

        var legacyRng = new RecordingRandomSource([]);
        var legacyResult = new BattleEngine(basePack.Ruleset, legacyRng).ExecuteRound(state, choices);
        var explicitRng = new RecordingRandomSource([]);
        var explicitResult = new BattleEngine(explicitDefaultsPack.Ruleset, explicitRng).ExecuteRound(state, choices);

        Assert.Empty(legacyRng.ExclusiveMaxCalls);
        Assert.Empty(explicitRng.ExclusiveMaxCalls);
        Assert.Equal(
            BattleReplayManifest.ComputeEventLogHash(legacyResult.Messages),
            BattleReplayManifest.ComputeEventLogHash(explicitResult.Messages));
        Assert.True(legacyResult.State.GetCombatant("beta").HasToken("marked"));
    }

    [Fact]
    public void DefaultCriticalPolicy_RollsCriticalAfterModifyDamageAndHonorsModifyDamageCriticalStageAtoms()
    {
        // With CriticalIgnoresUnfavorableStages == false (default), ModifyDamage chance rolls run BEFORE
        // the per-hit crit roll, and ModifyCriticalStage in ModifyDamage affects the current hit's crit roll.
        var rngOrderRules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("unstable-amp", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(2m), "unstable-amp")
                        .When(GuardExpression.SourceOwnerIsUser())
                        .WithChance(FormulaExpression.Constant(50)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("keen-jab")
            {
                CategoryId = "melee",
                Power = 20,
                Effects =
                [
                    EffectAtom.ModifyCriticalStage(EffectPhase.BeforeAction, FormulaExpression.Constant(1)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["keen-jab"], health: 100, force: 20, guard: 20, speed: 20)
                    .AddToken("unstable-amp"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        // Sequence [10, 2]:
        // First roll (10 < 50) triggers unstable-amp (20 -> 40).
        // Second roll (2 < 4) triggers base critical hit (40 -> 60).
        // If crit rolled first, roll 10 >= 4 would NOT crit and roll 2 < 50 would only deal 40.
        var rng = new RecordingRandomSource([10, 2]);
        var rngOrderResult = new BattleEngine(rngOrderRules, rng).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "keen-jab", "beta"));

        Assert.Equal([100, 100], rng.ExclusiveMaxCalls);
        Assert.Equal(40, rngOrderResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(rngOrderResult.Calculations, c =>
            c.SubjectId == "alpha" &&
            c.FinalValue == 60 &&
            c.Modifiers.Any(m => m.Label == "unstable-amp") &&
            c.Modifiers.Any(m => m.Label == "critical.multiplier"));

        // Verify ModifyCriticalStage placed in ModifyDamage phase still affects the current hit when
        // CriticalIgnoresUnfavorableStages is false.
        var modifyDamageCritRules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("late-focus", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.ModifyCriticalStage(EffectPhase.ModifyDamage, FormulaExpression.Constant(4))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .Build();

        var lateFocusState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 20)
                    .AddToken("late-focus"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var lateFocusResult = new BattleEngine(modifyDamageCritRules, new RecordingRandomSource([])).ExecuteRound(
            lateFocusState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(70, lateFocusResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(lateFocusResult.Calculations, c =>
            c.SubjectId == "alpha" &&
            c.FinalValue == 30 &&
            c.Modifiers.Any(m => m.Label == "critical.multiplier"));
    }

    private sealed class RecordingRandomSource : IRandomSource
    {
        private readonly Queue<int> values;

        public RecordingRandomSource(IEnumerable<int> values)
        {
            this.values = new Queue<int>(values);
        }

        public List<int> ExclusiveMaxCalls { get; } = [];

        public int Next(int exclusiveMax)
        {
            ExclusiveMaxCalls.Add(exclusiveMax);
            if (values.Count == 0)
            {
                return 0;
            }

            return Math.Clamp(values.Dequeue(), 0, Math.Max(0, exclusiveMax - 1));
        }
    }
}
