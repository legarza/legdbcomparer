using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LEGDBComparer.Models;

public enum SchemaObjectType
{
    Table,
    View,
    StoredProcedure,
    Function,
    Trigger,
    Index
}

public static class SchemaStatus
{
    public const string Identical = "Identical";
    public const string Different = "Different";
    public const string MissingInTarget = "Missing in Target";
    public const string ExtraInTarget = "Extra in Target";
}

public partial class SchemaComparisonResult : ObservableObject
{
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public SchemaObjectType ObjectType { get; set; }

    /// <summary>"schema.name" (indexes: "schema.table.index").</summary>
    public string ObjectName { get; set; } = string.Empty;

    public string Status { get; set; } = SchemaStatus.Identical;
    public string Details { get; set; } = string.Empty;

    /// <summary>Definition text in Source / Target (for the side-by-side diff view).</summary>
    public string SourceDefinition { get; set; } = string.Empty;
    public string TargetDefinition { get; set; } = string.Empty;

    /// <summary>Se ejecuta primero: DROP de FKs, índices y módulos sobrantes/cambiados.</summary>
    public string PreSyncSqlScript { get; set; } = string.Empty;

    /// <summary>Main body: CREATE/ALTER/DROP of the object.</summary>
    public string MainSyncSqlScript { get; set; } = string.Empty;

    /// <summary>Runs after tables: foreign key creation.</summary>
    public string PostSyncSqlScript { get; set; } = string.Empty;

    /// <summary>Full T-SQL script needed to make this object match in Target.</summary>
    public string SyncSqlScript => string.Join(
        Environment.NewLine + "GO" + Environment.NewLine,
        new[] { PreSyncSqlScript, MainSyncSqlScript, PostSyncSqlScript }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public string TypeLabel => ObjectType switch
    {
        SchemaObjectType.Table => "Table",
        SchemaObjectType.View => "View",
        SchemaObjectType.StoredProcedure => "Procedure",
        SchemaObjectType.Function => "Function",
        SchemaObjectType.Trigger => "Trigger",
        SchemaObjectType.Index => "Index",
        _ => ObjectType.ToString()
    };

    public bool HasDifference => Status != SchemaStatus.Identical;
}
