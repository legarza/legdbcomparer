using System;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LEGDBComparer.Services;

namespace LEGDBComparer.ViewModels;

public partial class ProgressViewModel : ViewModelBase, IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    public ProgressViewModel(string title)
    {
        Title = title;
        Progress = new Progress<ProgressInfo>(p =>
        {
            Percent = Math.Clamp(p.Percent, 0, 100);
            if (!_cts.IsCancellationRequested) Message = p.Message;
        });
    }

    public string Title { get; }
    public IProgress<ProgressInfo> Progress { get; }
    public CancellationToken Token => _cts.Token;
    public Action? CloseRequested { get; set; }

    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = "Starting...";

    [RelayCommand]
    public void Cancel()
    {
        if (_disposed || _cts.IsCancellationRequested) return;
        Message = "Cancelling...";
        _cts.Cancel();
    }

    public void Close() => CloseRequested?.Invoke();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CloseRequested = null;
        _cts.Dispose();
    }
}
