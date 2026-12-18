using Simplenote.Core.Models;

namespace Simplenote.WinUI.Services
{
    public interface INoteRepository
    {
        event EventHandler? Changed;
        event EventHandler<Note>? Saved;

        /// <summary>Raised when this device deletes notes forever, with their ids.</summary>
        event EventHandler<IReadOnlyList<string>>? Purged;

        /// <summary>
        /// True when the notes were saved before publishing was supported, so whether each is published has to be
        /// read from what the server last sent before any is sent back (or they'd all be unpublished).
        /// </summary>
        bool LacksPublishState { get; }

        void MarkPublishStateKnown();

        /// <summary>The notes changed on another device since they were last opened here (shown with a dot).</summary>
        IReadOnlyList<string> GetRemotelyChanged();

        void SetRemotelyChanged(string id, bool changed);

        IReadOnlyList<Note> GetAll();

        Note Create();

        void Save(Note note);

        /// <summary>Saves several notes made on this device (an import) with a single <see cref="Changed"/>.</summary>
        void SaveAll(IReadOnlyList<Note> notes);

        void Upsert(IReadOnlyList<Note> notes);

        /// <summary>Forgets notes the server removed, or confirmed removing.</summary>
        void Remove(IReadOnlyList<string> ids);

        /// <summary>
        /// Deletes notes forever. They're remembered until the server confirms, so sync doesn't bring them back and
        /// the removal is sent again after a restart.
        /// </summary>
        void Purge(IReadOnlyList<string> ids);

        IReadOnlyList<string> GetPurged();

        Note? Find(string id);

        void Clear();
    }
}
