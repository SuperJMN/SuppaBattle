using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Scripting;

namespace SuppaBattle.Tests;

public sealed class LuaScriptRuntimeTests
{
    private sealed class CountingRandomSource(IRandomSource inner) : IRandomSource
    {
        public List<int> Requests { get; } = [];

        public int Next(int exclusiveMax)
        {
            Requests.Add(exclusiveMax);
            return inner.Next(exclusiveMax);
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

    private static RulesetDefinition ZapRules(string hook = "run") => TestRules.BasicBuilder()
        .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "fx", hook)))
        .Build();

    private static BattleState Duel(IReadOnlyDictionary<string, string>? betaTraits = null) => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["zap"], speed: 30),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10, traitsBySlot: betaTraits),
        ],
        ["left", "right"]);

    private static LuaScriptRuntime Runtime(string source, LuaScriptRuntimeOptions? options = null) =>
        new([new PackScriptDefinition("fx", "scripts/fx.lua", source)], options);

    private static TurnResult Zap(RulesetDefinition rules, ICustomEffectRuntime runtime, IRandomSource? random = null) =>
        new BattleEngine(rules, random ?? new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

    private static PropertyValue? AlphaProperty(TurnResult result, string key) =>
        result.State.GetCombatant("alpha").GetProperty(key);

    [Fact]
    public void Hook_inspects_combatant_state_and_writes_a_property_through_operations()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local target = ctx.combatant(ctx.targetId)
                ctx.ops.setProperty({ combatant = ctx.userId }, "seen",
                  target.id .. ":" .. target.health .. "/" .. target.maxHealth .. ":" .. target.sideId .. ":" .. ctx.phase)
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromString("beta:100/100:right:afterAction"), AlphaProperty(result, "seen"));
    }

    [Fact]
    public void Hook_reads_existing_properties_case_insensitively_and_stores_numbers_and_booleans()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local charge = ctx.getProperty({ combatant = ctx.userId }, "CHARGE")
                ctx.ops.setProperty({ combatant = ctx.userId }, "charge", charge + 1.5)
                ctx.ops.setProperty("field", "primed", true)
              end,
            }
            """);
        var state = Duel();
        state.GetCombatant("alpha").SetProperty("charge", 2);

        var result = new BattleEngine(ZapRules(), new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(PropertyValue.FromNumber(3.5m), AlphaProperty(result, "charge"));
        Assert.Equal(PropertyValue.FromBoolean(true), result.State.GetProperty("primed"));
    }

    [Fact]
    public void Hook_invokes_battle_operations_that_emit_engine_events()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                ctx.ops.dealDamage(ctx.targetId, 25, "fx")
                ctx.ops.applyToken({ combatant = ctx.targetId }, "marked", 2, 3)
              end,
            }
            """);
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("marked", TokenScope.Combatant))
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "fx", "run")))
            .Build();

        var result = Zap(rules, runtime);

        var beta = result.State.GetCombatant("beta");
        Assert.Equal(75, beta.CurrentHealth);
        Assert.Equal(2, beta.GetToken("marked")!.Stacks);
        Assert.Contains(new BattleEvent(BattleEventKind.DamageApplied, "beta", SourceId: "fx", Value: 25), result.Messages);
    }

    [Fact]
    public void Trait_hook_intercepts_a_direct_damage_proposal()
    {
        var runtime = Runtime("""
            return {
              absorb = function(ctx)
                if ctx.damage.amount >= 20 then
                  ctx.damage.scale(0.5, "fx.halved")
                end
              end,
            }
            """);
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "fx", "absorb")],
            })
            .AddTechnique(Zap(EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(30))))
            .Build();

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(85, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Trait_hook_cancels_a_direct_damage_proposal_using_method_call_syntax()
    {
        var runtime = Runtime("""
            return { absorb = function(ctx) ctx.damage:cancel("fx.absorbed") end }
            """);
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "fx", "absorb")],
            })
            .AddTechnique(Zap(EffectAtom.DealDamage(EffectPhase.AfterAction, ActorSelector.Target, FormulaExpression.Constant(30))))
            .Build();

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(100, result.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Plan_priority_hook_reorders_actions_through_the_action_plan_view()
    {
        var runtime = Runtime("""
            return { plan = function(ctx) ctx.actionPlan.modifyPriority(1) end }
            """);
        var rules = TestRules.BasicBuilder()
            .AddTechnique(new TechniqueDefinition("lunge")
            {
                DisplayName = "Lunge",
                CategoryId = "melee",
                Power = 20,
                Accuracy = 100,
                Effects = [EffectAtom.InvokeScript(EffectPhase.PlanPriority, "fx", "plan")],
            })
            .Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["lunge"], speed: 10),
            ],
            ["left", "right"]);

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"), TurnChoice.UseTechnique("beta", "lunge", "alpha"));

        Assert.Equal(
            ["beta", "alpha"],
            result.Messages.Where(x => x.Kind == BattleEventKind.TechniqueUsed).Select(x => x.SubjectId));
    }

    [Fact]
    public void Math_random_draws_once_from_the_engine_random_source_with_lua_bounds()
    {
        var runtime = Runtime("""
            return { run = function(ctx) ctx.ops.setProperty({ combatant = ctx.userId }, "roll", math.random(3, 8)) end }
            """);
        var random = new CountingRandomSource(new SequenceRandomSource([4]));

        var result = Zap(ZapRules(), runtime, random);

        // A 100-accuracy technique does not roll, so the only draw is math.random(3, 8): engine [0, 6) plus 3.
        Assert.Equal([6], random.Requests);
        Assert.Equal(PropertyValue.FromNumber(7), AlphaProperty(result, "roll"));
    }

    [Fact]
    public void Math_random_with_a_single_bound_returns_values_from_one()
    {
        var runtime = Runtime("""
            return { run = function(ctx) ctx.ops.setProperty({ combatant = ctx.userId }, "roll", math.random(4)) end }
            """);
        var random = new CountingRandomSource(new SequenceRandomSource([0]));

        var result = Zap(ZapRules(), runtime, random);

        Assert.Equal([4], random.Requests);
        Assert.Equal(PropertyValue.FromNumber(1), AlphaProperty(result, "roll"));
    }

    [Theory]
    [InlineData("while true do end")]
    [InlineData("local function spin() return spin() end spin()")]
    [InlineData("for i = 1, 1e12 do local _ = i * 2 end")]
    public void Runaway_hook_aborts_with_a_budget_error_and_leaves_the_caller_state_untouched(string body)
    {
        var runtime = Runtime($"return {{ run = function(ctx) {body} end }}", new LuaScriptRuntimeOptions { InstructionBudget = 5_000 });
        var state = Duel();

        var error = Assert.Throws<LuaScriptException>(() =>
            new BattleEngine(ZapRules(), new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
                .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "zap", "beta")));

        Assert.Equal(LuaScriptErrorKind.InstructionBudgetExceeded, error.Kind);
        Assert.Equal("fx", error.ScriptId);
        Assert.Equal("run", error.HookName);
        Assert.Equal(100, state.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Runaway_loop_inside_pcall_cannot_swallow_the_budget_abort()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                while true do
                  pcall(function() while true do end end)
                  xpcall(function() while true do end end, function(e) return e end)
                end
              end,
            }
            """, new LuaScriptRuntimeOptions { InstructionBudget = 5_000 });

        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules(), runtime));

        Assert.Equal(LuaScriptErrorKind.InstructionBudgetExceeded, error.Kind);
    }

    [Fact]
    public void Runtime_stays_usable_after_a_budget_abort()
    {
        var runtime = Runtime("""
            return {
              spin = function(ctx) while true do end end,
              run = function(ctx) ctx.ops.setProperty({ combatant = ctx.userId }, "ok", true) end,
            }
            """, new LuaScriptRuntimeOptions { InstructionBudget = 5_000 });
        Assert.Throws<LuaScriptException>(() => Zap(ZapRules("spin"), runtime));

        var result = Zap(ZapRules("run"), runtime);

        Assert.Equal(PropertyValue.FromBoolean(true), AlphaProperty(result, "ok"));
    }

    [Fact]
    public void Budget_boundary_is_charged_in_whole_instruction_blocks()
    {
        const string source = "return { run = function(ctx) for i = 1, 1000 do end end }";

        var overBudget = Assert.Throws<LuaScriptException>(() =>
            Zap(ZapRules(), Runtime(source, new LuaScriptRuntimeOptions { InstructionBudget = 959 })));
        var withinBudget = Zap(ZapRules(), Runtime(source, new LuaScriptRuntimeOptions { InstructionBudget = 960 }));

        // About a thousand VM instructions are charged as fifteen whole blocks of 64.
        Assert.Equal(64, LuaScriptRuntime.InstructionCheckInterval);
        Assert.Equal(LuaScriptErrorKind.InstructionBudgetExceeded, overBudget.Kind);
        Assert.Equal(100, withinBudget.State.GetCombatant("beta").CurrentHealth);
    }

    [Fact]
    public void Host_string_work_is_charged_against_the_budget()
    {
        var runtime = Runtime("""
            return { run = function(ctx) for i = 1, 100 do string.rep("ab", 30000) end end }
            """, new LuaScriptRuntimeOptions { InstructionBudget = 5_000 });

        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules(), runtime));

        Assert.Equal(LuaScriptErrorKind.InstructionBudgetExceeded, error.Kind);
    }

    [Theory]
    [InlineData("local t = {} for i = 1, 1000 do t[i] = string.rep('a', 60) end for k = 1, 1000 do table.concat(t) end")]
    [InlineData("for k = 1, 2000 do pcall(table.unpack, {}, 1, 500000) end")]
    [InlineData("local t = { string.byte(string.rep('a', 65536), 1, -1) } for k = 1, 20000 do pcall(table.concat, t) end")]
    [InlineData("local t = {} for i = 1, 500 do t[i] = string.rep('a', 60000) .. i end for k = 1, 100 do table.sort(t) end")]
    public void Table_functions_charge_their_real_cost_against_the_budget(string body)
    {
        var runtime = Runtime($"return {{ run = function(ctx) {body} end }}");

        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules(), runtime));

        Assert.Equal(LuaScriptErrorKind.InstructionBudgetExceeded, error.Kind);
    }

    [Fact]
    public void Oversized_table_concat_is_rejected_before_its_result_is_built()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local s = string.rep("a", 60000)
                local t = {}
                for i = 1, 1000 do t[i] = s end
                local failures = 0
                for k = 1, 10 do
                  if not pcall(table.concat, t) then failures = failures + 1 end
                end
                ctx.ops.setProperty({ combatant = ctx.userId }, "failures", failures)
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        // Each call stops scanning (and is charged) once the result would pass the cap, instead of first building a
        // 60-million-character string.
        Assert.Equal(PropertyValue.FromNumber(10), AlphaProperty(result, "failures"));
    }

    [Fact]
    public void Metered_table_functions_keep_their_lua_results()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local t = { "c", "a", "b" }
                table.sort(t)
                local lengthy = setmetatable({ "x", "y", "z" }, { __len = function() return 2 end })
                local a, b = table.unpack(lengthy)
                local text = table.concat(t, ",") .. "|" .. table.concat(lengthy, "-") .. "|" .. a .. b .. "|" .. table.concat({ 1, 2.5 }, " ", 1, 2)
                ctx.ops.setProperty({ combatant = ctx.userId }, "text", text)
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromString("a,b,c|x-y|xy|1 2.5"), AlphaProperty(result, "text"));
    }

    [Fact]
    public void Repeating_an_empty_string_returns_immediately()
    {
        var runtime = Runtime("""
            return { run = function(ctx) ctx.ops.setProperty({ combatant = ctx.userId }, "length", #string.rep("", 2^31 - 1)) end }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromNumber(0), AlphaProperty(result, "length"));
    }

    [Fact]
    public void Plain_find_and_exact_ldexp_remain_available()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                ctx.ops.setProperty({ combatant = ctx.userId }, "found", string.find("a.b.c", ".", 3, true))
                ctx.ops.setProperty({ combatant = ctx.userId }, "scaled", math.ldexp(3, 4))
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromNumber(4), AlphaProperty(result, "found"));
        Assert.Equal(PropertyValue.FromNumber(48), AlphaProperty(result, "scaled"));
    }

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("sv-SE")]
    public void String_casing_and_formatting_ignore_the_device_culture(string cultureName)
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local text = ("fix"):upper() .. "|" .. ("I"):lower() .. "|" .. string.format("%d", -5) .. "|" .. (-5 .. "") .. "|" .. tostring(1.5)
                ctx.ops.setProperty({ combatant = ctx.userId }, "text", text)
              end,
            }
            """);
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        TurnResult result;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(cultureName);
            result = Zap(ZapRules(), runtime);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }

        Assert.Equal(PropertyValue.FromString("FIX|i|-5|-5|1.5"), AlphaProperty(result, "text"));
    }

    [Fact]
    public void Budget_is_shared_by_nested_hooks_of_one_outermost_invocation()
    {
        var scripts = new[]
        {
            new PackScriptDefinition("outer", "outer.lua", """
                return { run = function(ctx) for i = 1, 2000 do ctx.ops.dealDamage(ctx.targetId, 1, "outer") end end }
                """),
            // Each nested hook stays far below the budget on its own, and so does the outer loop (about 16 000
            // instructions); only their sum exceeds it.
            new PackScriptDefinition("shell", "shell.lua", "return { absorb = function(ctx) for i = 1, 1000 do end end }"),
        };
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "shell", "absorb")],
            })
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "outer", "run")))
            .Build();

        var error = Assert.Throws<LuaScriptException>(() =>
            new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, new LuaScriptRuntime(scripts))
                .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta")));

        Assert.Equal(LuaScriptErrorKind.InstructionBudgetExceeded, error.Kind);
    }

    private sealed class FaultyRandomSource : IRandomSource
    {
        public int Next(int exclusiveMax) => throw new NotSupportedException("random source fault");
    }

    [Fact]
    public void Host_faults_inside_operations_reach_the_caller_unchanged_even_through_pcall()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                pcall(math.random, 1, 6)
                ctx.ops.setProperty({ combatant = ctx.userId }, "continued", true)
              end,
            }
            """);

        var error = Assert.Throws<NotSupportedException>(() => Zap(ZapRules(), runtime, new FaultyRandomSource()));

        Assert.Equal("random source fault", error.Message);
    }

    [Theory]
    [InlineData("os.time()")]
    [InlineData("io.write('x')")]
    [InlineData("debug.getinfo(1)")]
    [InlineData("require('x')")]
    [InlineData("package.path = ''")]
    [InlineData("dofile('x')")]
    [InlineData("loadfile('x')")]
    [InlineData("load('return 1')")]
    [InlineData("print('x')")]
    [InlineData("collectgarbage()")]
    [InlineData("coroutine.create(function() end)")]
    [InlineData("string.dump(function() end)")]
    [InlineData("math.randomseed(1)")]
    [InlineData("math.random()")]
    [InlineData("math.sin(1)")]
    [InlineData("math.random(2, 1)")]
    [InlineData("string.rep('x', 2000)")]
    [InlineData("table.concat({ string.rep('x', 600), string.rep('y', 600) })")]
    [InlineData("string.match('abc', 'b')")]
    [InlineData("string.gsub('abc', 'b', 'c')")]
    [InlineData("string.gmatch('abc', 'b')")]
    [InlineData("string.find('abc', 'b')")]
    [InlineData("math.ldexp(1, 0.5)")]
    [InlineData("table.concat(setmetatable({ 'a' }, { __len = function() return 'x' end }))")]
    [InlineData("table.unpack(setmetatable({ 'a' }, { __len = function() return 2^40 end }))")]
    public void Disallowed_operations_abort_with_a_controlled_runtime_error(string statement)
    {
        var runtime = Runtime($"return {{ run = function(ctx) {statement} end }}", new LuaScriptRuntimeOptions { MaxStringLength = 1_000 });

        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules(), runtime));

        Assert.Equal(LuaScriptErrorKind.Runtime, error.Kind);
        Assert.Equal("fx", error.ScriptId);
    }

    [Fact]
    public void Deep_reentrant_recursion_fails_with_a_call_depth_error()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local t = setmetatable({}, { __index = function(self, key) return self[key] end })
                return t.anything
              end,
            }
            """);

        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules(), runtime));

        Assert.Equal(LuaScriptErrorKind.Runtime, error.Kind);
        Assert.Contains("stack overflow", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Reentrant_recursion_depth_is_bounded_by_max_call_depth_regardless_of_thread_stack_size()
    {
        const string source = """
            return {
              run = function(ctx)
                local depth = 0
                local t = setmetatable({}, { __index = function(self, key) depth = depth + 1 return self[key] end })
                pcall(function() return t.anything end)
                ctx.ops.setProperty({ combatant = ctx.userId }, "depth", depth)
              end,
            }
            """;
        var options = new LuaScriptRuntimeOptions();
        PropertyValue? onSmallStack = null;
        var thread = new Thread(() => onSmallStack = AlphaProperty(Zap(ZapRules(), Runtime(source, options)), "depth"), maxStackSize: 256 * 1024);
        thread.Start();
        thread.Join();

        var onCurrentThread = AlphaProperty(Zap(ZapRules(), Runtime(source, options)), "depth");

        Assert.Equal(PropertyValue.FromNumber(124), onCurrentThread);
        Assert.Equal(onCurrentThread, onSmallStack);
    }

    [Fact]
    public void Globals_upvalues_and_library_changes_do_not_survive_between_invocations()
    {
        var runtime = Runtime("""
            local calls = 0
            return {
              run = function(ctx)
                calls = calls + 1
                counter = (counter or 0) + 1
                local seen = string.upper("a") .. calls .. counter
                string.upper = function() return "patched" end
                math.floor = nil
                ctx.ops.setProperty({ combatant = ctx.userId }, "seen", seen)
              end,
            }
            """);

        var first = Zap(ZapRules(), runtime);
        var second = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromString("A11"), AlphaProperty(first, "seen"));
        Assert.Equal(PropertyValue.FromString("A11"), AlphaProperty(second, "seen"));
    }

    [Fact]
    public void String_metatable_is_locked_so_shared_library_state_cannot_be_reached()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                ctx.ops.setProperty({ combatant = ctx.userId }, "meta", tostring(getmetatable("")) .. "|" .. ("abc"):upper())
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromString("false|ABC"), AlphaProperty(result, "meta"));
    }

    [Fact]
    public void Tostring_and_format_hide_reference_identities()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local shown = tostring({}) .. "|" .. tostring(type) .. "|" .. string.format("%s %s %d", {}, 1.5, 2)
                  .. "|" .. tostring(setmetatable({}, { __tostring = function() return "custom" end }))
                ctx.ops.setProperty({ combatant = ctx.userId }, "shown", shown)
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromString("table|function|table 1.5 2|custom"), AlphaProperty(result, "shown"));
    }

    [Theory]
    [InlineData("beta", "beta:right")]
    [InlineData("BETA", "beta:right")]
    [InlineData("  Beta  ", "beta:right")]
    [InlineData("", "nil")]
    [InlineData("   ", "nil")]
    [InlineData("gamma", "nil")]
    public void Combatant_lookup_trims_ignores_case_and_returns_nil_for_blank_or_unknown_ids(string id, string expected)
    {
        var runtime = Runtime($$"""
            return {
              run = function(ctx)
                local found = ctx.combatant("{{id}}")
                ctx.ops.setProperty({ combatant = ctx.userId }, "found", found and (found.id .. ":" .. found.sideId) or "nil")
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromString(expected), AlphaProperty(result, "found"));
    }

    [Theory]
    [InlineData("right", "right:beta")]
    [InlineData("RIGHT", "right:beta")]
    [InlineData("  Right  ", "right:beta")]
    [InlineData("", "nil")]
    [InlineData("   ", "nil")]
    [InlineData("center", "nil")]
    public void Side_lookup_trims_ignores_case_and_returns_nil_for_blank_or_unknown_ids(string id, string expected)
    {
        var runtime = Runtime($$"""
            return {
              run = function(ctx)
                local found = ctx.side("{{id}}")
                ctx.ops.setProperty({ combatant = ctx.userId }, "found", found and (found.id .. ":" .. found.activeCombatantId) or "nil")
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromString(expected), AlphaProperty(result, "found"));
    }

    [Fact]
    public void Get_property_resolves_padded_other_case_combatant_and_side_ids()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local combatantMark = ctx.getProperty({ combatant = "  BETA " }, "mark")
                local sideMark = ctx.getProperty({ side = " Right " }, "mark")
                ctx.ops.setProperty({ combatant = ctx.userId }, "marks", combatantMark .. "|" .. sideMark)
              end,
            }
            """);
        var state = Duel();
        state.GetCombatant("beta").SetProperty("mark", "combatant");
        state.GetSide("right").SetProperty("mark", "side");

        var result = new BattleEngine(ZapRules(), new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "zap", "beta"));

        Assert.Equal(PropertyValue.FromString("combatant|side"), AlphaProperty(result, "marks"));
    }

    [Fact]
    public void Context_and_proposal_views_are_read_only()
    {
        var runtime = Runtime("""
            return { run = function(ctx) ctx.userId = "beta" end }
            """);

        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules(), runtime));

        Assert.Equal(LuaScriptErrorKind.Runtime, error.Kind);
        Assert.Contains("read-only", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Editing_a_state_snapshot_does_not_change_battle_state()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local beta = ctx.combatant("beta")
                beta.health = 1
                beta.properties.flag = true
                ctx.ops.setProperty({ combatant = ctx.userId }, "after", ctx.combatant("beta").health)
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromNumber(100), AlphaProperty(result, "after"));
        Assert.Equal(100, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Empty(result.State.GetCombatant("beta").Properties);
    }

    [Fact]
    public void Non_integral_numbers_are_rejected_where_the_engine_expects_integers()
    {
        var runtime = Runtime("""
            return { run = function(ctx) ctx.ops.dealDamage(ctx.targetId, 2.5) end }
            """);

        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules(), runtime));

        Assert.Equal(LuaScriptErrorKind.Runtime, error.Kind);
    }

    [Fact]
    public void Engine_argument_errors_are_catchable_lua_errors()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local ok = pcall(ctx.ops.dealDamage, "nobody", 5)
                ctx.ops.setProperty({ combatant = ctx.userId }, "ok", ok)
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromBoolean(false), AlphaProperty(result, "ok"));
    }

    [Fact]
    public void Redirect_outside_before_action_is_a_catchable_lua_error()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                local ok = pcall(ctx.actionExecution.redirectTarget, ctx.userId)
                ctx.ops.setProperty({ combatant = ctx.userId }, "redirected", ok)
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromBoolean(false), AlphaProperty(result, "redirected"));
        Assert.DoesNotContain(result.Messages, e => e.Kind == BattleEventKind.ActionRedirected);
    }

    [Fact]
    public void Before_action_hook_redirects_the_action_and_reads_the_pending_redirect()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                ctx.actionExecution:redirectTarget(ctx.userId, "fx.bounce")
                ctx.ops.setProperty({ combatant = ctx.userId }, "pending", ctx.actionExecution.redirectTargetId)
              end,
            }
            """);
        var rules = TestRules.BasicBuilder()
            .AddToken(new TokenDefinition("marked", TokenScope.Combatant))
            .AddTechnique(Zap(
                EffectAtom.InvokeScript(EffectPhase.BeforeAction, "fx", "run"),
                EffectAtom.ApplyToken(EffectPhase.AfterAction, ActorSelector.Target, "marked")))
            .Build();

        var result = Zap(rules, runtime);

        Assert.Equal(PropertyValue.FromString("alpha"), AlphaProperty(result, "pending"));
        Assert.True(result.State.GetCombatant("alpha").HasToken("marked"));
        Assert.Contains(new BattleEvent(BattleEventKind.ActionRedirected, "alpha", "alpha", "zap", "fx.bounce"), result.Messages);
    }

    [Fact]
    public void Copy_form_operation_reports_whether_the_form_was_copied()
    {
        var runtime = Runtime("""
            return {
              run = function(ctx)
                ctx.ops.setProperty({ combatant = ctx.userId }, "self", ctx.ops.copyForm(ctx.userId, ctx.userId))
                ctx.ops.setProperty({ combatant = ctx.userId }, "other", ctx.ops.copyForm(ctx.targetId, ctx.userId, "fx"))
              end,
            }
            """);

        var result = Zap(ZapRules(), runtime);

        Assert.Equal(PropertyValue.FromBoolean(false), AlphaProperty(result, "self"));
        Assert.Equal(PropertyValue.FromBoolean(true), AlphaProperty(result, "other"));
        Assert.Equal("beta-archetype", result.State.GetCombatant("alpha").ArchetypeId);
    }

    [Fact]
    public void Nested_hook_failure_aborts_the_whole_script_chain_even_inside_an_outer_pcall()
    {
        var scripts = new[]
        {
            new PackScriptDefinition("outer", "outer.lua", """
                return {
                  run = function(ctx)
                    pcall(ctx.ops.dealDamage, ctx.targetId, 10, "outer")
                    ctx.ops.setProperty({ combatant = ctx.userId }, "continued", true)
                  end,
                }
                """),
            new PackScriptDefinition("shell", "shell.lua", "return { absorb = function(ctx) while true do end end }"),
        };
        var runtime = new LuaScriptRuntime(scripts, new LuaScriptRuntimeOptions { InstructionBudget = 5_000 });
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "shell", "absorb")],
            })
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "outer", "run")))
            .Build();

        var error = Assert.Throws<LuaScriptException>(() =>
            new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
                .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta")));

        Assert.Equal(LuaScriptErrorKind.InstructionBudgetExceeded, error.Kind);
        Assert.Equal("shell", error.ScriptId);
        Assert.Equal("absorb", error.HookName);
    }

    [Fact]
    public void Nested_hook_runtime_error_cannot_be_swallowed_by_an_outer_pcall()
    {
        var scripts = new[]
        {
            new PackScriptDefinition("outer", "outer.lua", """
                return {
                  run = function(ctx)
                    local ok = pcall(ctx.ops.dealDamage, ctx.targetId, 10, "outer")
                    ctx.ops.setProperty({ combatant = ctx.userId }, "continued", ok)
                  end,
                }
                """),
            new PackScriptDefinition("shell", "shell.lua", "return { absorb = function(ctx) error('boom') end }"),
        };
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "shell", "absorb")],
            })
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "outer", "run")))
            .Build();

        var error = Assert.Throws<LuaScriptException>(() =>
            new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, new LuaScriptRuntime(scripts))
                .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta")));

        Assert.Equal(LuaScriptErrorKind.Runtime, error.Kind);
        Assert.Equal("shell", error.ScriptId);
        Assert.Contains("boom", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Nested_hooks_run_through_operations_and_see_their_own_context()
    {
        var scripts = new[]
        {
            new PackScriptDefinition("outer", "outer.lua", """
                return { run = function(ctx) ctx.ops.dealDamage(ctx.targetId, 40, "outer") end }
                """),
            new PackScriptDefinition("shell", "shell.lua", """
                return {
                  absorb = function(ctx)
                    ctx.damage.setAmount(ctx.damage.amount - 15)
                    ctx.ops.setProperty({ combatant = ctx.sourceOwnerId }, "absorbed", ctx.sourceTraitId)
                  end,
                }
                """),
        };
        var rules = TestRules.BasicBuilder()
            .AddTraitSlot(new TraitSlotDefinition("passive"))
            .AddTrait(new TraitDefinition("shell", "passive")
            {
                Effects = [EffectAtom.InvokeScript(EffectPhase.BeforeDirectDamage, "shell", "absorb")],
            })
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "outer", "run")))
            .Build();

        var result = new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, new LuaScriptRuntime(scripts))
            .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta"));

        var beta = result.State.GetCombatant("beta");
        Assert.Equal(75, beta.CurrentHealth);
        Assert.Equal(PropertyValue.FromString("shell"), beta.GetProperty("absorbed"));
    }

    [Fact]
    public void Script_ids_and_hook_names_match_case_insensitively()
    {
        var runtime = new LuaScriptRuntime(
            [new PackScriptDefinition("Effects", "fx.lua", "return { OnZap = function(ctx) ctx.ops.setProperty({ combatant = ctx.userId }, 'ok', true) end }")]);
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "effects", "onzap")))
            .Build();

        var result = Zap(rules, runtime);

        Assert.Equal(PropertyValue.FromBoolean(true), AlphaProperty(result, "ok"));
    }

    [Fact]
    public void Unknown_script_is_reported_as_a_controlled_error()
    {
        var runtime = Runtime("return {}");
        var rules = TestRules.BasicBuilder()
            .AddTechnique(Zap(EffectAtom.InvokeScript(EffectPhase.AfterAction, "absent", "run")))
            .Build();

        var error = Assert.Throws<LuaScriptException>(() => Zap(rules, runtime));

        Assert.Equal(LuaScriptErrorKind.UnknownScript, error.Kind);
        Assert.Equal("absent", error.ScriptId);
    }

    [Fact]
    public void Unknown_hook_is_reported_as_a_controlled_error()
    {
        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules("absent"), Runtime("return { run = function() end }")));

        Assert.Equal(LuaScriptErrorKind.UnknownHook, error.Kind);
        Assert.Equal("absent", error.HookName);
    }

    [Fact]
    public void Hook_names_that_differ_only_by_case_are_ambiguous()
    {
        var error = Assert.Throws<LuaScriptException>(() =>
            Zap(ZapRules("RUN"), Runtime("return { run = function() end, Run = function() end }")));

        Assert.Equal(LuaScriptErrorKind.UnknownHook, error.Kind);
    }

    [Fact]
    public void Script_that_does_not_return_a_hook_table_is_an_invalid_module()
    {
        var error = Assert.Throws<LuaScriptException>(() => Zap(ZapRules(), Runtime("return 42")));

        Assert.Equal(LuaScriptErrorKind.InvalidModule, error.Kind);
    }

    [Fact]
    public void Syntax_errors_fail_at_construction()
    {
        var error = Assert.Throws<LuaScriptException>(() => Runtime("return {"));

        Assert.Equal(LuaScriptErrorKind.Compile, error.Kind);
        Assert.Equal("fx", error.ScriptId);
    }

    [Fact]
    public void Construction_rejects_unresolved_sources_duplicate_ids_and_invalid_options()
    {
        Assert.Throws<ArgumentException>(() => new LuaScriptRuntime([new PackScriptDefinition("fx", "fx.lua", null)]));
        Assert.Throws<ArgumentException>(() => new LuaScriptRuntime(
            [new PackScriptDefinition("fx", "a.lua", "return {}"), new PackScriptDefinition(" FX ", "b.lua", "return {}")]));
        Assert.Throws<ArgumentException>(() => new LuaScriptRuntime([new PackScriptDefinition(" ", "a.lua", "return {}")]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Runtime("return {}", new LuaScriptRuntimeOptions { InstructionBudget = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Runtime("return {}", new LuaScriptRuntimeOptions { MaxCallDepth = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Runtime("return {}", new LuaScriptRuntimeOptions { MaxStringLength = -1 }));
    }

    [Fact]
    public void Fresh_and_reused_runtimes_replay_scripted_battles_identically()
    {
        const string source = """
            return {
              run = function(ctx)
                local roll = math.random(1, 10)
                ctx.ops.dealDamage(ctx.targetId, roll * 3, "fx")
                ctx.ops.emitEvent("traitActivated", ctx.userId, ctx.targetId, "fx", "fx.roll", roll)
              end,
            }
            """;
        var rules = ZapRules();
        TurnChoice[] choices = [TurnChoice.UseTechnique("alpha", "zap", "beta"), TurnChoice.UseTechnique("beta", "jab", "alpha")];
        var recordingRuntime = Runtime(source);
        var recorded = new BattleEngine(rules, new SeededRandomSource(42), proposalInterceptor: null, recordingRuntime)
            .ExecuteRound(Duel(), choices);
        var manifest = BattleReplayManifest.Capture("rules-v1", "content-v1", 42, choices, recorded, "engine-v1", recordingRuntime);
        var reused = Runtime(source);
        new BattleEngine(rules, new SeededRandomSource(7), proposalInterceptor: null, reused).ExecuteRound(Duel(), choices);

        var freshReplay = BattleReplayRunner.Run(rules, Duel(), manifest, "rules-v1", "content-v1", "engine-v1", Runtime(source));
        var reusedReplay = BattleReplayRunner.Run(rules, Duel(), manifest, "rules-v1", "content-v1", "engine-v1", reused);

        Assert.Contains(recorded.Messages, x => x.DetailId == "fx.roll");
        Assert.True(freshReplay.MatchesManifest);
        Assert.True(reusedReplay.MatchesManifest);
    }

    [Fact]
    public void Runtime_built_from_a_loaded_pack_runs_its_declared_script_hooks()
    {
        const string json = """
            {
              "id": "scripted-pack",
              "scripts": [ { "id": "ward", "path": "scripts/ward.lua" } ],
              "ruleset": {
                "id": "scripted-rules",
                "affinities": [ { "id": "neutral" } ],
                "statSchema": {
                  "health": "vitality",
                  "action": "tempo",
                  "offenseByCategory": { "melee": "force" },
                  "defenseByCategory": { "melee": "guard" }
                },
                "traitSlots": [ { "id": "passive" } ],
                "traits": [
                  {
                    "id": "ward-shell",
                    "slotId": "passive",
                    "effects": [ { "phase": "modifyDamage", "kind": "invokeScript", "scriptId": "ward", "hook": "soften" } ]
                  }
                ],
                "techniques": [ { "id": "jab", "displayName": "Jab", "categoryId": "melee", "power": 20, "accuracy": 100 } ]
              }
            }
            """;
        var pack = ContentPackLoader.LoadJson(json, path => path == "scripts/ward.lua"
            ? """
              return {
                soften = function(ctx)
                  if ctx.targetId == ctx.sourceOwnerId then ctx.damage.setAmount(ctx.damage.amount - 5) end
                end,
              }
              """
            : null);
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], speed: 30),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10,
                    traitsBySlot: new Dictionary<string, string> { ["passive"] = "ward-shell" }),
            ],
            ["left", "right"]);

        var result = new BattleEngine(pack.Ruleset, new SequenceRandomSource([0]), proposalInterceptor: null, LuaScriptRuntime.FromPack(pack))
            .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "jab", "beta"), TurnChoice.UseTechnique("beta", "jab", "alpha"));

        Assert.Equal(85, result.State.GetCombatant("beta").CurrentHealth);
        Assert.Equal(80, result.State.GetCombatant("alpha").CurrentHealth);
    }
}
