using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LEGDBComparer.Models;
using Microsoft.Data.SqlClient;

namespace LEGDBComparer.Services;

public sealed class DataComparerService
{
    private sealed class TableMeta
    {
        public string Schema = "", Name = "";
        public List<DataColumnInfo> Columns = new();
        public List<string> Pk = new();
    }

    private static readonly HashSet<string> UnsupportedTypes = new(StringComparer.OrdinalIgnoreCase)
        { "timestamp", "rowversion", "hierarchyid", "geography", "geometry" };

    public async Task<List<TableDataSummary>> CompareAllTablesDataAsync(
        string sourceConnStr, string targetConnStr, IProgress<ProgressInfo>? progress = null, CancellationToken ct = default)
    {
        await using var srcConn = new SqlConnection(sourceConnStr);
        await using var tgtConn = new SqlConnection(targetConnStr);
        await srcConn.OpenAsync(ct);
        await tgtConn.OpenAsync(ct);

        progress?.Report(new ProgressInfo(0, "Reading table metadata..."));
        var srcMeta = await LoadMetaAsync(srcConn, ct);
        var tgtMeta = await LoadMetaAsync(tgtConn, ct);

        var results = new List<TableDataSummary>();
        var i = 0;
        foreach (var (key, s) in srcMeta.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            i++;
            progress?.Report(new ProgressInfo(5 + 95.0 * (i - 1) / Math.Max(1, srcMeta.Count), $"Comparing data {i}/{srcMeta.Count}: {key}"));
            var summary = new TableDataSummary { Schema = s.Schema, Name = s.Name, PrimaryKeyColumns = s.Pk.ToList() };
            results.Add(summary);

            if (!tgtMeta.TryGetValue(key, out var t))
            {
                summary.Status = "Does not exist in Target (sync the schema first)";
                continue;
            }
            summary.HasPrimaryKey = s.Pk.Count > 0 && t.Pk.Count > 0;
            if (!summary.HasPrimaryKey)
            {
                summary.Status = "No primary key (not comparable)";
                continue;
            }

            // Columnas comunes comparables
            var tgtCols = t.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
            var used = new List<DataColumnInfo>();
            foreach (var c in s.Columns)
            {
                if (!tgtCols.TryGetValue(c.Name, out var tc)) continue;
                if (c.SqlDbType == null || tc.SqlDbType == null) continue;      // tipo no soportado
                if (c.IsComputed || tc.IsComputed) continue;
                used.Add(new DataColumnInfo
                {
                    Name = tc.Name, DataType = tc.DataType, SqlDbType = tc.SqlDbType,
                    IsIdentity = tc.IsIdentity,
                    IsPrimaryKey = s.Pk.Contains(c.Name, StringComparer.OrdinalIgnoreCase)
                });
            }
            if (s.Pk.Any(p => !used.Any(u => u.Name.Equals(p, StringComparison.OrdinalIgnoreCase)))
                || !s.Pk.SequenceEqual(t.Pk, StringComparer.OrdinalIgnoreCase))
            {
                summary.HasPrimaryKey = false;
                summary.Status = "PK differs between Source and Target (not comparable)";
                continue;
            }
            summary.Columns = used;

            try
            {
                await CompareRowsAsync(srcConn, tgtConn, summary, ct);
            }
            catch (SqlException ex)
            {
                summary.Status = "Error: " + ex.Message;
                summary.Differences.Clear();
                continue;
            }

            summary.Status = summary.HasDifferences ? "With differences" : "Identical";
            summary.IsSelected = summary.HasDifferences;
        }
        progress?.Report(new ProgressInfo(100, "Done."));
        return results;
    }

