using Simplenote.Sync.History;

namespace Simplenote.WinUI.Services
{
    public interface INoteHistory
    {
        /// <summary>The note's version on the server when it last synced; null if it never has.</summary>
        int? SyncedVersion(string noteId);

        /// <summary>The versions before <paramref name="before"/>, newest first.</summary>
        Task<HistoryPage> LoadHistoryAsync(string noteId, int before, CancellationToken cancellationToken);
    }
}
