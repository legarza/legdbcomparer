using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LEGDBComparer.Services;
using LEGDBComparer.ViewModels;
using LEGDBComparer.Views;

namespace LEGDBComparer;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var schema = new SchemaComparerService();
            var history = new ConnectionHistoryService(ConnectionHistoryService.CreateProvider());
            var dialogs = new DialogService(() => window, history, schema);
            window.DataContext = new MainWindowViewModel(dialogs, schema, new DataComparerService(), new SyncExecutionService());
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}