    private static async Task CompareRowsAsync(SqlConnection src, SqlConnection tgt, TableDataSummary table, CancellationToken ct)
    {
        var cols = table.Columns;
        var pkIdx = cols.Select((c, idx) => (c, idx)).Where(x => x.c.IsPrimaryKey).Select(x => x.idx).ToArray();
        // columnas comparables: sin identity no-PK (no actualizables)
        var cmpIdx = cols.Select((c, idx) => (c, idx)).Where(x => !x.c.IsIdentity || x.c.IsPrimaryKey).Select(x => x.idx)
            .Where(idx => !cols[idx].IsPrimaryKey).ToArray();

        var select = $"SELECT {string.Join(", ", cols.Select(c => Q(c.Name)))} FROM {Q(table.Schema)}.{Q(table.Name)}";

        var target = new Dictionary<string, object?[]>();
        await using (var cmd = new SqlCommand(select, tgt) { CommandTimeout = 600 })
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var row = ReadRow(r, cols.Count);
                target[KeyOf(row, pkIdx)] = row;
            }
        }

        var seen = new HashSet<string>();
        await using (var cmd = new SqlCommand(select, src) { CommandTimeout = 600 })
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var row = ReadRow(r, cols.Count);
                var key = KeyOf(row, pkIdx);
                if (!target.TryGetValue(key, out var trow))
                {
                    table.NewInSourceCount++;
                    table.Differences.Add(new RowDifference
                    {
                        DiffType = "New", PrimaryKeyValue = PkDisplay(cols, row, pkIdx),
                        PrimaryKey = PkDict(cols, row, pkIdx), SourceRow = ToDict(cols, row),
                        ColumnChangesText = "New row in Source"
                    });
                    continue;
                }
                seen.Add(key);
                var changes = new List<ColumnChange>();
                foreach (var idx in cmpIdx)
                {
                    if (ValuesEqual(row[idx], trow[idx])) continue;
                    changes.Add(new ColumnChange
                    {
                        Column = cols[idx].Name, SourceValue = row[idx], TargetValue = trow[idx],
                        SourceDisplay = Display(row[idx]), TargetDisplay = Display(trow[idx])
                    });
                }
                if (changes.Count == 0) { table.IdenticalCount++; continue; }
                table.ModifiedCount++;
                table.Differences.Add(new RowDifference
                {
                    DiffType = "Modified", PrimaryKeyValue = PkDisplay(cols, row, pkIdx),
                    PrimaryKey = PkDict(cols, row, pkIdx), SourceRow = ToDict(cols, row), TargetRow = ToDict(cols, trow),
                    ColumnChanges = changes,
                    ColumnChangesText = string.Join(Environment.NewLine, changes.Select(c => c.ToString()))
                });
            }
        }

        foreach (var (key, trow) in target)
        {
            if (seen.Contains(key)) continue;
            table.DeletedFromSourceCount++;
            table.Differences.Add(new RowDifference
            {
                DiffType = "Deleted", PrimaryKeyValue = PkDisplay(cols, trow, pkIdx),
                PrimaryKey = PkDict(cols, trow, pkIdx), TargetRow = ToDict(cols, trow),
                ColumnChangesText = "Row exists only in Target"
            });
        }
    }

    // ───────────────────────── metadatos ─────────────────────────
    private static async Task<Dictionary<string, TableMeta>> LoadMetaAsync(SqlConnection conn, CancellationToken ct)
    {
        var map = new Dictionary<string, TableMeta>(StringComparer.OrdinalIgnoreCase);
        const string colSql = @"
SELECT s.name, t.name, c.name,
       CASE WHEN ty.is_user_defined = 1 AND ty.system_type_id <> 240 THEN TYPE_NAME(ty.system_type_id) ELSE ty.name END,
       c.is_identity, c.is_computed
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
JOIN sys.columns c ON c.object_id = t.object_id
JOIN sys.types ty ON ty.user_type_id = c.user_type_id
WHERE t.is_ms_shipped = 0
ORDER BY s.name, t.name, c.column_id";
        await using (var cmd = new SqlCommand(colSql, conn) { CommandTimeout = 120 })
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                var key = $"{r.GetString(0)}.{r.GetString(1)}";
                if (!map.TryGetValue(key, out var m)) map[key] = m = new TableMeta { Schema = r.GetString(0), Name = r.GetString(1) };
                var type = r.GetString(3);
                m.Columns.Add(new DataColumnInfo
                {
                    Name = r.GetString(2), DataType = type,
                    IsIdentity = r.GetBoolean(4), IsComputed = r.GetBoolean(5),
                    SqlDbType = MapType(type)
                });
            }
        }

        const string pkSql = @"
