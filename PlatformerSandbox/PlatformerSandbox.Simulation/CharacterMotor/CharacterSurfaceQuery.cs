using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Simulation.CharacterMotor;

public enum SurfaceProbeStatus { Hit, Miss, Indeterminate, InitialPenetration }
public readonly record struct SurfaceProbeResult(SurfaceProbeStatus Status,double Distance,Vector2D Normal,Vector2D Point,bool Walkable);

/// <summary>First shape-aware motor query contract. Pure, frozen-pose ground
/// probe for an upright character; no mutation, locomotion, adhesion or crush policy.
/// The existing analytical motor is intentionally not switched to this query yet.</summary>
public static class CharacterSurfaceQuery
{
    public static SurfaceProbeResult ProbeGround(Aabb character,RotatedShape surface,double maxDistance,double maxSlopeDegrees=45)
    {
        if(!character.IsValid||!double.IsFinite(maxDistance)||maxDistance<=0||!double.IsFinite(maxSlopeDegrees)||maxSlopeDegrees<0||maxSlopeDegrees>=90)
            throw new ArgumentOutOfRangeException(nameof(maxDistance));
        var shape=RotatedShape.FromAabb(character);var initial=RotatedCollision.Query(shape,surface);
        if(initial.Separation < -RotatedCollision.ContactTolerance)return new(SurfaceProbeStatus.InitialPenetration,0,-initial.Normal,default,false);
        double walkableY=Math.Cos(maxSlopeDegrees*Math.PI/180)-1e-10;
        if(initial.Touching)
            return new(SurfaceProbeStatus.Hit,0,-initial.Normal,initial.First.PointB,-initial.Normal.Y>=walkableY);
        // Exact downward sweep of an upright box onto a stationary circle.
        // Near a vertical tangent conservative advancement can converge very
        // slowly; the highest circle point under the box footprint is analytic.
        if(surface.Kind==RotatedShapeKind.Circle)
        {
            double x=Math.Clamp(surface.Center.X,character.Left,character.Right);
            double dx=x-surface.Center.X,r=surface.Radius;
            if(Math.Abs(dx)>r)return new(SurfaceProbeStatus.Miss,maxDistance,default,default,false);
            double y=Math.Sqrt(Math.Max(0,(r-Math.Abs(dx))*(r+Math.Abs(dx))));
            var point=new Vector2D(x,surface.Center.Y+y);
            double distance=character.Bottom-point.Y;
            // A separated box already below the upper arc cannot hit it by falling.
            if(distance<0||distance>maxDistance)return new(SurfaceProbeStatus.Miss,maxDistance,default,default,false);
            var n=new Vector2D(dx/r,y/r);
            return new(SurfaceProbeStatus.Hit,distance,n,point,n.Y>=walkableY);
        }
        var sweep=RotatedCollision.Sweep(shape,new(0,-1),0,surface,Vector2D.Zero,0,maxDistance);
        if(sweep.Status!=RotatedSweepStatus.Hit)return new(sweep.Status==RotatedSweepStatus.Miss?SurfaceProbeStatus.Miss:SurfaceProbeStatus.Indeterminate,sweep.Time,default,default,false);
        var m=sweep.Manifold;var normal=-m.Normal;
        return new(SurfaceProbeStatus.Hit,sweep.Time,normal,m.First.PointB,normal.Y>=Math.Cos(maxSlopeDegrees*Math.PI/180)-1e-10);
    }
}
