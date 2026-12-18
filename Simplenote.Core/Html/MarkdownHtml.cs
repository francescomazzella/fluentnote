using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.TaskLists;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Simplenote.Core.Models;
using System.Globalization;
using System.Net;

namespace Simplenote.Core.Html
{
    /// <summary>
    /// How the page is drawn, and the name its task checkboxes are given: they are the one piece of
    /// the page a screen reader reads that the note's own text doesn't supply.
    /// </summary>
    public sealed record MarkdownStyle(double FontSize, double MaxWidth, bool IsDark, string AccentColor, string TaskLabel);

    public static class MarkdownHtml
    {
        /// <summary>Address a task checkbox links to; the number is the position of its "[" in the note.</summary>
        public const string TaskScheme = "simplenote-task";

        public const string PositionAttribute = "data-pos";

        private const double HorizontalPadding = 24;

        // What the other Simplenote apps render: strikethrough, tables, task lists and links.
        private static readonly MarkdownPipeline _standardPipeline = CreatePipeline(extended: false);

        // Adds ==highlight==, ~sub~, ^sup^, ++underline++, footnotes and lettered/roman lists.
        private static readonly MarkdownPipeline _extendedPipeline = CreatePipeline(extended: true);

        /// <summary>The note as a page; text matching <paramref name="searchTerms"/> is marked as a search match.</summary>
        public static string Render(string markdown, MarkdownStyle style, bool extended, IReadOnlyList<string>? searchTerms = null)
        {
            SearchQuery? search = searchTerms is { Count: > 0 } ? new SearchQuery(searchTerms, []) : null;
            return Page(RenderBody(markdown, extended ? _extendedPipeline : _standardPipeline, search, style.TaskLabel), style);
        }

        /// <summary>The Markdown as HTML without a page around it, for other apps to paste.</summary>
        public static string Fragment(string markdown, bool extended)
        {
            return Markdown.ToHtml(markdown, extended ? _extendedPipeline : _standardPipeline);
        }

        private static string Page(string body, MarkdownStyle style)
        {
            string maxWidth = double.IsFinite(style.MaxWidth)
                ? string.Create(CultureInfo.InvariantCulture, $"{style.MaxWidth - (2 * HorizontalPadding)}px")
                : "none";

            (string text, string secondary, string subtle, string border) = style.IsDark ?
                ("#FFFFFF", "rgba(255, 255, 255, 0.8)", "rgba(255, 255, 255, 0.1)", "rgba(255, 255, 255, 0.1)") :
                ("rgba(0, 0, 0, 0.9)", "rgba(0, 0, 0, 0.6)", "rgba(0, 0, 0, 0.1)", "rgba(0, 0, 0, 0.1)");

            return string.Create(CultureInfo.InvariantCulture, $$"""
<!DOCTYPE html>
<html>
<head>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src https: data:">
<style>
:root { color-scheme: {{(style.IsDark ? "dark" : "light")}}; }
html, body { margin: 0; background: transparent; }
body { font-family: "Segoe UI Variable Text", "Segoe UI", sans-serif; font-size: {{style.FontSize}}px; line-height: 1.5; color: {{text}}; padding: 8px {{HorizontalPadding}}px 24px; overflow-wrap: anywhere; }
main { max-width: {{maxWidth}}; margin: 0 auto; }
main > :first-child { margin-top: 0; }
a { color: {{style.AccentColor}}; }
h1, h2, h3, h4, h5, h6 { line-height: 1.25; margin: 1em 0 0.5em; font-weight: 600; }
h1 { font-size: 1.75em; } h2 { font-size: 1.4em; } h3 { font-size: 1.2em; }
p, ul, ol, pre, table, blockquote { margin: 0 0 0.75em; }
code, pre { font-family: "Cascadia Mono", Consolas, monospace; font-size: 0.9em; background: {{subtle}}; border-radius: 4px; }
code { padding: 0.1em 0.3em; }
pre { padding: 0.75em 1em; overflow-x: auto; }
pre code { padding: 0; background: none; }
blockquote { margin-left: 0; padding-left: 1em; border-left: 3px solid {{border}}; color: {{secondary}}; }
table { border-collapse: collapse; }
th, td { border: 1px solid {{border}}; padding: 0.3em 0.6em; }
hr { border: none; border-top: 1px solid {{border}}; }
img { max-width: 100%; }
ul.contains-task-list { list-style: none; padding-left: 1.4em; }
a.task { display: inline-block; box-sizing: border-box; width: 1em; height: 1em; margin: 0 0.45em 0 -1.4em; vertical-align: -0.15em; border: 1.5px solid {{secondary}}; border-radius: 3px; text-decoration: none; scroll-margin-top: 4em; }
a.task[aria-checked="true"] { background: {{style.AccentColor}}; border-color: {{style.AccentColor}}; }
a.task[aria-checked="true"]::after { content: "✓"; display: block; color: {{(style.IsDark ? "#000000" : "#FFFFFF")}}; font-size: 0.8em; line-height: 1.2em; text-align: center; }
mark { background: rgba(255, 215, 0, 0.4); color: inherit; }
mark mark.search { background: rgba(255, 215, 0, 0.8); }
ins { text-decoration: underline; }
.footnotes { font-size: 0.9em; color: {{secondary}}; }
</style>
</head>
<body><main>
{{body}}
</main></body>
</html>
""");
        }

