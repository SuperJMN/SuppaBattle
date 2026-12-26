namespace SuppaBattle.Core;

internal static class LocalizedDisplayName
{
    public static string Resolve(IReadOnlyDictionary<string, string> names, string? locale, string fallback, string id)
    {
        if (!string.IsNullOrWhiteSpace(locale))
        {
            if (names.TryGetValue(locale, out var exact) && !string.IsNullOrWhiteSpace(exact))
            {
                return exact;
            }

            var neutral = locale.Split('-', '_')[0];
            if (names.TryGetValue(neutral, out var neutralName) && !string.IsNullOrWhiteSpace(neutralName))
            {
                return neutralName;
            }
        }

        if (!string.IsNullOrWhiteSpace(fallback))
        {
            return fallback;
        }

        if (names.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english))
        {
            return english;
        }

        return id;
    }
}
