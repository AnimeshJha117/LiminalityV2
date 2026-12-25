using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiminalityV2.Desktop.Models;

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

    public ThemeService(string dataDir)
    {
        FilePath = Path.Combine(dataDir, "theme.json");
    }

    public ThemeSettings Load() => TryLoadFrom(FilePath) ?? ThemeSettings.CreateDefault();

    public void Save(ThemeSettings settings) => SaveTo(FilePath, settings);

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