using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LEGDBComparer.Models;
using Microsoft.Data.SqlClient;

namespace LEGDBComparer.Services;

public sealed record SqlBatch(string Description, string Sql, bool Retry = false);

public sealed class SqlStatement
{
    public string Sql { get; init; } = "";
    public List<(string Name, object? Value, DataColumnInfo? Column)> Parameters { get; } = new();

    private static readonly Regex ParamRx = new(@"@p\d+\b", RegexOptions.Compiled);

    /// <summary>Text with the parameters sustituidos por literales (solo para vista previa).</summary>
    public string ToScript() => Parameters.Count == 0 ? Sql
        : ParamRx.Replace(Sql, m => SqlLiteral.Format(Parameters.First(p => p.Name == m.Value).Value));
}

public static class SqlLiteral
{
    public static string Format(object? v) => v switch
    {
        null or DBNull => "NULL",
        bool b => b ? "1" : "0",
        string s => "N'" + s.Replace("'", "''") + "'",
        char c => "N'" + c.ToString().Replace("'", "''") + "'",
        byte[] b => b.Length == 0 ? "0x" : "0x" + Convert.ToHexString(b),
        DateTime d => "'" + d.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture) + "'",
        DateTimeOffset d => "'" + d.ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture) + "'",
        TimeSpan t => "'" + t.ToString(@"hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture) + "'",
        Guid g => "'" + g.ToString("D").ToUpperInvariant() + "'",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => "N'" + (v.ToString() ?? "").Replace("'", "''") + "'"
    };
}

public sealed record DataSyncResult(int Inserted, int Updated, int Deleted);

