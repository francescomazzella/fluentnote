using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging.Abstractions;
using Simplenote.Core.Models;
using Simplenote.WinUI.Models;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.Storage;

namespace Simplenote.WinUI.Services
{
    /// <summary>A model that needs GPU or NPU support this PC can't have.</summary>
    public sealed class ModelCantRunException(string message) : InvalidOperationException(message);

    /// <summary>
    /// Writing tools on Foundry Local. Models downloaded here live in the app's folder; those installed with the
    /// foundry command are used where they are, never deleted. What a model runs on is read from its
    /// genai_config.json, since the catalog can be wrong about it.
    /// </summary>
    public sealed partial class FoundryWritingTools(ISettingsService settings) : IWritingTools, IDisposable
    {
        private const string CpuProvider = "CPUExecutionProvider";

        private readonly Dictionary<string, IModel> _registered = [];
        private readonly SemaphoreSlim _loading = new(1, 1);
        private Task<(ICatalog Public, ICatalog Local)>? _catalogs;
        private string _modelCache = string.Empty;
        private string _cantRunFile = string.Empty;
        private HashSet<string>? _cantRun;

        // Started on first use: it's slow and takes memory, and most sessions never use writing tools.
        // A failed start is tried again the next time.
        private Task<(ICatalog Public, ICatalog Local)> CatalogsAsync()
        {
            return _catalogs ??= startAsync();

            async Task<(ICatalog, ICatalog)> startAsync()
            {
                try
                {
                    // In the app's folder, so uninstalling it removes the models it downloaded
                    string data = Path.Combine(ApplicationData.Current.LocalFolder.Path, "foundry");
                    _modelCache = Path.Combine(data, "models");
                    _cantRunFile = Path.Combine(data, "cant-run.json");
                    await FoundryLocalManager.CreateAsync(new Configuration
                    {
                        AppName = AppInfo.Name,
                        AppDataDir = data,
                        ModelCacheDir = _modelCache,
                        LogsDir = Path.Combine(data, "logs"),
                        DisableNonessentialTelemetry = true,
                    }, NullLogger.Instance);

                    FoundryLocalManager manager = FoundryLocalManager.Instance;
                    return (await manager.GetCatalogAsync(), await manager.GetCatalogAsync(CatalogType.Local));
                }
                catch
                {
                    _catalogs = null;
                    throw;
                }
            }
        }

        public async Task<IReadOnlyList<WritingModel>> ListModelsAsync(CancellationToken? cancellationToken = null)
        {
            (ICatalog publicCatalog, ICatalog local) = await CatalogsAsync();
            Dictionary<string, bool> providers = Providers();
            HashSet<string> cantRun = CantRun();
            HashSet<string> cached = [.. (await publicCatalog.GetCachedModelsAsync(cancellationToken)).Select(model => model.Id)];
            HashSet<string> loaded = [
                .. (await publicCatalog.GetLoadedModelsAsync(cancellationToken)).Select(model => model.Id),
                .. (await local.GetLoadedModelsAsync(cancellationToken)).Select(model => model.Id)];

            // Writing needs chat models (the catalog also has speech to text, for one) that this PC can run
            List<IModel> catalogModels = [.. (await publicCatalog.ListModelsAsync(cancellationToken))
                .Where(IsChatModel)
                .Select(model => RunnableVariant(model, providers))
                .OfType<IModel>()
                .Where(model => cached.Contains(model.Id) || !cantRun.Contains(model.Id))];

            List<WritingModel> models = [];
            foreach (IModel model in catalogModels)
            {
                WritingModel described = Describe(model, ModelSource.Managed, cached.Contains(model.Id), loaded.Contains(model.Id), providers);
                if (described.IsDownloaded && await PathOfAsync(model) is { } folder)
                {
                    described = WithConfig(described, folder, providers);
                }

                models.Add(described);
            }

            if (await FoundryCacheAsync() is { } foundryCache)
            {
                foreach (string folder in ModelFolders(foundryCache))
                {
                    string name = Path.GetFileName(folder).ToLowerInvariant();

                    // Downloaded here too: that copy is the one shown
                    if (models.Any(known => known.IsDownloaded && SameName(known.Id, name)))
                    {
                        continue;
                    }

                    IModel model = await RegisterAsync(local, folder, name, cancellationToken);

                    // Its public catalog entry, when it has one, tells more about it than the registration does
                    IModel described = catalogModels.FirstOrDefault(known => SameName(known.Id, name)) ?? model;
                    models.RemoveAll(known => SameName(known.Id, name));
                    models.Add(WithConfig(Describe(described, ModelSource.External, isDownloaded: true, loaded.Contains(model.Id), providers) with
                    {
                        Id = model.Id,
                        Alias = model.Alias,
                        SizeBytes = FolderSize(folder),
                    }, folder, providers));
                }
            }

            return models;
        }

