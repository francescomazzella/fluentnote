namespace Simplenote.Core.Models
{
    public abstract record NoteFilter
    {
        public static NoteFilter All { get; } = new AllNotesFilter();
        public static NoteFilter Trash { get; } = new TrashFilter();

        public bool Matches(Note note)
        {
            return this switch
            {
                TrashFilter => note.IsTrashed,
                TagFilter tag => !note.IsTrashed && note.Tags.Contains(tag.Name, StringComparer.OrdinalIgnoreCase),
                _ => !note.IsTrashed,
            };
        }
    }
    public sealed record AllNotesFilter : NoteFilter;
    public sealed record TrashFilter : NoteFilter;
    public sealed record TagFilter(string Name) : NoteFilter;
}