        private static MarkdownPipeline CreatePipeline(bool extended)
        {
            MarkdownPipelineBuilder builder = new MarkdownPipelineBuilder()
                .UsePipeTables()
                .UseTaskLists()
                .UseEmphasisExtras(extended ? EmphasisExtraOptions.Default : EmphasisExtraOptions.Strikethrough)
                .UseAutoLinks()
                .UseAutoIdentifiers();

            if (extended)
            {
                builder = builder.UseFootnotes().UseListExtras();
            }

            return builder
                .UseSoftlineBreakAsHardlineBreak()
                .DisableHtml()
                .Build();
        }

        private static string RenderBody(string markdown, MarkdownPipeline pipeline, SearchQuery? search, string taskLabel)
        {
            MarkdownDocument document = Markdown.Parse(markdown, pipeline);

            // Each block says where it starts in the Markdown, so the preview can scroll to the part shown in the editor.
            foreach (Block block in document.Descendants<Block>())
            {
                block.GetAttributes().AddProperty(PositionAttribute, block.Span.Start.ToString(CultureInfo.InvariantCulture));
            }

            // Scripts are off in the preview, so a web link shows its address on hover through its title. Other links
            // (to notes) get no title: the WebView shows it as a XAML tooltip, and opening the note replaces the
            // page under it, which crashes the app when the tooltip is showing.
            foreach (Inline link in document.Descendants<Inline>())
            {
                switch (link)
                {
                    case LinkInline { IsImage: false } inline when !IsWebLink(inline.Url):
                        inline.Title = null;
                        break;
                    case LinkInline { IsImage: false, Url: { } url } inline when string.IsNullOrWhiteSpace(inline.Title):
                        link.GetAttributes().AddProperty("title", url);
                        break;
                    case AutolinkInline auto when IsWebLink(auto.Url) || auto.IsEmail:
                        link.GetAttributes().AddProperty("title", auto.Url);
                        break;
                }
            }

            using StringWriter writer = new(CultureInfo.InvariantCulture);
            HtmlRenderer renderer = new(writer);
            pipeline.Setup(renderer);
            renderer.ObjectRenderers.Replace<HtmlTaskListRenderer>(new ClickableTaskListRenderer(taskLabel));
            if (search is not null)
            {
                renderer.ObjectRenderers.Replace<LiteralInlineRenderer>(new SearchLiteralRenderer(search));
            }

            renderer.Render(document);
            writer.Flush();
            return writer.ToString();
        }

        private static bool IsWebLink(string? url)
        {
            return url is not null && (url.StartsWith("http:", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https:", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase));
        }

        // Matches are found in each piece of text on its own, so one split by formatting ("**ca**fe") isn't marked.
        private sealed class SearchLiteralRenderer(SearchQuery search) : HtmlObjectRenderer<LiteralInline>
        {
            protected override void Write(HtmlRenderer renderer, LiteralInline obj)
            {
                // Off inside an attribute, such as an image's alt text
                if (!renderer.EnableHtmlForInline)
                {
                    _ = renderer.EnableHtmlEscape ? renderer.WriteEscape(ref obj.Content) : renderer.Write(ref obj.Content);
                    return;
                }

                string text = obj.Content.ToString();
                int position = 0;
                foreach ((int start, int length) in search.FindMatches(text))
                {
                    _ = renderer.WriteEscape(text[position..start]).Write("<mark class=\"search\">")
                        .WriteEscape(text.Substring(start, length)).Write("</mark>");
                    position = start + length;
                }

                _ = renderer.WriteEscape(text[position..]);
            }
        }

        private sealed class ClickableTaskListRenderer(string label) : HtmlObjectRenderer<TaskList>
        {
            private readonly string _label = WebUtility.HtmlEncode(label);

            protected override void Write(HtmlRenderer renderer, TaskList obj)
            {
                int position = obj.Span.Start;
                renderer.Write(string.Create(CultureInfo.InvariantCulture,
                    $"""<a class="task" id="task-{position}" href="{TaskScheme}:{position}" role="checkbox" aria-checked="{(obj.Checked ? "true" : "false")}" aria-label="{_label}"></a>"""));
            }
        }
    }
}
