using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace SuppaBattle.Core;

public sealed record BattleReplayManifest(
    string EngineVersion,
    string RulesetVersion,
    string ContentHash,
    int Seed,
    IReadOnlyList<TurnChoice> Choices,
    string EventLogHash)
{
    /// <summary>
    /// <see cref="ICustomEffectRuntime.Identity"/> of the runtime that played the battle, or <see langword="null"/> when
    /// none was used (unscripted battles) or the runtime does not declare an identity.
    /// </summary>
    public string? CustomEffectRuntimeIdentity { get; init; }

    /// <summary>
    /// Captures a manifest for <paramref name="result"/>. Pass the same <paramref name="customEffectRuntime"/> that played
    /// the battle so its <see cref="ICustomEffectRuntime.Identity"/> is recorded; omit it for unscripted battles.
    /// </summary>
    public static BattleReplayManifest Capture(
        string rulesetVersion,
        string contentHash,
        int seed,
        IReadOnlyList<TurnChoice> choices,
        TurnResult result,
        string? engineVersion = null,
        ICustomEffectRuntime? customEffectRuntime = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rulesetVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(result);

        return new BattleReplayManifest(
            string.IsNullOrWhiteSpace(engineVersion) ? ResolveEngineVersion() : engineVersion,
            rulesetVersion,
            contentHash,
            seed,
            choices.ToArray(),
            ComputeEventLogHash(result.Messages))
        {
            CustomEffectRuntimeIdentity = customEffectRuntime?.Identity,
        };
    }

    public static string ComputeEventLogHash(IReadOnlyList<BattleEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var battleEvent in events)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", battleEvent.Kind.ToString());
                WriteNullableString(writer, "subjectId", battleEvent.SubjectId);
                WriteNullableString(writer, "targetId", battleEvent.TargetId);
                WriteNullableString(writer, "sourceId", battleEvent.SourceId);
                WriteNullableString(writer, "detailId", battleEvent.DetailId);
                if (battleEvent.Value is { } value)
                {
                    writer.WriteNumber("value", value);
                }
                else
                {
                    writer.WriteNull("value");
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(propertyName);
            return;
        }

        writer.WriteString(propertyName, value);
    }

    internal static string ResolveEngineVersion()
    {
        var assembly = typeof(BattleReplayManifest).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
               ?? assembly.GetName().Version?.ToString()
               ?? "0.0.0";
    }
}
