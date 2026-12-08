# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

Run from the solution root (the folder containing `LEGDBComparer.slnx`), not from the project folder.

- Build: `dotnet build LEGDBComparer.slnx` (should stay at 0 errors, 0 warnings)
- Run: `dotnet run --project LEGDBComparer`
- No test project, no linter. No SQL Server in the dev environment, so compare/sync logic is verified only by compiling and a smoke launch.

## Stack

.NET 10, Avalonia 12 (Fluent2Theme), CommunityToolkit.Mvvm, Microsoft.Data.SqlClient. UI text is English. The app compares two SQL Server databases (Source -> Target) and syncs Source changes onto Target.

Avalonia specifics that bite:
- Compiled bindings are on by default (`AvaloniaUseCompiledBindingsByDefault`): every `DataTemplate` needs `x:DataType`.
- `[ObservableProperty]` uses the partial-property syntax (`public partial string X { get; set; }`), not fields.
- Clipboard needs `using Avalonia.Input.Platform;` for `SetTextAsync`.
- Use `PlaceholderText`, not `Watermark`. On `TextBox`, scrollbars are the attached `ScrollViewer.*ScrollBarVisibility`.

## Architecture

Composition root is `App.axaml.cs`: it builds the services by hand (no DI container) and hands them to `MainWindowViewModel`. `DialogService` opens the modal windows (connection, script preview, message, progress) over the main window.

**Services (all SQL lives here)**
- `SchemaComparerService`: loads a snapshot of each DB (INFORMATION_SCHEMA + `sys.*` + `sys.sql_modules`), diffs it, and generates the sync scripts. Each `SchemaComparisonResult` carries three script phases: `PreSyncSqlScript` (drops of FKs/indexes/extra modules), `MainSyncSqlScript`, `PostSyncSqlScript` (FK adds).
- `SyncExecutionService`: orders the phases into `SqlBatch`es (Pre -> tables -> indexes -> FKs -> modules), runs them in one `SqlTransaction`, rolls back on any error. Modules are retried in a loop until no progress, to resolve dependencies. Data sync uses parameterized `SqlStatement`s (`@p0..`); `ToScript()` renders literals only for the preview. `IDENTITY_INSERT` and `NOCHECK`/`CHECK` constraints are handled around data writes.
- `DataComparerService`: loads whole tables into memory and diffs by primary key. Tables without a PK, or with differing PKs, are not comparable. rowversion/hierarchyid/geography/geometry columns are excluded.
- `ConnectionHistoryService`: `%LocalAppData%/LEGDBComparer/connections.json`; password encrypted with ASP.NET DataProtection, only when "remember password" and not Windows auth.
- `TextDiff`: LCS line diff; `ToSideBySide` pairs it into rows (Source left, Target right) for the schema diff view.

**Schema script rules to preserve**
- Objects are matched by key; modules that exist in Target get `ALTER`, missing ones `CREATE OR ALTER`; a function whose kind changed (scalar/inline/table) is `DROP` + `CREATE`. `ModuleScript` skips comments/strings when rewriting the header.
- Table/column/index/FK scripts are guarded with `IF` + `COL_LENGTH`/`OBJECT_ID`/`sys.indexes`. FKs match by signature, not name. Index changes are DROP + CREATE.
- Scripts are GO-separated; the executor splits batches by regex.
- "Extra in Target" objects are unselected by default.
- Not compared: defaults, UNIQUE/CHECK constraints. IDENTITY/computed column changes emit a manual-intervention comment.

**ViewModels** (`MainWindowViewModel` is the hub)
- `RunWithProgressAsync` wraps every compare: modal `ProgressWindow` with percent and cancel (closing the window cancels). Services report via `IProgress<ProgressInfo>`.
- Tabs ("Compare Data" / "Compare Schema") have independent compare buttons and are disabled until both Source and Target are set (`HasConnections`). Swapping connections (`SwapConnectionsCommand`) clears all results.
- Before View Script / Apply on schema, `RevalidateSchemaAsync` re-reads Target and regenerates scripts, preserving the user's selection by key `"{ObjectType}|{ObjectName}"`, so stale CREATE/ALTER decisions do not run.
- Every path that executes against Target asks "Are you sure?"; after a successful sync the matching compare runs again automatically.
- Progress modal covers compares only, not sync execution.

**Views/Converters**: `StatusBrushConverter` and `DiffBrushConverter` map status/diff kind names ("Added", "Removed", "Changed", "Empty", "Same") to brushes; the diff template binds those kind strings.
