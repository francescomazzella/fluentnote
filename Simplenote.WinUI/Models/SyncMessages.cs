using LocalizationKit;
using Simplenote.Sync.Protocol;

namespace Simplenote.WinUI.Models
{
    /// <summary>A local change Simplenote refused, as shown under the sync status.</summary>
    public sealed record UnsyncedChange(string Id, bool IsNote, string Title, string Reason);

    /// <summary>What the sync status in the title bar says about a problem.</summary>
    /// <remarks>
    /// Every sentence here is a resource. The messages are assembled from two of them — the reason,
    /// then <c>Sync.KeptLocally</c> — so the reassurance that nothing was lost is written and
    /// translated once rather than five times.
    /// </remarks>
    public static class SyncMessages
    {
        private const int BadRequest = 400;
        private const int Unauthorized = 401;
        private const int Forbidden = 403;
        private const int TooLarge = 413;

        private static ILocalizer Localizer => App.Localizer;

        public static string Label(SyncProblem? problem, int unsyncedCount)
        {
            return problem switch
            {
                { Kind: SyncProblemKind.Offline } => Localizer[LocalizationKeys.Sync.Label.Offline],
                not null => Localizer[LocalizationKeys.Sync.Label.Error],
                null => Localizer.Plural(LocalizationKeys.Sync.Label.Unsynced, unsyncedCount),
            };
        }

        public static string Title(SyncProblem problem, string server)
        {
            return problem switch
            {
                { Kind: SyncProblemKind.Offline } => Format(LocalizationKeys.Sync.Title.Offline, server),
                { Kind: SyncProblemKind.InsecureConnection } => Localizer[LocalizationKeys.Sync.Title.Insecure],
                { Kind: SyncProblemKind.ServerError, StatusCode: >= 500 } =>
                    Format(LocalizationKeys.Sync.Title.NotResponding, server),
                { Kind: SyncProblemKind.ServerError, StatusCode: < 400 } =>
                    Localizer[LocalizationKeys.Sync.Title.NotASyncServer],
                { Kind: SyncProblemKind.ServerError } => Format(LocalizationKeys.Sync.Title.Refused, server),
                _ => Localizer[LocalizationKeys.Sync.Title.Unexpected],
            };
        }

        public static string Message(SyncProblem problem, string server)
        {
            string reason = problem switch
            {
                { Kind: SyncProblemKind.Offline } => Localizer[LocalizationKeys.Sync.Message.Offline],
                { Kind: SyncProblemKind.InsecureConnection } =>
                    Format(LocalizationKeys.Sync.Message.Insecure, server),
                { Kind: SyncProblemKind.ServerError, StatusCode: >= 500 and var status } =>
                    Format(LocalizationKeys.Sync.Message.ServerError, server, status),
                { Kind: SyncProblemKind.ServerError, StatusCode: < 400 and var status } =>
                    Format(LocalizationKeys.Sync.Message.NotASyncServer, server, status),
                { Kind: SyncProblemKind.ServerError, StatusCode: var status } =>
                    Format(LocalizationKeys.Sync.Message.Refused, server, status),
                _ => Localizer[LocalizationKeys.Sync.Message.Unexpected],
            };

            return reason + " " + Localizer[LocalizationKeys.Sync.KeptLocally];
        }

        /// <summary>The exception, for a bug report; empty for plain connection problems, where it says nothing more.</summary>
        public static string Details(SyncProblem problem)
        {
            return problem.Kind is SyncProblemKind.Offline || problem.Exception is null ? string.Empty : problem.Exception.ToString();
        }

        public static string Rejection(int code, string server)
        {
            return code switch
            {
                TooLarge => Localizer[LocalizationKeys.Sync.Rejected.TooLarge],
                Unauthorized or Forbidden => Localizer[LocalizationKeys.Sync.Rejected.NoPermission],
                BadRequest => Format(LocalizationKeys.Sync.Rejected.Unreadable, server),
                _ => Localizer.Format(
                    LocalizationKeys.Sync.Rejected.Other,
                    new Dictionary<string, object?> { ["server"] = server, ["code"] = code }),
            };
        }

        private static string Format(string key, string server)
        {
            return Localizer.Format(key, new Dictionary<string, object?> { ["server"] = server });
        }

        // StatusCode is nullable, and the patterns above do not narrow it: a boxed int is what the
        // formatter wants either way.
        private static string Format(string key, string server, int? status)
        {
            return Localizer.Format(
                key,
                new Dictionary<string, object?> { ["server"] = server, ["status"] = status });
        }
    }
}
