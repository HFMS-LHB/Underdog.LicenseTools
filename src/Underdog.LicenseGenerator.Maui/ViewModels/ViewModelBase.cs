using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public enum StatusKind
{
    Info,
    Success,
    Warning,
    Error,
}

public abstract partial class ViewModelBase : ObservableObject
{
    private CancellationTokenSource? _autoClearCts;

    protected ViewModelBase()
    {
        StatusMessage = string.Empty;
        StatusKind = StatusKind.Info;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnBusyStateChanged(value);

    protected virtual void OnBusyStateChanged(bool isBusy)
    {
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string StatusMessage { get; set; }

    [ObservableProperty]
    public partial StatusKind StatusKind { get; set; }

    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    [RelayCommand]
    public void ClearStatus()
    {
        CancelAutoClear();
        StatusMessage = string.Empty;
    }

    protected void SetStatus(string message, StatusKind kind = StatusKind.Info, bool autoDismiss = true)
    {
        CancelAutoClear();
        StatusKind = kind;
        StatusMessage = message;

        // 成功/普通信息在底部反馈条停留 6 秒后自动收起；警告与错误保持常驻直到用户关闭或下次操作。
        if (autoDismiss && kind is StatusKind.Success or StatusKind.Info && !string.IsNullOrWhiteSpace(message))
        {
            var cts = new CancellationTokenSource();
            _autoClearCts = cts;
            _ = AutoClearAfterDelayAsync(message, cts);
        }
    }

    private async Task AutoClearAfterDelayAsync(string expectedMessage, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(6), cts.Token);
            if (!cts.IsCancellationRequested && StatusMessage == expectedMessage)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (!cts.IsCancellationRequested && StatusMessage == expectedMessage)
                    {
                        StatusMessage = string.Empty;
                    }
                });
            }
        }
        catch (TaskCanceledException)
        {
            // 被新状态替换或手动关闭。
        }
    }

    private void CancelAutoClear()
    {
        if (_autoClearCts != null)
        {
            try
            {
                _autoClearCts.Cancel();
                _autoClearCts.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            _autoClearCts = null;
        }
    }
}
