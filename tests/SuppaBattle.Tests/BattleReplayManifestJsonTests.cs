using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SuppaBattle.Core;

namespace SuppaBattle.Tests;

/// <summary>
/// <see cref="BattleReplayManifestJson"/> is the canonical persisted shape of a <see cref="BattleReplayManifest"/>: hosts
/// embed it in their saved replays instead of copying the shape, so a manifest change cannot be dropped silently.
/// </summary>
public sealed class BattleReplayManifestJsonTests
{
    private const string CanonicalJson =
        """{"stepKind":"replacement","engineVersion":"engine-v1","rulesetVersion":"rules-v1","contentHash":"content-sha","customEffectRuntimeIdentity":"runtime-a","seed":-7,"choices":[{"kind":"useTechnique","userId":"alpha","techniqueId":"strike","targetId":"beta","incomingCombatantId":null,"targetSideId":null},{"kind":"switch","userId":"beta","techniqueId":null,"targetId":null,"incomingCombatantId":"gamma","targetSideId":null}],"eventLogHash":"hash-1"}""";

    [Fact]
    public void Serializes_to_the_canonical_shape_with_enumerations_by_name()
    {
        var manifest = new BattleReplayManifest(
            "engine-v1",
            "rules-v1",
            "content-sha",
            -7,
            [TurnChoice.UseTechnique("alpha", "strike", "beta"), TurnChoice.Switch("beta", "gamma")],
            "hash-1")
        {
            CustomEffectRuntimeIdentity = "runtime-a",
            StepKind = BattleReplayStepKind.Replacement,
        };

        Assert.Equal(CanonicalJson, BattleReplayManifestJson.Serialize(manifest));
    }

    [Fact]
    public void Reads_a_document_in_the_canonical_shape()
    {
        var manifest = BattleReplayManifestJson.Deserialize(CanonicalJson);

        Assert.Equal(BattleReplayStepKind.Replacement, manifest.StepKind);
        Assert.Equal("engine-v1", manifest.EngineVersion);
        Assert.Equal("rules-v1", manifest.RulesetVersion);
        Assert.Equal("content-sha", manifest.ContentHash);
        Assert.Equal("runtime-a", manifest.CustomEffectRuntimeIdentity);
        Assert.Equal(-7, manifest.Seed);
        Assert.Equal([TurnChoice.UseTechnique("alpha", "strike", "beta"), TurnChoice.Switch("beta", "gamma")], manifest.Choices);
        Assert.Equal("hash-1", manifest.EventLogHash);
    }

    [Fact]
    public void Every_public_property_of_a_fully_populated_manifest_survives_the_round_trip()
    {
        var manifest = FullyPopulatedManifest();

        var loaded = BattleReplayManifestJson.Deserialize(BattleReplayManifestJson.Serialize(manifest));

        Assert.Empty(PropertiesEqualToTheMinimalInstance(manifest, MinimalManifest()));
        Assert.Empty(PropertiesEqualToTheMinimalInstance(manifest.Choices.Single(), MinimalChoice()));
        Assert.Empty(DifferentProperties(manifest, loaded, nameof(BattleReplayManifest.Choices)));
        Assert.Empty(DifferentProperties(manifest.Choices.Single(), loaded.Choices.Single()));
    }

    [Theory]
    [MemberData(nameof(StepKinds))]
    public void Every_step_kind_survives_the_round_trip(BattleReplayStepKind stepKind)
    {
        var manifest = FullyPopulatedManifest() with { StepKind = stepKind };

        var loaded = BattleReplayManifestJson.Deserialize(BattleReplayManifestJson.Serialize(manifest));

        Assert.Equal(stepKind, loaded.StepKind);
    }

    [Theory]
    [MemberData(nameof(ChoiceKinds))]
    public void Every_choice_kind_survives_the_round_trip(TurnChoiceKind kind)
    {
        var manifest = FullyPopulatedManifest() with { Choices = [new TurnChoice(kind, "alpha")] };

        var loaded = BattleReplayManifestJson.Deserialize(BattleReplayManifestJson.Serialize(manifest));

        Assert.Equal(kind, loaded.Choices.Single().Kind);
    }

