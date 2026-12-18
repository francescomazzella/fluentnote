namespace Simplenote.Core.Models
{
    /// <summary>A deleted tag is kept, marked <paramref name="IsDeleted"/>, until the server confirms the removal.</summary>
    public sealed record NoteTag(string Key, string Name, int? Index = null, bool IsDeleted = false);
}
