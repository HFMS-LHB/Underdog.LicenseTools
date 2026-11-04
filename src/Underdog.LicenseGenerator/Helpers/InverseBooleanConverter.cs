using System;
using System.Globalization;
using System.Windows.Data;

namespace Underdog.LicenseGenerator.Helpers
{
    /// <summary>
    /// 把 bool 取反，用于“忙碌时禁用按钮”。
    /// </summary>
    public sealed class InverseBooleanConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool flag ? !flag : true;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool flag ? !flag : false;
    }
}
