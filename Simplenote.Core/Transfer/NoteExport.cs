using Simplenote.Core.Models;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Simplenote.Core.Transfer
{
    /// <summary>
    /// All notes as a zip, as the other Simplenote apps export them: <c>source/notes.json</c>, which they import, and
    /// a text file for each note (trashed ones under <c>trash/</c>) named after its first line, with its tags at the end.
    /// </summary>
    public static partial class NoteExport
    {
        public const string JsonPath = "source/notes.json";

        private const int FileNameLength = 40;
        private const int TagLineLength = 75;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static void WriteZip(IReadOnlyList<Note> notes, Stream output)
        {
            using ZipArchive zip = new(output, ZipArchiveMode.Create, leaveOpen: true);
            WriteEntry(zip, JsonPath, ToJson(notes), DateTimeOffset.Now);
            WriteTextFiles(zip, Ordered(notes, trashed: false), folder: string.Empty);
            WriteTextFiles(zip, Ordered(notes, trashed: true), folder: "trash/");
        }

        public static string ToJson(IReadOnlyList<Note> notes)
        {
            JsonObject root = new()
            {
                ["activeNotes"] = new JsonArray([.. Ordered(notes, trashed: false).Select(ToJson)]),
                ["trashedNotes"] = new JsonArray([.. Ordered(notes, trashed: true).Select(ToJson)]),
            };
            return ToCrLf(root.ToJsonString(_jsonOptions));
        }

        /// <summary>The note's text file name (without ".txt"): its first line that has any text left once characters
        /// files can't have are taken out, cut to 40 characters.</summary>
        public static string FileName(string content)
        {
            foreach (string line in content.Split('\n'))
            {
                string name = Sanitize(line.Trim());
                if (name.Length > FileNameLength)
                {
                    name = Sanitize(name[..(char.IsHighSurrogate(name[FileNameLength - 1]) ? FileNameLength - 1 : FileNameLength)]);
                }

                if (name.Length > 0)
                {
                    return name;
                }
            }

            return "untitled";
        }

        /// <summary>The note's text with its tags (collaborators left out) listed at the end, as in its text file.</summary>
        public static string TextWithTags(Note note)
        {
            string text = ToCrLf(note.Content);
            List<string> tags = [.. SortedTags(note).Where(tag => !TagNames.IsEmail(tag))];
            if (tags.Count == 0)
            {
                return text;
            }

            List<string> lines = [];
            string line = string.Empty;
            foreach (string tag in tags)
            {
                if (line.Length > 0 && line.Length + tag.Length > TagLineLength)
                {
                    lines.Add(line);
                    line = tag;
                }
                else
                {
                    line = line.Length == 0 ? tag : $"{line}, {tag}";
                }
            }

            lines.Add(line);
            return $"{text}\r\n\r\nTags:\r\n  {string.Join("\r\n  ", lines)}";
        }

        private static IEnumerable<Note> Ordered(IReadOnlyList<Note> notes, bool trashed)
        {
            return notes.Where(note => note.IsTrashed == trashed).OrderByDescending(note => note.ModifiedAt);
        }

        private static JsonObject ToJson(Note note)
        {
            JsonObject json = new()
            {
                ["id"] = note.Id,
                ["content"] = ToCrLf(note.Content),
                ["creationDate"] = IsoDate(note.CreatedAt),
                ["lastModified"] = IsoDate(note.ModifiedAt),
            };

            if (note.IsPinned)
            {
                json["pinned"] = true;
            }

            if (note.IsMarkdown)
            {
                json["markdown"] = true;
            }

            List<string> tags = SortedTags(note);
            if (tags.Where(tag => !TagNames.IsEmail(tag)).ToList() is { Count: > 0 } plain)
            {
                json["tags"] = new JsonArray([.. plain.Select(tag => JsonValue.Create(tag))]);
            }

            if (tags.Where(TagNames.IsEmail).ToList() is { Count: > 0 } emails)
            {
                json["collaboratorEmails"] = new JsonArray([.. emails.Select(tag => JsonValue.Create(tag))]);
            }

            return json;
        }

        private static List<string> SortedTags(Note note)
        {
            return [.. note.Tags.OrderBy(tag => tag.ToLower(CultureInfo.InvariantCulture), StringComparer.Ordinal)];
        }

        private static void WriteTextFiles(ZipArchive zip, IEnumerable<Note> notes, string folder)
        {
            // Compared ignoring case, since Windows would put "Todo" and "todo" in the same file when unzipping.
            Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
            foreach (Note note in notes)
            {
                string name = FileName(note.Content);
                int count = counts.GetValueOrDefault(name);
                counts[name] = count + 1;
                string unique = count > 0 ? $"{name} ({count})" : name;
                WriteEntry(zip, $"{folder}{unique}.txt", TextWithTags(note), note.ModifiedAt);
            }
        }

        private static void WriteEntry(ZipArchive zip, string path, string text, DateTimeOffset modified)
        {
            ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);
            // Zip dates run from 1980 to 2107.
            entry.LastWriteTime = modified.Year < 1980 ? new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero)
                : modified.Year > 2107 ? new DateTimeOffset(2107, 12, 31, 0, 0, 0, TimeSpan.Zero)
                : modified;
            using Stream stream = entry.Open();
            byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
            stream.Write(bytes);
        }

        private static string IsoDate(DateTimeOffset date)
        {
            return date.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        private static string ToCrLf(string text)
        {
            return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
        }

        // As the sanitize-filename package the other apps use: no characters Windows forbids, no control characters,
        // no reserved device names, and no dots or spaces at the end.
        private static string Sanitize(string name)
        {
            name = ForbiddenCharacters().Replace(name, string.Empty);
            name = TrailingDotsAndSpaces().Replace(name, string.Empty);
            return ReservedName().IsMatch(name) ? string.Empty : name;
        }

        [GeneratedRegex(@"[/\?<>\\:\*\|""\x00-\x1f\x80-\x9f]")]
        private static partial Regex ForbiddenCharacters();

        [GeneratedRegex(@"[\. ]+$")]
        private static partial Regex TrailingDotsAndSpaces();

        [GeneratedRegex(@"^(\.+|(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?)$", RegexOptions.IgnoreCase)]
        private static partial Regex ReservedName();
    }
}
