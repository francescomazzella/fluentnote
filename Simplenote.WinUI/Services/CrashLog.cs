using Simplenote.Core.Diagnostics;
using Windows.Storage;

namespace Simplenote.WinUI.Services
{
    /// <summary>
    /// What crashed the app: crash.log in its local data folder keeps every detail on this PC, and the report the user
    /// is offered on the next start (see <see cref="CrashReport"/>) leaves out what could be personal.
    /// </summary>
    internal static class CrashLog
    {
        private static Exception? _recorded;

        private static string LogPath => Path.Combine(ApplicationData.Current.LocalFolder.Path, "crash.log");

        private static string ReportPath => Path.Combine(ApplicationData.Current.LocalFolder.Path, "crash-report.txt");

        public static void Record(Exception exception)
        {
            // The same crash can arrive both as a XAML and as a .NET unhandled exception.
            if (ReferenceEquals(exception, _recorded))
            {
                return;
            }

            _recorded = exception;
            try
            {
                File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
                File.WriteAllText(ReportPath, CrashReport.Describe(exception, DateTimeOffset.Now, AppInfo.Version, Environment.OSVersion.Version.ToString()));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Nothing more can be done while crashing.
            }
        }

        /// <summary>The report of the last crash, if it hasn't been shown yet; it's shown only once.</summary>
        public static string? TakeReport()
        {
            try
            {
                if (!File.Exists(ReportPath))
                {
                    return null;
                }

                string report = File.ReadAllText(ReportPath);
                File.Delete(ReportPath);
                return report;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
