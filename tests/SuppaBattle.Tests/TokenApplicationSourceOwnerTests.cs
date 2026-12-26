using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Scripting;

namespace SuppaBattle.Tests;

/// <summary>
/// <see cref="ITokenApplicationProposal.SourceOwnerId"/> and <c>ctx.tokenApplication.sourceOwnerId</c> report who applies a
/// token during <see cref="EffectPhase.BeforeTokenApply"/>, independently of the acting combatant of the surrounding action.
/// </summary>
public sealed class TokenApplicationSourceOwnerTests
{
    private sealed record ObservedProposal(string TokenId, BattleTarget Target, string? SourceOwnerId, string UserId);

    private sealed class RecordingInterceptor(Action<IProposalContext>? afterHitReaction = null) : IProposalInterceptor
    {
        public List<ObservedProposal> Proposals { get; } = [];

        public void Intercept(IProposalContext context, EffectExecutionStage stage)
        {
            if (stage != EffectExecutionStage.Standard)
            {
                return;
            }

            if (context.Phase == EffectPhase.BeforeTokenApply)
            {
                var proposal = context.TokenApplication!;
                Proposals.Add(new ObservedProposal(proposal.TokenId, proposal.Target, proposal.SourceOwnerId, context.UserId));
            }
            else if (context.Phase == EffectPhase.AfterHit)
            {
                afterHitReaction?.Invoke(context);
            }
        }
    }

