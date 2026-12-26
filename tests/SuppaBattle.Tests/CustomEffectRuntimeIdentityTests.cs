using System.Reflection;
using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Scripting;

namespace SuppaBattle.Tests;

public sealed class CustomEffectRuntimeIdentityTests
{
    private const string Script = """
        return {
          run = function(ctx)
            local roll = math.random(1, 10)
            ctx.ops.dealDamage(ctx.targetId, roll * 3, "fx")
            ctx.ops.emitEvent("traitActivated", ctx.userId, ctx.targetId, "fx", "fx.roll", roll)
          end,
        }
        """;

    private sealed class UnidentifiedRuntime(ICustomEffectRuntime inner) : ICustomEffectRuntime
    {
        public void Invoke(CustomEffectInvocation invocation, IProposalContext context) => inner.Invoke(invocation, context);
    }

    private static readonly TurnChoice[] ZapAndJab =
    [
        TurnChoice.UseTechnique("alpha", "zap", "beta"),
        TurnChoice.UseTechnique("beta", "jab", "alpha"),
    ];

    private static RulesetDefinition ScriptedRules() => TestRules.BasicBuilder()
        .AddTechnique(new TechniqueDefinition("zap")
        {
            DisplayName = "Zap",
            CategoryId = "utility",
            Power = 0,
            Accuracy = 100,
            Effects = [EffectAtom.InvokeScript(EffectPhase.AfterAction, "fx", "run")],
        })
        .Build();

