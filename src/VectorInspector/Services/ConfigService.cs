using System.IO;
using System.Text.Json;
using VectorInspector.Models;

namespace VectorInspector.Services;

public sealed class ConfigService
{
    private const string ConfigFileName = "VectorInspector.config.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string ConfigPath { get; } = Path.Combine(AppContext.BaseDirectory, ConfigFileName);

    public AppConfig Load(out string? warning)
    {
        warning = null;

        if (!File.Exists(ConfigPath))
        {
            return new AppConfig();
        }

        try
        {
            string json = File.ReadAllText(ConfigPath);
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
        config.SchemaVersion = 1;
        config.CoordinateSystem = config.CoordinateSystem == CoordinateSystemNames.LeftHanded
            ? CoordinateSystemNames.LeftHanded
            : CoordinateSystemNames.RightHanded;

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
    }

    private static bool IsValidLength(double value) => double.IsFinite(value) && value >= 0.0;
}
