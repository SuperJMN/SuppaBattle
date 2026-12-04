using System.Text;
using System.Text.Json;

namespace SuppaBattle.Core;

/// <summary>
/// Canonical JSON shape of a <see cref="BattleReplayManifest"/> and its <see cref="TurnChoice"/> list. Hosts that save
/// replays embed this shape (<see cref="Write"/>/<see cref="Read"/>) instead of copying it, so the engine that defines the
/// manifest also decides how it is persisted.
/// </summary>
/// <remarks>
/// <para>
/// The manifest is an object with, in this order, <c>stepKind</c>, <c>engineVersion</c>, <c>rulesetVersion</c>,
/// <c>contentHash</c>, <c>customEffectRuntimeIdentity</c> (string or <c>null</c>), <c>seed</c>, <c>choices</c> and
/// <c>eventLogHash</c>; each choice is an object with <c>kind</c>, <c>userId</c>, <c>techniqueId</c>, <c>targetId</c>,
/// <c>incomingCombatantId</c> and <c>targetSideId</c> (the last four string or <c>null</c>). Enumerations are written
/// by camelCase name (<c>round</c>, <c>replacement</c>, <c>useTechnique</c>, <c>switch</c>), never by ordinal, so the
/// same manifest always produces the same text.
/// </para>
/// <para>
/// Writing throws <see cref="ArgumentException"/> for null parts, strings that are not well-formed UTF-16 (a lone
/// surrogate would be replaced on the way out) and undefined enumeration values instead of producing a document that
/// does not read back as the same manifest. Reading is strict: values of the wrong kind, ill-formed strings, integers
/// outside 32 bits, unknown, repeated or missing properties and unknown enumeration names throw
/// <see cref="InvalidDataException"/> naming the JSON path.
/// </para>
/// <para>
/// Evolution (see <c>docs/VERSIONING.md</c>): a property added to <see cref="BattleReplayManifest"/> or
/// <see cref="TurnChoice"/> joins this shape in the same change; it is always written and read as optional, its absence
/// meaning the value that reproduces manifests written before it existed. Renaming, removing or changing the meaning of
/// a property or enumeration name breaks the shape and needs a versioned reader.
/// </para>
/// </remarks>
public static class BattleReplayManifestJson
{
    private static readonly string[] ManifestProperties =
        ["stepKind", "engineVersion", "rulesetVersion", "contentHash", "customEffectRuntimeIdentity", "seed", "choices", "eventLogHash"];

    private static readonly string[] ChoiceProperties =
        ["kind", "userId", "techniqueId", "targetId", "incomingCombatantId", "targetSideId"];

    /// <summary>Writes <paramref name="manifest"/> as a standalone JSON document in the canonical shape.</summary>
    /// <exception cref="ArgumentException">
    /// The manifest has null parts, ill-formed UTF-16 strings or an undefined step or choice kind.
    /// </exception>
    public static string Serialize(BattleReplayManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            Write(writer, manifest);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Reads a standalone JSON document written by <see cref="Serialize"/>.</summary>
    /// <exception cref="InvalidDataException">The document is not a manifest in the canonical shape.</exception>
    public static BattleReplayManifest Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The replay manifest is not valid JSON.", exception);
        }

