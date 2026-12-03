using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class CustomEffectRuntimeTests
{
    private sealed class RecordingRuntime(Action<CustomEffectInvocation, IProposalContext>? handler = null) : ICustomEffectRuntime
    {
        public List<string> Calls { get; } = [];

        public List<CustomEffectInvocation> Invocations { get; } = [];

        public void Invoke(CustomEffectInvocation invocation, IProposalContext context)
        {
            Invocations.Add(invocation);
            Calls.Add($"{invocation.ScriptId}.{invocation.HookName}@{context.Phase}:{invocation.Stage}" +
                      $"|owner={context.SourceOwnerId}|trait={context.SourceTraitId}|token={context.SourceTokenId}|technique={context.TechniqueId}");
            handler?.Invoke(invocation, context);
        }
    }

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

    private static BattleState Duel(IReadOnlyDictionary<string, string>? betaTraits = null) => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["zap"], speed: 30),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10, traitsBySlot: betaTraits),
        ],
        ["left", "right"]);

    private static TurnChoice[] ZapAndJab() =>
    [
        TurnChoice.UseTechnique("alpha", "zap", "beta"),
        TurnChoice.UseTechnique("beta", "jab", "alpha"),
    ];

    [Fact]
    public void Trait_bound_script_hook_can_cancel_a_direct_damage_proposal_through_the_public_seam()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("decoy-shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "decoy", "absorb")],
            })
            .AddTechnique(Zap(EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(30))))
            .Build();
        var runtime = new RecordingRuntime((_, context) => context.Damage!.Cancel("decoy.absorbed"));

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "decoy-shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(100, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(
            ["decoy.absorb@BeforeDirectDamage:Standard|owner=beta|trait=decoy-shell|token=|technique=zap"],
            runtime.Calls);
    }

    [Fact]
    public void Technique_bound_script_hook_mutates_battle_state_through_operations()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "drain", "siphon")))
            .Build();
        var runtime = new RecordingRuntime((_, context) =>
        {
            context.Operations.DealDamage(context.TargetId!, 25, sourceId: "drain");
        });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(75, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(
            ["drain.siphon@AfterAction:Standard|owner=alpha|trait=|token=|technique=zap"],
            runtime.Calls);
    }

    [Fact]
    public void Token_bound_script_hook_reports_its_source_token()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("charged", TokenScope.Combatant)
            {
                // EndRound resolves once per active side; the owner guard keeps the hook to its owner's pass.
                Effects = [EffectAtom.InvokeScript(EffectPhase.EndRound, "charge", "pulse").When(GuardExpression.SourceOwnerIsUser())],
            })
            .AddTechnique(Zap(EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "charged", duration: 3)))
            .Build();
        var runtime = new RecordingRuntime();

        new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(
            ["charge.pulse@EndRound:Standard|owner=alpha|trait=|token=charged|technique="],
            runtime.Calls);
    }

    [Fact]
    public void Scope_modifier_script_hooks_resolve_before_standard_atoms_of_the_same_phase()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(
                EffectAtom.InvokeScript(EffectPhase.AfterAction, "order", "standard"),
                EffectAtom.InvokeScript(EffectPhase.AfterAction, "order", "scope", EffectExecutionStage.ScopeModifier)))
            .Build();
        var runtime = new RecordingRuntime();

        new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(
            [
                new CustomEffectInvocation("order", "scope", EffectExecutionStage.ScopeModifier),
                new CustomEffectInvocation("order", "standard", EffectExecutionStage.Standard),
            ],
            runtime.Invocations);
    }

    [Fact]
    public void Script_hook_whose_guard_fails_is_not_invoked()
    {
        var guarded = EffectAtom.InvokeScript(EffectPhase.AfterAction, "drain", "siphon")
            .When(GuardExpression.Not(GuardExpression.Always()));
        var rules = TestRules.BasicBuilder().AddTechnique(Zap(guarded)).Build();
        var runtime = new RecordingRuntime();

        new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Empty(runtime.Calls);
    }

    [Fact]
    public void Without_a_runtime_script_hooks_are_no_ops_with_identical_events_and_rng_draws()
    {
        EffectAtom Gamble() => EffectAtom.ModifyStatStage(EffectPhase.AfterAction, ActorSelector.Target, "force", FormulaExpression.Constant(-1))
            .WithChance(FormulaExpression.Constant(50));
        var plain = TestRules.BasicBuilder().AddTechnique(Zap(Gamble())).Build();
        var scripted = TestRules.BasicBuilder()
            .AddTechnique(Zap(Gamble(), EffectAtom.InvokeScript(EffectPhase.AfterAction, "drain", "siphon")))
            .AddScriptHook(new RulesetScriptHook("audit", EffectAtom.InvokeScript(EffectPhase.EndRound, "audit", "tally")))
            .Build();
        var plainRandom = new CountingRandomSource(new SeededRandomSource(5));
        var scriptedRandom = new CountingRandomSource(new SeededRandomSource(5));

        var plainResult = new BattleEngine(plain, plainRandom).ExecuteRound(Duel(), ZapAndJab());
        var scriptedResult = new BattleEngine(scripted, scriptedRandom).ExecuteRound(Duel(), ZapAndJab());

        Assert.True(plainRandom.DrawCount > 0);
        Assert.Equal(plainRandom.DrawCount, scriptedRandom.DrawCount);
        Assert.Equal(plainResult.Messages, scriptedResult.Messages);
    }

    [Fact]
    public void Ruleset_script_hooks_run_without_source_owner_in_canonical_id_order()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap())
            .AddScriptHook(new RulesetScriptHook("b-second", EffectAtom.InvokeScript(EffectPhase.AfterAction, "global", "second")))
            .AddScriptHook(new RulesetScriptHook("A-first", EffectAtom.InvokeScript(EffectPhase.AfterAction, "global", "first")))
            .Build();
        var runtime = new RecordingRuntime();

        new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(["A-first", "b-second"], rules.ScriptHooks.Select(x => x.Id));
        Assert.Equal(
            [
                "global.first@AfterAction:Standard|owner=|trait=|token=|technique=zap",
                "global.second@AfterAction:Standard|owner=|trait=|token=|technique=zap",
            ],
            runtime.Calls);
    }

    [Fact]
    public void Ruleset_script_hooks_observe_token_expiry()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("brief", TokenScope.Combatant))
            .AddTechnique(Zap(EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "brief", duration: 1)))
            .AddScriptHook(new RulesetScriptHook("expiry", EffectAtom.InvokeScript(EffectPhase.OnTokenExpired, "global", "expired")))
            .Build();
        var expiredTokens = new List<string?>();
        var runtime = new RecordingRuntime((_, context) => expiredTokens.Add(context.EventTokenId));

        new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(["global.expired@OnTokenExpired:Standard|owner=|trait=|token=|technique="], runtime.Calls);
        Assert.Equal(["brief"], expiredTokens);
    }

    [Fact]
    public void Ruleset_script_hook_requires_an_invoke_script_atom_and_a_non_blank_id()
    {
        Assert.Throws<ArgumentException>(() => new RulesetScriptHook("hook", EffectAtom.SelfFaint(EffectPhase.EndRound)));
        Assert.Throws<ArgumentException>(() => new RulesetScriptHook(" ", EffectAtom.InvokeScript(EffectPhase.EndRound, "s", "h")));
    }

    [Fact]
    public void Ruleset_script_hook_rejects_owner_eligibility_flags()
    {
        Assert.Throws<ArgumentException>(() => new RulesetScriptHook(
            "hook",
            EffectAtom.InvokeScript(EffectPhase.EndRound, "s", "h").WithTriggerWhileBenched()));
        Assert.Throws<ArgumentException>(() => new RulesetScriptHook(
            "hook",
            EffectAtom.InvokeScript(EffectPhase.EndRound, "s", "h").WithTriggerWhileDefeated()));
    }

    [Fact]
    public void Ruleset_end_round_hooks_run_once_per_active_pass_and_skip_benched_combatants()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap())
            .AddScriptHook(new RulesetScriptHook("tally", EffectAtom.InvokeScript(EffectPhase.EndRound, "global", "tally")))
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["zap"], speed: 30),
                TestCombatant.Create("reserve", "left", ["neutral"], ["zap"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        var users = new List<string>();
        var runtime = new RecordingRuntime((_, context) => users.Add(context.UserId));

        new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(["alpha", "beta"], users);
    }

    [Fact]
    public void Script_hooks_on_a_suppressed_trait_are_skipped()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("decoy-shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "decoy", "absorb")],
            })
            .AddTechnique(Zap(
                EffectAtom.InvokeScript(EffectPhase.AfterAction, "breaker", "suppress", EffectExecutionStage.ScopeModifier),
                EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(30))))
            .Build();
        var runtime = new RecordingRuntime((invocation, context) =>
        {
            if (invocation.HookName == "suppress")
            {
                context.SuppressTraits(combatantId: "beta");
            }
            else
            {
                context.Damage!.Cancel("decoy.absorbed");
            }
        });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "decoy-shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(70, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(["breaker.suppress"], runtime.Invocations.Select(x => $"{x.ScriptId}.{x.HookName}"));
    }

    [Fact]
    public void Operations_called_from_a_script_hook_reenter_interception_phases_and_their_hooks()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "drain", "siphon")))
            .AddScriptHook(new RulesetScriptHook("halve", EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "global", "halve")))
            .Build();
        var runtime = new RecordingRuntime((invocation, context) =>
        {
            if (invocation.HookName == "siphon")
            {
                context.Operations.DealDamage(context.TargetId!, 40, sourceId: "drain");
            }
            else
            {
                context.Damage!.Scale(0.5m);
            }
        });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(80, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(["drain.siphon", "global.halve"], runtime.Invocations.Select(x => $"{x.ScriptId}.{x.HookName}"));
    }

    [Fact]
    public void Ruleset_rejects_duplicate_script_hook_ids_case_insensitively()
    {
        var builder = TestRules.BasicBuilder()
            .AddScriptHook(new RulesetScriptHook("audit", EffectAtom.InvokeScript(EffectPhase.EndRound, "s", "a")));

        Assert.Throws<ArgumentException>(() => new RulesetDefinition(
            "dup",
            scriptHooks:
            [
                new RulesetScriptHook("audit", EffectAtom.InvokeScript(EffectPhase.EndRound, "s", "a")),
                new RulesetScriptHook("AUDIT", EffectAtom.InvokeScript(EffectPhase.EndRound, "s", "b")),
            ]));
        Assert.Single(builder.Build().ScriptHooks);
    }

    [Fact]
    public void Runtime_exceptions_propagate_to_the_caller()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "broken", "explode")))
            .Build();
        var runtime = new RecordingRuntime((_, _) => throw new InvalidOperationException("script budget exceeded"));

        var error = Assert.Throws<InvalidOperationException>(() =>
            new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
                .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta")));

        Assert.Equal("script budget exceeded", error.Message);
    }

    [Fact]
    public void Proposal_context_is_deactivated_after_the_runtime_call_returns()
    {
        IProposalContext? retained = null;
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "leak", "keep")))
            .Build();
        var runtime = new RecordingRuntime((_, context) => retained = context);

        new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.NotNull(retained);
        Assert.Throws<InvalidOperationException>(() => retained!.Operations);
    }

    [Fact]
    public void Replay_runner_threads_the_runtime_so_scripted_battles_replay_without_drift()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "drain", "siphon")))
            .Build();
        ICustomEffectRuntime Runtime() => new RecordingRuntime((_, context) =>
            context.Operations.DealDamage(context.TargetId!, 25, sourceId: "drain"));
        var choices = ZapAndJab();
        var recorded = new BattleEngine(rules, new SeededRandomSource(9), proposalInterceptor: null, Runtime())
            .ExecuteRound(Duel(), choices);
        var manifest = BattleReplayManifest.Capture("rules-v1", "content-v1", 9, choices, recorded, "engine-v1");

        var withRuntime = BattleReplayRunner.Run(rules, Duel(), manifest, "rules-v1", "content-v1", "engine-v1", Runtime());
        var withoutRuntime = BattleReplayRunner.Run(rules, Duel(), manifest, "rules-v1", "content-v1", "engine-v1");

        Assert.True(withRuntime.MatchesManifest);
        Assert.Equal(
            [BattleReplayMismatchKind.EventLogHash],
            withoutRuntime.Mismatches.Select(x => x.Kind));
    }

    [Fact]
    public void Invoke_script_atom_is_a_standard_stage_atom_unless_a_scope_modifier_stage_is_requested()
    {
        var standard = EffectAtom.InvokeScript(EffectPhase.AfterAction, "s", "h");
        var scope = EffectAtom.InvokeScript(EffectPhase.AfterAction, "s", "h", EffectExecutionStage.ScopeModifier);

        Assert.Equal(AtomKind.InvokeScript, standard.Kind);
        Assert.Equal(EffectExecutionStage.Standard, standard.ExecutionStage);
        Assert.Equal(EffectExecutionStage.ScopeModifier, scope.ExecutionStage);
        Assert.Equal(48, (int)AtomKind.InvokeScript);
    }

    [Fact]
    public void Invoke_script_factory_rejects_blank_script_and_hook_names()
    {
        Assert.Throws<ArgumentException>(() => EffectAtom.InvokeScript(EffectPhase.AfterAction, " ", "h"));
        Assert.Throws<ArgumentException>(() => EffectAtom.InvokeScript(EffectPhase.AfterAction, "s", ""));
    }
}
