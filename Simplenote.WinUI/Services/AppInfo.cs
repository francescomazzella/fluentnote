using Windows.ApplicationModel;

namespace Simplenote.WinUI.Services
{
    /// <summary>
    /// What the app calls itself. It isn't Simplenote's own app, so it has a name of its own and says what it is a client
    /// for; "Simplenote" is used only for the service (accounts, sync, its web pages).
    /// </summary>
    public static class AppInfo
    {
        public const string Name = "FluentNote";

        public const string Tagline = "A client for Simplenote";

        public const string Disclaimer = "FluentNote is not made or endorsed by Automattic, the makers of Simplenote.";

        public const string Copyright = "© 2026 Francesco Mazzella";

        public const string SourceUrl = "https://github.com/francescomazzella/fluentnote";

        public const string IssuesUrl = SourceUrl + "/issues";

        public const string LicenseUrl = SourceUrl + "/blob/master/LICENSE.txt";

        public const string PrivacyUrl = "https://francescomazzella.github.io/fluentnote/privacy";

        /// <summary>The service's terms, which apply to the Simplenote account the app signs in to.</summary>
        public const string SimplenoteTermsUrl = "https://simplenote.com/terms/";

        public static Uri LicenseUri { get; } = new(LicenseUrl);

        public static Uri PrivacyUri { get; } = new(PrivacyUrl);

        public static Uri SimplenoteTermsUri { get; } = new(SimplenoteTermsUrl);

        /// <summary>The package's version (Package.appxmanifest), as major.minor.build.</summary>
        public static string Version { get; } = ReadVersion();

        private static string ReadVersion()
        {
            PackageVersion version = Package.Current.Id.Version;
            return $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }
}
