using Simplenote.Core.Models;

namespace Simplenote.WinUI.Models
{
    public enum ModelSource
    {
        /// <summary>Downloaded in FluentNote, which can delete it.</summary>
        Managed,

        /// <summary>Installed with the foundry command: used, never deleted from here.</summary>
        External,
    }

    public sealed record WritingModel(
        string Id,
        string Alias,
        string DisplayName,
        ModelSource Source,
        bool IsDownloaded,
        bool IsLoaded,
        long? SizeBytes = null,
        string? Publisher = null,
        string? Device = null,
        long? ContextLength = null,
        string? License = null,
        string? ProviderToDownload = null,
        string? CantRunReason = null,
        Reasoning Reasoning = Reasoning.None)
    {
        public bool IsManageable => Source == ModelSource.Managed;
    }
}
