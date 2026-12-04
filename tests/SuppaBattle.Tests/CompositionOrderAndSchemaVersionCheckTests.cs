using SuppaBattle.Content;
using SuppaBattle.Presentation;

namespace SuppaBattle.Tests;

public sealed class CompositionOrderAndSchemaVersionCheckTests
{
    private sealed record HostSource(string Label, ContentPackDefinition Pack);

    [Fact]
    public void OrderForComposition_returns_host_sources_in_the_order_whose_last_pack_wins_composition()
    {
        var zeta = new HostSource("zeta-dir", PackDefiningSharedTechnique("zeta", power: 20));
        var alpha = new HostSource("alpha-dir", PackDefiningSharedTechnique("Alpha", power: 30, dependsOn: "zeta"));
        var beta = new HostSource("beta-dir", PackDefiningSharedTechnique("beta", power: 10));
        HostSource[] sources = [zeta, alpha, beta];

        var ordered = ContentPackComposer.OrderForComposition(sources, static x => x.Pack);
        var composed = ContentPackComposer.Compose("composed", sources.Select(x => x.Pack).ToArray());

        Assert.Equal(["beta-dir", "zeta-dir", "alpha-dir"], ordered.Select(x => x.Label));
        Assert.Equal(30, composed.Ruleset.GetTechnique("shared").Power);
    }

    [Fact]
    public void OrderForComposition_breaks_ties_between_independent_packs_by_canonical_id()
    {
        HostSource[] sources =
        [
            new("capitalized", PackDefiningSharedTechnique("Beta", power: 10)),
            new("lowercase", PackDefiningSharedTechnique("alpha", power: 20)),
            new("ordinal-tie", PackDefiningSharedTechnique("beta", power: 30)),
        ];

        var ordered = ContentPackComposer.OrderForComposition(sources, static x => x.Pack);

        // Plain ordinal order would be Beta, alpha, beta.
        Assert.Equal(["lowercase", "capitalized", "ordinal-tie"], ordered.Select(x => x.Label));
    }

    [Fact]
    public void OrderForComposition_keeps_input_order_between_sources_with_duplicate_ids()
    {
        var first = new HostSource("first", PackDefiningSharedTechnique("dup", power: 10));
        var second = new HostSource("second", PackDefiningSharedTechnique("dup", power: 20));

        var forward = ContentPackComposer.OrderForComposition([first, second], static x => x.Pack);
        var reversed = ContentPackComposer.OrderForComposition([second, first], static x => x.Pack);

        Assert.Equal(["first", "second"], forward.Select(x => x.Label));
        Assert.Equal(["second", "first"], reversed.Select(x => x.Label));
    }

    [Fact]
    public void OrderForComposition_of_no_sources_is_empty()
    {
        var ordered = ContentPackComposer.OrderForComposition(Array.Empty<HostSource>(), static x => x.Pack);

        Assert.Empty(ordered);
    }

