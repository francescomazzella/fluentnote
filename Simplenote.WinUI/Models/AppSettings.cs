namespace Simplenote.WinUI.Models
{
    public enum NoteListDisplay
    {
        TitleOnly,
        TitleAndPreview,
        ExpandedPreview,
    }

    public enum LineLength
    {
        Narrow,
        Wide,
    }

    public enum NoteSortOrder
    {
        NameAscending,
        NameDescending,
        CreatedNewest,
        CreatedOldest,
        ModifiedNewest,
        ModifiedOldest,
    }
}
