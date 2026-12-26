using System.Reflection;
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
}
