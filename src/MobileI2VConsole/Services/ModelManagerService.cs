
using Microsoft.Maui.Storage;
using Microsoft.ML.OnnxRuntime;
using MobileI2VConsole.Models;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;

namespace MobileI2VConsole.Services;

public class ModelManagerService : IModelManager, IDisposable
{
    private readonly IFileService _fileService;
    private readonly HttpClient _httpClient;

    private readonly ConcurrentDictionary<string, InferenceSession> _sessions = new();
    private readonly ConcurrentDictionary<string, ModelStatus> _status = new();

    private Dictionary<string, ModelManifestEntry>? _manifest;
    private OrtEnv? _ortEnv;

    private static readonly ModelInfo[] Models =
    {
        new("vae_encoder.onnx",
            "https://huggingface.co/hustvl/MobileI2V/resolve/main/vae_encoder.onnx", 1),

        new("qwen2_encoder.onnx",
            "https://huggingface.co/hustvl/MobileI2V/resolve/main/qwen2_encoder.onnx", 2),

        new("mobilei2v_unet.onnx",
            "https://huggingface.co/hustvl/MobileI2V/resolve/main/mobilei2v_unet.onnx", 3),

        new("turbo_vaed.onnx",
            "https://huggingface.co/hustvl/Turbo-VAED/resolve/main/turbo_vaed.onnx", 4)
    };

    private record ModelInfo(string Name, string Url, int Order);

    private record ModelManifestEntry(
        string FileName,
        long Size,
        string Sha256);

    public ModelManagerService(IFileService fileService)
    {
        _fileService = fileService;

        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(30)
        };

