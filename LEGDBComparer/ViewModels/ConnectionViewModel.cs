using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LEGDBComparer.Models;
using LEGDBComparer.Services;

namespace LEGDBComparer.ViewModels;

public partial class ConnectionViewModel : ViewModelBase
{
    private readonly ConnectionHistoryService _history;
    private readonly SchemaComparerService _comparer;
    private readonly Guid _id;
    private bool _filling;

    public ConnectionViewModel(ConnectionHistoryService history, SchemaComparerService comparer,
        string title, DbConnectionConfig? initial)
    {
        _history = history;
        _comparer = comparer;
        Title = title;
        _id = initial?.Id ?? Guid.NewGuid();
        if (initial != null) Fill(initial);
    }

    public ObservableCollection<DbConnectionConfig> History { get; } = new();
    public ObservableCollection<string> Databases { get; } = new();
    public IReadOnlyList<ColorOption> Colors => ColorOption.Presets;

    /// <summary>La vista cierra la ventana con este resultado (null = cancelado).</summary>
    public Action<DbConnectionConfig?>? CloseRequested { get; set; }

    [ObservableProperty] public partial string Title { get; set; } = "Connection";
    [ObservableProperty] public partial DbConnectionConfig? SelectedHistory { get; set; }
    [ObservableProperty] public partial string Alias { get; set; } = "";
    [ObservableProperty] public partial ColorOption SelectedColor { get; set; } = ColorOption.Presets[0];
    [ObservableProperty] public partial string Server { get; set; } = "";
    [ObservableProperty] public partial string Database { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseSqlAuth))]
    public partial bool UseWindowsAuth { get; set; }

    [ObservableProperty] public partial string Username { get; set; } = "";
    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial bool RememberPassword { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = "";
    [ObservableProperty] public partial bool StatusIsError { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    public bool UseSqlAuth => !UseWindowsAuth;

    partial void OnUseWindowsAuthChanged(bool value)
    {
        if (value) RememberPassword = false;
    }

    partial void OnSelectedHistoryChanged(DbConnectionConfig? value)
    {
        if (value != null && !_filling) Fill(value);
    }

    private void Fill(DbConnectionConfig c)
    {
        _filling = true;
        Alias = c.Alias;
        SelectedColor = ColorOption.Presets.FirstOrDefault(o => string.Equals(o.Hex, c.ColorHex, StringComparison.OrdinalIgnoreCase))
                        ?? (string.IsNullOrWhiteSpace(c.ColorHex) ? ColorOption.Presets[0] : new ColorOption("Custom", c.ColorHex));
        Server = c.Server;
        Database = c.Database;
        UseWindowsAuth = c.UseWindowsAuth;
        Username = c.Username;
        Password = c.Password;
        RememberPassword = c.RememberPassword;
        _filling = false;
    }

    public async Task LoadHistoryAsync()
    {
        History.Clear();
        foreach (var c in await _history.LoadHistoryAsync()) History.Add(c);
    }

    private DbConnectionConfig BuildConfig() => new()
    {
        Id = _id,
        Alias = Alias.Trim(),
        ColorHex = SelectedColor.Hex,
        Server = Server.Trim(),
        Database = Database.Trim(),
        UseWindowsAuth = UseWindowsAuth,
        Username = UseWindowsAuth ? "" : Username.Trim(),
        Password = UseWindowsAuth ? "" : Password,
        RememberPassword = !UseWindowsAuth && RememberPassword,
        LastUsed = DateTime.Now
    };

    private bool Validate()
    {
        if (string.IsNullOrWhiteSpace(Server) || string.IsNullOrWhiteSpace(Database))
        {
            SetStatus("Server and Database are required.", true);
            return false;
        }
        if (!UseWindowsAuth && string.IsNullOrWhiteSpace(Username))
        {
            SetStatus("Enter the username.", true);
            return false;
        }
        return true;
    }

    private void SetStatus(string msg, bool error)
    {
        StatusMessage = msg;
        StatusIsError = error;
    }

    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        if (!Validate()) return;
        IsBusy = true;
        SetStatus("Testing connection...", false);
        try
        {
            var (ok, msg) = await _comparer.TestConnectionAsync(BuildConfig().BuildConnectionString());
            SetStatus(msg, !ok);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task LoadDatabasesAsync()
    {
        if (string.IsNullOrWhiteSpace(Server))
        {
            SetStatus("Enter the server first.", true);
            return;
        }
        if (!UseWindowsAuth && string.IsNullOrWhiteSpace(Username))
        {
            SetStatus("Enter the username and password first.", true);
            return;
        }
        IsBusy = true;
        SetStatus("Loading databases...", false);
        try
        {
            var cfg = BuildConfig();
            var dbs = await _comparer.ListDatabasesAsync(cfg.BuildConnectionString());
            var current = Database;
            Databases.Clear();
            foreach (var d in dbs) Databases.Add(d);
            Database = current;
            SetStatus($"{dbs.Count} database(s) found.", false);
        }
        catch (Exception ex)
        {
            SetStatus("Error: " + ex.Message, true);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SaveAndUseAsync()
    {
        if (!Validate()) return;
        var cfg = BuildConfig();
        try
        {
            await _history.SaveOrUpdateConnectionAsync(cfg);
        }
        catch (Exception ex)
        {
            SetStatus("Could not save history: " + ex.Message, true);
            return;
        }
        CloseRequested?.Invoke(cfg);
    }

    [RelayCommand]
    private async Task DeleteHistoryAsync()
    {
        if (SelectedHistory == null) return;
        var item = SelectedHistory;
        await _history.DeleteConnectionAsync(item.Id);
        History.Remove(item);
        SelectedHistory = null;
        SetStatus("Connection removed from history.", false);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(null);
}
