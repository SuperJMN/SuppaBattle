using SuppaBattle.Content;
using SuppaBattle.Core;

namespace SuppaBattle.Tests;

public sealed class ProposalContextSeamTests
{
    private sealed class DelegateProposalInterceptor(Action<IProposalContext, EffectExecutionStage> handler) : IProposalInterceptor
    {
        public void Intercept(IProposalContext context, EffectExecutionStage stage) => handler(context, stage);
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

    [Fact]
    public void Public_interception_seam_keeps_RuleExecutionContext_internal_and_exposes_stage_mapping()
    {
        var exportedNames = typeof(BattleEngine).Assembly
            .GetExportedTypes()
            .Select(t => t.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.DoesNotContain("RuleExecutionContext", exportedNames);
        Assert.Contains(nameof(IProposalInterceptor), exportedNames);
        Assert.Contains(nameof(IProposalContext), exportedNames);
        Assert.Contains(nameof(IActionPlanProposal), exportedNames);
        Assert.Contains(nameof(IActionExecutionProposal), exportedNames);
        Assert.Contains(nameof(IDamageProposal), exportedNames);
        Assert.Contains(nameof(IStatStageProposal), exportedNames);
        Assert.Contains(nameof(ITokenApplicationProposal), exportedNames);
        Assert.Contains(nameof(EffectExecutionStage), exportedNames);

        foreach (var kind in Enum.GetValues<AtomKind>())
        {
            var expected = kind is AtomKind.SuppressTraits or AtomKind.BypassTokenTag or AtomKind.ModifyChance
                ? EffectExecutionStage.ScopeModifier
                : EffectExecutionStage.Standard;
            Assert.Equal(expected, BattleEngine.GetExecutionStage(kind));
            Assert.Equal(expected, new EffectAtom { Kind = kind }.ExecutionStage);
        }
    }

    [Fact]
    public void DirectDamage_proposal_can_be_cancelled_scaled_replaced_and_floored_through_public_view()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 50),
            ],
            ["left", "right"]);

        DamageOrigin? observedOrigin = null;
        decimal observedInitialAmount = -1m;
        bool? observedCanCancel = null;

        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase != EffectPhase.BeforeDirectDamage || stage != EffectExecutionStage.Standard)
            {
                return;
            }

            var damage = ctx.Damage!;
            observedOrigin = damage.Origin;
            observedInitialAmount = damage.Amount;
            observedCanCancel = damage.CanCancel;

            if (damage.Origin?.HasSourceTag("recoil") == true)
            {
                damage.Cancel("recoil.blocked");
                // Post-cancel mutations must not resurrect a cancelled proposal.
                damage.SetAmount(99, "should.not.apply");
                damage.Scale(2m, "should.not.apply");
                Assert.True(damage.IsCancelled);
                Assert.Equal("recoil.blocked", damage.CancelDetailId);
                Assert.Equal(0m, damage.Amount);
            }
            else if (damage.Origin?.HasSourceTag("halved") == true)
            {
                damage.Scale(0.5m, "barrier.halve");
            }
            else if (damage.Origin?.HasSourceTag("override") == true)
            {
                damage.SetAmount(12m, "decoy.override");
            }
            else if (damage.Origin?.HasSourceTag("floor") == true)
            {
                damage.PreserveHealthFloor(ctx.TargetId!, 1, "endure.floor");
            }
        });

        var operations = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor).CreateOperations(state);

        // 1. Cancel recoil damage
        var cancelledApplied = operations.DealDamage("alpha", 25, "recoil-src", new DamageOrigin("alpha", sourceTags: ["recoil"]));
        Assert.Equal(0, cancelledApplied);
        Assert.Equal(100, state.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(25m, observedInitialAmount);
        Assert.True(observedCanCancel);
        Assert.Equal("alpha", observedOrigin?.AttackerId);
        Assert.DoesNotContain(operations.Events, e => e.Kind == BattleEventKind.DamageApplied);

        // 2. Scale damage
        var scaledApplied = operations.DealDamage("beta", 20, "hazard-src", new DamageOrigin("alpha", sourceTags: ["halved"]));
        Assert.Equal(10, scaledApplied);
        Assert.Equal(40, state.GetCombatant("beta").CurrentHealth);

        // 3. Replace damage amount directly
        var replacedApplied = operations.DealDamage("beta", 30, "strike-src", new DamageOrigin("alpha", sourceTags: ["override"]));
        Assert.Equal(12, replacedApplied);
        Assert.Equal(28, state.GetCombatant("beta").CurrentHealth);

        // 4. Preserve health floor against lethal direct damage
        var flooredApplied = operations.DealDamage("beta", 999, "lethal-src", new DamageOrigin("alpha", sourceTags: ["floor"]));
        Assert.Equal(27, flooredApplied);
        Assert.Equal(1, state.GetCombatant("beta").CurrentHealth);
        Assert.False(state.GetCombatant("beta").IsDefeated);
    }

    [Fact]
    public void Attack_ModifyDamage_proposal_supports_replacement_with_calculation_trace_and_rejects_cancel()
    {
        var rules = TestRules.BasicBuilder().Build();
        var beta = TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10);
        beta.SetProperty("decoy.hp", PropertyValue.FromNumber(15));
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 20),
                beta,
            ],
            ["left", "right"]);

        var cancelRejected = false;
        DamageOrigin? observedOrigin = null;

        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase != EffectPhase.ModifyDamage || stage != EffectExecutionStage.Standard)
            {
                return;
            }

            if (!string.Equals(ctx.TargetId, "beta", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var damage = ctx.Damage!;
            observedOrigin = damage.Origin;
            Assert.False(damage.CanCancel);
            try
            {
                damage.Cancel("not.allowed");
            }
            catch (InvalidOperationException)
            {
                cancelRejected = true;
            }

            var defender = ctx.Operations.State.GetCombatant("beta");
            if (defender.TryGetProperty("decoy.hp", out var hpProp) && hpProp.NumberValue > 0m)
            {
                var remaining = Math.Max(0m, damage.Amount - hpProp.NumberValue);
                ctx.Operations.SetProperty(BattleTarget.Combatant("beta"), "decoy.hp", PropertyValue.FromNumber(0m));
                damage.SetAmount(remaining, "decoy.absorb");
            }
        });

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor);
        var result = engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.True(cancelRejected);
        Assert.Equal("alpha", observedOrigin?.AttackerId);
        Assert.Equal("melee", observedOrigin?.CategoryId);
        // Jab base damage is 20 + 20 - 20 = 20; decoy absorbs 15 leaving 5 damage.
        Assert.Equal(95, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(PropertyValue.FromNumber(0m), result.State.GetCombatant("beta").GetProperty("decoy.hp"));
        var trace = Assert.Single(result.Calculations);
        Assert.Equal(5m, trace.FinalValue);
        Assert.Contains(trace.Modifiers, m => m.Label == "decoy.absorb" && m.PreviousValue == 20m && m.ResultValue == 5m);
    }

    [Fact]
    public void StatStage_proposal_can_be_cancelled_scaled_and_replaced_through_public_view()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100),
            ],
            ["left", "right"]);

        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase != EffectPhase.BeforeStatStageChange || stage != EffectExecutionStage.Standard)
            {
                return;
            }

            var proposal = ctx.StatStage!;
            if (string.Equals(proposal.StatId, "guard", StringComparison.OrdinalIgnoreCase) && proposal.Delta < 0)
            {
                proposal.Cancel("guard.immune");
                // Post-cancel mutations must not resurrect cancelled stat stage change.
                proposal.SetDelta(3);
                proposal.ScaleDelta(-2m);
                Assert.True(proposal.IsCancelled);
                Assert.Equal("guard.immune", proposal.CancelDetailId);
                Assert.Equal(0, proposal.Delta);
            }
            else if (string.Equals(proposal.StatId, "force", StringComparison.OrdinalIgnoreCase))
            {
                proposal.ScaleDelta(-1m);
            }
            else if (string.Equals(proposal.StatId, "tempo", StringComparison.OrdinalIgnoreCase))
            {
                proposal.SetDelta(2);
            }
        });

        var operations = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor).CreateOperations(state);

        // 1. Cancelled drop
        Assert.Equal(0, operations.ModifyStatStage("beta", "guard", -2, "debuff"));
        Assert.Equal(0, state.GetCombatant("beta").GetStatStage("guard"));

        // 2. Inverted delta (-2 -> +2)
        Assert.Equal(2, operations.ModifyStatStage("beta", "force", -2, "invert"));
        Assert.Equal(2, state.GetCombatant("beta").GetStatStage("force"));

        // 3. Replaced delta (+1 -> +2)
        Assert.Equal(2, operations.ModifyStatStage("beta", "tempo", 1, "boost"));
        Assert.Equal(2, state.GetCombatant("beta").GetStatStage("tempo"));
    }

    [Fact]
    public void TokenApplication_proposal_can_cancel_combatant_side_and_field_tokens_and_reflect_back()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("scorch", TokenScope.Combatant) { Tags = ["status"] })
            .AddToken(new TokenDefinition("hazard-grid", TokenScope.Side) { Tags = ["hazard"] })
            .AddToken(new TokenDefinition("storm-front", TokenScope.Field) { Tags = ["weather"] })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100),
            ],
            ["left", "right"]);

        var observedTargets = new List<BattleTarget>();
        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase != EffectPhase.BeforeTokenApply || stage != EffectExecutionStage.Standard)
            {
                return;
            }

            var proposal = ctx.TokenApplication!;
            observedTargets.Add(proposal.Target);
            Assert.Equal(proposal.TokenId, ctx.EventTokenId);
            Assert.NotNull(proposal.TokenDefinition);

            // Reflect combatant status applied onto beta back to alpha.
            if (proposal.Target.Equals(BattleTarget.Combatant("beta")) &&
                proposal.TokenDefinition!.Tags.Contains("status", StringComparer.OrdinalIgnoreCase))
            {
                proposal.Cancel("mirror.reflect");
                ctx.Operations.ApplyToken(BattleTarget.Combatant(ctx.UserId), proposal.TokenId, sourceOwnerId: "beta", sourceId: "mirror");
            }
            else if (proposal.Target.Scope is BattleTargetScope.Side or BattleTargetScope.Field)
            {
                proposal.Cancel("zone.sealed");
            }
        });

        var operations = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor).CreateOperations(state);

        // 1. Combatant token on beta is cancelled and reflected onto alpha
        Assert.False(operations.ApplyToken(BattleTarget.Combatant("beta"), "scorch", sourceOwnerId: "alpha", sourceId: "cast"));
        Assert.False(state.GetCombatant("beta").HasToken("scorch"));
        Assert.True(state.GetCombatant("alpha").HasToken("scorch"));

        // 2. Side token is cancelled
        Assert.False(operations.ApplyToken(BattleTarget.Side("right"), "hazard-grid", sourceOwnerId: "alpha", sourceId: "deploy"));
        Assert.Empty(state.GetSide("right").Tokens);

        // 3. Field token is cancelled
        Assert.False(operations.ApplyToken(BattleTarget.Field(), "storm-front", sourceOwnerId: "alpha", sourceId: "summon"));
        Assert.Empty(state.FieldTokens);

        Assert.Contains(BattleTarget.Combatant("beta"), observedTargets);
        Assert.Contains(BattleTarget.Combatant("alpha"), observedTargets);
        Assert.Contains(BattleTarget.Side("right"), observedTargets);
        Assert.Contains(BattleTarget.Field(), observedTargets);
        Assert.Equal(3, operations.Events.Count(e => e.Kind == BattleEventKind.TokenApplicationBlocked));
    }

    [Fact]
    public void ActionPlan_and_ActionExecution_overrides_work_through_public_proposal_views()
    {
        var rules = TestRules.BasicBuilder()
            .AddAffinity("volt")
            .AddAffinity("aqua")
            .SetAffinity("volt", "aqua", 2m)
            .AddTechnique(new TechniqueDefinition("spark-pulse")
            {
                DisplayName = "Spark Pulse",
                CategoryId = "melee",
                AffinityId = "neutral",
                Power = 10,
                Accuracy = 100,
                BaseResource = 5,
                ResourceCost = 1,
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["spark-pulse"], health: 100, force: 10, guard: 40, speed: 5),
                TestCombatant.Create("beta", "right", ["aqua"], ["jab"], health: 200, force: 20, guard: 20, speed: 50),
            ],
            ["left", "right"]);

        var actionOrder = new List<string>();
        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (stage != EffectExecutionStage.Standard)
            {
                return;
            }

            if (ctx.Phase == EffectPhase.PlanPriority && string.Equals(ctx.UserId, "alpha", StringComparison.OrdinalIgnoreCase))
            {
                // Reverse action order so slower alpha (speed 5) moves before faster beta (speed 50).
                ctx.ActionPlan!.SetReverseActionOrder(true);
            }
            else if (ctx.Phase == EffectPhase.BeforeAction && string.Equals(ctx.UserId, "alpha", StringComparison.OrdinalIgnoreCase))
            {
                var exec = ctx.ActionExecution!;
                exec.SetResourceCost(3);
                exec.SetBasePower(25);
                exec.OverrideTechniqueAffinity("volt");
                // Use alpha's guard (40) as offense instead of force (10).
                exec.OverrideOffenseStat("guard", ActorSelector.User);
                // Use beta's guard (20) explicitly as defense.
                exec.OverrideDefenseStat("guard", ActorSelector.Target);
                exec.SetHitCount(2);
                exec.ModifyCriticalStage(0);
            }
            else if (ctx.Phase == EffectPhase.BeforeAction)
            {
                // Block beta's action with custom detail id.
                ctx.ActionExecution!.BlockAction("stun.intercept");
            }
            else if (ctx.Phase == EffectPhase.AfterAction)
            {
                actionOrder.Add(ctx.UserId);
            }
        });

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor);
        var result = engine.ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "spark-pulse", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        // Verify precondition: alpha acted first and hit, beta was blocked.
        Assert.Equal(["alpha"], actionOrder);
        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.TechniqueUsed && m.SubjectId == "alpha");
        Assert.Contains(result.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.SubjectId == "beta" && m.DetailId == "stun.intercept");

        // Resource cost overridden from 1 -> 3 (5 - 3 = 2 remaining).
        Assert.Equal(2, result.State.GetCombatant("alpha").GetTechniqueResource("spark-pulse"));

        // Each hit: power 25 + offense(alpha.guard=40) - defense(beta.guard=20) = 45, * 2x (volt vs aqua) = 90; 2 hits = 180 damage.
        Assert.Equal(20, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(2, result.Calculations.Count);
        Assert.All(result.Calculations, c => Assert.Equal(90m, c.FinalValue));
    }

    [Fact]
    public void ScopeModifier_stage_interceptor_suppresses_traits_bypasses_tokens_and_scales_chance_for_same_phase_standard_atoms()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("iron-plate", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(0.5m), "iron-plate.halve")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddToken(new TokenDefinition("ward-barrier", TokenScope.Combatant)
            {
                Tags = ["protection"],
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.BeforeAction, "ward.blocked")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddToken(new TokenDefinition("daze", TokenScope.Combatant))
            .AddTechnique(new TechniqueDefinition("pierce-tap")
            {
                DisplayName = "Pierce Tap",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "daze")
                        .WithChance(FormulaExpression.Constant(30)),
                ],
            })
            .Build();

        BattleState CreateBattleState() => BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["pierce-tap"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create(
                        "beta",
                        "right",
                        ["neutral"],
                        ["jab"],
                        health: 100,
                        force: 20,
                        guard: 20,
                        speed: 10,
                        traitsBySlot: new Dictionary<string, string> { ["passive"] = "iron-plate" })
                    .AddToken("ward-barrier"),
            ],
            ["left", "right"]);

        // Baseline without interceptor: ward-barrier blocks the action in BeforeAction.
        var baseline = new BattleEngine(rules, new SequenceRandomSource([45])).ExecuteRound(
            CreateBattleState(),
            TurnChoice.UseTechnique("alpha", "pierce-tap", "beta"));
        Assert.Contains(baseline.Messages, m => m.Kind == BattleEventKind.ActionFailed && m.DetailId == "ward.blocked");
        Assert.Equal(100, baseline.State.GetCombatant("beta").CurrentHealth);
        Assert.False(baseline.State.GetCombatant("beta").HasToken("daze"));

        // With ScopeModifier interceptor:
        // - BeforeAction ScopeModifier bypasses "protection" token tag before ward-barrier's Standard FailAction runs.
        // - ModifyDamage ScopeModifier suppresses beta's passive trait before iron-plate's Standard 0.5x ModifyDamage runs.
        // - AfterAction ScopeModifier scales chance 2x (30% -> 60%), so RNG roll 45 succeeds instead of failing.
        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (stage != EffectExecutionStage.ScopeModifier)
            {
                return;
            }

            if (ctx.Phase == EffectPhase.BeforeAction)
            {
                ctx.ActionExecution!.BypassTokenTag("protection");
            }
            else if (ctx.Phase == EffectPhase.ModifyDamage)
            {
                ctx.SuppressTraits(combatantId: "beta", slotId: "passive");
                Assert.True(ctx.IsTraitSuppressed("beta", "iron-plate", "passive"));
            }
            else if (ctx.Phase == EffectPhase.AfterAction)
            {
                ctx.ActionExecution!.ScaleChance(2m);
            }
        });

        // SequenceRandomSource returns 45: fails unscaled 30% chance, succeeds scaled 60% chance.
        var intercepted = new BattleEngine(rules, new SequenceRandomSource([45]), interceptor).ExecuteRound(
            CreateBattleState(),
            TurnChoice.UseTechnique("alpha", "pierce-tap", "beta"));

        Assert.DoesNotContain(intercepted.Messages, m => m.Kind == BattleEventKind.ActionFailed);
        Assert.Contains(intercepted.Messages, m => m.Kind == BattleEventKind.TechniqueUsed && m.SubjectId == "alpha");
        // Full 20 damage (not halved to 10 by iron-plate).
        Assert.Equal(80, intercepted.State.GetCombatant("beta").CurrentHealth);
        // Daze token applied because 30% * 2 = 60% > 45.
        Assert.True(intercepted.State.GetCombatant("beta").HasToken("daze"));
    }

    [Fact]
    public void ScopeModifier_cancellation_short_circuits_standard_declarative_atoms()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("consumable"))
            .AddToken(new TokenDefinition("scorch", TokenScope.Combatant) { Tags = ["status"] })
            .AddTrait(new TraitDefinition("one-shot-ward", "consumable")
            {
                Effects =
                [
                    EffectAtom.ClearTraitSlot(EffectPhase.BeforeTokenApply, ActorSelector.SourceOwner, "consumable")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                    EffectAtom.CancelProposal(EffectPhase.BeforeTokenApply, "ward.consumed")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    traitsBySlot: new Dictionary<string, string> { ["consumable"] = "one-shot-ward" }),
            ],
            ["left", "right"]);

        var standardSawContext = false;
        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase != EffectPhase.BeforeTokenApply)
            {
                return;
            }

            if (stage == EffectExecutionStage.ScopeModifier)
            {
                ctx.TokenApplication!.Cancel("early.shield");
            }
            else if (stage == EffectExecutionStage.Standard)
            {
                standardSawContext = true;
            }
        });

        var operations = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor).CreateOperations(state);
        Assert.False(operations.ApplyToken(BattleTarget.Combatant("beta"), "scorch", sourceOwnerId: "alpha"));
        Assert.False(standardSawContext);
        // Consumable ward trait was NOT consumed because ScopeModifier cancelled before Standard ran.
        Assert.Equal("one-shot-ward", state.GetCombatant("beta").TraitsBySlot["consumable"]);
    }

    [Fact]
    public void Proposal_views_reject_out_of_phase_overrides_invalid_inputs_and_stale_mutations()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        IProposalContext? retainedAfterAction = null;
        var validatedErrors = 0;

        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (stage != EffectExecutionStage.Standard)
            {
                return;
            }

            if (ctx.Phase == EffectPhase.ModifyDamage)
            {
                Assert.Null(ctx.ActionPlan);
                Assert.Null(ctx.StatStage);
                Assert.Null(ctx.TokenApplication);
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.SetBasePower(50));
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.OverrideTechniqueAffinity("neutral"));
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.OverrideOffenseStat("force"));
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.OverrideDefenseStat("guard"));
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.ModifyResourceCost(1));
                validatedErrors++;
            }
            else if (ctx.Phase == EffectPhase.BeforeAction)
            {
                Assert.Throws<ArgumentException>(() => ctx.ActionExecution!.OverrideOffenseStat("force", ActorSelector.UserBench));
                Assert.Throws<ArgumentException>(() => ctx.ActionExecution!.OverrideDefenseStat("guard", ActorSelector.UserTeam));
                Assert.Throws<ArgumentException>(() => ctx.ActionExecution!.OverrideTechniqueAffinity("   "));
                Assert.Throws<ArgumentException>(() => ctx.SuppressTraits(combatantId: "   "));
                Assert.Throws<InvalidOperationException>(() => ctx.SuppressTraits(combatantId: "missing-combatant"));
                validatedErrors++;
            }
            else if (ctx.Phase == EffectPhase.AfterAction)
            {
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.BlockAction("too.late"));
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.ScaleAccuracy(0.5m));
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.SetHitCount(2));
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.ModifyCriticalStage(1));
                Assert.Throws<InvalidOperationException>(() => ctx.ActionExecution!.BypassTokenTag("screen"));
                retainedAfterAction = ctx;
                validatedErrors++;
            }
        });

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor);
        engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal(3, validatedErrors);
        Assert.NotNull(retainedAfterAction);
        Assert.Throws<InvalidOperationException>(() => retainedAfterAction!.SuppressTraits());
        Assert.Throws<InvalidOperationException>(() => retainedAfterAction!.ActionExecution!.ScaleChance(2m));
    }

    [Fact]
    public void OnTokenExpired_notifies_interceptor_even_without_declarative_atoms()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("countdown", TokenScope.Combatant))
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, speed: 20)
                    .AddToken("countdown", stacks: 1, duration: 1),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 10),
            ],
            ["left", "right"]);

        string? expiredTokenId = null;
        string? expiredSourceTokenId = null;

        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase == EffectPhase.OnTokenExpired && stage == EffectExecutionStage.Standard)
            {
                expiredTokenId = ctx.EventTokenId;
                expiredSourceTokenId = ctx.SourceTokenId;
            }
        });

        var engine = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor);
        engine.ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.Equal("countdown", expiredTokenId);
        Assert.Equal("countdown", expiredSourceTokenId);
    }

    [Fact]
    public void Interceptor_receives_every_stage_of_a_phase_entered_with_the_action_already_blocked()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("stagger")
            {
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Tags = ["hostile"],
                Effects =
                [
                    EffectAtom.FailAction(EffectPhase.AfterHit, "stagger.halt"),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "first", PropertyValue.FromBoolean(true)),
                    EffectAtom.SetProperty(EffectPhase.AfterAction, ActorSelector.User, "second", PropertyValue.FromBoolean(true)),
                ],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["stagger"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);
        var afterActionStages = new List<EffectExecutionStage>();
        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase == EffectPhase.AfterAction)
            {
                Assert.True(ctx.ActionExecution!.IsBlocked);
                afterActionStages.Add(stage);
            }
        });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "stagger", "beta"));

        Assert.Equal([EffectExecutionStage.ScopeModifier, EffectExecutionStage.Standard], afterActionStages);
        // Declarative atoms keep the legacy rule: an inherited block halts the phase after the first executed atom.
        Assert.Equal(PropertyValue.FromBoolean(true), result.State.GetCombatant("alpha").GetProperty("first"));
        Assert.Null(result.State.GetCombatant("alpha").GetProperty("second"));
    }

    [Fact]
    public void ScopeModifier_interceptor_runs_before_collection_ordered_token_expiry_observers()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("countdown", TokenScope.Field))
            .AddTrait(new TraitDefinition("watcher", "passive")
            {
                Effects = [EffectAtom.SetProperty(EffectPhase.OnTokenExpired, ActorSelector.SourceOwner, "sawExpiry", PropertyValue.FromBoolean(true))],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], traitsBySlot: new Dictionary<string, string> { ["passive"] = "watcher" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], traitsBySlot: new Dictionary<string, string> { ["passive"] = "watcher" }),
            ],
            ["left", "right"])
            .AddFieldToken("countdown", duration: 1);
        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase == EffectPhase.OnTokenExpired && stage == EffectExecutionStage.ScopeModifier)
            {
                ctx.SuppressTraits(combatantId: "beta");
            }
        });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor).ExecuteRound(state);

        Assert.Equal(PropertyValue.FromBoolean(true), result.State.GetCombatant("alpha").GetProperty("sawExpiry"));
        Assert.Null(result.State.GetCombatant("beta").GetProperty("sawExpiry"));
    }

    [Fact]
    public void ActionPlan_priority_and_action_stat_modifiers_and_saturated_deltas_work_deterministically()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, speed: 10),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, speed: 50),
            ],
            ["left", "right"]);

        var order = new List<string>();
        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (stage != EffectExecutionStage.Standard)
            {
                return;
            }

            if (ctx.Phase == EffectPhase.PlanPriority)
            {
                if (string.Equals(ctx.UserId, "alpha", StringComparison.OrdinalIgnoreCase))
                {
                    // Saturating addition should not overflow int.MaxValue.
                    ctx.ActionPlan!.SetPriority(int.MaxValue - 1);
                    ctx.ActionPlan.ModifyPriority(10);
                    Assert.Equal(int.MaxValue, ctx.ActionPlan.Priority);
                    ctx.ActionPlan.SetPriority(1);
                    ctx.ActionPlan.ScaleActionStat(2m);
                    Assert.Equal(20, ctx.ActionPlan.ActionStat);
                }
                else
                {
                    ctx.ActionPlan!.ScaleActionStat(0.5m);
                    Assert.Equal(25, ctx.ActionPlan.ActionStat);
                    ctx.ActionPlan.SetActionStat(5);
                    Assert.Equal(5, ctx.ActionPlan.ActionStat);
                }
            }
            else if (ctx.Phase == EffectPhase.AfterAction)
            {
                order.Add(ctx.UserId);
            }
        });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(["alpha", "beta"], order);
        Assert.Equal(80, result.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(80, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void ActionExecution_ScaleAccuracy_and_saturated_numeric_inputs_clamp_cleanly()
    {
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("precise-shot")
            {
                DisplayName = "Precise Shot",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 80,
                BaseResource = 5,
                ResourceCost = 1,
            })
            .Build();

        BattleState CreateState() => BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["precise-shot"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
            ],
            ["left", "right"]);

        // Precondition: roll 50 hits with unscaled 80% accuracy and spends 1 resource (5 -> 4).
        var unscaled = new BattleEngine(rules, new SequenceRandomSource([50])).ExecuteRound(
            CreateState(),
            TurnChoice.UseTechnique("alpha", "precise-shot", "beta"));
        Assert.Equal(80, unscaled.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(4, unscaled.State.GetCombatant("alpha").GetTechniqueResource("precise-shot"));

        // Scaling accuracy by 0.5x reduces 80% -> 40%, so roll 50 misses, and saturated negative resource delta waives cost (stays 4).
        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (stage != EffectExecutionStage.Standard)
            {
                return;
            }

            if (ctx.Phase == EffectPhase.BeforeAction)
            {
                // Negative saturated resource cost delta must not underflow and waives cost cleanly.
                ctx.ActionExecution!.ModifyResourceCost(int.MinValue);
                Assert.Equal(int.MinValue + 1, ctx.ActionExecution.ResourceCost);
            }
            else if (ctx.Phase == EffectPhase.BeforeAccuracy)
            {
                ctx.ActionExecution!.ScaleAccuracy(0.5m);
            }
        });

        var scaled = new BattleEngine(rules, new SequenceRandomSource([50]), interceptor).ExecuteRound(
            unscaled.State,
            TurnChoice.UseTechnique("alpha", "precise-shot", "beta"));

        Assert.Contains(scaled.Messages, m => m.Kind == BattleEventKind.TechniqueMissed && m.SubjectId == "alpha");
        Assert.Equal(80, scaled.State.GetCombatant("beta").CurrentHealth);
        // Resource cost was waived (clamped to 0 when spent), so remaining uses stay at 4.
        Assert.Equal(4, scaled.State.GetCombatant("alpha").GetTechniqueResource("precise-shot"));
    }

    [Fact]
    public void Saturated_damage_and_stat_stage_delta_scaling_saturate_without_overflow()
    {
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100),
            ],
            ["left", "right"]);

        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (stage != EffectExecutionStage.Standard)
            {
                return;
            }

            if (ctx.Phase == EffectPhase.BeforeDirectDamage)
            {
                ctx.Damage!.SetAmount(decimal.MaxValue, "huge");
            }
            else if (ctx.Phase == EffectPhase.BeforeStatStageChange)
            {
                ctx.StatStage!.ScaleDelta(decimal.MaxValue);
                Assert.Equal(int.MaxValue, ctx.StatStage.Delta);
            }
        });

        var operations = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor).CreateOperations(state);

        // Stat stage clamps cleanly to +6 without throwing OverflowException.
        Assert.Equal(6, operations.ModifyStatStage("alpha", "force", 1, "saturate"));
        Assert.Equal(6, state.GetCombatant("alpha").GetStatStage("force"));

        // Direct damage saturates cleanly to lethal 100 damage without throwing OverflowException.
        Assert.Equal(100, operations.DealDamage("beta", 10, "saturate"));
        Assert.True(state.GetCombatant("beta").IsDefeated);
    }

    [Fact]
    public void ScopeModifier_BypassTokenTag_with_damage_multiplier_in_ModifyDamage_applies_once_per_hit_and_field_SuppressTraits_applies_globally()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("armor-veil", "passive")
            {
                Tags = ["defensive"],
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(0.5m), "armor-veil.halve")
                        .When(GuardExpression.SourceOwnerIsTarget()),
                ],
            })
            .AddToken(new TokenDefinition("light-screen", TokenScope.Side)
            {
                Tags = ["screen"],
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.ModifyDamage, FormulaExpression.Constant(0.5m), "screen.halve")
                        .When(GuardExpression.SourceSideIsTargetSide()),
                ],
            })
            .AddTechnique(new TechniqueDefinition("double-break")
            {
                DisplayName = "Double Break",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects =
                [
                    EffectAtom.SetHitCount(EffectPhase.DetermineHitCount, FormulaExpression.Constant(2)),
                ],
            })
            .Build();

        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["double-break"], health: 100, force: 20, guard: 20, speed: 20),
                TestCombatant.Create(
                    "beta",
                    "right",
                    ["neutral"],
                    ["jab"],
                    health: 100,
                    force: 20,
                    guard: 20,
                    speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "armor-veil" }),
            ],
            ["left", "right"]);
        state.GetSide("right").Tokens.Add(new StateToken("light-screen"));

        var interceptor = new DelegateProposalInterceptor((ctx, stage) =>
        {
            if (ctx.Phase == EffectPhase.ModifyDamage && stage == EffectExecutionStage.ScopeModifier)
            {
                // Field-wide tag suppression (combatantId: null) suppresses armor-veil.
                ctx.SuppressTraits(combatantId: null, slotId: null, traitTag: "defensive");
                // Bypass screen and multiply damage by 1.5x per hit without compounding across hits.
                ctx.ActionExecution!.BypassTokenTag("screen", damageMultiplier: 1.5m, detailId: "shatter.bonus");
            }
        });

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), interceptor).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "double-break", "beta"));

        // Each hit: base 20 * 1.5x = 30 (not halved by armor-veil or light-screen, and not 1.5x^2 on hit 2).
        Assert.Equal(2, result.Calculations.Count);
        Assert.All(result.Calculations, c => Assert.Equal(30m, c.FinalValue));
        Assert.Equal(40, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Noop_interceptor_leaves_pack_events_rng_draws_and_replay_identity_unchanged()
    {
        var packDir = Path.Combine(FindRepositoryRoot(), "packs", "aether-circuit");
        var pack = ContentPackLoader.LoadDirectory(packDir);

        var initial = BattleState.Create(
            [
                pack.Ruleset.CreateCombatant("alpha", "left", "cinder-kit"),
                pack.Ruleset.CreateCombatant("beta", "right", "bulwark-seed"),
            ],
            ["left", "right"]);

        var choices = new[]
        {
            TurnChoice.UseTechnique("alpha", pack.Ruleset.GetCombatantArchetype("cinder-kit").TechniqueIds[0], "beta"),
            TurnChoice.UseTechnique("beta", pack.Ruleset.GetCombatantArchetype("bulwark-seed").TechniqueIds[0], "alpha"),
        };

        var baselineRng = new CountingRandomSource(new SeededRandomSource(42));
        var baselineEngine = new BattleEngine(pack.Ruleset, baselineRng);
        var baselineResult = baselineEngine.ExecuteRound(initial, choices);

        var noopRng = new CountingRandomSource(new SeededRandomSource(42));
        var noopEngine = new BattleEngine(
            pack.Ruleset,
            noopRng,
            new DelegateProposalInterceptor((_, _) => { }));
        var noopResult = noopEngine.ExecuteRound(initial, choices);

        Assert.Equal(baselineRng.DrawCount, noopRng.DrawCount);
        Assert.Equal(baselineResult.Messages, noopResult.Messages);
        Assert.Equal(baselineResult.Calculations.Count, noopResult.Calculations.Count);
        Assert.Equal(
            baselineResult.State.GetCombatant("alpha").CurrentHealth,
            noopResult.State.GetCombatant("alpha").CurrentHealth);
        Assert.Equal(
            baselineResult.State.GetCombatant("beta").CurrentHealth,
            noopResult.State.GetCombatant("beta").CurrentHealth);

        var manifest = BattleReplayManifest.Capture(
            rulesetVersion: "1.0.0",
            contentHash: pack.ContentHash,
            seed: 42,
            choices: choices,
            result: baselineResult);
        var replay = BattleReplayRunner.Run(pack.Ruleset, initial, manifest, rulesetVersion: "1.0.0", contentHash: pack.ContentHash);
        Assert.True(replay.MatchesManifest);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SuppaBattle.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}
