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

    public async Task<PickedFileBytes?> PickFileBytesAsync(string title, params string[] windowsExtensions)
    {
        var options = new PickOptions { PickerTitle = title };
#if WINDOWS
        if (windowsExtensions is { Length: > 0 })
        {
            options.FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.WinUI] = windowsExtensions
            });
        }
#endif

        var result = await FilePicker.Default.PickAsync(options);
        if (result == null)
        {
            return null;
        }

        await using var stream = await result.OpenReadAsync();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        return new PickedFileBytes(result.FileName, ms.ToArray());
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

    public async Task<string?> SaveFileAsync(
        string suggestedFileName,
        byte[] content,
        string fileTypeDescription,
        string fileExtension)
    {
        ArgumentNullException.ThrowIfNull(content);
        var normalizedExt = fileExtension.StartsWith('.') ? fileExtension : "." + fileExtension;

#if WINDOWS
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedFileName),
        };
        picker.FileTypeChoices.Add(fileTypeDescription, new List<string> { normalizedExt });

        var mauiWindow = Application.Current?.Windows.FirstOrDefault();
        if (mauiWindow?.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        }

        var storageFile = await picker.PickSaveFileAsync();
        if (storageFile == null)
        {
            return null;
        }

        await File.WriteAllBytesAsync(storageFile.Path, content);
        return storageFile.Path;
#else
        var safeFileName = suggestedFileName.EndsWith(normalizedExt, StringComparison.OrdinalIgnoreCase)
            ? suggestedFileName
            : suggestedFileName + normalizedExt;
        var path = Path.Combine(FileSystem.CacheDirectory, safeFileName);
        await File.WriteAllBytesAsync(path, content);

        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = fileTypeDescription,
            File = new ShareFile(path),
        });
        return path;
#endif
    }

    public Task<string?> SaveTextFileAsync(
        string suggestedFileName,
        string content,
        string fileTypeDescription,
        string fileExtension,
        bool emitUtf8Bom = false)
    {
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: emitUtf8Bom);
        var bytes = encoding.GetBytes(content ?? string.Empty);
        if (emitUtf8Bom)
        {
            var preamble = encoding.GetPreamble();
            var withBom = new byte[preamble.Length + bytes.Length];
            Buffer.BlockCopy(preamble, 0, withBom, 0, preamble.Length);
            Buffer.BlockCopy(bytes, 0, withBom, preamble.Length, bytes.Length);
            bytes = withBom;
        }

        return SaveFileAsync(suggestedFileName, bytes, fileTypeDescription, fileExtension);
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
