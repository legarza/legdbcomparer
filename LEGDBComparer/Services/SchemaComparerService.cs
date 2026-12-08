using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LEGDBComparer.Models;
using Microsoft.Data.SqlClient;

namespace LEGDBComparer.Services;

public sealed class SchemaComparerService
{
    private const string GoSep = "\nGO\n";

    // ───────────────────────── modelo interno ─────────────────────────
    private sealed class ColDef
    {
        public string Name = "";
        public int Ordinal;
        public string TypeSql = "";
        public bool Nullable;
        public bool IsIdentity;
        public long Seed = 1, Increment = 1;
        public string? ComputedDef;
        public bool IsPersisted;
        public string? Default;
    }

    private sealed class FkDef
    {
        public string Name = "", Schema = "", Table = "", RefSchema = "", RefTable = "", OnDelete = "", OnUpdate = "";
        public List<string> Cols = new(), RefCols = new();
        public string Signature => string.Join("|", string.Join(",", Cols), $"{RefSchema}.{RefTable}", string.Join(",", RefCols), OnDelete, OnUpdate).ToLowerInvariant();
    }

    private sealed class TableDef
    {
        public string Schema = "", Name = "";
        public List<ColDef> Columns = new();
        public string? PkName;
        public List<string> PkColumns = new();
        public List<FkDef> Fks = new();
        public string Key => $"{Schema}.{Name}";
    }

    private sealed class IndexDef
    {
        public string Schema = "", Table = "", Name = "", TypeDesc = "", Filter = "";
        public bool IsUnique;
        public List<(string Col, bool Desc)> Keys = new();
        public List<string> Included = new();
        public string Key => $"{Schema}.{Table}.{Name}";
        public string Signature => string.Join("|", IsUnique, TypeDesc,
            string.Join(",", Keys.Select(k => k.Col + (k.Desc ? " DESC" : ""))),
            string.Join(",", Included.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)), Filter).ToLowerInvariant();
    }

    private sealed class ModuleDef
    {
        public string Schema = "", Name = "", Type = "";
        public string? Definition;
        public string Key => $"{Schema}.{Name}";
    }

    private sealed class Snapshot
    {
        public Dictionary<string, TableDef> Tables = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, IndexDef> Indexes = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ModuleDef> Modules = new(StringComparer.OrdinalIgnoreCase);
    }

    // ───────────────────────── API ─────────────────────────
    public async Task<(bool Ok, string Message)> TestConnectionAsync(string connectionString, CancellationToken ct = default)
    {
        try
        {
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand("SELECT @@VERSION", conn);
            var v = (string?)await cmd.ExecuteScalarAsync(ct);
            return (true, "Connection successful. " + (v?.Split('\n')[0] ?? ""));
        }
        catch (Exception ex)
        {
            return (false, "Error: " + ex.Message);
        }
    }

    /// <summary>Lists online databases. Connects to the given catalog, or the login default DB if empty.</summary>
    public async Task<List<string>> ListDatabasesAsync(string connectionString, CancellationToken ct = default)
    {
        var b = new SqlConnectionStringBuilder(connectionString) { ConnectTimeout = 30 };
        var list = new List<string>();
        await using var conn = new SqlConnection(b.ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT name FROM sys.databases WHERE state = 0 ORDER BY name", conn) { CommandTimeout = 60 };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    public async Task<List<SchemaComparisonResult>> CompareFullSchemaAsync(
        string sourceConnStr, string targetConnStr, IProgress<ProgressInfo>? progress = null, CancellationToken ct = default)
    {
        const int total = 13; // 6 queries x 2 databases + comparison
        var done = 0;
        Action<string> Step(string side) => what =>
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ProgressInfo(100.0 * done++ / total, $"Reading {side} {what}..."));
        };
        var src = await LoadSnapshotAsync(sourceConnStr, Step("Source"), ct);
        var tgt = await LoadSnapshotAsync(targetConnStr, Step("Target"), ct);
        ct.ThrowIfCancellationRequested();
        progress?.Report(new ProgressInfo(100.0 * done / total, "Comparing schemas..."));

        var results = new List<SchemaComparisonResult>();
        CompareTables(src, tgt, results);
        CompareModules(src, tgt, results);
        CompareIndexes(src, tgt, results);
        return results;
    }

    // ───────────────────────── carga ─────────────────────────
    private static async Task<Snapshot> LoadSnapshotAsync(string connStr, Action<string> step, CancellationToken ct)
    {
        var snap = new Snapshot();
        await using var conn = new SqlConnection(connStr);
        await conn.OpenAsync(ct);

        // Columnas (INFORMATION_SCHEMA.COLUMNS)
        step("columns");
        const string colsSql = @"
SELECT c.TABLE_SCHEMA, c.TABLE_NAME, c.COLUMN_NAME, c.ORDINAL_POSITION, c.DATA_TYPE,
       c.CHARACTER_MAXIMUM_LENGTH, c.NUMERIC_PRECISION, c.NUMERIC_SCALE, c.DATETIME_PRECISION,
       c.IS_NULLABLE, c.COLUMN_DEFAULT
FROM INFORMATION_SCHEMA.COLUMNS c
JOIN INFORMATION_SCHEMA.TABLES t ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME
WHERE t.TABLE_TYPE = 'BASE TABLE'
  AND OBJECT_ID(QUOTENAME(c.TABLE_SCHEMA) + '.' + QUOTENAME(c.TABLE_NAME)) IN (SELECT object_id FROM sys.tables WHERE is_ms_shipped = 0)
ORDER BY c.TABLE_SCHEMA, c.TABLE_NAME, c.ORDINAL_POSITION";
        await using (var cmd = Cmd(colsSql, conn))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var schema = r.GetString(0); var table = r.GetString(1);
                var key = $"{schema}.{table}";
                if (!snap.Tables.TryGetValue(key, out var td))
                    snap.Tables[key] = td = new TableDef { Schema = schema, Name = table };
                var type = r.GetString(4).ToLowerInvariant();
                td.Columns.Add(new ColDef
                {
                    Name = r.GetString(2),
                    Ordinal = r.GetInt32(3),
                    TypeSql = BuildType(type,
                        r.IsDBNull(5) ? null : r.GetInt32(5),
                        r.IsDBNull(6) ? null : Convert.ToInt32(r.GetValue(6)),
                        r.IsDBNull(7) ? null : Convert.ToInt32(r.GetValue(7)),
                        r.IsDBNull(8) ? null : Convert.ToInt32(r.GetValue(8))),
                    Nullable = r.GetString(9) == "YES",
                    Default = r.IsDBNull(10) ? null : r.GetString(10)
                });
            }
        }

        // Identity / computed
        step("identity/computed columns");
        const string extraSql = @"
