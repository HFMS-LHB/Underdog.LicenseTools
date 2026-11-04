using Microsoft.Win32;

using System;
using System.Windows;

namespace Underdog.LicenseGenerator.Services
{
    public sealed class DialogService : IDialogService
    {
        public string? OpenFile(string title, string filter)
        {
            var dialog = new OpenFileDialog
            {
                Title = title,
                Filter = filter,
                CheckFileExists = true,
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string? SaveFile(string title, string filter, string defaultFileName)
        {
            var dialog = new SaveFileDialog
            {
                Title = title,
                Filter = filter,
                FileName = defaultFileName,
                AddExtension = true,
                OverwritePrompt = true,
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string? PickFolder(string title)
        {
            var dialog = new OpenFolderDialog
            {
                Title = title,
            };

            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        }

        public void ShowInfo(string message, string title)
            => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

        public void ShowError(string message, string title)
            => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

        public bool Confirm(string message, string title)
            => MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
                == MessageBoxResult.Yes;

        public bool TrySetClipboardText(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
