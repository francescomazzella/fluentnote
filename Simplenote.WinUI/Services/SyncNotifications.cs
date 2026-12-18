namespace Simplenote.WinUI.Services
{
    public interface ISyncNotifications
    {
        event EventHandler<IReadOnlyCollection<string>>? NotesChangedRemotely;
    }
}
