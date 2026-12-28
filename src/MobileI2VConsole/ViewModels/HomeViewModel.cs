
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MobileI2VConsole.Models;
using MobileI2VConsole.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MobileI2VConsole.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    private readonly IMediaPickerService _mediaPicker;
    private readonly IFileService _fileService;
    private readonly IModelManager _modelManager;

    [ObservableProperty]
    private string? selectedImagePath;

    [ObservableProperty]
    private string? promptText;

    [ObservableProperty]
    private ImageSource? imagePreview;

    [ObservableProperty]
    private bool isModelDownloaded;

    [ObservableProperty]
    private bool isDownloading;

    [ObservableProperty]
    private double downloadProgress;

    [ObservableProperty]
    private string downloadStatusText = "Checking models...";

    public ObservableCollection<PromptTemplate> PromptTemplates { get; } = new();

    public bool IsDownloadNeeded => !IsModelDownloaded;

    public HomeViewModel(
        IMediaPickerService mediaPicker,
        IFileService fileService,
        IModelManager modelManager)
    {
        _mediaPicker = mediaPicker;
        _fileService = fileService;
        _modelManager = modelManager;

        _ = LoadPromptTemplatesAsync();
        _ = CheckAndExtractModelsAsync();
    }

    partial void OnIsModelDownloadedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsDownloadNeeded));
    }

    partial void OnSelectedImagePathChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && File.Exists(value))
        {
            ImagePreview = ImageSource.FromFile(value);
        }
        else
        {
            ImagePreview = null;
        }
    }

    private async Task LoadPromptTemplatesAsync()
    {
        try
        {
            using var stream =
                await FileSystem.OpenAppPackageFileAsync("PromptTemplates.json");

            using var reader = new StreamReader(stream);

            var json = await reader.ReadToEndAsync();

            var templates =
                JsonSerializer.Deserialize<List<PromptTemplate>>(json);

            if (templates != null && templates.Count > 0)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    PromptTemplates.Clear();

                    foreach (var template in templates)
                    {
                        PromptTemplates.Add(template);
                    }
                });

                return;
            }
        }
        catch (Exception)
        {
            // Gunakan template bawaan jika file tidak tersedia.
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            PromptTemplates.Clear();

            PromptTemplates.Add(new PromptTemplate
            {
                Name = "Gentle Motion",
                Prompt = "gentle motion, smooth and subtle movement",
                Icon = "🌊"
            });

            PromptTemplates.Add(new PromptTemplate
            {
                Name = "Cinematic Pan",
                Prompt = "cinematic panning shot, slow camera movement",
                Icon = "🎬"
            });

            PromptTemplates.Add(new PromptTemplate
            {
                Name = "Epic Cinematic",
                Prompt = "epic cinematic camera movement, dramatic lighting, realistic atmosphere",
                Icon = "🎥"
            });
        });
    }

    [RelayCommand]
    private async Task PickImageAsync()
    {
        try
        {
            var result = await _mediaPicker.PickImageAsync();

            if (result != null)
            {
                SelectedImagePath = result.FullPath;
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlert(
                "Image Error",
                ex.Message,
                "OK");
        }
    }

    [RelayCommand]
    private async Task CaptureImageAsync()
    {
        try
        {
            var result = await _mediaPicker.CaptureImageAsync();

            if (result != null)
            {
                SelectedImagePath = result.FullPath;
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlert(
                "Camera Error",
                ex.Message,
                "OK");
        }
    }

    [RelayCommand]
    private void ApplyTemplate(PromptTemplate template)
    {
        if (template == null)
            return;

        PromptText = template.Prompt;
    }

    [RelayCommand]
    private async Task DownloadModelsAsync()
    {
        if (IsDownloading)
            return;

        IsDownloading = true;
        DownloadProgress = 0;
        DownloadStatusText = "Preparing model download...";

        try
        {
            var progress = new Progress<ModelStatus>(status =>
            {
                DownloadProgress = status.DownloadProgress;

                DownloadStatusText =
                    $"Downloading {status.ModelName}... {status.DownloadProgress:P0}";
            });

            var success = await _modelManager.DownloadModelsAsync(
                progress,
                CancellationToken.None);

            IsModelDownloaded = success;

            DownloadStatusText = success
                ? "All models ready"
                : "Model download failed";

            if (success)
            {
                DownloadProgress = 1;
            }
        }
        catch (Exception ex)
        {
            IsModelDownloaded = false;
            DownloadStatusText = $"Download failed: {ex.Message}";
        }
        finally
        {
            IsDownloading = false;
        }
    }

    [RelayCommand]
    private async Task GenerateAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedImagePath) ||
            !File.Exists(SelectedImagePath))
        {
            await Shell.Current.DisplayAlert(
                "No Image",
                "Please select a valid image first.",
                "OK");

            return;
        }

        if (!IsModelDownloaded)
        {
            await Shell.Current.DisplayAlert(
                "Models Not Ready",
                "Please download the AI models first.",
                "OK");

            return;
        }

        if (string.IsNullOrWhiteSpace(PromptText))
        {
            PromptText = "cinematic camera movement, realistic motion";
        }

        var request = new GenerationRequest
        {
            ImagePath = SelectedImagePath,
            Prompt = PromptText,
            Width = 1280,
            Height = 720,
            FrameCount = 17,
            Fps = 17,
            DiffusionSteps = 2
        };

        try
        {
            var serialized = JsonSerializer.Serialize(request);

            await Shell.Current.GoToAsync(
                "generation",
                new Dictionary<string, object>
                {
                    ["Request"] = serialized
                });
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlert(
                "Generation Error",
                ex.Message,
                "OK");
        }
    }

    [RelayCommand]
    private async Task CheckModelStatusAsync()
    {
        await CheckAndExtractModelsAsync();
    }

    private async Task CheckAndExtractModelsAsync()
    {
        try
        {
            await _fileService.InitializeAsync();

            var statuses = _modelManager.GetAllStatus();

            if (statuses == null || statuses.Count == 0)
            {
                IsModelDownloaded = false;
                DownloadStatusText = "No models found";
                return;
            }

            var allModelsExist = true;

            foreach (var status in statuses)
            {
                var modelPath = await _modelManager.GetModelPathAsync(
                    status.ModelName);

                if (!File.Exists(modelPath))
                {
                    allModelsExist = false;
                    break;
                }
            }

            IsModelDownloaded = allModelsExist;

            DownloadStatusText = allModelsExist
                ? "All models ready"
                : "Models need to be downloaded";
        }
        catch (Exception ex)
        {
            IsModelDownloaded = false;
            DownloadStatusText = $"Model check failed: {ex.Message}";
        }
    }
}