    [Fact]
    public void Write_embeds_the_manifest_as_a_value_of_an_enclosing_document()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("manifest");
            BattleReplayManifestJson.Write(writer, BattleReplayManifestJson.Deserialize(CanonicalJson));
            writer.WriteEndObject();
        }

        Assert.Equal($$"""{"manifest":{{CanonicalJson}}}""", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void Read_reports_errors_under_the_path_of_the_enclosing_document()
    {
        var document = Canonical();
        document["seed"] = 1.5;
        using var json = JsonDocument.Parse(document.ToJsonString());

        var exception = Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Read(json.RootElement, "steps[0].manifest"));

        Assert.Contains("'steps[0].manifest.seed'", exception.Message);
    }

    [Fact]
    public void Invalid_json_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize("{"));
    }

    [Fact]
    public void A_manifest_that_is_not_an_object_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize("[]"));
    }

    [Fact]
    public void Unknown_manifest_properties_are_rejected()
    {
        var document = Canonical();
        document["extra"] = true;

        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Unknown_choice_properties_are_rejected()
    {
        var document = Canonical();
        document["choices"]![0]!["extra"] = true;

        var exception = Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));

        Assert.Contains("'$.choices[0]' has unknown property 'extra'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Repeated_properties_are_rejected()
    {
        var json = CanonicalJson.Replace("\"seed\":-7,", "\"seed\":-7,\"seed\":-7,", StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(json));

        Assert.Contains("'$' repeats property 'seed'", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("stepKind")]
    [InlineData("customEffectRuntimeIdentity")]
    [InlineData("eventLogHash")]
    public void Missing_manifest_properties_are_rejected(string propertyName)
    {
        var document = Canonical();
        document.Remove(propertyName);

        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Missing_choice_properties_are_rejected()
    {
        var document = Canonical();
        document["choices"]![0]!.AsObject().Remove("targetSideId");

        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("Round")]
    [InlineData("turn")]
    public void Step_kinds_other_than_their_names_are_rejected(string stepKind)
    {
        var document = Canonical();
        document["stepKind"] = stepKind;

        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Numeric_step_kind_is_rejected()
    {
        var document = Canonical();
        document["stepKind"] = 1;

        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));
    }

    [Theory]
    [InlineData("UseTechnique")]
    [InlineData("0")]
    [InlineData("pass")]
    public void Choice_kinds_other_than_their_names_are_rejected(string kind)
    {
        var document = Canonical();
        document["choices"]![0]!["kind"] = kind;

        var exception = Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));

        Assert.Contains("'$.choices[0].kind'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Seed_outside_32_bits_is_rejected()
    {
        var document = Canonical();
        document["seed"] = 2147483648L;

        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Null_required_string_is_rejected()
    {
        var document = Canonical();
        document["contentHash"] = null;

        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Lone_high_surrogate_in_a_manifest_string_is_rejected_under_its_path()
    {
        var json = CanonicalJson.Replace("\"content-sha\"", "\"\\ud800\"", StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(json));

        Assert.Contains("'$.contentHash'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Lone_low_surrogate_in_a_choice_string_is_rejected_under_its_path()
    {
        var json = CanonicalJson.Replace("\"alpha\"", "\"\\udc00\"", StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(json));

        Assert.Contains("'$.choices[0].userId'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Null_choice_is_rejected()
    {
        var document = Canonical();
        document["choices"]![0] = null;

        Assert.Throws<InvalidDataException>(() => BattleReplayManifestJson.Deserialize(document.ToJsonString()));
    }

    [Fact]
    public void Writing_an_undefined_step_kind_throws_instead_of_producing_an_unreadable_document()
    {
        var manifest = FullyPopulatedManifest() with { StepKind = (BattleReplayStepKind)99 };

        Assert.Throws<ArgumentOutOfRangeException>(() => BattleReplayManifestJson.Serialize(manifest));
    }

    [Fact]
    public void Writing_an_undefined_choice_kind_throws_instead_of_producing_an_unreadable_document()
    {
        var manifest = FullyPopulatedManifest() with { Choices = [new TurnChoice((TurnChoiceKind)99, "alpha")] };

        Assert.Throws<ArgumentOutOfRangeException>(() => BattleReplayManifestJson.Serialize(manifest));
    }

    [Fact]
    public void Writing_a_null_choice_throws()
    {
        var manifest = FullyPopulatedManifest() with { Choices = [null!] };

        Assert.Throws<ArgumentNullException>(() => BattleReplayManifestJson.Serialize(manifest));
    }

    [Fact]
    public void Writing_a_null_required_string_throws()
    {
        var manifest = FullyPopulatedManifest() with { EventLogHash = null! };

        Assert.Throws<ArgumentNullException>(() => BattleReplayManifestJson.Serialize(manifest));
    }

    [Fact]
    public void Writing_a_lone_surrogate_in_a_manifest_string_throws_instead_of_replacing_it()
    {
        var manifest = FullyPopulatedManifest() with { ContentHash = "x\ud800y" };

        Assert.Throws<ArgumentException>(() => BattleReplayManifestJson.Serialize(manifest));
    }

    [Fact]
    public void Writing_a_lone_surrogate_in_a_choice_string_throws_instead_of_replacing_it()
    {
        var manifest = FullyPopulatedManifest() with { Choices = [TurnChoice.Switch("alpha", "\udc00")] };

        Assert.Throws<ArgumentException>(() => BattleReplayManifestJson.Serialize(manifest));
    }

    [Fact]
    public void Strings_with_surrogate_pairs_survive_the_round_trip()
    {
        var manifest = FullyPopulatedManifest() with { ContentHash = "x\ud83d\ude00y" };

        var loaded = BattleReplayManifestJson.Deserialize(BattleReplayManifestJson.Serialize(manifest));

        Assert.Equal("x\ud83d\ude00y", loaded.ContentHash);
    }

    [Fact]
    public void Writing_a_lone_surrogate_writes_nothing_to_an_enclosing_document()
    {
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);

        Assert.Throws<ArgumentException>(() => BattleReplayManifestJson.Write(writer, FullyPopulatedManifest() with { EventLogHash = "\ud800" }));
        writer.Flush();

        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void Writing_a_choice_without_user_throws()
    {
        var manifest = FullyPopulatedManifest() with { Choices = [new TurnChoice(TurnChoiceKind.Switch, null!)] };

        Assert.Throws<ArgumentNullException>(() => BattleReplayManifestJson.Serialize(manifest));
    }

    public static TheoryData<BattleReplayStepKind> StepKinds()
    {
        return new TheoryData<BattleReplayStepKind>(Enum.GetValues<BattleReplayStepKind>());
    }

    public static TheoryData<TurnChoiceKind> ChoiceKinds()
    {
        return new TheoryData<TurnChoiceKind>(Enum.GetValues<TurnChoiceKind>());
    }

    /// <summary>
    /// A manifest whose public properties, and those of its single choice, all differ from the ones of
    /// <see cref="MinimalManifest"/> and <see cref="MinimalChoice"/>. A property added to either type keeps its initial
    /// value in both, so <see cref="PropertiesEqualToTheMinimalInstance"/> names it until this sample (and the JSON shape)
    /// is extended.
    /// </summary>
    private static BattleReplayManifest FullyPopulatedManifest()
    {
        return new BattleReplayManifest(
            "engine-v1",
            "rules-v1",
            "content-sha",
            42,
            [new TurnChoice(TurnChoiceKind.Switch, "alpha", "strike", "beta", "gamma", "side-b")],
            "hash-1")
        {
            CustomEffectRuntimeIdentity = "runtime-a",
            StepKind = BattleReplayStepKind.Replacement,
        };
    }

    private static BattleReplayManifest MinimalManifest()
    {
        return new BattleReplayManifest("", "", "", 0, [], "");
    }

    private static TurnChoice MinimalChoice()
    {
        return new TurnChoice(default, "");
    }

    private static string[] PropertiesEqualToTheMinimalInstance(object value, object minimal)
    {
        return PublicProperties(value.GetType())
            .Where(property => SameValue(property.GetValue(value), property.GetValue(minimal)))
            .Select(property => property.Name)
            .ToArray();
    }

    private static string[] DifferentProperties(object expected, object actual, params string[] ignored)
    {
        return PublicProperties(expected.GetType())
            .Where(property => !ignored.Contains(property.Name, StringComparer.Ordinal))
            .Where(property => !Equals(property.GetValue(expected), property.GetValue(actual)))
            .Select(property => property.Name)
            .ToArray();
    }

    private static IEnumerable<PropertyInfo> PublicProperties(Type type)
    {
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
    }

    private static bool SameValue(object? first, object? second)
    {
        return first is System.Collections.IEnumerable firstItems and not string && second is System.Collections.IEnumerable secondItems
            ? firstItems.Cast<object?>().SequenceEqual(secondItems.Cast<object?>())
            : Equals(first, second);
    }

    private static JsonObject Canonical()
    {
        return JsonNode.Parse(CanonicalJson)!.AsObject();
    }
}