    private static BattleState ScriptedDuel() => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["zap"], speed: 30),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], speed: 10),
        ],
        ["left", "right"]);

    private static BattleState UnscriptedDuel() => BattleState.Create(
        [
            TestCombatant.Create("alpha", "left", ["neutral"], ["jab"], health: 100, force: 30, guard: 20, speed: 20),
            TestCombatant.Create("beta", "right", ["neutral"], ["jab"], health: 100, force: 20, guard: 20, speed: 10),
        ],
        ["left", "right"]);

    private static string InformationalVersion(Type type) =>
        type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    private static LuaScriptRuntime Lua(LuaScriptRuntimeOptions? options = null) =>
        new([new PackScriptDefinition("fx", "scripts/fx.lua", Script)], options);

    private static BattleReplayManifest RecordScripted(ICustomEffectRuntime runtime)
    {
        var result = new BattleEngine(ScriptedRules(), new SeededRandomSource(42), proposalInterceptor: null, runtime)
            .ExecuteRound(ScriptedDuel(), ZapAndJab);
        Assert.Contains(result.Messages, x => x.DetailId == "fx.roll");
        return BattleReplayManifest.Capture("rules-v1", "content-v1", 42, ZapAndJab, result, "engine-v1", runtime);
    }

    private static BattleReplayRunResult ReplayScripted(BattleReplayManifest manifest, ICustomEffectRuntime runtime) =>
        BattleReplayRunner.Run(ScriptedRules(), ScriptedDuel(), manifest, "rules-v1", "content-v1", "engine-v1", runtime);

    [Fact]
    public void Lua_runtime_identity_names_the_adapter_the_interpreter_and_the_canonical_options()
    {
        var identity = Lua().Identity;

        Assert.Equal(
            $"suppabattle-lua/{InformationalVersion(typeof(LuaScriptRuntime))};luacsharp/{InformationalVersion(typeof(global::Lua.LuaState))};instructionBudget=100000;maxCallDepth=128;maxStringLength=65536;memoryBudget=4194304",
            identity);
    }

    [Fact]
    public void Lua_runtimes_with_equal_options_share_one_identity()
    {
        var first = Lua(new LuaScriptRuntimeOptions { InstructionBudget = 5_000, MaxCallDepth = 16, MaxStringLength = 1_024, MemoryBudget = 2_048 });
        var second = Lua(new LuaScriptRuntimeOptions { InstructionBudget = 5_000, MaxCallDepth = 16, MaxStringLength = 1_024, MemoryBudget = 2_048 });

        Assert.Equal(first.Identity, second.Identity);
        Assert.EndsWith(";instructionBudget=5000;maxCallDepth=16;maxStringLength=1024;memoryBudget=2048", first.Identity);
    }

    [Fact]
    public void No_op_runtime_has_a_fixed_identity()
    {
        Assert.Equal("no-op", NoOpCustomEffectRuntime.Instance.Identity);
    }

    [Fact]
    public void Capture_records_the_identity_of_the_runtime_that_played_the_battle()
    {
        var runtime = Lua();

        var manifest = RecordScripted(runtime);

        Assert.Equal(runtime.Identity, manifest.CustomEffectRuntimeIdentity);
    }

    [Fact]
    public void Capture_without_a_runtime_records_no_identity()
    {
        TurnChoice[] choices =
        [
            TurnChoice.UseTechnique("alpha", "jab", "beta"),
            TurnChoice.UseTechnique("beta", "jab", "alpha"),
        ];
        var result = new BattleEngine(TestRules.BasicBuilder().Build(), new SeededRandomSource(1234)).ExecuteRound(UnscriptedDuel(), choices);

        var manifest = BattleReplayManifest.Capture("rules-v1", "content-v1", 1234, choices, result, "engine-v1");

        Assert.Null(manifest.CustomEffectRuntimeIdentity);
    }

    [Fact]
    public void Replaying_with_an_equivalent_runtime_reports_no_drift()
    {
        var manifest = RecordScripted(Lua());

        var replay = ReplayScripted(manifest, Lua());

        Assert.Empty(replay.Mismatches);
        Assert.Equal(manifest.CustomEffectRuntimeIdentity, replay.CustomEffectRuntimeIdentity);
    }

    [Theory]
    [InlineData(99_999, 128, 65_536, 4_194_304)]
    [InlineData(100_000, 127, 65_536, 4_194_304)]
    [InlineData(100_000, 128, 65_535, 4_194_304)]
    [InlineData(100_000, 128, 65_536, 4_194_303)]
    public void Replaying_with_different_runtime_options_reports_runtime_drift(int instructionBudget, int maxCallDepth, int maxStringLength, int memoryBudget)
    {
        var recordedWith = Lua();
        var replayedWith = Lua(new LuaScriptRuntimeOptions
        {
            InstructionBudget = instructionBudget,
            MaxCallDepth = maxCallDepth,
            MaxStringLength = maxStringLength,
            MemoryBudget = memoryBudget,
        });

        var replay = ReplayScripted(RecordScripted(recordedWith), replayedWith);

        var mismatch = Assert.Single(replay.Mismatches);
        Assert.Equal(BattleReplayMismatchKind.CustomEffectRuntime, mismatch.Kind);
        Assert.Equal(recordedWith.Identity, mismatch.Expected);
        Assert.Equal(replayedWith.Identity, mismatch.Actual);
    }

    [Fact]
    public void Replaying_a_scripted_manifest_with_the_no_op_runtime_reports_runtime_and_event_log_drift()
    {
        var recordedWith = Lua();

        var replay = ReplayScripted(RecordScripted(recordedWith), NoOpCustomEffectRuntime.Instance);

        Assert.Equal(
            [BattleReplayMismatchKind.CustomEffectRuntime, BattleReplayMismatchKind.EventLogHash],
            replay.Mismatches.Select(x => x.Kind));
        var mismatch = replay.Mismatches[0];
        Assert.Equal(recordedWith.Identity, mismatch.Expected);
        Assert.Equal("no-op", mismatch.Actual);
    }

    [Fact]
    public void Replaying_a_manifest_without_a_runtime_identity_with_an_identified_runtime_reports_runtime_drift()
    {
        var runtime = Lua();
        var manifest = RecordScripted(runtime) with { CustomEffectRuntimeIdentity = null };

        var replay = ReplayScripted(manifest, runtime);

        var mismatch = Assert.Single(replay.Mismatches);
        Assert.Equal(BattleReplayMismatchKind.CustomEffectRuntime, mismatch.Kind);
        Assert.Null(mismatch.Expected);
        Assert.Equal(runtime.Identity, mismatch.Actual);
    }

    [Fact]
    public void Runtime_without_an_identity_records_none_and_replays_without_drift()
    {
        var manifest = RecordScripted(new UnidentifiedRuntime(Lua()));

        var replay = ReplayScripted(manifest, new UnidentifiedRuntime(Lua()));

        Assert.Null(manifest.CustomEffectRuntimeIdentity);
        Assert.Empty(replay.Mismatches);
    }

    [Fact]
    public void Unscripted_replay_without_a_runtime_has_no_identity_and_no_drift()
    {
        var rules = TestRules.BasicBuilder().Build();
        TurnChoice[] choices = [TurnChoice.UseTechnique("alpha", "jab", "beta"), TurnChoice.UseTechnique("beta", "jab", "alpha")];
        var result = new BattleEngine(rules, new SeededRandomSource(1234)).ExecuteRound(UnscriptedDuel(), choices);
        var manifest = BattleReplayManifest.Capture("rules-v1", "content-sha", 1234, choices, result, "engine-v1");

        var replay = BattleReplayRunner.Run(rules, UnscriptedDuel(), manifest, "rules-v1", "content-sha", "engine-v1");

        Assert.Equal(
            new BattleReplayManifest("engine-v1", "rules-v1", "content-sha", 1234, choices, "f32aa90b24ac3bd6ecd2de9472cc3a33fadc2289d2de0f3b745fcec16e8059ea"),
            manifest with { Choices = choices });
        Assert.Null(replay.CustomEffectRuntimeIdentity);
        Assert.Empty(replay.Mismatches);
    }

    [Fact]
    public void Runtime_drift_is_reported_after_content_drift_and_before_event_log_drift()
    {
        var manifest = RecordScripted(Lua()) with { EventLogHash = "stale-hash" };

        var replay = BattleReplayRunner.Run(
            ScriptedRules(), ScriptedDuel(), manifest, "rules-v2", "content-v2", "engine-v2", NoOpCustomEffectRuntime.Instance);

        Assert.Equal(
            [
                BattleReplayMismatchKind.EngineVersion,
                BattleReplayMismatchKind.RulesetVersion,
                BattleReplayMismatchKind.ContentHash,
                BattleReplayMismatchKind.CustomEffectRuntime,
                BattleReplayMismatchKind.EventLogHash,
            ],
            replay.Mismatches.Select(x => x.Kind));
    }

    [Fact]
    public void Appending_the_runtime_mismatch_kind_keeps_existing_ordinals()
    {
        Assert.Equal(
            [0, 1, 2, 3, 4],
            new[]
            {
                BattleReplayMismatchKind.EngineVersion,
                BattleReplayMismatchKind.RulesetVersion,
                BattleReplayMismatchKind.ContentHash,
                BattleReplayMismatchKind.EventLogHash,
                BattleReplayMismatchKind.CustomEffectRuntime,
            }.Select(x => (int)x));
    }
}
