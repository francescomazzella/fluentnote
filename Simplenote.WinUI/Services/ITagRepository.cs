using Simplenote.Core.Models;

namespace Simplenote.WinUI.Services
{
    public interface ITagRepository
    {
        event EventHandler? Changed;

        /// <summary>Raised for changes made on this device, not by sync.</summary>
        event EventHandler<NoteTag>? Saved;

        /// <summary>Raised for deletions made on this device, with the tag's key.</summary>
        event EventHandler<string>? Deleted;

        IReadOnlyList<NoteTag> GetAll();

        /// <summary>Tags deleted here whose removal the server hasn't confirmed yet.</summary>
        IReadOnlyList<NoteTag> GetDeleted();

        NoteTag? Find(string key);

        void Save(NoteTag tag);

        /// <summary>Saves several tags with a single <see cref="Changed"/>, e.g. a new order.</summary>
        void SaveAll(IReadOnlyList<NoteTag> tags);

        void Delete(string key);

        /// <summary>Stores tags from the server. A tag deleted here stays deleted.</summary>
        void Upsert(IReadOnlyList<NoteTag> tags);

        void Remove(IReadOnlyList<string> keys);

        void Clear();
    }
}
