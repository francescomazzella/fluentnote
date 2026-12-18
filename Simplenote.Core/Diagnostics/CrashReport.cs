using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Simplenote.Core.Diagnostics
{
    /// <summary>
    /// Shown, and sendable, after a crash: versions and each exception's type, code and stack trace, with anything
    /// quoted (where a note's text or a name would be), email addresses and user folder names taken out.
    /// </summary>
    public static partial class CrashReport
    {
        private const string IssuesUrl = "https://github.com/francescomazzella/fluentnote/issues/new";

        // Longer addresses aren't opened by every browser
        private const int MaxUrlLength = 7500;

        public static string Describe(Exception exception, DateTimeOffset time, string appVersion, string windowsVersion)
        {
            StringBuilder text = new();
            _ = text.AppendLine(CultureInfo.InvariantCulture, $"FluentNote {appVersion} on Windows {windowsVersion}")
                .AppendLine(time.ToUniversalTime().ToString("u", CultureInfo.InvariantCulture));

            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                _ = text.AppendLine()
                    .AppendLine(CultureInfo.InvariantCulture, $"{current.GetType().FullName} (0x{current.HResult:X8}): {Scrub(current.Message)}");
                if (current.StackTrace is { } stack)
                {
                    _ = text.AppendLine(Scrub(stack));
                }
            }

            return text.ToString().TrimEnd();
        }

        public static string Scrub(string text)
        {
            string scrubbed = Quoted().Replace(text, match => $"{match.Value[0]}…{match.Value[^1]}");
            scrubbed = Email().Replace(scrubbed, "(email)");
            return UserFolder().Replace(scrubbed, @"$1\…");
        }

        /// <summary>A new GitHub issue with the report filled in, its end cut if the address would be too long.</summary>
        public static Uri IssueUri(string report)
        {
            string title = Uri.EscapeDataString($"Crash: {report.Split('\n').Skip(2).FirstOrDefault(line => line.Trim().Length > 0)?.Split(' ')[0] ?? "unknown"}");
            string start = $"{IssuesUrl}?title={title}&body=";
            string body = $"What were you doing when it happened?\n\n\n```\n{report}\n```";
            string escaped = Uri.EscapeDataString(body);
            while (start.Length + escaped.Length > MaxUrlLength && body.Length > 0)
            {
                body = body[..(body.Length * 9 / 10)];
                escaped = Uri.EscapeDataString(body + "\n…\n```");
            }

            return new Uri(start + escaped);
        }

        // A single quote after a letter is an apostrophe ("couldn't"), not the start of a quotation
        [GeneratedRegex("(?<!\\p{L})'[^'\\r\\n]*'|\"[^\"\\r\\n]*\"|“[^”\\r\\n]*”|(?<!\\p{L})‘[^’\\r\\n]*’")]
        private static partial Regex Quoted();

        [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[^\s@]+")]
        private static partial Regex Email();

        [GeneratedRegex(@"([A-Za-z]:\\Users)\\[^\\\s]+", RegexOptions.IgnoreCase)]
        private static partial Regex UserFolder();
    }
}
