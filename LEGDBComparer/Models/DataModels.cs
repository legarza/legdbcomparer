using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LEGDBComparer.Models;

public sealed class DataColumnInfo
{
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public bool IsIdentity { get; set; }
    public bool IsComputed { get; set; }
    public bool IsPrimaryKey { get; set; }
    public System.Data.SqlDbType? SqlDbType { get; set; }
}

public sealed class ColumnChange
{
    public string Column { get; set; } = string.Empty;
    public object? SourceValue { get; set; }
    public object? TargetValue { get; set; }
    public string SourceDisplay { get; set; } = string.Empty;
    public string TargetDisplay { get; set; } = string.Empty;
    public override string ToString() => $"{Column}: Source={SourceDisplay} | Target={TargetDisplay}";
}

public partial class RowDifference : ObservableObject
{
    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;

    public string PrimaryKeyValue { get; set; } = string.Empty;

    /// <summary>"Modified", "New" o "Deleted".</summary>
    public string DiffType { get; set; } = string.Empty;

    public List<ColumnChange> ColumnChanges { get; set; } = new();
    public string ColumnChangesText { get; set; } = string.Empty;

    public Dictionary<string, object?> PrimaryKey { get; set; } = new();
    public Dictionary<string, object?>? SourceRow { get; set; }
    public Dictionary<string, object?>? TargetRow { get; set; }
}

public partial class TableDataSummary : ObservableObject
{
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string Schema { get; set; } = "dbo";
    public string Name { get; set; } = string.Empty;
    public string TableName => $"{Schema}.{Name}";
    public bool HasPrimaryKey { get; set; }
    public int IdenticalCount { get; set; }
    public int ModifiedCount { get; set; }
    public int NewInSourceCount { get; set; }
    public int DeletedFromSourceCount { get; set; }
    public string Status { get; set; } = string.Empty;
    public List<RowDifference> Differences { get; set; } = new();

    public List<string> PrimaryKeyColumns { get; set; } = new();
    public List<DataColumnInfo> Columns { get; set; } = new();

    public bool HasDifferences => ModifiedCount + NewInSourceCount + DeletedFromSourceCount > 0;
    public bool HasIdentity => Columns.Any(c => c.IsIdentity);
}
