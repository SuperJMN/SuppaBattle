using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Scripting;

namespace SuppaBattle.Tests;

public sealed class LuaScriptMemoryBudgetTests
{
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

    private static LuaScriptRuntime Hook(string body, LuaScriptRuntimeOptions? options = null) =>
        Runtime($"return {{ run = function(ctx) {body} end }}", options);

    private static TurnResult Zap(ICustomEffectRuntime runtime, string hook = "run") =>
        new BattleEngine(ZapRules(hook), new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
            .ExecuteRound(Duel(), TurnChoice.UseTechnique("alpha", "zap", "beta"));

    private static PropertyValue? AlphaProperty(TurnResult result, string key) =>
        result.State.GetCombatant("alpha").GetProperty(key);

    [Fact]
    public void Doubling_a_string_in_a_loop_aborts_with_a_memory_budget_error_and_leaves_the_caller_state_untouched()
    {
        var runtime = Hook("""
            ctx.ops.dealDamage(ctx.targetId, 10, "fx")
            local s = "x"
            for i = 1, 24 do s = s .. s end
            """);
        var state = Duel();

        var error = Assert.Throws<LuaScriptException>(() =>
            new BattleEngine(ZapRules(), new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
                .ExecuteRound(state, TurnChoice.UseTechnique("alpha", "zap", "beta")));

        // 24 doublings would build a 16-million-character string; the default budget is about four million.
        Assert.Equal(LuaScriptErrorKind.MemoryBudgetExceeded, error.Kind);
        Assert.Equal("fx", error.ScriptId);
        Assert.Equal("run", error.HookName);
        Assert.Equal(100, state.GetCombatant("beta").CurrentHealth);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("sv-SE")]
    [InlineData("fa-IR")]
    public void Memory_budget_boundary_is_exact_in_characters_whatever_the_device_culture(string cultureName)
    {
        // string.rep creates 100 characters and the concatenation 212 more: "12.5" and "Infinity" are formatted with
        // the invariant culture, whatever decimal separator or infinity symbol the device culture uses.
        const string body = """
            local a = string.rep("x", 100)
            local b = a .. a .. 12.5 .. 1 / 0
            ctx.ops.setProperty({ combatant = ctx.userId }, "length", #b)
            """;
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        LuaScriptException overBudget;
        TurnResult withinBudget;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(cultureName);
            overBudget = Assert.Throws<LuaScriptException>(() => Zap(Hook(body, new LuaScriptRuntimeOptions { MemoryBudget = 311 })));
            withinBudget = Zap(Hook(body, new LuaScriptRuntimeOptions { MemoryBudget = 312 }));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }

        Assert.Equal(LuaScriptErrorKind.MemoryBudgetExceeded, overBudget.Kind);
        Assert.Equal(PropertyValue.FromNumber(212), AlphaProperty(withinBudget, "length"));
    }

    [Theory]
    [InlineData("pcall(grow)")]
    [InlineData("xpcall(grow, function(e) return e end)")]
    [InlineData("pcall(function() pcall(grow) end)")]
    public void Protected_calls_cannot_observe_memory_exhaustion(string call)
    {
        var runtime = Hook($"""
            local function grow() local s = "x" for i = 1, 24 do s = s .. s end end
            {call}
            ctx.ops.setProperty({"{"} combatant = ctx.userId {"}"}, "observed", true)
            """);

        var error = Assert.Throws<LuaScriptException>(() => Zap(runtime));

        Assert.Equal(LuaScriptErrorKind.MemoryBudgetExceeded, error.Kind);
    }

    [Fact]
    public void Strings_kept_alive_in_a_table_are_charged_cumulatively()
    {
        // Every string is far below the budget; together they pass it.
        var runtime = Hook("""
            local s = string.rep("a", 60000)
            local kept = {}
            for i = 1, 100 do kept[i] = s .. i end
            """);

        var error = Assert.Throws<LuaScriptException>(() => Zap(runtime));

        Assert.Equal(LuaScriptErrorKind.MemoryBudgetExceeded, error.Kind);
    }

    [Fact]
    public void Concat_metamethod_chains_charge_every_intermediate_join()
    {
        // The concatenation operands are one-character strings; the 60 000-character joins come from metamethod
        // results, so charging only the operands would never reach the budget.
        var runtime = Hook("""
            local big = string.rep("a", 60000)
            local o = setmetatable({}, { __concat = function() return big end })
            for i = 1, 100 do local joined = "z" .. o .. "z" .. o end
            """);

        var error = Assert.Throws<LuaScriptException>(() => Zap(runtime));

        Assert.Equal(LuaScriptErrorKind.MemoryBudgetExceeded, error.Kind);
    }

    [Fact]
    public void Memory_abort_inside_a_concat_metamethod_cannot_be_swallowed()
    {
        var runtime = Hook("""
            local o = setmetatable({}, { __concat = function() local s = "x" for i = 1, 24 do s = s .. s end return s end })
            pcall(function() return "a" .. o end)
            ctx.ops.setProperty({ combatant = ctx.userId }, "observed", true)
            """);

        var error = Assert.Throws<LuaScriptException>(() => Zap(runtime));

        Assert.Equal(LuaScriptErrorKind.MemoryBudgetExceeded, error.Kind);
    }

    private const string ConcatMetamethods = """
        local function side(v, mark) if type(v) == "table" then return mark end return v end
        local o = setmetatable({}, { __concat = function(a, b) return side(a, "L") .. "|" .. side(b, "R") end })
        local seven = setmetatable({}, { __concat = function() return 7 end })
        """;

    [Theory]
    [InlineData("\"x\" .. o .. \"y\" .. 1", "string:xL|y1")]
    [InlineData("\"a\" .. seven", "number:7")]
    [InlineData("o .. o", "string:L|R")]
    [InlineData("1 .. o", "string:1|R")]
    [InlineData("\"\" .. o", "string:|R")]
    [InlineData("o .. \"\" .. \"\"", "string:L|")]
    public void Concat_metamethods_keep_their_lua_semantics(string expression, string expected)
    {
        var runtime = Hook($$"""
            {{ConcatMetamethods}}
            local r = {{expression}}
            ctx.ops.setProperty({ combatant = ctx.userId }, "joined", type(r) .. ":" .. tostring(r))
            """);

        var result = Zap(runtime);

        Assert.Equal(PropertyValue.FromString(expected), AlphaProperty(result, "joined"));
    }

    [Fact]
    public void Concat_metamethod_chains_report_operands_without_a_metamethod_like_the_native_operator()
    {
        var runtime = Hook($$"""
            {{ConcatMetamethods}}
            local ok, err = pcall(function() return {} .. o .. {} end)
            ctx.ops.setProperty({ combatant = ctx.userId }, "error", err)
            """);

        var result = Zap(runtime);

        Assert.Equal(
            PropertyValue.FromString("[string \"fx\"]:4: attempt to concatenate a table value with a string value"),
            AlphaProperty(result, "error"));
    }

    [Fact]
    public void Native_concatenation_errors_keep_their_messages()
    {
        var runtime = Hook("""
            local ok, err = pcall(function() local missing return "a" .. missing end)
            ctx.ops.setProperty({ combatant = ctx.userId }, "error", err)
            """);

        var result = Zap(runtime);

        Assert.Equal(PropertyValue.FromString("[string \"fx\"]:1: attempt to concatenate a string value with a nil value"), AlphaProperty(result, "error"));
    }

    [Theory]
    [InlineData("local function wrap(v) return '[' .. v .. ']' end for i = 1, 4 do if i % 2 == 0 then s = s .. 'e' else s = s .. wrap(i) end end", "[1]e[3]e")]
    [InlineData("local n = 0 while n < 3 do n = n + 1 if n == 3 then break end s = s .. n end", "12")]
    [InlineData("for k, v in ipairs({ 'p', 'q' }) do s = s .. k .. v end", "1p2q")]
    [InlineData("repeat s = s .. '!' until #s > 2", "!!!")]
    [InlineData("for i = 1, 3 do if i == 2 then goto continue end s = s .. i ::continue:: end", "13")]
    [InlineData("local flag = false s = s .. (flag and 'y' or 'n') .. (not flag and 'Y' or 'N')", "nY")]
    [InlineData("local t = { s .. '<', [s .. 'k'] = 1 } s = t[1] .. (t[s .. 'k'] and '+' or '-') .. 0.25", "<+0.25")]
    [InlineData("local ok, err = pcall(function() return s .. (1 == 2) end) s = err", "[string \"fx\"]:1: attempt to concatenate a string value with a boolean value")]
    public void Concatenation_keeps_its_results_inside_control_flow_and_closures(string statements, string expected)
    {
        var runtime = Hook($$"""
            local s = "" {{statements}}
            ctx.ops.setProperty({ combatant = ctx.userId }, "joined", s)
            """);

        var result = Zap(runtime);

        Assert.Equal(PropertyValue.FromString(expected), AlphaProperty(result, "joined"));
    }

    [Fact]
    public void Nested_hooks_share_one_memory_budget()
    {
        var scripts = new[]
        {
            new PackScriptDefinition("outer", "outer.lua", """
                return { run = function(ctx) for i = 1, 30 do pcall(ctx.ops.dealDamage, ctx.targetId, 1, "outer") end end }
                """),
            // Each nested hook creates 2 001 characters, far below the budget of 50 000; thirty of them pass it.
            new PackScriptDefinition("shell", "shell.lua", """
                return { absorb = function(ctx) local s = string.rep("a", 1000) .. "b" end }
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
        var runtime = new LuaScriptRuntime(scripts, new LuaScriptRuntimeOptions { MemoryBudget = 50_000 });

        var error = Assert.Throws<LuaScriptException>(() =>
            new BattleEngine(rules, new SequenceRandomSource([0]), proposalInterceptor: null, runtime)
                .ExecuteRound(Duel(new Dictionary<string, string> { ["passive"] = "shell" }), TurnChoice.UseTechnique("alpha", "zap", "beta")));

        Assert.Equal(LuaScriptErrorKind.MemoryBudgetExceeded, error.Kind);
        Assert.Equal("shell", error.ScriptId);
        Assert.Equal("absorb", error.HookName);
    }

    [Fact]
    public void Memory_budget_resets_for_each_outermost_invocation_after_an_abort()
    {
        var runtime = Runtime("""
            return {
              grow = function(ctx) local s = "x" for i = 1, 24 do s = s .. s end end,
              run = function(ctx)
                local s = string.rep("a", 3000) .. string.rep("b", 2000)
                ctx.ops.setProperty({ combatant = ctx.userId }, "length", #s)
              end,
            }
            """, new LuaScriptRuntimeOptions { MemoryBudget = 10_000 });
        Assert.Throws<LuaScriptException>(() => Zap(runtime, "grow"));

        // Each run creates exactly 10 000 characters, the whole budget.
        var first = Zap(runtime);
        var second = Zap(runtime);

        Assert.Equal(PropertyValue.FromNumber(5000), AlphaProperty(first, "length"));
        Assert.Equal(PropertyValue.FromNumber(5000), AlphaProperty(second, "length"));
    }

    [Theory]
    [InlineData("for i = 1, 100 do string.rep('a', 60000) end")]
    [InlineData("local s = string.rep('a', 60000) for i = 1, 100 do s:upper() end")]
    [InlineData("local s = string.rep('a', 60000) for i = 1, 100 do s:sub(2) end")]
    [InlineData("local t = { string.rep('a', 30000), string.rep('b', 30000) } for i = 1, 100 do table.concat(t) end")]
    public void Host_string_functions_are_charged_against_the_memory_budget(string body)
    {
        // A generous instruction budget makes sure the memory budget is what stops the script.
        var runtime = Hook(body, new LuaScriptRuntimeOptions { InstructionBudget = 100_000_000 });

        var error = Assert.Throws<LuaScriptException>(() => Zap(runtime));

        Assert.Equal(LuaScriptErrorKind.MemoryBudgetExceeded, error.Kind);
    }

    private static string WideConcatenation(int extraArguments)
    {
        var locals = string.Join(" ", Enumerable.Range(0, 190).Select(index => $"local v{index} = 'a'"));
        var arguments = string.Join(", ", Enumerable.Range(0, extraArguments));
        return $$"""
            {{locals}}
            local joined = select(-1, 1, {{arguments}}, v0 .. v1)
            return { run = function(ctx) ctx.ops.setProperty({ combatant = ctx.userId }, "joined", joined) end }
            """;
    }

    [Fact]
    public void Concatenation_without_a_free_register_for_its_meter_fails_to_compile()
    {
        // 190 locals, the callee and 63 arguments put the operands in registers 254 and 255 (255 is the last register an
        // instruction can address), so the meter has nowhere to go.
        var error = Assert.Throws<LuaScriptException>(() => Runtime(WideConcatenation(61)));
        var oneRegisterLower = Zap(Runtime(WideConcatenation(60)));

        Assert.Equal(LuaScriptErrorKind.Compile, error.Kind);
        Assert.Equal("fx", error.ScriptId);
        Assert.Equal(PropertyValue.FromString("aa"), AlphaProperty(oneRegisterLower, "joined"));
    }

    [Fact]
    public void Default_memory_budget_is_about_four_million_characters()
    {
        Assert.Equal(4_194_304, new LuaScriptRuntimeOptions().MemoryBudget);
    }

    [Fact]
    public void Memory_budget_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Runtime("return {}", new LuaScriptRuntimeOptions { MemoryBudget = 0 }));
    }

    // Event-log hash recorded before memory metering existed (origin/master at 4cd5bfa). Concatenation results, including
    // metamethod and number operands, must not change.
    private const string ConcatenatingScriptEventLogHash = "4b17967bba6672a5eb83a714008364a28294cbf46a81533b3f8c41aad501b458";

    [Fact]
    public void Concatenating_scripts_keep_their_pre_metering_event_logs()
    {
        var runtime = Hook("""
            local o = setmetatable({}, { __concat = function(a, b) return "<" .. tostring(type(a)) .. ">" end })
            local roll = math.random(1, 10)
            local detail = "fx." .. roll .. o .. 0.5
            for i = 1, 3 do detail = detail .. "." .. i end
            ctx.ops.emitEvent("traitActivated", ctx.userId, ctx.targetId, "fx", detail, roll)
            ctx.ops.dealDamage(ctx.targetId, #detail, "fx")
            """);
        var rules = ZapRules();
        TurnChoice[] choices = [TurnChoice.UseTechnique("alpha", "zap", "beta"), TurnChoice.UseTechnique("beta", "jab", "alpha")];

        var result = new BattleEngine(rules, new SeededRandomSource(42), proposalInterceptor: null, runtime).ExecuteRound(Duel(), choices);
        var manifest = BattleReplayManifest.Capture("rules-v1", "content-v1", 42, choices, result, "engine-v1", runtime);

        Assert.Contains(result.Messages, x => x.Kind == BattleEventKind.TraitActivated && x.SourceId == "fx");
        Assert.Equal(ConcatenatingScriptEventLogHash, manifest.EventLogHash);
    }
}
