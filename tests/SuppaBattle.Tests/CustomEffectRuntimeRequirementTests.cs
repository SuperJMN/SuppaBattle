using SuppaBattle.Content;
using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class CustomEffectRuntimeRequirementTests
{
    private sealed class CountingRandomSource(IRandomSource inner) : IRandomSource
    {
        public int DrawCount { get; private set; }

        public int Next(int maxExclusive)
        {
            DrawCount++;
            return inner.Next(maxExclusive);
        }
    }

    private static TechniqueDefinition Zap(params EffectAtom[] effects) => new("zap")
    {
        DisplayName = "Zap",
        CategoryId = "utility",
        Power = 0,
        Accuracy = 100,
        Effects = effects,
    };

    private static EffectAtom Siphon() => EffectAtom.InvokeScript(EffectPhase.AfterAction, "drain", "siphon");

    private static RulesetDefinition TechniqueBoundRules() => TestRules.BasicBuilder().AddTechnique(Zap(Siphon())).Build();

    private static BattleState Duel() => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["zap"], speed: 30),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
        ],
        ["left", "right"]);

    private static TurnChoice[] ZapAndJab() =>
    [
        TurnChoice.UseTechnique("alpha", "zap", "beta"),
        TurnChoice.UseTechnique("beta", "jab", "alpha"),
    ];

    [Fact]
    public void Ruleset_without_script_bindings_does_not_require_a_runtime()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(10))))
            .Build();

        Assert.False(rules.RequiresCustomEffectRuntime);
    }

    [Fact]
    public void Ruleset_without_script_bindings_still_runs_without_a_runtime()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(10))))
            .Build();

        var result = new BattleEngine(rules, new SequenceRandomSource([0])).ExecuteRound(Duel(), ZapAndJab());

        Assert.Equal(90, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Technique_script_binding_requires_a_runtime()
    {
        Assert.True(TechniqueBoundRules().RequiresCustomEffectRuntime);
    }

    [Fact]
    public void Trait_script_binding_requires_a_runtime()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("decoy-shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "decoy", "absorb")],
            })
            .Build();

        Assert.True(rules.RequiresCustomEffectRuntime);
    }

    [Fact]
    public void Token_script_binding_requires_a_runtime()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("charged", TokenScope.Combatant)
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.EndRound, "charge", "pulse")],
            })
            .Build();

        Assert.True(rules.RequiresCustomEffectRuntime);
    }

    [Fact]
    public void Ruleset_script_hook_requires_a_runtime()
    {
        var rules = TestRules.BasicBuilder()
            .AddScriptHook(new RulesetScriptHook("audit", EffectAtom.InvokeScript(EffectPhase.EndRound, "audit", "tally")))
            .Build();

        Assert.True(rules.RequiresCustomEffectRuntime);
    }

    [Fact]
    public void Script_binding_added_by_a_pack_patch_requires_a_runtime()
    {
        var basePack = ContentPackLoader.LoadJson("""
        {
          "id": "base",
          "ruleset": {
            "id": "base-rules",
            "techniques": [ { "id": "zap", "categoryId": "utility", "power": 0, "accuracy": 100 } ]
          }
        }
        """);
        var overlay = ContentPackLoader.LoadJson("""
        {
          "id": "overlay",
          "dependencies": [ { "id": "base" } ],
          "ruleset": {
            "techniques": [
              {
                "id": "zap",
                "mode": "patch",
                "addEffects": [ { "phase": "afterAction", "kind": "invokeScript", "scriptId": "drain", "hook": "siphon" } ]
              }
            ]
          }
        }
        """);
        Assert.False(basePack.Ruleset.RequiresCustomEffectRuntime);

        var composed = ContentPackComposer.Compose("patched", basePack, overlay);

        Assert.True(composed.Ruleset.RequiresCustomEffectRuntime);
    }

    [Fact]
    public void Engine_rejects_a_script_bound_ruleset_without_a_runtime()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new BattleEngine(TechniqueBoundRules(), new SequenceRandomSource([0])));

        Assert.Contains("technique 'zap'", error.Message);
        Assert.Contains(nameof(NoOpCustomEffectRuntime), error.Message);
    }

    [Fact]
    public void Engine_rejects_a_script_bound_ruleset_when_the_runtime_is_null()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new BattleEngine(TechniqueBoundRules(), new SequenceRandomSource([0]), proposalInterceptor: null, customEffectRuntime: null));
    }

    [Fact]
    public void Engine_rejects_a_ruleset_hook_without_a_runtime()
    {
        var rules = TestRules.BasicBuilder()
            .AddScriptHook(new RulesetScriptHook("audit", EffectAtom.InvokeScript(EffectPhase.EndRound, "audit", "tally")))
            .Build();

        var error = Assert.Throws<InvalidOperationException>(() => new BattleEngine(rules, new SequenceRandomSource([0])));

        Assert.Contains("ruleset script hook 'audit'", error.Message);
    }

    [Fact]
    public void Replay_runner_rejects_a_script_bound_ruleset_without_a_runtime()
    {
        var rules = TechniqueBoundRules();
        var choices = ZapAndJab();
        var recorded = new BattleEngine(rules, new SeededRandomSource(9), proposalInterceptor: null, NoOpCustomEffectRuntime.Instance)
            .ExecuteRound(Duel(), choices);
        var manifest = BattleReplayManifest.Capture("rules-v1", "content-v1", 9, choices, recorded, "engine-v1");

        Assert.Throws<InvalidOperationException>(() =>
            BattleReplayRunner.Run(rules, Duel(), manifest, "rules-v1", "content-v1", "engine-v1"));
    }

    [Fact]
    public void Script_binding_added_after_the_ruleset_was_built_fails_instead_of_being_skipped()
    {
        var effects = new List<EffectAtom>();
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("zap") { DisplayName = "Zap", CategoryId = "utility", Power = 0, Accuracy = 100, Effects = effects })
            .Build();
        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        effects.Add(Siphon());

        var error = Assert.Throws<InvalidOperationException>(() => engine.ExecuteRound(Duel(), ZapAndJab()));

        Assert.Contains("'drain.siphon'", error.Message);
    }

    [Fact]
    public void No_op_runtime_skips_script_hooks_with_identical_events_and_rng_draws()
    {
        EffectAtom Gamble() => EffectAtom.ModifyStatStage(EffectPhase.AfterAction, ActorSelector.Target, "force", FormulaExpression.Constant(-1))
            .WithChance(FormulaExpression.Constant(50));
        var plain = TestRules.BasicBuilder().AddTechnique(Zap(Gamble())).Build();
        var scripted = TestRules.BasicBuilder()
            .AddTechnique(Zap(Gamble(), Siphon()))
            .AddScriptHook(new RulesetScriptHook("audit", EffectAtom.InvokeScript(EffectPhase.EndRound, "audit", "tally")))
            .Build();
        var plainRandom = new CountingRandomSource(new SeededRandomSource(5));
        var scriptedRandom = new CountingRandomSource(new SeededRandomSource(5));

        var plainResult = new BattleEngine(plain, plainRandom).ExecuteRound(Duel(), ZapAndJab());
        var scriptedResult = new BattleEngine(scripted, scriptedRandom, proposalInterceptor: null, NoOpCustomEffectRuntime.Instance)
            .ExecuteRound(Duel(), ZapAndJab());

        Assert.True(plainRandom.DrawCount > 0);
        Assert.Equal(plainRandom.DrawCount, scriptedRandom.DrawCount);
        Assert.Equal(plainResult.Messages, scriptedResult.Messages);
    }
}
