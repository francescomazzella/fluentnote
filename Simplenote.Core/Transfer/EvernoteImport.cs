using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Simplenote.Core.Transfer
{
    /// <summary>
    /// Reads an Evernote export (.enex): each note's title becomes its first line, its text (ENML, Evernote's XHTML) is
    /// turned into Markdown, and its dates and tags are kept. Attachments can't come along, so each is named where it
    /// was. A note is marked as Markdown only when it has formatting that needs it (checkboxes and lists don't).
    /// </summary>
    public static partial class EvernoteImport
    {
        private static readonly XmlReaderSettings _settings = new()
        {
            // The DOCTYPE points at evernote.com, which is never fetched
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
        };

        public static IReadOnlyList<ImportedNote> Read(Stream stream)
        {
            List<ImportedNote> notes = [];
            try
            {
                using XmlReader reader = XmlReader.Create(stream, _settings);
                if (!reader.ReadToFollowing("en-export"))
                {
                    throw new FormatException("It isn't an Evernote export.");
                }

                while (reader.ReadToFollowing("note"))
                {
                    if (XNode.ReadFrom(reader) is XElement note)
                    {
                        notes.Add(ToNote(note));
                    }
                }
            }
            catch (XmlException exception)
            {
                throw new FormatException($"It isn't a readable Evernote export ({exception.Message}).", exception);
            }

            return notes;
        }

        private static ImportedNote ToNote(XElement note)
        {
            string title = note.Element("title")?.Value.Trim() ?? string.Empty;
            Dictionary<string, string> attachments = AttachmentNames(note);
            (string body, bool markdown) = ToMarkdown(note.Element("content")?.Value ?? string.Empty, attachments);

            string content = title.Length == 0 ? body
                : body.Length == 0 ? title
                : body.StartsWith(title, StringComparison.Ordinal) ? body
                : $"{title}\n{body}";

            DateTimeOffset created = Date(note.Element("created")) ?? DateTimeOffset.Now;
            DateTimeOffset updated = Date(note.Element("updated")) ?? created;
            List<string> tags = [.. note.Elements("tag").Select(tag => tag.Value.Trim().Replace(' ', '-')).Where(tag => tag.Length > 0).Distinct()];
            return new ImportedNote(content, created, updated, IsMarkdown: markdown, Tags: tags);
        }

        // Evernote writes dates as 20231023T090000Z
        private static DateTimeOffset? Date(XElement? element)
        {
            return element is not null && DateTimeOffset.TryParseExact(element.Value.Trim(), "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset date) ? date : null;
        }

        // An attachment is placed in the text by the MD5 hash of its data
        private static Dictionary<string, string> AttachmentNames(XElement note)
        {
            Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (XElement resource in note.Elements("resource"))
            {
                string? name = resource.Element("resource-attributes")?.Element("file-name")?.Value;
                string? data = resource.Element("data")?.Value;
                if (string.IsNullOrWhiteSpace(name) || data is null)
                {
                    continue;
                }

                try
                {
                    // MD5 is how Evernote names the attachment in the text, not used for security
#pragma warning disable CA5351
                    names[Convert.ToHexString(MD5.HashData(Convert.FromBase64String(data)))] = name.Trim();
#pragma warning restore CA5351
                }
                catch (FormatException)
                {
                }
            }

            return names;
        }

        /// <summary>ENML as Markdown, and whether it has formatting that only shows as such in Markdown.</summary>
        public static (string Text, bool IsMarkdown) ToMarkdown(string enml, IReadOnlyDictionary<string, string>? attachments = null)
        {
            if (string.IsNullOrWhiteSpace(enml))
            {
                return (string.Empty, false);
            }

            XElement root;
            try
            {
                using XmlReader reader = XmlReader.Create(new StringReader(NamedEntity().Replace(enml, ToCharacterReference)), _settings);
                root = XElement.Load(reader);
            }
            catch (XmlException)
            {
                // Not well-formed: its text without the markup
                return (WebUtility.HtmlDecode(Tag().Replace(enml, " ")).Trim(), false);
            }

            MarkdownWriter writer = new(attachments ?? new Dictionary<string, string>());
            writer.WriteChildren(root);
            return (writer.ToString(), writer.UsedMarkdown);
        }

        // XML knows only five named entities; Evernote's text can have any of HTML's
        private static string ToCharacterReference(Match match)
        {
            string name = match.Groups[1].Value;
            if (name is "amp" or "lt" or "gt" or "quot" or "apos")
            {
                return match.Value;
            }

            string decoded = WebUtility.HtmlDecode(match.Value);
            return decoded == match.Value ? string.Empty : string.Concat(decoded.EnumerateRunes().Select(rune => $"&#{rune.Value};"));
        }

        [GeneratedRegex("&([A-Za-z][A-Za-z0-9]*);")]
        private static partial Regex NamedEntity();

        [GeneratedRegex("<[^>]*>")]
        private static partial Regex Tag();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Whitespace();

        // Writes Markdown a line at a time: blocks start new lines, and a line's prefix (a list marker, a checkbox) is
        // only written once text follows it, so the blocks inside a list item don't break it off its marker.
        private sealed class MarkdownWriter(IReadOnlyDictionary<string, string> attachments)
        {
            private readonly StringBuilder _text = new();
            private readonly Stack<(bool Ordered, int Count)> _lists = new();
            private string _prefix = string.Empty;
            private bool _lineHasText;
            private int _preDepth;

            public bool UsedMarkdown { get; private set; }

            public override string ToString()
            {
                return string.Join('\n', _text.ToString().Split('\n').Select(line => line.TrimEnd())).Trim('\n');
            }

            public void WriteChildren(XElement element)
            {
                foreach (XNode node in element.Nodes())
                {
                    switch (node)
                    {
                        case XText text:
                            WriteText(text.Value);
                            break;
                        case XElement child:
                            WriteElement(child);
                            break;
                        default:
                            break;
                    }
                }
            }

            private void WriteElement(XElement element)
            {
                string name = element.Name.LocalName.ToLowerInvariant();
                switch (name)
                {
                    case "br":
                        Write(string.Empty);
                        _text.Append('\n');
                        _lineHasText = false;
                        break;
                    case "hr":
                        StartLine();
                        Write("---");
                        UsedMarkdown = true;
                        StartLine();
                        break;
                    case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                        StartLine();
                        _prefix += new string('#', name[1] - '0') + " ";
                        UsedMarkdown = true;
                        WriteChildren(element);
                        StartLine();
                        _prefix = string.Empty;
                        break;
                    case "ul" or "ol":
                        StartLine();
                        _lists.Push((name == "ol", 0));
                        WriteChildren(element);
                        _ = _lists.Pop();
                        StartLine();
                        _prefix = string.Empty;
                        break;
                    case "li":
                        StartLine();
                        if (_lists.TryPop(out (bool Ordered, int Count) list))
                        {
                            _lists.Push((list.Ordered, list.Count + 1));
                            _prefix = new string(' ', 2 * (_lists.Count - 1)) + (list.Ordered ? $"{list.Count + 1}. " : "- ");
                        }

                        WriteChildren(element);
                        StartLine();
                        _prefix = string.Empty;
                        break;
                    case "en-todo":
                        string box = (string?)element.Attribute("checked") == "true" ? "- [x] " : "- [ ] ";
                        if (_lineHasText)
                        {
                            Write(box[2..]);
                        }
                        else
                        {
                            // A checkbox in a list item replaces its bullet
                            _prefix = (_prefix.EndsWith("- ", StringComparison.Ordinal) ? _prefix[..^2] : _prefix) + box;
                        }

                        break;
                    case "en-media":
                        string? hash = (string?)element.Attribute("hash");
                        Write(hash is not null && attachments.TryGetValue(hash, out string? file) ? $"[Attachment: {file}]" : "[Attachment]");
                        break;
                    case "en-crypt":
                        Write("[Encrypted text]");
                        break;
                    case "a":
                        string? href = (string?)element.Attribute("href");
                        string label = Whitespace().Replace(element.Value, " ").Trim();
                        if (string.IsNullOrEmpty(href) || label == href)
                        {
                            Write(href ?? label);
                        }
                        else
                        {
                            Write($"[{(label.Length == 0 ? href : label)}]({href})");
                            UsedMarkdown = true;
                        }

                        break;
                    case "b" or "strong":
                        Wrap(element, "**");
                        break;
                    case "i" or "em":
                        Wrap(element, "*");
                        break;
                    case "s" or "strike" or "del":
                        Wrap(element, "~~");
                        break;
                    case "code" when _preDepth == 0:
                        Wrap(element, "`");
                        break;
                    case "pre":
                    case "div" when ((string?)element.Attribute("style"))?.Contains("-en-codeblock", StringComparison.OrdinalIgnoreCase) == true:
                        StartLine();
                        Write("```");
                        StartLine();
                        _preDepth++;
                        WriteChildren(element);
                        _preDepth--;
                        StartLine();
                        Write("```");
                        StartLine();
                        UsedMarkdown = true;
                        break;
                    case "tr":
                        StartLine();
                        List<string> cells = [.. element.Elements().Select(cell => Whitespace().Replace(cell.Value, " ").Trim())];
                        Write($"| {string.Join(" | ", cells)} |");
                        if (IsFirstRow(element))
                        {
                            StartLine();
                            Write($"|{string.Concat(cells.Select(_ => " --- |"))}");
                        }

                        UsedMarkdown = true;
                        StartLine();
                        break;
                    case "div" or "p" or "blockquote" or "table" or "tbody" or "thead" or "section" or "article" or "header" or "footer":
                        StartLine();
                        WriteChildren(element);
                        StartLine();
                        break;
                    default:
                        WriteChildren(element);
                        break;
                }
            }

            private static bool IsFirstRow(XElement row)
            {
                XElement? table = row.Ancestors().FirstOrDefault(ancestor => ancestor.Name.LocalName == "table");
                return table?.Descendants().FirstOrDefault(element => element.Name.LocalName == "tr") == row;
            }

            private void Wrap(XElement element, string marker)
            {
                if (string.IsNullOrWhiteSpace(element.Value))
                {
                    WriteChildren(element);
                    return;
                }

                Write(marker);
                WriteChildren(element);
                _text.Append(marker);
                UsedMarkdown = true;
            }

            private void WriteText(string text)
            {
                if (_preDepth > 0)
                {
                    string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                    for (int index = 0; index < lines.Length; index++)
                    {
                        if (index > 0)
                        {
                            StartLine(force: true);
                        }

                        if (lines[index].Length > 0)
                        {
                            Write(lines[index]);
                        }
                    }

                    return;
                }

                string collapsed = Whitespace().Replace(text.Replace(' ', ' '), " ");
                if (!_lineHasText)
                {
                    collapsed = collapsed.TrimStart();
                }

                if (collapsed.Length > 0)
                {
                    Write(collapsed);
                }
            }

            private void Write(string text)
            {
                if (!_lineHasText)
                {
                    _text.Append(_prefix);
                    _prefix = string.Empty;
                    _lineHasText = true;
                }

                _text.Append(text);
            }

            // Ends the line being written, if anything was; a block with nothing in it adds no line.
            private void StartLine(bool force = false)
            {
                if (_lineHasText || force)
                {
                    _text.Append('\n');
                    _lineHasText = false;
                }
            }
        }
    }
}
