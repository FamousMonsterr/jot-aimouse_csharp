using System.Globalization;

namespace AiMouseDictation.Core.Localization;

/// <summary>
/// The language of everything the user reads: windows, the pill, the tray, the notices, the error details.
/// Russian is the source of every text and the key it is found by; the English for it is in
/// <see cref="EnglishTexts"/>. The language is chosen once at start — the <c>--lang</c> argument, the setting,
/// else the Windows display language — and may be read from any thread.
/// </summary>
public static class Text
{
    private static volatile string _language = Detect();

    /// <summary>"ru" or "en".</summary>
    public static string Language => _language;

    public static bool IsEnglish => _language == "en";

    /// <summary>The culture of the interface language: numbers and dates written out in words follow it.</summary>
    public static CultureInfo Culture => _language == "ru" ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.GetCultureInfo("en-US");

    /// <summary>Chooses the language: an explicit request (see <see cref="Normalize"/>), else the Windows display language.</summary>
    public static void Initialize(string? requested) => _language = Normalize(requested) ?? Detect();

    /// <summary>"ru" or "en" for a request ("ru", "ru-RU", "RU_RU", "en-US", …); null when it names neither.</summary>
    public static string? Normalize(string? language)
    {
        var code = (language ?? "").Trim();
        if (code.Length == 0)
            return null;
        if (code.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
            return "ru";
        if (code.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            return "en";
        return null;
    }

    /// <summary>The Windows display language: Russian when Windows is Russian, English otherwise.</summary>
    public static string Detect() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";

    /// <summary>The Russian text in the interface language. With no English for it the Russian is shown: a missing
    /// translation never turns into an empty label.</summary>
    public static string T(string russian) =>
        IsEnglish && EnglishTexts.Map.TryGetValue(russian, out var english) ? english : russian;

    /// <summary>A text with numbered holes ({@code {0}}, {@code {1:0.0}}…), in the interface language.</summary>
    public static string T(string russian, params object?[] args) =>
        string.Format(Culture, T(russian), args);

    /// <summary>A number with its noun, which changes with the number in Russian: "5 слов", "1 слово", "5 words", "1 word".</summary>
    public static string Count(long number, string russianOne, string russianFew, string russianMany, string englishOne, string englishMany)
    {
        if (!IsEnglish)
            return $"{number} {RussianForm(number, russianOne, russianFew, russianMany)}";
        return $"{number} {(number == 1 ? englishOne : englishMany)}";
    }

    private static string RussianForm(long number, string one, string few, string many)
    {
        var tail = number % 100;
        if (tail < 0)
            tail = -tail;
        if (tail is >= 11 and <= 14)
            return many;
        return (tail % 10) switch { 1 => one, 2 or 3 or 4 => few, _ => many };
    }
}