SELECT s.name, t.name, c.name, c.is_identity, CAST(ic.seed_value AS bigint), CAST(ic.increment_value AS bigint),
       c.is_computed, cc.definition, cc.is_persisted
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
JOIN sys.columns c ON c.object_id = t.object_id
LEFT JOIN sys.identity_columns ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id
LEFT JOIN sys.computed_columns cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
WHERE t.is_ms_shipped = 0 AND (c.is_identity = 1 OR c.is_computed = 1)";
        await using (var cmd = Cmd(extraSql, conn))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                if (!snap.Tables.TryGetValue($"{r.GetString(0)}.{r.GetString(1)}", out var td)) continue;
                var col = td.Columns.FirstOrDefault(c => c.Name.Equals(r.GetString(2), StringComparison.OrdinalIgnoreCase));
                if (col == null) continue;
                col.IsIdentity = r.GetBoolean(3);
                if (col.IsIdentity)
                {
                    col.Seed = r.IsDBNull(4) ? 1 : r.GetInt64(4);
                    col.Increment = r.IsDBNull(5) ? 1 : r.GetInt64(5);
                }
                if (r.GetBoolean(6) && !r.IsDBNull(7))
                {
                    col.ComputedDef = r.GetString(7);
                    col.IsPersisted = !r.IsDBNull(8) && r.GetBoolean(8);
                }
            }
        }

        // Primary keys
        step("primary keys");
        const string pkSql = @"
SELECT kcu.TABLE_SCHEMA, kcu.TABLE_NAME, kcu.CONSTRAINT_NAME, kcu.COLUMN_NAME
FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
  ON tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME AND tc.CONSTRAINT_SCHEMA = kcu.CONSTRAINT_SCHEMA
 AND tc.TABLE_NAME = kcu.TABLE_NAME AND tc.TABLE_SCHEMA = kcu.TABLE_SCHEMA
