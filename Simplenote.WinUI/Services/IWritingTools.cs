using Simplenote.Core.Models;
using Simplenote.WinUI.Models;

namespace Simplenote.WinUI.Services
{
    public interface IWritingTools
    {
        Task<IReadOnlyList<WritingModel>> ListModelsAsync(CancellationToken? cancellationToken = null);

        /// <summary>
        /// Downloads a model; returns the GPU or NPU support it will also need, if any. Throws
        /// <see cref="ModelCantRunException"/>, having stopped early, if it needs support this PC can't have.
        /// </summary>
        Task<string?> DownloadAsync(string id, IProgress<double>? progress, CancellationToken? cancellationToken = null);

        /// <summary>Loads a model, first downloading the GPU or NPU support it needs if this PC hasn't got it yet.</summary>
        Task LoadAsync(string id, IProgress<string>? status = null, CancellationToken? cancellationToken = null);

        Task UnloadAsync(string id);

        Task RemoveAsync(WritingModel model);

        Task<string?> RunAsync(WritingTool tool, string text, IProgress<string>? status = null, CancellationToken? cancellationToken = null);

        Task ShutdownAsync();
    }
}
