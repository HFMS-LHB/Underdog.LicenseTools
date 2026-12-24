namespace Underdog.LicenseGenerator.Maui.Services;

public sealed record PickedFileBytes(string FileName, byte[] Bytes);

public interface IFileService
{
    Task<string?> PickTextFileAsync(string title);

    Task<PickedFileBytes?> PickFileBytesAsync(string title, params string[] windowsExtensions);

    Task<string?> ReadAppDataTextAsync(string fileName);

    Task SaveAppDataTextAsync(string fileName, string content);

    Task<bool> AppDataFileExistsAsync(string fileName);

    Task<string?> ReadAppPackageTextAsync(string fileName);

    Task ShareTextFileAsync(string fileName, string content, string title);

    /// <summary>
    /// 保存二进制文件：Windows 呼出原生 FileSavePicker 并返回保存路径（取消返回 null）；
    /// Android 写入缓存目录并调起系统分享面板。
    /// </summary>
    Task<string?> SaveFileAsync(
        string suggestedFileName,
        byte[] content,
        string fileTypeDescription,
        string fileExtension);

    /// <summary>
    /// 保存文本文件：Windows 呼出原生 FileSavePicker；Android 调起系统分享面板。
    /// </summary>
    Task<string?> SaveTextFileAsync(
        string suggestedFileName,
        string content,
        string fileTypeDescription,
        string fileExtension,
        bool emitUtf8Bom = false);

    Task CopyTextAsync(string text);

    Task ShowAlertAsync(string title, string message);

    Task<bool> ConfirmAsync(string title, string message, string accept = "确定", string cancel = "取消");

    Task<string?> PromptAsync(
        string title,
        string message,
        string? initialValue = null,
        string? placeholder = null,
        string accept = "确定",
        string cancel = "取消");
}
