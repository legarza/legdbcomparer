using System;
using System.Text.Json.Serialization;
using Avalonia.Media;
using Microsoft.Data.SqlClient;

namespace LEGDBComparer.Models;

public class DbConnectionConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ProfileName { get; set; } = string.Empty;

    /// <summary>Optional user-chosen name shown in the header and in confirmations.</summary>
    public string Alias { get; set; } = string.Empty;

    /// <summary>Optional accent color as #RRGGBB. Empty = none.</summary>
    public string ColorHex { get; set; } = string.Empty;
    public string Server { get; set; } = string.Empty;
    public string Database { get; set; } = string.Empty;
    public bool UseWindowsAuth { get; set; }
    public string Username { get; set; } = string.Empty;

    /// <summary>In memory only. Never serialized as plain text.</summary>
    [JsonIgnore]
    public string Password { get; set; } = string.Empty;

    /// <summary>Encrypted password (DataProtection) for persistence.</summary>
    public string? EncryptedPassword { get; set; }

    public bool RememberPassword { get; set; }
    public DateTime LastUsed { get; set; } = DateTime.Now;

    [JsonIgnore]
    public string DisplayText
    {
        get
        {
            var text = UseWindowsAuth || string.IsNullOrWhiteSpace(Username)
                ? $"{Server} -> {Database}"
                : $"{Server} -> {Database} ({Username})";
            return string.IsNullOrWhiteSpace(Alias) ? text : $"{Alias}: {text}";
        }
    }

    [JsonIgnore]
    public string Summary => $"{Server} -> {Database}";

    /// <summary>Alias plus server/database when a name is set; otherwise just server/database.</summary>
    [JsonIgnore]
    public string Label => string.IsNullOrWhiteSpace(Alias) ? Summary : $"{Alias} ({Summary})";

    /// <summary>Brush for the accent color, or null when none is set or the value is invalid.</summary>
    [JsonIgnore]
    public IBrush? AccentBrush =>
        !string.IsNullOrWhiteSpace(ColorHex) && Color.TryParse(ColorHex, out var c) ? new SolidColorBrush(c) : null;

    public string BuildConnectionString()
    {
        var b = new SqlConnectionStringBuilder
        {
            DataSource = Server,
            InitialCatalog = Database,
            TrustServerCertificate = true,
            ConnectTimeout = 15,
            ApplicationName = "LEGDBComparer"
        };
        if (UseWindowsAuth)
        {
            b.IntegratedSecurity = true;
        }
        else
        {
            b.IntegratedSecurity = false;
            b.UserID = Username;
            b.Password = Password;
        }
        return b.ConnectionString;
    }

    public DbConnectionConfig Clone() => (DbConnectionConfig)MemberwiseClone();

    public override string ToString() => DisplayText;
}
