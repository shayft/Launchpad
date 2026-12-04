namespace PersonalApps;

/// <summary>Stands in for the starter's log, which needs WinUI: the tests read what was logged.</summary>
internal static class ThisApp
{
    public static readonly List<string> Logged = new();

    public static void Log(string message) => Logged.Add(message);
}

/// <summary>Stands in for the starter's error handling: logged like any other line.</summary>
internal static class Safe
{
    public static void Report(Exception e, string where) => ThisApp.Log($"{where}: {e.Message}");
}

/// <summary>Stands in for the starter's words, in English.</summary>
internal static class Strings
{
    public static string Get(string key) => key;

    public static bool Chinese { get; set; }
}
