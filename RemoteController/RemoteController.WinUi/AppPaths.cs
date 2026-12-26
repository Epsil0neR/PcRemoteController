namespace RemoteController.WinUi;

/// <summary>
/// Paths to files created by application. Application is portable, so everything is stored next to executable.
/// </summary>
/// <remarks>
/// Static because paths are required before dependency injection container is built.
/// </remarks>
public static class AppPaths
{
    /// <summary>
    /// Folder with all user data. It is safe to delete it while application is not running.
    /// </summary>
    public static string AppData { get; } = Path.Combine(AppContext.BaseDirectory, "AppData");

    public static string DatabaseFile { get; } = Path.Combine(AppData, "remotecontroller.db");

    public static string Logs { get; } = Path.Combine(AppContext.BaseDirectory, "Logs");

    public static string LogFile { get; } = Path.Combine(Logs, "All.log");
}
