# LEGDBComparer

Desktop app that compares the **schema** and **data** of two SQL Server databases (Source -> Target) and applies the Source changes onto the Target.

Built with .NET 10, Avalonia 12 (MVVM, CommunityToolkit.Mvvm) and Microsoft.Data.SqlClient. It runs on Windows, macOS and Linux and follows the host OS light/dark theme and UI font.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (the project targets `net10.0`)
- Network access to a SQL Server instance (the app only connects to SQL Server)

## Installation

```bash
git clone <repository-url>
cd legdbcomparer
dotnet build LEGDBComparer.slnx
```

Run all commands from the solution root (the folder containing `LEGDBComparer.slnx`).

## Run

```bash
dotnet run --project LEGDBComparer
```

### Install for the current user

The scripts download the source from GitHub, build a self-contained release for your OS/architecture and install it without admin rights. The .NET 10 SDK is needed only to build; the installed app does not need it. Linux/macOS also need `curl` and `tar` (or `git`).

**Linux / macOS**

```bash
curl -fsSL https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.sh | bash
# a specific branch or tag:
curl -fsSL https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.sh | bash -s -- --ref v1.0.0
# uninstall:
curl -fsSL https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.sh | bash -s -- --uninstall
```

**Windows (PowerShell)**

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.ps1)))
# a specific branch or tag:
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.ps1))) -Ref v1.0.0
# uninstall:
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.ps1))) -Uninstall
```

From a local clone the same scripts build the code in the clone instead of downloading: `./scripts/install.sh [--ref <name>] [--uninstall]` or `.\scripts\install.ps1 [-Ref <name>] [-Uninstall]`. `--ref`/`-Ref` is ignored for a clone.

Review a script before piping it to your shell.

- **Linux:** installs to `~/.local/opt/LEGDBComparer`, adds a `legdbcomparer` command in `~/.local/bin` and an application-menu entry with icon.
- **macOS:** creates `~/Applications/LEGDBComparer.app` (with the icon from `packaging/macos/app.icns`). The app is unsigned; the script clears the quarantine flag for the local build.
- **Windows:** installs to `%LocalAppData%\Programs\LEGDBComparer` and creates a Start Menu shortcut. If scripts are blocked, run `powershell -ExecutionPolicy Bypass -File .\scripts\install.ps1`.

Uninstalling keeps your saved connections (see "Stored data").

Publish a self-contained build for a given platform (examples):

```bash
dotnet publish LEGDBComparer -c Release -r win-x64
dotnet publish LEGDBComparer -c Release -r osx-arm64
dotnet publish LEGDBComparer -c Release -r linux-x64
```

## Usage

1. Click **Select Source...** and **Select Target...**. In the connection window pick a saved connection or fill in:
   - **Server** (e.g. `localhost\SQLEXPRESS` or `host,1433`)
   - **Windows Authentication**, or **Username** / **Password**
   - **Database**: type a name, or click **Load Databases** to list the databases on the server
   - **Remember password** (SQL authentication only)
   - **Test Connection**, then **Save and Use**
2. The **Compare Data** and **Compare Schema** tabs stay disabled until both Source and Target are set. **Swap** exchanges them and clears all results.
3. Each tab has its own compare button. A modal shows progress in percent and can be cancelled.
4. **Compare Schema** lists tables, views, procedures, functions, triggers and indexes with status Identical / Different / Missing in Target / Extra in Target. Selecting an object shows a side-by-side diff (Source left, Target right) and its sync script.
5. **Compare Data** lists tables with new / modified / deleted row counts; select a table to see each row difference.
6. **View SQL Script** previews the script (copy, or confirm and execute). **Apply ... Changes to Target** runs it. Both ask "Are you sure?" before touching the Target.
7. After a successful sync the same comparison runs again automatically.

### Behavior to know

- Schema sync runs in a single transaction and rolls back on any error. Before View Script / Apply, the Target is re-read so scripts match its current state.
- Existing views, procedures, functions and triggers get `ALTER`; missing ones get `CREATE OR ALTER` (needs SQL Server 2016 SP1 or later). A function whose kind changes (scalar / inline / table) is dropped and recreated. Index changes are `DROP` + `CREATE`.
- "Extra in Target" objects are unselected by default; applying them drops them from the Target.
- Data sync is transactional, handles `IDENTITY_INSERT`, and disables/re-enables constraints around the writes.
- Not compared: column defaults, UNIQUE and CHECK constraints. IDENTITY and computed-column changes produce a comment asking for manual intervention.
- Data compare needs a primary key. Tables without one, or with different primary keys, are listed as not comparable. `timestamp`/`rowversion`, `hierarchyid`, `geography` and `geometry` columns are excluded. Whole tables are loaded in memory.
- Connections use `TrustServerCertificate=true` and a 15 second connect timeout.
- **Windows Authentication** works out of the box only on Windows. On Linux and macOS use SQL authentication unless Kerberos is configured.

## Environment variables

The app reads **no** application-specific environment variables. The only OS-level setting that affects it is where per-user data is stored (see below): .NET resolves that folder from the OS, and on Linux/macOS it honors `XDG_DATA_HOME` when set.

## Stored data

Per-user data lives in a `LEGDBComparer` folder under the OS local application data directory:

| OS | Location |
| --- | --- |
| Windows | `%LocalAppData%\LEGDBComparer\` |
| Linux / macOS | `$XDG_DATA_HOME/LEGDBComparer/`, default `~/.local/share/LEGDBComparer/` |

- `connections.json`: connection history. Passwords are saved only when **Remember password** is checked and Windows Authentication is off, and they are encrypted with ASP.NET Core DataProtection.
- `keys/`: DataProtection keys (additionally protected with DPAPI on Windows). Deleting this folder makes saved passwords unrecoverable.

## Project layout

```
LEGDBComparer.slnx
scripts/                       install.sh (Linux/macOS), install.ps1 (Windows)
packaging/                     macOS .icns and Linux .png icons used by the installers
LEGDBComparer/
  Program.cs, App.axaml(.cs)   entry point and composition root (services built by hand)
  Models/                      connection config, schema/data comparison results
  Services/                    SchemaComparerService, DataComparerService,
                               SyncExecutionService, ConnectionHistoryService,
                               DialogService, TextDiff
  ViewModels/                  MainWindowViewModel is the hub
  Views/, Converters/          Avalonia windows and brush converters
```

There is no test project. Compare and sync logic has not been verified against a live SQL Server in this repository's development environment.

## License

Apache License 2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE).

Third-party dependency licenses: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
