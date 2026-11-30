using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Simulation.Collision.Detection;

/// <summary>
/// Immutable geometric obstacle with a stable nonnegative ID.
/// The caller owns collider registration and assigns IDs; this is not a
/// scene object or an authoritative physics body.
/// </summary>
public sealed class StaticAabbCollider
{
    public int Id { get; }
    public Aabb Bounds { get; }
    /// <summary>Explicit rigid-body-only shaped surface until the analytical character motor supports shape contacts. Bounds is only its envelope.</summary>
    public RotatedShape? CollisionShape { get; }
    public bool IsShapeOnly=>CollisionShape is not null;
    private StaticAabbCollider(int id,RotatedShape shape,bool _):this(id,shape.Bounds) { CollisionShape=shape; }
    public static StaticAabbCollider FromShape(int id,RotatedShape shape)=>new(id,shape,true);

    public StaticAabbCollider(int id, Aabb bounds)
    {
        if (id < 0)
            throw new ArgumentOutOfRangeException(nameof(id));
        // Reject default(Aabb), which bypasses the geometry constructor.
        if (!bounds.IsValid)
            throw new ArgumentException("Collider requires a valid Aabb.", nameof(bounds));
        Id = id;
        Bounds = bounds;
    }
}
