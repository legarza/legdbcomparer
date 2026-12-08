using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using LEGDBComparer.ViewModels;

namespace LEGDBComparer.Views;

public partial class ScriptPreviewWindow : Window
{
    public ScriptPreviewWindow() => InitializeComponent();

    public ScriptPreviewWindow(ScriptPreviewViewModel vm) : this()
    {
        DataContext = vm;
        vm.CloseRequested = ok => Close(ok);
        vm.CopyToClipboard = async text =>
        {
            var clipboard = GetTopLevel(this)?.Clipboard;
            if (clipboard != null) await clipboard.SetTextAsync(text);
        };
    }
}
