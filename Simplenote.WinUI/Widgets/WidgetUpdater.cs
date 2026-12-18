using Microsoft.Data.Sqlite;
using Simplenote.WinUI.Services;
using System.Runtime.InteropServices;

namespace Simplenote.WinUI.Widgets
{
    /// <summary>Keeps the widgets up to date while the app runs.</summary>
    public sealed class WidgetUpdater : IDisposable
    {
        private static readonly TimeSpan _delay = TimeSpan.FromSeconds(2);

        private readonly Timer _timer = new(_ => Update());

        public WidgetUpdater(INoteRepository notes)
        {
            notes.Changed += (_, _) => UpdateSoon();
            notes.Saved += (_, _) => UpdateSoon();
            UpdateSoon();
        }

        public void Dispose()
        {
            _timer.Dispose();
        }

        private void UpdateSoon()
        {
            _ = _timer.Change(_delay, Timeout.InfiniteTimeSpan);
        }

        private static void Update()
        {
            try
            {
                NoteWidgets.UpdateAll();
            }
            catch (Exception ex) when (ex is COMException or SqliteException)
            {
                // Windows 10 has no widgets, and on Windows 11 they can be removed or turned off
            }
        }
    }
}
