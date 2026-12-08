using Avalonia.Controls;
using LEGDBComparer.Models;
using LEGDBComparer.ViewModels;

namespace LEGDBComparer.Views;

public partial class ConnectionWindow : Window
{
    public ConnectionWindow() => InitializeComponent();

    public ConnectionWindow(ConnectionViewModel vm) : this()
    {
        DataContext = vm;
        vm.CloseRequested = result => Close(result);
        Opened += async (_, _) => await vm.LoadHistoryAsync();
    }
}
