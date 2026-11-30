using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Simulation.MovingPlatforms;

/// <summary>
/// Authoritative analytical platform snapshot. Velocity is the instantaneous
/// right-hand velocity at a turnaround; no physics transform parenting exists.
/// </summary>
public readonly record struct MovingPlatformSample(
    int PlatformId, Aabb Bounds, Vector2D Velocity, double TimeSeconds)
{
    public RotatedShape? CollisionShape { get; init; }
    public double AngularVelocity { get; init; }
    public Vector2D PointVelocity(Vector2D worldPoint)
    {
        var r=worldPoint-(CollisionShape?.Center??Bounds.Center);
        return Velocity+new Vector2D(-r.Y,r.X)*AngularVelocity;
    }
}
