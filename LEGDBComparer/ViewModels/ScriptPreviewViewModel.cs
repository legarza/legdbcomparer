using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace LEGDBComparer.ViewModels;

public partial class ScriptPreviewViewModel : ViewModelBase
{
    private const int MaxDisplayChars = 2_000_000;

    public ScriptPreviewViewModel(string title, string script)
    {
        Title = title;
        Script = script;
        DisplayScript = script.Length > MaxDisplayChars
            ? script[..MaxDisplayChars] + "\n-- ... preview truncated (use Copy to get the full script) ..."
            : script;
    }

    public string Title { get; }
    public string Script { get; }
    public string DisplayScript { get; }

    /// <summary>Asignado por la vista: copia texto al portapapeles.</summary>
    public Func<string, Task>? CopyToClipboard { get; set; }
    public Action<bool>? CloseRequested { get; set; }

    [ObservableProperty] public partial string CopyStatus { get; set; } = "";

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (CopyToClipboard == null) return;
        await CopyToClipboard(Script);
        CopyStatus = "Script copied to clipboard.";
    }

    [RelayCommand]
    private void Confirm() => CloseRequested?.Invoke(true);

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);
}
