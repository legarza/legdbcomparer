using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LEGDBComparer.Models;
using LEGDBComparer.Services;

namespace LEGDBComparer.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly DialogService _dialogs;
    private readonly SchemaComparerService _schemaService;
    private readonly DataComparerService _dataService;
    private readonly SyncExecutionService _syncService;

    private List<TableDataSummary> _allTables = new();
    private List<SchemaComparisonResult> _allSchema = new();

    public MainWindowViewModel(DialogService dialogs, SchemaComparerService schemaService,
        DataComparerService dataService, SyncExecutionService syncService)
    {
        _dialogs = dialogs;
        _schemaService = schemaService;
        _dataService = dataService;
        _syncService = syncService;
    }

    [RelayCommand(CanExecute = nameof(CanSwap))]
    private void SwapConnections()
    {
        (Source, Target) = (Target, Source);
        ResetResults();
        StatusText = "Source and Target swapped. Run a new comparison.";
    }

    private bool CanSwap => !IsBusy && Source != null && Target != null;

    private void ResetResults()
    {
        _allTables = new();
        _allSchema = new();
        FilteredTables.Clear();
        FilteredSchema.Clear();
        DiffRows.Clear();
        SelectedTable = null;
        SelectedSchemaItem = null;
        SelectedSchemaScript = "";
        DataSummaryText = "Not compared.";
        SchemaSummaryText = "Not compared.";
    }

    // ── filtros ──
    public IReadOnlyList<string> DataFilters { get; } = new[] { "All", "Only with differences" };
    public IReadOnlyList<string> TypeFilters { get; } = new[] { "All", "Table", "View", "Procedure", "Function", "Trigger", "Index" };
    public IReadOnlyList<string> StatusFilters { get; } = new[]
        { "All", "Only differences", SchemaStatus.Different, SchemaStatus.MissingInTarget, SchemaStatus.ExtraInTarget, SchemaStatus.Identical };

    public ObservableCollection<TableDataSummary> FilteredTables { get; } = new();
    public ObservableCollection<SchemaComparisonResult> FilteredSchema { get; } = new();

    // ── estado ──
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceSummary), nameof(SourceTitle), nameof(SourceDetail), nameof(SourceAccent), nameof(CanCompare), nameof(HasConnections))]
    [NotifyCanExecuteChangedFor(nameof(CompareDataCommand), nameof(CompareSchemaCommand), nameof(SwapConnectionsCommand))]
    public partial DbConnectionConfig? Source { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetSummary), nameof(TargetTitle), nameof(TargetDetail), nameof(TargetAccent), nameof(CanCompare), nameof(HasConnections))]
    [NotifyCanExecuteChangedFor(nameof(CompareDataCommand), nameof(CompareSchemaCommand), nameof(SwapConnectionsCommand))]
    public partial DbConnectionConfig? Target { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotBusy))]
    [NotifyCanExecuteChangedFor(nameof(CompareDataCommand), nameof(CompareSchemaCommand))]
    [NotifyCanExecuteChangedFor(nameof(SwapConnectionsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ViewDataScriptCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDataCommand))]
    [NotifyCanExecuteChangedFor(nameof(ViewSchemaScriptCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplySchemaCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string StatusText { get; set; } = "Select a Source and a Target connection.";
    [ObservableProperty] public partial string DataFilter { get; set; } = "Only with differences";
    [ObservableProperty] public partial string TypeFilter { get; set; } = "All";
    [ObservableProperty] public partial string StatusFilter { get; set; } = "All";
    [ObservableProperty] public partial TableDataSummary? SelectedTable { get; set; }
    [ObservableProperty] public partial SchemaComparisonResult? SelectedSchemaItem { get; set; }
    [ObservableProperty] public partial string SelectedSchemaScript { get; set; } = "";

    public ObservableCollection<SideBySideRow> DiffRows { get; } = new();

    partial void OnSelectedSchemaItemChanged(SchemaComparisonResult? value)
    {
        DiffRows.Clear();
        SelectedSchemaScript = value?.SyncSqlScript ?? "";
        if (value == null) return;
        foreach (var row in TextDiff.ToSideBySide(TextDiff.Compute(value.SourceDefinition, value.TargetDefinition))) DiffRows.Add(row);
    }
    [ObservableProperty] public partial string DataSummaryText { get; set; } = "Not compared.";
    [ObservableProperty] public partial string SchemaSummaryText { get; set; } = "Not compared.";

    public string SourceSummary => Source?.Summary ?? "(not selected)";
    public string TargetSummary => Target?.Summary ?? "(not selected)";

    /// <summary>Bold line of each header card: the user's name when set, else server/database.</summary>
    public string SourceTitle => Source == null ? "(not selected)" : string.IsNullOrWhiteSpace(Source.Alias) ? Source.Summary : Source.Alias;
    public string TargetTitle => Target == null ? "(not selected)" : string.IsNullOrWhiteSpace(Target.Alias) ? Target.Summary : Target.Alias;

    /// <summary>Server/database shown under the name; hidden when no name is set (the title already shows it).</summary>
    public string SourceDetail => Source != null && !string.IsNullOrWhiteSpace(Source.Alias) ? Source.Summary : "";
    public string TargetDetail => Target != null && !string.IsNullOrWhiteSpace(Target.Alias) ? Target.Summary : "";

    public Avalonia.Media.IBrush? SourceAccent => Source?.AccentBrush;
    public Avalonia.Media.IBrush? TargetAccent => Target?.AccentBrush;
    public bool HasConnections => Source != null && Target != null;
    public bool NotBusy => !IsBusy;
    public bool CanCompare => Source != null && Target != null && !IsBusy;

    partial void OnDataFilterChanged(string value) => ApplyDataFilter();
    partial void OnTypeFilterChanged(string value) => ApplySchemaFilter();
    partial void OnStatusFilterChanged(string value) => ApplySchemaFilter();

    // ── conexiones ──
    [RelayCommand]
    private async Task SelectSourceAsync()
    {
        var cfg = await _dialogs.ShowConnectionAsync("Source Connection", Source);
        if (cfg != null) Source = cfg;
    }

    [RelayCommand]
    private async Task SelectTargetAsync()
    {
        var cfg = await _dialogs.ShowConnectionAsync("Target Connection", Target);
        if (cfg != null) Target = cfg;
    }

    // ── helpers ──
    private IProgress<string> StatusProgress => new Progress<string>(s => StatusText = s);

    private async Task<bool> RunBusyAsync(string title, Func<Task> work)
    {
        IsBusy = true;
        try
        {
            await work();
            return true;
        }
        catch (Exception ex)
        {
            StatusText = "Error: " + ex.Message;
            await _dialogs.ShowMessageAsync(title, ex.Message);
            return false;
        }
        finally { IsBusy = false; }
    }

    // ── comparar ──
    /// <summary>Runs work behind a modal with percent progress and a Cancel button.</summary>
    private async Task<bool> RunWithProgressAsync(string title, Func<IProgress<ProgressInfo>, CancellationToken, Task> work)
    {
        using var vm = new ProgressViewModel(title);
        IsBusy = true;
        var dialogTask = _dialogs.ShowProgressAsync(vm);
        Exception? error = null;
        var ok = false;
        try
        {
            await work(vm.Progress, vm.Token);
            ok = true;
        }
        catch (Exception ex) when (ex is OperationCanceledException || vm.Token.IsCancellationRequested)
        {
            StatusText = "Comparison cancelled.";
        }
        catch (Exception ex) { error = ex; }
        finally
        {
            vm.Close();
            try { await dialogTask; } catch { /* window already closed */ }
            IsBusy = false;
        }
        if (error != null)
        {
            StatusText = "Error: " + error.Message;
            await _dialogs.ShowMessageAsync(title, error.Message);
        }
        return ok;
    }

    private async Task<List<SchemaComparisonResult>> FetchSchemaAsync(IProgress<ProgressInfo> progress, CancellationToken ct)
    {
        var res = await _schemaService.CompareFullSchemaAsync(
            Source!.BuildConnectionString(), Target!.BuildConnectionString(), progress, ct);
        _allSchema = res;
        SchemaSummaryText = $"{res.Count} objects, {res.Count(r => r.HasDifference)} with differences";
        return res;
    }

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private async Task CompareSchemaAsync()
    {
        if (await RunWithProgressAsync("Comparing schema", async (progress, ct) => await FetchSchemaAsync(progress, ct)))
        {
            ApplySchemaFilter();
            StatusText = "Schema comparison complete. " + SchemaSummaryText;
        }
    }

    private static string SchemaKey(SchemaComparisonResult r) => $"{r.ObjectType}|{r.ObjectName}".ToLowerInvariant();

    /// <summary>
    /// Re-reads Target right before applying so each object gets the right statement
    /// (CREATE if it is missing now, ALTER if it exists). Returns null if cancelled/failed.
    /// </summary>
    private async Task<List<SchemaComparisonResult>?> RevalidateSchemaAsync()
    {
        var previous = _allSchema.ToDictionary(SchemaKey, r => r);
        var wanted = SelectedSchema().Select(SchemaKey).ToHashSet();
        if (!await RunWithProgressAsync("Re-checking Target before applying",
                async (progress, ct) => await FetchSchemaAsync(progress, ct)))
            return null;

        var changed = 0;
        foreach (var r in _allSchema)
        {
            var key = SchemaKey(r);
            r.IsSelected = wanted.Contains(key) && r.HasDifference;
            if (wanted.Contains(key) && previous.TryGetValue(key, out var old) && old.Status != r.Status) changed++;
        }
        ApplySchemaFilter();
        var sel = SelectedSchema();
        StatusText = changed > 0
            ? $"Re-checked Target: {changed} selected object(s) changed state since the last comparison; scripts were regenerated."
            : "Re-checked Target: scripts are up to date.";
        if (sel.Count == 0)
            await _dialogs.ShowMessageAsync("Apply schema", "Nothing left to apply: the selected objects already match in Target.");
        return sel.Count == 0 ? null : sel;
    }

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private async Task CompareDataAsync()
    {
        if (await RunWithProgressAsync("Comparing data", async (progress, ct) =>
            {
                var res = await _dataService.CompareAllTablesDataAsync(
                    Source!.BuildConnectionString(), Target!.BuildConnectionString(), progress, ct);
                _allTables = res;
                var noPk = res.Count(t => !t.HasPrimaryKey);
                DataSummaryText = $"{res.Count} tables, {res.Count(t => t.HasDifferences)} with differences"
                                  + (noPk > 0 ? $", {noPk} not comparable" : "");
            }))
        {
            ApplyDataFilter();
            StatusText = "Data comparison complete. " + DataSummaryText;
        }
    }

    private void ApplyDataFilter()
    {
        var prev = SelectedTable;
        var q = DataFilter == "All" ? _allTables : _allTables.Where(t => t.HasDifferences).ToList();
        FilteredTables.Clear();
        foreach (var t in q) FilteredTables.Add(t);
        SelectedTable = prev != null && FilteredTables.Contains(prev) ? prev : FilteredTables.FirstOrDefault();
    }

    private void ApplySchemaFilter()
    {
        IEnumerable<SchemaComparisonResult> q = _allSchema;
        if (TypeFilter != "All") q = q.Where(r => r.TypeLabel == TypeFilter);
        q = StatusFilter switch
        {
            "All" => q,
            "Only differences" => q.Where(r => r.HasDifference),
            var s => q.Where(r => r.Status == s)
        };
        FilteredSchema.Clear();
        foreach (var r in q) FilteredSchema.Add(r);
    }

    // ── DATOS ──
    private bool HasDataSelection() =>
        _allTables.Any(t => t.IsSelected && t.HasPrimaryKey && t.Differences.Any(d => d.IsSelected));

    [RelayCommand]
    private void SelectAllData()
    {
        foreach (var t in FilteredTables)
        {
            t.IsSelected = t.HasDifferences;
            foreach (var d in t.Differences) d.IsSelected = true;
        }
    }

    [RelayCommand]
    private void SelectNoneData()
    {
        foreach (var t in FilteredTables) t.IsSelected = false;
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ViewDataScriptAsync()
    {
        if (!HasDataSelection())
        {
            await _dialogs.ShowMessageAsync("Data script", "No tables/rows with differences are selected.");
            return;
        }
        var script = _syncService.BuildDataScript(_allTables);
        if (await _dialogs.ShowScriptPreviewAsync("Data SQL script", script)
            && await _dialogs.ConfirmAsync("Are you sure?",
                $"The data changes will be executed on:\n\n{Target!.Label}\n\nThis modifies the Target database. Are you sure you want to continue?"))
            await ExecuteDataSyncAsync();
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ApplyDataAsync()
    {
        if (!HasDataSelection())
        {
            await _dialogs.ShowMessageAsync("Apply data", "No tables/rows with differences are selected.");
            return;
        }
        var tables = _allTables.Where(t => t.IsSelected && t.HasPrimaryKey).ToList();
        var rows = tables.Sum(t => t.Differences.Count(d => d.IsSelected));
        var ok = await _dialogs.ConfirmAsync("Confirm data sync",
            $"{rows} row change(s) in {tables.Count(t => t.Differences.Any(d => d.IsSelected))} table(s) will be applied to:\n\n" +
            $"{Target!.Label}\n\nThe operation is transactional (rollback on error). Are you sure you want to continue?");
        if (ok) await ExecuteDataSyncAsync();
    }

    private async Task ExecuteDataSyncAsync()
    {
        DataSyncResult? result = null;
        var success = await RunBusyAsync("Data sync", async () =>
        {
            result = await _syncService.ExecuteDataSyncAsync(Target!.BuildConnectionString(), _allTables, StatusProgress);
        });
        if (success && result != null)
        {
            await CompareDataAsync();
            StatusText = $"Data synced: {result.Inserted} inserted, {result.Updated} updated, {result.Deleted} deleted. {DataSummaryText}";
            await _dialogs.ShowMessageAsync("Data sync",
                $"Completed.\nInserted: {result.Inserted}\nUpdated: {result.Updated}\nDeleted: {result.Deleted}\n\nRe-comparison result: {DataSummaryText}");
        }
    }

    // ── ESQUEMA ──
    private List<SchemaComparisonResult> SelectedSchema() =>
        _allSchema.Where(r => r.IsSelected && r.HasDifference).ToList();

    [RelayCommand]
    private void SelectAllSchema()
    {
        foreach (var r in FilteredSchema) r.IsSelected = r.HasDifference;
    }

    [RelayCommand]
    private void SelectNoneSchema()
    {
        foreach (var r in FilteredSchema) r.IsSelected = false;
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ViewSchemaScriptAsync()
    {
        if (SelectedSchema().Count == 0)
        {
            await _dialogs.ShowMessageAsync("Schema script", "No objects with differences are selected.");
            return;
        }
        var sel = await RevalidateSchemaAsync();
        if (sel == null) return;
        if (await _dialogs.ShowScriptPreviewAsync("Schema SQL script", _syncService.BuildSchemaScript(sel))
            && await _dialogs.ConfirmAsync("Are you sure?",
                $"{sel.Count} schema change(s) will be executed on:\n\n{Target!.Label}\n\nThis modifies the Target database. Are you sure you want to continue?"))
            await ExecuteSchemaSyncAsync(sel);
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task ApplySchemaAsync()
    {
        if (SelectedSchema().Count == 0)
        {
            await _dialogs.ShowMessageAsync("Apply schema", "No objects with differences are selected.");
            return;
        }
        var sel = await RevalidateSchemaAsync();
        if (sel == null) return;
        var drops = sel.Count(r => r.Status == SchemaStatus.ExtraInTarget);
        var ok = await _dialogs.ConfirmAsync("Confirm schema sync",
            $"{sel.Count} schema change(s) will be applied to:\n\n{Target!.Label}" +
            (drops > 0 ? $"\n\nWARNING: {drops} object(s) will be DROPPED from Target." : "") +
            "\n\nThe operation is transactional (rollback on error). Are you sure you want to continue?");
        if (ok) await ExecuteSchemaSyncAsync(sel);
    }

    private async Task ExecuteSchemaSyncAsync(List<SchemaComparisonResult> sel)
    {
        var success = await RunBusyAsync("Schema sync", async () =>
        {
            await _syncService.ExecuteSchemaSyncAsync(Target!.BuildConnectionString(), sel, StatusProgress);
        });
        if (success)
        {
            await CompareSchemaAsync();
            StatusText = "Schema synced. " + SchemaSummaryText;
            await _dialogs.ShowMessageAsync("Schema sync",
                $"Completed ({sel.Count} objects).\n\nRe-comparison result: {SchemaSummaryText}");
        }
    }
}
