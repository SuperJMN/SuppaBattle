using System.Reflection;
using System.Diagnostics;
using SuppaBattle.Content;
using SuppaBattle.Core;
using SuppaBattle.Presentation;
using SuppaBattle.Scripting;

namespace SuppaBattle.Tests;

public sealed class AgnosticApiTests
{
    [Fact]
    public void PublicApi_DoesNotExposeSourceGameVocabulary()
    {
        string[] forbidden =
        [
            
            
            string.Concat("Spe", "cies"),
            string.Concat("Mo", "ve"),
            string.Concat("Element", "Type"),
            string.Concat("Type", "Chart"),
            string.Concat("Abi", "lity"),
            string.Concat("Na", "ture"),
            
            string.Concat("Side", "Condition"),
        ];

        var assemblies = new[]
        {
            typeof(BattleEngine).Assembly,
            typeof(ContentPackLoader).Assembly,
            typeof(AnimationDefinition).Assembly,
            typeof(LuaScriptRuntime).Assembly,
        };

        var publicNames = assemblies
            .SelectMany(a => a.GetExportedTypes())
            .SelectMany(ExportedMemberNames)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var offenders = publicNames
            .Where(name => forbidden.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void TrackedFiles_DoNotExposePrivateCompatibilityVocabulary()
    {
        string[] forbidden =
        [
            
            
            
            
            
            
            string.Concat("Freeze", "-Dry"),
            string.Concat("Giga", " Drain"),
            string.Concat("Take", " Down"),
            string.Concat("Sucker", " Punch"),
            string.Concat("Stealth", " Rock"),
            string.Concat("Rocky", " Helmet"),
            string.Concat("Lum", " Berry"),
            string.Concat("sleep", "-powder"),
            string.Concat("thunder", "bolt"),
            string.Concat("flame", "thrower"),
            string.Concat("giga", "-drain"),
            string.Concat("take", "-down"),
            string.Concat("water", "-gun"),
            string.Concat("rocky", "-helmet"),
            string.Concat("lum", "-berry"),
        ];

        var root = FindRepositoryRoot();
        var offenders = ReadTrackedFiles(root)
            .Where(file => File.Exists(Path.Combine(root, file)))
            .SelectMany(file => forbidden
                .Where(term => File.ReadAllText(Path.Combine(root, file)).Contains(term, StringComparison.OrdinalIgnoreCase))
                .Select(term => $"{file}: {term}"))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(offenders);
    }

    private static IEnumerable<string> ExportedMemberNames(Type type)
    {
        yield return type.FullName ?? type.Name;

        foreach (var member in type.GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public))
        {
            if (member.DeclaringType == typeof(object))
            {
                continue;
            }

            yield return $"{type.FullName}.{member.Name}";
        }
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

    private static IReadOnlyList<string> ReadTrackedFiles(string root)
    {
        using var process = Process.Start(new ProcessStartInfo("git", "ls-files")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Could not start git.");

        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git ls-files failed: {error}");
        }

        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
