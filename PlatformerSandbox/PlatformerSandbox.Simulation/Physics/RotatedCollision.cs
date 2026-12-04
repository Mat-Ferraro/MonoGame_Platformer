using PlatformerSandbox.Foundation.Geometry;

namespace PlatformerSandbox.Simulation.Physics;

public enum RotatedShapeKind { Box, Circle, Polygon }

/// <summary>Immutable convex query shape, world Y-up. Not a registered PB01 collider.</summary>
public sealed record RotatedShape
{
    private RotatedShape(RotatedShapeKind kind, Vector2D center, Vector2D half, double angle, ConvexPolygon? polygon=null)
    {
        if (half.X <= 0 || half.Y <= 0) throw new ArgumentOutOfRangeException(nameof(half));
        Kind=kind; Center=center; HalfExtents=half; Angle=AngularMotion.Normalize(angle); Hull=polygon;
        // Immutable derived geometry: repeated broad-phase / SAT queries do not
        // need to recompute trigonometry for an unchanged pose.
        double c=Math.Cos(Angle), s=Math.Sin(Angle);
        AxisX=new(c,s);AxisY=new(-s,c);
        Radius=AngularMotion.Finite(polygon?.Radius??(kind==RotatedShapeKind.Circle?half.X:Math.Sqrt(half.X*half.X+half.Y*half.Y)));
        FeatureRadius=polygon?.FeatureRadius??Math.Min(half.X,half.Y);
        if(polygon is not null)
        {
            var v=polygon.Vertices.Select(p=>center+AxisX*p.X+AxisY*p.Y).ToArray();
            _polygonVertices=v;
            _polygonNormals=new Vector2D[v.Length];
            for(int i=0;i<v.Length;i++)
            {
                var d=v[(i+1)%v.Length]-v[i];
                _polygonNormals[i]=new Vector2D(d.Y,-d.X)*(1/Math.Sqrt(d.X*d.X+d.Y*d.Y));
            }
            Bounds=new(new(v.Min(p=>p.X),v.Min(p=>p.Y)),new(v.Max(p=>p.X),v.Max(p=>p.Y)));
            return;
        }
        Bounds=kind==RotatedShapeKind.Circle?Aabb.FromCenterAndHalfExtents(center,half):
            Aabb.FromCenterAndHalfExtents(center,new(Math.Abs(c)*half.X+Math.Abs(s)*half.Y,Math.Abs(s)*half.X+Math.Abs(c)*half.Y));
    }
    private readonly Vector2D[]? _polygonVertices;
    private readonly Vector2D[]? _polygonNormals;
    internal Vector2D EdgeNormal(int index)
    {
        if(_polygonNormals is not null)return _polygonNormals[index];
        var d=Vertex((index+1)%VertexCount)-Vertex(index);
        return new Vector2D(d.Y,-d.X)*(1/Math.Sqrt(d.X*d.X+d.Y*d.Y));
    }
    public ConvexPolygon? Hull { get; }
    public int VertexCount=>Kind==RotatedShapeKind.Circle?0:_polygonVertices?.Length??4;
    public double FeatureRadius { get; }
    public RotatedShapeKind Kind { get; }
    public Vector2D Center { get; }
    public Vector2D HalfExtents { get; }
    public double Angle { get; }
    public static RotatedShape Box(Vector2D center, Vector2D half, double angle=0)=>new(RotatedShapeKind.Box,center,half,angle);
    public static RotatedShape Circle(Vector2D center, double radius)=>new(RotatedShapeKind.Circle,center,new(radius,radius),0);
    public static RotatedShape Polygon(Vector2D center,ConvexPolygon hull,double angle=0)=>new(RotatedShapeKind.Polygon,center,hull.HalfExtents,angle,hull);
    public static RotatedShape FromAabb(Aabb bounds)=>Box(bounds.Center,new(bounds.Width/2,bounds.Height/2));
    public static RotatedShape FromBody(DynamicBodyState body)=>body.Shape;
    public Vector2D AxisX { get; }
    public Vector2D AxisY { get; }
    public double Radius { get; }
    public Aabb Bounds { get; }
    // Value semantics include the immutable local hull rather than cached array identity.
    public bool Equals(RotatedShape? other)=>other is not null&&Kind==other.Kind&&Center==other.Center&&HalfExtents==other.HalfExtents&&Angle==other.Angle&&EqualityComparer<ConvexPolygon?>.Default.Equals(Hull,other.Hull);
    public override int GetHashCode()=>HashCode.Combine(Kind,Center,HalfExtents,Angle,Hull);
    public Vector2D Vertex(int index)
    {
        if(index<0 || index>=VertexCount)throw new ArgumentOutOfRangeException(nameof(index));
        if(_polygonVertices is not null)return _polygonVertices[index];
        return Center+AxisX*(index is 0 or 3?-HalfExtents.X:HalfExtents.X)+AxisY*(index<2?-HalfExtents.Y:HalfExtents.Y);
    }
    public RotatedShape At(Vector2D velocity,double angularVelocity,double time)=>WithPose(Center+velocity*time,Kind==RotatedShapeKind.Circle?0:Angle+angularVelocity*time);
    public RotatedShape WithPose(Vector2D center,double angle)=>center==Center&&(Kind==RotatedShapeKind.Circle||angle==Angle)?this:Kind switch {RotatedShapeKind.Circle=>Circle(center,HalfExtents.X),RotatedShapeKind.Polygon=>Polygon(center,Hull!,angle),_=>Box(center,HalfExtents,angle)};
    /// <summary>Conservative swept envelope for arbitrary rotation at constant translation.</summary>
    public Aabb SweptBounds(Vector2D velocity,double duration)
    {
        if(!double.IsFinite(duration)||duration<0)throw new ArgumentOutOfRangeException(nameof(duration));
        var end=Center+velocity*duration;double r=Radius;
        return new(new(Math.Min(Center.X,end.X)-r,Math.Min(Center.Y,end.Y)-r),new(Math.Max(Center.X,end.X)+r,Math.Max(Center.Y,end.Y)+r));
    }
}

