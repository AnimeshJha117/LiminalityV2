using System;
using System.IO;
using System.Text.Json;
using LiminalityV2.Desktop.Models;

namespace LiminalityV2.Desktop.Services;

public sealed class UiStateService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string FilePath { get; }

    public UiStateService(string dataDir)
    {
        FilePath = Path.Combine(dataDir, "ui-state.json");
    }

    public UiState Load()
    {
        if (!File.Exists(FilePath)) return UiState.CreateDefault();
        try
        {
            var json = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<UiState>(json, JsonOptions);
            if (loaded is null) return UiState.CreateDefault();
            loaded.Normalize();
            return loaded;
        }
        catch (Exception)
        {
            return UiState.CreateDefault();
        }
    }

    public void Save(UiState state)
    {
        state.Normalize();
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tempPath = FilePath + ".tmp";
        var json = JsonSerializer.Serialize(state, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, FilePath, overwrite: true);
    }
}