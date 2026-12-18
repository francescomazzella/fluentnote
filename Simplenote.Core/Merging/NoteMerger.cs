using Simplenote.Sync.Diff;
using Simplenote.Core.Models;

namespace Simplenote.Core.Merging
{
    public static class NoteMerger
    {
        public static Note Resolve(Note? previous, Note? local, Note remote)
        {
            if (local is null || SameContent(local, remote))
            {
                return remote;
            }

            if (previous is null)
            {
                return local.ModifiedAt > remote.ModifiedAt ? local with { SyncedAt = remote.SyncedAt, PublishUrl = remote.PublishUrl } : remote;
            }

            if (SameContent(local, previous))
            {
                return remote;
            }

            return remote with
            {
                Content = TextMerge.Merge(previous.Content, local.Content, remote.Content),
                IsPinned = local.IsPinned != previous.IsPinned ? local.IsPinned : remote.IsPinned,
                IsTrashed = local.IsTrashed != previous.IsTrashed ? local.IsTrashed : remote.IsTrashed,
                ModifiedAt = local.ModifiedAt > remote.ModifiedAt ? local.ModifiedAt : remote.ModifiedAt,
                IsMarkdown = local.IsMarkdown != previous.IsMarkdown ? local.IsMarkdown : remote.IsMarkdown,
                IsPublished = local.IsPublished != previous.IsPublished ? local.IsPublished : remote.IsPublished,
                Tags = MergeTags(previous.Tags, local.Tags, remote.Tags)
            };
        }

        public static bool SameContent(Note a, Note b)
        {
            return a.Content == b.Content
                && a.IsPinned == b.IsPinned
                && a.IsTrashed == b.IsTrashed
                && a.IsMarkdown == b.IsMarkdown
                && a.IsPublished == b.IsPublished
                && a.Tags.SequenceEqual(b.Tags, StringComparer.OrdinalIgnoreCase);
        }

        private static List<string> MergeTags(IReadOnlyList<string> previous, IReadOnlyList<string> local, IReadOnlyList<string> remote)
        {
            StringComparer ignoreCase = StringComparer.OrdinalIgnoreCase;
            List<string> result = [.. remote];
            result.AddRange(local.Except(previous, ignoreCase).Where(tag => !result.Contains(tag, ignoreCase)));
            result.RemoveAll(tag => previous.Contains(tag, ignoreCase) && !local.Contains(tag, ignoreCase));
            return result;
        }
    }
}
