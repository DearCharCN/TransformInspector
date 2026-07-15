using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace TransformInspector.Rendering;

public static class MeshFactory
{
    public static GeometryModel3D CreateCylinder(
        Point3D start,
        Point3D end,
        double radius,
        Color color,
        int segments = 18)
    {
        Vector3D axis = end - start;
        if (axis.LengthSquared < 1e-20)
        {
            return CreateSphere(start, Math.Max(radius, 0.001), color, 8, 6);
        }

        axis.Normalize();
        CreatePerpendicularBasis(axis, out Vector3D basisU, out Vector3D basisV);

        var mesh = new MeshGeometry3D();
        for (int index = 0; index < segments; index++)
        {
            double angle = 2.0 * Math.PI * index / segments;
            Vector3D offset = radius * (Math.Cos(angle) * basisU + Math.Sin(angle) * basisV);
            mesh.Positions.Add(start + offset);
            mesh.Positions.Add(end + offset);
            mesh.Normals.Add(offset);
            mesh.Normals.Add(offset);
        }

        int startCenterIndex = mesh.Positions.Count;
        mesh.Positions.Add(start);
        mesh.Normals.Add(-axis);
        int endCenterIndex = mesh.Positions.Count;
        mesh.Positions.Add(end);
        mesh.Normals.Add(axis);

        for (int index = 0; index < segments; index++)
        {
            int next = (index + 1) % segments;
            int startCurrent = index * 2;
            int endCurrent = startCurrent + 1;
            int startNext = next * 2;
            int endNext = startNext + 1;

            AddTriangle(mesh, startCurrent, endCurrent, endNext);
            AddTriangle(mesh, startCurrent, endNext, startNext);
            AddTriangle(mesh, startCenterIndex, startNext, startCurrent);
            AddTriangle(mesh, endCenterIndex, endCurrent, endNext);
        }

        return CreateModel(mesh, color);
    }

    public static Model3DGroup CreateArrow(
        Point3D start,
        Point3D end,
        double shaftRadius,
        Color color,
        double headLengthRatio = 0.22)
    {
        var group = new Model3DGroup();
        Vector3D direction = end - start;
        double length = direction.Length;
        if (length < 1e-10)
        {
            return group;
        }

        direction.Normalize();
        double maximumHeadLength = length * 0.45;
        double minimumHeadLength = Math.Min(shaftRadius * 3.5, maximumHeadLength);
        double headLength = Math.Clamp(length * headLengthRatio, minimumHeadLength, maximumHeadLength);
        Point3D headBase = end - direction * headLength;

        group.Children.Add(CreateCylinder(start, headBase, shaftRadius, color));
        group.Children.Add(CreateCone(headBase, end, shaftRadius * 2.35, color));
        return group;
    }

    public static GeometryModel3D CreateCone(
        Point3D baseCenter,
        Point3D tip,
        double radius,
        Color color,
        int segments = 20)
    {
        Vector3D axis = tip - baseCenter;
        if (axis.LengthSquared < 1e-20)
        {
            return CreateSphere(baseCenter, Math.Max(radius, 0.001), color, 8, 6);
        }

        axis.Normalize();
        CreatePerpendicularBasis(axis, out Vector3D basisU, out Vector3D basisV);
        var mesh = new MeshGeometry3D();

        for (int index = 0; index < segments; index++)
        {
            double angle = 2.0 * Math.PI * index / segments;
            Vector3D offset = radius * (Math.Cos(angle) * basisU + Math.Sin(angle) * basisV);
            mesh.Positions.Add(baseCenter + offset);
        }

        int tipIndex = mesh.Positions.Count;
        mesh.Positions.Add(tip);
        int centerIndex = mesh.Positions.Count;
        mesh.Positions.Add(baseCenter);

        for (int index = 0; index < segments; index++)
        {
            int next = (index + 1) % segments;
            AddTriangle(mesh, index, tipIndex, next);
            AddTriangle(mesh, centerIndex, next, index);
        }

        return CreateModel(mesh, color);
    }

    public static GeometryModel3D CreateSphere(
        Point3D center,
        double radius,
        Color color,
        int longitudeSegments = 20,
        int latitudeSegments = 12)
    {
        var mesh = new MeshGeometry3D();

        for (int latitude = 0; latitude <= latitudeSegments; latitude++)
        {
            double polar = Math.PI * latitude / latitudeSegments;
            double y = Math.Cos(polar);
            double ringRadius = Math.Sin(polar);

            for (int longitude = 0; longitude <= longitudeSegments; longitude++)
            {
                double azimuth = 2.0 * Math.PI * longitude / longitudeSegments;
                var normal = new Vector3D(
                    ringRadius * Math.Cos(azimuth),
                    y,
                    ringRadius * Math.Sin(azimuth));
                mesh.Positions.Add(center + normal * radius);
                mesh.Normals.Add(normal);
            }
        }

        int rowLength = longitudeSegments + 1;
        for (int latitude = 0; latitude < latitudeSegments; latitude++)
        {
            for (int longitude = 0; longitude < longitudeSegments; longitude++)
            {
                int current = latitude * rowLength + longitude;
                int nextRow = current + rowLength;
                AddTriangle(mesh, current, nextRow, current + 1);
                AddTriangle(mesh, current + 1, nextRow, nextRow + 1);
            }
        }

        return CreateModel(mesh, color);
    }

    public static GeometryModel3D CreateTriangleFan(
        Point3D center,
        IReadOnlyList<Point3D> rimPoints,
        Color color)
    {
        var mesh = new MeshGeometry3D();
        mesh.Positions.Add(center);
        foreach (Point3D point in rimPoints)
        {
            mesh.Positions.Add(point);
        }

        for (int index = 0; index < rimPoints.Count - 1; index++)
        {
            AddTriangle(mesh, 0, index + 1, index + 2);
        }

        return CreateModel(mesh, color);
    }

    private static GeometryModel3D CreateModel(MeshGeometry3D mesh, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var material = new DiffuseMaterial(brush);
        material.Freeze();
        mesh.Freeze();

        var model = new GeometryModel3D(mesh, material)
        {
            BackMaterial = material
        };
        return model;
    }

    private static void CreatePerpendicularBasis(
        Vector3D axis,
        out Vector3D basisU,
        out Vector3D basisV)
    {
        Vector3D helper = Math.Abs(axis.Y) < 0.85
            ? new Vector3D(0, 1, 0)
            : new Vector3D(1, 0, 0);

        basisU = Vector3D.CrossProduct(axis, helper);
        basisU.Normalize();
        basisV = Vector3D.CrossProduct(axis, basisU);
        basisV.Normalize();
    }

    private static void AddTriangle(MeshGeometry3D mesh, int first, int second, int third)
    {
        mesh.TriangleIndices.Add(first);
        mesh.TriangleIndices.Add(second);
        mesh.TriangleIndices.Add(third);
    }
}
