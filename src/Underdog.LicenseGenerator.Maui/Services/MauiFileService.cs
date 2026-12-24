using System.Text;

using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Storage;

namespace Underdog.LicenseGenerator.Maui.Services;

public sealed class MauiFileService : IFileService
{
    public async Task<string?> PickTextFileAsync(string title)
    {
        var result = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = title,
        });

        if (result == null)
        {
            return null;
        }

        await using var stream = await result.OpenReadAsync();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    public async Task<string?> ReadAppDataTextAsync(string fileName)
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, fileName);
        return File.Exists(path) ? await File.ReadAllTextAsync(path) : null;
    }

    public async Task SaveAppDataTextAsync(string fileName, string content)
    {
        Directory.CreateDirectory(FileSystem.AppDataDirectory);
        var path = Path.Combine(FileSystem.AppDataDirectory, fileName);
        await File.WriteAllTextAsync(path, content, Encoding.UTF8);
    }

    public Task<bool> AppDataFileExistsAsync(string fileName)
        => Task.FromResult(File.Exists(Path.Combine(FileSystem.AppDataDirectory, fileName)));

    public async Task<string?> ReadAppPackageTextAsync(string fileName)
    {
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync(fileName);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task ShareTextFileAsync(string fileName, string content, string title)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, fileName);
        await File.WriteAllTextAsync(path, content, Encoding.UTF8);

        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = title,
            File = new ShareFile(path),
        });
    }

    public Task CopyTextAsync(string text)
        => Clipboard.Default.SetTextAsync(text);

    public async Task ShowAlertAsync(string title, string message)
    {
        var page = Shell.Current ?? Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page != null)
        {
            await page.DisplayAlertAsync(title, message, "确定");
        }
    }

    public async Task<bool> ConfirmAsync(string title, string message, string accept = "确定", string cancel = "取消")
    {
        var page = Shell.Current ?? Application.Current?.Windows.FirstOrDefault()?.Page;
        return page != null && await page.DisplayAlertAsync(title, message, accept, cancel);
    }

    public async Task<string?> PromptAsync(
        string title,
        string message,
        string? initialValue = null,
        string? placeholder = null,
        string accept = "确定",
        string cancel = "取消")
    {
        var page = Shell.Current ?? Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page == null)
        {
            return null;
        }

        return await page.DisplayPromptAsync(
            title,
            message,
            accept,
            cancel,
            placeholder: placeholder,
            initialValue: initialValue ?? string.Empty);
    }
}
