using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiminalityV2.App;
using LiminalityV2.Crypto;
using System.IO;
using LiminalityV2.Crypto;

namespace LiminalityV2.Desktop.ViewModels;

public enum SetupMode { Welcome, Storage, Choose, Create, Restore, Done }

public sealed class WordItem
{
    public WordItem(int number, string text, Action? reroll)
    {
        Number = number;
        Text = text;
        CanReroll = reroll is not null;
        RerollCommand = new RelayCommand(() => reroll?.Invoke());
    }

    public int Number { get; }
    public string Text { get; }
    public bool CanReroll { get; }
    public IRelayCommand RerollCommand { get; }
}

public partial class SetupViewModel : ViewModelBase
{
    private IdentitySetup _setup;
    private StorageLocations _locations;
    private readonly IKeyProtector _protector;
    private readonly TaskCompletionSource<Identity> _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Identity? _identity;
    private Identity? _candidate;

    [ObservableProperty] private string _dataDirectoryDraft = "";
    [ObservableProperty] private string _filesDirectoryDraft = "";
    [ObservableProperty] private string _message = "";

    public bool IsDataDirectoryReadOnly => _locations.DataPathFromCommandLine;
    public bool IsFilesDirectoryReadOnly => _locations.FilesPathFromCommandLine;

    public SetupViewModel(IdentitySetup setup, StorageLocations locations, IKeyProtector protector)
    {
        _setup = setup;
        _locations = locations;
        _protector = protector;

        var defaultParent = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        DataDirectoryDraft = locations.DataPathFromCommandLine ? locations.DataDir : defaultParent;
        FilesDirectoryDraft = locations.FilesPathFromCommandLine ? locations.FilesDir : defaultParent;
        UpdateExistingNotice();
    }

    public Task<Identity> Completed => _completed.Task;
    [ObservableProperty] private bool _hasExisting;
    [ObservableProperty] private string _existingNotice = "";
    public ObservableCollection<WordItem> Words { get; } = new();

    [ObservableProperty] private SetupMode _mode = SetupMode.Welcome;
    [ObservableProperty] private string _confirmPrompt = "";
    [ObservableProperty] private string _confirmInput = "";
    [ObservableProperty] private string _restoreText = "";
    [ObservableProperty] private string _fingerprint = "";
    [ObservableProperty] private bool _hasCandidate;
    [ObservableProperty] private bool _isBusy;

    public bool IsWelcome => Mode == SetupMode.Welcome;
    public bool IsStorage => Mode == SetupMode.Storage;
    public bool IsChoose => Mode == SetupMode.Choose;
    public bool IsCreate => Mode == SetupMode.Create;
    public bool IsRestore => Mode == SetupMode.Restore;
    public bool IsDone => Mode == SetupMode.Done;

    partial void OnModeChanged(SetupMode value)
    {
        OnPropertyChanged(nameof(IsWelcome));
        OnPropertyChanged(nameof(IsStorage));
        OnPropertyChanged(nameof(IsChoose));
        OnPropertyChanged(nameof(IsCreate));
        OnPropertyChanged(nameof(IsRestore));
        OnPropertyChanged(nameof(IsDone));
    }

    // Typing different words invalidates a previous check.
    partial void OnRestoreTextChanged(string value)
    {
        _candidate = null;
        HasCandidate = false;
        Fingerprint = "";
    }

    [RelayCommand]
    private void StartCreate()
    {
        Message = "";
        Mode = SetupMode.Create;
        RefreshWords();
    }

    [RelayCommand]
    private void StartRestore()
    {
        Message = "";
        Mode = SetupMode.Restore;
    }
    
    [RelayCommand]
    private void Next()
    {
        if (Mode == SetupMode.Welcome)
            Mode = SetupMode.Storage;
    }
    
    [RelayCommand]
    private void Back()
    {
        if (IsBusy) return;

        Message = "";
        Mode = Mode switch
        {
            SetupMode.Choose => SetupMode.Welcome,
            SetupMode.Create or SetupMode.Restore => SetupMode.Choose,
            SetupMode.Storage => SetupMode.Welcome,
            _ => Mode
        };
    }

    [RelayCommand]
    private void RollAll()
    {
        _setup.RollAll();
        RefreshWords();
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (IsBusy) return;
        if (!_setup.ConfirmationMatches(ConfirmInput))
        {
            Message = "Words don't match.";
            return;
        }

        IsBusy = true;
        Message = "Creating your identity…";
        try
        {
            _identity = await _setup.CreateAsync();
            Fingerprint = IdentityFingerprint.Of(_identity.UserId);
            Message = "";
            Mode = SetupMode.Done;
        }
        catch (Exception ex)
        {
            Message = $"Couldn't save the identity: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CheckWordsAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        Message = "Checking…";
        try
        {
            var identity = await IdentitySetup.RestoreAsync(RestoreText);
            if (identity is null)
            {
                Message = "Invalid Words. Check the spelling and the order.";
                return;
            }

            _candidate = identity;
            Fingerprint = IdentityFingerprint.Of(identity.UserId);
            HasCandidate = true;
            Message = "";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ConfirmRestore()
    {
        if (_candidate is null) return;
        try
        {
            _setup.Commit(_candidate);
            _identity = _candidate;
            Message = "";
            Mode = SetupMode.Done;
        }
        catch (Exception ex)
        {
            Message = $"Couldn't save the identity: {ex.Message}";
        }
    }

    [RelayCommand]
    private void Finish()
    {
        if (_identity is not null) _completed.TrySetResult(_identity);
    }
    
    [RelayCommand]
    private void ContinueStorage()
    {
        try
        {
            var next = _locations;

            if (!_locations.DataPathFromCommandLine)
            {
                var dataDir = Path.Combine(DataDirectoryDraft, "LiminalityV2.AppData");

                next = next.WithDataDir(dataDir);
            }

            if (!_locations.FilesPathFromCommandLine)
            {
                var filesDir = Path.Combine(FilesDirectoryDraft, "LiminalityV2.Files");

                next = next.WithFilesDir(filesDir);
            }

            EnsureWritable(next.DataDir);
            EnsureWritable(next.FilesDir);

            next.SaveBootstrap();

            _locations = next;
            _setup = new IdentitySetup(new IdentityStore(Path.Combine(next.DataDir, "identity.key"), _protector));

            UpdateExistingNotice();
            Message = "";
            Mode = SetupMode.Choose;
        }
        catch (Exception ex)
        {
            Message = $"Couldn't use those folders: {ex.Message}";
        }
    }

    private void UpdateExistingNotice()
    {
        var existing = _setup.ExistingFingerprint;
        HasExisting = existing is not null;
        ExistingNotice = existing is null ? ""
            : $"This folder already has an identity ({existing}). Continuing retires it, but keeps its old key file.";
    }

    private static void EnsureWritable(string path)
    {
        Directory.CreateDirectory(path);
        var probe = Path.Combine(path, ".liminality-write-test-" + Guid.NewGuid().ToString("N"));

        File.WriteAllText(probe, "test");
        File.Delete(probe);
    }

    private void RefreshWords()
    {
        Words.Clear();
        var words = _setup.Words;
        for (var i = 0; i < words.Count; i++)
        {
            var index = i;
            Words.Add(new WordItem(i + 1, words[i], i < Passphrase.WordCount - 1 ? () => { _setup.RerollWord(index); RefreshWords(); } : null));
        }

        ConfirmInput = "";
        ConfirmPrompt = "To check your paper copy, type words " + string.Join(", ", _setup.ConfirmPositions.Select(p => $"#{p + 1}")) + " in that order, separated by spaces.";
    }
}