WHERE tc.CONSTRAINT_TYPE = 'PRIMARY KEY'
ORDER BY kcu.TABLE_SCHEMA, kcu.TABLE_NAME, kcu.ORDINAL_POSITION";
        await using (var cmd = Cmd(pkSql, conn))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                if (!snap.Tables.TryGetValue($"{r.GetString(0)}.{r.GetString(1)}", out var td)) continue;
                td.PkName = r.GetString(2);
                td.PkColumns.Add(r.GetString(3));
            }
        }

        // Foreign keys
        step("foreign keys");
        const string fkSql = @"
SELECT fk.name, ps.name, pt.name, rs.name, rt.name,
       fk.delete_referential_action_desc, fk.update_referential_action_desc, pc.name, rc.name
FROM sys.foreign_keys fk
JOIN sys.tables pt ON pt.object_id = fk.parent_object_id
JOIN sys.schemas ps ON ps.schema_id = pt.schema_id
JOIN sys.tables rt ON rt.object_id = fk.referenced_object_id
JOIN sys.schemas rs ON rs.schema_id = rt.schema_id
JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
WHERE pt.is_ms_shipped = 0
ORDER BY ps.name, pt.name, fk.name, fkc.constraint_column_id";
        await using (var cmd = Cmd(fkSql, conn))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            FkDef? cur = null;
            while (await r.ReadAsync(ct))
            {
                var name = r.GetString(0); var schema = r.GetString(1); var table = r.GetString(2);
                if (cur == null || cur.Name != name || cur.Schema != schema || cur.Table != table)
                {
                    cur = new FkDef
                    {
                        Name = name, Schema = schema, Table = table,
                        RefSchema = r.GetString(3), RefTable = r.GetString(4),
                        OnDelete = r.GetString(5).Replace('_', ' '), OnUpdate = r.GetString(6).Replace('_', ' ')
                    };
                    if (snap.Tables.TryGetValue($"{schema}.{table}", out var td)) td.Fks.Add(cur);
                }
                cur.Cols.Add(r.GetString(7));
                cur.RefCols.Add(r.GetString(8));
            }
        }

        // Índices
        step("indexes");
        const string idxSql = @"
SELECT s.name, o.name, i.name, i.is_unique, i.type_desc, ISNULL(i.filter_definition, ''),
       ic.is_included_column, ic.is_descending_key, c.name
FROM sys.indexes i
JOIN sys.objects o ON o.object_id = i.object_id
JOIN sys.schemas s ON s.schema_id = o.schema_id
JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
WHERE o.type IN ('U','V') AND o.is_ms_shipped = 0 AND i.is_primary_key = 0 AND i.type IN (1, 2)
  AND i.name IS NOT NULL AND (ic.key_ordinal > 0 OR ic.is_included_column = 1)
ORDER BY s.name, o.name, i.name, ic.is_included_column, ic.key_ordinal, ic.index_column_id";
        await using (var cmd = Cmd(idxSql, conn))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var key = $"{r.GetString(0)}.{r.GetString(1)}.{r.GetString(2)}";
                if (!snap.Indexes.TryGetValue(key, out var ix))
                    snap.Indexes[key] = ix = new IndexDef
                    {
                        Schema = r.GetString(0), Table = r.GetString(1), Name = r.GetString(2),
                        IsUnique = r.GetBoolean(3), TypeDesc = r.GetString(4), Filter = r.GetString(5)
                    };
                if (r.GetBoolean(6)) ix.Included.Add(r.GetString(8));
                else ix.Keys.Add((r.GetString(8), r.GetBoolean(7)));
            }
        }

        // Vistas, SPs, funciones, triggers
        step("views, procedures, functions and triggers");
        const string modSql = @"
