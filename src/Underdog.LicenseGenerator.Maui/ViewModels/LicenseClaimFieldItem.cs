using CommunityToolkit.Mvvm.ComponentModel;
using Underdog.LicenseGenerator.Core.Models;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed record ProfilePickerOption(Guid? ProfileId, string DisplayName, ProductProfile? Profile);

public sealed record CustomerPickerOption(Guid? CustomerId, string DisplayName, CustomerRecord? Customer);

public sealed record HardwareFactorItem(string Code, string DisplayName, string Value);

/// <summary>
/// 签发页结构化扩展参数表单中的单个字段项。
/// </summary>
public partial class StructuredClaimFieldItem : ObservableObject
{
    public const string EmptyChoiceLabel = "（留空不写入）";
    public const string RequiredPromptLabel = "请选择...";

    private readonly Action _onChanged;
    private bool _syncing;

    public StructuredClaimFieldItem(ClaimFieldSchema schema, string initialValue, Action onChanged)
    {
        Schema = schema;
        _onChanged = onChanged;
        Key = schema.Key.Trim();
        var displayLabel = string.IsNullOrWhiteSpace(schema.Label) ? Key : $"{schema.Label} ({Key})";
        BaseTitleText = displayLabel;
        TypeBadgeText = schema.ValueType switch
        {
            ClaimValueType.Integer => "整数",
            ClaimValueType.Slug => "字母数字",
            ClaimValueType.Enum => "选项",
            ClaimValueType.Boolean => "开关",
            _ => "文本",
        };
        Description = schema.Description ?? string.Empty;
        HasDescription = !string.IsNullOrWhiteSpace(Description);

        IsEnum = schema.ValueType == ClaimValueType.Enum && schema.EnumOptions != null && schema.EnumOptions.Count > 0;
        IsBoolean = schema.ValueType == ClaimValueType.Boolean;
        IsTextEntry = !IsEnum && !IsBoolean;

        var emptyLabel = schema.IsRequired ? RequiredPromptLabel : EmptyChoiceLabel;
        var enumList = new List<string> { emptyLabel };
        if (schema.EnumOptions != null)
        {
            enumList.AddRange(schema.EnumOptions);
        }
        EnumChoices = enumList.ToArray();

        BoolChoices = new[] { emptyLabel, "true", "false" };

        Value = initialValue ?? string.Empty;
        ErrorText = string.Empty;
        SyncChoiceFromValue();
    }

    public ClaimFieldSchema Schema { get; }
    public string Key { get; }
    public string BaseTitleText { get; }
    public string TypeBadgeText { get; }
    public string Description { get; }
    public bool HasDescription { get; }
    public bool IsEnum { get; }
    public bool IsBoolean { get; }
    public bool IsTextEntry { get; }
    public string[] EnumChoices { get; }
    public string[] BoolChoices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleText))]
    [NotifyPropertyChangedFor(nameof(PlaceholderText))]
    public partial bool IsProvidedByTableColumn { get; set; }

    public string TitleText => Schema.IsRequired && !IsProvidedByTableColumn
        ? BaseTitleText + " *"
        : (IsProvidedByTableColumn ? BaseTitleText + "（表格列已映射）" : BaseTitleText);

    public string PlaceholderText => IsProvidedByTableColumn
        ? "可留空（表格列缺失时作兜底）"
        : (Schema.IsRequired ? "必填" : "留空不写入");

    [ObservableProperty]
    public partial string Value { get; set; }

    [ObservableProperty]
    public partial string? SelectedEnumChoice { get; set; }

    [ObservableProperty]
    public partial string? SelectedBoolChoice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; set; }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    partial void OnValueChanged(string value)
    {
        if (_syncing)
        {
            return;
        }

        SyncChoiceFromValue();
        _onChanged();
    }

    partial void OnSelectedEnumChoiceChanged(string? value)
    {
        if (_syncing || !IsEnum)
        {
            return;
        }

        _syncing = true;
        try
        {
            Value = string.IsNullOrEmpty(value) || value == EmptyChoiceLabel || value == RequiredPromptLabel
                ? string.Empty
                : value;
        }
        finally
        {
            _syncing = false;
        }

        _onChanged();
    }

    partial void OnSelectedBoolChoiceChanged(string? value)
    {
        if (_syncing || !IsBoolean)
        {
            return;
        }

        _syncing = true;
        try
        {
            Value = string.IsNullOrEmpty(value) || value == EmptyChoiceLabel || value == RequiredPromptLabel
                ? string.Empty
                : value;
        }
        finally
        {
            _syncing = false;
        }

        _onChanged();
    }

    private void SyncChoiceFromValue()
    {
        _syncing = true;
        try
        {
            if (IsEnum)
            {
                var match = string.IsNullOrWhiteSpace(Value)
                    ? null
                    : EnumChoices.FirstOrDefault(c => string.Equals(c, Value, StringComparison.OrdinalIgnoreCase));
                SelectedEnumChoice = match ?? (EnumChoices.Length > 0 ? EnumChoices[0] : null);
            }
            else if (IsBoolean)
            {
                var match = string.IsNullOrWhiteSpace(Value)
                    ? null
                    : BoolChoices.FirstOrDefault(c => string.Equals(c, Value, StringComparison.OrdinalIgnoreCase));
                SelectedBoolChoice = match ?? (BoolChoices.Length > 0 ? BoolChoices[0] : null);
            }
        }
        finally
        {
            _syncing = false;
        }
    }
}

/// <summary>
/// 表单中除方案预设之外的自由扩展键值对行。
/// </summary>
public partial class CustomClaimEntryItem : ObservableObject
{
    private readonly Action _onChanged;

    public CustomClaimEntryItem(string key, string value, Action onChanged)
    {
        _onChanged = onChanged;
        Key = key;
        Value = value;
    }

    [ObservableProperty]
    public partial string Key { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; }

    partial void OnKeyChanged(string value) => _onChanged();
    partial void OnValueChanged(string value) => _onChanged();
}
