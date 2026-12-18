using LocalizationKit;
using LocalizationKit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Simplenote.Sync.Auth;
using Simplenote.WinUI.Services;
using Simplenote.WinUI.ViewModels;
using Simplenote.WinUI.Widgets;
using System.Globalization;
using System.Xml;
using Windows.ApplicationModel.Activation;
using Windows.Globalization;
using Windows.Storage;

namespace Simplenote.WinUI
{
    public partial class App : Application
    {

        public App()
        {
            InitializeComponent();
            UnhandledException += OnUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnBackgroundException;
        }

        public static IServiceProvider Services { get; } = ConfigureServices();

        /// <summary>
        /// The localizer, for the few types that cannot be given it as a dependency: a XAML value
        /// converter, which needs a parameterless constructor, and the per-note view models the list
        /// creates in bulk. Everything built by the container takes <see cref="ILocalizer"/> instead.
        /// </summary>
        public static ILocalizer Localizer { get; } = Services.GetRequiredService<ILocalizer>();

        public static Window? Window { get; private set; }

        protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            // Before the first window: a page resolves its strings while it is being loaded.
            await InitializeLocalizationAsync();

            Window = new MainWindow();
            Window.Activate();

            AppInstance current = AppInstance.GetCurrent();
            current.Activated += OnRedirectedActivation;
            OpenLink(LinkOf(current.GetActivatedEventArgs()));
            Services.GetRequiredService<DeepLinkService>().AddSharedNotes();
            _ = Services.GetRequiredService<WidgetUpdater>();
        }

        /// <summary>
        /// Loads the translations, applies the language the user chose, and hands XAML the localizer.
        /// </summary>
        /// <remarks>
        /// Failing here must not stop the app from starting: unresolved keys show up as the keys
        /// themselves, which is visible but harmless, and the crash log gets the reason.
        /// </remarks>
        private static async Task InitializeLocalizationAsync()
        {
            try
            {
                ILocalizationContext context = await Services.InitializeLocalizationKitAsync();

                ISettingsService settings = Services.GetRequiredService<ISettingsService>();

                // Before any XAML loads, because this one decides the language of the strings the
                // app does not own.
                ApplyFrameworkLanguage(settings.Language);
                if (settings.Language is { Length: > 0 } language)
                {
                    try
                    {
                        await context.SetCultureAsync(language);
                    }
                    catch (Exception ex) when (ex is CultureNotSupportedException or CultureNotFoundException)
                    {
                        // A language that was dropped from the app, or a corrupted setting.
                        settings.Language = string.Empty;
                    }
                }

                LocalizationKitXaml.Initialize(Services);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
            {
                CrashLog.Record(ex);
            }
        }

        /// <summary>
        /// Tells the Windows resource system which language to serve, which is a separate question
        /// from the one LocalizationKit answers.
        /// </summary>
        /// <param name="language">The chosen culture, or an empty string to follow Windows.</param>
        /// <remarks>
        /// <para>
        /// Plenty of the text in this window was never written here: a text box's context menu, the
        /// navigation pane's toggle tooltip, the tag bar's own menu, a ContentDialog's default
        /// buttons. Those belong to WinUI and the Community Toolkit, which resolve them through MRT
        /// from their compiled resources, and MRT does not know or care which culture
        /// LocalizationKit selected. PrimaryLanguageOverride is the knob it does read, so setting it
        /// is what makes the whole window change language instead of only the parts the app wrote.
        /// </para>
        /// <para>
        /// A control keeps the strings it loaded, so a language change reaches framework text only in
        /// what is created afterwards, and fully on the next launch. The override is persisted by
        /// Windows, so that next launch already has it.
        /// </para>
        /// </remarks>
        public static void ApplyFrameworkLanguage(string language)
        {
            try
            {
                // An empty override means "follow Windows", which is exactly what an empty setting
                // means here.
                ApplicationLanguages.PrimaryLanguageOverride = language;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // An unpackaged run, or a language tag Windows will not take: the app's own strings
                // are unaffected, so this is not worth failing over.
                CrashLog.Record(ex);
            }
        }

        private static ServiceProvider ConfigureServices()
        {
            ServiceCollection services = new();

            // Resources are the .resw files copied next to the app; the engine parses them itself
            // rather than going through the compiled PRI, which is what lets the language change
            // while the app is running.
            services.AddLocalizationKit(options =>
            {
                options.DefaultCulture = "en-US";
                options.SupportedCultures = ["en-US", "it-IT", "es-ES"];
                options.FallbackBehavior = FallbackBehavior.ReturnKey;
            });

            // Order does not matter: this removes whatever formatter is registered and installs the
            // ICU one, so the plural messages below get CLDR's rules rather than argument
            // substitution.
            services.AddIcuMessages();
            services.AddReswLocalization(options => options.ResourcesPath = "Strings");

            services.AddSingleton(new SimperiumOptions(AppId: "chalk-bump-f49", ApiKey: "c8c2b86337154cdabc989b23e30c6bf4", UserAgent: $"{AppInfo.Name}/{AppInfo.Version}"));
            services.AddSingleton(sp =>
            {
                HttpClient httpClient = new();
                httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(sp.GetRequiredService<SimperiumOptions>().UserAgent);
                return httpClient;
            });
            services.AddSingleton<SimperiumAuth>();
            services.AddSingleton<SimplenoteAccountClient>();

            services.AddSingleton<ICredentialService, CredentialService>();
            services.AddSingleton<SyncService>();
            services.AddSingleton<ISyncNotifications>(sp => sp.GetRequiredService<SyncService>());
            services.AddSingleton<INoteHistory>(sp => sp.GetRequiredService<SyncService>());
            services.AddSingleton<NavigationService>();
            services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<NavigationService>());
            services.AddSingleton<ISettingsService, SettingsService>();
            services.AddSingleton<DeepLinkService>();
            services.AddSingleton<IWritingTools, FoundryWritingTools>();
            services.AddSingleton<WritingModelLoader>();

            services.AddSingleton(new StorageOptions(Path.Combine(ApplicationData.Current.LocalFolder.Path, "simplenote.db")));
            services.AddSingleton<INoteRepository, SqliteNoteRepository>();
            services.AddSingleton<ITagRepository, SqliteTagRepository>();
            services.AddSingleton<NoteTransferService>();
            services.AddSingleton<WidgetUpdater>();

            services.AddTransient<LoginViewModel>();
            services.AddSingleton<SettingsViewModel>();
            services.AddSingleton<MainViewModel>();

            return services.BuildServiceProvider();
        }

        private static void OpenLink(Uri? link)
        {
            if (link is not null)
            {
                Services.GetRequiredService<DeepLinkService>().Open(link);
            }
        }

        private static Uri? LinkOf(AppActivationArguments args)
        {
            return args.Kind == ExtendedActivationKind.Protocol && args.Data is IProtocolActivatedEventArgs protocol ? protocol.Uri : null;
        }

        // Keeps a record of what crashed the app, offered on the next start; the app still closes.
        private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            CrashLog.Record(e.Exception);
        }

        // Exceptions on other threads don't go through XAML
        private static void OnBackgroundException(object sender, System.UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception exception)
            {
                CrashLog.Record(exception);
            }
        }

        // Runs on a background thread when a second copy forwards its activation.
        private void OnRedirectedActivation(object? sender, AppActivationArguments args)
        {
            // Read here, not on the window's thread: the arguments live in the other copy, which exits once this returns
            Uri? link = LinkOf(args);
            Window?.DispatcherQueue.TryEnqueue(() =>
            {
                Window.Activate();
                OpenLink(link);
            });
        }
    }
}