SELECT kcu.TABLE_SCHEMA, kcu.TABLE_NAME, kcu.COLUMN_NAME
FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
  ON tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME AND tc.CONSTRAINT_SCHEMA = kcu.CONSTRAINT_SCHEMA
 AND tc.TABLE_NAME = kcu.TABLE_NAME AND tc.TABLE_SCHEMA = kcu.TABLE_SCHEMA
WHERE tc.CONSTRAINT_TYPE = 'PRIMARY KEY'
ORDER BY kcu.TABLE_SCHEMA, kcu.TABLE_NAME, kcu.ORDINAL_POSITION";
        await using (var cmd = new SqlCommand(pkSql, conn) { CommandTimeout = 120 })
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
                if (map.TryGetValue($"{r.GetString(0)}.{r.GetString(1)}", out var m)) m.Pk.Add(r.GetString(2));
        }
        foreach (var m in map.Values)
            foreach (var c in m.Columns)
                c.IsPrimaryKey = m.Pk.Contains(c.Name, StringComparer.OrdinalIgnoreCase);
        return map;
    }

    internal static SqlDbType? MapType(string type)
    {
        if (UnsupportedTypes.Contains(type)) return null;
        return type.ToLowerInvariant() switch
        {
            "numeric" => SqlDbType.Decimal,
            "sql_variant" => SqlDbType.Variant,
            var t when Enum.TryParse<SqlDbType>(t, true, out var v) => v,
            _ => null
        };
    }

    // ───────────────────────── helpers ─────────────────────────
    private static string Q(string n) => "[" + n.Replace("]", "]]") + "]";

    private static object?[] ReadRow(SqlDataReader r, int count)
    {
        var row = new object?[count];
        for (var i = 0; i < count; i++)
        {
            var v = r.GetValue(i);
            row[i] = v is DBNull ? null : v;
        }
        return row;
    }

    private static string KeyOf(object?[] row, int[] pkIdx) =>
        string.Join("\u001f", pkIdx.Select(i => KeyPart(row[i])));

    private static string KeyPart(object? v) => v switch
    {
        null => "\0",
        byte[] b => Convert.ToHexString(b),
        DateTime d => d.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? ""
    };

    private static string PkDisplay(List<DataColumnInfo> cols, object?[] row, int[] pkIdx) =>
        string.Join(", ", pkIdx.Select(i => $"{cols[i].Name}={Display(row[i])}"));

    private static Dictionary<string, object?> PkDict(List<DataColumnInfo> cols, object?[] row, int[] pkIdx) =>
        pkIdx.ToDictionary(i => cols[i].Name, i => row[i]);

    private static Dictionary<string, object?> ToDict(List<DataColumnInfo> cols, object?[] row)
    {
        var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < cols.Count; i++) d[cols[i].Name] = row[i];
        return d;
    }

    internal static string Display(object? v)
    {
        var s = v switch
        {
            null => "NULL",
            byte[] b => "0x" + Convert.ToHexString(b.Length > 16 ? b[..16] : b) + (b.Length > 16 ? "…" : ""),
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture).TrimEnd('0').TrimEnd('.'),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString() ?? ""
        };
        return s.Length > 120 ? s[..120] + "…" : s;
    }

    private static bool IsNumeric(object o) =>
        o is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;

    internal static bool ValuesEqual(object? a, object? b)
    {
        if (a is DBNull) a = null;
        if (b is DBNull) b = null;
        if (a is null || b is null) return a is null && b is null;
        if (a is byte[] ba && b is byte[] bb) return ba.AsSpan().SequenceEqual(bb);
        if (a.GetType() == b.GetType()) return a.Equals(b);
        if (IsNumeric(a) && IsNumeric(b))
        {
            try { return Convert.ToDecimal(a, CultureInfo.InvariantCulture) == Convert.ToDecimal(b, CultureInfo.InvariantCulture); }
            catch (OverflowException) { return Convert.ToDouble(a, CultureInfo.InvariantCulture) == Convert.ToDouble(b, CultureInfo.InvariantCulture); }
        }
        return KeyPart(a) == KeyPart(b);
    }
}
