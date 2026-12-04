using PlatformerSandbox.Foundation.Geometry;

namespace PlatformerSandbox.Simulation.CharacterMotor;

/// <summary>Authored stationary traversal targets. Bounds describe the path or anchor marker;
/// LaunchX is fixed radius for a swing/pole, maximum range for a grapple. No collision solids
/// are created by these targets. Motor displacement remains collision checked.</summary>
public static class TraversalGeometry
{
    public static bool IsTarget(MovementLaunchKind kind)=>kind is MovementLaunchKind.Ladder or MovementLaunchKind.ClimbRope or MovementLaunchKind.SwingRope or MovementLaunchKind.SwingPole or MovementLaunchKind.PoleVault or MovementLaunchKind.GrapplePull or MovementLaunchKind.GrappleSwing or MovementLaunchKind.ZipLine;
    public static bool IsClimb(MovementLaunchKind kind)=>kind is MovementLaunchKind.Ladder or MovementLaunchKind.ClimbRope;
    public static bool IsSwing(MovementLaunchKind kind)=>kind is MovementLaunchKind.SwingRope or MovementLaunchKind.SwingPole or MovementLaunchKind.GrappleSwing;
    public static bool IsPersistentSwing(MovementLaunchKind kind)=>IsSwing(kind)&&kind!=MovementLaunchKind.GrappleSwing;
    public static bool IsGrapple(MovementLaunchKind kind)=>kind is MovementLaunchKind.GrapplePull or MovementLaunchKind.GrappleSwing;
    public static bool Valid(MovementLaunchZone z)=>z.Kind==MovementLaunchKind.Water ? z.Water is not null&&z.Water.IsValid&&Math.Abs(z.Velocity.X)<=20&&Math.Abs(z.Velocity.Y)<=20 : !IsTarget(z.Kind)|| (z.Kind switch
    {
        MovementLaunchKind.PoleVault=>z.Bounds.Width>=1&&z.Bounds.Width<=30&&z.Bounds.Height>=.25&&z.Bounds.Height<=20&&z.Velocity.X>=.5&&z.Velocity.X<=5&&z.Velocity.Y>=.05&&z.Velocity.Y<=1,
        MovementLaunchKind.SwingRope or MovementLaunchKind.SwingPole or MovementLaunchKind.GrapplePull or MovementLaunchKind.GrappleSwing=>z.Velocity.X>=1&&z.Velocity.X<=30&&
            (!IsSwing(z.Kind)||(z.SwingSegments>=0&&z.SwingSegments<=100&&
              (z.Kind!=MovementLaunchKind.SwingPole||z.SwingSegments<=1)&&
              double.IsFinite(z.SwingRestAngle)&&Math.Abs(z.SwingRestAngle)<=2*Math.PI&&
              double.IsFinite(z.SwingHalfArc)&&z.SwingHalfArc>0&&z.SwingHalfArc<=Math.PI&&
              double.IsFinite(z.SwingSpring)&&z.SwingSpring>=0&&z.SwingSpring<=100)),
        _=>z.Bounds.Height>=.25
    });
    // Vault bounds define the two same-height approach/landing points and the lower pivot.
    // LaunchX is the scripted duration (seconds); LaunchY is the release clearance above the deck.
    public static Vector2D VaultPivot(MovementLaunchZone z)=>new(z.Bounds.Center.X,z.Bounds.Bottom);
    public static Vector2D VaultEndpoint(MovementLaunchZone z,bool left,double height)=>
        new(left?z.Bounds.Left:z.Bounds.Right,z.Bounds.Top+height*.5+z.Velocity.Y);
    public static Vector2D VaultArc(MovementLaunchZone z,bool fromLeft,double height,double progress)
    {
        var pivot=VaultPivot(z);var end=VaultEndpoint(z,false,height)-pivot;
        double angle=Math.Atan2(end.X,end.Y),radius=Length(end);
        double a=(fromLeft?-1:1)*angle*(1-2*Math.Clamp(progress,0,1));
        return pivot+new Vector2D(Math.Sin(a),Math.Cos(a))*radius;
    }
    // Brief approach alignment, then a circular arc with eased ends. No swing simulation.
    internal static Vector2D VaultPosition(MovementLaunchZone z,Vector2D origin,bool fromLeft,double height,double progress)
    {
        const double align=.15;
        static double Ease(double t)=>t*t*(3-2*t);
        if(progress<=align)return origin+(VaultEndpoint(z,fromLeft,height)-origin)*Ease(Math.Clamp(progress/align,0,1));
        return VaultArc(z,fromLeft,height,Ease(Math.Clamp((progress-align)/(1-align),0,1)));
    }
    public static Vector2D Anchor(MovementLaunchZone z)=>z.Bounds.Center;
    public static (Vector2D Start,Vector2D End) Path(MovementLaunchZone z)=>z.Kind==MovementLaunchKind.ZipLine?
        (new(z.Bounds.Left,z.Bounds.Top),new(z.Bounds.Right,z.Bounds.Bottom)):
        (new(z.Bounds.Center.X,z.Bounds.Bottom),new(z.Bounds.Center.X,z.Bounds.Top));
    public static Vector2D Closest(Vector2D p,Vector2D a,Vector2D b)
    {var d=b-a;return a+d*Math.Clamp(Dot(p-a,d)/Dot(d,d),0,1);}
    internal static double Dot(Vector2D a,Vector2D b)=>a.X*b.X+a.Y*b.Y;
    public static double Length(Vector2D v)=>Math.Sqrt(Dot(v,v));
    internal static Vector2D Unit(Vector2D v)=>Length(v)>1e-10?v*(1/Length(v)):new(0,-1);
    internal static Vector2D Limited(Vector2D v,double maximum)=>Length(v)>maximum?Unit(v)*maximum:v;
    public static bool Enabled(MovementLaunchKind k,AdvancedMovementSettings s)=>k switch
    {
        MovementLaunchKind.Ladder or MovementLaunchKind.ClimbRope=>s.LadderEnabled,
        MovementLaunchKind.SwingRope=>s.RopeSwingEnabled,MovementLaunchKind.SwingPole=>s.PoleSwingEnabled,
        MovementLaunchKind.PoleVault=>s.PoleVaultEnabled,
        MovementLaunchKind.GrapplePull=>s.GrappleEnabled&&s.GrapplePullEnabled,MovementLaunchKind.GrappleSwing=>s.GrappleEnabled&&s.GrappleSwingEnabled,MovementLaunchKind.ZipLine=>s.ZipLineEnabled,_=>false
    };
    internal static AdvancedMovementMode Mode(MovementLaunchKind k)=>k switch
    {
        MovementLaunchKind.Ladder or MovementLaunchKind.ClimbRope=>AdvancedMovementMode.LadderClimb,
        MovementLaunchKind.SwingRope=>AdvancedMovementMode.RopeSwing,MovementLaunchKind.SwingPole=>AdvancedMovementMode.PoleSwing,
        MovementLaunchKind.PoleVault=>AdvancedMovementMode.PoleVault,
        MovementLaunchKind.GrapplePull=>AdvancedMovementMode.GrapplePull,MovementLaunchKind.GrappleSwing=>AdvancedMovementMode.GrappleSwing,
        MovementLaunchKind.ZipLine=>AdvancedMovementMode.ZipLine,_=>AdvancedMovementMode.Ordinary
    };
}

