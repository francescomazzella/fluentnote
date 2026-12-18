using Simplenote.Sync.Auth;
using Simplenote.WinUI.ViewModels;
using Windows.System;

namespace Simplenote.WinUI.Services
{
    public sealed class DeepLinkService(ICredentialService credentials, NavigationService navigation, MainViewModel notes, ISettingsService settings)
    {
        /// <summary>The app's own links, also in Package.appxmanifest: Simplenote's own app opens simplenote: ones too.</summary>
        private const string Scheme = "fluentnote";

        /// <summary>Opens a link in this app from another of its processes, starting the app if it isn't running.</summary>
        public static void Launch(string path)
        {
            _ = Launcher.LaunchUriAsync(new Uri($"{Scheme}://{path}")).AsTask().GetAwaiter().GetResult();
        }

        /// <summary>Makes notes of what other apps shared, once signed in.</summary>
        public void AddSharedNotes()
        {
            if (credentials.Load() is null)
            {
                return;
            }

            ShareInbox.Empty(note =>
            {
                navigation.ShowNotes();
                notes.AddNote(note.Content, note.IsMarkdown);
            });
        }

        public void Open(Uri uri)
        {
            switch (uri.Host)
            {
                // simplenote://login?email=<base64>&token=... from the sign-up and login emails
                case "login" when SimplenoteAccountClient.TryParseLoginLink(uri, out AuthSession? session) && session is not null:
                    if (credentials.Load() is null)
                    {
                        // These links come from Simplenote's emails, so the token is for Simplenote's server
                        settings.ServerAddress = string.Empty;
                        settings.ServerAppId = string.Empty;
                        settings.ServerApiKey = string.Empty;
                        credentials.Save(session);
                        navigation.ShowShell();
                    }
                    break;

                // simplenote://note/<id> from internal links pasted elsewhere, fluentnote://note/<id> from the widgets
                case "note" when credentials.Load() is not null:
                    navigation.ShowNotes();
                    notes.OpenNote(uri.AbsolutePath.Trim('/'));
                    break;

                // fluentnote://new from the widget
                case "new" when credentials.Load() is not null:
                    navigation.ShowNotes();
                    notes.NewNoteCommand.Execute(null);
                    break;

                // fluentnote://shared after another app shared something
                case "shared":
                    AddSharedNotes();
                    break;
            }
        }
    }
}
