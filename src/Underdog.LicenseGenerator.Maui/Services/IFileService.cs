namespace Underdog.LicenseGenerator.Maui.Services;

public interface IFileService
{
    Task<string?> PickTextFileAsync(string title);

    Task<string?> ReadAppDataTextAsync(string fileName);

    Task SaveAppDataTextAsync(string fileName, string content);

    Task<bool> AppDataFileExistsAsync(string fileName);

    Task<string?> ReadAppPackageTextAsync(string fileName);

    Task ShareTextFileAsync(string fileName, string content, string title);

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
