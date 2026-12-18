using Simplenote.Core.Sharing;
using System.Globalization;
using System.Text.Json;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.ShareTarget;
using Windows.Storage;

namespace Simplenote.WinUI.Services
{
    /// <summary>
    /// What other apps shared, kept in files until the running app makes notes of it: only the process Windows starts
    /// for a share can read it, and the running app is another.
    /// </summary>
    public static class ShareInbox
    {
        private static string FolderPath => Path.Combine(ApplicationData.Current.LocalFolder.Path, "Shared");

        public static async Task ReceiveAsync(ShareOperation operation)
        {
            try
            {
                DataPackageView data = operation.Data;
                string? text = data.Contains(StandardDataFormats.Text) ? await data.GetTextAsync() : null;
                string? html = data.Contains(StandardDataFormats.Html) ? HtmlFormatHelper.GetStaticFragment(await data.GetHtmlFormatAsync()) : null;
                Uri? link = data.Contains(StandardDataFormats.WebLink) ? await data.GetWebLinkAsync() : null;
                if (SharedNote.From(data.Properties.Title, text, html, link) is { } note)
                {
                    _ = Directory.CreateDirectory(FolderPath);
                    string path = Path.Combine(FolderPath, DateTime.UtcNow.Ticks.ToString("D20", CultureInfo.InvariantCulture));
                    await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(note));
                    File.Move(path + ".tmp", path + ".json");
                }

                operation.ReportCompleted();
            }
            catch (Exception ex)
            {
                CrashLog.Record(ex);
                operation.ReportError(ex.Message);
            }
        }

        /// <summary>Hands each shared note to <paramref name="add"/>, oldest first, and forgets it.</summary>
        public static void Empty(Action<SharedNote> add)
        {
            if (!Directory.Exists(FolderPath))
            {
                return;
            }

            foreach (string path in Directory.GetFiles(FolderPath, "*.json").Order(StringComparer.Ordinal))
            {
                if (JsonSerializer.Deserialize<SharedNote>(File.ReadAllText(path)) is { } note)
                {
                    add(note);
                }

                File.Delete(path);
            }
        }
    }
}
