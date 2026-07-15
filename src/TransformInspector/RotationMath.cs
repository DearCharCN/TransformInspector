using System.Numerics;
using System.Windows.Media.Media3D;
using NumericsQuaternion = System.Numerics.Quaternion;

namespace TransformInspector;

public static class RotationMath
{
    public static NumericsQuaternion FromAxisAngle(Vector3D axis, double angleDegrees)
    {
        Vector3D normalizedAxis = NormalizeOrDefault(axis, new Vector3D(0, 1, 0));
        double halfAngle = angleDegrees * Math.PI / 360.0;
        double sine = Math.Sin(halfAngle);

        return Normalize(new NumericsQuaternion(
            (float)(normalizedAxis.X * sine),
            (float)(normalizedAxis.Y * sine),
            (float)(normalizedAxis.Z * sine),
            (float)Math.Cos(halfAngle)));
    }

    public static NumericsQuaternion FromEulerXyzDegrees(Vector3D eulerDegrees)
    {
        double halfX = eulerDegrees.X * Math.PI / 360.0;
        double halfY = eulerDegrees.Y * Math.PI / 360.0;
        double halfZ = eulerDegrees.Z * Math.PI / 360.0;

        var xRotation = new NumericsQuaternion((float)Math.Sin(halfX), 0, 0, (float)Math.Cos(halfX));
        var yRotation = new NumericsQuaternion(0, (float)Math.Sin(halfY), 0, (float)Math.Cos(halfY));
        var zRotation = new NumericsQuaternion(0, 0, (float)Math.Sin(halfZ), (float)Math.Cos(halfZ));

        // Column-vector convention: X is applied first, then Y, then Z.
        return Normalize(Multiply(Multiply(zRotation, yRotation), xRotation));
    }

    public static Vector3D ToEulerXyzDegrees(NumericsQuaternion quaternion)
    {
        double[,] matrix = ToMatrix(quaternion);
        double y = Math.Asin(Math.Clamp(-matrix[2, 0], -1.0, 1.0));
        double cosineY = Math.Cos(y);
        double x;
        double z;

        if (Math.Abs(cosineY) > 1e-7)
        {
            x = Math.Atan2(matrix[2, 1], matrix[2, 2]);
            z = Math.Atan2(matrix[1, 0], matrix[0, 0]);
        }
        else
        {
            x = Math.Atan2(-matrix[1, 2], matrix[1, 1]);
            z = 0.0;
        }

        const double radiansToDegrees = 180.0 / Math.PI;
        return new Vector3D(x * radiansToDegrees, y * radiansToDegrees, z * radiansToDegrees);
    }

    public static void ToAxisAngle(
        NumericsQuaternion quaternion,
        out Vector3D axis,
        out double angleDegrees)
    {
        NumericsQuaternion normalized = Normalize(quaternion);
        double w = Math.Clamp(normalized.W, -1.0f, 1.0f);
        double halfAngle = Math.Acos(w);
        double sine = Math.Sin(halfAngle);

        if (Math.Abs(sine) < 1e-7)
        {
            axis = new Vector3D(0, 1, 0);
            angleDegrees = 0.0;
            return;
        }

        axis = new Vector3D(
            normalized.X / sine,
            normalized.Y / sine,
            normalized.Z / sine);
        axis.Normalize();
        angleDegrees = halfAngle * 360.0 / Math.PI;
    }

    public static double[,] ToMatrix(NumericsQuaternion quaternion)
    {
        NumericsQuaternion q = Normalize(quaternion);
        double x = q.X;
        double y = q.Y;
        double z = q.Z;
        double w = q.W;

        return new[,]
        {
            { 1.0 - 2.0 * (y * y + z * z), 2.0 * (x * y - z * w), 2.0 * (x * z + y * w) },
            { 2.0 * (x * y + z * w), 1.0 - 2.0 * (x * x + z * z), 2.0 * (y * z - x * w) },
            { 2.0 * (x * z - y * w), 2.0 * (y * z + x * w), 1.0 - 2.0 * (x * x + y * y) }
        };
    }

    public static Vector3D Rotate(Vector3D vector, Vector3D axis, double angleDegrees)
    {
        Vector3D normalizedAxis = NormalizeOrDefault(axis, new Vector3D(0, 1, 0));
        double radians = angleDegrees * Math.PI / 180.0;
        double cosine = Math.Cos(radians);
        double sine = Math.Sin(radians);

        return vector * cosine +
               Vector3D.CrossProduct(normalizedAxis, vector) * sine +
               normalizedAxis * Vector3D.DotProduct(normalizedAxis, vector) * (1.0 - cosine);
    }

    public static double SignedAngleDegrees(Vector3D from, Vector3D to, Vector3D axis)
    {
        Vector3D normalizedFrom = NormalizeOrDefault(from, new Vector3D(1, 0, 0));
        Vector3D normalizedTo = NormalizeOrDefault(to, normalizedFrom);
        Vector3D normalizedAxis = NormalizeOrDefault(axis, new Vector3D(0, 1, 0));
        double sine = Vector3D.DotProduct(
            normalizedAxis,
            Vector3D.CrossProduct(normalizedFrom, normalizedTo));
        double cosine = Math.Clamp(Vector3D.DotProduct(normalizedFrom, normalizedTo), -1.0, 1.0);
        double angle = Math.Atan2(sine, cosine) * 180.0 / Math.PI;
        return angle < 0.0 ? angle + 360.0 : angle;
    }

    public static Vector3D ProjectOntoPlane(Vector3D vector, Vector3D planeNormal)
    {
        Vector3D normal = NormalizeOrDefault(planeNormal, new Vector3D(0, 1, 0));
        return vector - normal * Vector3D.DotProduct(vector, normal);
    }

    public static Vector3D FindPerpendicular(Vector3D axis)
    {
        Vector3D normalizedAxis = NormalizeOrDefault(axis, new Vector3D(0, 1, 0));
        Vector3D helper = Math.Abs(normalizedAxis.Y) < 0.85
            ? new Vector3D(0, 1, 0)
            : new Vector3D(1, 0, 0);
        Vector3D perpendicular = Vector3D.CrossProduct(normalizedAxis, helper);
        perpendicular.Normalize();
        return perpendicular;
    }

    public static Vector3D NormalizeOrDefault(Vector3D value, Vector3D fallback)
    {
        if (!double.IsFinite(value.LengthSquared) || value.LengthSquared < 1e-20)
        {
            Vector3D normalizedFallback = fallback;
            normalizedFallback.Normalize();
            return normalizedFallback;
        }

        value.Normalize();
        return value;
    }

    private static NumericsQuaternion Multiply(NumericsQuaternion left, NumericsQuaternion right) =>
        new(
            left.W * right.X + left.X * right.W + left.Y * right.Z - left.Z * right.Y,
            left.W * right.Y - left.X * right.Z + left.Y * right.W + left.Z * right.X,
            left.W * right.Z + left.X * right.Y - left.Y * right.X + left.Z * right.W,
            left.W * right.W - left.X * right.X - left.Y * right.Y - left.Z * right.Z);

    private static NumericsQuaternion Normalize(NumericsQuaternion quaternion)
    {
        float lengthSquared = quaternion.LengthSquared();
        return !float.IsFinite(lengthSquared) || lengthSquared < 1e-20f
            ? NumericsQuaternion.Identity
            : NumericsQuaternion.Normalize(quaternion);
    }
}