        // What the model's own config says it needs, over what the catalog said
        private WritingModel WithConfig(WritingModel model, string folder, Dictionary<string, bool> providers)
        {
            model = model with { Reasoning = ModelReasoning.Of(model.Alias, ChatTemplate(folder)) };
            if (ConfigProviders(folder) is not { } needed)
            {
                return model;
            }

            if (Missing(needed, providers) is { } missing)
            {
                if (model.IsManageable)
                {
                    RememberCantRun(model.Id);
                }

                return model with { CantRunReason = CantRunMessage(missing), ProviderToDownload = null };
            }

            return model with { ProviderToDownload = ToDownload(needed, providers) is { } provider ? ProviderName(provider) : null };
        }

        // Once per run: a registration lasts as long as the manager
        private async Task<IModel> RegisterAsync(ICatalog local, string folder, string name, CancellationToken? cancellationToken)
        {
            if (!_registered.TryGetValue(folder, out IModel? model))
            {
                model = await local.RegisterModelAsync(folder, $"{name}:1",
                    new ModelInfoBuilder().SetStringProperty(ModelInfoPropertyKeys.Task, "chat-completion"), cancellationToken);
                _registered[folder] = model;
            }

            return model;
        }

        private static bool IsChatModel(IModel model)
        {
            return string.Equals(model.Info?.Task, "chat-completion", StringComparison.OrdinalIgnoreCase);
        }

        // The providers this PC can use, and whether each is downloaded. One downloaded but not set up is left out:
        // Foundry Local still lists it.
        private Dictionary<string, bool> Providers()
        {
            Dictionary<string, bool> providers = new(StringComparer.OrdinalIgnoreCase) { [CpuProvider] = true };
            foreach (EpInfo provider in FoundryLocalManager.Instance.DiscoverEps().Where(provider => !CantRun().Contains(provider.Name)))
            {
                providers[provider.Name] = provider.IsRegistered;
            }

            return providers;
        }

        // A provider's full name as this PC lists it, from its full or its short (config) name; null if it can't have it
        private static string? Available(string provider, Dictionary<string, bool> providers)
        {
            return providers.Keys.FirstOrDefault(name => string.Equals(name, provider, StringComparison.OrdinalIgnoreCase)
                || GenAiConfig.IsSameProvider(name, provider));
        }

        private static string? Missing(IEnumerable<string> needed, Dictionary<string, bool> providers)
        {
            return needed.FirstOrDefault(provider => Available(provider, providers) is null);
        }

        private static string? ToDownload(IEnumerable<string> needed, Dictionary<string, bool> providers)
        {
            return needed.Select(provider => Available(provider, providers)).FirstOrDefault(name => name is not null && !providers[name]);
        }

        private static string ProviderOf(IModel model)
        {
            return model.Info?.Runtime?.ExecutionProvider is { Length: > 0 } provider ? provider : CpuProvider;
        }

