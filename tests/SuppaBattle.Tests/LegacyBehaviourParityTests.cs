using SuppaBattle.Content;
using SuppaBattle.Core;

namespace SuppaBattle.Tests;

/// <summary>
/// Golden regression coverage for declarative-atom behaviour that must stay byte-for-byte identical across engine
/// refactors (event logs, calculation traces, RNG draw counts and pack <c>ContentHash</c>). Every expected value in
/// this file was captured by running these exact scenarios on the engine revision that predates the public
/// proposal seam, using only APIs that existed there.
/// </summary>
public sealed class LegacyBehaviourParityTests
{
    private static readonly FormulaExpression WeightedHalfOrDouble = FormulaExpression.WeightedRandom(
        new WeightedFormulaChoice(0.5m, 50),
        new WeightedFormulaChoice(2m, 50));

    [Fact]
    public void Aether_circuit_pack_battles_keep_identical_content_hash_event_logs_and_rng_draws()
    {
        var pack = ContentPackLoader.LoadDirectory(Path.Combine(FindRepositoryRoot(), "packs", "aether-circuit"));

        var first = RunPackBattle(pack.Ruleset, ["cinder-kit", "relay-moth"], ["bulwark-seed", "spark-imp"], seed: 42);
        var second = RunPackBattle(pack.Ruleset, ["solar-hart", "sky-glider"], ["relay-moth", "cinder-kit"], seed: 7);

        // ContentHash re-pinned when the pack started defining its innate traits (effect-free); the event-log and
        // RNG goldens below are unchanged from the original capture.
        Assert.Equal(
            "11d4ae528ecb061c947ce0a1001a51e7d4462880fec426186f1f7e3a6f9ddbb5",
            pack.ContentHash);
        Assert.Equal(
            "draws=0;r0:aa7ef5f32c0d3136:e3b0c44298fc1c14:120,96,160,104;r1:c3ada31c17cdba6d:e3b0c44298fc1c14:120,96,160,104;r2:80fca24a0ce7d107:e3b0c44298fc1c14:120,96,160,104;r3:58571194c3111bc0:6a5557f88260c914:96,96,160,104;r4:4707627c833920d1:e9eafc374c03f245:0,96,40,104",
            first);
        Assert.Equal(
            "draws=1;r0:cbbc19696fd135a1:e3b0c44298fc1c14:120,96,96,120;r1:9682242ae8ef2794:e13bfaf33a304548:38,96,96,28;r2:7d4981e2bc728e8b:42ad01ec832d480a:38,96,96,0",
            second);
    }