    [Fact]
    public void OrderForComposition_throws_on_a_dependency_cycle_like_compose()
    {
        HostSource[] sources =
        [
            new("a", PackDefiningSharedTechnique("cycle-a", power: 10, dependsOn: "cycle-b")),
            new("b", PackDefiningSharedTechnique("cycle-b", power: 20, dependsOn: "cycle-a")),
        ];

        var ex = Assert.Throws<ContentValidationException>(
            () => ContentPackComposer.OrderForComposition(sources, static x => x.Pack));
        Assert.Contains("dependency cycle", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TryOrderForComposition_reports_a_self_dependency_as_unorderable()
    {
        HostSource[] sources =
        [
            new("ok", PackDefiningSharedTechnique("standalone", power: 10)),
            new("self", PackDefiningSharedTechnique("self-ref", power: 20, dependsOn: "SELF-REF")),
        ];

        var orderable = ContentPackComposer.TryOrderForComposition(sources, static x => x.Pack, out var ordered);

        Assert.False(orderable);
        Assert.Empty(ordered);
    }

    [Fact]
    public void TryOrderForComposition_orders_an_acyclic_set_like_OrderForComposition()
    {
        HostSource[] sources =
        [
            new("dependent", PackDefiningSharedTechnique("addon", power: 20, dependsOn: "zz-base")),
            new("base", PackDefiningSharedTechnique("zz-base", power: 10)),
        ];

        var orderable = ContentPackComposer.TryOrderForComposition(sources, static x => x.Pack, out var ordered);

        Assert.True(orderable);
        Assert.Equal(["base", "dependent"], ordered.Select(x => x.Label));
    }

    [Fact]
    public void OrderForComposition_rejects_a_selector_that_returns_no_pack()
    {
        HostSource[] sources = [new("only", PackDefiningSharedTechnique("only", power: 10))];

        Assert.Throws<ArgumentNullException>(
            () => ContentPackComposer.OrderForComposition(sources, static _ => null!));
        Assert.Throws<ArgumentNullException>(
            () => ContentPackComposer.TryOrderForComposition(sources, static _ => null!, out _));
    }

    [Fact]
    public void CheckSchemaVersion_treats_an_omitted_schemaVersion_as_supported()
    {
        var check = ContentPackLoader.CheckSchemaVersion("""{ "id": "legacy" }""");

        Assert.Equal(PackSchemaVersionStatus.Supported, check.Status);
        Assert.True(check.IsSupported);
        Assert.Equal("legacy", check.PackId);
        Assert.Null(check.DeclaredSchemaVersion);
        Assert.Null(check.ToValidationIssue());
    }

    [Fact]
    public void CheckSchemaVersion_accepts_the_current_schemaVersion()
    {
        var check = ContentPackLoader.CheckSchemaVersion("""{ "id": "current", "schemaVersion": 1 }""");

        Assert.Equal(PackSchemaVersionStatus.Supported, check.Status);
        Assert.Equal(1, check.DeclaredSchemaVersion);
        Assert.Null(check.ToValidationIssue());
    }

    [Theory]
    [InlineData("2", PackSchemaVersionStatus.AboveMaximum, 2)]
    [InlineData("0", PackSchemaVersionStatus.BelowMinimum, 0)]
    [InlineData("-3", PackSchemaVersionStatus.BelowMinimum, -3)]
    public void CheckSchemaVersion_classifies_out_of_range_integers(
        string rawValue,
        PackSchemaVersionStatus expectedStatus,
        int expectedVersion)
    {
        var check = ContentPackLoader.CheckSchemaVersion($$"""{ "id": "ranged", "schemaVersion": {{rawValue}}, "ruleset": "opaque" }""");

        Assert.Equal(expectedStatus, check.Status);
        Assert.False(check.IsSupported);
        Assert.Equal(expectedVersion, check.DeclaredSchemaVersion);
    }

    [Theory]
    [InlineData("\"1\"")]
    [InlineData("1.5")]
    [InlineData("1.0")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("999999999999999")]
    public void CheckSchemaVersion_classifies_non_integer_values(string rawValue)
    {
        var check = ContentPackLoader.CheckSchemaVersion($$"""{ "id": "typed", "schemaVersion": {{rawValue}} }""");

        Assert.Equal(PackSchemaVersionStatus.NotAnInteger, check.Status);
        Assert.Null(check.DeclaredSchemaVersion);
    }

    [Theory]
    [InlineData("""{ "id": "future", "schemaVersion": 2 }""")]
    [InlineData("""{ "id": "ancient", "schemaVersion": 0 }""")]
    [InlineData("""{ "id": "typed", "schemaVersion": "1" }""")]
    [InlineData("""{ "schemaVersion": 7 }""")]
    public void CheckSchemaVersion_issue_carries_the_same_message_the_loader_throws(string json)
    {
        var issue = ContentPackLoader.CheckSchemaVersion(json).ToValidationIssue();
        var ex = Assert.Throws<ContentValidationException>(() => ContentPackLoader.LoadJson(json));

        Assert.NotNull(issue);
        Assert.Equal(ContentPackValidationSeverity.Error, issue.Severity);
        Assert.Equal("unsupported-schema-version", issue.Code);
        Assert.Equal("schemaVersion", issue.Path);
        Assert.Equal(ex.Message, issue.Message);
    }

    [Fact]
    public void CheckSchemaVersion_issue_for_a_future_version_names_the_pack_and_maximum()
    {
        var issue = ContentPackLoader.CheckSchemaVersion("""{ "id": "future", "schemaVersion": 2 }""").ToValidationIssue();

        Assert.Equal(
            "Pack 'future' declares unsupported future schemaVersion 2; maximum supported schemaVersion is 1.",
            issue!.Message);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("\"pack\"")]
    [InlineData("")]
    public void CheckSchemaVersion_defers_unreadable_manifests_to_the_loader_without_throwing(string json)
    {
        var check = ContentPackLoader.CheckSchemaVersion(json);

        Assert.Equal(PackSchemaVersionStatus.Unreadable, check.Status);
        Assert.Null(check.PackId);
        Assert.Null(check.ToValidationIssue());
    }

    [Fact]
    public void CheckSchemaVersion_ignores_a_non_string_id()
    {
        var check = ContentPackLoader.CheckSchemaVersion("""{ "id": 5, "schemaVersion": 3 }""");

        Assert.Equal(PackSchemaVersionStatus.AboveMaximum, check.Status);
        Assert.Null(check.PackId);
    }

    private static ContentPackDefinition PackDefiningSharedTechnique(string id, int power, string? dependsOn = null)
    {
        var dependencies = dependsOn is null
            ? string.Empty
            : $$""", "dependencies": [ { "id": "{{dependsOn}}" } ]""";
        return ContentPackLoader.LoadJson($$"""
        {
          "id": "{{id}}"{{dependencies}},
          "ruleset": {
            "techniques": [ { "id": "shared", "categoryId": "strike", "power": {{power}} } ]
          }
        }
        """);
    }
}
