using System.Text.Json;

namespace SuppaBattle.Content;

/// <summary>Outcome of checking a pack manifest's <c>schemaVersion</c> against the supported range.</summary>
public enum PackSchemaVersionStatus
{
    /// <summary>The manifest omits <c>schemaVersion</c> or declares a supported integer.</summary>
    Supported,

    /// <summary>
    /// The text is not a JSON object, so no <c>schemaVersion</c> can be read; loading reports the problem.
    /// </summary>
    Unreadable,

    /// <summary><c>schemaVersion</c> is present but is not a 32-bit integer (including <c>null</c>).</summary>
    NotAnInteger,

    /// <summary><c>schemaVersion</c> is below <see cref="ContentPackDefinition.MinimumSupportedSchemaVersion"/>.</summary>
    BelowMinimum,

    /// <summary><c>schemaVersion</c> is above <see cref="ContentPackDefinition.CurrentSchemaVersion"/>.</summary>
    AboveMaximum,
}

/// <summary>
/// Result of <see cref="ContentPackLoader.CheckSchemaVersion"/>. <see cref="PackId"/> is the manifest's string
/// <c>id</c> when present; <see cref="DeclaredSchemaVersion"/> is the declared integer, or <see langword="null"/> when
/// it is omitted or not an integer.
/// </summary>
public sealed record PackSchemaVersionCheck(
    PackSchemaVersionStatus Status,
    string? PackId,
    int? DeclaredSchemaVersion)
{
    internal const string IssueCode = "unsupported-schema-version";

    /// <summary>
    /// <see langword="true"/> unless the manifest declares an unsupported <c>schemaVersion</c>. Unreadable manifests
    /// are not schema problems; loading them reports their own error.
    /// </summary>
    public bool IsSupported => Status is PackSchemaVersionStatus.Supported or PackSchemaVersionStatus.Unreadable;

    /// <summary>
    /// The <c>unsupported-schema-version</c> error (path <c>schemaVersion</c>) for an unsupported declaration, carrying
    /// the same message <see cref="ContentPackLoader.LoadJson(string)"/> throws, or <see langword="null"/> when
    /// <see cref="IsSupported"/>.
    /// </summary>
    public ContentPackValidationIssue? ToValidationIssue()
    {
        return IsSupported
            ? null
            : new ContentPackValidationIssue(
                ContentPackValidationSeverity.Error,
                IssueCode,
                "schemaVersion",
                PackSchemaVersionRules.FormatMessage(Status, PackId ?? PackSchemaVersionRules.UnknownPackLabel, DeclaredSchemaVersion));
    }
}

/// <summary>The single definition of the supported manifest <c>schemaVersion</c> range.</summary>
internal static class PackSchemaVersionRules
{
    public const string UnknownPackLabel = "<unknown>";

    public static PackSchemaVersionStatus Classify(int schemaVersion)
    {
        if (schemaVersion < ContentPackDefinition.MinimumSupportedSchemaVersion)
        {
            return PackSchemaVersionStatus.BelowMinimum;
        }

        return schemaVersion > ContentPackDefinition.CurrentSchemaVersion
            ? PackSchemaVersionStatus.AboveMaximum
            : PackSchemaVersionStatus.Supported;
    }

    /// <summary>
    /// Reads <c>schemaVersion</c> from a manifest root object. Omitted values are <see cref="PackSchemaVersionStatus.Supported"/>
    /// with a <see langword="null"/> declared version.
    /// </summary>
    public static (PackSchemaVersionStatus Status, int? DeclaredSchemaVersion) Read(JsonElement root)
    {
        if (!root.TryGetProperty("schemaVersion", out var value))
        {
            return (PackSchemaVersionStatus.Supported, null);
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var schemaVersion))
        {
            return (PackSchemaVersionStatus.NotAnInteger, null);
        }

        return (Classify(schemaVersion), schemaVersion);
    }

    public static string FormatMessage(PackSchemaVersionStatus status, string packLabel, int? schemaVersion)
    {
        var minimum = ContentPackDefinition.MinimumSupportedSchemaVersion;
        var current = ContentPackDefinition.CurrentSchemaVersion;
        return status switch
        {
            PackSchemaVersionStatus.NotAnInteger =>
                $"Pack '{packLabel}' property 'schemaVersion' must be an integer (supported: {minimum}..{current}).",
            PackSchemaVersionStatus.BelowMinimum =>
                $"Pack '{packLabel}' declares unsupported schemaVersion {schemaVersion}; minimum supported schemaVersion is {minimum} (current: {current}).",
            PackSchemaVersionStatus.AboveMaximum =>
                $"Pack '{packLabel}' declares unsupported future schemaVersion {schemaVersion}; maximum supported schemaVersion is {current}.",
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Only unsupported statuses have a message."),
        };
    }
}