    [Fact]
    public void Action_atoms_with_weighted_amounts_on_a_switch_action_consume_the_legacy_draw_count()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("restless", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyAccuracy(EffectPhase.BeforeAction, WeightedHalfOrDouble, "restless.accuracy"),
                    EffectAtom.ModifyResourceCost(EffectPhase.BeforeAction, WeightedHalfOrDouble),
                    EffectAtom.ModifyBasePower(EffectPhase.BeforeAction, WeightedHalfOrDouble),
                    EffectAtom.SetHitCount(EffectPhase.BeforeAction, WeightedHalfOrDouble),
                    EffectAtom.ModifyCriticalStage(EffectPhase.BeforeAction, WeightedHalfOrDouble),
                    EffectAtom.ModifyActionStat(EffectPhase.BeforeAction, WeightedHalfOrDouble, "restless.stat"),
                    new EffectAtom { Phase = EffectPhase.BeforeAction, Kind = AtomKind.ModifyPriority, Amount = WeightedHalfOrDouble },
                ],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], traitsBySlot: new Dictionary<string, string> { ["passive"] = "restless" }),
                TestCombatant.Create("reserve", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);
        var random = new CountingRandomSource(new SeededRandomSource(3));

        var result = new BattleEngine(rules, random).ExecuteRound(state, TurnChoice.Switch("alpha", "reserve"));

        Assert.Equal("reserve", result.State.GetSide("left").ActiveCombatantId);
        Assert.Equal(
            "draws=6|events=CombatantSwitched:alpha>reserve:switch:[]:|calcs=",
            Describe(result, random.DrawCount));
    }

    [Fact]
    public void Plan_and_hit_atoms_outside_their_natural_phase_consume_the_legacy_draw_count()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("late-bloomer", "passive")
            {
                Effects =
                [
                    new EffectAtom { Phase = EffectPhase.AfterAction, Kind = AtomKind.ModifyPriority, Amount = WeightedHalfOrDouble },
                    EffectAtom.ModifyActionStat(EffectPhase.AfterAction, WeightedHalfOrDouble, "late.stat"),
                    EffectAtom.SetHitCount(EffectPhase.AfterAction, WeightedHalfOrDouble),
                    EffectAtom.ModifyCriticalStage(EffectPhase.AfterAction, WeightedHalfOrDouble),
                    EffectAtom.ModifyDamage(EffectPhase.AfterHit, WeightedHalfOrDouble, "late.damage"),
                    EffectAtom.PreserveHealthFloor(EffectPhase.AfterHit, ActorSelector.Target, WeightedHalfOrDouble, "late.floor"),
                ],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], traitsBySlot: new Dictionary<string, string> { ["passive"] = "late-bloomer" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
            ],
            ["left", "right"]);
        var random = new CountingRandomSource(new SeededRandomSource(5));

        var result = new BattleEngine(rules, random).ExecuteRound(
            state,
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(
            "draws=10|events=TechniqueUsed:alpha>beta:jab:[]:;DamageApplied:beta>:jab:[]:20;TechniqueUsed:beta>alpha:jab:[]:;DamageApplied:alpha>:jab:[]:20|calcs=Damage:alpha:20:[late.damage]20>10;Damage:beta:20:[late.damage]20>40",
            Describe(result, random.DrawCount));
    }

    [Fact]
    public void OnFaint_damage_modifiers_keep_mutating_the_lethal_damage_seen_by_later_atoms()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("last-word", "passive")
            {
                Effects =
                [
                    EffectAtom.ModifyDamage(EffectPhase.OnFaint, WeightedHalfOrDouble, "last-word.scale"),
                    EffectAtom.PreserveHealthFloor(EffectPhase.OnFaint, ActorSelector.User, FormulaExpression.Constant(1), "last-word.floor"),
                    EffectAtom.SetProperty(EffectPhase.OnFaint, ActorSelector.SourceOwner, "seenDamage", FormulaExpression.ProposedDamage()),
                ],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], force: 60),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 10, speed: 10, traitsBySlot: new Dictionary<string, string> { ["passive"] = "last-word" }),
            ],
            ["left", "right"]);
        var random = new CountingRandomSource(new SeededRandomSource(11));

        var result = new BattleEngine(rules, random).ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"));

        Assert.True(result.State.GetCombatant("beta").IsDefeated);
        Assert.Equal(
            "draws=1|events=TechniqueUsed:alpha>beta:jab:[]:;DamageApplied:beta>:jab:[]:10;CombatantDefeated:beta>:jab:[]:|calcs=Damage:alpha:60:|seen=5",
            Describe(result, random.DrawCount) + "|seen=" + result.State.GetCombatant("beta").GetProperty("seenDamage"));
    }

    [Fact]
    public void Damage_bypass_multiplier_is_not_evaluated_against_targets_without_the_bypassed_token()
    {
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("screen", TokenScope.Combatant) { Tags = ["screen"] })
            .AddTechnique(new TechniqueDefinition("shatter")
            {
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Tags = ["hostile"],
                Effects = [EffectAtom.BypassTokenTag(EffectPhase.ModifyDamage, "screen", WeightedHalfOrDouble, "shatter.bonus")],
            })
            .Build();
        var unprotected = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["shatter"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);
        var protectedState = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["shatter"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]).AddToken("screen"),
            ],
            ["left", "right"]);
        var unprotectedRandom = new CountingRandomSource(new SeededRandomSource(13));
        var protectedRandom = new CountingRandomSource(new SeededRandomSource(13));

        var unprotectedResult = new BattleEngine(rules, unprotectedRandom).ExecuteRound(unprotected, TurnChoice.UseTechnique("alpha", "shatter", "beta"));
        var protectedResult = new BattleEngine(rules, protectedRandom).ExecuteRound(protectedState, TurnChoice.UseTechnique("alpha", "shatter", "beta"));

        Assert.Equal(
            "draws=0|events=TechniqueUsed:alpha>beta:shatter:[]:;DamageApplied:beta>:shatter:[]:20|calcs=Damage:alpha:20:",
            Describe(unprotectedResult, unprotectedRandom.DrawCount));
        Assert.Equal(
            "draws=1|events=TechniqueUsed:alpha>beta:shatter:[]:;DamageApplied:beta>:shatter:[]:40|calcs=Damage:alpha:40:[shatter.bonus]20>40",
            Describe(protectedResult, protectedRandom.DrawCount));
    }

    [Fact]
    public void Raw_detail_ids_flow_unchanged_into_events_and_calculation_labels()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddToken(new TokenDefinition("mark", TokenScope.Combatant) { Tags = ["mark"] })
            .AddTrait(new TraitDefinition("padded-guard", "passive")
            {
                Effects =
                [
                    new EffectAtom { Phase = EffectPhase.ModifyDamage, Kind = AtomKind.ModifyDamage, Amount = FormulaExpression.Constant(0.5m), DetailId = "   " },
                    new EffectAtom { Phase = EffectPhase.ModifyDamage, Kind = AtomKind.PreserveHealthFloor, Target = ActorSelector.SourceOwner, Amount = FormulaExpression.Constant(95), DetailId = " floor " },
                    new EffectAtom { Phase = EffectPhase.BeforeTokenApply, Kind = AtomKind.BlockTokenApplication, TokenTag = "mark", DetailId = " ward " },
                ],
            })
            .AddTrait(new TraitDefinition("stage-fright", "passive")
            {
                Effects =
                [
                    new EffectAtom { Phase = EffectPhase.BeforeAction, Kind = AtomKind.FailAction, DetailId = " frozen " },
                ],
            })
            .AddTechnique(new TechniqueDefinition("brand")
            {
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Tags = ["hostile"],
                Effects = [EffectAtom.ApplyToken(EffectPhase.AfterHit, ActorSelector.Target, "mark")],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["brand"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10, traitsBySlot: new Dictionary<string, string> { ["passive"] = "padded-guard" }),
            ],
            ["left", "right"]);
        var frightened = BattleState.Create(
            [
                TestCombatant.Create("gamma", "left", ["neutral"], ["jab"], traitsBySlot: new Dictionary<string, string> { ["passive"] = "stage-fright" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);
        var random = new CountingRandomSource(new SeededRandomSource(17));

        var guarded = new BattleEngine(rules, random).ExecuteRound(state, TurnChoice.UseTechnique("alpha", "brand", "beta"));
        var failed = new BattleEngine(rules, random).ExecuteRound(frightened, TurnChoice.UseTechnique("gamma", "jab", "beta"));

        Assert.Equal(
            "draws=0|events=TechniqueUsed:alpha>beta:brand:[]:;DamageApplied:beta>:brand:[]:5;TokenApplicationBlocked:beta>:brand:[mark]:|calcs=Damage:alpha:5:[   ]20>10,[ floor ]10>5",
            Describe(guarded, random.DrawCount));
        Assert.Equal(
            "draws=0|events=ActionFailed:gamma>beta:jab:[ frozen ]:|calcs=",
            Describe(failed, random.DrawCount));
    }

    [Fact]
    public void Token_expiry_observers_and_off_field_end_round_atoms_resolve_in_collection_order()
    {
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTraitSlot(new TraitSlotDefinition("aura"))
            .AddToken(new TokenDefinition("countdown", TokenScope.Field) { Tags = ["timer"] })
            .AddTrait(new TraitDefinition("watcher", "passive")
            {
                Effects = [EffectAtom.SetProperty(EffectPhase.OnTokenExpired, ActorSelector.SourceOwner, "sawExpiry", PropertyValue.FromBoolean(true))],
            })
            .AddTrait(new TraitDefinition("hush", "passive")
            {
                Effects = [EffectAtom.SuppressTraits(EffectPhase.OnTokenExpired, ActorSelector.Field)],
            })
            .AddTrait(new TraitDefinition("bench-note", "passive")
            {
                Effects = [EffectAtom.SetProperty(EffectPhase.EndRound, ActorSelector.User, "benchNote", PropertyValue.FromBoolean(true)).WithTriggerWhileBenched()],
            })
            .AddTrait(new TraitDefinition("bench-hush", "aura")
            {
                Effects = [EffectAtom.SuppressTraits(EffectPhase.EndRound, ActorSelector.User).WithTriggerWhileBenched()],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], traitsBySlot: new Dictionary<string, string> { ["passive"] = "watcher" }),
                TestCombatant.Create(
                    "reserve",
                    "left",
                    ["neutral"],
                    ["jab"],
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "bench-note", ["aura"] = "bench-hush" }),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], traitsBySlot: new Dictionary<string, string> { ["passive"] = "hush" }),
            ],
            ["left", "right"])
            .AddFieldToken("countdown", duration: 1);
        var random = new CountingRandomSource(new SeededRandomSource(19));

        var result = new BattleEngine(rules, random).ExecuteRound(state);

        Assert.Equal(
            "draws=0|events=|calcs=|sawExpiry=true|benchNote=true",
            Describe(result, random.DrawCount) +
            "|sawExpiry=" + result.State.GetCombatant("alpha").GetProperty("sawExpiry") +
            "|benchNote=" + result.State.GetCombatant("reserve").GetProperty("benchNote"));
    }

    private static string RunPackBattle(RulesetDefinition ruleset, string[] leftIds, string[] rightIds, int seed)
    {
        var combatants = leftIds.Select((id, i) => ruleset.CreateCombatant($"l{i}-{id}", "left", id))
            .Concat(rightIds.Select((id, i) => ruleset.CreateCombatant($"r{i}-{id}", "right", id)))
            .ToArray();
        var state = BattleState.Create(combatants, ["left", "right"]);
        var random = new CountingRandomSource(new SeededRandomSource(seed));
        var engine = new BattleEngine(ruleset, random);
        var lines = new List<string>();

        for (var round = 0; round < 8; round++)
        {
            var leftActive = state.GetActiveCombatant("left");
            var rightActive = state.GetActiveCombatant("right");
            if (leftActive.IsDefeated || rightActive.IsDefeated)
            {
                break;
            }

            var result = engine.ExecuteRound(
                state,
                TurnChoice.UseTechnique(leftActive.Id, leftActive.TechniqueIds[round % leftActive.TechniqueIds.Count], rightActive.Id, BenchOf(state, leftActive)),
                TurnChoice.UseTechnique(rightActive.Id, rightActive.TechniqueIds[round % rightActive.TechniqueIds.Count], leftActive.Id, BenchOf(state, rightActive)));
            state = result.State;
            lines.Add(
                $"r{round}:{BattleReplayManifest.ComputeEventLogHash(result.Messages)[..16]}:{CalculationDigest(result)}:" +
                string.Join(",", state.Combatants.Select(c => c.CurrentHealth)));
        }

        return $"draws={random.DrawCount};" + string.Join(";", lines);
    }

    private static string? BenchOf(BattleState state, CombatantState active)
    {
        return state.Combatants.FirstOrDefault(c => c.SideId == active.SideId && c.Id != active.Id && !c.IsDefeated)?.Id;
    }

    private static string CalculationDigest(TurnResult result)
    {
        var text = string.Join(
            "\n",
            result.Calculations.Select(c =>
                $"{c.Kind}|{c.SubjectId}|{c.TargetId}|{c.SourceId}|{c.BaseValue}|{c.FinalValue}|{c.HitNumber}|" +
                string.Join(",", c.Modifiers.Select(m => $"{m.Label}:{m.PreviousValue}>{m.ResultValue}:{m.Operand}"))));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    private static string Describe(TurnResult result, int draws)
    {
        var events = result.Messages.Select(e => $"{e.Kind}:{e.SubjectId}>{e.TargetId}:{e.SourceId}:[{e.DetailId}]:{e.Value}");
        var calculations = result.Calculations.Select(c =>
            $"{c.Kind}:{c.SubjectId}:{c.FinalValue}:" + string.Join(",", c.Modifiers.Select(m => $"[{m.Label}]{m.PreviousValue}>{m.ResultValue}")));
        return $"draws={draws}|events={string.Join(";", events)}|calcs={string.Join(";", calculations)}";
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

    private sealed class CountingRandomSource(IRandomSource inner) : IRandomSource
    {
        public int DrawCount { get; private set; }

        public int Next(int exclusiveMax)
        {
            DrawCount++;
            return inner.Next(exclusiveMax);
        }
    }
}
