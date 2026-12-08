using System.Threading.Tasks;
using Avalonia.Controls;
using LEGDBComparer.Models;
using LEGDBComparer.ViewModels;
using LEGDBComparer.Views;
using System;

namespace LEGDBComparer.Services;

public sealed class DialogService
{
    private readonly Func<Window> _owner;
    private readonly ConnectionHistoryService _history;
    private readonly SchemaComparerService _comparer;

    public DialogService(Func<Window> owner, ConnectionHistoryService history, SchemaComparerService comparer)
    {
        _owner = owner;
        _history = history;
        _comparer = comparer;
    }

    public async Task<DbConnectionConfig?> ShowConnectionAsync(string title, DbConnectionConfig? current)
    {
        var vm = new ConnectionViewModel(_history, _comparer, title, current);
        var win = new ConnectionWindow(vm);
        return await win.ShowDialog<DbConnectionConfig?>(_owner());
    }

    public async Task<bool> ShowScriptPreviewAsync(string title, string script)
    {
        var win = new ScriptPreviewWindow(new ScriptPreviewViewModel(title, script));
        return await win.ShowDialog<bool>(_owner());
    }

    public async Task<bool> ConfirmAsync(string title, string message) =>
        await new MessageWindow(title, message, showCancel: true).ShowDialog<bool>(_owner());

    public async Task ShowMessageAsync(string title, string message) =>
        await new MessageWindow(title, message, showCancel: false).ShowDialog<bool>(_owner());

    /// <summary>Shows the progress modal; the task completes when it is closed.</summary>
    public Task ShowProgressAsync(ProgressViewModel vm) =>
        new ProgressWindow(vm).ShowDialog(_owner());
}
