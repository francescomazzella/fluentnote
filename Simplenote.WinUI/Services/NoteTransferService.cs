using Simplenote.Core.Models;
using Simplenote.Core.Transfer;
using Simplenote.Sync.Models;

namespace Simplenote.WinUI.Services
{
    public sealed class NoteTransferService(INoteRepository repository, ITagRepository tagRepository)
    {
        public async Task ExportAsync(string path)
        {
            IReadOnlyList<Note> notes = repository.GetAll();
            await Task.Run(() =>
            {
                using FileStream file = File.Create(path);
                NoteExport.WriteZip(notes, file);
            });
        }

        public static Task<ImportBatch> ReadAsync(IReadOnlyList<string> paths)
        {
            return Task.Run(() => NoteImport.ReadFiles(paths));
        }

        /// <summary>Adds the notes as new ones, which sync then sends; their tags take the case of tags already used.</summary>
        public void Import(IReadOnlyList<ImportedNote> imported, bool markdown)
        {
            Dictionary<string, string> tagNames = new(StringComparer.Ordinal);
            foreach (NoteTag tag in tagRepository.GetAll())
            {
                tagNames.TryAdd(tag.Key, tag.Name);
            }

            foreach (Note note in repository.GetAll())
            {
                foreach (string tag in note.Tags)
                {
                    tagNames.TryAdd(TagKey.Of(tag), tag);
                }
            }

            List<NoteTag> newTags = [];
            List<Note> notes = [];
            foreach (ImportedNote note in imported)
            {
                List<string> tags = [];
                foreach (string tag in note.Tags)
                {
                    string key = TagKey.Of(tag);
                    if (!tagNames.TryGetValue(key, out string? name))
                    {
                        name = tag;
                        tagNames[key] = name;
                        newTags.Add(new NoteTag(key, name));
                    }

                    if (!tags.Contains(name))
                    {
                        tags.Add(name);
                    }
                }

                notes.Add(new Note(
                    Id: Guid.NewGuid().ToString("N"),
                    Content: note.Content,
                    CreatedAt: note.CreatedAt,
                    ModifiedAt: note.ModifiedAt,
                    IsPinned: note.IsPinned,
                    IsTrashed: note.IsTrashed,
                    IsMarkdown: note.IsMarkdown || markdown,
                    Tags: tags));
            }

            if (newTags.Count > 0)
            {
                tagRepository.SaveAll(newTags);
            }

            repository.SaveAll(notes);
        }
    }
}
