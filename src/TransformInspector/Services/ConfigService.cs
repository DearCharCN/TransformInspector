using System.IO;
using System.Text.Json;
using TransformInspector.Models;

namespace TransformInspector.Services;

public sealed class ConfigService
{
    private const string ConfigFileName = "TransformInspector.config.json";
    private const string LegacyConfigFileName = "VectorInspector.config.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string ConfigPath { get; } = Path.Combine(AppContext.BaseDirectory, ConfigFileName);

    private string LegacyConfigPath { get; } = Path.Combine(AppContext.BaseDirectory, LegacyConfigFileName);

    public AppConfig Load(out string? warning)
    {
        warning = null;

        string sourcePath = File.Exists(ConfigPath)
            ? ConfigPath
            : LegacyConfigPath;

        if (!File.Exists(sourcePath))
        {
            return new AppConfig();
        }

        try
        {
            string json = File.ReadAllText(sourcePath);
            AppConfig? config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            if (config is null)
            {
                warning = "配置文件内容为空，已使用默认配置。";
                return new AppConfig();
            }

            Normalize(config);
            return config;
        }
        catch (Exception exception)
        {
            warning = $"读取配置失败，已使用默认配置：{exception.Message}";
            return new AppConfig();
        }
    }

    public bool TrySave(AppConfig config, out string? error)
    {
        error = null;
        string temporaryPath = ConfigPath + ".tmp";

        try
        {
            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, ConfigPath, true);
            return true;
        }
        catch (Exception exception)
        {
            error = $"无法将配置保存到程序目录：{exception.Message}";

            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch
            {
                // The original save error is more useful to the user.
            }

            return false;
        }
    }

    private static void Normalize(AppConfig config)
    {
        config.SchemaVersion = 3;
        config.ActiveInspectorTab = config.ActiveInspectorTab == InspectorTabNames.Rotation
            ? InspectorTabNames.Rotation
            : InspectorTabNames.Vector;
        config.CoordinateSystem = config.CoordinateSystem == CoordinateSystemNames.LeftHanded
            ? CoordinateSystemNames.LeftHanded
            : CoordinateSystemNames.RightHanded;
        config.RotationCoordinateSystem = config.RotationCoordinateSystem == CoordinateSystemNames.LeftHanded
            ? CoordinateSystemNames.LeftHanded
            : CoordinateSystemNames.RightHanded;
        config.RotationMatrixDisplayMode = config.RotationMatrixDisplayMode == MatrixDisplayModeNames.Columns
            ? MatrixDisplayModeNames.Columns
            : MatrixDisplayModeNames.Rows;

        if (!double.IsFinite(config.CameraYawRadians))
        {
            config.CameraYawRadians = 0.69;
        }
        else
        {
            config.CameraYawRadians = Math.IEEERemainder(config.CameraYawRadians, Math.Tau);
        }

        config.CameraPitchRadians = double.IsFinite(config.CameraPitchRadians)
            ? Math.Clamp(config.CameraPitchRadians, -1.45, 1.45)
            : 0.43;

        if (!IsValidLength(config.VectorLength))
        {
            config.VectorLength = 1.0;
        }

        double directionLengthSquared =
            config.DirectionX * config.DirectionX +
            config.DirectionY * config.DirectionY +
            config.DirectionZ * config.DirectionZ;

        if (!double.IsFinite(directionLengthSquared) || directionLengthSquared < 1e-20)
        {
            config.DirectionX = 1.0;
            config.DirectionY = 0.0;
            config.DirectionZ = 0.0;
        }
        else
        {
            double inverseLength = 1.0 / Math.Sqrt(directionLengthSquared);
            config.DirectionX *= inverseLength;
            config.DirectionY *= inverseLength;
            config.DirectionZ *= inverseLength;
        }

        config.DisplayStrategies ??= [];
        foreach (DisplayStrategyConfig strategy in config.DisplayStrategies)
        {
            strategy.Id = string.IsNullOrWhiteSpace(strategy.Id)
                ? Guid.NewGuid().ToString("N")
                : strategy.Id;
            strategy.Template ??= string.Empty;
            strategy.DecimalPlaces = Math.Clamp(strategy.DecimalPlaces, 0, 15);
            if (!IsValidLength(strategy.VectorLength))
            {
                strategy.VectorLength = config.VectorLength;
            }
        }

        if (!TryNormalize(
                config.RotationAxisX,
                config.RotationAxisY,
                config.RotationAxisZ,
                out double axisX,
                out double axisY,
                out double axisZ))
        {
            config.RotationAxisX = 0.0;
            config.RotationAxisY = 1.0;
            config.RotationAxisZ = 0.0;
            axisX = 0.0;
            axisY = 1.0;
            axisZ = 0.0;
        }

        if (!double.IsFinite(config.RotationAngleDegrees))
        {
            config.RotationAngleDegrees = 45.0;
        }

        double referenceDot =
            config.RotationReferenceX * axisX +
            config.RotationReferenceY * axisY +
            config.RotationReferenceZ * axisZ;
        double projectedX = config.RotationReferenceX - axisX * referenceDot;
        double projectedY = config.RotationReferenceY - axisY * referenceDot;
        double projectedZ = config.RotationReferenceZ - axisZ * referenceDot;

        if (!TryNormalize(projectedX, projectedY, projectedZ, out projectedX, out projectedY, out projectedZ))
        {
            FindPerpendicular(axisX, axisY, axisZ, out projectedX, out projectedY, out projectedZ);
        }

        config.RotationReferenceX = projectedX;
        config.RotationReferenceY = projectedY;
        config.RotationReferenceZ = projectedZ;

        config.RotationDisplayStrategies ??= [];
        foreach (RotationDisplayStrategyConfig strategy in config.RotationDisplayStrategies)
        {
            strategy.Id = string.IsNullOrWhiteSpace(strategy.Id)
                ? Guid.NewGuid().ToString("N")
                : strategy.Id;
            strategy.Template ??= string.Empty;
            strategy.DecimalPlaces = Math.Clamp(strategy.DecimalPlaces, 0, 15);
        }
    }

    private static bool IsValidLength(double value) => double.IsFinite(value) && value >= 0.0;

    private static bool TryNormalize(
        double x,
        double y,
        double z,
        out double normalizedX,
        out double normalizedY,
        out double normalizedZ)
    {
        double lengthSquared = x * x + y * y + z * z;
        if (!double.IsFinite(lengthSquared) || lengthSquared < 1e-20)
        {
            normalizedX = normalizedY = normalizedZ = 0.0;
            return false;
        }

        double inverseLength = 1.0 / Math.Sqrt(lengthSquared);
        normalizedX = x * inverseLength;
        normalizedY = y * inverseLength;
        normalizedZ = z * inverseLength;
        return true;
    }

    private static void FindPerpendicular(
        double axisX,
        double axisY,
        double axisZ,
        out double x,
        out double y,
        out double z)
    {
        if (Math.Abs(axisY) < 0.85)
        {
            x = -axisZ;
            y = 0.0;
            z = axisX;
        }
        else
        {
            x = 0.0;
            y = axisZ;
            z = -axisY;
        }

        TryNormalize(x, y, z, out x, out y, out z);
    }
}
