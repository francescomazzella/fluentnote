namespace Simplenote.Core.Models
{
    public sealed record Note(
        string Id,
        string Content,
        DateTimeOffset CreatedAt,
        DateTimeOffset ModifiedAt,
        DateTimeOffset? SyncedAt = null,
        bool IsPinned = false,
        bool IsTrashed = false,
        bool IsMarkdown = false,
        IReadOnlyList<string>? Tags = null,
        bool IsPublished = false,
        string PublishUrl = "")
    {
        public string? PublicLink => IsPublished && PublishUrl.Length > 0 ? $"https://app.simplenote.com/p/{PublishUrl}" : null;

        public IReadOnlyList<string> Tags { get; init; } = Tags ?? [];
    }
}