        foreach (var model in Models)
        {
            _status[model.Name] = new ModelStatus
            {
                ModelName = model.Name,
                DownloadProgress = 0,
                IsDownloaded = false,
                IsLoaded = false
            };
        }
    }

    // DOWNLOAD MODELS
    public async Task<bool> DownloadModelsAsync(
        IProgress<ModelStatus>? progress = null,
        CancellationToken ct = default)
    {
        await _fileService.InitializeAsync();

        var modelsDir = _fileService.GetModelsDirectory();

        Directory.CreateDirectory(modelsDir);

        await DownloadManifestAsync(ct);

        foreach (var model in Models.OrderBy(m => m.Order))
        {
            ct.ThrowIfCancellationRequested();

            var targetPath = Path.Combine(modelsDir, model.Name);

            if (File.Exists(targetPath))
            {
                var existingStatus = _status[model.Name] with
                {
                    IsDownloaded = true,
                    DownloadProgress = 1.0
                };

                _status[model.Name] = existingStatus;
                progress?.Report(existingStatus);
                continue;
            }

            var tempPath = targetPath + ".tmp";

            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using var response = await _httpClient.GetAsync(
                        model.Url,
                        HttpCompletionOption.ResponseHeadersRead,
                        ct);

                    response.EnsureSuccessStatusCode();

                    var total = response.Content.Headers.ContentLength ?? -1;

                    await using var stream =
                        await response.Content.ReadAsStreamAsync(ct);

                    await using var fileStream = File.Create(tempPath);

                    var buffer = new byte[81920];
                    long bytesRead = 0;
                    int read;

                    while ((read = await stream.ReadAsync(buffer, ct)) > 0)
                    {
                        await fileStream.WriteAsync(
                            buffer.AsMemory(0, read), ct);

                        bytesRead += read;

                        if (total > 0)
                        {
                            var status = _status[model.Name] with
                            {
                                DownloadProgress = (double)bytesRead / total
                            };

                            _status[model.Name] = status;
                            progress?.Report(status);
                        }
                    }

                    await fileStream.FlushAsync(ct);

                    if (_manifest?.TryGetValue(model.Name, out var entry) == true
                        && !string.IsNullOrWhiteSpace(entry.Sha256))
                    {
                        var hash = await ComputeSha256Async(tempPath);

                        if (!string.Equals(
                            hash,
                            entry.Sha256,
                            StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException(
                                $"SHA256 mismatch: {model.Name}");
                        }
                    }

                    File.Move(tempPath, targetPath, true);

                    var completedStatus = _status[model.Name] with
                    {
                        IsDownloaded = true,
                        DownloadProgress = 1.0
                    };

                    _status[model.Name] = completedStatus;
                    progress?.Report(completedStatus);

                    break;
                }
                catch (OperationCanceledException)
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);

                    throw;
                }
                catch
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);

                    if (attempt == 3)
                        throw;

                    await Task.Delay(1000 * attempt, ct);
                }
            }
        }

        return true;
    }

    // LOAD MODEL
    public async Task<bool> LoadModelAsync(
        string modelName,
        CancellationToken ct = default)
    {
        if (_sessions.ContainsKey(modelName))
            return true;

        ct.ThrowIfCancellationRequested();

        var modelPath = await GetModelPathAsync(modelName);

        if (!File.Exists(modelPath))
            return false;

        try
        {
            _ortEnv ??= OrtEnv.Instance();

            using var options = new SessionOptions();

            try
            {
                options.AppendExecutionProvider_Nnapi(0);
            }
            catch
            {
                // CPU fallback
            }

            var session = new InferenceSession(modelPath, options);

            _ = session.InputMetadata;

            if (!_sessions.TryAdd(modelName, session))
            {
                session.Dispose();
                return _sessions.ContainsKey(modelName);
            }

            _status[modelName] = _status[modelName] with
            {
                IsDownloaded = true,
                IsLoaded = true
            };

            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"Model loading failed: {modelName}: {ex}");

            _status[modelName] = _status[modelName] with
            {
                IsLoaded = false
            };

            return false;
        }
    }

    // UNLOAD MODEL
    public Task UnloadModelAsync(string modelName)
    {
        if (_sessions.TryRemove(modelName, out var session))
        {
            session.Dispose();

            _status[modelName] = _status[modelName] with
            {
                IsLoaded = false
            };
        }

        return Task.CompletedTask;
    }

    // STATUS
    public bool IsModelDownloaded(string modelName)
    {
        return _status.TryGetValue(modelName, out var status)
            && status.IsDownloaded;
    }

    public bool IsModelLoaded(string modelName)
    {
        return _status.TryGetValue(modelName, out var status)
            && status.IsLoaded;
    }

    public bool TryGetSession(
        string modelName,
        out InferenceSession session)
    {
        return _sessions.TryGetValue(modelName, out session!);
    }

    public IReadOnlyList<ModelStatus> GetAllStatus()
    {
        return Models
            .Select(model => _status[model.Name])
            .ToList()
            .AsReadOnly();
    }

    // MODEL PATH
    public async Task<string> GetModelPathAsync(string modelName)
    {
        await _fileService.InitializeAsync();

        var modelsDir = _fileService.GetModelsDirectory();

        return Path.Combine(modelsDir, modelName);
    }

    // CLEAR CACHE
    public async Task ClearCacheAsync()
    {
        foreach (var model in Models)
        {
            await UnloadModelAsync(model.Name);
        }

        await _fileService.InitializeAsync();

        var directory = _fileService.GetModelsDirectory();

        if (Directory.Exists(directory))
        {
            foreach (var file in Directory.GetFiles(directory))
            {
                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // Ignore individual deletion errors
                }
            }
        }

        foreach (var model in Models)
        {
            _status[model.Name] = _status[model.Name] with
            {
                IsDownloaded = false,
                DownloadProgress = 0,
                IsLoaded = false
            };
        }
    }

    // MANIFEST
    private async Task DownloadManifestAsync(CancellationToken ct)
    {
        const string manifestUrl =
            "https://huggingface.co/hustvl/MobileI2V/resolve/main/models_manifest.json";

        try
        {
            var json = await _httpClient.GetStringAsync(manifestUrl, ct);

            _manifest =
                JsonSerializer.Deserialize<Dictionary<string, ModelManifestEntry>>(json);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            _manifest = null;
        }
    }

    // SHA256
    private static async Task<string> ComputeSha256Async(string filePath)
    {
        await using var stream = File.OpenRead(filePath);

        using var sha256 = SHA256.Create();

        var hash = await sha256.ComputeHashAsync(stream);

        return Convert.ToHexStringLower(hash);
    }

    // DISPOSE
    public void Dispose()
    {
        foreach (var session in _sessions.Values)
        {
            session.Dispose();
        }

        _sessions.Clear();
        _httpClient.Dispose();
    }
}
