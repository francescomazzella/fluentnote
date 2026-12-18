using Microsoft.Data.Sqlite;
using Microsoft.Windows.ApplicationModel.Resources;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;
using Simplenote.Core.Models;
using Simplenote.Core.Widgets;
using Simplenote.WinUI.Services;
using Windows.Storage;

namespace Simplenote.WinUI.Widgets
{
    /// <summary>
    /// Fills the widgets on the Widgets Board. Used by the app when notes change, and by the process Windows starts for
    /// the widgets, which has none of the app's services.
    /// </summary>
    public static class NoteWidgets
    {
        /// <summary>The single note widget's id in Package.appxmanifest.</summary>
        private const string SingleNoteDefinition = "Note";

        /// <summary>
        /// Starts a widget's saved state, before the note's id, while it asks for a note. It's saved because the app and
        /// the widgets' process both update widgets, and neither may replace the question before it's answered.
        /// </summary>
        private const char Choosing = '?';

        private const int MaxChoices = 100;

        public static void UpdateAll()
        {
            // Null, not empty, when there are none
            foreach (WidgetInfo info in WidgetManager.GetDefault().GetWidgetInfos() ?? [])
            {
                Update(info.WidgetContext, info.CustomState);
            }
        }

        /// <summary>Shows the widget's note or notes, unless it's asking for one.</summary>
        public static void Update(WidgetContext widget, string? state)
        {
            if (state is not [Choosing, ..])
            {
                Send(widget.Id, CardFor(widget, state ?? string.Empty), state ?? string.Empty);
            }
        }

        /// <summary>Asks which note the widget should show.</summary>
        public static void Choose(WidgetContext widget, string? state)
        {
            string noteId = ChosenNote(state);
            ResourceLoader text = new();
            Send(widget.Id, WidgetCards.Choose(ReadNotes(MaxChoices), noteId, Untitled(text), text.GetString("Widgets/Choose"), text.GetString("Widgets/Done")), Choosing + noteId);
        }

        /// <summary>The note in a widget's saved state, also while it's asking for another.</summary>
        public static string ChosenNote(string? state)
        {
            return state?.TrimStart(Choosing) ?? string.Empty;
        }

        private static WidgetCard CardFor(WidgetContext widget, string noteId)
        {
            ResourceLoader text = new();
            if (new CredentialService().Load() is null)
            {
                return WidgetCards.OpenApp(text.GetString("Widgets/SignIn"), text.GetString("Widgets/Open"));
            }

            if (widget.DefinitionId != SingleNoteDefinition)
            {
                int count = widget.Size switch { WidgetSize.Small => 2, WidgetSize.Medium => 4, _ => 7 };
                return WidgetCards.List(ReadNotes(count), widget.Size != WidgetSize.Small, Untitled(text), text.GetString("Widgets/NoNotes"), text.GetString("Palette/NewNote"));
            }

            if (noteId.Length > 0 && ReadNotes(1, noteId) is [Note note])
            {
                return WidgetCards.ForNote(note, widget.Size switch { WidgetSize.Small => 3, WidgetSize.Medium => 10, _ => 18 }, Untitled(text));
            }

            string message = text.GetString(noteId.Length > 0 ? "Widgets/NoteGone" : "Widgets/NoNoteChosen");
            return WidgetCards.NothingChosen(message, text.GetString("Widgets/Choose"));
        }

        private static string Untitled(ResourceLoader text)
        {
            return text.GetString("Main/Note/New");
        }

        private static void Send(string widgetId, WidgetCard card, string state)
        {
            WidgetManager.GetDefault().UpdateWidget(new WidgetUpdateRequestOptions(widgetId)
            {
                Template = card.Template,
                Data = card.Data,
                CustomState = state,
            });
        }

        private static List<Note> ReadNotes(int count, string? id = null)
        {
            string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "simplenote.db");
            if (!File.Exists(path))
            {
                return [];
            }

            using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            connection.Open();
            using SqliteCommand select = connection.CreateCommand();
            select.CommandText = "SELECT id, content, modified_at, markdown FROM notes WHERE deleted = 0 AND ($id IS NULL OR id = $id) ORDER BY pinned DESC, modified_at DESC LIMIT $count";
            _ = select.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
            _ = select.Parameters.AddWithValue("$count", count);
            using SqliteDataReader reader = select.ExecuteReader();
            List<Note> notes = [];
            while (reader.Read())
            {
                DateTimeOffset modified = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2));
                notes.Add(new Note(reader.GetString(0), reader.GetString(1), modified, modified, IsMarkdown: reader.GetBoolean(3)));
            }

            return notes;
        }
    }
}