        using (document)
        {
            return Read(document.RootElement);
        }
    }

    /// <summary>
    /// Writes <paramref name="manifest"/> as the next JSON value of <paramref name="writer"/>, for example after a
    /// property name of an enclosing host document. Nothing is written when an argument is invalid.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The manifest has null parts, ill-formed UTF-16 strings or an undefined step or choice kind.
    /// </exception>
    public static void Write(Utf8JsonWriter writer, BattleReplayManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Validate(manifest);

        writer.WriteStartObject();
        writer.WriteString("stepKind", StepKindName(manifest.StepKind));
        writer.WriteString("engineVersion", manifest.EngineVersion);
        writer.WriteString("rulesetVersion", manifest.RulesetVersion);
        writer.WriteString("contentHash", manifest.ContentHash);
        WriteNullableString(writer, "customEffectRuntimeIdentity", manifest.CustomEffectRuntimeIdentity);
        writer.WriteNumber("seed", manifest.Seed);
        writer.WriteStartArray("choices");
        foreach (var choice in manifest.Choices)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", ChoiceKindName(choice.Kind));
            writer.WriteString("userId", choice.UserId);
            WriteNullableString(writer, "techniqueId", choice.TechniqueId);
            WriteNullableString(writer, "targetId", choice.TargetId);
            WriteNullableString(writer, "incomingCombatantId", choice.IncomingCombatantId);
            WriteNullableString(writer, "targetSideId", choice.TargetSideId);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteString("eventLogHash", manifest.EventLogHash);
        writer.WriteEndObject();
    }

    /// <summary>
    /// Reads a manifest in the canonical shape from <paramref name="element"/>. Error messages name the offending value
    /// under <paramref name="path"/>, the location of <paramref name="element"/> in its enclosing document.
    /// </summary>
    /// <exception cref="InvalidDataException">The element is not a manifest in the canonical shape.</exception>
    public static BattleReplayManifest Read(JsonElement element, string path = "$")
    {
        ArgumentNullException.ThrowIfNull(path);

        RequireObject(element, path, ManifestProperties);
        var stepKind = ReadString(element, "stepKind", path) switch
        {
            "round" => BattleReplayStepKind.Round,
            "replacement" => BattleReplayStepKind.Replacement,
            var other => throw new InvalidDataException($"'{path}.stepKind' has unknown value '{other}'."),
        };

        var choicesPath = $"{path}.choices";
        var choices = element.GetProperty("choices");
        RequireKind(choices, JsonValueKind.Array, choicesPath);

        return new BattleReplayManifest(
            ReadString(element, "engineVersion", path),
            ReadString(element, "rulesetVersion", path),
            ReadString(element, "contentHash", path),
            ReadInt(element, "seed", path),
            choices.EnumerateArray().Select((choice, index) => ReadChoice(choice, $"{choicesPath}[{index}]")).ToArray(),
            ReadString(element, "eventLogHash", path))
        {
            CustomEffectRuntimeIdentity = ReadNullableString(element, "customEffectRuntimeIdentity", path),
            StepKind = stepKind,
        };
    }

    private static void Validate(BattleReplayManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(manifest.EngineVersion, nameof(manifest));
        ArgumentNullException.ThrowIfNull(manifest.RulesetVersion, nameof(manifest));
        ArgumentNullException.ThrowIfNull(manifest.ContentHash, nameof(manifest));
        ArgumentNullException.ThrowIfNull(manifest.Choices, nameof(manifest));
        ArgumentNullException.ThrowIfNull(manifest.EventLogHash, nameof(manifest));
        RequireWellFormed(manifest.EngineVersion, manifest.RulesetVersion, manifest.ContentHash, manifest.CustomEffectRuntimeIdentity, manifest.EventLogHash);
        StepKindName(manifest.StepKind);
        foreach (var choice in manifest.Choices)
        {
            ArgumentNullException.ThrowIfNull(choice, nameof(manifest));
            ArgumentNullException.ThrowIfNull(choice.UserId, nameof(manifest));
            RequireWellFormed(choice.UserId, choice.TechniqueId, choice.TargetId, choice.IncomingCombatantId, choice.TargetSideId);
            ChoiceKindName(choice.Kind);
        }
    }

    private static void RequireWellFormed(params string?[] values)
    {
        foreach (var value in values)
        {
            for (var index = 0; value is not null && index < value.Length; index++)
            {
                if (char.IsHighSurrogate(value[index]) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                {
                    index++;
                }
                else if (char.IsSurrogate(value[index]))
                {
                    throw new ArgumentException("Replay manifest strings must be well-formed UTF-16.", "manifest");
                }
            }
        }
    }

    private static TurnChoice ReadChoice(JsonElement element, string path)
    {
        RequireObject(element, path, ChoiceProperties);
        var kind = ReadString(element, "kind", path) switch
        {
            "useTechnique" => TurnChoiceKind.UseTechnique,
            "switch" => TurnChoiceKind.Switch,
            var other => throw new InvalidDataException($"'{path}.kind' has unknown value '{other}'."),
        };

        return new TurnChoice(
            kind,
            ReadString(element, "userId", path),
            ReadNullableString(element, "techniqueId", path),
            ReadNullableString(element, "targetId", path),
            ReadNullableString(element, "incomingCombatantId", path),
            ReadNullableString(element, "targetSideId", path));
    }

    private static string StepKindName(BattleReplayStepKind kind)
    {
        return kind switch
        {
            BattleReplayStepKind.Round => "round",
            BattleReplayStepKind.Replacement => "replacement",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown replay step kind."),
        };
    }

    private static string ChoiceKindName(TurnChoiceKind kind)
    {
        return kind switch
        {
            TurnChoiceKind.UseTechnique => "useTechnique",
            TurnChoiceKind.Switch => "switch",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown turn choice kind."),
        };
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(propertyName);
        }
        else
        {
            writer.WriteString(propertyName, value);
        }
    }

    /// <summary>
    /// Requires <paramref name="element"/> to be an object holding exactly <paramref name="propertyNames"/>, each once.
    /// </summary>
    private static void RequireObject(JsonElement element, string path, string[] propertyNames)
    {
        RequireKind(element, JsonValueKind.Object, path);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!propertyNames.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"'{path}' has unknown property '{property.Name}'.");
            }

            if (!seen.Add(property.Name))
            {
                throw new InvalidDataException($"'{path}' repeats property '{property.Name}'.");
            }
        }

        foreach (var propertyName in propertyNames.Where(name => !seen.Contains(name)))
        {
            throw new InvalidDataException($"'{path}' is missing required property '{propertyName}'.");
        }
    }

    private static void RequireKind(JsonElement element, JsonValueKind kind, string path)
    {
        if (element.ValueKind != kind)
        {
            throw new InvalidDataException($"'{path}' must be {kind}, not {element.ValueKind}.");
        }
    }

    private static string ReadString(JsonElement element, string propertyName, string path)
    {
        var value = element.GetProperty(propertyName);
        var valuePath = $"{path}.{propertyName}";
        RequireKind(value, JsonValueKind.String, valuePath);
        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidDataException($"'{valuePath}' is not a well-formed UTF-16 string.", exception);
        }
    }

    private static string? ReadNullableString(JsonElement element, string propertyName, string path)
    {
        return element.GetProperty(propertyName).ValueKind == JsonValueKind.Null ? null : ReadString(element, propertyName, path);
    }

    private static int ReadInt(JsonElement element, string propertyName, string path)
    {
        var value = element.GetProperty(propertyName);
        var valuePath = $"{path}.{propertyName}";
        RequireKind(value, JsonValueKind.Number, valuePath);
        if (!value.TryGetInt32(out var result))
        {
            throw new InvalidDataException($"'{valuePath}' must be a 32-bit integer.");
        }

        return result;
    }
}
