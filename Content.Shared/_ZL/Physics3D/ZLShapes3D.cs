using System.Numerics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionShapes.ConvexShapes;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using BepuQuaternion = Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.Quaternion;
using BepuVector3 = Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.Vector3;

namespace Content.Shared.ZL.Physics3D;

/// <summary>Box2D's flat shapes stood up as BEPU's.</summary>
public static class ZLShapes3D
{
    /// <summary>The least a shape is left with across, in metres.</summary>
    private const float Thinnest = 0.05f;

    /// <summary>A turn seen from above.</summary>
    public static BepuQuaternion Turn(Angle angle) => BepuQuaternion.CreateFromAxisAngle(BepuVector3.UnitZ, (float) angle.Theta);

    /// <summary>
    /// A flat shape stood up from the floor, with where its middle is and how BEPU's version has to be turned.
    /// </summary>
    /// <param name="shrink">How much further in each of its sides is.</param>
    public static (ConvexShape Shape, BepuVector3 Centre, BepuQuaternion Turn) Extrude(IPhysShape flat, float height, float shrink = 0f)
    {
        if (flat is PhysShapeCircle circle)
        {
            // BEPU's cylinders stand along Y.
            return (new CylinderShape(height, MathF.Max(circle.Radius - shrink, Thinnest)),
                new BepuVector3(circle.Position.X, circle.Position.Y, height / 2f),
                BepuQuaternion.CreateFromAxisAngle(BepuVector3.UnitX, MathF.PI / 2f));
        }

        if (flat is not PolygonShape { VertexCount: > 0 } polygon)
            return Box(flat.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0), height, shrink);

        var bounds = Bounds(polygon);
        var box = polygon.VertexCount == 4;
        for (var i = 0; i < polygon.VertexCount; i++)
        {
            var corner = polygon.Vertices[i];
            box &= (MathHelper.CloseTo(corner.X, bounds.Left) || MathHelper.CloseTo(corner.X, bounds.Right))
                   && (MathHelper.CloseTo(corner.Y, bounds.Bottom) || MathHelper.CloseTo(corner.Y, bounds.Top));
        }

        if (box)
            return Box(bounds, height, shrink);

        // Diagonal walls and the like.
        var scale = 1f - MathF.Min(2f * shrink / MathF.Max(MathF.Min(bounds.Width, bounds.Height), Thinnest), 0.5f);
        var corners = new List<BepuVector3>();
        for (var i = 0; i < polygon.VertexCount; i++)
        {
            var corner = bounds.Center + (polygon.Vertices[i] - bounds.Center) * scale;
            corners.Add(new BepuVector3(corner.X, corner.Y, 0f));
            corners.Add(new BepuVector3(corner.X, corner.Y, height));
        }

        var hull = new ConvexHullShape(corners, out var middle);
        return (hull, middle, BepuQuaternion.Identity);
    }

    public static (ConvexShape Shape, BepuVector3 Centre, BepuQuaternion Turn) Box(Box2 bounds, float height, float shrink = 0f)
    {
        return (new BoxShape(
                MathF.Max(bounds.Width - 2f * shrink, Thinnest),
                MathF.Max(bounds.Height - 2f * shrink, Thinnest),
                height),
            new BepuVector3(bounds.Center.X, bounds.Center.Y, height / 2f),
            BepuQuaternion.Identity);
    }

    /// <summary>What a flat shape takes up on the entity it is on.</summary>
    public static Box2 Bounds(IPhysShape flat)
    {
        if (flat is not PolygonShape { VertexCount: > 0 } polygon)
            return flat.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);

        var bounds = Box2.FromTwoPoints(polygon.Vertices[0], polygon.Vertices[0]);
        for (var i = 1; i < polygon.VertexCount; i++)
        {
            bounds = bounds.ExtendToContain(polygon.Vertices[i]);
        }

        return bounds;
    }
}
