using Microsoft.UI.Xaml;
using Simplenote.WinUI.Models;

namespace Simplenote.WinUI.Services
{
    public interface ISettingsService
    {
        event EventHandler<string>? SettingChanged;
        NoteListDisplay NoteListDisplay { get; set; }
        LineLength LineLength { get; set; }
        NoteSortOrder SortOrder { get; set; }
        bool SortTagsAlphabetically { get; set; }
        double TextSize { get; set; }
        ElementTheme Theme { get; set; }
        bool UseWebViewPreview { get; set; }
        bool UseExtendedMarkdown { get; set; }

        /// <summary>Underlines misspelled words in the editor (on by default).</summary>
        bool CheckSpelling { get; set; }

        /// <summary>Shows the writing tools (on by default; until a model is chosen they offer to set one up).</summary>
        bool IsWritingToolsEnabled { get; set; }

        /// <summary>The id of the model the writing tools use; empty until one is chosen.</summary>
        string WritingModelId { get; set; }

        /// <summary>Loads the writing tools' model when the app starts, so the first tool used doesn't wait (off by default).</summary>
        bool LoadWritingModelAtStart { get; set; }

        double NotesPaneWidth { get; set; }

        /// <summary>The language the app is shown in, as an IETF tag; empty follows Windows.</summary>
        string Language { get; set; }

        /// <summary>The self-hosted server signed in to, as typed at login; empty for Simplenote.</summary>
        string ServerAddress { get; set; }

        /// <summary>The self-hosted server's own app ID and API key; empty to use Simplenote's.</summary>
        string ServerAppId { get; set; }

        string ServerApiKey { get; set; }

        /// <summary>The email last signed in with, offered at the next login; empty when never signed in.</summary>
        string LastEmail { get; set; }
    }
}
