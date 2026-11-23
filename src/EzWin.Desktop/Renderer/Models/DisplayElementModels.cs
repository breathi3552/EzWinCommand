using System.Text.Json;
using Microsoft.UI.Xaml.Controls;

namespace EzWin.Desktop.Renderer;

public class TextElementModel : UiElementModel
{
    private string _rawTemplate = string.Empty;
    private string _resolvedText = string.Empty;
    public string? Variant { get; set; }

    public string RawTemplate
    {
        get => _rawTemplate;
        set { _rawTemplate = value; OnPropertyChanged(); }
    }

    public string ResolvedText
    {
        get => _resolvedText;
        set { _resolvedText = value; OnPropertyChanged(); }
    }

    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        ResolvedText = StatePathResolver.ResolveTemplate(RawTemplate, stateRoot);
    }

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(TextBlock), nameof(TextBlock), "Display", this);
}

public class ImageElementModel : UiElementModel
{
    private string? _rawSource;
    private string? _resolvedSource;
    private string? _icon;

    public string? RawSource
    {
        get => _rawSource;
        set { _rawSource = value; OnPropertyChanged(); }
    }

    public string? ResolvedSource
    {
        get => _resolvedSource;
        set
        {
            _resolvedSource = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasValidImageUri));
        }
    }

    public string? Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlaceholderSymbol));
        }
    }

    public string PlaceholderSymbol => SemanticIconMapper.FormatSymbol(Icon ?? "music", "🖼️");
    public bool HasValidImageUri => Uri.TryCreate(ResolvedSource, UriKind.Absolute, out _);

    public string? Size { get; set; }
    public bool Rounded { get; set; }
    public string BaseUrl { get; set; } = string.Empty;

    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        if (!string.IsNullOrEmpty(hostBaseUrl))
        {
            BaseUrl = hostBaseUrl;
        }

        string? sourceToResolve;
        if (RawSource != null && RawSource.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(RawSource, stateRoot);
            sourceToResolve = val?.ToString();
        }
        else
        {
            sourceToResolve = RawSource;
        }

        var effectiveBase = !string.IsNullOrEmpty(hostBaseUrl) ? hostBaseUrl : BaseUrl;
        ResolvedSource = StatePathResolver.ResolveResourceUrl(sourceToResolve, effectiveBase);
    }

    public override void UpdateState(JsonElement state, string hostBaseUrl = "")
    {
        var effectiveBase = !string.IsNullOrEmpty(hostBaseUrl) ? hostBaseUrl : BaseUrl;
        RefreshFromState(state, effectiveBase);
    }

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(Microsoft.UI.Xaml.Controls.Image), nameof(Microsoft.UI.Xaml.Controls.Image), "Display", this);
}

public class ProgressElementModel : UiElementModel
{
    private object? _rawVal;
    private double _resolvedValue;
    private double _max = 100.0;
    private object? _rawMax;
    private string? _rawLabel;
    private string? _resolvedLabel;

    public string FormattedProgressText => $"{Math.Round(ResolvedValue, 1):0.#} / {Math.Round(Max, 1):0.#}";

    public object? RawValue
    {
        get => _rawVal;
        set { _rawVal = value; OnPropertyChanged(); }
    }

    public object? RawMax
    {
        get => _rawMax;
        set
        {
            _rawMax = value;
            OnPropertyChanged();
            if (value != null && double.TryParse(value.ToString(), out var parsed) && parsed > 0)
            {
                Max = parsed;
            }
        }
    }

    public double ResolvedValue
    {
        get => _resolvedValue;
        set
        {
            _resolvedValue = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FormattedProgressText));
        }
    }

    public double Max
    {
        get => _max;
        set
        {
            _max = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FormattedProgressText));
        }
    }

    public string? Label
    {
        get => _resolvedLabel ?? _rawLabel;
        set
        {
            _rawLabel = value;
            _resolvedLabel = value;
            OnPropertyChanged();
        }
    }

    public string? RawLabel
    {
        get => _rawLabel;
        set
        {
            _rawLabel = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Label));
        }
    }

    public string? ResolvedLabel
    {
        get => _resolvedLabel;
        set
        {
            _resolvedLabel = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Label));
        }
    }

    public override void RefreshFromState(JsonElement stateRoot, string hostBaseUrl = "")
    {
        RefreshConditions(stateRoot);
        if (RawValue is string s && s.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(s, stateRoot);
            if (val != null && double.TryParse(val.ToString(), out var parsed))
            {
                ResolvedValue = parsed;
            }
        }
        else if (RawValue != null && double.TryParse(RawValue.ToString(), out var parsed))
        {
            ResolvedValue = parsed;
        }

        if (RawMax is string sm && sm.StartsWith("$state"))
        {
            var val = StatePathResolver.ResolveValue(sm, stateRoot);
            if (val != null && double.TryParse(val.ToString(), out var parsed) && parsed > 0)
            {
                Max = parsed;
            }
        }
        else if (RawMax != null && double.TryParse(RawMax.ToString(), out var parsed) && parsed > 0)
        {
            Max = parsed;
        }

        if (!string.IsNullOrEmpty(RawLabel))
        {
            ResolvedLabel = StatePathResolver.ResolveTemplate(RawLabel, stateRoot);
        }
    }

    public override DesktopUiControlDescriptor DescribeControl() =>
        new(typeof(ProgressBar), nameof(ProgressBar), "Display", this);
}
