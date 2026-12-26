using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class BattleMechanicDslTests
{
    [Fact]
    public void AffinityChart_AndDamageModel_AreRulesetData()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("ember")
            .AddAffinity("bark")
            .SetAffinity("ember", "bark", 2m)
            .AddTechnique(new TechniqueDefinition("flare-lash")
            {
                DisplayName = "Flare Lash",
                AffinityId = "ember",
                CategoryId = "ranged",
                Power = 40,
                Accuracy = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["ember"], ["flare-lash"], health: 200, force: 30, guard: 10, speed: 20),
                TestCombatant.Create("beta", "right", ["bark"], ["jab"], health: 200, force: 30, guard: 10, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "flare-lash", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(80, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(result.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "flare-lash" &&
            c.BaseValue == 60 &&
            c.FinalValue == 120 &&
            c.Modifiers.Any(m => m.Label == "affinity.multiplier" && m.Operand == 2m));
    }

    [Fact]
    public void LevelScaledDamageModel_UsesLevelStatRatioAffinityAndSameAffinityBonus()
    {
        var rules = new RulesetBuilder("level-scaled-demo")
            .AddAffinity("spark")
            .AddAffinity("tide")
            .SetAffinity("spark", "tide", 2m)
            .WithStatSchema(new StatSchema(
                Health: "hp",
                Action: "speed",
                OffenseByCategory: new Dictionary<string, string>
                {
                    ["special"] = "specialAttack",
                    ["default"] = "attack",
                },
                DefenseByCategory: new Dictionary<string, string>
                {
                    ["special"] = "specialDefense",
                    ["default"] = "defense",
                }))
            .WithDamageModel(DamageModel.LevelScaled(defaultLevel: 50, levelStatId: "level"))
            .AddTechnique(new TechniqueDefinition("storm-bolt")
            {
                DisplayName = "Storm Bolt",
                AffinityId = "spark",
                CategoryId = "special",
                Power = 90,
                Accuracy = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                LeveledCombatant(
                    "alpha",
                    "left",
                    ["spark"],
                    ["storm-bolt"],
                    hp: 300,
                    attack: 75,
                    defense: 70,
                    specialAttack: 120,
                    specialDefense: 80,
                    speed: 100,
                    level: 50),
                LeveledCombatant(
                    "beta",
                    "right",
                    ["tide"],
                    ["storm-bolt"],
                    hp: 300,
                    attack: 75,
                    defense: 70,
                    specialAttack: 100,
                    specialDefense: 80,
                    speed: 90,
                    level: 50),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "storm-bolt", "beta"),
            TurnChoice.UseTechnique("beta", "storm-bolt", "alpha"));

        Assert.Equal(117, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(result.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "storm-bolt" &&
            c.BaseValue == 61 &&
            c.FinalValue == 183 &&
            c.Modifiers.Any(m => m.Label == "affinity.multiplier" && m.Operand == 2m) &&
            c.Modifiers.Any(m => m.Label == "same-affinity.multiplier" && m.Operand == 1.5m));
    }

    [Fact]
    public void TechniqueAffinityOverrides_ReplaceChartMultiplierForSpecificDefenderAffinities()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("ice")
            .AddAffinity("water")
            .SetAffinity("ice", "water", 0.5m)
            .AddTechnique(new TechniqueDefinition("frost-current")
            {
                DisplayName = "Frost Current",
                AffinityId = "ice",
                CategoryId = "ranged",
                Power = 70,
                Accuracy = 100,
                AffinityMultiplierOverrides = new Dictionary<string, decimal>
                {
                    ["water"] = 2m,
                },
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["ice"], ["frost-current"], health: 300, force: 100, guard: 80, speed: 20),
                TestCombatant.Create("beta", "right", ["water"], ["jab"], health: 300, force: 80, guard: 80, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "frost-current", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(120, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(result.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "frost-current" &&
            c.BaseValue == 90 &&
            c.FinalValue == 180 &&
            c.Modifiers.Any(m => m.Label == "affinity.multiplier" && m.Operand == 2m));
    }

    [Fact]
    public void Affinity_damage_trace_records_only_defender_affinities_that_changed_the_multiplier()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("spark")
            .AddAffinity("leaf")
            .AddAffinity("stone")
            .SetAffinity("spark", "stone", 2m)
            .AddTechnique(new TechniqueDefinition("spark-burst")
            {
                DisplayName = "Spark Burst",
                AffinityId = "spark",
                CategoryId = "ranged",
                Power = 40,
                Accuracy = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["spark"], ["spark-burst"], health: 200, force: 30, guard: 10, speed: 20),
                TestCombatant.Create("beta", "right", ["leaf", "stone"], ["jab"], health: 200, force: 30, guard: 10, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "spark-burst", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        var calculation = Assert.Single(result.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "spark-burst");
        var modifier = Assert.Single(calculation.Modifiers, x => x.Label == "affinity.multiplier");

        Assert.Equal(["stone"], modifier.Factors.Select(x => x.Id));
        Assert.Equal([2m], modifier.Factors.Select(x => x.Operand));
    }

    [Fact]
    public void TechniqueResources_DecrementOnUseAndBlockWhenEmpty()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("limited-blast")
            {
                DisplayName = "Limited Blast",
                CategoryId = "ranged",
                Power = 40,
                Accuracy = 100,
                BaseResource = 1,
                ResourceCost = 1,
            })
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "caster",
                "Caster",
                ["neutral"],
                new Dictionary<string, int>
                {
                    ["vitality"] = 120,
                    ["force"] = 30,
                    ["guard"] = 20,
                    ["tempo"] = 20,
                },
                ["limited-blast"],
                new Dictionary<string, string>()))
            .Build();

        var state = BattleState.Create(
            [
                rules.CreateCombatant("alpha", "left", "caster"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 120, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var first = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "limited-blast", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(0, first.State.GetCombatant("alpha").GetTechniqueResource("limited-blast"));
        Assert.Contains(first.Messages, m => m.Kind == BattleEventKind.TechniqueUsed && m.SourceId == "limited-blast");

        var second = engine.ExecuteRound(
            first.State,
            TurnChoice.UseTechnique("alpha", "limited-blast", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(first.State.GetCombatant("beta").CurrentHealth, second.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(second.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "alpha" &&
            m.SourceId == "limited-blast" &&
            m.DetailId == "resource.empty");
    }

    [Fact]
    public void ResourceExhaustionFallback_UsesConfiguredTechniqueWhenAllActiveTechniquesAreEmpty()
    {
        var rules = TestRules.BasicBuilder()
            .WithResourceExhaustionPolicy(new ResourceExhaustionPolicy("last-resort"))
            .AddTechnique(new TechniqueDefinition("limited-blast")
            {
                DisplayName = "Limited Blast",
                CategoryId = "ranged",
                Power = 40,
                Accuracy = 100,
                BaseResource = 0,
                ResourceCost = 1,
            })
            .AddTechnique(new TechniqueDefinition("last-resort")
            {
                DisplayName = "Last Resort",
                CategoryId = "melee",
                Power = 25,
                Accuracy = 100,
                ResourceCost = 0,
            })
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "caster",
                "Caster",
                ["neutral"],
                new Dictionary<string, int>
                {
                    ["vitality"] = 120,
                    ["force"] = 30,
                    ["guard"] = 20,
                    ["tempo"] = 20,
                },
                ["limited-blast"],
                new Dictionary<string, string>()))
            .Build();

        var state = BattleState.Create(
            [
                rules.CreateCombatant("alpha", "left", "caster"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 120, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "limited-blast", "beta"));

        Assert.Equal(85, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.ResourceFallbackUsed &&
            m.SubjectId == "alpha" &&
            m.TargetId == "beta" &&
            m.SourceId == "last-resort" &&
            m.DetailId == "limited-blast");
        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.TechniqueUsed && m.SourceId == "last-resort");
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "resource.empty");
    }

    [Fact]
    public void ResourceExhaustionFallback_DoesNotReplaceOneEmptyTechniqueWhenAnotherActiveTechniqueCanPay()
    {
        var rules = TestRules.BasicBuilder()
            .WithResourceExhaustionPolicy(new ResourceExhaustionPolicy("last-resort"))
            .AddTechnique(new TechniqueDefinition("limited-blast")
            {
                DisplayName = "Limited Blast",
                CategoryId = "ranged",
                Power = 40,
                Accuracy = 100,
                BaseResource = 0,
                ResourceCost = 1,
            })
            .AddTechnique(new TechniqueDefinition("backup-ray")
            {
                DisplayName = "Backup Ray",
                CategoryId = "ranged",
                Power = 30,
                Accuracy = 100,
                BaseResource = 1,
                ResourceCost = 1,
            })
            .AddTechnique(new TechniqueDefinition("last-resort")
            {
                DisplayName = "Last Resort",
                CategoryId = "melee",
                Power = 25,
                Accuracy = 100,
                ResourceCost = 0,
            })
            .AddCombatantArchetype(new CombatantArchetypeDefinition(
                "caster",
                "Caster",
                ["neutral"],
                new Dictionary<string, int>
                {
                    ["vitality"] = 120,
                    ["force"] = 30,
                    ["guard"] = 20,
                    ["tempo"] = 20,
                },
                ["limited-blast", "backup-ray"],
                new Dictionary<string, string>()))
            .Build();

        var state = BattleState.Create(
            [
                rules.CreateCombatant("alpha", "left", "caster"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 120, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "limited-blast", "beta"));

        Assert.Equal(120, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "alpha" &&
            m.SourceId == "limited-blast" &&
            m.DetailId == "resource.empty");
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.ResourceFallbackUsed);
    }

    [Fact]
    public void AccuracyBypass_AllowsTechniquesToHitWithoutRolling()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("certain-strike")
            {
                DisplayName = "Certain Strike",
                CategoryId = "melee",
                Power = 40,
                Accuracy = 0,
                BypassAccuracyCheck = true,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["certain-strike"], force: 30, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 120, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "certain-strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(70, result.State.GetCombatant("beta").CurrentHealth);
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.TechniqueMissed && m.SourceId == "certain-strike");
    }

    [Fact]
    public void ZeroAffinityDamage_AddsNoEffectMessageAndLeavesTargetHealthUnchanged()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("void")
            .AddAffinity("shell")
            .SetAffinity("void", "shell", 0m)
            .AddTechnique(new TechniqueDefinition("void-pulse")
            {
                DisplayName = "Void Pulse",
                AffinityId = "void",
                CategoryId = "ranged",
                Power = 40,
                Accuracy = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["void"], ["void-pulse"], force: 30, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["shell"], ["jab"], health: 120, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "void-pulse", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(120, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.TechniqueHadNoEffect &&
            m.SubjectId == "alpha" &&
            m.TargetId == "beta" &&
            m.SourceId == "void-pulse");
    }

    [Fact]
    public void StatStageAtom_ClampsAndAffectsDamageStats()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("focus-force")
            {
                DisplayName = "Focus Force",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.ModifyStatStage(EffectPhase.AfterAction, ActorSelector.User, "force", FormulaExpression.Constant(10)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("heavy-strike")
            {
                DisplayName = "Heavy Strike",
                CategoryId = "melee",
                Power = 40,
                Accuracy = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["focus-force", "heavy-strike"], health: 150, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 150, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var focused = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "focus-force", "alpha"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(6, focused.State.GetCombatant("alpha").GetStatStage("force"));

        var struck = engine.ExecuteRound(
            focused.State,
            TurnChoice.UseTechnique("alpha", "heavy-strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(50, struck.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void BurnToken_ModifiesPhysicalDamageAndDealsResidualDamage()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("burn", TokenScope.Combatant)
            {
                Tags = ["major-status"],
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(0.5m), "burn.physical-damage")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.TechniqueCategoryIs(["melee"]))),
                    EffectAtom.DealDamage(
                        EffectPhase.EndRound,
                        ActorSelector.SourceOwner,
                        FormulaExpression.Divide(
                            FormulaExpression.MaxHealth(ActorSelector.SourceOwner),
                            FormulaExpression.Constant(16)))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("heavy-strike")
            {
                DisplayName = "Heavy Strike",
                CategoryId = "melee",
                Power = 40,
                Accuracy = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["heavy-strike"], health: 100, force: 30, guard: 20, speed: 20)
                    .AddToken("burn"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "heavy-strike", "beta"));

        Assert.Equal(75, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(94, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(result.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "heavy-strike" &&
            c.FinalValue == 25 &&
            c.Modifiers.Any(m => m.Label == "burn.physical-damage" && m.Operand == 0.5m));
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.DamageApplied &&
            m.SubjectId == "alpha" &&
            m.SourceId == "burn" &&
            m.Value == 6);
    }

    [Fact]
    public void ParalysisToken_CanReduceActionStatAndBlockActionByChance()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("paralysis", TokenScope.Combatant)
            {
                Tags = ["major-status"],
                Effects =
                [
                    EffectAtom.ModifyActionStat(EffectPhase.PlanPriority, FormulaExpression.Constant(0.5m), "paralysis.action-stat")
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "paralysis")
                        .When(GuardExpression.SourceOwnerIsUser())
                        .WithChance(FormulaExpression.Constant(25)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("decisive-strike")
            {
                DisplayName = "Decisive Strike",
                CategoryId = "melee",
                Power = 80,
                Accuracy = 100,
            })
            .Build();

        var slowed = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["decisive-strike"], health: 30, force: 30, guard: 20, speed: 30)
                    .AddToken("paralysis"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 20),
            ],
            ["left", "right"]);

        var afterSpeedDrop = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            slowed,
            TurnChoice.UseTechnique("alpha", "decisive-strike", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.True(afterSpeedDrop.State.GetCombatant("alpha").IsDefeated);
        Assert.Equal(100, afterSpeedDrop.State.GetCombatant("beta").CurrentHealth);

        var blocked = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["decisive-strike"], health: 100, force: 30, guard: 20, speed: 30)
                    .AddToken("paralysis"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var afterFullParalysis = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            blocked,
            TurnChoice.UseTechnique("alpha", "decisive-strike", "beta"));

        Assert.Equal(100, afterFullParalysis.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(afterFullParalysis.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "alpha" &&
            m.DetailId == "paralysis");
    }

    [Fact]
    public void SleepPoisonAndFreezeTokens_BlockExpireDamageAndClearThroughReusableAtoms()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("sleep", TokenScope.Combatant)
            {
                Tags = ["major-status"],
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "sleep")
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddToken(new TokenDefinition("poison", TokenScope.Combatant)
            {
                Tags = ["major-status"],
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.EndRound,
                        ActorSelector.SourceOwner,
                        FormulaExpression.Divide(
                            FormulaExpression.MaxHealth(ActorSelector.SourceOwner),
                            FormulaExpression.Constant(8)))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddToken(new TokenDefinition("freeze", TokenScope.Combatant)
            {
                Tags = ["major-status"],
                Effects =
                [
                    EffectAtom.ClearToken(EffectPhase.BeforeAction, ActorSelector.User, "freeze")
                        .When(GuardExpression.SourceOwnerIsUser())
                        .WithChance(FormulaExpression.Constant(20)),
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "freeze")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.ActorHasToken(ActorSelector.User, "freeze"))),
                ],
            })
            .Build();

        var statused = BattleState.Create(
            [
                TestCombatant.Create("sleeper", "left", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 30)
                    .AddToken("sleep", duration: 1),
                TestCombatant.Create("poisoned", "right", ["neutral"], ["jab"], health: 80, force: 20, guard: 20, speed: 10)
                    .AddToken("poison"),
            ],
            ["left", "right"]);

        var afterSleepRound = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            statused,
            TurnChoice.UseTechnique("sleeper", "jab", "poisoned"));

        Assert.False(afterSleepRound.State.GetCombatant("sleeper").HasToken("sleep"));
        Assert.Equal(70, afterSleepRound.State.GetCombatant("poisoned").CurrentHealth);
        Assert.Contains(afterSleepRound.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "sleeper" &&
            m.DetailId == "sleep");
        Assert.Contains(afterSleepRound.Messages, m =>
            m.Kind == BattleEventKind.DamageApplied &&
            m.SubjectId == "poisoned" &&
            m.SourceId == "poison" &&
            m.Value == 10);

        var thawed = BattleState.Create(
            [
                TestCombatant.Create("frozen", "left", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 30)
                    .AddToken("freeze"),
                TestCombatant.Create("target", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var afterThaw = new BattleEngine(rules, new SequenceRandomSource([5])).ExecuteRound(
            thawed,
            TurnChoice.UseTechnique("frozen", "jab", "target"));

        Assert.False(afterThaw.State.GetCombatant("frozen").HasToken("freeze"));
        Assert.Equal(70, afterThaw.State.GetCombatant("target").CurrentHealth);

        var stillFrozen = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            thawed,
            TurnChoice.UseTechnique("frozen", "jab", "target"));

        Assert.True(stillFrozen.State.GetCombatant("frozen").HasToken("freeze"));
        Assert.Equal(100, stillFrozen.State.GetCombatant("target").CurrentHealth);
        Assert.Contains(stillFrozen.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "frozen" &&
            m.DetailId == "freeze");
    }

    [Fact]
    public void VolatileTokens_ModelFlinchConfusionAndFocusEnergy()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("flinch", TokenScope.Combatant)
            {
                Tags = ["volatile"],
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "flinch")
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddToken(new TokenDefinition("confusion", TokenScope.Combatant)
            {
                Tags = ["volatile"],
                Effects =
                [
                    EffectAtom.DamageAndFailAction(
                            EffectPhase.BeforeAction,
                            ActorSelector.User,
                            FormulaExpression.Divide(
                                FormulaExpression.MaxHealth(ActorSelector.User),
                                FormulaExpression.Constant(8)),
                            "confusion")
                        .When(GuardExpression.SourceOwnerIsUser())
                        .WithChance(FormulaExpression.Constant(100)),
                ],
            })
            .AddToken(new TokenDefinition("focus-energy", TokenScope.Combatant)
            {
                Tags = ["volatile"],
                Effects =
                [
                    EffectAtom.ModifyCriticalStage(EffectPhase.BeforeAction, FormulaExpression.Constant(4))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .Build();

        var flinched = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 30)
                    .AddToken("flinch", duration: 1),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var afterFlinch = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            flinched,
            TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.False(afterFlinch.State.GetCombatant("alpha").HasToken("flinch"));
        Assert.Equal(100, afterFlinch.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(afterFlinch.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "alpha" &&
            m.DetailId == "flinch");

        var confused = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 30)
                    .AddToken("confusion"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        var afterConfusion = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            confused,
            TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(88, afterConfusion.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(100, afterConfusion.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(afterConfusion.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "alpha" &&
            m.DetailId == "confusion");

        var focused = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], force: 20, guard: 20, speed: 30)
                    .AddToken("focus-energy"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var afterFocus = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            focused,
            TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(70, afterFocus.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(afterFocus.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "jab" &&
            c.Modifiers.Any(m => m.Label == "critical.multiplier"));
    }

    [Fact]
    public void LeechSeedToken_DamagesHolderAndHealsTokenSource()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("leech-seed", TokenScope.Combatant)
            {
                Tags = ["volatile"],
                Effects =
                [
                    EffectAtom.DealDamage(
                            EffectPhase.EndRound,
                            ActorSelector.SourceOwner,
                            FormulaExpression.Divide(
                                FormulaExpression.MaxHealth(ActorSelector.SourceOwner),
                                FormulaExpression.Constant(8)))
                        .When(GuardExpression.SourceOwnerIsUser()),
                    EffectAtom.Heal(
                            EffectPhase.EndRound,
                            ActorSelector.TokenSource,
                            FormulaExpression.Divide(
                                FormulaExpression.MaxHealth(ActorSelector.SourceOwner),
                                FormulaExpression.Constant(8)))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("seed")
            {
                DisplayName = "Seed",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "leech-seed"),
                ],
            })
            .Build();

        var seededAlpha = TestCombatant.Create("alpha", "left", ["neutral"], ["seed"], health: 100, speed: 30);
        seededAlpha.ApplyDamage(50);
        var state = BattleState.Create(
            [
                seededAlpha,
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 80, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "seed", "beta"));

        Assert.True(result.State.GetCombatant("beta").HasToken("leech-seed"));
        Assert.Equal(70, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(60, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.HealingApplied &&
            m.SubjectId == "alpha" &&
            m.SourceId == "leech-seed" &&
            m.Value == 10);
    }

    [Fact]
    public void TrappingAndInvulnerabilityTokens_BlockSwitchesAndHostileActions()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("trapped", TokenScope.Combatant)
            {
                Tags = ["volatile"],
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "trapped")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.IsSwitchAction())),
                ],
            })
            .AddToken(new TokenDefinition("invulnerable", TokenScope.Combatant)
            {
                Tags = ["volatile"],
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "invulnerable")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.TechniqueHasTag("hostile"))),
                ],
            })
            .Build();

        var trapped = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 30)
                    .AddToken("trapped"),
                TestCombatant.Create("alpha2", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var afterSwitchAttempt = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            trapped,
            TurnChoice.Switch("alpha", "alpha2"));

        Assert.Equal("alpha", afterSwitchAttempt.State.GetSide("left").ActiveCombatantId);
        Assert.Contains(afterSwitchAttempt.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "alpha" &&
            m.DetailId == "trapped");

        var invulnerable = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, speed: 10)
                    .AddToken("invulnerable"),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 30),
            ],
            ["left", "right"]);

        var afterAttack = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            invulnerable,
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(100, afterAttack.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(afterAttack.Messages, m =>
            m.Kind == BattleEventKind.ActionFailed &&
            m.SubjectId == "beta" &&
            m.TargetId == "alpha" &&
            m.DetailId == "invulnerable");
    }

    [Fact]
    public void FieldWeatherTokens_ModifyDamageAndApplyResidualDamage()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("fire")
            .AddAffinity("water")
            .AddAffinity("rock", tags: ["sandstorm-immune"])
            .AddToken(new TokenDefinition("sun", TokenScope.Field)
            {
                Tags = ["weather"],
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(1.5m), "sun.fire-damage")
                        .When(GuardExpression.TechniqueAffinityIs(["fire"])),
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(0.5m), "sun.water-damage")
                        .When(GuardExpression.TechniqueAffinityIs(["water"])),
                ],
            })
            .AddToken(new TokenDefinition("sandstorm", TokenScope.Field)
            {
                Tags = ["weather"],
                Effects =
                [
                    EffectAtom.DealDamage(
                            EffectPhase.EndRound,
                            ActorSelector.User,
                            FormulaExpression.Divide(
                                FormulaExpression.MaxHealth(ActorSelector.User),
                                FormulaExpression.Constant(16)))
                        .When(GuardExpression.Not(GuardExpression.ActorHasAffinityTag(ActorSelector.User, "sandstorm-immune"))),
                ],
            })
            .AddTechnique(new TechniqueDefinition("flame")
            {
                DisplayName = "Flame",
                AffinityId = "fire",
                CategoryId = "ranged",
                Power = 40,
                Accuracy = 100,
            })
            .Build();

        var sunState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["fire"], ["flame"], health: 100, force: 30, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("sun");

        var sunResult = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            sunState,
            TurnChoice.UseTechnique("alpha", "flame", "beta"));

        Assert.Equal(25, sunResult.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(sunResult.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "flame" &&
            c.Modifiers.Any(m => m.Label == "sun.fire-damage" && m.Operand == 1.5m));

        var sandState = BattleState.Create(
            [
                TestCombatant.Create("neutral", "left", ["neutral"], ["jab"], health: 160, speed: 20),
                TestCombatant.Create("stoneward", "right", ["rock"], ["jab"], health: 160, speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("sandstorm");

        var sandResult = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(sandState);

        Assert.Equal(150, sandResult.State.GetCombatant("neutral").CurrentHealth);
        Assert.Equal(160, sandResult.State.GetCombatant("stoneward").CurrentHealth);
        Assert.Contains(sandResult.Messages, m =>
            m.Kind == BattleEventKind.DamageApplied &&
            m.SubjectId == "neutral" &&
            m.SourceId == "sandstorm" &&
            m.Value == 10);
    }

    [Fact]
    public void WeatherTechnique_ReplacesPreviousWeatherFieldToken()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("sun", TokenScope.Field) { Tags = ["weather"] })
            .AddToken(new TokenDefinition("rain", TokenScope.Field) { Tags = ["weather"] })
            .AddTechnique(new TechniqueDefinition("sunny-day")
            {
                DisplayName = "Sunny Day",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.ClearToken(EffectPhase.AfterAction, ActorSelector.Field, "rain"),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Field, "sun", duration: 5),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["sunny-day"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("rain");

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "sunny-day", "alpha"));

        Assert.Contains(result.State.FieldTokens, token => token.Id == "sun");
        Assert.DoesNotContain(result.State.FieldTokens, token => token.Id == "rain");
    }

    [Fact]
    public void FieldTerrainTokens_BlockGroundedStatusWhileAllowingAirborneTargets()
    {
        var canSleepUnderElectricTerrain = GuardExpression.Any(
            GuardExpression.Not(GuardExpression.FieldHasToken("electric-terrain")),
            GuardExpression.ActorHasAffinityTag(ActorSelector.Target, "airborne"));
        var canStatusUnderMistyTerrain = GuardExpression.Any(
            GuardExpression.Not(GuardExpression.FieldHasToken("misty-terrain")),
            GuardExpression.ActorHasAffinityTag(ActorSelector.Target, "airborne"));
        var rules = TestRules.BasicBuilder()
            .AddAffinity("sky", tags: ["airborne"])
            .AddToken(new TokenDefinition("sleep", TokenScope.Combatant) { Tags = ["major-status"] })
            .AddToken(new TokenDefinition("poison", TokenScope.Combatant) { Tags = ["major-status"] })
            .AddToken(new TokenDefinition("electric-terrain", TokenScope.Field) { Tags = ["terrain"] })
            .AddToken(new TokenDefinition("misty-terrain", TokenScope.Field) { Tags = ["terrain"] })
            .AddTechnique(new TechniqueDefinition("drowse-dust")
            {
                DisplayName = "Drowse Dust",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "sleep")
                        .When(canSleepUnderElectricTerrain),
                ],
            })
            .AddTechnique(new TechniqueDefinition("toxic-mist")
            {
                DisplayName = "Toxic Mist",
                CategoryId = "utility",
                Power = 0,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "poison")
                        .When(canStatusUnderMistyTerrain),
                ],
            })
            .Build();

        var electricState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["drowse-dust"], speed: 20),
                TestCombatant.Create("grounded", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("electric-terrain");

        var groundedResult = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            electricState,
            TurnChoice.UseTechnique("alpha", "drowse-dust", "grounded"));

        Assert.False(groundedResult.State.GetCombatant("grounded").HasToken("sleep"));

        var airborneState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["drowse-dust"], speed: 20),
                TestCombatant.Create("airborne", "right", ["sky"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("electric-terrain");

        var airborneResult = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            airborneState,
            TurnChoice.UseTechnique("alpha", "drowse-dust", "airborne"));

        Assert.True(airborneResult.State.GetCombatant("airborne").HasToken("sleep"));

        var mistyState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["toxic-mist"], speed: 20),
                TestCombatant.Create("grounded", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("misty-terrain");

        var mistyResult = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            mistyState,
            TurnChoice.UseTechnique("alpha", "toxic-mist", "grounded"));

        Assert.False(mistyResult.State.GetCombatant("grounded").HasToken("poison"));
    }

    [Fact]
    public void TokenApplicationBlocker_PreventsMatchingTaggedToken()
    {
        const string json = """
        {
          "id": "token-application-block-pack",
          "ruleset": {
            "id": "token-application-block-rules",
            "statSchema": {
              "health": "vitality",
              "action": "tempo",
              "offenseByCategory": { "utility": "force", "default": "force" },
              "defenseByCategory": { "utility": "guard", "default": "guard" }
            },
            "tokens": [
              {
                "id": "safeguard",
                "scope": "side",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "blockTokenApplication",
                    "target": "targetSide",
                    "tokenTag": "major-status"
                  }
                ]
              },
              { "id": "sleep", "scope": "combatant", "tags": [ "major-status" ] }
            ],
            "techniques": [
              {
                "id": "drowse-dust",
                "displayName": "Drowse Dust",
                "categoryId": "utility",
                "power": 0,
                "accuracy": 100,
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "applyToken",
                    "target": "target",
                    "tokenId": "sleep"
                  }
                ]
              }
            ]
          }
        }
        """;
        var rules = Content.ContentPackLoader.LoadJson(json).Ruleset;
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["drowse-dust"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        state.GetSide("right").Tokens.Add(new StateToken("safeguard"));

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "drowse-dust", "beta"));

        Assert.False(result.State.GetCombatant("beta").HasToken("sleep"));
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.TokenApplicationBlocked &&
            m.SubjectId == "beta" &&
            m.SourceId == "drowse-dust" &&
            m.DetailId == "sleep");
        Assert.DoesNotContain(result.Messages, m => m.Kind == BattleEventKind.TokenApplied && m.DetailId == "sleep");
    }

    [Fact]
    public void TerrainTechnique_ReplacesPreviousTerrainFieldToken()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("electric-terrain", TokenScope.Field) { Tags = ["terrain"] })
            .AddToken(new TokenDefinition("misty-terrain", TokenScope.Field) { Tags = ["terrain"] })
            .AddTechnique(new TechniqueDefinition("electric-surge")
            {
                DisplayName = "Electric Surge",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.ClearToken(EffectPhase.AfterAction, ActorSelector.Field, "misty-terrain"),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Field, "electric-terrain", duration: 5),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["electric-surge"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"])
            .AddFieldToken("misty-terrain");

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "electric-surge", "alpha"));

        Assert.Contains(result.State.FieldTokens, token => token.Id == "electric-terrain");
        Assert.DoesNotContain(result.State.FieldTokens, token => token.Id == "misty-terrain");
    }

    [Fact]
    public void SideScreensAndRapidSpinClearing_UseSideTokensAndClearTokenAtoms()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("light-screen", TokenScope.Side)
            {
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(0.5m), "light-screen.special-damage")
                        .When(GuardExpression.All(
                            GuardExpression.SourceSideIsTargetSide(),
                            GuardExpression.TechniqueCategoryIs(["ranged"]))),
                ],
            })
            .AddToken(new TokenDefinition("spikes", TokenScope.Side))
            .AddTechnique(new TechniqueDefinition("special-bolt")
            {
                DisplayName = "Special Bolt",
                CategoryId = "ranged",
                Power = 40,
                Accuracy = 100,
            })
            .AddTechnique(new TechniqueDefinition("rapid-spin")
            {
                DisplayName = "Rapid Spin",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ClearToken(EffectPhase.AfterAction, ActorSelector.UserSide, "spikes"),
                ],
            })
            .Build();

        var screened = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["rapid-spin"], health: 100, force: 20, guard: 20, speed: 10),
                TestCombatant.Create("beta", "right", ["neutral"], ["special-bolt"], health: 100, force: 30, guard: 20, speed: 20),
            ],
            ["left", "right"]);
        screened.GetSide("left").Tokens.Add(new StateToken("light-screen"));

        var afterScreenedHit = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            screened,
            TurnChoice.UseTechnique("beta", "special-bolt", "alpha"));

        Assert.Equal(75, afterScreenedHit.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(afterScreenedHit.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "special-bolt" &&
            c.Modifiers.Any(m => m.Label == "light-screen.special-damage" && m.Operand == 0.5m));

        var hazarded = BattleState.Create(
            [
                TestCombatant.Create("spinner", "left", ["neutral"], ["rapid-spin"], speed: 20),
                TestCombatant.Create("target", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        hazarded.GetSide("left").Tokens.Add(new StateToken("spikes"));

        var afterSpin = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            hazarded,
            TurnChoice.UseTechnique("spinner", "rapid-spin", "target"));

        Assert.False(afterSpin.State.GetSide("left").HasToken("spikes"));
        Assert.Contains(afterSpin.Messages, m =>
            m.Kind == BattleEventKind.TokenCleared &&
            m.SubjectId == "spinner" &&
            m.DetailId == "spikes");
    }

    [Fact]
    public void LayeredSideHazards_UseSideTokenStacksForSwitchInDamage()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("spikes", TokenScope.Side)
            {
                Effects =
                [
                    EffectAtom.DealDamage(
                        EffectPhase.SwitchIn,
                        ActorSelector.Incoming,
                        FormulaExpression.Divide(
                            FormulaExpression.MaxHealth(ActorSelector.Incoming),
                            FormulaExpression.Divide(
                                FormulaExpression.Constant(8),
                                FormulaExpression.TokenStacks(ActorSelector.TargetSide, "spikes")))),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create("gamma", "right", ["neutral"], ["jab"], health: 96, speed: 10),
            ],
            ["left", "right"]);
        state.GetSide("right").Tokens.Add(new StateToken("spikes", stacks: 2));

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.Switch("beta", "gamma"));

        Assert.Equal(72, result.State.GetCombatant("gamma").CurrentHealth);
    }

    [Fact]
    public void AccuracyAndEvasionStages_ModifyHitChance()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("evasive-step")
            {
                DisplayName = "Evasive Step",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.ModifyStatStage(EffectPhase.AfterAction, ActorSelector.User, "evasion", FormulaExpression.Constant(6)),
                ],
            })
            .AddTechnique(new TechniqueDefinition("clean-hit")
            {
                DisplayName = "Clean Hit",
                CategoryId = "melee",
                Power = 40,
                Accuracy = 100,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["clean-hit"], force: 30, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["evasive-step"], health: 120, force: 20, guard: 20, speed: 30),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "clean-hit", "beta"),
            TurnChoice.UseTechnique("beta", "evasive-step", "beta"));

        Assert.Equal(6, result.State.GetCombatant("beta").GetStatStage("evasion"));
        Assert.Equal(120, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.TechniqueMissed && m.SourceId == "clean-hit");
    }

    [Fact]
    public void GuardTechnique_BlocksHostileIncomingAction_AndConsecutiveUseCanFail()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("guarded", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "guard.block")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.TechniqueHasTag("hostile")))
                ],
            })
            .AddToken(new TokenDefinition("guard-chain", TokenScope.Combatant))
            .AddTechnique(new TechniqueDefinition("guard")
            {
                DisplayName = "Guard",
                CategoryId = "utility",
                Priority = 4,
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "guarded", duration: 1)
                        .WithChance(FormulaExpression.Divide(
                            FormulaExpression.Constant(100),
                            FormulaExpression.Pow(
                                FormulaExpression.Constant(3),
                                FormulaExpression.TokenStacks(ActorSelector.User, "guard-chain")))),
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "guard-chain", stacks: 1),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["guard"], speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([99]));
        var first = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "guard", "alpha"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(100, first.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(first.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "guard.block");

        var second = engine.ExecuteRound(
            first.State,
            TurnChoice.UseTechnique("alpha", "guard", "alpha"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(80, second.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(second.Messages, m => m.Kind == BattleEventKind.ChanceFailed && m.SourceId == "guard");
    }

    [Fact]
    public void TraitEffects_AreCollectedAsDataDefinedSpecialCategories()
    {
        var rules = TestRules.BasicBuilder()
            .AddTrait(new TraitDefinition("shock-skin", "innate")
            {
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "shock-skin.block")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.TechniqueHasTag("hostile"))),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["innate"] = "shock-skin" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(100, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "shock-skin.block");
    }

    [Fact]
    public void TraitSlots_CanModelSwitchInAndSwitchOutPassives()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("burn", TokenScope.Combatant) { Tags = ["major-status"] })
            .AddTrait(new TraitDefinition("opening-glare", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchIn),
                    EffectAtom.ModifyStatStage(EffectPhase.SwitchIn, ActorSelector.OpponentActive, "force", FormulaExpression.Constant(-1)),
                ],
            })
            .AddTrait(new TraitDefinition("cleansing-aura", "passive")
            {
                Effects =
                [
                    EffectAtom.ClearTokensByTag(EffectPhase.SwitchOut, ActorSelector.SourceOwner, "major-status"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "cleansing-aura" }).AddToken("burn"),
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "opening-glare" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], force: 30, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechnique("beta", "jab", "gamma"));

        Assert.False(result.State.GetCombatant("alpha").HasToken("burn"));
        Assert.Equal(-1, result.State.GetCombatant("beta").GetStatStage("force"));
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.TraitActivated &&
            m.SubjectId == "gamma" &&
            m.SourceId == "opening-glare");
    }

    [Fact]
    public void Replacement_AfterActiveDefeat_SwitchesInReserveAndFiresSwitchInEffects()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("opening-glare", "passive")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.SwitchIn),
                    EffectAtom.ModifyStatStage(EffectPhase.SwitchIn, ActorSelector.OpponentActive, "force", FormulaExpression.Constant(-1)),
                ],
            })
            .Build();

        var alpha = TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]);
        alpha.Defeat();
        var state = BattleState.Create(
            [
                alpha,
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "opening-glare" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], force: 30),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0]))
            .ReplaceDefeatedActiveCombatant(state, "left", "gamma");

        Assert.Equal("gamma", result.State.GetSide("left").ActiveCombatantId);
        Assert.Equal(1, result.State.RoundNumber);
        Assert.Equal(-1, result.State.GetCombatant("beta").GetStatStage("force"));
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.CombatantSwitched &&
            m.SubjectId == "alpha" &&
            m.TargetId == "gamma" &&
            m.SourceId == "replacement");
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.TraitActivated &&
            m.SubjectId == "gamma" &&
            m.SourceId == "opening-glare");
    }

    [Fact]
    public void SideTargetedTechnique_HitsCurrentActiveAfterVoluntarySwitch()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, guard: 20, speed: 20),
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], health: 100, guard: 20, speed: 10),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 5),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.Switch("alpha", "gamma"),
            TurnChoice.UseTechniqueAgainstSide("beta", "jab", "left"));

        Assert.Equal(100, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(70, result.State.GetCombatant("gamma").CurrentHealth);
    }

    [Fact]
    public void VoluntarySwitch_RejectsDefeatedIncomingCombatant()
    {
        var rules = TestRules.BasicBuilder().Build();
        var gamma = TestCombatant.Create("gamma", "left", ["neutral"], ["jab"]);
        gamma.Defeat();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                gamma,
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
                state,
                TurnChoice.Switch("alpha", "gamma")));
        Assert.Contains("defeated", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ForceSwitch_EjectsTargetIntoFirstLivingReserve()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("drag-away")
            {
                DisplayName = "Drag Away",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.ForceSwitch(EffectPhase.AfterAction, ActorSelector.Target),
                ],
            })
            .Build();

        var defeatedReserve = TestCombatant.Create("delta", "right", ["neutral"], ["jab"], speed: 5);
        defeatedReserve.Defeat();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["drag-away"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                defeatedReserve,
                TestCombatant.Create("gamma", "right", ["neutral"], ["jab"], speed: 5),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "drag-away", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal("gamma", result.State.GetSide("right").ActiveCombatantId);
        Assert.Equal(100, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.CombatantSwitched &&
            m.SubjectId == "beta" &&
            m.TargetId == "gamma" &&
            m.SourceId == "drag-away");
    }

    [Fact]
    public void ForceSwitch_RandomLivingPolicyUsesBattleRandomSource()
    {
        const string json = """
        {
          "id": "force-switch-random-pack",
          "ruleset": {
            "id": "force-switch-random-rules",
            "techniques": [
              {
                "id": "drag-away",
                "displayName": "Drag Away",
                "categoryId": "utility",
                "effects": [
                  {
                    "phase": "afterAction",
                    "kind": "forceSwitch",
                    "target": "target",
                    "replacementPolicy": "randomLiving"
                  }
                ]
              },
              {
                "id": "jab",
                "displayName": "Jab",
                "categoryId": "physical",
                "power": 20,
                "accuracy": 100
              }
            ]
          }
        }
        """;
        var rules = Content.ContentPackLoader.LoadJson(json).Ruleset;

        var defeatedReserve = TestCombatant.Create("delta", "right", ["neutral"], ["jab"], speed: 5);
        defeatedReserve.Defeat();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["drag-away"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create("gamma", "right", ["neutral"], ["jab"], speed: 5),
                defeatedReserve,
                TestCombatant.Create("epsilon", "right", ["neutral"], ["jab"], speed: 5),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([1])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "drag-away", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal("epsilon", result.State.GetSide("right").ActiveCombatantId);
        Assert.Contains(result.Messages, m =>
            m.Kind == BattleEventKind.CombatantSwitched &&
            m.SubjectId == "beta" &&
            m.TargetId == "epsilon" &&
            m.SourceId == "drag-away");
    }

    [Fact]
    public void ForceSwitch_ClearsEjectedActorsPendingContinuation()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("drag-away")
            {
                DisplayName = "Drag Away",
                CategoryId = "utility",
                Effects =
                [
                    EffectAtom.ForceSwitch(EffectPhase.AfterAction, ActorSelector.Target),
                ],
            })
            .AddTechnique(new TechniqueDefinition("charged-ray")
            {
                DisplayName = "Charged Ray",
                CategoryId = "ranged",
                Power = 80,
                Effects =
                [
                    EffectAtom.QueueContinuation(EffectPhase.BeforeAction, "charged-ray", "charged-ray.charge")
                        .When(GuardExpression.Not(GuardExpression.IsContinuationRelease())),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["drag-away"], health: 100, speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["charged-ray", "jab"], speed: 10),
                TestCombatant.Create("gamma", "right", ["neutral"], ["jab"], speed: 5),
            ],
            ["left", "right"]);
        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        var charging = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("beta", "charged-ray", "alpha"));
        var ejected = engine.ExecuteRound(
            charging.State,
            TurnChoice.UseTechnique("alpha", "drag-away", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal("gamma", ejected.State.GetSide("right").ActiveCombatantId);
        Assert.Null(ejected.State.GetCombatant("beta").PendingTechniqueId);
        Assert.Equal(100, ejected.State.GetCombatant("alpha").CurrentHealth);
    }

    [Theory]
    [InlineData(EffectPhase.BeforeAction)]
    [InlineData(EffectPhase.BeforeAccuracy)]
    public void Blocked_continuation_release_lets_the_combatant_choose_another_technique_next_round(EffectPhase blockedPhase)
    {
        var rules = ChargedRayBuilder()
            .AddToken(new TokenDefinition("stunned", TokenScope.Combatant)
            {
                Effects =
                [
                    EffectAtom.FailAction(blockedPhase, "stunned.block").When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .Build();
        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var charging = engine.ExecuteRound(ChargedRayDuel(), TurnChoice.UseTechnique("alpha", "charged-ray", "beta"));
        charging.State.GetCombatant("alpha").Tokens.Add(new StateToken("stunned", duration: 1));

        var blocked = engine.ExecuteRound(charging.State, TurnChoice.UseTechnique("alpha", "charged-ray", "beta"));
        var next = engine.ExecuteRound(blocked.State, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Contains(blocked.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "stunned.block");
        Assert.Null(blocked.State.GetCombatant("alpha").PendingTechniqueId);
        Assert.Contains(next.Messages, m => m.Kind == BattleEventKind.TechniqueUsed && m.SourceId == "jab");
    }

    [Fact]
    public void Continuation_release_that_queues_another_continuation_keeps_the_new_one()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("long-charge")
            {
                DisplayName = "Long Charge",
                CategoryId = "ranged",
                Power = 80,
                Effects =
                [
                    EffectAtom.QueueContinuation(EffectPhase.BeforeAction, "long-charge", "long-charge.first")
                        .When(GuardExpression.Not(GuardExpression.IsContinuationRelease())),
                    EffectAtom.QueueContinuation(EffectPhase.BeforeAction, "charged-ray", "long-charge.second")
                        .When(GuardExpression.IsContinuationRelease()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("charged-ray")
            {
                DisplayName = "Charged Ray",
                CategoryId = "ranged",
                Power = 80,
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["long-charge", "charged-ray"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200),
            ],
            ["left", "right"]);
        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));

        var first = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "long-charge", "beta"));
        var second = engine.ExecuteRound(first.State, TurnChoice.UseTechnique("alpha", "long-charge", "beta"));

        Assert.Equal("charged-ray", second.State.GetCombatant("alpha").PendingTechniqueId);
    }

    private static BattleState ChargedRayDuel() => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["charged-ray", "jab"], speed: 20),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, speed: 10),
        ],
        ["left", "right"]);

    private static RulesetBuilder ChargedRayBuilder() => TestRules.BasicBuilder()
        .AddTechnique(new TechniqueDefinition("charged-ray")
        {
            DisplayName = "Charged Ray",
            CategoryId = "ranged",
            Power = 80,
            Effects =
            [
                EffectAtom.QueueContinuation(EffectPhase.BeforeAction, "charged-ray", "charged-ray.charge")
                    .When(GuardExpression.Not(GuardExpression.IsContinuationRelease())),
            ],
        });

    [Fact]
    public void EquipmentTraits_CanHealAndConsumeTheirSlot()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddToken(new TokenDefinition("burn", TokenScope.Combatant) { Tags = ["major-status"] })
            .AddTrait(new TraitDefinition("renewal-charm", "equipment")
            {
                Effects =
                [
                    EffectAtom.Heal(
                        EffectPhase.EndRound,
                        ActorSelector.SourceOwner,
                        FormulaExpression.Divide(
                            FormulaExpression.MaxHealth(ActorSelector.SourceOwner),
                            FormulaExpression.Constant(16)))
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddTrait(new TraitDefinition("purge-charm", "equipment")
            {
                Effects =
                [
                    EffectAtom.ActivateTrait(EffectPhase.EndRound)
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.ActorHasTokenTag(ActorSelector.SourceOwner, "major-status"))),
                    EffectAtom.ClearTraitSlot(EffectPhase.EndRound, ActorSelector.SourceOwner, "equipment")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.ActorHasTokenTag(ActorSelector.SourceOwner, "major-status"))),
                    EffectAtom.ClearTokensByTag(EffectPhase.EndRound, ActorSelector.SourceOwner, "major-status")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.ActorHasTokenTag(ActorSelector.SourceOwner, "major-status"))),
                ],
            })
            .Build();

        var healingState = BattleState.Create(
            [
                WithHealth(TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    health: 160,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "renewal-charm" }), 144),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 160),
            ],
            ["left", "right"]);

        var healed = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            healingState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(134, healed.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(healed.Messages, m =>
            m.Kind == BattleEventKind.HealingApplied &&
            m.SubjectId == "alpha" &&
            m.SourceId == "renewal-charm" &&
            m.Value == 10);

        var consumableState = BattleState.Create(
            [
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    health: 160,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "purge-charm" }).AddToken("burn"),
                TestCombatant.Create("delta", "right", ["neutral"], ["jab"], health: 160),
            ],
            ["left", "right"]);

        var consumed = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            consumableState,
            TurnChoice.UseTechnique("gamma", "jab", "delta"),
            TurnChoice.UseTechnique("delta", "jab", "gamma"));

        Assert.False(consumed.State.GetCombatant("gamma").HasToken("burn"));
        Assert.False(consumed.State.GetCombatant("gamma").TraitsBySlot.ContainsKey("equipment"));
        Assert.Contains(consumed.Messages, m =>
            m.Kind == BattleEventKind.TraitActivated &&
            m.SubjectId == "gamma" &&
            m.SourceId == "purge-charm");
    }

    [Fact]
    public void TraitEffects_CanModifyActionOrderDamageAndReactAfterHits()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("equipment"))
            .AddToken(new TokenDefinition("paralysis", TokenScope.Combatant) { Tags = ["major-status"] })
            .AddTrait(new TraitDefinition("tempo-band", "equipment")
            {
                Effects =
                [
                    EffectAtom.ModifyActionStat(EffectPhase.PlanPriority, FormulaExpression.Constant(1.5m), "tempo-band.speed")
                        .When(GuardExpression.SourceOwnerIsUser()),
                ],
            })
            .AddTrait(new TraitDefinition("force-band", "equipment")
            {
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(1.5m), "force-band.damage")
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsUser(),
                            GuardExpression.TechniqueCategoryIs(["melee"]))),
                ],
            })
            .AddTrait(new TraitDefinition("shock-skin", "passive")
            {
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterHit, ActorSelector.User, "paralysis")
                        .WithChance(FormulaExpression.Constant(100))
                        .When(GuardExpression.All(
                            GuardExpression.SourceOwnerIsTarget(),
                            GuardExpression.DamageDealt(),
                            GuardExpression.TechniqueCategoryIs(["melee"]))),
                ],
            })
            .Build();

        var speedState = BattleState.Create(
            [
                TestCombatant.Create(
                    "alpha",
                    "left",
                    ["neutral"],
                    ["jab"],
                    force: 100,
                    guard: 0,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "tempo-band" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 100, guard: 0, speed: 12),
            ],
            ["left", "right"]);

        var ordered = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            speedState,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.True(ordered.State.GetCombatant("beta").IsDefeated);
        Assert.Equal(100, ordered.State.GetCombatant("alpha").CurrentHealth);

        var damageState = BattleState.Create(
            [
                TestCombatant.Create(
                    "gamma",
                    "left",
                    ["neutral"],
                    ["jab"],
                    health: 200,
                    force: 30,
                    guard: 10,
                    traitsBySlot: new Dictionary<string, string> { ["equipment"] = "force-band" }),
                TestCombatant.Create(
                    "delta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 200,
                    force: 20,
                    guard: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "shock-skin" }),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            damageState,
            TurnChoice.UseTechnique("gamma", "jab", "delta"),
            TurnChoice.UseTechnique("delta", "jab", "gamma"));

        Assert.Contains(result.Calculations, c =>
            c.SourceId == "jab" &&
            c.TargetId == "delta" &&
            c.FinalValue == 60 &&
            c.Modifiers.Any(m => m.Label == "force-band.damage" && m.Operand == 1.5m));
        Assert.True(result.State.GetCombatant("gamma").HasToken("paralysis"));
    }

    [Fact]
    public void ConditionalPriorityAttack_FailsWhenTargetDidNotChooseDamagingActionOrAlreadyActed()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("ambush")
            {
                DisplayName = "Ambush",
                CategoryId = "melee",
                Power = 70,
                Priority = 1,
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "ambush.failed")
                        .When(GuardExpression.Any(
                            GuardExpression.TargetAlreadyActed(),
                            GuardExpression.Not(GuardExpression.TargetPlannedCategoryIs(["melee", "ranged"])))),
                ],
            })
            .AddTechnique(new TechniqueDefinition("focus")
            {
                DisplayName = "Focus",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["ambush"], force: 30, guard: 10, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["focus", "jab"], force: 30, guard: 10, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var failed = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "ambush", "beta"),
            TurnChoice.UseTechnique("beta", "focus", "beta"));

        Assert.Equal(100, failed.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(failed.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "ambush.failed");

        var hits = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "ambush", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(10, hits.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void MultiHitAtom_RepeatsDamageResolutionWithInspectableHitTraces()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("triple-spark")
            {
                DisplayName = "Triple Spark",
                CategoryId = "ranged",
                Power = 10,
                Effects =
                [
                    EffectAtom.SetHitCount(EffectPhase.DetermineHitCount, FormulaExpression.Constant(3)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["triple-spark"], force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "triple-spark", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(70, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(3, result.Calculations.Count(c => c.Kind == CalculationKind.Damage && c.SourceId == "triple-spark"));
        Assert.Contains(result.Calculations, c => c.HitNumber == 3 && c.FinalValue == 10);
    }

    [Fact]
    public void MultiHitAtom_CanUseWeightedRandomHitCounts()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("scatter-sparks")
            {
                DisplayName = "Scatter Sparks",
                CategoryId = "ranged",
                Power = 10,
                Effects =
                [
                    EffectAtom.SetHitCount(
                        EffectPhase.DetermineHitCount,
                        FormulaExpression.WeightedRandom(
                            new WeightedFormulaChoice(2, 35),
                            new WeightedFormulaChoice(3, 35),
                            new WeightedFormulaChoice(4, 15),
                            new WeightedFormulaChoice(5, 15))),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["scatter-sparks"], force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0, 35, 70, 85]));
        var hitCounts = new[]
            {
                engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "scatter-sparks", "beta")),
                engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "scatter-sparks", "beta")),
                engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "scatter-sparks", "beta")),
                engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "scatter-sparks", "beta")),
            }
            .Select(result => result.Calculations.Count(c => c.Kind == CalculationKind.Damage && c.SourceId == "scatter-sparks"))
            .ToArray();

        Assert.Equal([2, 3, 4, 5], hitCounts);
    }

    [Fact]
    public void DamageDealtFormula_CanDriveDrainAndRecoilEffects()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("vital-siphon")
            {
                CategoryId = "ranged",
                Power = 50,
                Effects =
                [
                    EffectAtom.Heal(
                            EffectPhase.AfterAction,
                            ActorSelector.User,
                            FormulaExpression.Max(
                                FormulaExpression.Constant(1),
                                FormulaExpression.Divide(FormulaExpression.DamageDealt(), FormulaExpression.Constant(2))))
                        .When(GuardExpression.DamageDealt()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("risk-charge")
            {
                CategoryId = "melee",
                Power = 50,
                Effects =
                [
                    EffectAtom.DealDamage(
                            EffectPhase.AfterAction,
                            ActorSelector.User,
                            FormulaExpression.Max(
                                FormulaExpression.Constant(1),
                                FormulaExpression.Divide(FormulaExpression.DamageDealt(), FormulaExpression.Constant(4))))
                        .When(GuardExpression.DamageDealt()),
                ],
            })
            .Build();

        var drainState = BattleState.Create(
            [
                WithHealth(TestCombatant.Create("alpha", "left", ["neutral"], ["vital-siphon"], health: 160, force: 30), 80),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200),
            ],
            ["left", "right"]);

        var drained = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            drainState,
            TurnChoice.UseTechnique("alpha", "vital-siphon", "beta"));

        Assert.Equal(140, drained.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(110, drained.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(drained.Messages, message =>
            message.Kind == BattleEventKind.HealingApplied &&
            message.SubjectId == "alpha" &&
            message.SourceId == "vital-siphon" &&
            message.Value == 30);

        var recoilState = BattleState.Create(
            [
                TestCombatant.Create("gamma", "left", ["neutral"], ["risk-charge"], health: 160, force: 30),
                TestCombatant.Create("delta", "right", ["neutral"], ["jab"], health: 200),
            ],
            ["left", "right"]);

        var recoiled = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            recoilState,
            TurnChoice.UseTechnique("gamma", "risk-charge", "delta"));

        Assert.Equal(140, recoiled.State.GetCombatant("delta").CurrentHealth);
        Assert.Equal(145, recoiled.State.GetCombatant("gamma").CurrentHealth);
        Assert.Contains(recoiled.Messages, message =>
            message.Kind == BattleEventKind.DamageApplied &&
            message.SubjectId == "gamma" &&
            message.SourceId == "risk-charge" &&
            message.Value == 15);
    }

    [Fact]
    public void MaxHealthFormula_CanDriveSelfRecoveryAfterSuccessfulAction()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("mend-core")
            {
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.Heal(
                            EffectPhase.AfterAction,
                            ActorSelector.User,
                            FormulaExpression.Divide(
                                FormulaExpression.MaxHealth(ActorSelector.User),
                                FormulaExpression.Constant(2)))
                        .When(GuardExpression.ActionHit()),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                WithHealth(TestCombatant.Create("alpha", "left", ["neutral"], ["mend-core"], health: 160), 80),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "mend-core", "alpha"));

        Assert.Equal(160, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(result.Messages, message =>
            message.Kind == BattleEventKind.HealingApplied &&
            message.SubjectId == "alpha" &&
            message.SourceId == "mend-core" &&
            message.Value == 80);
    }

    [Fact]
    public void CriticalStageAtom_CanOptIntoBaseCriticalChance()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("keen-edge")
            {
                CategoryId = "melee",
                Power = 30,
                Effects =
                [
                    EffectAtom.ModifyCriticalStage(EffectPhase.BeforeAction, FormulaExpression.Constant(1)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["keen-edge"], force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "keen-edge", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Contains(result.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "keen-edge" &&
            c.Modifiers.Any(m => m.Label == "critical.multiplier"));
    }

    [Fact]
    public void CriticalStageAtom_CanForceCriticalDamageWithoutHardcodingTechniqueIds()
    {
        var rules = TestRules.BasicBuilder()
            .WithDamageModel(DamageModel.PowerPlusStatDelta(criticalMultiplier: 2m))
            .AddTechnique(new TechniqueDefinition("precision-cut")
            {
                DisplayName = "Precision Cut",
                CategoryId = "melee",
                Power = 30,
                Effects =
                [
                    EffectAtom.ModifyCriticalStage(EffectPhase.BeforeAction, FormulaExpression.Constant(4)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["precision-cut"], force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "precision-cut", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(40, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(result.Calculations, c =>
            c.Kind == CalculationKind.Damage &&
            c.SourceId == "precision-cut" &&
            c.Modifiers.Any(m => m.Label == "critical.multiplier" && m.Operand == 2m));
    }

    [Fact]
    public void TechniqueLockAtoms_BlockMismatchedTechniqueUntilCleared()
    {
        var commitmentGuard = GuardExpression.TechniqueLockMismatch(ActorSelector.User, "commitment");
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("focus-strike")
            {
                CategoryId = "melee",
                Power = 30,
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "commitment.locked").When(commitmentGuard),
                    EffectAtom.SetTechniqueLock(EffectPhase.AfterAction, ActorSelector.User, "commitment"),
                ],
            })
            .AddTechnique(new TechniqueDefinition("side-swipe")
            {
                CategoryId = "melee",
                Power = 30,
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "commitment.locked").When(commitmentGuard),
                    EffectAtom.SetTechniqueLock(EffectPhase.AfterAction, ActorSelector.User, "commitment"),
                ],
            })
            .AddTechnique(new TechniqueDefinition("reset-stance")
            {
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.ClearTechniqueLock(EffectPhase.AfterAction, ActorSelector.User, "commitment"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["focus-strike", "side-swipe", "reset-stance"], force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        var locked = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "focus-strike", "beta"));

        Assert.Equal("focus-strike", locked.State.GetCombatant("alpha").GetTechniqueLock("commitment"));

        var blocked = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            locked.State,
            TurnChoice.UseTechnique("alpha", "side-swipe", "beta"));

        Assert.Equal(70, blocked.State.GetCombatant("beta").CurrentHealth);
        Assert.Contains(blocked.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "commitment.locked");

        var cleared = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            blocked.State,
            TurnChoice.UseTechnique("alpha", "reset-stance", "alpha"));

        Assert.Null(cleared.State.GetCombatant("alpha").GetTechniqueLock("commitment"));

        var released = new BattleEngine(rules, new SequenceRandomSource([99])).ExecuteRound(
            cleared.State,
            TurnChoice.UseTechnique("alpha", "side-swipe", "beta"));

        Assert.Equal(40, released.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void SideHazard_DamagesIncomingGroundedCombatant_OnSwitchIn()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("wind", tags: ["airborne"])
            .AddToken(new TokenDefinition("caltrops", TokenScope.Side)
            {
                Effects =
                [
                    EffectAtom.DealDamage(EffectPhase.SwitchIn, ActorSelector.Incoming, FormulaExpression.Divide(FormulaExpression.MaxHealth(ActorSelector.Incoming), FormulaExpression.Constant(8)))
                        .When(GuardExpression.Not(GuardExpression.ActorHasAffinityTag(ActorSelector.Incoming, "airborne"))),
                ],
            })
            .AddTechnique(new TechniqueDefinition("scatter-caltrops")
            {
                DisplayName = "Scatter Caltrops",
                CategoryId = "utility",
                Targeting = TargetPolicy.OpposingSide,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.TargetSide, "caltrops"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["scatter-caltrops", "jab"], speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create("gamma", "right", ["neutral"], ["jab"], health: 96, speed: 10),
                TestCombatant.Create("delta", "right", ["wind"], ["jab"], health: 96, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var armed = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "scatter-caltrops", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        var grounded = engine.ExecuteRound(
            armed.State,
            TurnChoice.UseTechnique("alpha", "scatter-caltrops", "gamma"),
            TurnChoice.Switch("beta", "gamma"));

        Assert.Equal(84, grounded.State.GetCombatant("gamma").CurrentHealth);

        var airborne = engine.ExecuteRound(
            armed.State,
            TurnChoice.UseTechnique("alpha", "scatter-caltrops", "delta"),
            TurnChoice.Switch("beta", "delta"));

        Assert.Equal(96, airborne.State.GetCombatant("delta").CurrentHealth);
    }

    [Fact]
    public void ContinuationTechnique_ChargesThenReleases_UnlessFieldTokenSkipsCharge()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("radiant-field", TokenScope.Field))
            .AddTechnique(new TechniqueDefinition("charged-ray")
            {
                DisplayName = "Charged Ray",
                CategoryId = "ranged",
                Power = 80,
                Effects =
                [
                    EffectAtom.QueueContinuation(EffectPhase.BeforeAction, "charged-ray", "charged-ray.charge")
                        .When(GuardExpression.All(
                            GuardExpression.Not(GuardExpression.IsContinuationRelease()),
                            GuardExpression.Not(GuardExpression.FieldHasToken("radiant-field")))),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["charged-ray", "jab"], force: 30, guard: 10, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, force: 30, guard: 10, speed: 10),
            ],
            ["left", "right"]);

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        var charging = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "charged-ray", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(200, charging.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal("charged-ray", charging.State.GetCombatant("alpha").PendingTechniqueId);

        var released = engine.ExecuteRound(
            charging.State,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(100, released.State.GetCombatant("beta").CurrentHealth);
        Assert.Null(released.State.GetCombatant("alpha").PendingTechniqueId);

        var bright = state.AddFieldToken("radiant-field");
        var immediate = engine.ExecuteRound(
            bright,
            TurnChoice.UseTechnique("alpha", "charged-ray", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(100, immediate.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void RelayTechnique_SwitchesAndTransfersOnlyTaggedTokens()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("battle-focus", TokenScope.Combatant) { Tags = ["transferable"] })
            .AddToken(new TokenDefinition("rooted", TokenScope.Combatant))
            .AddTechnique(new TechniqueDefinition("relay")
            {
                DisplayName = "Relay",
                CategoryId = "utility",
                Targeting = TargetPolicy.Self,
                Effects =
                [
                    EffectAtom.SwitchActive(EffectPhase.AfterAction),
                    EffectAtom.TransferTokens(EffectPhase.AfterAction, tokenTag: "transferable"),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["relay"], speed: 20)
                    .AddToken("battle-focus")
                    .AddToken("rooted"),
                TestCombatant.Create("alpha2", "left", ["neutral"], ["jab"], speed: 10),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 5),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "relay", "alpha", incomingCombatantId: "alpha2"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal("alpha2", result.State.GetSide("left").ActiveCombatantId);
        Assert.True(result.State.GetCombatant("alpha2").HasToken("battle-focus"));
        Assert.False(result.State.GetCombatant("alpha2").HasToken("rooted"));
        Assert.False(result.State.GetCombatant("alpha").HasToken("battle-focus"));
    }

    [Fact]
    public void SelfFaintAtom_CanModelExplosionStyleTechnique()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("overload")
            {
                DisplayName = "Overload",
                CategoryId = "melee",
                Power = 120,
                Effects =
                [
                    EffectAtom.SelfFaint(EffectPhase.AfterAction),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["overload"], health: 100, force: 30, guard: 10, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 200, force: 30, guard: 10, speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "overload", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(60, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(0, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.CombatantDefeated && m.SubjectId == "alpha");
    }

    private static CombatantState LeveledCombatant(
        string id,
        string sideId,
        IReadOnlyList<string> affinities,
        IReadOnlyList<string> techniques,
        int hp,
        int attack,
        int defense,
        int specialAttack,
        int specialDefense,
        int speed,
        int level)
    {
        return new CombatantState(
            Id: id,
            ArchetypeId: $"{id}-archetype",
            DisplayName: id,
            SideId: sideId,
            AffinityIds: affinities,
            Stats: new Dictionary<string, int>
            {
                ["hp"] = hp,
                ["attack"] = attack,
                ["defense"] = defense,
                ["specialAttack"] = specialAttack,
                ["specialDefense"] = specialDefense,
                ["speed"] = speed,
                ["level"] = level,
            },
            CurrentHealth: hp,
            TechniqueIds: techniques,
            TraitsBySlot: new Dictionary<string, string>());
    }

    private static CombatantState WithHealth(CombatantState combatant, int currentHealth)
    {
        combatant.ApplyDamage(combatant.CurrentHealth - currentHealth);
        return combatant;
    }
}
