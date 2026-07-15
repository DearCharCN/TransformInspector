namespace VectorInspector.Models;

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 1;

    public string CoordinateSystem { get; set; } = CoordinateSystemNames.RightHanded;

    public double VectorLength { get; set; } = 1.0;

    public double DirectionX { get; set; } = 1.0;

    public double DirectionY { get; set; }

    public double DirectionZ { get; set; }

    public List<DisplayStrategyConfig> DisplayStrategies { get; set; } =
    [
        new DisplayStrategyConfig()
    ];
}

public sealed class DisplayStrategyConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Template { get; set; } = "Vector3({x}, {y}, {z})";

    public int DecimalPlaces { get; set; } = 3;

    public double VectorLength { get; set; } = 1.0;
}

public static class CoordinateSystemNames
{
    public const string LeftHanded = "LeftHanded";
    public const string RightHanded = "RightHanded";
}
