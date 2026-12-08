using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LEGDBComparer.Views;

public partial class MessageWindow : Window
{
    public MessageWindow() : this("", "", false) { }

    public MessageWindow(string title, string message, bool showCancel)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        CancelButton.IsVisible = showCancel;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(true);
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
