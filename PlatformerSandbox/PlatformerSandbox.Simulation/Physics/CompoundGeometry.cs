using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Collision.Detection;

namespace PlatformerSandbox.Simulation.Physics;

/// <summary>Immutable non-overlapping convex fixtures in one local frame.
/// Mass is uniform areal density; each fixture's center is its centroid.
/// Static fixture expansion is supported. Dynamic and platform integration
/// require a multi-manifold solver; never substitute the envelope for collision.
/// </summary>
public sealed class CompoundGeometry
{
    public IReadOnlyList<RotatedShape> Fixtures { get; }
    public Vector2D Centroid { get; }
    public double Area { get; }
    public double UnitMassInertia { get; }
    public CompoundGeometry(IEnumerable<RotatedShape> fixtures)
    {
        ArgumentNullException.ThrowIfNull(fixtures);
        var pieces=fixtures.ToArray();
        if(pieces.Length<1||pieces.Length>64||pieces.Any(p=>p is null))throw new ArgumentException("A compound requires 1–64 convex fixtures.");
        double total=0;Vector2D center=default;double moment=0;
        for(int i=0;i<pieces.Length;i++)
        {
            var p=pieces[i];
            for(int j=0;j<i;j++)if(RotatedCollision.Query(p,pieces[j]).Separation < -RotatedCollision.ContactTolerance)
                throw new ArgumentException("Compound fixtures must not overlap.");
            double area=FixtureArea(p);total+=area;center+=p.Center*area;
            if(!double.IsFinite(total)||total<=0)throw new ArgumentException("Invalid compound area.");
        }
        Centroid=center*(1/total);Area=total;
        foreach(var p in pieces)
        {
            var r=p.Center-Centroid;double local=p.Kind switch
            {
                RotatedShapeKind.Circle=>p.Radius*p.Radius/2,
                RotatedShapeKind.Polygon=>p.Hull!.UnitMassInertia,
                _=>(p.HalfExtents.X*p.HalfExtents.X+p.HalfExtents.Y*p.HalfExtents.Y)/3
            };
            moment+=FixtureArea(p)*(local+r.X*r.X+r.Y*r.Y);
        }
        UnitMassInertia=moment/total;
        if(!double.IsFinite(UnitMassInertia)||UnitMassInertia<=0)throw new ArgumentException("Invalid compound inertia.");
        Fixtures=Array.AsReadOnly(pieces.Select(p=>p.WithPose(p.Center-Centroid,p.Angle)).ToArray());
    }
    private static double FixtureArea(RotatedShape p)=>p.Kind switch
    {
        RotatedShapeKind.Circle=>Math.PI*p.Radius*p.Radius,
        RotatedShapeKind.Polygon=>p.Hull!.Area,
        _=>4*p.HalfExtents.X*p.HalfExtents.Y
    };
    public IReadOnlyList<RotatedShape> At(Vector2D center,double angle)
    {
        angle=AngularMotion.Normalize(angle);double c=Math.Cos(angle),s=Math.Sin(angle);
        return Array.AsReadOnly(Fixtures.Select(p=>p.WithPose(center+new Vector2D(c*p.Center.X-s*p.Center.Y,s*p.Center.X+c*p.Center.Y),angle+p.Angle)).ToArray());
    }
    // Each child retains a unique collision ID. Caller reserves the complete
    // consecutive ID range; seam removal is not implicit in this adapter.
    public IReadOnlyList<StaticAabbCollider> CreateStaticFixtures(int firstId,Vector2D center,double angle=0)
    {
        if(firstId<0)throw new ArgumentOutOfRangeException(nameof(firstId));
        return Array.AsReadOnly(At(center,angle).Select((p,i)=>StaticAabbCollider.FromShape(checked(firstId+i),p)).ToArray());
    }
}
