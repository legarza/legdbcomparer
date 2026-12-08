using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LEGDBComparer.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace LEGDBComparer.Services;

public sealed class ConnectionHistoryService
{
    private const string Purpose = "LEGDBComparer.ConnectionPasswords.v1";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly IDataProtector _protector;
    private readonly string _filePath;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public ConnectionHistoryService(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector(Purpose);
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LEGDBComparer");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "connections.json");
    }

    public static string AppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LEGDBComparer");

    public static IDataProtectionProvider CreateProvider()
    {
        var keys = new DirectoryInfo(Path.Combine(AppDataDirectory, "keys"));
        keys.Create();
        var services = new ServiceCollection();
        var builder = services.AddDataProtection()
            .SetApplicationName("LEGDBComparer")
            .PersistKeysToFileSystem(keys);
        if (OperatingSystem.IsWindows())
            builder.ProtectKeysWithDpapi();
        return services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>();
    }

    public async Task<List<DbConnectionConfig>> LoadHistoryAsync()
    {
        await _lock.WaitAsync();
        try { return await ReadAsync(); }
        finally { _lock.Release(); }
    }

    public async Task SaveOrUpdateConnectionAsync(DbConnectionConfig config)
    {
        await _lock.WaitAsync();
        try
        {
            var list = await ReadAsync();
            var existing = list.FirstOrDefault(c => Same(c, config));
            if (existing != null)
            {
                config.Id = existing.Id;
                list.Remove(existing);
            }
            config.LastUsed = DateTime.Now;
            config.ProfileName = config.Summary;
            list.Add(config.Clone());
            await WriteAsync(list.OrderByDescending(c => c.LastUsed).ToList());
        }
        finally { _lock.Release(); }
    }

    public async Task DeleteConnectionAsync(Guid id)
    {
        await _lock.WaitAsync();
        try
        {
            var list = await ReadAsync();
            list.RemoveAll(c => c.Id == id);
            await WriteAsync(list);
        }
        finally { _lock.Release(); }
    }

    private static bool Same(DbConnectionConfig a, DbConnectionConfig b) =>
        string.Equals(a.Server, b.Server, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Database, b.Database, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.UseWindowsAuth ? "" : a.Username, b.UseWindowsAuth ? "" : b.Username, StringComparison.OrdinalIgnoreCase);

    private async Task<List<DbConnectionConfig>> ReadAsync()
    {
        if (!File.Exists(_filePath)) return new();
        try
        {
            await using var fs = File.OpenRead(_filePath);
            var list = await JsonSerializer.DeserializeAsync<List<DbConnectionConfig>>(fs, JsonOptions) ?? new();
            foreach (var c in list)
            {
                c.Password = string.Empty;
                if (c.RememberPassword && !c.UseWindowsAuth && !string.IsNullOrEmpty(c.EncryptedPassword))
                {
                    try { c.Password = _protector.Unprotect(c.EncryptedPassword); }
                    catch { c.Password = string.Empty; c.EncryptedPassword = null; }
                }
            }
            return list.OrderByDescending(c => c.LastUsed).ToList();
        }
        catch (JsonException) { return new(); }
    }

    private async Task WriteAsync(List<DbConnectionConfig> list)
    {
        var toSave = new List<DbConnectionConfig>(list.Count);
        foreach (var c in list)
        {
            var copy = c.Clone();
            if (copy.RememberPassword && !copy.UseWindowsAuth && !string.IsNullOrEmpty(copy.Password))
            {
                copy.EncryptedPassword = _protector.Protect(copy.Password);
            }
            else if (!(copy.RememberPassword && !copy.UseWindowsAuth))
            {
                copy.EncryptedPassword = null;
            }
            copy.Password = string.Empty; // además tiene [JsonIgnore]
            toSave.Add(copy);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var tmp = _filePath + ".tmp";
        await using (var fs = File.Create(tmp))
            await JsonSerializer.SerializeAsync(fs, toSave, JsonOptions);
        File.Move(tmp, _filePath, overwrite: true);
    }
}
