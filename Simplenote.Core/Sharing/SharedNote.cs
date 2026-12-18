using Simplenote.Core.Html;

namespace Simplenote.Core.Sharing
{
    /// <summary>A note made from what another app shared.</summary>
    public sealed record SharedNote(string Content, bool IsMarkdown)
    {
        /// <summary>The note for the shared content, or null if there's nothing in it to keep.</summary>
        public static SharedNote? From(string? title, string? text, string? html, Uri? link)
        {
            string? markdown = string.IsNullOrWhiteSpace(html) ? null : HtmlToMarkdown.Convert(html);
            string body = Clean(markdown ?? text);
            if (link is not null && !body.Contains(link.OriginalString, StringComparison.OrdinalIgnoreCase))
            {
                body = body.Length > 0 ? $"{body}\n\n{link.OriginalString}" : link.OriginalString;
            }

            string heading = Clean(title).ReplaceLineEndings(" ");
            if (heading.Length > 0 && !body.StartsWith(heading, StringComparison.OrdinalIgnoreCase))
            {
                body = body.Length > 0 ? $"{heading}\n\n{body}" : heading;
            }

            return body.Length > 0 ? new SharedNote(body, markdown is not null) : null;
        }

        private static string Clean(string? text)
        {
            return text?.ReplaceLineEndings("\n").Trim() ?? string.Empty;
        }
    }
}
