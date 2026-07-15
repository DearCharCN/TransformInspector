namespace TransformInspector.Models;

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 3;

    public string ActiveInspectorTab { get; set; } = InspectorTabNames.Vector;

    public double CameraYawRadians { get; set; } = 0.69;

    public double CameraPitchRadians { get; set; } = 0.43;

    public string CoordinateSystem { get; set; } = CoordinateSystemNames.RightHanded;

    public double VectorLength { get; set; } = 1.0;

    public double DirectionX { get; set; } = 1.0;

    public double DirectionY { get; set; }

    public double DirectionZ { get; set; }

    public List<DisplayStrategyConfig> DisplayStrategies { get; set; } =
    [
        new DisplayStrategyConfig()
    ];

    public string RotationCoordinateSystem { get; set; } = CoordinateSystemNames.RightHanded;

    public double RotationAxisX { get; set; }

    public double RotationAxisY { get; set; } = 1.0;

    public double RotationAxisZ { get; set; }

    public double RotationAngleDegrees { get; set; } = 45.0;

    public double RotationReferenceX { get; set; } = 1.0;

    public double RotationReferenceY { get; set; }

    public double RotationReferenceZ { get; set; }

    public string RotationMatrixDisplayMode { get; set; } = MatrixDisplayModeNames.Rows;

    public List<RotationDisplayStrategyConfig> RotationDisplayStrategies { get; set; } =
    [
        new RotationDisplayStrategyConfig()
    ];
}

public sealed class DisplayStrategyConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Template { get; set; } = "Vector3({x}, {y}, {z})";

    public int DecimalPlaces { get; set; } = 3;

    public double VectorLength { get; set; } = 1.0;
}

public sealed class RotationDisplayStrategyConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Template { get; set; } = "Quaternion({qx}, {qy}, {qz}, {qw})";

    public int DecimalPlaces { get; set; } = 3;
}

public static class CoordinateSystemNames
{
    public const string LeftHanded = "LeftHanded";
    public const string RightHanded = "RightHanded";
}

public static class InspectorTabNames
{
    public const string Vector = "Vector";
    public const string Rotation = "Rotation";
}

public static class MatrixDisplayModeNames
{
    public const string Rows = "Rows";
    public const string Columns = "Columns";
}
