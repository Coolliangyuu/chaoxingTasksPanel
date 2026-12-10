namespace StudyTasks;

internal static class UiText
{
    // Language changes are applied at the next launch so open homework and
    // login windows stay in place while the setting is saved.
    internal static bool English { get; } = AppPreferences.Current.Language == "en";

    internal static string T(string chinese, string english) => English ? english : chinese;
}
