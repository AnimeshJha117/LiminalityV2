using System.Text.Json;

namespace LiminalityV2.App;

public sealed class StorageLocations
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string DataDir { get; }
    public string FilesDir { get; }
    public string BootstrapPath { get; }
    public bool DataPathFromCommandLine { get; }
    public bool FilesPathFromCommandLine { get; }

    private StorageLocations(
        string dataDir,
        string filesDir,
        string bootstrapPath,
        bool dataFromCommandLine,
        bool filesFromCommandLine)
    {
        DataDir = dataDir;
        FilesDir = filesDir;
        BootstrapPath = bootstrapPath;
        DataPathFromCommandLine = dataFromCommandLine;
        FilesPathFromCommandLine = filesFromCommandLine;
    }

    public static StorageLocations Resolve(string[] args)
    {
        var localAppData =
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrWhiteSpace(localAppData))
            throw new InvalidOperationException("Local AppData could not be found.");

        var defaultData = Normalize(Path.Combine(localAppData, "LiminalityV2"));
        var bootstrapPath = Path.Combine(defaultData, "locations.json");
        var saved = TryRead(bootstrapPath);

        var commandData = GetArgument(args, "--data", out var hasCommandData);
        var commandFiles = GetArgument(args, "--files", out var hasCommandFiles);

        var dataDir = hasCommandData
            ? Normalize(commandData!)
            : saved?.DataDir ?? defaultData;

        var filesDir = hasCommandFiles
            ? Normalize(commandFiles!)
            : saved?.FilesDir ?? Normalize(Path.Combine(dataDir, "files"));

        return new StorageLocations(dataDir, filesDir, bootstrapPath, hasCommandData, hasCommandFiles);
    }

    public StorageLocations WithDataDir(string path)
    {
        if (DataPathFromCommandLine)
            throw new InvalidOperationException("Data location is set by command line.");

        return new StorageLocations(
            Normalize(path), FilesDir, BootstrapPath,
            dataFromCommandLine: false,
            filesFromCommandLine: FilesPathFromCommandLine);
    }

    public StorageLocations WithFilesDir(string path)
    {
        if (FilesPathFromCommandLine)
            throw new InvalidOperationException("Attachments location is set by command line.");

        return new StorageLocations(
            DataDir, Normalize(path), BootstrapPath,
            dataFromCommandLine: DataPathFromCommandLine,
            filesFromCommandLine: false);
    }

    public void SaveBootstrap()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(BootstrapPath)!);
        var temp = BootstrapPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (var stream = new FileStream(
                       temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new BootstrapData
                {
                    DataDir = DataDir,
                    FilesDir = FilesDir
                }, JsonOptions);

                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, BootstrapPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static BootstrapData? TryRead(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            var saved = JsonSerializer.Deserialize<BootstrapData>(File.ReadAllText(path), JsonOptions);

            if (saved is null || string.IsNullOrWhiteSpace(saved.DataDir) || string.IsNullOrWhiteSpace(saved.FilesDir))
                return null;

            return new BootstrapData
            {
                DataDir = Normalize(saved.DataDir),
                FilesDir = Normalize(saved.FilesDir)
            };
        }
        catch
        {
            return null;
        }
    }

    private static string? GetArgument(
        string[] args, string name, out bool supplied)
    {
        var index = Array.IndexOf(args, name);
        supplied = index >= 0;

        if (!supplied)
            return null;

        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
            throw new ArgumentException($"{name} requires a directory path.");

        return args[index + 1];
    }

    private static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Storage path cannot be empty.", nameof(path));

        var full = Path.GetFullPath(path.Trim());

        if (full.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("UNC and device paths are not supported.", nameof(path));

        return Path.TrimEndingDirectorySeparator(full);
    }

    private sealed class BootstrapData
    {
        public string? DataDir { get; set; }
        public string? FilesDir { get; set; }
    }
}