using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Simulation.CharacterMotor;

/// <summary>One player's contact/drive input for a staged rope tick. Grip is a material
/// coordinate from the anchor (0) to the free end (1), or -1 when not attached.</summary>
public readonly record struct RopeActor(Aabb Bounds, Vector2D Velocity, double Grip, double AimX, bool Acquiring=false);

/// <summary>Immutable, world-owned position-based chain of equal-length links. Only the
/// anchor is fixed; both sides of a grip remain part of the same flexible chain.
/// Contacts displace rope nodes, never the kinematic character. Advance produces a new
/// value so rejected world attempts cannot mutate a committed rope.</summary>
public sealed class SegmentedRope
{
    private readonly Vector2D[] _points, _velocity;
    private const double NodeRadius = .075;
    private const int Passes = 24;
    public MovementLaunchZone Definition { get; }
    public IReadOnlyList<Vector2D> Points { get; }
    public double LinkLength { get; }
    public int LinkCount => _points.Length - 1;
    public double TotalLength => LinkLength*LinkCount;
    public double MinimumGrip => Math.Min(.15,.15/TotalLength);
    public bool GrabAnywhere => Definition.Kind!=MovementLaunchKind.GrappleSwing&&Definition.SwingGrabAnywhere;
    /// <summary>Move in authored arc-length coordinates, not world-space Y.
    /// Positive vertical input climbs toward the anchor.</summary>
    public double ClimbGrip(double grip,double aimY,double speed,double dt)=>
        Math.Clamp(grip-Math.Clamp(aimY,-1,1)*speed*dt/TotalLength,MinimumGrip,1);
    public SegmentedRope(MovementLaunchZone zone,Vector2D? grappleEnd=null)
    {
        if(!TraversalGeometry.IsSwing(zone.Kind)||!TraversalGeometry.Valid(zone)||
            (zone.Kind==MovementLaunchKind.GrappleSwing)!=grappleEnd.HasValue)
            throw new ArgumentException("Invalid swing chain definition.",nameof(zone));
        Definition=zone;
        var anchor=TraversalGeometry.Anchor(zone);
        double length=grappleEnd is { } end?TraversalGeometry.Length(end-anchor):zone.Velocity.X;
        if(length<.8||length>zone.Velocity.X+1e-8)throw new ArgumentException("Invalid swing length.");
        int count=zone.SwingSegments>0?zone.SwingSegments:zone.Kind==MovementLaunchKind.SwingRope?Math.Clamp((int)Math.Ceiling(length/.3),4,100):1;
        LinkLength=length/count;
        _points=new Vector2D[count+1];_velocity=new Vector2D[count+1];
        var direction=grappleEnd is { } tip?TraversalGeometry.Unit(tip-anchor):new Vector2D(Math.Sin(zone.SwingRestAngle),-Math.Cos(zone.SwingRestAngle));
        for(int i=0;i<=count;i++)_points[i]=anchor+direction*(i*LinkLength);
        Points=Array.AsReadOnly(_points);
    }
    private SegmentedRope(SegmentedRope old,Vector2D[] points,Vector2D[] velocity)
    {Definition=old.Definition;LinkLength=old.LinkLength;_points=points;_velocity=velocity;Points=Array.AsReadOnly(points);}
    private (int Index,double T) Sample(double grip)
    {double f=Math.Clamp(grip,0,1)*LinkCount;int i=Math.Min(LinkCount-1,(int)f);return(i,f-i);}
    public Vector2D Position(double grip){var(i,t)=Sample(grip);return _points[i]+(_points[i+1]-_points[i])*t;}
    public Vector2D Velocity(double grip){var(i,t)=Sample(grip);return _velocity[i]+(_velocity[i+1]-_velocity[i])*t;}
    public (double Grip,double Distance) ClosestGrip(Vector2D p)
    {
        if(!GrabAnywhere)return(1,TraversalGeometry.Length(p-_points[^1]));
        double best=double.PositiveInfinity,grip=1;
        // Exclude the immovable anchor itself, but allow the first link to be held.
        double minimum=MinimumGrip;
        for(int i=0;i<LinkCount;i++)
        {
            var a=_points[i];var d=_points[i+1]-a;double length2=TraversalGeometry.Dot(d,d);
            double t=length2>1e-12?Math.Clamp(TraversalGeometry.Dot(p-a,d)/length2,0,1):0;
            double g=Math.Max(minimum,(i+t)/LinkCount);
            double distance=TraversalGeometry.Length(p-Position(g));
            if(distance<best){best=distance;grip=g;}
        }
        return(grip,best);
    }
    public SegmentedRope Advance(double dt,double gravity,AdvancedMovementSettings settings,
        IReadOnlyList<RotatedShape> solids,IReadOnlyList<RopeActor> actors)
    {
        if(!double.IsFinite(dt)||dt<=0||dt>.05)throw new ArgumentOutOfRangeException(nameof(dt));
        var points=(Vector2D[])_points.Clone();var velocity=(Vector2D[])_velocity.Clone();
        var previous=new Vector2D[points.Length];var weights=new double[points.Length];var drive=new Vector2D[points.Length];
        Array.Fill(weights,1d);weights[0]=0;
        foreach(var actor in actors)
        {
            if(actor.Grip<0)continue;
            var(i,t)=Sample(actor.Grip);
            // Rider load reduces inverse mass locally. Drive is applied coherently
            // along the supporting span below, rather than just at one loaded node.
            if(i>0)weights[i]/=1+4*(1-t);
            weights[i+1]/=1+4*t;
            if(actor.Acquiring)
            {
                // A bounded initial momentum exchange; do not inject a player's full
                // velocity into every segment or reapply this on every held tick.
                if(LinkCount==1)
                {
                    var radial=TraversalGeometry.Unit(points[1]-points[0]);
                    var tangent=new Vector2D(-radial.Y,radial.X);
                    double speed=TraversalGeometry.Dot(actor.Velocity,tangent)/Math.Max(t,MinimumGrip);
                    velocity[1]=TraversalGeometry.Limited(velocity[1]*.4+tangent*(speed*.6),settings.SwingMaxSpeed);
                    continue;
                }
                if(i>0)velocity[i]=TraversalGeometry.Limited(velocity[i]+(actor.Velocity-velocity[i])*(.6*(1-t)),settings.SwingMaxSpeed);
                velocity[i+1]=TraversalGeometry.Limited(velocity[i+1]+(actor.Velocity-velocity[i+1])*(.6*t),settings.SwingMaxSpeed);
            }
        }
        const int substeps=2;double h=dt/substeps;
        var heldActors=actors.Where(a=>a.Grip>=0&&!a.Acquiring).ToArray();
        var actorShapes=actors.Where(a=>a.Grip<0).Select(a=>(Actor:a,Shape:RotatedShape.FromAabb(a.Bounds))).ToArray();
        // Include nearby geometry only. A chain cannot travel further than its total length
        // from its anchor except for bounded solver residuals.
        var anchor=points[0];double reach=TotalLength+1;
        var obstacles=solids.Where(s=>s.Bounds.Right>=anchor.X-reach&&s.Bounds.Left<=anchor.X+reach&&s.Bounds.Top>=anchor.Y-reach&&s.Bounds.Bottom<=anchor.Y+reach).ToArray();
        for(int sub=0;sub<substeps;sub++)
        {
            Array.Copy(points,previous,points.Length);
            Array.Clear(drive,0,drive.Length);
            foreach(var actor in actors)
            {
                if(actor.Grip<0||Math.Abs(actor.AimX)<1e-8)continue;
                var (index,t)=Sample(actor.Grip);
                var radial=points[index]+(points[index+1]-points[index])*t-anchor;
                double radius=Math.Max(.15,TraversalGeometry.Length(radial));
                // A horizontal input projects onto the grip tangent. Applying
                // the resulting angular acceleration to the supporting span
                // avoids dilution by the entire chain's constraint solve.
                // The fractional grip link is weighted continuously; the free
                // tail receives no direct input and follows via constraints.
                double angularAcceleration=settings.SwingPumpAcceleration*Math.Clamp(actor.AimX,-1,1)*(-radial.Y/radius)/radius;
                for(int i=1;i<=index+1;i++)
                {
                    double fraction=LinkCount==1||i<=index?1:t;
                    var offset=points[i]-anchor;
                    drive[i]+=new Vector2D(-offset.Y,offset.X)*(angularAcceleration*fraction);
                }
            }
            // The optional return spring acts only when unoccupied. A vault can
            // then be used in either direction without fighting a centering motor.
            bool returning=actors.All(a=>a.Grip<0)&&Definition.SwingSpring>0;
            if(returning)
            {
                var first=points[1]-anchor;
                double angle=Math.Atan2(first.X,-first.Y);
                double error=WrapAngle(Definition.SwingRestAngle-angle);
                for(int i=1;i<points.Length;i++)
                {
                    var offset=points[i]-anchor;var tangent=TraversalGeometry.Unit(new Vector2D(-offset.Y,offset.X));
                    // Compensate tangential gravity so the authored rest angle is
                    // the equilibrium, even when the pivot is inverted.
                    drive[i]+=new Vector2D(-offset.Y,offset.X)*(Definition.SwingSpring*error)-tangent*(gravity*tangent.Y);
                }
            }
            double damping=Math.Exp(-(settings.SwingDamping+(returning?5:0))*h);
            for(int i=1;i<points.Length;i++)
            {
                var v=velocity[i]*damping+(drive[i]+new Vector2D(0,gravity))*h;
                points[i]+=TraversalGeometry.Limited(v,settings.SwingMaxSpeed)*h;
            }
            for(int pass=0;pass<Passes;pass++)
            {
                // Alternate the direction to propagate corrections into both the hanging
                // tail and the upper span, rather than imposing a straight rod.
                for(int j=0;j<LinkCount;j++)
                {
                    int i=pass%2==0?j:LinkCount-1-j;
                    var d=points[i+1]-points[i];double length=TraversalGeometry.Length(d),sum=weights[i]+weights[i+1];
                    var correction=(length>1e-10?d*(1/length):new Vector2D(0,-1))*(length-LinkLength);
                    points[i]+=correction*(weights[i]/sum);points[i+1]-=correction*(weights[i+1]/sum);
                }
                LimitFirstLink(points,anchor);
                // Long links are queried as continuous oriented boxes, not merely
                // as their endpoints. Short rope links retain the original node path.
                if(LinkLength>.4)
                for(int i=0;i<LinkCount;i++)
                {
                    foreach(var shape in obstacles)PushLink(points,weights,i,shape);
                    foreach(var entry in actorShapes)PushLink(points,weights,i,entry.Shape);
                }
                // The held grip carries a character-sized contact proxy. Without
                // this, a thin rope can swing much closer to a wall than its rider,
                // leaving the motor chasing an unreachable target. Distribute the
                // correction to the sampled link using the same inverse masses.
                foreach(var actor in heldActors)
                {
                    var(i,t)=Sample(actor.Grip);
                    double a=1-t,b=t,denom=weights[i]*a*a+weights[i+1]*b*b;
                    if(denom<1e-10)continue;
                    foreach(var shape in obstacles)
                    {
                        var grip=points[i]*a+points[i+1]*b;
                        var box=actor.Bounds.Translated(grip-actor.Bounds.Center);
                        var other=shape.Bounds;
                        if(box.Right<=other.Left||box.Left>=other.Right||box.Top<=other.Bottom||box.Bottom>=other.Top)continue;
                        var contact=RotatedCollision.Query(shape,RotatedShape.FromAabb(box));
                        if(contact.Separation>=0)continue;
                        var correction=contact.Normal*(-contact.Separation);
                        points[i]+=correction*(weights[i]*a/denom);
                        points[i+1]+=correction*(weights[i+1]*b/denom);
                    }
                }
                for(int i=1;i<points.Length;i++)
                {
                    // One-sided coupling: the rope yields to characters and solids.
                    // Using the actual collision shapes retains curved/angled boundaries.
                    foreach(var shape in obstacles)PushNode(ref points[i],shape);
                    foreach(var entry in actorShapes)
                    {
                        var a=entry.Actor;
                        // Use an actual overlap with a small predicted swept interval so a
                        // walking/dashing player carries a node to the leading face.
                        var predicted=a.Bounds.Translated(a.Velocity*(h*(sub+1)));
                        double left=Math.Min(a.Bounds.Left,predicted.Left),right=Math.Max(a.Bounds.Right,predicted.Right);
                        double bottom=Math.Min(a.Bounds.Bottom,predicted.Bottom),top=Math.Max(a.Bounds.Top,predicted.Top);
                        var p=points[i];
                        if(p.X<left-NodeRadius||p.X>right+NodeRadius||p.Y<bottom-NodeRadius||p.Y>top+NodeRadius)continue;
                        if(Math.Abs(a.Velocity.X)>.2 && Math.Abs(a.Velocity.X)>=Math.Abs(a.Velocity.Y))
                        {
                            if(a.Velocity.X>0&&previous[i].X>=a.Bounds.Center.X)points[i]=new(right+NodeRadius,p.Y);
                            else if(a.Velocity.X<0&&previous[i].X<=a.Bounds.Center.X)points[i]=new(left-NodeRadius,p.Y);
                            else PushNode(ref points[i],entry.Shape);
                        }
                        else PushNode(ref points[i],entry.Shape);
                    }
                }
            }
            if(LinkCount==1)
            {
                points[1]=anchor+TraversalGeometry.Unit(points[1]-anchor)*LinkLength;
                LimitFirstLink(points,anchor);
                // If competing constraints leave a rigid link intersecting solid
                // terrain, retain the last clear pose rather than stretching it.
                if(obstacles.Any(o=>LinkPenetrates(anchor,points[1],o))&&
                   obstacles.All(o=>!LinkPenetrates(anchor,previous[1],o)))points[1]=previous[1];
            }
            for(int i=1;i<points.Length;i++)velocity[i]=TraversalGeometry.Limited((points[i]-previous[i])*(1/h),settings.SwingMaxSpeed);
        }
        return new(this,points,velocity);
    }
    private static double WrapAngle(double a)=>Math.Atan2(Math.Sin(a),Math.Cos(a));
    private void LimitFirstLink(Vector2D[] points,Vector2D anchor)
    {
        if(Definition.SwingHalfArc>=Math.PI-1e-8)return;
        var offset=points[1]-anchor;
        double angle=Math.Atan2(offset.X,-offset.Y);
        double relative=WrapAngle(angle-Definition.SwingRestAngle);
        double clamped=Math.Clamp(relative,-Definition.SwingHalfArc,Definition.SwingHalfArc);
        if(Math.Abs(relative-clamped)<1e-10)return;
        double a=Definition.SwingRestAngle+clamped;
        points[1]=anchor+new Vector2D(Math.Sin(a),-Math.Cos(a))*LinkLength;
    }
    private static bool Overlap(Aabb a,Aabb b)=>a.Right>b.Left&&a.Left<b.Right&&a.Top>b.Bottom&&a.Bottom<b.Top;
    private static RotatedShape LinkShape(Vector2D a,Vector2D b)
    {var d=b-a;return RotatedShape.Box((a+b)*.5,new(Math.Max(1e-6,TraversalGeometry.Length(d)*.5),NodeRadius),Math.Atan2(d.Y,d.X));}
    private static bool LinkPenetrates(Vector2D a,Vector2D b,RotatedShape shape)
    {var link=LinkShape(a,b);return Overlap(link.Bounds,shape.Bounds)&&RotatedCollision.Query(shape,link).Separation < -1e-6;}
    private static void PushLink(Vector2D[] points,double[] weights,int i,RotatedShape shape)
    {
        var a=points[i];var b=points[i+1];
        var bounds=shape.Bounds;
        if(Math.Max(a.X,b.X)+NodeRadius<=bounds.Left||Math.Min(a.X,b.X)-NodeRadius>=bounds.Right||
           Math.Max(a.Y,b.Y)+NodeRadius<=bounds.Bottom||Math.Min(a.Y,b.Y)-NodeRadius>=bounds.Top)return;
        var link=LinkShape(a,b);
        if(!Overlap(link.Bounds,bounds))return;
        var contact=RotatedCollision.Query(shape,link);
        if(contact.Separation>=0||contact.Count==0)return;
        var d=b-a;double len2=TraversalGeometry.Dot(d,d);
        double t=len2>1e-12?Math.Clamp(TraversalGeometry.Dot(contact.First.PointB-a,d)/len2,0,1):.5;
        // Use the contact point's material coordinate to distribute the correction.
        double x=1-t,denom=weights[i]*x*x+weights[i+1]*t*t;
        if(denom<1e-8)return;
        var correction=contact.Normal*Math.Min(.3,-contact.Separation);
        points[i]+=TraversalGeometry.Limited(correction*(weights[i]*x/denom),.3);
        points[i+1]+=TraversalGeometry.Limited(correction*(weights[i+1]*t/denom),.3);
    }
    private static void PushNode(ref Vector2D p,RotatedShape shape)
    {
        var b=shape.Bounds;
        if(p.X<b.Left-NodeRadius||p.X>b.Right+NodeRadius||p.Y<b.Bottom-NodeRadius||p.Y>b.Top+NodeRadius)return;
        var contact=RotatedCollision.Query(shape,RotatedShape.Circle(p,NodeRadius));
        if(contact.Separation<0)p+=contact.Normal*(-contact.Separation);
    }
}