// Value state is forked by the staged character motor. No shared mutable attachment state.
internal readonly record struct TraversalAttachment(int Id,double Speed,bool Finished=false,double Grip=-1)
{
    internal Vector2D VaultOrigin { get; init; }
    internal bool VaultFromLeft { get; init; }
    internal double VaultElapsed { get; init; }
    // Automatic ladder acquisition is contact based, not the wider grab radius.
    // Include touching boundaries and the existing motor skin, but never pull
    // an approaching player from across a gap.
    internal static bool TouchesClimbPath(MovementLaunchZone z,Aabb body)=>
        TraversalGeometry.IsClimb(z.Kind)&&body.Right+SurfaceLocomotion.Skin>=z.Bounds.Left&&
        body.Left-SurfaceLocomotion.Skin<=z.Bounds.Right&&body.Top+SurfaceLocomotion.Skin>=z.Bounds.Bottom&&
        body.Bottom-SurfaceLocomotion.Skin<=z.Bounds.Top;
    internal static double AcquireDistance(MovementLaunchZone z,Vector2D p)
    {
        var a=TraversalGeometry.Anchor(z);
        if(TraversalGeometry.IsGrapple(z.Kind))
        {double r=TraversalGeometry.Length(p-a);return r>=.8&&r<=z.Velocity.X?r:double.PositiveInfinity;}
        if(TraversalGeometry.IsSwing(z.Kind))return double.PositiveInfinity; // Live world chain required.
        var path=TraversalGeometry.Path(z);return TraversalGeometry.Length(p-TraversalGeometry.Closest(p,path.Start,path.End));
    }
    internal static TraversalAttachment Begin(MovementLaunchZone z,Vector2D velocity,AdvancedMovementSettings s)
    {
        double speed=0;
        if(z.Kind==MovementLaunchKind.ZipLine){var path=TraversalGeometry.Path(z);speed=Math.Clamp(TraversalGeometry.Dot(velocity,TraversalGeometry.Unit(path.End-path.Start)),0,s.ZipMaxSpeed);}
        return new(z.Id,speed);
    }
    internal (TraversalAttachment State,Vector2D Velocity) Plan(MovementLaunchZone z,Vector2D p,AdvancedMovementInput input,AdvancedMovementSettings s,double dt)
    {
        var a=TraversalGeometry.Anchor(z);
        if(z.Kind==MovementLaunchKind.GrapplePull)
        {
            var offset=a-p;double distance=TraversalGeometry.Length(offset),travel=Math.Max(0,distance-.75);
            var v=TraversalGeometry.Unit(offset)*Math.Min(s.GrapplePullSpeed,travel/dt);
            return (this with {Speed=TraversalGeometry.Length(v),Finished=travel<=s.GrapplePullSpeed*dt},v);
        }
        if(TraversalGeometry.IsSwing(z.Kind))throw new InvalidOperationException("Swing requires a staged chain.");
        var path=TraversalGeometry.Path(z);var closest=TraversalGeometry.Closest(p,path.Start,path.End);
        if(TraversalGeometry.Length(closest-p)>.005)return (this,TraversalGeometry.Limited((closest-p)*(1/dt),s.TraversalAlignSpeed));
        if(TraversalGeometry.IsClimb(z.Kind))
        {
            double speed=input.AimY*s.LadderSpeed;
            double y=Math.Clamp(p.Y+speed*dt,path.Start.Y,path.End.Y);
            var v=(new Vector2D(path.Start.X,y)-p)*(1/dt);
            return (this with {Speed=v.Y},v);
        }
        // Zip lines run from the authored upper-left point to lower-right. Opposing
        // horizontal input brakes; dismount on arrival with the last realized velocity.
        var dir=TraversalGeometry.Unit(path.End-path.Start);
        double zipSpeed=Math.Clamp(Speed+s.ZipAcceleration*dt*(input.AimX<-.2?-2:1),0,s.ZipMaxSpeed);
        double remaining=TraversalGeometry.Length(path.End-closest),travelZip=Math.Min(remaining,zipSpeed*dt);
        return (this with {Speed=zipSpeed,Finished=remaining<=zipSpeed*dt+1e-8},(closest+dir*travelZip-p)*(1/dt));
    }
}