/// <summary>Witnesses on each surface, normal points from A toward B (direction to move B out of A).
/// Separation is positive for a gap, zero for touching, negative for penetration.</summary>
public readonly record struct RotatedContact(Vector2D PointA,Vector2D PointB,double Separation)
{
    public Vector2D Midpoint=>PointA*.5+PointB*.5;
}
public readonly record struct RotatedManifold(Vector2D Normal,double Separation,RotatedContact First,RotatedContact Second,int Count)
{
    public bool Touching=>Count>0;
    public RotatedContact Contact(int index)=>index==0&&Count>0?First:index==1&&Count>1?Second:throw new ArgumentOutOfRangeException(nameof(index));
}
public enum RotatedSweepStatus { Hit, Miss, Indeterminate }
public readonly record struct RotatedSweepResult(RotatedSweepStatus Status,double Time,RotatedManifold Manifold,int Iterations);

/// <summary>Deterministic SAT, clipped box manifolds, exact circle queries and conservative advancement.
/// Query only: no impulses, depenetration, support or mutation of committed body state.</summary>
public static class RotatedCollision
{
    public const double ContactTolerance=1e-8;
    private static double Dot(Vector2D a,Vector2D b)=>a.X*b.X+a.Y*b.Y;
    private static double Length(Vector2D v)=>Math.Sqrt(Dot(v,v));
    private static Vector2D Perp(Vector2D v)=>new(-v.Y,v.X);
    private static double Projection(RotatedShape s,Vector2D n)=>s.HalfExtents.X*Math.Abs(Dot(s.AxisX,n))+s.HalfExtents.Y*Math.Abs(Dot(s.AxisY,n));
    private static Vector2D Support(RotatedShape s,Vector2D n)=>s.Center+s.AxisX*(Dot(n,s.AxisX)>=0?s.HalfExtents.X:-s.HalfExtents.X)+s.AxisY*(Dot(n,s.AxisY)>=0?s.HalfExtents.Y:-s.HalfExtents.Y);
    private static RotatedManifold Single(Vector2D n,double gap,Vector2D a,Vector2D b)=>gap>ContactTolerance?new(n,gap,default,default,0):new(n,gap,new(a,b,Dot(b-a,n)),default,1);
    public static RotatedManifold Query(RotatedShape a,RotatedShape b)
    {
        ArgumentNullException.ThrowIfNull(a);ArgumentNullException.ThrowIfNull(b);
        if(a.Kind==RotatedShapeKind.Circle && b.Kind==RotatedShapeKind.Circle)
        {
            var d=b.Center-a.Center;double length=Length(d);var n=length>0?d*(1/length):new Vector2D(1,0);
            return Single(n,length-a.Radius-b.Radius,a.Center+n*a.Radius,b.Center-n*b.Radius);
        }
        if(a.Kind==RotatedShapeKind.Polygon||b.Kind==RotatedShapeKind.Polygon)return ConvexContact.Query(a,b);
        if(a.Kind==RotatedShapeKind.Circle)return Flip(BoxCircle(b,a));
        if(b.Kind==RotatedShapeKind.Circle)return BoxCircle(a,b);
        return BoxBox(a,b);
    }
    private static RotatedManifold Flip(RotatedManifold m)=>new(-m.Normal,m.Separation,new(m.First.PointB,m.First.PointA,m.First.Separation),new(m.Second.PointB,m.Second.PointA,m.Second.Separation),m.Count);
    private static RotatedManifold BoxCircle(RotatedShape a,RotatedShape b)
    {
        var x=a.AxisX;var y=a.AxisY;var d=b.Center-a.Center;double u=Dot(d,x),v=Dot(d,y),hx=a.HalfExtents.X,hy=a.HalfExtents.Y;
        double cu=Math.Clamp(u,-hx,hx),cv=Math.Clamp(v,-hy,hy);var p=a.Center+x*cu+y*cv;
        // Work in local coordinates so a point on a face does not acquire a false outward normal from transform rounding.
        var local=new Vector2D(u-cu,v-cv);double length=Length(local);Vector2D n;double gap;
        if(length>0){n=x*(local.X/length)+y*(local.Y/length);gap=length-b.Radius;}
        else if(hx-Math.Abs(u)<=hy-Math.Abs(v)){n=x*(u>=0?1:-1);p=a.Center+n*hx+y*v;gap=-(hx-Math.Abs(u))-b.Radius;}
        else{n=y*(v>=0?1:-1);p=a.Center+x*u+n*hy;gap=-(hy-Math.Abs(v))-b.Radius;}
        return Single(n,gap,p,b.Center-n*b.Radius);
    }
    private static RotatedManifold BoxBox(RotatedShape a,RotatedShape b)
    {
        var d=b.Center-a.Center;double gap=double.NegativeInfinity;Vector2D n=default;int best=0;
        // Equal orientations have duplicate separating axes; preserve the first-axis tie order.
        int axes=a.Angle==b.Angle?2:4;
        if(a.Angle==0&&b.Angle==0)
        {
            // Exact axis-aligned SAT in the same shared manifold domain;
            // preserve X-before-Y ties and the common witness clipping below.
            double gx=Math.Abs(d.X)-a.HalfExtents.X-b.HalfExtents.X;
            double gy=Math.Abs(d.Y)-a.HalfExtents.Y-b.HalfExtents.Y;
            if(gy>gx){gap=gy;best=1;n=new(0,d.Y>=0?1:-1);}
            else{gap=gx;n=new(d.X>=0?1:-1,0);}
        }
        else for(int i=0;i<axes;i++)
        {
            var axis=i switch{0=>a.AxisX,1=>a.AxisY,2=>b.AxisX,_=>b.AxisY};double p=Dot(d,axis);
            double g=Math.Abs(p)-Projection(a,axis)-Projection(b,axis);
            if(g>gap){gap=g;best=i;n=p>=0?axis:-axis;}
        }
        if(gap>ContactTolerance)return new(n,gap,default,default,0);
        // Reference face belongs to the shape whose axis produced the least translation.
        bool flip=best>=2;var r=flip?b:a;var s=flip?a:b;var rn=flip?-n:n;var t=Perp(rn);
        double extent=Projection(r,t);var face=r.Center+rn*Projection(r,rn);
        var sx=s.AxisX;var sy=s.AxisY;bool useX=Math.Abs(Dot(sx,rn))>=Math.Abs(Dot(sy,rn));
        var sn=useX?sx:sy;if(Dot(sn,rn)>0)sn=-sn;
        var st=useX?sy:sx;double h=useX?s.HalfExtents.Y:s.HalfExtents.X;
        var mid=s.Center+sn*(useX?s.HalfExtents.X:s.HalfExtents.Y);var p0=mid-st*h;var p1=mid+st*h;
        double u0=Dot(p0-face,t),u1=Dot(p1-face,t);
        if(u0>u1){(u0,u1)=(u1,u0);(p0,p1)=(p1,p0);}
        RotatedContact first=default,second=default;int count=0;
        void Add(Vector2D p)
        {
            double sep=Dot(p-face,rn);if(sep>ContactTolerance)return;
            var q=p-rn*sep;var c=flip?new RotatedContact(p,q,sep):new RotatedContact(q,p,sep);
            if(count==0){first=c;count=1;}else if(Length(c.Midpoint-first.Midpoint)>ContactTolerance){second=c;count=2;}
        }
        double lo=Math.Max(u0,-extent),hi=Math.Min(u1,extent);
        if(lo<=hi)
        {
            if(u1>u0){Add(p0+(p1-p0)*((lo-u0)/(u1-u0)));Add(p0+(p1-p0)*((hi-u0)/(u1-u0)));}
            else{Add(p0);Add(p1);}
        }
        // A tolerance-only corner contact can have an empty clipped interval. Keep surface witnesses, not a fabricated face.
        if(count==0){first=new(Support(a,n),Support(b,-n),gap);count=1;}
        return new(n,gap,first,second,count);
    }
    private static bool Disjoint(Aabb a,Aabb b)=>a.Right<b.Left-ContactTolerance||b.Right<a.Left-ContactTolerance||a.Top<b.Bottom-ContactTolerance||b.Top<a.Bottom-ContactTolerance;
    /// <summary>Constant linear/angular velocities. Hit is within ContactTolerance of contact;
    /// Miss is certified by a separating gap/speed bound. Never promote budget exhaustion to Miss.</summary>
    public static RotatedSweepResult Sweep(RotatedShape a,Vector2D va,double wa,RotatedShape b,Vector2D vb,double wb,double duration,int maxIterations=128)
    {
        ArgumentNullException.ThrowIfNull(a);ArgumentNullException.ThrowIfNull(b);
        if(!double.IsFinite(duration)||duration<0||!double.IsFinite(wa)||!double.IsFinite(wb)||maxIterations<1)throw new ArgumentOutOfRangeException(nameof(duration));
        if(Disjoint(a.SweptBounds(va,duration),b.SweptBounds(vb,duration)))return new(RotatedSweepStatus.Miss,duration,default,0);
        double speed=AngularMotion.Finite(Length(vb-va)+(a.Kind!=RotatedShapeKind.Circle?Math.Abs(wa)*a.Radius:0)+(b.Kind!=RotatedShapeKind.Circle?Math.Abs(wb)*b.Radius:0));
        double time=0;RotatedManifold m=default;
        for(int i=1;i<=maxIterations;i++)
        {
            m=Query(a.At(va,wa,time),b.At(vb,wb,time));
            if(m.Touching)return new(RotatedSweepStatus.Hit,time,m,i);
            double remaining=duration-time;
            if(remaining<=0||speed==0||m.Separation>speed*remaining+ContactTolerance)return new(RotatedSweepStatus.Miss,duration,m,i);
            // A current separating axis cannot close faster than this global point-speed bound.
            double next=Math.Min(duration,time+m.Separation/speed);
            if(next<=time)return new(RotatedSweepStatus.Indeterminate,time,m,i);
            if(i==maxIterations)return new(RotatedSweepStatus.Indeterminate,time,m,i);
            time=next;
        }
        throw new InvalidOperationException("Unreachable sweep state.");
    }
}
