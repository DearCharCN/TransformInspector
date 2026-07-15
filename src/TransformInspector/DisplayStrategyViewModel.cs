using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Media.Media3D;
using TransformInspector.Models;

namespace TransformInspector;

public sealed class DisplayStrategyViewModel : INotifyPropertyChanged
{
    private readonly DisplayStrategyConfig _model;
    private Vector3D _direction = new(1, 0, 0);
    private string _preview = string.Empty;
    private string _title = string.Empty;

    public DisplayStrategyViewModel(DisplayStrategyConfig model)
    {
        _model = model;
        RefreshPreview();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? StrategyChanged;

    public DisplayStrategyConfig Model => _model;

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

    public double VectorLength
    {
        get => _model.VectorLength;
        set
        {
            if (!double.IsFinite(value) || value < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "向量长度必须是大于或等于 0 的有限数值。");
            }

            if (_model.VectorLength.Equals(value))
            {
                return;
            }

            _model.VectorLength = value;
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

    public void SetDirection(Vector3D direction)
    {
        _direction = direction;
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        Vector3D scaled = _direction * _model.VectorLength;
        string x = FormatComponent(scaled.X);
        string y = FormatComponent(scaled.Y);
        string z = FormatComponent(scaled.Z);

        Preview = (_model.Template ?? string.Empty)
            .Replace("{x}", x, StringComparison.Ordinal)
            .Replace("{y}", y, StringComparison.Ordinal)
            .Replace("{z}", z, StringComparison.Ordinal);
    }

    private string FormatComponent(double value)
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
