namespace Underdog.LicenseGenerator.Services
{
    /// <summary>
    /// 把文件对话框、消息框和剪贴板从 ViewModel 中隔离出来。
    /// </summary>
    public interface IDialogService
    {
        string? OpenFile(string title, string filter);

        string? SaveFile(string title, string filter, string defaultFileName);

        string? PickFolder(string title);

        void ShowInfo(string message, string title);

        void ShowError(string message, string title);

        bool Confirm(string message, string title);

        bool TrySetClipboardText(string text);
    }
}
