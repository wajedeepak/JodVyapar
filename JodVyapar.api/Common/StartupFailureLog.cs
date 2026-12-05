using System.Text;

namespace JodVyapar.Api.Common;

/// <summary>
/// When the API can't start (a missing setting, a missing native library, a database it can't reach while building),
/// IIS only shows "500". This writes the reason to logs\startup-error-&lt;time&gt;.txt in the API's folder and in the
/// current folder (the site root under IIS in-process hosting), so it can be read with nothing but file access (shared
/// hosting). It holds the exception type, message and stack: no setting values (the startup check names settings,
/// never their values).
/// </summary>
public static class StartupFailureLog
{
    private static int _registered;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 1)
        {
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write(e.ExceptionObject as Exception);
    }

    public static void Write(Exception? exception)
    {
        var text = new StringBuilder()
            .AppendLine($"JodVyapar API failed to start at {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC")
            .AppendLine($"Environment: {Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "(not set: Production)"}")
            .AppendLine($"API folder: {AppContext.BaseDirectory}")
            .AppendLine($"Current folder: {Directory.GetCurrentDirectory()}")
            .AppendLine($".NET: {Environment.Version}, {(Environment.Is64BitProcess ? "64-bit" : "32-bit")} process")
            .AppendLine()
            .AppendLine(exception?.ToString() ?? "(no exception details)")
            .ToString();

        var name = $"startup-error-{DateTime.UtcNow:yyyyMMdd-HHmmss}.txt";
        foreach (var folder in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var logs = Path.Combine(folder, "logs");
                Directory.CreateDirectory(logs);
                File.WriteAllText(Path.Combine(logs, name), text);
            }
            catch
            {
                // Best effort: nothing else can be done while the app is failing to start.
            }
        }

        Console.Error.WriteLine(text);
    }
}
