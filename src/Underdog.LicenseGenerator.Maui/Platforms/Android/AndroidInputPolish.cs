using System.Runtime.CompilerServices;

using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using AndroidX.Core.Content;
using AndroidX.Core.Graphics.Drawable;
using Microsoft.Maui.Handlers;

using AColor = Android.Graphics.Color;
using MauiApp = Microsoft.Maui.Controls.Application;

namespace Underdog.LicenseGenerator.Maui;

/// <summary>
/// 统一 Android 原生输入控件（Entry / Editor / Picker / DatePicker）为 8dp 圆角描边盒装样式，
/// 补齐 Picker 下拉箭头与 DatePicker 日历图标，并在聚焦或浅/深色切换时实时同步边框与底色。
/// </summary>
internal static class AndroidInputPolish
{
    private static readonly AColor BgLight = AColor.Rgb(248, 250, 252);            // #F8FAFC (InputBgLight)
    private static readonly AColor BgDark = AColor.Rgb(27, 38, 59);                // #1B263B (InputBgDark)
    private static readonly AColor BgDisabledLight = AColor.Rgb(241, 245, 249);    // #F1F5F9
    private static readonly AColor BgDisabledDark = AColor.Rgb(19, 28, 46);        // #131C2E
    private static readonly AColor BorderLight = AColor.Rgb(203, 213, 225);        // #CBD5E1 (BorderStrongLight)
    private static readonly AColor BorderDark = AColor.Rgb(59, 77, 107);           // #3B4D6B (BorderStrongDark)
    private static readonly AColor FocusLight = AColor.Rgb(3, 105, 161);           // #0369A1 (BrandPrimary)
    private static readonly AColor FocusDark = AColor.Rgb(56, 189, 248);           // #38BDF8 (BrandPrimaryDark)
    private static readonly AColor IconLight = AColor.Rgb(100, 116, 139);          // #64748B (TextMutedLight)
    private static readonly AColor IconDark = AColor.Rgb(148, 163, 184);           // #94A3B8 (TextMutedDark)

    private static readonly ConditionalWeakTable<EditText, HookMarker> HookedViews = new();

    public static void Configure()
    {
        HookMapper(EntryHandler.Mapper, static h => h.PlatformView, InputKind.SingleLine);
        HookMapper(EditorHandler.Mapper, static h => h.PlatformView, InputKind.Multiline);
        HookMapper(PickerHandler.Mapper, static h => h.PlatformView, InputKind.Picker);
        HookMapper(DatePickerHandler.Mapper, static h => h.PlatformView, InputKind.DatePicker);
    }

    private static void HookMapper<THandler, TView>(
        IPropertyMapper<TView, THandler> mapper,
        Func<THandler, EditText> getPlatformView,
        InputKind kind)
        where THandler : IViewHandler
        where TView : IView
    {
        void Apply(THandler handler, TView view)
        {
            var editText = getPlatformView(handler);
            EnsureFocusHook(editText, kind);
            ApplyStyle(editText, kind);
        }

        mapper.AppendToMapping("AndroidInputPolish", Apply);
        mapper.AppendToMapping(nameof(IView.Background), Apply);
        mapper.AppendToMapping(nameof(VisualElement.BackgroundColor), Apply);
        mapper.AppendToMapping(nameof(IView.IsEnabled), Apply);
    }

    private static void EnsureFocusHook(EditText editText, InputKind kind)
    {
        if (HookedViews.TryGetValue(editText, out _))
        {
            return;
        }

        HookedViews.Add(editText, new HookMarker());
        editText.FocusChange += (_, _) => ApplyStyle(editText, kind);
    }

    private static void ApplyStyle(EditText editText, InputKind kind)
    {
        var context = editText.Context;
        if (context == null)
        {
            return;
        }

        var isDark = IsDarkTheme(context);
        var isFocused = editText.HasFocus;
        var isEnabled = editText.Enabled;

        var fill = isEnabled
            ? (isDark ? BgDark : BgLight)
            : (isDark ? BgDisabledDark : BgDisabledLight);
        var stroke = isFocused
            ? (isDark ? FocusDark : FocusLight)
            : (isDark ? BorderDark : BorderLight);
        var strokeWidthPx = Dp(context, isFocused ? 1.5f : 1f);

        var background = new GradientDrawable();
        background.SetShape(ShapeType.Rectangle);
        background.SetCornerRadius(Dp(context, 8f));
        background.SetColor(fill);
        background.SetStroke(strokeWidthPx, stroke);
        editText.Background = background;

        var padH = Dp(context, 12f);
        var padV = Dp(context, 10f);
        editText.SetPadding(padH, padV, padH, padV);

        if (kind == InputKind.Multiline)
        {
            editText.Gravity = GravityFlags.Top | GravityFlags.Start;
            editText.SetMinHeight(Dp(context, 88f));
        }
        else
        {
            editText.Gravity = GravityFlags.CenterVertical | GravityFlags.Start;
            editText.SetMinHeight(Dp(context, 48f));
        }

        if (kind is InputKind.Picker or InputKind.DatePicker)
        {
            var resId = kind == InputKind.Picker
                ? Resource.Drawable.ic_caret_down
                : Resource.Drawable.ic_calendar_blank;
            var rawDrawable = ContextCompat.GetDrawable(context, resId);
            if (rawDrawable != null && DrawableCompat.Wrap(rawDrawable.Mutate()) is { } icon)
            {
                DrawableCompat.SetTint(icon, isDark ? IconDark : IconLight);
                var iconSize = Dp(context, 18f);
                icon.SetBounds(0, 0, iconSize, iconSize);
                editText.CompoundDrawablePadding = Dp(context, 8f);
                editText.SetCompoundDrawablesRelative(null, null, icon, null);
            }
        }
    }

    private static bool IsDarkTheme(Context context)
    {
        var userTheme = MauiApp.Current?.UserAppTheme ?? AppTheme.Unspecified;
        if (userTheme == AppTheme.Dark)
        {
            return true;
        }

        if (userTheme == AppTheme.Light)
        {
            return false;
        }

        var uiMode = context.Resources?.Configuration?.UiMode ?? Android.Content.Res.UiMode.NightUndefined;
        return (uiMode & Android.Content.Res.UiMode.NightMask) == Android.Content.Res.UiMode.NightYes;
    }

    private static int Dp(Context context, float dp)
    {
        var density = context.Resources?.DisplayMetrics?.Density ?? 1f;
        return Math.Max(1, (int)Math.Round(dp * density));
    }

    private enum InputKind
    {
        SingleLine,
        Multiline,
        Picker,
        DatePicker,
    }

    private sealed class HookMarker;
}
