using Simplenote.Core.Diagnostics;

namespace Simplenote.Core.Tests
{
    public sealed class CrashReportTests
    {
        [Theory]
        [InlineData("The string 'Buy milk tomorrow' was not recognized.", "The string '…' was not recognized.")]
        [InlineData("Could not find \"Secret plans\" or “mine”", "Could not find \"…\" or “…”")]
        [InlineData("Unknown user someone@example.com", "Unknown user (email)")]
        [InlineData(@"at App.Run() in C:\Users\franc\source\App.cs:line 4", @"at App.Run() in C:\Users\…\source\App.cs:line 4")]
        [InlineData("Object reference not set to an instance of an object.", "Object reference not set to an instance of an object.")]
        public void LeavesOutWhatCouldBePersonal(string text, string expected)
        {
            Assert.Equal(expected, CrashReport.Scrub(text));
        }

        [Fact]
        public void DescribesEachExceptionWithoutItsQuotes()
        {
            Exception exception;
            try
            {
                throw new InvalidOperationException("Couldn't save 'Diary'", new FormatException("Bad 'input'"));
            }
            catch (InvalidOperationException e)
            {
                exception = e;
            }

            string report = CrashReport.Describe(exception, new DateTimeOffset(2026, 10, 23, 9, 0, 0, TimeSpan.Zero), "1.2.3", "10.0.26300");

            Assert.StartsWith("FluentNote 1.2.3 on Windows 10.0.26300\n2026-10-23 09:00:00Z", report.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.Contains("System.InvalidOperationException (0x80131509): Couldn't save '…'", report, StringComparison.Ordinal);
            Assert.Contains("System.FormatException (0x80131537): Bad '…'", report, StringComparison.Ordinal);
            Assert.Contains(nameof(DescribesEachExceptionWithoutItsQuotes), report, StringComparison.Ordinal);
            Assert.DoesNotContain("Diary", report, StringComparison.Ordinal);
        }

        [Fact]
        public void TheIssueHasTheReportAndAShortEnoughAddress()
        {
            string report = "FluentNote 1.0 on Windows 10\n2026-10-23\n\nSystem.Exception (0x80131500): boom\n" + new string('x', 20000);
            Uri issue = CrashReport.IssueUri(report);

            Assert.StartsWith("https://github.com/francescomazzella/fluentnote/issues/new?title=Crash%3A%20System.Exception&body=", issue.AbsoluteUri, StringComparison.Ordinal);
            Assert.True(issue.AbsoluteUri.Length <= 7600);
        }
    }
}
