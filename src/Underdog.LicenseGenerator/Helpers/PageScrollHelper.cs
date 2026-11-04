using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Underdog.LicenseGenerator.Helpers
{
    /// <summary>
    /// WPF UI 的 NavigationView 内容宿主会用内容高度测量页面，导致页面根部的
    /// ScrollViewer 不会产生滚动条。这里把 ScrollViewer 的高度约束到内容宿主的高度。
    /// </summary>
    internal static class PageScrollHelper
    {
        public static void ConstrainToAncestorFrame(Page page, ScrollViewer scrollViewer)
        {
            Frame? frame = null;
            SizeChangedEventHandler? frameSizeChanged = null;
            RoutedEventHandler? pageLoaded = null;
            RoutedEventHandler? pageUnloaded = null;

            pageLoaded = (_, _) =>
            {
                frame = FindAncestor<Frame>(page);
                if (frame == null)
                {
                    return;
                }

                frameSizeChanged = (_, _) => SyncHeight();
                frame.SizeChanged += frameSizeChanged;
                SyncHeight();
            };

            pageUnloaded = (_, _) =>
            {
                page.Loaded -= pageLoaded;
                page.Unloaded -= pageUnloaded;

                if (frame != null && frameSizeChanged != null)
                {
                    frame.SizeChanged -= frameSizeChanged;
                }
            };

            page.Loaded += pageLoaded;
            page.Unloaded += pageUnloaded;

            void SyncHeight()
            {
                if (frame != null && frame.ActualHeight > 0)
                {
                    scrollViewer.Height = frame.ActualHeight;
                }
            }
        }

        private static T? FindAncestor<T>(DependencyObject current)
            where T : DependencyObject
        {
            current = VisualTreeHelper.GetParent(current);
            while (current != null)
            {
                if (current is T match)
                {
                    return match;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            return null;
        }
    }
}
