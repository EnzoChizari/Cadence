namespace WindowsLosslessSwitcher.Services;

// The linked audio services belong to Cadence here. The standalone upstream
// app has a different settings format and manages its own installation.
public static class AppDataPaths
{
    internal const string AppFolderName = "Cadence";
    public const string DiagnosticsFileName = "Cadence.Audio.log";

    public static string RootAt(string roaming) => Path.Combine(roaming, AppFolderName);
    public static string RootDirectory => RootAt(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
    public static string FormatCachePath => Path.Combine(RootDirectory, "format-cache.json");
}