        // The model as it is, if the catalog says this PC can run it, else one of its variants that it can; null if none
        private static IModel? RunnableVariant(IModel model, Dictionary<string, bool> providers)
        {
            if (providers.ContainsKey(ProviderOf(model)))
            {
                return model;
            }

            if (model.Variants?.FirstOrDefault(variant => providers.ContainsKey(ProviderOf(variant))) is not { } runnable)
            {
                return null;
            }

            model.SelectVariant(runnable);
            return model;
        }

        private static WritingModel Describe(IModel model, ModelSource source, bool isDownloaded, bool isLoaded, Dictionary<string, bool> providers)
        {
            ModelInfo? info = model.Info;
            string provider = ProviderOf(model);
            return new WritingModel(model.Id, model.Alias, info?.DisplayName ?? model.Alias, source, isDownloaded, isLoaded,
                SizeBytes: info?.FileSizeMb * 1024L * 1024L,
                Publisher: info?.Publisher,
                Device: info?.Runtime?.DeviceType is { } device and not DeviceType.Invalid ? device.ToString() : null,
                ContextLength: info?.ContextLength,
                License: info?.License,
                ProviderToDownload: providers.TryGetValue(provider, out bool registered) && !registered ? ProviderName(provider) : null,
                Reasoning: ModelReasoning.Of(model.Alias, null));
        }

        // Its own file, or in the tokenizer's config (as Phi-3's is)
        private static string? ChatTemplate(string folder)
        {
            try
            {
                if (Directory.EnumerateFiles(folder, "chat_template.jinja", SearchOption.AllDirectories).FirstOrDefault() is { } template)
                {
                    return File.ReadAllText(template);
                }

                return Directory.EnumerateFiles(folder, "tokenizer_config.json", SearchOption.AllDirectories).FirstOrDefault() is { } config
                    ? ModelReasoning.TemplateFromTokenizerConfig(File.ReadAllText(config))
                    : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        /// <summary>What an execution provider is to someone who doesn't know the term, from its full or short name.</summary>
        public static string ProviderName(string provider)
        {
            return provider.Replace("ExecutionProvider", string.Empty, StringComparison.OrdinalIgnoreCase).ToLowerInvariant() switch
            {
                "cuda" => App.Localizer[LocalizationKeys.Providers.Cuda],
                "nvtensorrtrtx" or "tensorrt" => App.Localizer[LocalizationKeys.Providers.TensorRt],
                "openvino" => App.Localizer[LocalizationKeys.Providers.OpenVino],
                "qnn" => App.Localizer[LocalizationKeys.Providers.Qnn],
                "vitisai" => App.Localizer[LocalizationKeys.Providers.VitisAi],
                "dml" or "webgpu" => App.Localizer[LocalizationKeys.Providers.Gpu],
                string other => Text(LocalizationKeys.Providers.Other, "provider", other),
            };
        }

        /// <summary>One resource with one argument.</summary>
        /// <param name="key">The resource.</param>
        /// <param name="name">The argument's name in the message.</param>
        /// <param name="value">Its value.</param>
        /// <returns>The formatted text.</returns>
        private static string Text(string key, string name, object? value)
        {
            return App.Localizer.Format(key, new Dictionary<string, object?> { [name] = value });
        }

        private static string CantRunMessage(string provider)
        {
            return Text(LocalizationKeys.Providers.CantRun, "provider", ProviderName(provider));
        }

        private static long FolderSize(string folder)
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
        }

        // Ids are <name>:<version>, and the folder of a model installed with foundry is named after it
        private static bool SameName(string id, string name)
        {
            return string.Equals(id.Split(':')[0], name, StringComparison.OrdinalIgnoreCase);
        }

        // The config comes among the first, small files, so a model that can't run here is known, and its download
        // stopped, almost at once
        public async Task<string?> DownloadAsync(string id, IProgress<double>? progress, CancellationToken? cancellationToken = null)
        {
            (ICatalog publicCatalog, _) = await CatalogsAsync();
            IModel model = await publicCatalog.GetModelVariantAsync(id, cancellationToken)
                ?? throw new InvalidOperationException(App.Localizer[LocalizationKeys.WritingTools.NotInCatalog]);
            Dictionary<string, bool> providers = Providers();
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken ?? CancellationToken.None);
            IReadOnlyList<string>? needed = null;
            string? missing = null;
            long checkedAt = 0;

            try
            {
                await model.DownloadAsync(percent =>
                {
                    progress?.Report(percent / 100);
                    if (needed is null && Environment.TickCount64 - checkedAt > 250)
                    {
                        checkedAt = Environment.TickCount64;
                        needed = DownloadingConfigProviders(id);
                        if (needed is not null && Missing(needed, providers) is { } provider)
                        {
                            missing = provider;
                            stop.Cancel();
                        }
                    }
                }, stop.Token);
            }
            catch (OperationCanceledException) when (missing is not null)
            {
            }

            if (missing is not null)
            {
                RememberCantRun(id);
                DeletePartialDownload(id);
                throw new ModelCantRunException(CantRunMessage(missing));
            }

            needed ??= await PathOfAsync(model) is { } folder ? ConfigProviders(folder) : null;
            return needed is not null && ToDownload(needed, providers) is { } toDownload ? ProviderName(toDownload) : null;
        }