    private static RulesetBuilder Builder() => TestRules.BasicBuilder()
        .AddToken(new TokenDefinition("mark", TokenScope.Combatant))
        .AddToken(new TokenDefinition("hazard-grid", TokenScope.Side))
        .AddToken(new TokenDefinition("storm-front", TokenScope.Field))
        .AddToken(new TokenDefinition("snare-grid", TokenScope.Side)
        {
            Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "mark")],
        })
        .AddToken(new TokenDefinition("miasma", TokenScope.Field)
        {
            Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.User, "mark")],
        })
        .AddTrait(new TraitDefinition("barbed-hide", "passive")
        {
            Effects =
            [
                EffectAtom.ApplyToken(EffectPhase.AfterHit, ActorSelector.User, "mark")
                    .When(GuardExpression.SourceOwnerIsTarget()),
            ],
        })
        .AddTechnique(new TechniqueDefinition("brand")
        {
            DisplayName = "Brand",
            CategoryId = "utility",
            Power = 0,
            Accuracy = 100,
            Effects = [EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "mark")],
        });

    private static BattleState Duel(IReadOnlyDictionary<string, string>? betaTraits = null) => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["jab", "brand"], speed: 30),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10, traitsBySlot: betaTraits),
        ],
        ["left", "right"]);

    private static readonly IReadOnlyDictionary<string, string> BarbedHide = new Dictionary<string, string> { ["passive"] = "barbed-hide" };

    [Fact]
    public void Token_applied_by_a_defender_reaction_during_the_attacker_action_reports_the_defender()
    {
        var interceptor = new RecordingInterceptor();
        var engine = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor);

        var result = engine.ExecuteRound(Duel(BarbedHide), TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.True(result.State.GetCombatant("alpha").HasToken("mark"));
        Assert.Equal(
            [("mark", BattleTarget.Combatant("alpha"), "beta")],
            interceptor.Proposals.Select(x => (x.TokenId, x.Target, x.SourceOwnerId)));
    }

    [Fact]
    public void Token_applied_for_the_defender_by_an_interceptor_reaction_reports_the_defender_while_the_user_is_the_attacker()
    {
        var interceptor = new RecordingInterceptor(ctx =>
            ctx.Operations.ApplyToken(BattleTarget.Combatant(ctx.UserId), "mark", sourceOwnerId: ctx.TargetId));
        var engine = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor);

        var result = engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.True(result.State.GetCombatant("alpha").HasToken("mark"));
        Assert.Equal(
            [new ObservedProposal("mark", BattleTarget.Combatant("alpha"), "beta", "alpha")],
            interceptor.Proposals);
    }

    [Fact]
    public void Token_applied_by_the_attacker_technique_reports_the_attacker()
    {
        var interceptor = new RecordingInterceptor();
        var engine = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor);

        engine.ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "brand", "beta"));

        Assert.Equal(
            [new ObservedProposal("mark", BattleTarget.Combatant("beta"), "alpha", "alpha")],
            interceptor.Proposals);
    }

    [Fact]
    public void Direct_application_reports_the_canonical_source_owner_id()
    {
        var interceptor = new RecordingInterceptor();
        var operations = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor).CreateOperations(Duel());

        operations.ApplyToken(BattleTarget.Combatant("alpha"), "mark", sourceOwnerId: "  BETA ");

        Assert.Equal("beta", Assert.Single(interceptor.Proposals).SourceOwnerId);
    }

    [Fact]
    public void Direct_application_without_a_source_owner_reports_none()
    {
        var interceptor = new RecordingInterceptor();
        var operations = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor).CreateOperations(Duel());

        operations.ApplyToken(BattleTarget.Combatant("alpha"), "mark");

        Assert.Null(Assert.Single(interceptor.Proposals).SourceOwnerId);
    }

    [Fact]
    public void Side_application_reports_its_source_owner()
    {
        var interceptor = new RecordingInterceptor();
        var operations = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor).CreateOperations(Duel());

        operations.ApplyToken(BattleTarget.Side("left"), "hazard-grid", sourceOwnerId: "beta");

        Assert.Equal(("hazard-grid", "beta"), interceptor.Proposals.Select(x => (x.TokenId, x.SourceOwnerId)).Single());
    }

    [Fact]
    public void Field_application_reports_its_source_owner()
    {
        var interceptor = new RecordingInterceptor();
        var operations = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor).CreateOperations(Duel());

        operations.ApplyToken(BattleTarget.Field(), "storm-front", sourceOwnerId: "alpha");

        Assert.Equal(("storm-front", "alpha"), interceptor.Proposals.Select(x => (x.TokenId, x.SourceOwnerId)).Single());
    }

    [Fact]
    public void Token_applied_by_a_side_token_effect_reports_and_records_the_combatant_that_planted_the_side_token()
    {
        var interceptor = new RecordingInterceptor();
        var state = Duel();
        state.GetSide("left").Tokens.Add(new StateToken("snare-grid", 1, null, "beta"));

        var result = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(
            [("mark", BattleTarget.Combatant("alpha"), "beta")],
            interceptor.Proposals.Select(x => (x.TokenId, x.Target, x.SourceOwnerId)));
        Assert.Equal("beta", result.State.GetCombatant("alpha").GetToken("mark")!.SourceOwnerId);
    }

    [Fact]
    public void Token_applied_by_a_field_token_effect_reports_and_records_the_combatant_that_planted_the_field_token()
    {
        var interceptor = new RecordingInterceptor();
        var state = Duel();
        state.FieldTokens.Add(new StateToken("miasma", 1, null, "beta"));

        var result = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(
            [("mark", BattleTarget.Combatant("alpha"), "beta")],
            interceptor.Proposals.Select(x => (x.TokenId, x.Target, x.SourceOwnerId)));
        Assert.Equal("beta", result.State.GetCombatant("alpha").GetToken("mark")!.SourceOwnerId);
    }

    [Fact]
    public void Token_applied_by_an_unowned_field_token_effect_reports_the_acting_combatant()
    {
        var interceptor = new RecordingInterceptor();
        var state = Duel();
        state.FieldTokens.Add(new StateToken("miasma"));

        new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal("alpha", Assert.Single(interceptor.Proposals).SourceOwnerId);
    }

    [Theory]
    [InlineData("left", "snare-grid")]
    [InlineData(null, "miasma")]
    public void Token_applied_by_a_side_or_field_token_effect_planted_by_an_id_absent_from_the_battle_reports_and_records_the_acting_combatant(
        string? sideId,
        string carrierTokenId)
    {
        var interceptor = new RecordingInterceptor();
        var state = Duel();
        var carrier = new StateToken(carrierTokenId, 1, null, "ghost");
        (sideId is null ? state.FieldTokens : state.GetSide(sideId).Tokens).Add(carrier);

        var result = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(
            [("mark", BattleTarget.Combatant("alpha"), "alpha")],
            interceptor.Proposals.Select(x => (x.TokenId, x.Target, x.SourceOwnerId)));
        Assert.Equal("alpha", result.State.GetCombatant("alpha").GetToken("mark")!.SourceOwnerId);
    }

    [Fact]
    public void Token_applied_by_a_side_token_effect_records_the_canonical_id_of_a_planter_written_in_another_case()
    {
        var interceptor = new RecordingInterceptor();
        var state = Duel();
        state.GetSide("left").Tokens.Add(new StateToken("snare-grid", 1, null, " BETA "));

        var result = new BattleEngine(Builder().Build(), new SequenceRandomSource([0]), interceptor)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal("beta", Assert.Single(interceptor.Proposals).SourceOwnerId);
        Assert.Equal("beta", result.State.GetCombatant("alpha").GetToken("mark")!.SourceOwnerId);
    }

    private const string WatchScript = """
        return {
          watch = function(ctx)
            local proposal = ctx.tokenApplication
            ctx.ops.setProperty("field", "seen", tostring(proposal.sourceOwnerId))
          end,
        }
        """;

    private static RulesetDefinition WatchedRules() => Builder()
        .AddTrait(new TraitDefinition("watcher", "passive")
        {
            Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeTokenApply, "fx", "watch")],
        })
        .Build();

    private static BattleEngine WatchedEngine() => new(
        WatchedRules(),
        new SequenceRandomSource([0]),
        proposalInterceptor: null,
        new LuaScriptRuntime([new PackScriptDefinition("fx", "scripts/fx.lua", WatchScript)]));

    private static BattleState WatchedDuel(IReadOnlyDictionary<string, string>? betaTraits = null) => BattleState.Create(
        [
            TestCombatant.Create(
                "alpha",
                "left",
                ["neutral"],
                ["jab"],
                speed: 30,
                traitsBySlot: new Dictionary<string, string> { ["passive"] = "watcher" }),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10, traitsBySlot: betaTraits),
        ],
        ["left", "right"]);

    [Fact]
    public void Lua_hook_reads_the_defender_as_source_owner_of_a_reaction_token()
    {
        var result = WatchedEngine().ExecuteRound(WatchedDuel(BarbedHide), TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.True(result.State.GetCombatant("alpha").HasToken("mark"));
        Assert.Equal(PropertyValue.FromString("beta"), result.State.GetProperty("seen"));
    }

    [Fact]
    public void Lua_hook_reads_nil_source_owner_when_none_was_given()
    {
        var state = WatchedDuel();

        WatchedEngine().CreateOperations(state).ApplyToken(BattleTarget.Combatant("alpha"), "mark");

        Assert.Equal(PropertyValue.FromString("nil"), state.GetProperty("seen"));
    }
}