SELECT s.name, o.name, RTRIM(o.type), m.definition
FROM sys.objects o
JOIN sys.schemas s ON s.schema_id = o.schema_id
JOIN sys.sql_modules m ON m.object_id = o.object_id
WHERE o.is_ms_shipped = 0 AND o.type IN ('V','P','FN','IF','TF','TR')";
        await using (var cmd = Cmd(modSql, conn))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var m = new ModuleDef
                {
                    Schema = r.GetString(0), Name = r.GetString(1), Type = r.GetString(2),
                    Definition = r.IsDBNull(3) ? null : r.GetString(3)
                };
                snap.Modules[m.Key] = m;
            }
        }
        return snap;
    }

    private static SqlCommand Cmd(string sql, SqlConnection c) => new(sql, c) { CommandTimeout = 120 };

    private static string BuildType(string t, int? len, int? prec, int? scale, int? dtPrec) => t switch
    {
        "char" or "varchar" or "nchar" or "nvarchar" or "binary" or "varbinary" =>
            $"{t}({(len is null or -1 ? "max" : len.ToString())})",
        "decimal" or "numeric" => $"{t}({prec ?? 18},{scale ?? 0})",
        "datetime2" or "time" or "datetimeoffset" => $"{t}({dtPrec ?? 7})",
        _ => t
    };

    // ───────────────────────── tablas ─────────────────────────
    private static string Q(string name) => "[" + name.Replace("]", "]]") + "]";
    private static string QT(string schema, string name) => Q(schema) + "." + Q(name);

    private static string ColumnLine(ColDef c, bool inlineDefault = true)
    {
        if (c.ComputedDef != null)
            return $"{Q(c.Name)} AS {c.ComputedDef}{(c.IsPersisted ? " PERSISTED" : "")}";
        var sb = new StringBuilder($"{Q(c.Name)} {c.TypeSql}");
        if (c.IsIdentity) sb.Append($" IDENTITY({c.Seed},{c.Increment})");
        sb.Append(c.Nullable ? " NULL" : " NOT NULL");
        if (inlineDefault && !string.IsNullOrWhiteSpace(c.Default)) sb.Append(" DEFAULT ").Append(c.Default);
        return sb.ToString();
    }

    private static string CreateTable(TableDef t)
    {
        var lines = t.Columns.Select(c => "    " + ColumnLine(c)).ToList();
        if (t.PkColumns.Count > 0)
            lines.Add($"    CONSTRAINT {Q(t.PkName ?? "PK_" + t.Name)} PRIMARY KEY ({string.Join(", ", t.PkColumns.Select(Q))})");
        return $"CREATE TABLE {QT(t.Schema, t.Name)} (\n{string.Join(",\n", lines)}\n);";
    }

    private static string AddFk(FkDef f) =>
        $"IF OBJECT_ID(N'{Esc(QT(f.Schema, f.Name))}', N'F') IS NULL\n" + AddFkCore(f);

    private static string AddFkCore(FkDef f) =>
        $"ALTER TABLE {QT(f.Schema, f.Table)} WITH CHECK ADD CONSTRAINT {Q(f.Name)} FOREIGN KEY ({string.Join(", ", f.Cols.Select(Q))}) " +
        $"REFERENCES {QT(f.RefSchema, f.RefTable)} ({string.Join(", ", f.RefCols.Select(Q))}) ON DELETE {f.OnDelete} ON UPDATE {f.OnUpdate};";

    private static string DropFk(FkDef f) =>
        $"IF OBJECT_ID(N'{Esc(QT(f.Schema, f.Name))}', N'F') IS NOT NULL\nALTER TABLE {QT(f.Schema, f.Table)} DROP CONSTRAINT {Q(f.Name)};";

    private static string DropDefaultOf(TableDef t, string column) =>
        $"DECLARE @df sysname = (SELECT dc.name FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id " +
        $"WHERE dc.parent_object_id = OBJECT_ID(N'{Esc(QT(t.Schema, t.Name))}') AND c.name = N'{Esc(column)}');\n" +
        $"IF @df IS NOT NULL EXEC(N'ALTER TABLE {Esc(QT(t.Schema, t.Name))} DROP CONSTRAINT ' + QUOTENAME(@df));";

    private static string Esc(string s) => s.Replace("'", "''");

    private static string TypeDefault(string typeSql)
    {
        var t = typeSql.ToLowerInvariant();
        if (t.StartsWith("char") || t.StartsWith("varchar") || t.StartsWith("nchar") || t.StartsWith("nvarchar") || t == "text" || t == "ntext") return "''";
        if (t.StartsWith("binary") || t.StartsWith("varbinary") || t == "image") return "0x";
        if (t == "uniqueidentifier") return "'00000000-0000-0000-0000-000000000000'";
        if (t == "xml") return "N''";
        if (t.StartsWith("datetimeoffset")) return "'1900-01-01'";
        if (t.StartsWith("date") || t.StartsWith("smalldatetime")) return "'1900-01-01'";
        if (t.StartsWith("time")) return "'00:00:00'";
        return "0";
    }

    private static string TableText(TableDef t) =>
        CreateTable(t) + (t.Fks.Count > 0 ? "\n" + string.Join("\n", t.Fks.OrderBy(f => f.Name).Select(AddFkCore)) : "");

    private static string ModuleText(ModuleDef m) =>
        string.Join("\n", (m.Definition ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd())).Trim();

    private static void CompareTables(Snapshot src, Snapshot tgt, List<SchemaComparisonResult> results)
    {
        foreach (var key in src.Tables.Keys.Union(tgt.Tables.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            src.Tables.TryGetValue(key, out var s);
            tgt.Tables.TryGetValue(key, out var t);

            if (s != null && t == null)
            {
                results.Add(new SchemaComparisonResult
                {
                    ObjectType = SchemaObjectType.Table, ObjectName = s.Key, Status = SchemaStatus.MissingInTarget, IsSelected = true,
                    Details = $"The table does not exist in Target ({s.Columns.Count} columns, {s.Fks.Count} FK).",
                    SourceDefinition = TableText(s),
                    MainSyncSqlScript = $"IF OBJECT_ID(N'{Esc(QT(s.Schema, s.Name))}', N'U') IS NULL\n{CreateTable(s)}",
                    PostSyncSqlScript = string.Join(GoSep, s.Fks.Select(AddFk))
                });
                continue;
            }
            if (s == null && t != null)
            {
                results.Add(new SchemaComparisonResult
                {
                    ObjectType = SchemaObjectType.Table, ObjectName = t.Key, Status = SchemaStatus.ExtraInTarget, IsSelected = false,
                    Details = "Table exists only in Target (DROP TABLE unchecked for safety).",
                    TargetDefinition = TableText(t),
                    PreSyncSqlScript = string.Join(GoSep, t.Fks.Select(DropFk)),
                    MainSyncSqlScript = $"IF OBJECT_ID(N'{Esc(QT(t.Schema, t.Name))}', N'U') IS NOT NULL\nDROP TABLE {QT(t.Schema, t.Name)};"
                });
                continue;
            }

            var details = new List<string>();
            var pre = new List<string>();
            var main = new List<string>();
            var post = new List<string>();
            var tName = QT(s!.Schema, s.Name);
            var sCols = s.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
            var tCols = t!.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);

            // PK
            var pkDiffers = !s.PkColumns.SequenceEqual(t.PkColumns, StringComparer.OrdinalIgnoreCase);
            if (pkDiffers)
            {
                details.Add(s.PkColumns.Count == 0 ? "Extra PK in Target" : t.PkColumns.Count == 0 ? "PK missing in Target"
                    : $"PK differs ({string.Join(",", s.PkColumns)} vs {string.Join(",", t.PkColumns)})");
                if (t.PkColumns.Count > 0 && t.PkName != null)
                    main.Add($"IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE type = 'PK' AND parent_object_id = OBJECT_ID(N'{Esc(tName)}'))\nALTER TABLE {tName} DROP CONSTRAINT {Q(t.PkName)};");
            }

            // Columnas sobrantes
            foreach (var c in t.Columns.Where(c => !sCols.ContainsKey(c.Name)))
            {
                details.Add($"Column {c.Name}: extra in Target");
                main.Add(DropDefaultOf(t, c.Name));
                main.Add($"IF COL_LENGTH(N'{Esc(tName)}', N'{Esc(c.Name)}') IS NOT NULL\nALTER TABLE {tName} DROP COLUMN {Q(c.Name)};");
            }

            // Columnas faltantes / distintas
            foreach (var c in s.Columns)
            {
                if (!tCols.TryGetValue(c.Name, out var tc))
                {
                    details.Add($"Column {c.Name}: missing in Target ({c.TypeSql})");
                    if (c.ComputedDef == null && !c.Nullable && !c.IsIdentity && string.IsNullOrWhiteSpace(c.Default))
                    {
                        var dfName = $"DF_tmp_{s.Name}_{c.Name}";
                        main.Add($"IF COL_LENGTH(N'{Esc(tName)}', N'{Esc(c.Name)}') IS NULL\nBEGIN\n" +
                                 $"    ALTER TABLE {tName} ADD {Q(c.Name)} {c.TypeSql} NOT NULL CONSTRAINT {Q(dfName)} DEFAULT {TypeDefault(c.TypeSql)};\n" +
                                 $"    ALTER TABLE {tName} DROP CONSTRAINT {Q(dfName)};\nEND");
                    }
                    else main.Add($"IF COL_LENGTH(N'{Esc(tName)}', N'{Esc(c.Name)}') IS NULL\nALTER TABLE {tName} ADD {ColumnLine(c)};");
                    continue;
                }

                var sameComputed = string.Equals(c.ComputedDef, tc.ComputedDef, StringComparison.OrdinalIgnoreCase);
                if (c.IsIdentity != tc.IsIdentity || !sameComputed)
                {
                    details.Add($"Column {c.Name}: IDENTITY/computed differs (manual intervention required)");
                    main.Add($"-- WARNING: {tName}.{Q(c.Name)} differs in IDENTITY/computed column; cannot be altered automatically.");
                    continue;
                }
                if (c.ComputedDef != null) continue;

                if (!c.TypeSql.Equals(tc.TypeSql, StringComparison.OrdinalIgnoreCase) || c.Nullable != tc.Nullable)
                {
                    var parts = new List<string>();
                    if (!c.TypeSql.Equals(tc.TypeSql, StringComparison.OrdinalIgnoreCase)) parts.Add($"type {c.TypeSql} vs {tc.TypeSql}");
                    if (c.Nullable != tc.Nullable) parts.Add(c.Nullable ? "NULL vs NOT NULL" : "NOT NULL vs NULL");
                    details.Add($"Column {c.Name}: {string.Join(", ", parts)}");
                    main.Add($"ALTER TABLE {tName} ALTER COLUMN {Q(c.Name)} {c.TypeSql} {(c.Nullable ? "NULL" : "NOT NULL")};");
                }
            }

            if (pkDiffers && s.PkColumns.Count > 0)
                main.Add($"IF NOT EXISTS (SELECT 1 FROM sys.key_constraints WHERE type = 'PK' AND parent_object_id = OBJECT_ID(N'{Esc(tName)}'))\nALTER TABLE {tName} ADD CONSTRAINT {Q(s.PkName ?? "PK_" + s.Name)} PRIMARY KEY ({string.Join(", ", s.PkColumns.Select(Q))});");

            // FKs por firma
            var tSigs = t.Fks.Select(f => f.Signature).ToHashSet();
            var sSigs = s.Fks.Select(f => f.Signature).ToHashSet();
            foreach (var f in s.Fks.Where(f => !tSigs.Contains(f.Signature)))
            {
                details.Add($"FK {f.Name}: missing in Target");
                post.Add(AddFk(f));
            }
            foreach (var f in t.Fks.Where(f => !sSigs.Contains(f.Signature)))
            {
                details.Add($"FK {f.Name}: extra/different in Target");
                pre.Add(DropFk(f));
            }

            var diff = details.Count > 0;
            results.Add(new SchemaComparisonResult
            {
                ObjectType = SchemaObjectType.Table, ObjectName = s.Key,
                Status = diff ? SchemaStatus.Different : SchemaStatus.Identical,
                IsSelected = diff,
                Details = diff ? string.Join("; ", details) : "",
                SourceDefinition = diff ? TableText(s) : "",
                TargetDefinition = diff ? TableText(t) : "",
                PreSyncSqlScript = string.Join(GoSep, pre),
                MainSyncSqlScript = string.Join(GoSep, main),
                PostSyncSqlScript = string.Join(GoSep, post)
            });
        }
    }

    // ───────────────────────── módulos ─────────────────────────
    private static readonly Regex CreateHeader = new(@"\bCREATE\s+(OR\s+ALTER\s+)?(?=(PROC(EDURE)?|VIEW|FUNCTION|TRIGGER)\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string NormalizeDefinition(string def)
    {
        var d = def.Replace("\r\n", "\n").Replace('\r', '\n');
        d = CreateHeader.Replace(d, "CREATE ", 1);
        var lines = d.Split('\n').Select(l => l.TrimEnd());
        return string.Join("\n", lines).Trim();
    }

    private static SchemaObjectType ModuleType(string t) => t switch
    {
        "V" => SchemaObjectType.View,
        "P" => SchemaObjectType.StoredProcedure,
        "TR" => SchemaObjectType.Trigger,
        _ => SchemaObjectType.Function
    };

    private static string DropModule(ModuleDef m) => m.Type switch
    {
        "V" => $"DROP VIEW {QT(m.Schema, m.Name)};",
        "P" => $"DROP PROCEDURE {QT(m.Schema, m.Name)};",
        "TR" => $"DROP TRIGGER {QT(m.Schema, m.Name)};",
        _ => $"DROP FUNCTION {QT(m.Schema, m.Name)};"
    };

    /// <summary>
    /// Rewrites the CREATE header of a module definition. Skips comments and string literals so a
    /// "create procedure" inside a leading comment is not mistaken for the real header.
    /// header: "ALTER", "CREATE" or "CREATE OR ALTER".
    /// </summary>
    private static string ModuleScript(ModuleDef m, string header)
    {
        var def = (m.Definition ?? "").Replace("\r\n", "\n").Trim();
        var i = 0;
        while (i < def.Length)
        {
            if (def[i] == '-' && i + 1 < def.Length && def[i + 1] == '-')
            {
                while (i < def.Length && def[i] != '\n') i++;
            }
            else if (def[i] == '/' && i + 1 < def.Length && def[i + 1] == '*')
            {
                var end = def.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? def.Length : end + 2;
            }
            else if (def[i] == '\'')
            {
                i++;
                while (i < def.Length && def[i] != '\'') i++;
                i++;
            }
            else
            {
                var mt = CreateHeader.Match(def, i);
                if (mt.Success && mt.Index == i)
                    return def[..i] + header + " " + def[(i + mt.Length)..];
                i++;
            }
        }
        return CreateHeader.Replace(def, header + " ", 1);
    }

    private static string DropIfExists(ModuleDef m) =>
        $"IF OBJECT_ID(N'{Esc(QT(m.Schema, m.Name))}') IS NOT NULL\n{DropModule(m)}";

    private static bool IsFunction(string type) => type is "FN" or "IF" or "TF";

    private static void CompareModules(Snapshot src, Snapshot tgt, List<SchemaComparisonResult> results)
    {
        var list = new List<SchemaComparisonResult>();
        foreach (var key in src.Modules.Keys.Union(tgt.Modules.Keys, StringComparer.OrdinalIgnoreCase))
        {
            src.Modules.TryGetValue(key, out var s);
            tgt.Modules.TryGetValue(key, out var t);
            var m = s ?? t!;
            var r = new SchemaComparisonResult { ObjectType = ModuleType(m.Type), ObjectName = m.Key };

            if (s != null && t == null)
            {
                r.Status = SchemaStatus.MissingInTarget; r.IsSelected = true;
                r.Details = "Does not exist in Target.";
                r.SourceDefinition = ModuleText(s);
                r.MainSyncSqlScript = ModuleScript(s, "CREATE OR ALTER");
            }
            else if (s == null)
            {
                r.Status = SchemaStatus.ExtraInTarget; r.IsSelected = false;
                r.Details = "Exists only in Target.";
                r.TargetDefinition = ModuleText(t!);
                r.PreSyncSqlScript = DropIfExists(t!);
            }
            else if (s.Definition == null || t!.Definition == null)
            {
                r.Status = SchemaStatus.Identical; // cifrado: no comparable
                r.Details = s.Definition == null && t!.Definition == null ? "Encrypted definition (not comparable)." : "";
            }
            else if (NormalizeDefinition(s.Definition) != NormalizeDefinition(t.Definition))
            {
                r.Status = SchemaStatus.Different; r.IsSelected = true;
                if (IsFunction(s.Type) && s.Type != t.Type)
                {
                    // function kind changed (scalar/inline/table): ALTER cannot do it
                    r.Details = "Definition differs (function kind changed: DROP + CREATE).";
                    r.PreSyncSqlScript = DropIfExists(t);
                    r.MainSyncSqlScript = ModuleScript(s, "CREATE");
                }
                else
                {
                    r.Details = "Definition differs (ALTER).";
                    r.MainSyncSqlScript = ModuleScript(s, "ALTER");
                }
                r.SourceDefinition = ModuleText(s);
                r.TargetDefinition = ModuleText(t);
            }
            else r.Status = SchemaStatus.Identical;
            list.Add(r);
        }
        results.AddRange(list.OrderBy(r => r.ObjectType).ThenBy(r => r.ObjectName, StringComparer.OrdinalIgnoreCase));
    }

    // ───────────────────────── índices ─────────────────────────
    private static string CreateIndex(IndexDef i)
    {
        var sb = new StringBuilder("CREATE ");
        if (i.IsUnique) sb.Append("UNIQUE ");
        sb.Append(i.TypeDesc.StartsWith("CLUSTERED", StringComparison.OrdinalIgnoreCase) ? "CLUSTERED " : "NONCLUSTERED ");
        sb.Append($"INDEX {Q(i.Name)} ON {QT(i.Schema, i.Table)} ({string.Join(", ", i.Keys.Select(k => Q(k.Col) + (k.Desc ? " DESC" : " ASC")))})");
        if (i.Included.Count > 0) sb.Append($" INCLUDE ({string.Join(", ", i.Included.Select(Q))})");
        if (!string.IsNullOrWhiteSpace(i.Filter)) sb.Append(" WHERE ").Append(i.Filter);
        return sb.Append(';').ToString();
    }

    private static string IndexExists(IndexDef i) =>
        $"EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'{Esc(i.Name)}' AND object_id = OBJECT_ID(N'{Esc(QT(i.Schema, i.Table))}'))";

    private static string DropIndex(IndexDef i) =>
        $"IF {IndexExists(i)}\nDROP INDEX {Q(i.Name)} ON {QT(i.Schema, i.Table)};";

    private static string CreateIndexGuarded(IndexDef i) => $"IF NOT {IndexExists(i)}\n{CreateIndex(i)}";

    private static void CompareIndexes(Snapshot src, Snapshot tgt, List<SchemaComparisonResult> results)
    {
        var list = new List<SchemaComparisonResult>();
        foreach (var key in src.Indexes.Keys.Union(tgt.Indexes.Keys, StringComparer.OrdinalIgnoreCase))
        {
            src.Indexes.TryGetValue(key, out var s);
            tgt.Indexes.TryGetValue(key, out var t);
            var r = new SchemaComparisonResult { ObjectType = SchemaObjectType.Index, ObjectName = key };

            if (s != null && t == null)
            {
                r.Status = SchemaStatus.MissingInTarget; r.IsSelected = true;
                r.Details = $"Index on {s.Schema}.{s.Table} does not exist in Target.";
                r.SourceDefinition = CreateIndex(s);
                r.MainSyncSqlScript = CreateIndexGuarded(s);
            }
            else if (s == null)
            {
                // Si la tabla sobra en Destino, DROP TABLE ya elimina el índice.
                if (!src.Tables.ContainsKey($"{t!.Schema}.{t.Table}") && tgt.Tables.ContainsKey($"{t.Schema}.{t.Table}")) continue;
                r.Status = SchemaStatus.ExtraInTarget; r.IsSelected = false;
                r.Details = $"Index on {t.Schema}.{t.Table} exists only in Target.";
                r.TargetDefinition = CreateIndex(t);
                r.PreSyncSqlScript = DropIndex(t);
            }
            else if (s.Signature != t!.Signature)
            {
                r.Status = SchemaStatus.Different; r.IsSelected = true;
                r.Details = "Difieren columns, columnas incluidas, unicidad, tipo o filtro.";
                r.SourceDefinition = CreateIndex(s);
                r.TargetDefinition = CreateIndex(t);
                r.PreSyncSqlScript = DropIndex(t);
                r.MainSyncSqlScript = CreateIndexGuarded(s);
            }
            else r.Status = SchemaStatus.Identical;
            list.Add(r);
        }
        results.AddRange(list.OrderBy(r => r.ObjectName, StringComparer.OrdinalIgnoreCase));
    }
}
