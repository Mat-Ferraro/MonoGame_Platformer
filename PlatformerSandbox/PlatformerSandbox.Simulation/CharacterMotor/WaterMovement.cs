using PlatformerSandbox.Foundation.Geometry;

namespace PlatformerSandbox.Simulation.CharacterMotor;

/// <summary>Authored water movement, in world units and seconds. Buoyancy is net upward acceleration.</summary>
public sealed record WaterMovementProfile
{
    public double Buoyancy { get; init; } = 5;
    public double LinearDrag { get; init; } = 3;
    public double SwimMaxSpeed { get; init; } = 5;
    public double SwimAcceleration { get; init; } = 24;
    public bool SurfaceJumpEnabled { get; init; } = true;
    public double SurfaceJumpSpeed { get; init; } = 11;
    public bool IsValid => double.IsFinite(Buoyancy)&&Buoyancy>=-10&&Buoyancy<=10&&
        double.IsFinite(LinearDrag)&&LinearDrag>=0&&LinearDrag<=30&&
        double.IsFinite(SwimMaxSpeed)&&SwimMaxSpeed>0&&SwimMaxSpeed<=30&&
        double.IsFinite(SwimAcceleration)&&SwimAcceleration>0&&SwimAcceleration<=100&&
        double.IsFinite(SurfaceJumpSpeed)&&SurfaceJumpSpeed>0&&SurfaceJumpSpeed<=30;
}

public static class WaterMovement
{
    public static double Submersion(Aabb body,Aabb water)
    {
        double w=Math.Max(0,Math.Min(body.Right,water.Right)-Math.Max(body.Left,water.Left));
        double h=Math.Max(0,Math.Min(body.Top,water.Top)-Math.Max(body.Bottom,water.Bottom));
        return Math.Clamp(w/body.Width*h/body.Height,0,1);
    }
    // Stable overlap selection: greatest body overlap, then lowest authored ID.
    public static MovementLaunchZone? Select(Aabb body,IEnumerable<MovementLaunchZone> zones,int previousId=0)
    {
        MovementLaunchZone? best=null;double overlap=0;
        foreach(var zone in zones)
        {
            if(zone.Kind!=MovementLaunchKind.Water)continue;
            double f=Submersion(body,zone.Bounds);
            if(f<(zone.Id==previousId ? .08 : .18))continue;
            if(best is null||f>overlap||f==overlap&&zone.Id<best.Id){best=zone;overlap=f;}
        }
        return best;
    }

    public static Vector2D PlanVelocity(Aabb body,Vector2D velocity,MovementLaunchZone zone,
        double x,double y,double dt,double speedMultiplier=1)
    {
        var p=zone.Water;double max=p.SwimMaxSpeed*speedMultiplier;
        var aim=TraversalGeometry.Limited(new Vector2D(x,y),1);
        var relative=velocity-zone.Velocity;
        // Bounded entry velocity and stable exponential drag relative to the current.
        relative=TraversalGeometry.Limited(relative,max);
        var target=new Vector2D(Math.Abs(x)<.01?relative.X:aim.X*max,Math.Abs(y)<.01?relative.Y:aim.Y*max);
        relative+=TraversalGeometry.Limited(target-relative,p.SwimAcceleration*dt);
        double decay=Math.Exp(-p.LinearDrag*dt);
        if(Math.Abs(x)<.01)relative=new(relative.X*decay,relative.Y);
        if(Math.Abs(y)<.01)
        {
            double buoyancyStep=p.LinearDrag>1e-8?p.Buoyancy*(1-decay)/p.LinearDrag:p.Buoyancy*dt;
            relative=new(relative.X,relative.Y*decay+buoyancyStep);
        }
        relative=TraversalGeometry.Limited(relative,max);
        var v=relative+zone.Velocity;
        // The natural floating line is at body centre. Only a deliberate jump exits upward.
        if(v.Y>0&&body.Center.Y+v.Y*dt>zone.Bounds.Top)
            v=new(v.X,Math.Max(0,(zone.Bounds.Top-body.Center.Y)/dt));
        return v;
    }
}
