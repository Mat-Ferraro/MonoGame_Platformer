using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Simulation.CharacterMotor;

/// <summary>Experimental upright kinematic shape path. Fixed, bounded geometric
/// substeps, true shape contacts, surface-relative movement and point transport.
/// The caller owns the transaction; no dynamic player mass or mutable geometry.</summary>
internal static class SurfaceLocomotion
{
    internal const double Skin=2e-8;
    internal const double PenetrationTolerance=1e-7;
    internal record struct Support(int Id, Vector2D Normal, Vector2D Point, Vector2D Velocity, bool Moving);
    private readonly record struct Surface(int Id, RotatedShape Shape, MovingPlatformSample? Motion)
    {
        public Vector2D VelocityAt(Vector2D point)=>Motion?.PointVelocity(point)??default;
    }
    internal record struct Flight(JumpFlightTrajectory Reference,double Elapsed,double InheritedY);
    internal record struct Result(Aabb Bounds, Vector2D Velocity, Support? Ground, bool Jumping, Flight? JumpFlight,
        CharacterControlContact[] Contacts, CharacterCrushEvent? Crush, int Substeps, Vector2D RealizedExternal);
    private static double Dot(Vector2D a,Vector2D b)=>a.X*b.X+a.Y*b.Y;
    // The source component must undergo the same velocity constraint as the
    // total velocity. Otherwise subtracting a blocked dash on the next step
    // fabricates a reverse locomotion impulse. Position correction is separate.
    private static bool ClipVelocity(Vector2D normal,Vector2D surfaceVelocity,bool wall,
        ref Vector2D velocity,ref Vector2D realizedExternal)
    {
        if(wall)
        {
            // A steep side blocks inward X; falling against it must not turn
            // vertical speed into an outward horizontal launch.
            if((velocity.X-surfaceVelocity.X)*normal.X>=0)return false;
            velocity=new(surfaceVelocity.X,velocity.Y);
            realizedExternal=new(0,realizedExternal.Y);
            return true;
        }
        double inward=Dot(velocity-surfaceVelocity,normal);
        if(inward>=0)return false;
        velocity-=normal*inward;
        realizedExternal-=normal*Dot(realizedExternal,normal);
        return true;
    }
    private static double Length(Vector2D a)=>Math.Sqrt(Dot(a,a));
    private static bool Near(Aabb a,Aabb b,double margin)=>a.Right+margin>=b.Left&&a.Left-margin<=b.Right&&a.Top+margin>=b.Bottom&&a.Bottom-margin<=b.Top;
    private static Surface[] StaticSurfaces(StaticAabbCollider[] terrain)=>terrain.Select(s=>new Surface(s.Id,s.CollisionShape??RotatedShape.FromAabb(s.Bounds),null)).ToArray();
    private static Surface[] At(Surface[] terrain,MovingPlatformTrajectory[] moving,double time)
    {
        var surfaces=new Surface[terrain.Length+moving.Length];
        Array.Copy(terrain,surfaces,terrain.Length);
        for(int i=0;i<moving.Length;i++)
        {
            var p=moving[i];var m=p.Evaluate(time);
            surfaces[terrain.Length+i]=new Surface(p.Id,m.CollisionShape??RotatedShape.FromAabb(m.Bounds),m);
        }
        // Stable collider ID ordering is part of deterministic resolution.
        Array.Sort(surfaces,static (a,b)=>a.Id.CompareTo(b.Id));
        return surfaces;
    }
    private static Support? Ground(Aabb box,Surface[] surfaces,double maxDistance,double minNormal,out double distance)
    {
        Support? best=null;distance=maxDistance;
        var character=RotatedShape.FromAabb(box);
        foreach(var s in surfaces)
        {
            if(!Near(box,s.Shape.Bounds,maxDistance+Skin))continue;
            var m=RotatedCollision.Query(character,s.Shape);
            if(m.Touching&&m.Separation>=-PenetrationTolerance&&-m.Normal.Y>=minNormal)
            {
                if(best is not null&&distance<=0)continue;
                distance=0;best=new(s.Id,-m.Normal,m.First.PointB,s.VelocityAt(m.First.PointB),s.Motion is not null);continue;
            }
            // A touching steep side cannot become a walkable hit at t=0 by sweeping down.
            if(maxDistance<=0||m.Touching||m.Separation<0)continue;
            var hit=CharacterSurfaceQuery.ProbeGround(box,s.Shape,maxDistance,Math.Acos(minNormal)*180/Math.PI);
            if(hit.Status!=SurfaceProbeStatus.Hit||!hit.Walkable||hit.Distance>distance||best is not null&&hit.Distance==distance)continue;
            distance=hit.Distance;best=new(s.Id,hit.Normal,hit.Point,s.VelocityAt(hit.Point),s.Motion is not null);
        }
        return best;
    }
    private static bool Clear(Aabb box,Surface[] surfaces)
    {
        var player=RotatedShape.FromAabb(box);
        foreach(var s in surfaces)
            if(Near(box,s.Shape.Bounds,PenetrationTolerance)&&RotatedCollision.Query(player,s.Shape).Separation < -PenetrationTolerance)return false;
        return true;
    }
    // A failed preferred (wall-horizontal) projection is not proof of a crush.
    // Try the unblocked components of the intended movement, then solve the
    // local true-normal constraints together. Never publish an overlapping pose.
    private static bool TryResolveLocal(Aabb previous,Aabb desired,Aabb projected,Surface[] surfaces,out Aabb resolved)
    {
        var d=desired.Center-previous.Center;
        var candidates=new[]{previous.Translated(new Vector2D(0,d.Y)),previous.Translated(new Vector2D(d.X,0)),previous};
        foreach(var candidate in candidates.OrderBy(c=>Length(c.Center-desired.Center)))
            if(Clear(candidate,surfaces)){resolved=candidate;return true;}
        // Only a bounded, local displacement is allowed. No teleporting through a
        // body or across the corridor to make an impossible constraint disappear.
        double limit=Length(d)+.25*Math.Min(previous.Width,previous.Height);
        foreach(var seed in new[]{desired,projected,previous})
        {
            var candidate=seed;
            for(int iteration=0;iteration<12;iteration++)
            {
                if(Length(candidate.Center-previous.Center)>limit)break;
                if(Clear(candidate,surfaces)){resolved=candidate;return true;}
                var shape=RotatedShape.FromAabb(candidate);
                var constraints=new List<(Vector2D Normal,double Depth)>();
                foreach(var s in surfaces)
                {
                    if(!Near(candidate,s.Shape.Bounds,PenetrationTolerance))continue;
                    var m=RotatedCollision.Query(shape,s.Shape);
                    if(m.Separation<=PenetrationTolerance)constraints.Add((-m.Normal,Skin-m.Separation));
                }
                // Minimum-length feasible correction in 2D: an optimum is on
                // one constraint plane or at the intersection of two planes.
                Vector2D? best=null;double bestLength=double.PositiveInfinity;
                void Consider(Vector2D v)
                {
                    double length=Dot(v,v);
                    if(length>=bestLength||length>limit*limit||constraints.Any(c=>Dot(v,c.Normal)<c.Depth-1e-10))return;
                    best=v;bestLength=length;
                }
                for(int i=0;i<constraints.Count;i++)
                {
                    var a=constraints[i];Consider(a.Normal*a.Depth);
                    for(int j=i+1;j<constraints.Count;j++)
                    {
                        var b=constraints[j];double det=a.Normal.X*b.Normal.Y-a.Normal.Y*b.Normal.X;
                        if(Math.Abs(det)<1e-10)continue;
                        Consider(new Vector2D((a.Depth*b.Normal.Y-a.Normal.Y*b.Depth)/det,(a.Normal.X*b.Depth-a.Depth*b.Normal.X)/det));
                    }
                }
                if(best is not { } correction||bestLength<1e-24)break;
                candidate=candidate.Translated(correction);
            }
            if(Length(candidate.Center-previous.Center)<=limit&&Clear(candidate,surfaces)){resolved=candidate;return true;}
        }
        resolved=projected;return false;
    }
    // The support function measures geometric advance along a contact normal.
    // A trace projection may move a shape with zero recorded physical velocity;
    // a spinning circle, by contrast, has no geometric advance from spin alone.
    private static double Extreme(RotatedShape shape,Vector2D n)
    {
        if(shape.Kind==RotatedShapeKind.Circle)return Dot(shape.Center,n)+shape.Radius;
        double max=double.NegativeInfinity;
        for(int i=0;i<shape.VertexCount;i++)max=Math.Max(max,Dot(shape.Vertex(i),n));
        return max;
    }
    private static CharacterCrushEvent? FindGeometricCrush(Aabb previous,Aabb failed,Surface[] before,Surface[] after,double time)
    {
        var shape=RotatedShape.FromAabb(failed);
        var touching=new List<(Surface Surface,Vector2D Normal,double Gap)>();
        foreach(var s in after)
        {
            if(!Near(failed,s.Shape.Bounds,PenetrationTolerance))continue;
            var m=RotatedCollision.Query(shape,s.Shape);
            if(m.Separation<=PenetrationTolerance)touching.Add((s,-m.Normal,m.Separation));
        }
        foreach(var a in touching)foreach(var b in touching)
        {
            if(a.Surface.Id==b.Surface.Id||a.Surface.Motion is null||Dot(a.Normal,b.Normal)>-.5||
                Math.Min(a.Gap,b.Gap)>=-PenetrationTolerance)continue;
            var oldA=before.Single(s=>s.Id==a.Surface.Id).Shape;
            var oldB=before.Single(s=>s.Id==b.Surface.Id).Shape;
            double advanceA=Extreme(a.Surface.Shape,a.Normal)-Extreme(oldA,a.Normal);
            double advanceB=Extreme(b.Surface.Shape,-a.Normal)-Extreme(oldB,-a.Normal);
            if(advanceA<=1e-10||advanceA+advanceB<=1e-10)continue;
            return new CharacterCrushEvent(a.Surface.Id,b.Surface.Id,
                Math.Abs(a.Normal.X)>Math.Abs(a.Normal.Y)?CharacterCrushAxis.Horizontal:CharacterCrushAxis.Vertical,time,previous);
        }
        return null;
    }
    internal static Support? InitialSupport(Aabb box,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double time,double slope)
    {
        var surfaces=At(StaticSurfaces(terrain.Where(c=>Near(box,c.Bounds,.001)).ToArray()),moving,time);
        foreach(var s in surfaces)if(Near(box,s.Shape.Bounds,Skin)&&RotatedCollision.Query(RotatedShape.FromAabb(box),s.Shape).Separation < -PenetrationTolerance)
            throw new InvalidOperationException($"Initial surface body overlaps collider {s.Id} at {time:R}.");
        return Ground(box,surfaces,Skin*4,Math.Cos(slope*Math.PI/180)-1e-10,out _);
    }
    internal static Result Step(Aabb bounds,Vector2D velocity,Support? previous,bool grounded,bool jumping,Flight? reference,
        bool startJump,bool release,double external,Vector2D previousExternal,HorizontalDirection direction,
        HorizontalMotionProfile ground,HorizontalMotionProfile air,JumpFlightTrajectory flight,JumpReleaseConstraints? releaseConstraints,JumpDescentConstraints descentConstraints,double gravity,
        double start,double end,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double slope)
    {
        double minNormal=Math.Cos(slope*Math.PI/180)-1e-10;
        double jumpSpeed=flight.Evaluate(0).VerticalVelocity;
        // Immutable terrain poses are prepared once per tick. Limit each interval
        // with its local shape pairs, not the smallest feature anywhere in the corridor.
        var fixedSurfaces=StaticSurfaces(terrain);
        var initial=At(fixedSurfaces,moving,start);
        foreach(var s in initial)if(Near(bounds,s.Shape.Bounds,Skin)&&RotatedCollision.Query(RotatedShape.FromAabb(bounds),s.Shape).Separation < -PenetrationTolerance)
            throw new InvalidOperationException($"Surface motor starts in collider {s.Id} at {start:R}.");
        double feature=Math.Min(bounds.Width,bounds.Height)*.5;
        var support=Ground(bounds,initial,grounded&&!jumping ? .015 : Skin,minNormal,out _);
        if(!grounded&&velocity.Y>0)support=null;
        if(grounded&&support is { } first&&previous is { } old&&first.Id==old.Id)velocity+=first.Velocity-old.Velocity;
        var realizedExternal=previousExternal;
        if(startJump)
        {
            // Grace jumps do not inherit an unrelated newly probed surface.
            double inherited=grounded?support?.Velocity.Y??0:0;velocity=new(velocity.X,jumpSpeed+inherited);
            support=null;jumping=true;reference=new(flight,0,inherited);
            realizedExternal=new(realizedExternal.X,0);
        }
        if(release&&releaseConstraints is { } cut&&reference is { } current&&!current.Reference.IsEarlyReleased&&current.Elapsed<current.Reference.ApexTimeSinceTakeoffSeconds&&current.Reference.Evaluate(current.Elapsed).VerticalVelocity>0)
            reference=current with {Reference=JumpFlightSolver.ForEarlyRelease(current.Reference.HeldJump,cut,current.Elapsed,descentConstraints)};
        var contacts=new List<CharacterControlContact>();
        double t0=start;int count=0;
        while(t0<end)
        {
            if(++count>1024)throw new InvalidOperationException("Surface motor chronological substep budget exhausted.");
            double h=Math.Min(1d/240,end-t0);
            // Physical velocity governs response; the actual pose derivative (which
            // can include projection) governs travel bounds only on the current leg.
            double travel=Math.Max(Length(velocity),Math.Max(ground.MaximumSpeed,air.MaximumSpeed)+Math.Abs(external)+Math.Abs(velocity.Y))+Math.Abs(gravity)*h;
            if(support is { } carried)travel+=Length(carried.Velocity);
            // A distant dynamic body can have hundreds of trace samples. Do not
            // subdivide unrelated player motion at every one of those samples.
            bool Relevant(MovingPlatformTrajectory path)=>path.ShapeTraceEnvelope is not { } envelope||Near(bounds,envelope,travel*h+Skin);
            foreach(var path in moving)if(Relevant(path))h=Math.Min(h,path.TimeUntilNextTurn(t0));
            foreach(var s in fixedSurfaces)
                if(travel>0&&Near(bounds,s.Shape.Bounds,travel*h+Skin))h=Math.Min(h,Math.Min(feature,s.Shape.FeatureRadius)*.2/travel);
            foreach(var path in moving)
            {
                if(!Relevant(path))continue;
                var sample=path.Evaluate(t0);var shape=sample.CollisionShape??RotatedShape.FromAabb(sample.Bounds);
                double relative=travel+path.GeometricPointSpeed(t0);
                if(relative>0&&Near(bounds,shape.Bounds,relative*h+Skin))h=Math.Min(h,Math.Min(feature,shape.FeatureRadius)*.2/relative);
            }
            double t1=h>=end-t0?end:Math.Min(end,t0+h);
            // Coalesce a residual smaller than representable absolute time.
            if(t1<=t0)t1=Math.Min(end,Math.BitIncrement(t0));
            h=t1-t0;
            var surfaces=At(fixedSurfaces,moving,t1);
            var oldSupport=support;Vector2D delta;
            if(oldSupport is { } floor)
            {
                var tangent=new Vector2D(floor.Normal.Y,-floor.Normal.X);
                double relative=Dot(velocity-floor.Velocity-realizedExternal,tangent);
                var sample=ground.CreateTrajectory(0,relative,direction).Evaluate(h);
                realizedExternal=tangent*Dot(new Vector2D(external,0),tangent);
                delta=tangent*sample.Position+(floor.Velocity+realizedExternal)*h;
                velocity=tangent*sample.Velocity+floor.Velocity+realizedExternal;
            }
            else
            {
                var sample=air.CreateTrajectory(0,velocity.X-realizedExternal.X,direction).Evaluate(h);
                double dy,vy;
                if(reference is { } f)
                {
                    double time=Math.Min(f.Reference.TotalDurationSeconds,f.Elapsed+h);
                    var from=f.Reference.Evaluate(f.Elapsed);var to=f.Reference.Evaluate(time);
                    double referenceDt=time-f.Elapsed,tail=h-referenceDt;
                    vy=to.VerticalVelocity+f.InheritedY;
                    dy=to.VerticalDisplacement-from.VerticalDisplacement+f.InheritedY*referenceDt+vy*tail+.5*gravity*tail*tail;
                    vy+=gravity*tail;
                    reference=time>=f.Reference.TotalDurationSeconds?null:f with {Elapsed=time};
                }
                else {double personalY=velocity.Y-realizedExternal.Y;dy=personalY*h+.5*gravity*h*h;vy=personalY+gravity*h;}
                realizedExternal=new(external,0);
                delta=new(sample.Position+external*h,dy);velocity=new(sample.Velocity+external,vy);
            }
            var desired=bounds.Translated(delta);var next=desired;
            var attemptedVelocity=velocity;var attemptedExternal=realizedExternal;var attemptedReference=reference;int firstContact=contacts.Count;
            var active=new Dictionary<int,(Surface Surface,Vector2D Normal,Vector2D Point)>();
            Aabb? priorPassStart=null;
            for(int pass=0;pass<32;pass++)
            {
                bool corrected=false;var before=next;var playerShape=RotatedShape.FromAabb(next);
                foreach(var s in surfaces)
                {
                    if(!Near(next,s.Shape.Bounds,Skin))continue;
                    var m=RotatedCollision.Query(playerShape,s.Shape);
                    if(!m.Touching)continue;
                    var normal=-m.Normal;var point=m.First.PointB;var sv=s.VelocityAt(point);
                    active[s.Id]=(s,normal,point);
                    // A steep upward-facing side is a wall, not a launch ramp.
                    // Resolve it horizontally so walking into a circle cannot create
                    // upward speed or lift the player by repeated side corrections.
                    bool steepSide=Math.Abs(normal.Y)<minNormal&&Math.Abs(normal.X)>1e-8;
                    bool risingSide=oldSupport is null&&velocity.Y>sv.Y&&normal.Y>0&&Math.Abs(normal.X)>.1;
                    var correctionAxis=steepSide||risingSide?new Vector2D(1/normal.X,0):normal;
                    if(m.Separation < 0){next=next.Translated(correctionAxis*(-m.Separation+Skin));playerShape=RotatedShape.FromAabb(next);corrected=true;}
                    var incoming=velocity;
                    if(ClipVelocity(normal,sv,steepSide||risingSide,ref velocity,ref realizedExternal))
                    {
                        // Horizontal wall response does not cancel the authored jump.
                        // A genuine vertical blockage or landing still ends the profile.
                        if(Math.Abs(velocity.Y-incoming.Y)>1e-8)reference=null;
                        contacts.Add(new CharacterControlContact(s.Id,t1-start,normal,incoming,velocity){Point=point});
                    }
                }
                // Fixed points and two-pass cycles cannot improve this pose.
                if(!corrected||Length(next.Center-before.Center)<=1e-12||
                    priorPassStart is { } prior&&Length(next.Center-prior.Center)<=1e-12)break;
                priorPassStart=before;
            }
            if(!Clear(next,surfaces))
            {
                if(TryResolveLocal(bounds,desired,next,surfaces,out var recovered))
                {
                    // Discard speculative velocity changes/contacts from the
                    // cycling projection. Corrections are not physical launch impulses.
                    next=recovered;velocity=attemptedVelocity;realizedExternal=attemptedExternal;reference=attemptedReference;
                    contacts.RemoveRange(firstContact,contacts.Count-firstContact);active.Clear();
                    var accepted=RotatedShape.FromAabb(next);
                    foreach(var s in surfaces)
                    {
                        if(!Near(next,s.Shape.Bounds,PenetrationTolerance))continue;
                        var m=RotatedCollision.Query(accepted,s.Shape);
                        if(m.Separation>PenetrationTolerance)continue;
                        var normal=-m.Normal;
                        // A resolved pose commonly has a tiny skin gap. Query
                        // the true shape at contact to recover its witness,
                        // not an arbitrary point on the bounding rectangle.
                        if(!m.Touching)
                        {
                            var probe=RotatedShape.FromAabb(next.Translated(-normal*(m.Separation+Skin)));
                            m=RotatedCollision.Query(probe,s.Shape);
                            if(!m.Touching)continue;
                            normal=-m.Normal;
                        }
                        var point=m.First.PointB;var sv=s.VelocityAt(point);
                        active[s.Id]=(s,normal,point);
                        var incoming=velocity;
                        bool wall=Math.Abs(normal.Y)<minNormal&&Math.Abs(normal.X)>1e-8||
                            oldSupport is null&&velocity.Y>sv.Y&&normal.Y>0&&Math.Abs(normal.X)>.1;
                        if(!ClipVelocity(normal,sv,wall,ref velocity,ref realizedExternal))continue;
                        if(Math.Abs(velocity.Y-incoming.Y)>1e-8)reference=null;
                        contacts.Add(new CharacterControlContact(s.Id,t1-start,normal,incoming,velocity){Point=point});
                    }
                    // If the fallback rejected an intended component, do not
                    // retain its inward speed even when the accepted pose has a gap.
                    var actual=next.Center-bounds.Center;
                    if(delta.X*velocity.X>0&&Math.Abs(delta.X)>Skin&&Math.Sign(delta.X)*(delta.X-actual.X)>Skin)
                    {velocity=new(0,velocity.Y);realizedExternal=new(0,realizedExternal.Y);}
                    if(delta.Y*velocity.Y>0&&Math.Abs(delta.Y)>Skin&&Math.Sign(delta.Y)*(delta.Y-actual.Y)>Skin)
                    {velocity=new(velocity.X,0);realizedExternal=new(realizedExternal.X,0);reference=null;}
                }
                else
                {
                    var beforeSurfaces=At(fixedSurfaces,moving,t0);
                    // A curved projection can overshoot its skin and lose one
                    // witness. Check each actual candidate pose independently;
                    // never combine stale normals from different positions.
                    var crush=FindGeometricCrush(bounds,next,beforeSurfaces,surfaces,t1)??
                        FindGeometricCrush(bounds,desired,beforeSurfaces,surfaces,t1)??
                        FindGeometricCrush(bounds,bounds,beforeSurfaces,surfaces,t1);
                    if(crush is not null)return new(bounds,velocity,oldSupport,jumping,reference,contacts.ToArray(),crush,count,realizedExternal);
                    var playerShape=RotatedShape.FromAabb(next);
                    var detail=string.Join("; ",surfaces.Where(s=>Near(next,s.Shape.Bounds,PenetrationTolerance)).Select(s=>
                    {
                        var m=RotatedCollision.Query(playerShape,s.Shape);
                        return $"id={s.Id} gap={m.Separation:R} normal={m.Normal} moving={s.Motion is not null}";
                    }));
                    throw new InvalidOperationException($"Surface motor unresolved penetration at {t1:R}; previous={bounds}; desired={desired}; projected={next}; contacts=[{detail}].");
                }
            }
            // Ground adhesion is bounded and only used after a genuine supported interval.
            // An airborne player cannot snap to a distant surface or climb a ceiling.
            double snap=oldSupport is not null?Math.Min(.08,Math.Abs(delta.X)+Math.Abs(delta.Y)+.005):Skin*4;
            bool ascendingJump=reference is { } rising&&rising.Reference.Evaluate(rising.Elapsed).VerticalVelocity>0;
            double distance=0;
            support=oldSupport is null&&(ascendingJump||velocity.Y>0&&!active.Values.Any(a=>a.Normal.Y>=minNormal))?null:Ground(next,surfaces,snap,minNormal,out distance);
            if(support is not null)
            {
                if(distance>Skin)next=next.Translated(new(0,-Math.Max(0,distance-Skin)));
                // Don't let adhesion pull through a different collider.
                if(!Clear(next,surfaces))
                {next=next.Translated(new(0,Math.Max(0,distance-Skin)));support=null;}
                else if(support is { } landed)
                {
                    if(oldSupport is null)contacts.Add(new CharacterControlContact(landed.Id,t1-start,landed.Normal,velocity,velocity){Point=landed.Point});
                    var tangent=new Vector2D(landed.Normal.Y,-landed.Normal.X);
                    velocity=tangent*Dot(velocity-landed.Velocity,tangent)+landed.Velocity;
                    realizedExternal=tangent*Dot(realizedExternal,tangent);jumping=false;reference=null;
                }
            }
            bounds=next;t0=t1;
        }
        return new(bounds,velocity,support,jumping,reference,contacts.ToArray(),null,count,realizedExternal);
    }
}
