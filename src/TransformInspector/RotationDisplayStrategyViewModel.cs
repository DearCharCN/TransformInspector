using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using TransformInspector.Models;

namespace TransformInspector;

public readonly record struct RotationDisplayValues(
    double AxisX,
    double AxisY,
    double AxisZ,
    double QuaternionX,
    double QuaternionY,
    double QuaternionZ,
    double QuaternionW,
    double AngleDegrees,
    double AngleRadians,
    double EulerX,
    double EulerY,
    double EulerZ);

public sealed class RotationDisplayStrategyViewModel : INotifyPropertyChanged
{
    private readonly RotationDisplayStrategyConfig _model;
    private RotationDisplayValues _values;
    private string _preview = string.Empty;
    private string _title = string.Empty;

    public RotationDisplayStrategyViewModel(RotationDisplayStrategyConfig model)
    {
        _model = model;
        RefreshPreview();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? StrategyChanged;

    public RotationDisplayStrategyConfig Model => _model;

    public string Title
    {
        get => _title;
        set => SetField(ref _title, value);
    }

    public string Template
    {
        get => _model.Template;
        set
        {
            if (_model.Template == value)
            {
                return;
            }

            _model.Template = value ?? string.Empty;
            OnPropertyChanged();
            RefreshPreview();
            StrategyChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public int DecimalPlaces
    {
        get => _model.DecimalPlaces;
        set
        {
            if (value is < 0 or > 15)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "小数点精度必须是 0 到 15 之间的整数。");
            }

            if (_model.DecimalPlaces == value)
            {
                return;
            }

            _model.DecimalPlaces = value;
            OnPropertyChanged();
            RefreshPreview();
            StrategyChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string Preview
    {
        get => _preview;
        private set => SetField(ref _preview, value);
    }

    public void SetValues(RotationDisplayValues values)
    {
        _values = values;
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        string result = _model.Template ?? string.Empty;
        result = result.Replace("{ax}", Format(_values.AxisX), StringComparison.Ordinal);
        result = result.Replace("{ay}", Format(_values.AxisY), StringComparison.Ordinal);
        result = result.Replace("{az}", Format(_values.AxisZ), StringComparison.Ordinal);
        result = result.Replace("{qx}", Format(_values.QuaternionX), StringComparison.Ordinal);
        result = result.Replace("{qy}", Format(_values.QuaternionY), StringComparison.Ordinal);
        result = result.Replace("{qz}", Format(_values.QuaternionZ), StringComparison.Ordinal);
        result = result.Replace("{qw}", Format(_values.QuaternionW), StringComparison.Ordinal);
        result = result.Replace("{ag}", Format(_values.AngleDegrees), StringComparison.Ordinal);
        result = result.Replace("{rdi}", Format(_values.AngleRadians), StringComparison.Ordinal);
        result = result.Replace("{ex}", Format(_values.EulerX), StringComparison.Ordinal);
        result = result.Replace("{ey}", Format(_values.EulerY), StringComparison.Ordinal);
        result = result.Replace("{ez}", Format(_values.EulerZ), StringComparison.Ordinal);
        Preview = result;
    }

    private string Format(double value)
    {
        string formatted = value.ToString($"F{_model.DecimalPlaces}", CultureInfo.InvariantCulture);
        if (formatted.StartsWith('-') &&
            double.TryParse(formatted, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
            parsed == 0.0)
        {
            return formatted[1..];
        }

        return formatted;
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