public sealed class SyncExecutionService
{
    private static readonly Regex GoRx = new(@"^[ \t]*GO[ \t]*$", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // ═════════════════════════ ESQUEMA ═════════════════════════

    private static IEnumerable<string> Split(string script) =>
        GoRx.Split(script.Replace("\r\n", "\n")).Select(s => s.Trim()).Where(s => s.Length > 0);

    /// <summary>Orden lógico: drops previos → tablas → índices → FKs → funciones/vistas/SPs/triggers.</summary>
    public List<SqlBatch> BuildSchemaPlan(IEnumerable<SchemaComparisonResult> selected)
    {
        var items = selected.Where(r => r.IsSelected && r.Status != SchemaStatus.Identical).ToList();
        var plan = new List<SqlBatch>();

        void Add(string phase, IEnumerable<SchemaComparisonResult> src, Func<SchemaComparisonResult, string> pick, bool retry = false)
        {
            foreach (var r in src)
                foreach (var sql in Split(pick(r)))
                    plan.Add(new SqlBatch($"{phase}: {r.TypeLabel} {r.ObjectName}", sql, retry));
        }

        static int Rank(SchemaComparisonResult r) => r.ObjectType switch
        {
            SchemaObjectType.Function => 0, SchemaObjectType.View => 1,
            SchemaObjectType.StoredProcedure => 2, SchemaObjectType.Trigger => 3, _ => 4
        };

        var tables = items.Where(r => r.ObjectType == SchemaObjectType.Table).ToList();
        var indexes = items.Where(r => r.ObjectType == SchemaObjectType.Index).ToList();
        var modules = items.Where(r => r.ObjectType is not (SchemaObjectType.Table or SchemaObjectType.Index)).ToList();

        // 1. Drops previos: FKs, índices, módulos sobrantes
        Add("Pre-DROP", tables, r => r.PreSyncSqlScript);
        Add("Pre-DROP", indexes, r => r.PreSyncSqlScript);
        Add("Pre-DROP", modules.OrderByDescending(Rank), r => r.PreSyncSqlScript);
        // 2. Tablas/columnas (CREATE y ALTER primero, DROP TABLE al final)
        Add("Table", tables.OrderBy(r => r.Status == SchemaStatus.ExtraInTarget ? 1 : 0), r => r.MainSyncSqlScript);
        // 3. Índices
        Add("Index", indexes, r => r.MainSyncSqlScript);
        // 4. Llaves foráneas
        Add("FK", tables, r => r.PostSyncSqlScript);
        // 5. Módulos (con reintentos por dependencias)
        Add("Module", modules.OrderBy(Rank), r => r.MainSyncSqlScript, retry: true);
        return plan;
    }

    public string BuildSchemaScript(IEnumerable<SchemaComparisonResult> selected)
    {
        var sb = new StringBuilder();
        sb.AppendLine("-- LEGDBComparer: SCHEMA sync script (Source -> Target)");
        sb.AppendLine($"-- Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine();
        foreach (var b in BuildSchemaPlan(selected))
        {
            sb.AppendLine($"-- {b.Description}");
            sb.AppendLine(b.Sql);
            sb.AppendLine("GO");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public async Task ExecuteSchemaSyncAsync(string targetConnStr, IEnumerable<SchemaComparisonResult> selected,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var plan = BuildSchemaPlan(selected);
        if (plan.Count == 0) return;

        await using var conn = new SqlConnection(targetConnStr);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            var pending = new List<SqlBatch>();
            var n = 0;
            foreach (var b in plan)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report($"({++n}/{plan.Count}) {b.Description}");
                if (b.Retry)
                {
                    pending.Add(b);
                    continue;
                }
                await RunAsync(conn, tx, b.Sql, ct);
            }

            // Módulos con dependencias entre sí: reintentar hasta que no haya progreso.
            while (pending.Count > 0)
            {
                var failed = new List<(SqlBatch Batch, Exception Error)>();
                foreach (var b in pending)
                {
                    progress?.Report(b.Description);
                    try { await RunAsync(conn, tx, b.Sql, ct); }
                    catch (SqlException ex) { failed.Add((b, ex)); }
                }
                if (failed.Count == pending.Count)
                    throw new InvalidOperationException(
                        "Could not apply: " + string.Join(" | ", failed.Select(f => $"{f.Batch.Description} -> {f.Error.Message}")));
                pending = failed.Select(f => f.Batch).ToList();
            }

            await tx.CommitAsync(ct);
        }
        catch
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch { /* ya revertida */ }
            throw;
        }
    }

    private static async Task RunAsync(SqlConnection conn, SqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = new SqlCommand(sql, conn, tx) { CommandTimeout = 600 };
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ═════════════════════════ DATOS ═════════════════════════

    private static string Q(string n) => "[" + n.Replace("]", "]]") + "]";

    private static List<(TableDataSummary Table, List<RowDifference> Rows)> Active(IEnumerable<TableDataSummary> tables) =>
        tables.Where(t => t.IsSelected && t.HasPrimaryKey)
              .Select(t => (t, t.Differences.Where(d => d.IsSelected).ToList()))
              .Where(x => x.Item2.Count > 0).ToList();

    public List<SqlStatement> BuildDataStatements(IEnumerable<TableDataSummary> tables)
    {
        var active = Active(tables);
        var stmts = new List<SqlStatement>();
        if (active.Count == 0) return stmts;
        var p = 0;

        foreach (var (t, _) in active)
            stmts.Add(new SqlStatement { Sql = $"ALTER TABLE {Q(t.Schema)}.{Q(t.Name)} NOCHECK CONSTRAINT ALL;" });

        foreach (var (t, rows) in active)
        {
            var full = $"{Q(t.Schema)}.{Q(t.Name)}";
            var cols = t.Columns;
            var pkCols = cols.Where(c => c.IsPrimaryKey).ToList();

            foreach (var row in rows.Where(r => r.DiffType == "Deleted"))
            {
                var st = new SqlStatement { Sql = $"DELETE FROM {full} WHERE {Where(pkCols, row, ref p, out var ps)};" };
                st.Parameters.AddRange(ps);
                stmts.Add(WithSql(st));
            }

            foreach (var row in rows.Where(r => r.DiffType == "Modified"))
            {
                var sets = new List<string>();
                var ps = new List<(string, object?, DataColumnInfo?)>();
                foreach (var ch in row.ColumnChanges)
                {
                    var col = cols.FirstOrDefault(c => c.Name.Equals(ch.Column, StringComparison.OrdinalIgnoreCase));
                    if (col == null || col.IsComputed || col.IsIdentity) continue;
                    var name = "@p" + p++;
                    sets.Add($"{Q(col.Name)} = {name}");
                    ps.Add((name, ch.SourceValue, col));
                }
                if (sets.Count == 0) continue;
                var where = Where(pkCols, row, ref p, out var wps);
                ps.AddRange(wps);
                var st = new SqlStatement { Sql = $"UPDATE {full} SET {string.Join(", ", sets)} WHERE {where};" };
                st.Parameters.AddRange(ps);
                stmts.Add(WithSql(st));
            }

            var inserts = rows.Where(r => r.DiffType == "New").ToList();
            if (inserts.Count > 0)
            {
                var insCols = cols.Where(c => !c.IsComputed).ToList();
                var identity = insCols.Any(c => c.IsIdentity);
                if (identity) stmts.Add(new SqlStatement { Sql = $"SET IDENTITY_INSERT {full} ON;" });
                foreach (var row in inserts)
                {
                    var names = new List<string>();
                    var ps = new List<(string, object?, DataColumnInfo?)>();
                    foreach (var c in insCols)
                    {
                        var name = "@p" + p++;
                        names.Add(name);
                        row.SourceRow!.TryGetValue(c.Name, out var val);
                        ps.Add((name, val, c));
                    }
                    var st = new SqlStatement
                    {
                        Sql = $"INSERT INTO {full} ({string.Join(", ", insCols.Select(c => Q(c.Name)))}) VALUES ({string.Join(", ", names)});"
                    };
                    st.Parameters.AddRange(ps);
                    stmts.Add(st);
                }
                if (identity) stmts.Add(new SqlStatement { Sql = $"SET IDENTITY_INSERT {full} OFF;" });
            }
        }

        foreach (var (t, _) in active)
            stmts.Add(new SqlStatement { Sql = $"ALTER TABLE {Q(t.Schema)}.{Q(t.Name)} WITH CHECK CHECK CONSTRAINT ALL;" });
        return stmts;
    }

    private static SqlStatement WithSql(SqlStatement s) => s;

    private static string Where(List<DataColumnInfo> pkCols, RowDifference row, ref int p,
        out List<(string, object?, DataColumnInfo?)> ps)
    {
        ps = new();
        var parts = new List<string>();
        foreach (var c in pkCols)
        {
            var name = "@p" + p++;
            row.PrimaryKey.TryGetValue(c.Name, out var val);
            parts.Add($"{Q(c.Name)} = {name}");
            ps.Add((name, val, c));
        }
        return string.Join(" AND ", parts);
    }

    public string BuildDataScript(IEnumerable<TableDataSummary> tables)
    {
        var sb = new StringBuilder();
        sb.AppendLine("-- LEGDBComparer: DATA sync script (Source -> Target)");
        sb.AppendLine($"-- Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine("SET XACT_ABORT ON;");
        sb.AppendLine("BEGIN TRANSACTION;");
        sb.AppendLine();
        foreach (var s in BuildDataStatements(tables)) sb.AppendLine(s.ToScript());
        sb.AppendLine();
        sb.AppendLine("COMMIT TRANSACTION;");
        return sb.ToString();
    }

    public async Task<DataSyncResult> ExecuteDataSyncAsync(string targetConnStr, IEnumerable<TableDataSummary> tables,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var stmts = BuildDataStatements(tables);
        if (stmts.Count == 0) return new(0, 0, 0);
        int ins = 0, upd = 0, del = 0;

        await using var conn = new SqlConnection(targetConnStr);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            var n = 0;
            foreach (var s in stmts)
            {
                ct.ThrowIfCancellationRequested();
                if (++n % 200 == 0) progress?.Report($"Applying data... {n}/{stmts.Count}");
                await using var cmd = new SqlCommand(s.Sql, conn, tx) { CommandTimeout = 600 };
                foreach (var (name, value, col) in s.Parameters)
                {
                    var prm = new SqlParameter { ParameterName = name, Value = value ?? DBNull.Value };
                    if (col?.SqlDbType is { } t && t != System.Data.SqlDbType.Variant) prm.SqlDbType = t;
                    cmd.Parameters.Add(prm);
                }
                var affected = await cmd.ExecuteNonQueryAsync(ct);
                if (s.Sql.StartsWith("INSERT", StringComparison.Ordinal)) ins += affected;
                else if (s.Sql.StartsWith("UPDATE", StringComparison.Ordinal)) upd += affected;
                else if (s.Sql.StartsWith("DELETE", StringComparison.Ordinal)) del += affected;
            }
            await tx.CommitAsync(ct);
            return new(ins, upd, del);
        }
        catch
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch { /* ya revertida */ }
            throw;
        }
    }
}
