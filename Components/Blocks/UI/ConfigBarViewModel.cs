using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamAssist.Components.Blocks.Model;
using StreamAssist.Core.Mvvm;
using StreamAssist.Core.Persistence;
using StreamAssist.Shell;

namespace StreamAssist.Components.Blocks.UI;



// a tab's config picker: the configs dropdown (picking one switches the whole tab to it), a name box with ＋ (a copy of
// the current config under that name) and － (deletes the current config, pressed twice). Changes only go through the
// model's ConfigSet, and the bar follows it, so a switch made anywhere else shows here too. At its right, Load backup…
// lists the tab's file's backups (newest first); pressing one arms it, pressing it again puts it back over the file
// (the current one backed up first) and restarts the app with it (AppRestart)
public partial class ConfigBarViewModel : ViewModelBase
{
    // private



    private readonly IConfigSet _configs;
    private readonly string? _fileName; // the tab's file in Config/ (without .json), null: no Load backup…
    private bool _isRefreshing; // the bar is showing the model, not the user picking

    [ObservableProperty] private string? _selectedName;
    [ObservableProperty] private string _newName;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DeleteText))] private bool _isDeleteArmed;
    [ObservableProperty] private bool _hasConfig; // － only shows while there's one to delete



    // public



    public ObservableCollection<string> Names { get; }
    public string DeleteText => IsDeleteArmed ? "Delete?" : "－";
    public bool CanLoadBackup => _fileName != null;
    public ObservableCollection<BackupItem> Backups { get; }
    public string BackupsHint => $"Replaces {_fileName}.json with a backup and restarts the app (the current one is backed up first)";



    // constructor



    public ConfigBarViewModel(IConfigSet configs, string? fileName = null)
    {
        _configs = configs;
        _fileName = fileName;
        Backups = [];
        _isRefreshing = false;
        _selectedName = null;
        _newName = "";
        _isDeleteArmed = false;
        _hasConfig = false;
        Names = [];

        Refresh();
        _configs.ListChanged += Refresh;
    }



    // ui events



    partial void OnSelectedNameChanged(string? value)
    {
        if (_isRefreshing || value == null || value == _configs.SelectedName) return;
        _configs.TrySelect(value);
    }



    [RelayCommand] private void OnCreatePressed()
    {
        if (_configs.TryCreate(NewName)) NewName = "";
    }



    // the first press arms it, the second deletes the current config
    [RelayCommand] private void OnDeletePressed()
    {
        if (_configs.SelectedName is not { } name) return;

        if (!IsDeleteArmed) IsDeleteArmed = true;
        else _configs.TryDelete(name);
    }



    // Load backup… opened: its backups as they are now, none armed
    [RelayCommand] private void OnLoadBackupPressed()
    {
        Backups.Clear();
        if (_fileName == null) return;
        foreach (var path in ConfigBackups.BackupsOf($"{_fileName}.json")) Backups.Add(new BackupItem(path));
    }



    // the first press arms a backup (any other one disarms), the second restores it and restarts
    [RelayCommand] private void OnRestorePressed(BackupItem backup)
    {
        if (_fileName == null) return;
        if (!backup.IsArmed)
        {
            foreach (var other in Backups) other.IsArmed = other == backup;
            return;
        }
        AppRestart.TryRestoreAndRestart(_fileName, backup.Path);
    }



    // model events



    private void Refresh()
    {
        _isRefreshing = true;

        // only rebuilt when the names changed: a switch picked in the dropdown also comes back here, and clearing the
        // list in the middle of the dropdown's own change would blank its selection (it ignores being set back then)
        if (!Names.SequenceEqual(_configs.Names))
        {
            Names.Clear();
            foreach (var name in _configs.Names) Names.Add(name);
        }

        SelectedName = _configs.SelectedName;
        HasConfig = _configs.SelectedName != null;
        IsDeleteArmed = false;

        _isRefreshing = false;
    }



    // disposal



    public override void Dispose() => _configs.ListChanged -= Refresh;
}



// one backup in Load backup…: when it was made and why ("Dec 10, 02:36  opened"), armed after the first press
public sealed partial class BackupItem(string path) : ObservableObject
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Text))] private bool _isArmed;

    public string Path { get; } = path;
    public string Text => IsArmed ? $"Restore {When} and restart?" : $"{When}  {Note}";

    private string When => DateTime.TryParseExact(System.IO.Path.GetFileNameWithoutExtension(Path)[..17], "yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
        ? at.ToString("MMM d, HH:mm", CultureInfo.CurrentCulture) : "";
    private string Note => System.IO.Path.GetFileNameWithoutExtension(Path) is { Length: > 18 } name ? name[18..] : "";
}
