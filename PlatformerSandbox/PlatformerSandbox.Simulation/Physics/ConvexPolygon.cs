using PlatformerSandbox.Foundation.Geometry;

namespace PlatformerSandbox.Simulation.Physics;

/// <summary>Immutable, strictly convex CCW hull, centered on its area centroid.
/// Input vertices are local world units; winding is normalized, never convexified.
/// Curved authored silhouettes can be approximated to an explicit chord error.
/// </summary>
public sealed class ConvexPolygon : IEquatable<ConvexPolygon>
{
    private readonly Vector2D[] _vertices;
    public IReadOnlyList<Vector2D> Vertices { get; }
    public Vector2D HalfExtents { get; }
    public double Area { get; }
    public double Radius { get; }
    public double FeatureRadius { get; }
    public double UnitMassInertia { get; }
    private static double Dot(Vector2D a,Vector2D b)=>a.X*b.X+a.Y*b.Y;
    private static double Cross(Vector2D a,Vector2D b)=>a.X*b.Y-a.Y*b.X;
    public ConvexPolygon(IEnumerable<Vector2D> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        var v=vertices.ToArray();
        if(v.Length<3||v.Length>128||v.Distinct().Count()!=v.Length)throw new ArgumentException("A hull requires 3–128 distinct vertices.");
        double twiceArea=0;
        for(int i=0;i<v.Length;i++)twiceArea+=Cross(v[i],v[(i+1)%v.Length]);
        if(!double.IsFinite(twiceArea)||Math.Abs(twiceArea)<1e-10)throw new ArgumentException("Degenerate hull.");
        if(twiceArea<0){Array.Reverse(v);twiceArea=-twiceArea;}
        // Every non-edge vertex must be strictly inside every directed edge.
        // This also rejects self-intersecting, concave, and collinear input.
        for(int i=0;i<v.Length;i++)for(int j=0;j<v.Length;j++)
            if(j!=i&&j!=(i+1)%v.Length&&Cross(v[(i+1)%v.Length]-v[i],v[j]-v[i])<=1e-12)
                throw new ArgumentException("Hull must be a strictly convex boundary in cyclic order.");
        Vector2D centroid=default;
        for(int i=0;i<v.Length;i++) {var a=v[i];var b=v[(i+1)%v.Length];centroid+=(a+b)*Cross(a,b);}
        centroid*=1/(3*twiceArea);
        _vertices=v.Select(p=>p-centroid).ToArray();Vertices=Array.AsReadOnly(_vertices);
        Area=twiceArea/2;
        HalfExtents=new(_vertices.Max(p=>Math.Abs(p.X)),_vertices.Max(p=>Math.Abs(p.Y)));
        Radius=Math.Sqrt(_vertices.Max(p=>Dot(p,p)));
        double moment=0,feature=double.PositiveInfinity;
        for(int i=0;i<_vertices.Length;i++)
        {
            var a=_vertices[i];var b=_vertices[(i+1)%_vertices.Length];
            moment+=Cross(a,b)*(Dot(a,a)+Dot(a,b)+Dot(b,b));
            var d=b-a;var n=new Vector2D(d.Y,-d.X)*(1/Math.Sqrt(Dot(d,d)));
            double lo=double.PositiveInfinity,hi=double.NegativeInfinity;
            foreach(var p in _vertices){double q=Dot(p,n);lo=Math.Min(lo,q);hi=Math.Max(hi,q);}
            feature=Math.Min(feature,(hi-lo)*.5);
        }
        UnitMassInertia=moment/(6*twiceArea);FeatureRadius=feature;
        if(!double.IsFinite(UnitMassInertia)||UnitMassInertia<=0||!double.IsFinite(FeatureRadius)||FeatureRadius<=0)
            throw new ArgumentException("Invalid hull mass properties.");
    }
    public bool Equals(ConvexPolygon? other)=>other is not null&&_vertices.SequenceEqual(other._vertices);
    public override bool Equals(object? obj)=>obj is ConvexPolygon other&&Equals(other);
    public override int GetHashCode(){var hash=new HashCode();foreach(var p in _vertices)hash.Add(p);return hash.ToHashCode();}
    /// <summary>Inscribed capsule hull. Radius/half-segment in local world units;
    /// maximum radial chord error is bounded by error. Not an exact capsule.</summary>
    public static ConvexPolygon RoundedCapsule(double halfSegment,double radius,double error)
    {
        if(!double.IsFinite(halfSegment)||halfSegment<=0||!double.IsFinite(radius)||radius<=0||!double.IsFinite(error)||error<=0||error>=radius)
            throw new ArgumentOutOfRangeException(nameof(error));
        double required=Math.Ceiling(Math.PI/(2*Math.Acos(1-error/radius)));
        if(required>63||required<1||!double.IsFinite(required))throw new ArgumentOutOfRangeException(nameof(error),"Chord error exceeds supported hull budget.");
        int segments=(int)required;
        var points=new List<Vector2D>();
        for(int side=0;side<2;side++)for(int i=0;i<=segments;i++)
        {
            double a=-Math.PI/2+side*Math.PI+i*Math.PI/segments;
            points.Add(new((side==0?halfSegment:-halfSegment)+radius*Math.Cos(a),radius*Math.Sin(a)));
        }
        return new(points);
    }
}