        // Foundry Local keeps a model in <cache>\<publisher>\<id with - for :>; a file still downloading has a .dlstate
        private string? DownloadingFolder(string id)
        {
            string name = id.Replace(':', '-');
            return Directory.Exists(_modelCache)
                ? Directory.EnumerateDirectories(_modelCache, name, SearchOption.AllDirectories).FirstOrDefault()
                : null;
        }

        private IReadOnlyList<string>? DownloadingConfigProviders(string id)
        {
            try
            {
                return DownloadingFolder(id) is { } folder ? ConfigProviders(folder) : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static IReadOnlyList<string>? ConfigProviders(string folder)
        {
            string? config = Directory.EnumerateFiles(folder, "genai_config.json", SearchOption.AllDirectories).FirstOrDefault();
            return config is null || File.Exists(config + ".dlstate") ? null : GenAiConfig.Providers(File.ReadAllText(config));
        }

        private void DeletePartialDownload(string id)
        {
            try
            {
                if (DownloadingFolder(id) is { } folder)
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        private static async Task<string?> PathOfAsync(IModel model)
        {
            try
            {
                return await model.GetPathAsync() is { Length: > 0 } path && Directory.Exists(path) ? path : null;
            }
            catch (FoundryLocalException)
            {
                return null;
            }
        }

        private HashSet<string> CantRun()
        {
            if (_cantRun is null)
            {
                try
                {
                    _cantRun = File.Exists(_cantRunFile) ? JsonSerializer.Deserialize(File.ReadAllText(_cantRunFile), StoredJson.Default.HashSetString) ?? [] : [];
                }
                catch (Exception e) when (e is IOException or JsonException)
                {
                    _cantRun = [];
                }
            }

            return _cantRun;
        }

        private void RememberCantRun(string id)
        {
            if (CantRun().Add(id))
            {
                try
                {
                    File.WriteAllText(_cantRunFile, JsonSerializer.Serialize(CantRun(), StoredJson.Default.HashSetString));
                }
                catch (IOException)
                {
                }
            }
        }

        public async Task LoadAsync(string id, IProgress<string>? status = null, CancellationToken? cancellationToken = null)
        {
            IModel model = await FindAsync(id, cancellationToken) ?? throw new InvalidOperationException(App.Localizer[LocalizationKeys.WritingTools.NotOnThisPc]);
            await LoadAsync(model, status, cancellationToken);
        }

        // One at a time, so a tool used while the model loads at start waits for that load instead of starting another
        private async Task LoadAsync(IModel model, IProgress<string>? status, CancellationToken? cancellationToken)
        {
            await _loading.WaitAsync(cancellationToken ?? CancellationToken.None);
            try
            {
                if (!await model.IsLoadedAsync(cancellationToken))
                {
                    await LoadNowAsync(model, status, cancellationToken);
                }
            }
            finally
            {
                _ = _loading.Release();
            }
        }

        // Gets the GPU or NPU support the config asks for first; since even that has been wrong, a load failing for
        // want of one gets it and tries again
        private async Task LoadNowAsync(IModel model, IProgress<string>? status, CancellationToken? cancellationToken)
        {
            IReadOnlyList<string> needed = await PathOfAsync(model) is { } folder && ConfigProviders(folder) is { } fromConfig
                ? fromConfig
                : [ProviderOf(model)];
            foreach (string provider in needed)
            {
                await EnsureProviderAsync(provider, status, cancellationToken);
            }

            try
            {
                status?.Report(App.Localizer[LocalizationKeys.WritingTools.LoadingModel]);
                await model.LoadAsync(cancellationToken);
            }
            catch (Exception e) when (MissingProvider().Match(e.Message) is { Success: true } missing)
            {
                await EnsureProviderAsync(missing.Groups[1].Value, status, cancellationToken);
                status?.Report(App.Localizer[LocalizationKeys.WritingTools.LoadingModel]);
                await model.LoadAsync(cancellationToken);
            }
        }

        private async Task EnsureProviderAsync(string provider, IProgress<string>? status, CancellationToken? cancellationToken)
        {
            Dictionary<string, bool> providers = Providers();
            string name = Available(provider, providers) ?? throw new ModelCantRunException(CantRunMessage(provider) + ". Choose another model.");
            if (providers[name])
            {
                return;
            }

            string description = ProviderName(name);
            status?.Report(Text(LocalizationKeys.WritingTools.Downloading, "what", description));
            _ = await FoundryLocalManager.Instance.DownloadAndRegisterEpsAsync([name],
                (_, percent) => status?.Report(App.Localizer.Format(
                    LocalizationKeys.WritingTools.DownloadingPercent,
                    new Dictionary<string, object?> { ["what"] = description, ["percent"] = (int)Math.Round(percent) })), cancellationToken);

            // Its result says it worked even when the provider couldn't be loaded (CUDA's needs NVIDIA's CUDA runtime,
            // which isn't part of the driver), so whether it's registered now is what counts
            if (!FoundryLocalManager.Instance.DiscoverEps().Any(registered => registered.Name == name && registered.IsRegistered))
            {
                RememberCantRun(name);
                throw new ModelCantRunException(SetupFailedMessage(name));
            }
        }

        private static string SetupFailedMessage(string provider)
        {
            return GenAiConfig.IsSameProvider(provider, "cuda")
                ? App.Localizer[LocalizationKeys.Providers.CudaMissing]
                : Text(LocalizationKeys.Providers.CantSetUp, "provider", ProviderName(provider));
        }

        public async Task UnloadAsync(string id)
        {
            if (await FindAsync(id) is { } model)
            {
                await model.UnloadAsync();
            }
        }

        // Only models downloaded here: the others belong to foundry
        public async Task RemoveAsync(WritingModel model)
        {
            if (!model.IsManageable)
            {
                return;
            }

            (ICatalog publicCatalog, _) = await CatalogsAsync();
            if (await publicCatalog.GetModelVariantAsync(model.Id) is { } found)
            {
                await found.UnloadAsync();
                await found.RemoveFromCacheAsync();
            }
        }

        public async Task<string?> RunAsync(WritingTool tool, string text, IProgress<string>? status = null, CancellationToken? cancellationToken = null)
        {
            IModel model = (settings.WritingModelId is { Length: > 0 } id ? await FindAsync(id, cancellationToken) : null)
                ?? throw new InvalidOperationException(App.Localizer[LocalizationKeys.WritingTools.ChooseModel]);
            await LoadAsync(model, status, cancellationToken);

            status?.Report(App.Localizer[LocalizationKeys.WritingTools.Working]);
            using ChatSession chat = new(model);
            using Request request = new();

            // Editing needs no reasoning, which only makes it slower. Models that can skip it are asked to with /no_think,
            // which Qwen3 reads at the end of the user's message and SmolLM3 in the system's.
            string? folder = await PathOfAsync(model);
            string noThink = ModelReasoning.Of(model.Alias, folder is null ? null : ChatTemplate(folder)) == Reasoning.Optional ? " /no_think" : string.Empty;
            request.AddItem(new MessageItem(MessageRole.System, WritingPrompts.System + noThink));
            request.AddItem(new MessageItem(MessageRole.User, WritingPrompts.UserMessage(tool, text) + noThink));

            // Qwen's suggested sampling without reasoning, which suits other small models too
            request.SetOptions(new RequestOptions
            {
                Search = new SearchOptions
                {
                    DoSample = true,
                    Temperature = 0.7f,
                    TopP = 0.8f,
                    TopK = 20,
                    MaxOutputTokens = WritingPrompts.MaxOutputTokens(tool, text.Length),
                },
            });
            using Response response = await chat.ProcessRequestAsync(request, cancellationToken ?? CancellationToken.None);
            if (response.FinishReason == FinishReason.Length)
            {
                throw new InvalidOperationException(
                    App.Localizer[LocalizationKeys.WritingTools.Unfinished]);
            }

            // Reasoning comes as its own text when Foundry Local recognizes it, else in <think> tags in the answer
            string result = WritingPrompts.CleanResult(string.Concat(response.OfType<MessageItem>()
                .Where(message => message.Role == MessageRole.Assistant)
                .SelectMany(message => message.Parts.OfType<TextItem>())
                .Where(part => part.Type == TextItemType.Default)
                .Select(part => part.Text)));
            if (tool != WritingTool.Write && WritingPrompts.IsUnchanged(text, result))
            {
                throw new InvalidOperationException(
                    App.Localizer[LocalizationKeys.WritingTools.Unchanged]);
            }

            return result;
        }

        public Task ShutdownAsync()
        {
            if (_catalogs is { IsCompletedSuccessfully: true })
            {
                FoundryLocalManager.Instance.Shutdown();
            }

            return Task.CompletedTask;
        }

        public void Dispose()
        {
            if (_catalogs is { IsCompletedSuccessfully: true })
            {
                FoundryLocalManager.Instance.Dispose();
            }

            _loading.Dispose();
        }

        // Models installed with foundry are in the local catalog once registered
        private async Task<IModel?> FindAsync(string id, CancellationToken? cancellationToken = null)
        {
            (ICatalog publicCatalog, ICatalog local) = await CatalogsAsync();
            return await local.GetModelVariantAsync(id, cancellationToken)
                ?? await publicCatalog.GetModelVariantAsync(id, cancellationToken);
        }

        // Asked each time, since `foundry cache cd` moves it; null when foundry isn't installed
        private static async Task<string?> FoundryCacheAsync()
        {
            try
            {
                using Process process = Process.Start(new ProcessStartInfo("foundry", "cache location")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                })!;
                string output = await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();

                // The path comes inside a sentence
                return PathRegex().Matches(output)
                    .Select(match => match.Value.Trim())
                    .FirstOrDefault(Directory.Exists);
            }
            catch (Win32Exception)
            {
                return null;
            }
        }

        private static IEnumerable<string> ModelFolders(string cache)
        {
            return Directory.EnumerateFiles(cache, "genai_config.json", SearchOption.AllDirectories)
                .Select(file => Path.GetDirectoryName(file)!);
        }

        [GeneratedRegex(@"[A-Za-z]:\\[^\r\n""]+")]
        private static partial Regex PathRegex();

        // As Foundry Local says it: "... requires CUDAExecutionProvider which is not registered."
        [GeneratedRegex(@"requires (\w+ExecutionProvider) which is not registered")]
        private static partial Regex MissingProvider();
    }
}
