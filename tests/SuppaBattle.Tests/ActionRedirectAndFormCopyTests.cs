using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class ActionRedirectAndFormCopyTests
{
    private sealed class DelegateProposalInterceptor(Action<IProposalContext, EffectExecutionStage> handler) : IProposalInterceptor
    {
        public void Intercept(IProposalContext context, EffectExecutionStage stage) => handler(context, stage);
    }

    private static readonly TechniqueDefinition Curse = new("curse")
    {
        DisplayName = "Curse",
        CategoryId = "utility",
        Accuracy = 100,
        Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "cursed")],
    };

    private static RulesetDefinition RedirectRules() => TestRules.BasicBuilder()
        .AddToken(new TokenDefinition("cursed", TokenScope.Combatant))
        .AddTechnique(Curse)
        .Build();

    private static BattleState Duel() => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["curse", "jab"], speed: 30),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
        ],
        ["left", "right"]);

    private static BattleEngine RedirectingEngine(RulesetDefinition rules, Action<IProposalContext> onBeforeAction) =>
        new(
            rules,
            new SequenceRandomSource([0]),
            new DelegateProposalInterceptor((context, stage) =>
            {
                if (context.Phase == EffectPhase.BeforeAction && stage == EffectExecutionStage.Standard)
                {
                    onBeforeAction(context);
                }
            }));

    [Fact]
    public void Redirected_utility_technique_applies_its_effects_to_the_new_target()
    {
        var engine = RedirectingEngine(RedirectRules(), context => context.ActionExecution!.RedirectTarget("alpha", "mirror"));

        var result = engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.True(result.State.GetCombatant("alpha").HasToken("cursed"));
        Assert.False(result.State.GetCombatant("beta").HasToken("cursed"));
    }

    [Fact]
    public void Redirect_emits_an_action_redirected_event_before_the_technique_is_used_on_the_new_target()
    {
        var engine = RedirectingEngine(RedirectRules(), context => context.ActionExecution!.RedirectTarget("ALPHA", "mirror"));

        var result = engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.Equal(
            [
                new BattleEvent(BattleEventKind.ActionRedirected, "alpha", "alpha", "curse", "mirror"),
                new BattleEvent(BattleEventKind.TechniqueUsed, "alpha", "alpha", "curse"),
                new BattleEvent(BattleEventKind.TokenApplied, "alpha", SourceId: "curse", DetailId: "cursed"),
            ],
            result.Messages.Take(3));
    }

    [Fact]
    public void Redirected_attack_damages_the_new_target()
    {
        var engine = RedirectingEngine(RedirectRules(), context => context.ActionExecution!.RedirectTarget("alpha"));

        var result = engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(80, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(100, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Redirect_to_the_current_target_changes_nothing_and_emits_no_event()
    {
        var engine = RedirectingEngine(RedirectRules(), context => context.ActionExecution!.RedirectTarget("beta"));

        var result = engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.True(result.State.GetCombatant("beta").HasToken("cursed"));
        Assert.DoesNotContain(result.Messages, e => e.Kind == BattleEventKind.ActionRedirected);
    }

    [Fact]
    public void Blocked_action_ignores_its_redirect()
    {
        var engine = RedirectingEngine(RedirectRules(), context =>
        {
            context.ActionExecution!.RedirectTarget("alpha");
            context.ActionExecution.BlockAction("stopped");
        });

        var result = engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.Equal([new BattleEvent(BattleEventKind.ActionFailed, "alpha", "beta", "curse", "stopped")], result.Messages);
    }

    [Fact]
    public void Redirect_outside_before_action_throws()
    {
        InvalidOperationException? failure = null;
        var engine = new BattleEngine(
            RedirectRules(),
            new SequenceRandomSource([0]),
            new DelegateProposalInterceptor((context, stage) =>
            {
                if (context.Phase == EffectPhase.BeforeAccuracy && stage == EffectExecutionStage.Standard)
                {
                    failure = Assert.Throws<InvalidOperationException>(() => context.ActionExecution!.RedirectTarget("alpha"));
                }
            }));

        var result = engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.NotNull(failure);
        Assert.True(result.State.GetCombatant("beta").HasToken("cursed"));
    }

    [Fact]
    public void Redirect_on_a_switch_action_throws()
    {
        InvalidOperationException? failure = null;
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("reserve", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);
        var engine = RedirectingEngine(RedirectRules(), context =>
            failure = Assert.Throws<InvalidOperationException>(() => context.ActionExecution!.RedirectTarget("beta")));

        engine.ExecuteRound(state, TurnChoice.Switch("alpha", "reserve"));

        Assert.NotNull(failure);
    }

    [Fact]
    public void Redirect_to_an_unknown_combatant_throws()
    {
        var engine = RedirectingEngine(RedirectRules(), context => context.ActionExecution!.RedirectTarget("nobody"));

        Assert.Throws<InvalidOperationException>(() => engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "curse", "beta")));
    }

    [Fact]
    public void Redirect_to_a_benched_combatant_throws()
    {
        InvalidOperationException? failure = null;
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["curse"], speed: 30),
                TestCombatant.Create("reserve", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        var engine = RedirectingEngine(RedirectRules(), context =>
            failure = Assert.Throws<InvalidOperationException>(() => context.ActionExecution!.RedirectTarget("reserve")));

        var result = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.NotNull(failure);
        Assert.True(result.State.GetCombatant("beta").HasToken("cursed"));
        Assert.False(result.State.GetCombatant("reserve").HasToken("cursed"));
    }

    [Fact]
    public void Redirect_to_a_defeated_combatant_throws()
    {
        InvalidOperationException? failure = null;
        var state = Duel();
        state.GetCombatant("alpha").Defeat();
        var engine = RedirectingEngine(RedirectRules(), context =>
            failure = Assert.Throws<InvalidOperationException>(() => context.ActionExecution!.RedirectTarget("alpha")));

        engine.ExecuteRound(state, TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.NotNull(failure);
    }

    [Fact]
    public void Redirect_whose_new_target_is_defeated_before_the_phase_ends_is_ignored()
    {
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["curse"], speed: 30),
                TestCombatant.Create("reserve", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        var engine = RedirectingEngine(RedirectRules(), context =>
        {
            context.ActionExecution!.RedirectTarget("alpha");
            context.Operations.Defeat("alpha");
        });

        var result = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.DoesNotContain(result.Messages, e => e.Kind == BattleEventKind.ActionRedirected);
    }

    [Fact]
    public void Action_that_fails_on_its_resource_is_not_redirected()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("cursed", TokenScope.Combatant))
            .AddTechnique(new TechniqueDefinition("curse")
            {
                DisplayName = "Curse",
                CategoryId = "utility",
                Accuracy = 100,
                BaseResource = 0,
                ResourceCost = 1,
                Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "cursed")],
            })
            .Build();
        var engine = RedirectingEngine(rules, context => context.ActionExecution!.RedirectTarget("alpha"));

        var result = engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.Equal([new BattleEvent(BattleEventKind.ActionFailed, "alpha", "beta", "curse", "resource.empty")], result.Messages);
    }

    private static RulesetDefinition WardedRedirectRules() => TestRules.BasicBuilder()
        .AddToken(new TokenDefinition("cursed", TokenScope.Combatant))
        .AddToken(new TokenDefinition("ward", TokenScope.Combatant)
        {
            Tags = ["veil"],
            Effects =
            [
                EffectAtom.CancelProposal(EffectPhase.BeforeTokenApply, "ward.blocked").When(GuardExpression.SourceOwnerIsTarget()),
            ],
        })
        .AddTechnique(Curse)
        .Build();

    private static BattleState WardedDuel()
    {
        var state = Duel();
        state.GetCombatant("alpha").Tokens.Add(new StateToken("ward", 1, null));
        return state;
    }

    [Fact]
    public void Redirected_action_meets_the_new_target_defenses()
    {
        var engine = RedirectingEngine(WardedRedirectRules(), context => context.ActionExecution!.RedirectTarget("alpha"));

        var result = engine.ExecuteRound(WardedDuel(), TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.False(result.State.GetCombatant("alpha").HasToken("cursed"));
    }

    [Fact]
    public void Token_bypass_registered_before_a_redirect_follows_the_new_target()
    {
        var engine = RedirectingEngine(WardedRedirectRules(), context =>
        {
            context.ActionExecution!.BypassTokenTag("veil");
            context.ActionExecution.RedirectTarget("alpha");
        });

        var result = engine.ExecuteRound(WardedDuel(), TurnChoice.UseTechnique("alpha", "curse", "beta"));

        Assert.True(result.State.GetCombatant("alpha").HasToken("cursed"));
    }

    private static CombatantState Copier() => new(
        Id: "copier",
        ArchetypeId: "copier-form",
        DisplayName: "Copier",
        SideId: "left",
        AffinityIds: ["neutral"],
        Stats: new Dictionary<string, int> { ["vitality"] = 80, ["force"] = 10, ["guard"] = 10, ["tempo"] = 50, ["luck"] = 3 },
        CurrentHealth: 60,
        TechniqueIds: ["jab"],
        TraitsBySlot: new Dictionary<string, string> { ["passive"] = "own-trait" },
        TechniqueResources: new Dictionary<string, int> { ["jab"] = 1 },
        TechniqueLocks: new Dictionary<string, string> { ["choice"] = "jab" },
        StatStages: new Dictionary<string, int> { ["tempo"] = 2 });

    private static CombatantState Model() => new(
        Id: "model",
        ArchetypeId: "model-form",
        DisplayName: "Model",
        SideId: "right",
        AffinityIds: ["ember", "gale"],
        Stats: new Dictionary<string, int> { ["vitality"] = 200, ["force"] = 40, ["guard"] = 35, ["tempo"] = 15 },
        CurrentHealth: 150,
        TechniqueIds: ["curse", "jab"],
        TraitsBySlot: new Dictionary<string, string> { ["passive"] = "model-trait", ["gear"] = "model-gear" },
        TechniqueResources: new Dictionary<string, int> { ["jab"] = 7 },
        StatStages: new Dictionary<string, int> { ["force"] = 1, ["guard"] = -2 });

    private static (IBattleOperations Operations, BattleState State) CopyArena()
    {
        var rules = RedirectRules();
        var state = BattleState.Create([Copier(), Model()], ["left", "right"]);
        return (new BattleEngine(rules, new SequenceRandomSource([0])).CreateOperations(state), state);
    }

    [Fact]
    public void Copy_form_takes_the_model_archetype_affinities_techniques_traits_and_stat_stages()
    {
        var (operations, state) = CopyArena();

        Assert.True(operations.CopyForm("model", "copier", "mimic"));

        var copier = state.GetCombatant("copier");
        Assert.Equal("model-form", copier.ArchetypeId);
        Assert.Equal(["ember", "gale"], copier.AffinityIds);
        Assert.Equal(["curse", "jab"], copier.TechniqueIds);
        Assert.Equal(
            new Dictionary<string, string> { ["passive"] = "model-trait", ["gear"] = "model-gear" },
            copier.TraitsBySlot.ToDictionary(x => x.Key, x => x.Value));
        Assert.Equal(
            new Dictionary<string, int> { ["force"] = 1, ["guard"] = -2 },
            copier.StatStages.ToDictionary(x => x.Key, x => x.Value));
    }

    [Fact]
    public void Copy_form_takes_every_stat_except_health_and_keeps_the_copier_health()
    {
        var (operations, state) = CopyArena();

        operations.CopyForm("model", "copier");

        var copier = state.GetCombatant("copier");
        Assert.Equal(
            new Dictionary<string, int> { ["vitality"] = 80, ["force"] = 40, ["guard"] = 35, ["tempo"] = 15 },
            copier.Stats.ToDictionary(x => x.Key, x => x.Value));
        Assert.Equal(60, copier.CurrentHealth);
    }

    [Fact]
    public void Copy_form_resets_technique_resources_and_locks_and_keeps_identity()
    {
        var (operations, state) = CopyArena();

        operations.CopyForm("model", "copier");

        var copier = state.GetCombatant("copier");
        Assert.Empty(copier.TechniqueResources);
        Assert.Empty(copier.TechniqueLocks);
        Assert.Equal("Copier", copier.DisplayName);
        Assert.Equal("left", copier.SideId);
        Assert.Equal(["jab"], copier.TechniquePoolIds);
    }

    [Fact]
    public void Copy_form_clears_a_pending_technique_missing_from_the_copied_list()
    {
        var (operations, state) = CopyArena();
        operations.SetPendingTechnique("copier", "own-charge");

        operations.CopyForm("model", "copier");

        Assert.Null(state.GetCombatant("copier").PendingTechniqueId);
    }

    [Fact]
    public void Copy_form_keeps_a_pending_technique_that_the_copied_list_contains()
    {
        var (operations, state) = CopyArena();
        operations.SetPendingTechnique("copier", "jab");

        operations.CopyForm("model", "copier");

        Assert.Equal("jab", state.GetCombatant("copier").PendingTechniqueId);
    }

    [Fact]
    public void Copy_form_emits_a_form_copied_event()
    {
        var (operations, _) = CopyArena();

        operations.CopyForm("MODEL", "copier", "mimic");

        Assert.Equal([new BattleEvent(BattleEventKind.FormCopied, "copier", "model", "mimic", "model-form")], operations.Events);
    }

    [Fact]
    public void Copy_form_leaves_the_model_untouched()
    {
        var (operations, state) = CopyArena();

        operations.CopyForm("model", "copier");

        var model = state.GetCombatant("model");
        Assert.Equal("model-form", model.ArchetypeId);
        Assert.Equal(["curse", "jab"], model.TechniqueIds);
        Assert.Equal(7, model.GetTechniqueResource("jab"));
    }

    [Fact]
    public void Copied_form_survives_state_cloning()
    {
        var (operations, state) = CopyArena();
        operations.CopyForm("model", "copier");

        var clone = state.Clone().GetCombatant("copier");

        Assert.Equal("model-form", clone.ArchetypeId);
        Assert.Equal(["curse", "jab"], clone.TechniqueIds);
        Assert.Equal(40, clone.GetStat("force"));
    }

    [Fact]
    public void Copy_form_onto_itself_returns_false_without_an_event()
    {
        var (operations, state) = CopyArena();

        Assert.False(operations.CopyForm("copier", "COPIER"));

        Assert.Equal("copier-form", state.GetCombatant("copier").ArchetypeId);
        Assert.Empty(operations.Events);
    }

    [Fact]
    public void Copy_form_from_a_defeated_model_returns_false_without_an_event()
    {
        var (operations, state) = CopyArena();
        state.GetCombatant("model").Defeat();

        Assert.False(operations.CopyForm("model", "copier"));

        Assert.Equal("copier-form", state.GetCombatant("copier").ArchetypeId);
        Assert.Empty(operations.Events);
    }

    [Fact]
    public void Copy_form_onto_a_defeated_copier_returns_false_without_an_event()
    {
        var (operations, state) = CopyArena();
        state.GetCombatant("copier").Defeat();

        Assert.False(operations.CopyForm("model", "copier"));

        Assert.Equal("copier-form", state.GetCombatant("copier").ArchetypeId);
        Assert.Empty(operations.Events);
    }

    [Fact]
    public void Copy_form_with_an_unknown_combatant_throws()
    {
        var (operations, _) = CopyArena();

        Assert.Throws<InvalidOperationException>(() => operations.CopyForm("nobody", "copier"));
    }

    [Fact]
    public void Copied_technique_can_be_used_in_a_later_round()
    {
        var rules = RedirectRules();
        var state = BattleState.Create([Copier(), Model()], ["left", "right"]);
        var engine = new BattleEngine(rules, new SequenceRandomSource([0]));
        engine.CreateOperations(state).CopyForm("model", "copier");

        var result = engine.ExecuteRound(state, TurnChoice.UseTechnique("copier", "curse", "model"));

        Assert.True(result.State.GetCombatant("model").HasToken("cursed"));
    }

    [Fact]
    public void New_event_kinds_are_appended_after_the_existing_ones()
    {
        Assert.Equal(15, (int)BattleEventKind.ActionRedirected);
        Assert.Equal(16, (int)BattleEventKind.FormCopied);
    }
}
