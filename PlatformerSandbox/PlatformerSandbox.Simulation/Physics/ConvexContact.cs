using PlatformerSandbox.Foundation.Geometry;

namespace PlatformerSandbox.Simulation.Physics;

/// <summary>General convex polygon contacts. Box/box and box/circle keep their
/// existing fast paths in RotatedCollision. No AABB substitutes for a hull.</summary>
internal static class ConvexContact
{
    private const double T=RotatedCollision.ContactTolerance;
    private static double Dot(Vector2D a,Vector2D b)=>a.X*b.X+a.Y*b.Y;
    private static double Length(Vector2D v)=>Math.Sqrt(Dot(v,v));
    private static Vector2D Normal(RotatedShape p,int i)=>p.EdgeNormal(i);
    private static RotatedManifold Flip(RotatedManifold m)=>new(-m.Normal,m.Separation,new(m.First.PointB,m.First.PointA,m.First.Separation),new(m.Second.PointB,m.Second.PointA,m.Second.Separation),m.Count);
    private static RotatedManifold One(Vector2D n,double g,Vector2D a,Vector2D b)=>g>T?new(n,g,default,default,0):new(n,g,new(a,b,Dot(b-a,n)),default,1);
    public static RotatedManifold Query(RotatedShape a,RotatedShape b)
    {
        if(a.Kind==RotatedShapeKind.Circle)return Flip(PolygonCircle(b,a));
        if(b.Kind==RotatedShapeKind.Circle)return PolygonCircle(a,b);
        double gap=double.NegativeInfinity;int face=0;bool flip=false;Vector2D normal=default;
        void Test(RotatedShape r,RotatedShape s,bool reverse)
        {
            for(int i=0;i<r.VertexCount;i++)
            {
                var n=Normal(r,i);double plane=Dot(r.Vertex(i),n),min=double.PositiveInfinity;
                for(int j=0;j<s.VertexCount;j++)min=Math.Min(min,Dot(s.Vertex(j),n));
                double g=min-plane;
                if(g>gap){gap=g;face=i;flip=reverse;normal=n;}
            }
        }
        Test(a,b,false);Test(b,a,true);
        var resultNormal=flip?-normal:normal;
        if(gap>T)return new(resultNormal,gap,default,default,0);
        var reference=flip?b:a;var incident=flip?a:b;
        var v0=reference.Vertex(face);var v1=reference.Vertex((face+1)%reference.VertexCount);
        var tangent=(v1-v0)*(1/Length(v1-v0));double width=Length(v1-v0);
        int edge=0;double anti=double.PositiveInfinity;
        for(int j=0;j<incident.VertexCount;j++) {double d=Dot(Normal(incident,j),normal);if(d<anti){anti=d;edge=j;}}
        var p0=incident.Vertex(edge);var p1=incident.Vertex((edge+1)%incident.VertexCount);
        double u0=Dot(p0-v0,tangent),u1=Dot(p1-v0,tangent);
        if(u0>u1){(p0,p1)=(p1,p0);(u0,u1)=(u1,u0);}
        RotatedContact first=default,second=default;int count=0;
        void Add(Vector2D p)
        {
            double sep=Dot(p-v0,normal);if(sep>T)return;
            var q=p-normal*sep;var c=flip?new RotatedContact(p,q,sep):new RotatedContact(q,p,sep);
            if(count==0){first=c;count=1;}else if(Length(c.Midpoint-first.Midpoint)>T){second=c;count=2;}
        }
        double lo=Math.Max(0,u0),hi=Math.Min(width,u1);
        if(lo<=hi)
        {
            if(u1>u0){Add(p0+(p1-p0)*((lo-u0)/(u1-u0)));Add(p0+(p1-p0)*((hi-u0)/(u1-u0)));}
            else {Add(p0);Add(p1);}
        }
        if(count==0)
        {
            // Degenerate corner: closest incident vertex to the reference plane,
            // clamped to the actual finite face (never an infinite fake surface).
            var p=incident.Vertex(0);double min=Dot(p-v0,normal);
            for(int i=1;i<incident.VertexCount;i++){var q=incident.Vertex(i);double d=Dot(q-v0,normal);if(d<min){p=q;min=d;}}
            var q0=v0+tangent*Math.Clamp(Dot(p-v0,tangent),0,width);
            first=flip?new(p,q0,gap):new(q0,p,gap);count=1;
        }
        return new(resultNormal,gap,first,second,count);
    }
    private static RotatedManifold PolygonCircle(RotatedShape a,RotatedShape b)
    {
        double maxPlane=double.NegativeInfinity,bestDistance=double.PositiveInfinity;
        Vector2D planeNormal=default,closest=default;
        for(int i=0;i<a.VertexCount;i++)
        {
            var v=a.Vertex(i);var d=a.Vertex((i+1)%a.VertexCount)-v;var n=Normal(a,i);
            double plane=Dot(b.Center-v,n);
            if(plane>maxPlane){maxPlane=plane;planeNormal=n;}
            var p=v+d*Math.Clamp(Dot(b.Center-v,d)/Dot(d,d),0,1);
            double distance=Dot(b.Center-p,b.Center-p);
            if(distance<bestDistance){bestDistance=distance;closest=p;}
        }
        if(maxPlane<=0)return One(planeNormal,maxPlane-b.Radius,b.Center-planeNormal*maxPlane,b.Center-planeNormal*b.Radius);
        double len=Math.Sqrt(bestDistance);var normal=len>0?(b.Center-closest)*(1/len):planeNormal;
        return One(normal,len-b.Radius,closest,b.Center-normal*b.Radius);
    }
}
