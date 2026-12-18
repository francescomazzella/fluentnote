using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Simplenote.Core.Transfer
{
    public sealed record ImportedNote(
        string Content,
        DateTimeOffset CreatedAt,
        DateTimeOffset ModifiedAt,
        bool IsPinned = false,
        bool IsTrashed = false,
        bool IsMarkdown = false,
        IReadOnlyList<string>? Tags = null)
    {
        public IReadOnlyList<string> Tags { get; init; } = Tags ?? [];
    }

    public sealed record ImportBatch(IReadOnlyList<ImportedNote> Notes, IReadOnlyList<string> Problems);

    /// <summary>
    /// Reads notes to import, as the other Simplenote apps do: a Simplenote export (its zip, or its notes.json), an
    /// Evernote export (see <see cref="EvernoteImport"/>), and text or Markdown files, each a note titled by its file
    /// name unless its text already starts with it. Line breaks become "\n": the export writes "\r\n".
    /// </summary>
    public static class NoteImport
    {
        public static ImportBatch ReadFiles(IEnumerable<string> paths)
        {
            List<ImportedNote> notes = [];
            List<string> problems = [];
            foreach (string path in paths)
            {
                string name = Path.GetFileName(path);
                try
                {
                    switch (Path.GetExtension(path).ToLowerInvariant())
                    {
                        case ".zip":
                            using (FileStream zip = File.OpenRead(path))
                            {
                                notes.AddRange(FromSimplenoteZip(zip));
                            }
                            break;
                        case ".json":
                            notes.AddRange(FromSimplenoteJson(File.ReadAllText(path)));
                            break;
                        case ".enex":
                            using (FileStream enex = File.OpenRead(path))
                            {
                                notes.AddRange(EvernoteImport.Read(enex));
                            }
                            break;
                        case ".txt" or ".md":
                            notes.Add(FromTextFile(name, File.ReadAllText(path), File.GetLastWriteTime(path)));
                            break;
                        default:
                            problems.Add($"{name}: only .zip, .json, .enex, .txt and .md files can be imported.");
                            break;
                    }
                }
                catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    problems.Add($"{name}: {exception.Message}");
                }
            }

            return new ImportBatch(notes, problems);
        }

        public static IReadOnlyList<ImportedNote> FromSimplenoteZip(Stream stream)
        {
            using ZipArchive zip = new(stream, ZipArchiveMode.Read);
            ZipArchiveEntry entry = zip.Entries.FirstOrDefault(entry => string.Equals(entry.FullName, NoteExport.JsonPath, StringComparison.OrdinalIgnoreCase))
                ?? throw new FormatException($"There's no {NoteExport.JsonPath} in it, so it isn't a Simplenote export.");
            using StreamReader reader = new(entry.Open(), Encoding.UTF8);
            return FromSimplenoteJson(reader.ReadToEnd());
        }

        public static IReadOnlyList<ImportedNote> FromSimplenoteJson(string json)
        {
            JsonNode? root;
            try
            {
                root = JsonNode.Parse(json);
            }
            catch (JsonException)
            {
                throw new FormatException("It isn't valid JSON.");
            }

            if (root is not JsonObject { } export || export["activeNotes"] is not JsonArray active)
            {
                throw new FormatException("It isn't a Simplenote export: it has no list of notes.");
            }

            List<ImportedNote> notes = [.. active.OfType<JsonObject>().Select(note => FromJson(note, trashed: false))];
            if (export["trashedNotes"] is JsonArray trashed)
            {
                notes.AddRange(trashed.OfType<JsonObject>().Select(note => FromJson(note, trashed: true)));
            }

            return notes;
        }

        public static ImportedNote FromTextFile(string fileName, string text, DateTimeOffset modified)
        {
            string title = Path.GetFileNameWithoutExtension(fileName);
            string content = ToLf(text);
            if (!content.StartsWith(title, StringComparison.Ordinal))
            {
                content = $"{title}\n\n{content}";
            }

            return new ImportedNote(content, modified, modified);
        }

        /// <summary>A tag's name as the other apps import it: without spaces, line breaks or commas.</summary>
        public static string CleanTag(string tag)
        {
            return string.Concat(tag.Where(c => !char.IsWhiteSpace(c) && c != ','));
        }

        private static ImportedNote FromJson(JsonObject note, bool trashed)
        {
            DateTimeOffset? created = ReadDate(note["creationDate"]);
            DateTimeOffset? modified = ReadDate(note["lastModified"]) ?? ReadDate(note["modificationDate"]);
            DateTimeOffset now = DateTimeOffset.Now;
            List<string> tags = note["tags"] is JsonArray array
                ? [.. array.Select(tag => tag is JsonValue value && value.TryGetValue(out string? name) ? CleanTag(name) : string.Empty)
                    .Where(tag => tag.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)]
                : [];

            return new ImportedNote(
                Content: note["content"] is JsonValue content && content.TryGetValue(out string? text) ? ToLf(text) : string.Empty,
                CreatedAt: created ?? modified ?? now,
                ModifiedAt: modified ?? created ?? now,
                IsPinned: IsTrue(note["pinned"]),
                IsTrashed: trashed,
                IsMarkdown: IsTrue(note["markdown"]),
                Tags: tags);
        }

        // An ISO date as the export writes it, or seconds since 1970 as notes are stored.
        private static DateTimeOffset? ReadDate(JsonNode? node)
        {
            if (node is not JsonValue value)
            {
                return null;
            }

            if (value.TryGetValue(out string? text))
            {
                return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date)
                    ? date.ToLocalTime()
                    : null;
            }

            return value.TryGetValue(out double seconds) && seconds is > 0 and < 253402300799
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000)).ToLocalTime()
                : null;
        }

        private static bool IsTrue(JsonNode? node)
        {
            return node is JsonValue value && value.TryGetValue(out bool flag) && flag;
        }

        private static string ToLf(string text)
        {
            return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        }
    }
}
