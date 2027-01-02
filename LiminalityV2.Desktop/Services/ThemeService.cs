using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiminalityV2.Desktop.Models;
using Avalonia.Platform;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace LiminalityV2.Desktop.Services;

public sealed class ThemeService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string FilePath { get; }
    public string DefaultBackgroundPath { get; }
    public string CustomBackgroundPath { get; }

    public ThemeService(string dataDir)
    {
        var backgroundDir = Path.Combine(dataDir, "backgrounds");
        Directory.CreateDirectory(backgroundDir);

        FilePath = Path.Combine(dataDir, "theme.json");
        DefaultBackgroundPath = Path.Combine(backgroundDir, "default.webp");
        CustomBackgroundPath = Path.Combine(backgroundDir, "custom-background.webp");

        if (!File.Exists(DefaultBackgroundPath))
        {
            using var source = AssetLoader.Open(new Uri("avares://LiminalityV2.Desktop/Assets/default.webp"));
            using var destination = File.Create(DefaultBackgroundPath);
            source.CopyTo(destination);
        }
    }

    public ThemeSettings Load()
    {
        var settings = TryLoadFrom(FilePath);
        if (settings is not null)
            return settings;

        settings = ThemeSettings.CreateDefault();
        settings.Background.ImagePath = DefaultBackgroundPath;
        return settings;
    }

    public void Save(ThemeSettings settings) => SaveTo(FilePath, settings);
    
    public string StoreBackgroundImage(string sourcePath)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);

        if (string.Equals(fullSourcePath, Path.GetFullPath(DefaultBackgroundPath), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fullSourcePath, Path.GetFullPath(CustomBackgroundPath), StringComparison.OrdinalIgnoreCase))
        {
            return fullSourcePath;
        }

        var tempPath = CustomBackgroundPath + ".tmp";

        try
        {
            using var image = Image.Load(sourcePath);

            image.Mutate(context => context.Resize(new ResizeOptions
            {
                Mode = ResizeMode.Max,
                Size = new Size(2560, 2560)
            }));

            image.Save(tempPath, new WebpEncoder { Quality = 82 });
            File.Move(tempPath, CustomBackgroundPath, overwrite: true);

            return CustomBackgroundPath;
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    public ThemeSettings Import(string sourcePath)
    {
        var json = File.ReadAllText(sourcePath);
        var loaded = JsonSerializer.Deserialize<ThemeSettings>(json, JsonOptions) ?? throw new InvalidDataException("Theme file was empty or invalid.");
        loaded.Normalize();
        return loaded;
    }

    public void Export(string destinationPath, ThemeSettings settings) => SaveTo(destinationPath, settings);

    private static ThemeSettings? TryLoadFrom(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<ThemeSettings>(json, JsonOptions);
            loaded?.Normalize();
            return loaded;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void SaveTo(string path, ThemeSettings settings)
    {
        settings.Normalize();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tempPath = path + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }
}