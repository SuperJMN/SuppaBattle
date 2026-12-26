using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class PackScriptManifestTests
{
    private const string ScriptedPackJson = """
    {
      "id": "scripted-pack",
      "scripts": [ { "id": "decoy", "path": "scripts/decoy.lua" } ],
      "ruleset": {
        "id": "scripted-rules",
        "traitSlots": [ { "id": "passive" } ],
        "traits": [
          {
            "id": "decoy-shell",
            "slotId": "passive",
            "effects": [ { "phase": "beforeDirectDamage", "kind": "invokeScript", "scriptId": "decoy", "hook": "absorb" } ]
          }
        ]
      }
    }
    """;

    private static string WritePack(string json, IReadOnlyDictionary<string, string>? files = null)
    {
        var directory = Directory.CreateTempSubdirectory("suppabattle-scripts-").FullName;
        File.WriteAllText(Path.Combine(directory, "pack.json"), json);
        foreach (var (relative, content) in files ?? new Dictionary<string, string>())
        {
            var full = Path.Combine(directory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        return directory;
    }

    private static IReadOnlyList<string> Codes(ContentPackValidationResult result, ContentPackValidationSeverity severity) =>
        result.Issues.Where(x => x.Severity == severity).Select(x => $"{x.Code}@{x.Path}").ToArray();

    [Fact]
    public void Pack_without_scripts_keeps_the_raw_json_content_hash()
    {
        var pack = ContentPackLoader.LoadJson("""{ "id": "plain" }""");

        Assert.Empty(pack.Scripts);
        Assert.Equal("6e1e487c089c9c17a450bdf7bde680e5e372583b939cb30e8b23060207c73f33", pack.ContentHash);
    }

    [Fact]
    public void Empty_scripts_array_keeps_the_raw_json_content_hash()
    {
        var pack = ContentPackLoader.LoadJson("""{ "id": "plain", "scripts": [] }""");

        Assert.Empty(pack.Scripts);
        Assert.Equal("ef6306d3872f7d642b22995861a9927920f6851f73c448fea4e1f519c8b02709", pack.ContentHash);
    }

    [Fact]
    public void Load_directory_reads_declared_scripts_relative_to_the_pack()
    {
        var directory = WritePack(ScriptedPackJson, new Dictionary<string, string> { ["scripts/decoy.lua"] = "return 1" });

        var pack = ContentPackLoader.LoadDirectory(directory);

        Assert.Equal([new PackScriptDefinition("decoy", "scripts/decoy.lua", "return 1")], pack.Scripts);
        Assert.Equal("return 1", pack.FindScript("DECOY")!.Source);
        Assert.Null(pack.FindScript("absent"));
        Assert.True(ContentPackValidator.ValidateStrict(pack).IsValid);
    }

    [Fact]
    public void Scripted_pack_hash_covers_the_manifest_and_script_contents()
    {
        var pack = ContentPackLoader.LoadJson(ScriptedPackJson, path => path == "scripts/decoy.lua" ? "return 1" : null);

        Assert.Equal("1c0ce4fd9d028f86b6ab8812f6ba1cddeb44632f323921287a18c627d6e68ba1", pack.ContentHash);
    }

    [Fact]
    public void Modifying_a_script_file_changes_the_content_hash()
    {
        var original = ContentPackLoader.LoadDirectory(
            WritePack(ScriptedPackJson, new Dictionary<string, string> { ["scripts/decoy.lua"] = "return 1" }));
        var same = ContentPackLoader.LoadDirectory(
            WritePack(ScriptedPackJson, new Dictionary<string, string> { ["scripts/decoy.lua"] = "return 1" }));
        var edited = ContentPackLoader.LoadDirectory(
            WritePack(ScriptedPackJson, new Dictionary<string, string> { ["scripts/decoy.lua"] = "return 2" }));

        Assert.Equal(original.ContentHash, same.ContentHash);
        Assert.NotEqual(original.ContentHash, edited.ContentHash);
    }

    [Fact]
    public void Modifying_a_script_triggers_replay_content_hash_drift_through_composition()
    {
        var baseJson = """{ "id": "base-pack", "ruleset": { "id": "base-rules" } }""";
        var original = ContentPackComposer.Compose(
            "session",
            ContentPackLoader.LoadJson(baseJson),
            ContentPackLoader.LoadJson(ScriptedPackJson, _ => "return 1"));
        var edited = ContentPackComposer.Compose(
            "session",
            ContentPackLoader.LoadJson(baseJson),
            ContentPackLoader.LoadJson(ScriptedPackJson, _ => "return 2"));
        var rules = TestRules.BasicBuilder().Build();
        var state = BattleState.Create(
            [
                TestCombatant.Create("alpha", "left", ["neutral"], ["jab"]),
                TestCombatant.Create("beta", "right", ["neutral"], ["jab"]),
            ],
            ["left", "right"]);
        var choices = new[] { TurnChoice.UseTechnique("alpha", "jab", "beta"), TurnChoice.UseTechnique("beta", "jab", "alpha") };
        var recorded = new BattleEngine(rules, new SeededRandomSource(3)).ExecuteRound(state, choices);
        var manifest = BattleReplayManifest.Capture("rules-v1", original.ContentHash, 3, choices, recorded, "engine-v1");

        var replay = BattleReplayRunner.Run(rules, state, manifest, "rules-v1", edited.ContentHash, "engine-v1");

        Assert.Equal("return 2", edited.FindScript("decoy")!.Source);
        Assert.Equal(
            [(BattleReplayMismatchKind.ContentHash, original.ContentHash, edited.ContentHash)],
            replay.Mismatches.Select(x => (x.Kind, x.Expected, x.Actual)));
    }

    [Fact]
    public void Missing_script_file_loads_unresolved_and_is_reported_by_the_validator()
    {
        var pack = ContentPackLoader.LoadDirectory(WritePack(ScriptedPackJson));

        Assert.Null(pack.FindScript("decoy")!.Source);
        Assert.Equal(
            ["unresolved-script-source@scripts.decoy"],
            Codes(ContentPackValidator.ValidateStrict(pack), ContentPackValidationSeverity.Error));
        Assert.Equal(
            ["unresolved-script-source@scripts.decoy"],
            Codes(ContentPackValidator.ValidateAuthoring(pack), ContentPackValidationSeverity.Error));
    }

    [Fact]
    public void Load_json_without_a_resolver_leaves_script_sources_unresolved()
    {
        var pack = ContentPackLoader.LoadJson(ScriptedPackJson);

        Assert.Null(pack.FindScript("decoy")!.Source);
    }

    [Fact]
    public void Resolver_receives_normalized_relative_paths()
    {
        var requested = new List<string>();
        var json = """{ "id": "p", "scripts": [ { "id": "a", "path": "./scripts\\nested/./a.lua" } ] }""";

        var pack = ContentPackLoader.LoadJson(json, path =>
        {
            requested.Add(path);
            return "x";
        });

        Assert.Equal(["scripts/nested/a.lua"], requested);
        Assert.Equal("scripts/nested/a.lua", pack.Scripts[0].Path);
    }

    [Theory]
    [InlineData("../outside.lua")]
    [InlineData("scripts/../../outside.lua")]
    [InlineData("/etc/outside.lua")]
    [InlineData("\\\\server\\share\\outside.lua")]
    [InlineData("C:/outside.lua")]
    [InlineData(" ")]
    [InlineData("scripts/")]
    [InlineData(" scripts/a.lua")]
    [InlineData("scripts/a.lua ")]
    public void Script_paths_must_stay_inside_the_pack(string path)
    {
        var json = $$"""{ "id": "p", "scripts": [ { "id": "a", "path": {{System.Text.Json.JsonSerializer.Serialize(path)}} } ] }""";

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json, _ => "x"));
    }

    [Theory]
    [InlineData("""{ "id": "p", "scripts": [ { "id": "a", "path": "a.lua" }, { "id": "A", "path": "b.lua" } ] }""")]
    [InlineData("""{ "id": "p", "scripts": [ { "id": " ", "path": "a.lua" } ] }""")]
    [InlineData("""{ "id": "p", "scripts": [ { "path": "a.lua" } ] }""")]
    [InlineData("""{ "id": "p", "scripts": [ { "id": "a" } ] }""")]
    [InlineData("""{ "id": "p", "scripts": [ { "id": "a", "path": "a.lua", "language": "lua" } ] }""")]
    [InlineData("""{ "id": "p", "scripts": {} }""")]
    public void Malformed_script_manifests_are_rejected(string json)
    {
        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json, _ => "x"));
    }

    [Theory]
    [InlineData("""{ "phase": "afterAction", "kind": "invokeScript", "hook": "h" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "invokeScript", "scriptId": "s" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "invokeScript", "scriptId": " ", "hook": "h" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "invokeScript", "scriptId": "s", "hook": "h", "target": "user" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "invokeScript", "scriptId": "s", "hook": "h", "amount": { "kind": "constant", "value": 1 } }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "invokeScript", "scriptId": "s", "hook": "h", "tokenId": "t" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "invokeScript", "scriptId": "s", "hook": "h", "stage": "late" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "selfFaint", "scriptId": "s" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "selfFaint", "hook": "h" }""")]
    [InlineData("""{ "phase": "afterAction", "kind": "selfFaint", "stage": "standard" }""")]
    public void Malformed_invoke_script_atoms_are_rejected(string effect)
    {
        var json = $$"""
        {
          "id": "p",
          "ruleset": { "id": "r", "techniques": [ { "id": "zap", "categoryId": "utility", "power": 0, "accuracy": 100, "effects": [ {{effect}} ] } ] }
        }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));
    }

    [Fact]
    public void Invoke_script_atom_loads_script_hook_and_stage()
    {
        var json = """
        {
          "id": "p",
          "ruleset": { "id": "r", "techniques": [ { "id": "zap", "categoryId": "utility", "power": 0, "accuracy": 100, "effects": [
            { "phase": "afterAction", "kind": "invokeScript", "scriptId": "s", "hook": "h", "stage": "scopeModifier" }
          ] } ] }
        }
        """;

        var atom = ContentPackLoader.LoadJson(json).Ruleset.GetTechnique("zap").Effects.Single();

        Assert.Equal(
            (AtomKind.InvokeScript, "s", "h", EffectExecutionStage.ScopeModifier),
            (atom.Kind, atom.ScriptId, atom.ScriptHook, atom.ExecutionStage));
    }

    [Fact]
    public void Invoke_script_atom_referencing_an_undeclared_script_is_reported()
    {
        var json = ScriptedPackJson.Replace("\"scriptId\": \"decoy\"", "\"scriptId\": \"ghost\"", StringComparison.Ordinal);
        var pack = ContentPackLoader.LoadJson(json, _ => "return 1");

        Assert.Equal(
            ["missing-script@ruleset.traits.decoy-shell.effects[0].scriptId"],
            Codes(ContentPackValidator.ValidateStrict(pack), ContentPackValidationSeverity.Error));
        Assert.Equal(
            ["missing-script@ruleset.traits.decoy-shell.effects[0].scriptId"],
            Codes(ContentPackValidator.ValidateAuthoring(pack), ContentPackValidationSeverity.Warning));
    }

    [Fact]
    public void Script_references_resolve_case_insensitively_across_the_validation_set()
    {
        var library = ContentPackLoader.LoadJson(
            """{ "id": "library", "scripts": [ { "id": "Decoy", "path": "decoy.lua" } ] }""",
            _ => "return 1");
        var consumer = ContentPackLoader.LoadJson(
            ScriptedPackJson.Replace("\"scripts\": [ { \"id\": \"decoy\", \"path\": \"scripts/decoy.lua\" } ],", string.Empty, StringComparison.Ordinal));

        Assert.Empty(consumer.Scripts);
        Assert.True(ContentPackValidator.ValidateStrict(library, consumer).IsValid);
        Assert.False(ContentPackValidator.ValidateStrict(consumer).IsValid);
    }

    [Fact]
    public void Ruleset_script_hooks_load_from_json_and_are_validated()
    {
        var json = """
        {
          "id": "p",
          "scripts": [ { "id": "audit", "path": "audit.lua" } ],
          "ruleset": {
            "id": "r",
            "scriptHooks": [
              { "id": "z-late", "phase": "endRound", "kind": "invokeScript", "scriptId": "audit", "hook": "late" },
              { "id": "a-early", "phase": "afterAction", "kind": "invokeScript", "scriptId": "ghost", "hook": "early" }
            ]
          }
        }
        """;

        var pack = ContentPackLoader.LoadJson(json, _ => "return 1");

        Assert.Equal(
            [("a-early", "ghost", "early"), ("z-late", "audit", "late")],
            pack.Ruleset.ScriptHooks.Select(x => (x.Id, x.Atom.ScriptId, x.Atom.ScriptHook)));
        Assert.Equal(
            ["missing-script@ruleset.scriptHooks.a-early.scriptId"],
            Codes(ContentPackValidator.ValidateStrict(pack), ContentPackValidationSeverity.Error));
    }

    [Theory]
    [InlineData("""{ "id": "h", "phase": "endRound", "kind": "selfFaint" }""")]
    [InlineData("""{ "phase": "endRound", "kind": "invokeScript", "scriptId": "s", "hook": "h" }""")]
    [InlineData("""{ "id": " ", "phase": "endRound", "kind": "invokeScript", "scriptId": "s", "hook": "h" }""")]
    [InlineData("""{ "id": "h", "mode": "patch", "phase": "endRound", "kind": "invokeScript", "scriptId": "s", "hook": "h" }""")]
    [InlineData("""{ "id": "h", "phase": "endRound", "kind": "invokeScript", "scriptId": "s", "hook": "h", "triggerWhileBenched": true }""")]
    public void Malformed_ruleset_script_hooks_are_rejected(string hook)
    {
        var json = $$"""{ "id": "p", "ruleset": { "id": "r", "scriptHooks": [ {{hook}} ] } }""";

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));
    }

    [Fact]
    public void Duplicate_ruleset_script_hook_ids_are_rejected()
    {
        var json = """
        { "id": "p", "ruleset": { "id": "r", "scriptHooks": [
          { "id": "h", "phase": "endRound", "kind": "invokeScript", "scriptId": "s", "hook": "a" },
          { "id": "H", "phase": "endRound", "kind": "invokeScript", "scriptId": "s", "hook": "b" }
        ] } }
        """;

        Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));
    }

    [Fact]
    public void Composition_unions_scripts_and_hooks_with_later_packs_replacing_the_same_id()
    {
        var core = ContentPackLoader.LoadJson(
            """
            {
              "id": "core",
              "scripts": [ { "id": "shared", "path": "shared.lua" }, { "id": "core-only", "path": "core.lua" } ],
              "ruleset": { "id": "core", "scriptHooks": [ { "id": "audit", "phase": "endRound", "kind": "invokeScript", "scriptId": "shared", "hook": "old" } ] }
            }
            """,
            path => $"-- {path} v1");
        var overlay = ContentPackLoader.LoadJson(
            """
            {
              "id": "overlay",
              "dependencies": [ { "id": "core" } ],
              "scripts": [ { "id": "SHARED", "path": "shared.lua" } ],
              "ruleset": { "id": "overlay", "scriptHooks": [ { "id": "AUDIT", "phase": "endRound", "kind": "invokeScript", "scriptId": "shared", "hook": "new" } ] }
            }
            """,
            path => $"-- {path} v2");

        var composed = ContentPackComposer.ComposeStrict("session", overlay, core);

        Assert.Equal(
            [("core-only", "-- core.lua v1"), ("SHARED", "-- shared.lua v2")],
            composed.Scripts.Select(x => (x.Id, x.Source)));
        Assert.Equal(["new"], composed.Ruleset.ScriptHooks.Select(x => x.Atom.ScriptHook));
    }

    [Fact]
    public void Flat_and_staged_compositions_carry_identical_scripts_and_hooks()
    {
        ContentPackDefinition Pack(string id) => ContentPackLoader.LoadJson(
            $$"""
            {
              "id": "{{id}}",
              "scripts": [ { "id": "{{id}}-script", "path": "{{id}}.lua" } ],
              "ruleset": { "id": "{{id}}", "scriptHooks": [ { "id": "{{id}}-hook", "phase": "endRound", "kind": "invokeScript", "scriptId": "{{id}}-script", "hook": "run" } ] }
            }
            """,
            path => $"-- {path}");
        var a = Pack("a");
        var b = Pack("b");
        var c = Pack("c");

        var flat = ContentPackComposer.Compose("session", c, a, b);
        var staged = ContentPackComposer.Compose("session", ContentPackComposer.Compose("zz-stage", a, c), b);

        Assert.Equal(["a-script", "b-script", "c-script"], flat.Scripts.Select(x => x.Id));
        Assert.Equal(flat.Scripts, staged.Scripts);
        Assert.Equal(
            flat.Ruleset.ScriptHooks.Select(x => (x.Id, x.Atom.ScriptId)),
            staged.Ruleset.ScriptHooks.Select(x => (x.Id, x.Atom.ScriptId)));
    }

    [Fact]
    public void Patch_add_effects_can_bind_script_hooks_validated_against_the_composed_scripts()
    {
        var core = ContentPackLoader.LoadJson(
            """
            {
              "id": "core",
              "ruleset": { "id": "core", "techniques": [ { "id": "zap", "categoryId": "utility", "power": 0, "accuracy": 100 } ] }
            }
            """);
        var overlay = ContentPackLoader.LoadJson(
            """
            {
              "id": "overlay",
              "dependencies": [ { "id": "core" } ],
              "scripts": [ { "id": "drain", "path": "drain.lua" } ],
              "ruleset": { "id": "overlay", "techniques": [ { "id": "zap", "mode": "patch", "addEffects": [
                { "phase": "afterAction", "kind": "invokeScript", "scriptId": "drain", "hook": "siphon" }
              ] } ] }
            }
            """,
            _ => "return 1");

        var composed = ContentPackComposer.ComposeStrict("session", core, overlay);

        var atom = composed.Ruleset.GetTechnique("zap").Effects.Single();
        Assert.Equal(("drain", "siphon"), (atom.ScriptId, atom.ScriptHook));
    }

    [Fact]
    public void Programmatic_packs_report_invalid_scripts_and_script_hooks()
    {
        var ruleset = new RulesetDefinition(
            "r",
            techniques:
            [
                new TechniqueDefinition("zap")
                {
                    CategoryId = "utility",
                    Accuracy = 100,
                    Effects =
                    [
                        new EffectAtom { Phase = EffectPhase.AfterAction, Kind = AtomKind.InvokeScript, ScriptId = "s" },
                        new EffectAtom { Phase = EffectPhase.AfterAction, Kind = AtomKind.SelfFaint, ScriptHook = "h" },
                        new EffectAtom { Phase = EffectPhase.AfterAction, Kind = AtomKind.SelfFaint, ScriptStage = EffectExecutionStage.ScopeModifier },
                    ],
                },
            ]);
        var pack = new ContentPackDefinition("p", ruleset, new PresentationDefinition([], [], []), "hash")
        {
            Scripts =
            [
                new PackScriptDefinition("s", "s.lua", "return 1"),
                new PackScriptDefinition("S", "other.lua", "return 2"),
                new PackScriptDefinition(" ", "blank.lua", "return 3"),
                new PackScriptDefinition("no-path", " ", "return 4"),
            ],
        };

        Assert.Equal(
            [
                "invalid-script@scripts.S",
                "invalid-script@scripts[2].id",
                "invalid-script@scripts.no-path.path",
                "invalid-script-hook@ruleset.techniques.zap.effects[0].hook",
                "invalid-script-hook@ruleset.techniques.zap.effects[1].kind",
                "invalid-script-hook@ruleset.techniques.zap.effects[2].kind",
            ],
            Codes(ContentPackValidator.ValidateStrict(pack), ContentPackValidationSeverity.Error)
                .Where(x => x.StartsWith("invalid-script", StringComparison.Ordinal))
                .ToArray());
    }

    [Fact]
    public void Programmatic_scripts_reject_null_entries()
    {
        var pack = ContentPackLoader.LoadJson("""{ "id": "p" }""");

        Assert.Throws<ArgumentException>(() => pack with { Scripts = [null!] });
    }

    [Fact]
    public void Scripts_participate_in_pack_equality()
    {
        var first = ContentPackLoader.LoadJson(ScriptedPackJson, _ => "return 1");
        var same = ContentPackLoader.LoadJson(ScriptedPackJson, _ => "return 1");

        Assert.Equal(first.Scripts, same.Scripts);
        Assert.NotEqual(first, first with { Scripts = [new PackScriptDefinition("decoy", "scripts/decoy.lua", "return 2")] });
    }
}
