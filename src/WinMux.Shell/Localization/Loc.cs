using WinMux.Core.Settings;

namespace WinMux.Shell.Localization;

/// <summary>
/// The one place that knows which language the interface is drawn in.
///
/// The shell builds its controls in code rather than AXAML, so text cannot come from a resource
/// dictionary swapped at runtime. Instead every visible string is written as a pair at its call
/// site — <c>Loc.T("Font size", "字号")</c> — which keeps the English text next to the code that
/// shows it and makes a missing translation impossible to mistake for a correct one.
///
/// Switching languages is applied at startup and to windows created afterwards; controls that
/// already exist are not re-labelled, which is why the settings dialog says a restart applies the
/// change everywhere.
/// </summary>
internal static class Loc
{
    /// <summary>The language currently in force. Simplified Chinese unless settings say otherwise.</summary>
    public static UiLanguage Current { get; private set; } = UiLanguage.SimplifiedChinese;

    /// <summary>Whether the interface is drawn in Simplified Chinese.</summary>
    public static bool IsChinese => Current == UiLanguage.SimplifiedChinese;

    /// <summary>
    /// Set the language for text created from now on.
    /// </summary>
    /// <param name="language">The language to draw in.</param>
    public static void Apply(UiLanguage language)
    {
        Current = language;
    }

    /// <summary>
    /// Pick the string for the current language.
    /// </summary>
    /// <param name="english">The English text, also used when the language is unknown.</param>
    /// <param name="chinese">The Simplified Chinese text.</param>
    /// <returns>The text to show.</returns>
    public static string T(string english, string chinese)
    {
        return IsChinese ? chinese : english;
    }
}
