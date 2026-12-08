using Avalonia.Controls;
using LEGDBComparer.ViewModels;

namespace LEGDBComparer.Views;

public partial class ProgressWindow : Window
{
    public ProgressWindow() => InitializeComponent();

    public ProgressWindow(ProgressViewModel vm) : this()
    {
        DataContext = vm;
        vm.CloseRequested = Close;
        Closing += (_, _) => vm.Cancel();   // closing with X = cancel
    }
}
