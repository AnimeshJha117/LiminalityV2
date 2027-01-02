using System;
using System.IO;
using System.Text.Json;
using LiminalityV2.Desktop.Models;

namespace LiminalityV2.Desktop.Services;

public sealed class NetworkSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string FilePath { get; }

    public NetworkSettingsService(string dataDir)
    {
        FilePath = Path.Combine(dataDir, "settings.json");
    }

    public NetworkSettings Load()
    {
        if (!File.Exists(FilePath))
            return new NetworkSettings();

        try
        {
            var json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<NetworkSettings>(json, JsonOptions) ?? new NetworkSettings();
            settings.Normalize();
            return settings;
        }
        catch
        {
            return new NetworkSettings();
        }
    }

    public void Save(NetworkSettings settings)
    {
        settings.Normalize();

        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(tempPath, FilePath, overwrite: true);
    }
}