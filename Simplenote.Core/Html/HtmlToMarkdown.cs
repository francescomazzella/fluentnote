using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Simplenote.Core.Html
{
    /// <summary>Copied web content as Markdown, for pasting into a Markdown note.</summary>
    public static partial class HtmlToMarkdown
    {
        /// <summary>The Markdown, or null when the HTML has no formatting worth keeping over its plain text.</summary>
        public static string? Convert(string html)
        {
            IElement? body = new HtmlParser().ParseDocument(html).Body;

            // Code copied from an editor is laid out with styles; taken as formatting, its colors and spaces would break it.
            if (body is null || body.QuerySelectorAll("[style]").Any(element => PreformattedStyle().IsMatch(Style(element))))
            {
                return null;
            }

            Writer writer = new();
            string markdown = Join(writer.Blocks(body)).Trim('\n');
            return writer.HasFormatting && markdown.Length > 0 ? markdown : null;
        }

        private static string Style(IElement element)
        {
            return element.GetAttribute("style") ?? string.Empty;
        }

        private static string Join(IReadOnlyList<MarkdownBlock> blocks)
        {
            return string.Join("\n\n", blocks.Select(block => block.Text));
        }

        [GeneratedRegex(@"white-space:\s*pre", RegexOptions.IgnoreCase)]
        private static partial Regex PreformattedStyle();

        [GeneratedRegex(@"font-weight:\s*(?:bold|[6-9]00)", RegexOptions.IgnoreCase)]
        private static partial Regex BoldStyle();

        [GeneratedRegex(@"font-weight:\s*(?:normal|[1-5]00)", RegexOptions.IgnoreCase)]
        private static partial Regex NotBoldStyle();

        [GeneratedRegex(@"font-style:\s*italic", RegexOptions.IgnoreCase)]
        private static partial Regex ItalicStyle();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Whitespace();

        [GeneratedRegex(@" *\n *")]
        private static partial Regex SpacesAroundBreak();

        [GeneratedRegex(@"[\\*`]|(?<![\p{L}\p{N}])_|_(?![\p{L}\p{N}])")]
        private static partial Regex SpecialCharacter();

        // What would make a paragraph a heading, a quote or a list
        [GeneratedRegex(@"^(?:(?<number>\d{1,9})(?=[.)] )|(?=#{1,6} |>|[-+] ))", RegexOptions.Multiline)]
        private static partial Regex BlockMarker();

        private readonly record struct MarkdownBlock(string Text, bool IsList = false);

        private sealed class Writer
        {
            public bool HasFormatting { get; private set; }

            public List<MarkdownBlock> Blocks(IElement parent)
            {
                List<MarkdownBlock> blocks = [];
                StringBuilder inline = new();

                void endParagraph()
                {
                    string text = Tidy(inline.ToString());
                    inline.Clear();
                    if (text.Length > 0)
                    {
                        blocks.Add(new MarkdownBlock(BlockMarker().Replace(text, @"${number}\")));
                    }
                }

                foreach (INode node in parent.ChildNodes)
                {
                    if (node is IElement element && IsBlock(element))
                    {
                        endParagraph();
                        AddBlock(blocks, element);
                    }
                    else
                    {
                        inline.Append(Inline(node));
                    }
                }

                endParagraph();
                return blocks;
            }

            // Google Docs wraps everything it copies in a <b>, so an inline element with blocks in it counts as one.
            private static bool IsBlock(IElement element)
            {
                return element.LocalName is "p" or "div" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "ul" or "ol" or "li" or "pre"
                    or "blockquote" or "table" or "hr" or "section" or "article" or "main" or "header" or "footer" or "aside" or "nav"
                    or "figure" or "figcaption" or "details" or "summary" or "dl" or "dt" or "dd" or "address" or "form" or "fieldset"
                    || element.Children.Any(IsBlock);
            }

            private void AddBlock(List<MarkdownBlock> blocks, IElement element)
            {
                switch (element.LocalName)
                {
                    case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                        string heading = OneLine(Children(element));
                        if (heading.Length > 0)
                        {
                            HasFormatting = true;
                            blocks.Add(new MarkdownBlock($"{new string('#', element.LocalName[1] - '0')} {heading}"));
                        }

                        break;
                    case "ul" or "ol":
                        string list = List(element);
                        if (list.Length > 0)
                        {
                            HasFormatting = true;
                            blocks.Add(new MarkdownBlock(list, IsList: true));
                        }

                        break;
                    case "pre":
                        HasFormatting = true;
                        string code = element.TextContent.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n');
                        string fence = code.Contains("```", StringComparison.Ordinal) ? "~~~~" : "```";
                        blocks.Add(new MarkdownBlock($"{fence}\n{code}\n{fence}"));
                        break;
                    case "blockquote":
                        string quote = Join(Blocks(element));
                        if (quote.Length > 0)
                        {
                            HasFormatting = true;
                            blocks.Add(new MarkdownBlock(string.Join('\n', quote.Split('\n').Select(line => line.Length == 0 ? ">" : $"> {line}"))));
                        }

                        break;
                    case "table":
                        AddTable(blocks, element);
                        break;
                    case "hr":
                        HasFormatting = true;
                        blocks.Add(new MarkdownBlock("---"));
                        break;
                    default:
                        blocks.AddRange(Blocks(element));
                        break;
                }
            }

            private string List(IElement list)
            {
                bool ordered = list.LocalName == "ol";
                int number = int.TryParse(list.GetAttribute("start"), NumberStyles.None, CultureInfo.InvariantCulture, out int start) ? start : 1;
                List<string> lines = [];
                foreach (IElement child in list.Children)
                {
                    string marker = ordered ? string.Create(CultureInfo.InvariantCulture, $"{number}. ") : "- ";

                    // Word and Google Docs put a nested list beside the item it belongs to rather than inside it.
                    if (child.LocalName is "ul" or "ol")
                    {
                        string nested = List(child);
                        if (nested.Length > 0)
                        {
                            lines.Add(Indent(nested, marker.Length));
                        }

                        continue;
                    }

                    StringBuilder item = new();
                    foreach (MarkdownBlock block in Blocks(child))
                    {
                        item.Append(item.Length == 0 ? string.Empty : block.IsList ? "\n" : "\n\n").Append(block.Text);
                    }

                    if (item.Length > 0)
                    {
                        lines.Add(marker + Indent(item.ToString(), marker.Length).TrimStart());
                        number++;
                    }
                }

                return string.Join('\n', lines);
            }

            private static string Indent(string text, int width)
            {
                string spaces = new(' ', width);
                return string.Join('\n', text.Split('\n').Select(line => line.Length == 0 ? line : spaces + line));
            }

            private void AddTable(List<MarkdownBlock> blocks, IElement table)
            {
                List<List<string>> rows = [.. table.QuerySelectorAll("tr")
                    .Where(row => row.Closest("table") == table)
                    .Select(row => row.Children.Select(cell => OneLine(Children(cell)).Replace("|", @"\|", StringComparison.Ordinal)).ToList())
                    .Where(row => row.Count > 0)];
                int columns = rows.Count == 0 ? 0 : rows.Max(row => row.Count);

                // One column is a page laid out with a table, or a single cell copied from a spreadsheet.
                if (columns < 2 || table.QuerySelector("table") is not null)
                {
                    foreach (IElement cell in table.QuerySelectorAll("td, th").Where(cell => cell.Closest("table") == table))
                    {
                        blocks.AddRange(Blocks(cell));
                    }

                    return;
                }

                HasFormatting = true;
                List<string> lines = [.. rows.Select(row => $"| {string.Join(" | ", row.Concat(Enumerable.Repeat(string.Empty, columns - row.Count)))} |")];
                lines.Insert(1, $"|{string.Concat(Enumerable.Repeat(" --- |", columns))}");
                blocks.Add(new MarkdownBlock(string.Join('\n', lines)));
            }

            private string Children(INode parent)
            {
                return string.Concat(parent.ChildNodes.Select(Inline));
            }

            private string Inline(INode node)
            {
                if (node is IText text)
                {
                    return SpecialCharacter().Replace(Whitespace().Replace(text.Data, " "), @"\$0");
                }

                if (node is not IElement element)
                {
                    return string.Empty;
                }

                switch (element.LocalName)
                {
                    case "script" or "style" or "template" or "noscript" or "title" or "meta" or "link" or "button" or "svg":
                        return string.Empty;
                    case "br":
                        return "\n";
                    case "code" or "kbd" or "samp" or "tt":
                        string code = Whitespace().Replace(element.TextContent, " ");
                        HasFormatting |= code.Trim().Length > 0;
                        return Wrap(code, code.Contains('`') ? "``" : "`");
                    case "img":
                        return Image(element);
                    case "input" when element.GetAttribute("type") == "checkbox":
                        return element.HasAttribute("checked") ? "[x] " : "[ ] ";
                    case "a":
                        return Link(element);
                    default:
                        break;
                }

                string style = Style(element);
                string inner = Children(element);
                if (element.LocalName is "del" or "s" or "strike")
                {
                    inner = Format(inner, "~~");
                }

                if (element.LocalName is "i" or "em" || ItalicStyle().IsMatch(style))
                {
                    inner = Format(inner, "*");
                }

                return (element.LocalName is "b" or "strong" && !NotBoldStyle().IsMatch(style)) || BoldStyle().IsMatch(style)
                    ? Format(inner, "**")
                    : inner;
            }

            private string Image(IElement image)
            {
                string? source = image.GetAttribute("src");
                if (!IsWebAddress(source))
                {
                    return string.Empty;
                }

                HasFormatting = true;
                return $"![{OneLine(image.GetAttribute("alt") ?? string.Empty)}]({Address(source!)})";
            }

            private string Link(IElement link)
            {
                string label = OneLine(Children(link));
                string? address = link.GetAttribute("href");
                bool opens = IsWebAddress(address) || address?.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) == true
                    || address?.StartsWith(Models.NoteLinks.Prefix, StringComparison.Ordinal) == true;
                if (!opens || label.Length == 0)
                {
                    return label;
                }

                HasFormatting = true;
                return link.TextContent.Trim() == address ? address! : $"[{label}]({Address(address!)})";
            }

            private static bool IsWebAddress(string? address)
            {
                return address is not null && (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || address.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
            }

            private static string Address(string address)
            {
                return address.Replace(" ", "%20", StringComparison.Ordinal).Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal);
            }

            private string Format(string text, string marker)
            {
                // Already so, from an element around or inside this one
                if (string.IsNullOrWhiteSpace(text) || text.Contains('\n') || (text.StartsWith(marker, StringComparison.Ordinal) && marker.Length > 1))
                {
                    return text;
                }

                HasFormatting = true;
                return Wrap(text, marker);
            }

            // Markdown's markers only work against the text itself, so spaces at the ends go outside them.
            private static string Wrap(string text, string marker)
            {
                string trimmed = text.Trim();
                if (trimmed.Length == 0)
                {
                    return text;
                }

                int start = text.IndexOf(trimmed, StringComparison.Ordinal);
                return $"{text[..start]}{marker}{trimmed}{marker}{text[(start + trimmed.Length)..]}";
            }

            private static string OneLine(string text)
            {
                return Whitespace().Replace(text, " ").Trim();
            }

            private static string Tidy(string text)
            {
                return SpacesAroundBreak().Replace(RepeatedSpaces().Replace(text, " "), "\n").Trim();
            }
        }

        [GeneratedRegex(" {2,}")]
        private static partial Regex RepeatedSpaces();
    }
}
