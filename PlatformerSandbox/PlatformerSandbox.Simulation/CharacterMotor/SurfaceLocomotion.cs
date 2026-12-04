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
    private readonly record struct Surface(int Id, RotatedShape Shape, MovingPlatformSample? Motion,bool OneWay=false)
    {
        public Vector2D VelocityAt(Vector2D point)=>Motion?.PointVelocity(point)??default;
    }
    internal record struct Flight(JumpFlightTrajectory Reference,double Elapsed,double InheritedY);
    internal record struct Result(Aabb Bounds, Vector2D Velocity, Support? Ground, bool Jumping, Flight? JumpFlight,
        CharacterControlContact[] Contacts, CharacterCrushEvent? Crush, int Substeps, Vector2D RealizedExternal, bool OverrideBlocked=false, bool RetainedAttachment=false, int CeilingCorrections=0);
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
    private static bool HorizontalOverlap(Aabb a,Aabb b)=>a.Right>b.Left+Skin&&a.Left<b.Right-Skin;
    private static bool NearSurface(Aabb box,Surface s,double margin)=>s.OneWay?
        HorizontalOverlap(box,s.Shape.Bounds)&&box.Bottom<=s.Shape.Bounds.Top+margin:Near(box,s.Shape.Bounds,margin);
    private static RotatedManifold QuerySurface(RotatedShape player,Surface s)
    {
        if(!s.OneWay)return RotatedCollision.Query(player,s.Shape);
        var a=player.Bounds;var b=s.Shape.Bounds;
        double gap=HorizontalOverlap(a,b)?a.Bottom-b.Top:double.PositiveInfinity;
        double x=Math.Clamp(a.Center.X,b.Left,b.Right);
        return new(new Vector2D(0,-1),gap,new RotatedContact(new(x,a.Bottom),new(x,b.Top),gap),default,gap<=RotatedCollision.ContactTolerance?1:0);
    }
    private static Surface[] OneWaySurfaces(AdvancedSurfaceIntent intent,double time)=>
        intent.OneWays?.Where(z=>z.Id!=intent.IgnoredOneWay).Select(z=>new Surface(z.Id,RotatedShape.FromAabb(z.BoundsAt(time)),
            z.Velocity==Vector2D.Zero?null:new MovingPlatformSample(z.Id,z.BoundsAt(time),z.PlatformVelocityAt(time),time),true)).ToArray()??[];
    private static Surface[] WithOneWays(Surface[] solids,Surface[] oneWays,Aabb previous,Surface[]? prior=null)=>oneWays.Length==0?solids:
        solids.Concat(oneWays.Where(z=>previous.Bottom>=(prior?.First(p=>p.Id==z.Id).Shape.Bounds.Top??z.Shape.Bounds.Top)-PenetrationTolerance)).OrderBy(z=>z.Id).ToArray();
    internal record struct WallContact(int Id,Vector2D Normal,Vector2D Point,Vector2D Velocity,Aabb Bounds,bool CanClimb,bool CanGrab,bool CanJump,bool StaticBox);
    // Query actual shape witnesses at the current committed pose. Regions grant permissions,
    // never create an imaginary wall or use an AABB envelope as a contact surface.
    internal static WallContact? FindWall(Aabb box,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double time,
        MovementLaunchZone[] zones,int preferredSide,double maxAngle)
    {
        if(!zones.Any(z=>z.Kind is MovementLaunchKind.Wall or MovementLaunchKind.WallNoClimb or MovementLaunchKind.WallSlideOnly))return null;
        var surfaces=At(StaticSurfaces(terrain.Where(c=>Near(box,c.Bounds,.08)).ToArray()),moving,time);
        WallContact? best=null;double bestGap=double.PositiveInfinity;
        foreach(var surface in surfaces)
        {
            if(!Near(box,surface.Shape.Bounds,.08))continue;
            var shape=RotatedShape.FromAabb(box);var m=RotatedCollision.Query(shape,surface.Shape);var n=-m.Normal;
            if(m.Separation>.065||Math.Abs(n.X)<Math.Cos(maxAngle*Math.PI/180)||preferredSide!=0&&Math.Sign(n.X)==preferredSide)continue;
            // For separated shapes, probe across the gap for a real witness.
            if(!m.Touching){m=RotatedCollision.Query(RotatedShape.FromAabb(box.Translated(-n*(m.Separation+Skin))),surface.Shape);if(!m.Touching)continue;n=-m.Normal;}
            if(Math.Abs(n.X)<Math.Cos(maxAngle*Math.PI/180))continue;
            var point=m.First.PointB;
            var permit=zones.FirstOrDefault(z=>(z.Kind is MovementLaunchKind.Wall or MovementLaunchKind.WallNoClimb or MovementLaunchKind.WallSlideOnly)&&
                point.X>=z.Bounds.Left-Skin&&point.X<=z.Bounds.Right+Skin&&point.Y>=z.Bounds.Bottom-Skin&&point.Y<=z.Bounds.Top+Skin);
            if(permit is null)continue;
            double gap=Math.Abs(box.Center.X-surface.Shape.Bounds.Center.X);
            if(gap>=bestGap)continue;bestGap=gap;
            best=new(surface.Id,n,point,surface.VelocityAt(point),surface.Shape.Bounds,permit.Kind==MovementLaunchKind.Wall,permit.Kind!=MovementLaunchKind.WallSlideOnly,permit.Kind!=MovementLaunchKind.WallSlideOnly,
                surface.Motion is null&&surface.Shape.Kind==RotatedShapeKind.Box&&Math.Abs(surface.Shape.Angle)<1e-10);
        }
        return best;
    }
    internal static bool FindPogo(Aabb box,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double time,MovementLaunchZone[] zones,double reach,out Vector2D velocity)
    {
        velocity=default;
        if(!zones.Any(z=>z.Kind==MovementLaunchKind.PogoSurface&&Near(box,z.Bounds,reach)))return false;
        var surfaces=At(StaticSurfaces(terrain.Where(c=>Near(box,c.Bounds,reach)).ToArray()),moving,time);
        var support=Ground(box,surfaces,reach,.7,out _);
        if(support is not { } hit)return false;
        var zone=zones.FirstOrDefault(z=>z.Kind==MovementLaunchKind.PogoSurface&&hit.Point.X>=z.Bounds.Left-Skin&&hit.Point.X<=z.Bounds.Right+Skin&&hit.Point.Y>=z.Bounds.Bottom-Skin&&hit.Point.Y<=z.Bounds.Top+Skin);
        if(zone is null)return false;
        velocity=zone.Velocity+hit.Velocity;return true;
    }
    private static Support? Ground(Aabb box,Surface[] surfaces,double maxDistance,double minNormal,out double distance)
    {
        Support? best=null;distance=maxDistance;
        var character=RotatedShape.FromAabb(box);
        foreach(var s in surfaces)
        {
            if(s.OneWay)
            {
                double gap=box.Bottom-s.Shape.Bounds.Top;
                if(!HorizontalOverlap(box,s.Shape.Bounds)||gap< -PenetrationTolerance||gap>distance||best is not null&&gap==distance)continue;
                distance=Math.Max(0,gap);best=new(s.Id,new(0,1),new(Math.Clamp(box.Center.X,s.Shape.Bounds.Left,s.Shape.Bounds.Right),s.Shape.Bounds.Top),s.VelocityAt(box.Center),s.Motion is not null);continue;
            }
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
            if(NearSurface(box,s,PenetrationTolerance)&&QuerySurface(player,s).Separation < -PenetrationTolerance)return false;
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
                    if(!NearSurface(candidate,s,PenetrationTolerance))continue;
                    var m=QuerySurface(shape,s);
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
            if(!NearSurface(failed,s,PenetrationTolerance))continue;
            var m=QuerySurface(shape,s);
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
    // A tiny swept box checks the entire segment against actual geometry, not
    // sampled bounds. Indeterminate queries conservatively deny attachment.
    internal static bool TraversalLineClear(Vector2D from,Vector2D to,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double time)
    {
        var delta=to-from;
        if(Length(delta)<1e-8)return true;
        var corridor=new Aabb(new(Math.Min(from.X,to.X)-.01,Math.Min(from.Y,to.Y)-.01),new(Math.Max(from.X,to.X)+.01,Math.Max(from.Y,to.Y)+.01));
        var probe=RotatedShape.FromAabb(new Aabb(from-new Vector2D(.005,.005),from+new Vector2D(.005,.005)));
        foreach(var surface in At(StaticSurfaces(terrain.Where(c=>Near(c.Bounds,corridor,0)).ToArray()),moving,time))
            if(Near(surface.Shape.Bounds,corridor,0)&&RotatedCollision.Sweep(probe,delta,0,surface.Shape,Vector2D.Zero,0,1).Status!=RotatedSweepStatus.Miss)return false;
        return true;
    }
    // Preflight a direct attachment handoff with the entire standing body, not
    // just its center ray. Current separating/tangential contacts are legal;
    // a new obstruction or an indeterminate sweep denies the handoff.
    internal static bool TraversalBodyPathClear(Aabb body,Vector2D delta,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double time)
    {
        if(!CanOccupy(body,terrain,moving,time)||!CanOccupy(body.Translated(delta),terrain,moving,time))return false;
        if(Length(delta)<1e-8)return true;
        var shape=RotatedShape.FromAabb(body);
        var corridor=new Aabb(new(Math.Min(body.Left,body.Left+delta.X),Math.Min(body.Bottom,body.Bottom+delta.Y)),
            new(Math.Max(body.Right,body.Right+delta.X),Math.Max(body.Top,body.Top+delta.Y)));
        foreach(var surface in At(StaticSurfaces(terrain.Where(c=>Near(c.Bounds,corridor,Skin)).ToArray()),moving,time))
        {
            if(!Near(surface.Shape.Bounds,corridor,Skin))continue;
            var initial=RotatedCollision.Query(shape,surface.Shape);
            if(initial.Touching&&initial.Separation>=-PenetrationTolerance&&Dot(delta,initial.Normal)<=0)continue;
            var hit=RotatedCollision.Sweep(shape,delta,0,surface.Shape,Vector2D.Zero,0,1);
            if(hit.Status!=RotatedSweepStatus.Miss)return false;
        }
        return true;
    }
    internal static bool CanOccupy(Aabb box,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double time)=>
        Clear(box,At(StaticSurfaces(terrain.Where(c=>Near(box,c.Bounds,PenetrationTolerance)).ToArray()),moving,time));
    internal static Support? InitialSupport(Aabb box,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double time,double slope)
    {
        var surfaces=At(StaticSurfaces(terrain.Where(c=>Near(box,c.Bounds,.001)).ToArray()),moving,time);
        foreach(var s in surfaces)if(Near(box,s.Shape.Bounds,Skin)&&RotatedCollision.Query(RotatedShape.FromAabb(box),s.Shape).Separation < -PenetrationTolerance)
            throw new InvalidOperationException($"Initial surface body overlaps collider {s.Id} at {time:R}.");
        return Ground(box,surfaces,Skin*4,Math.Cos(slope*Math.PI/180)-1e-10,out _);
    }
    // Only ordinary rising jumps against an axis-aligned static underside.
    // Both legs are checked against actual shapes; moving geometry near the
    // correction corridor disqualifies the assistance.
    private static bool TryCeilingCorrection(Aabb body,Vector2D delta,Surface[] surfaces,
        StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double time,double limit,out Aabb corrected)
    {
        corrected=body.Translated(delta);
        if(delta.Y<=0||limit<=0)return false;
        var desired=corrected;
        foreach(var s in surfaces)
        {
            var roof=s.Shape.Bounds;
            if(s.OneWay||s.Motion is not null||s.Shape.Kind!=RotatedShapeKind.Box||Math.Abs(s.Shape.Angle)>1e-10||
                body.Top>roof.Bottom+Skin||desired.Top<=roof.Bottom||!HorizontalOverlap(desired,roof))continue;
            double left=roof.Left-desired.Right-1e-6,right=roof.Right-desired.Left+1e-6;
            foreach(double shift in new[]{left,right}.OrderBy(v=>Math.Abs(v)))
            {
                if(Math.Abs(shift)>limit||Math.Abs(shift)<Skin)continue;
                var sideways=new Vector2D(shift,0);var shifted=body.Translated(sideways);var candidate=shifted.Translated(delta);
                if(surfaces.Any(o=>o.Motion is not null&&Near(body,o.Shape.Bounds,limit+Length(delta)+.02)))continue;
                if(!Clear(candidate,surfaces)||!TraversalBodyPathClear(body,sideways,terrain,moving,time)||
                    !TraversalBodyPathClear(shifted,delta,terrain,moving,time))continue;
                corrected=candidate;return true;
            }
        }
        return false;
    }
    internal static Result Step(Aabb bounds,Vector2D velocity,Support? previous,bool grounded,bool jumping,Flight? reference,
        bool startJump,bool release,double external,Vector2D previousExternal,HorizontalDirection direction,
        HorizontalMotionProfile ground,HorizontalMotionProfile air,JumpFlightTrajectory flight,JumpReleaseConstraints? releaseConstraints,JumpDescentConstraints descentConstraints,double gravity,
        double start,double end,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] moving,double slope,AdvancedSurfaceIntent intent=default)
    {
        double minNormal=Math.Cos(slope*Math.PI/180)-1e-10;
        double jumpSpeed=flight.Evaluate(0).VerticalVelocity;
        // Immutable terrain poses are prepared once per tick. Limit each interval
        // with its local shape pairs, not the smallest feature anywhere in the corridor.
        var fixedSurfaces=StaticSurfaces(terrain);
        var oneWays=OneWaySurfaces(intent,start);
        var initial=WithOneWays(At(fixedSurfaces,moving,start),oneWays,bounds);
        foreach(var s in initial)if(NearSurface(bounds,s,Skin)&&QuerySurface(RotatedShape.FromAabb(bounds),s).Separation < -PenetrationTolerance)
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
        if(intent.Launch is { } launch){velocity=launch;realizedExternal=default;support=null;jumping=true;reference=null;}
        if(intent.Glide&&velocity.Y<0)reference=null;
        bool overrideBlocked=false,retainedAttachment=false;
        if(intent.Override is not null){reference=null;jumping=false;}
        if(intent.Swimming){velocity=intent.Override!.Value;support=null;realizedExternal=default;}
        if(release&&releaseConstraints is { } cut&&reference is { } current&&!current.Reference.IsEarlyReleased&&current.Elapsed<current.Reference.ApexTimeSinceTakeoffSeconds&&current.Reference.Evaluate(current.Elapsed).VerticalVelocity>0)
            reference=current with {Reference=JumpFlightSolver.ForEarlyRelease(current.Reference.HeldJump,cut,current.Elapsed,descentConstraints)};
        var contacts=new List<CharacterControlContact>();
        double t0=start;int count=0,ceilingCorrections=0;
        while(t0<end)
        {
            if(++count>1024)throw new InvalidOperationException("Surface motor chronological substep budget exhausted.");
            double h=Math.Min(1d/240,end-t0);
            // Physical velocity governs response; the actual pose derivative (which
            // can include projection) governs travel bounds only on the current leg.
            double travel=Math.Max(intent.Override is { } forcedTravel&&!overrideBlocked?Length(forcedTravel)+Math.Abs(external):0,Math.Max(Length(velocity),Math.Max(ground.MaximumSpeed,air.MaximumSpeed)+Math.Abs(external)+Math.Abs(velocity.Y)))+Math.Abs(gravity)*h;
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
            var priorOneWays=OneWaySurfaces(intent,t0);
            var surfaces=WithOneWays(At(fixedSurfaces,moving,t1),OneWaySurfaces(intent,t1),bounds,priorOneWays);
            var oldSupport=support;Vector2D delta;
            if(intent.Swimming)
            {support=null;oldSupport=null;delta=velocity*h;}
            else if(intent.Override is { } forced&&(!overrideBlocked||retainedAttachment))
            {
                // Stay attached after a permitted obstruction, including
                // the remaining substeps of this tick. Continue resolving all
                // solid contacts/crushes; only the requested transport is zero.
                if(retainedAttachment)forced=Vector2D.Zero;
                // A committed dash/roll is transport, never stored personal velocity.
                if(!intent.Attachment&&oldSupport is { } carriedFloor&&(intent.Roll||forced.Y==0))
                {
                    var tangent=new Vector2D(carriedFloor.Normal.Y,-carriedFloor.Normal.X);
                    realizedExternal=tangent*(forced.X+external);velocity=carriedFloor.Velocity+realizedExternal;
                }
                else
                {
                    support=null;oldSupport=null;realizedExternal=forced+new Vector2D(intent.Attachment?0:external,0);velocity=realizedExternal;
                }
                delta=velocity*h;
            }
            else if(oldSupport is { } floor)
            {
                var tangent=new Vector2D(floor.Normal.Y,-floor.Normal.X);
                double relative=Dot(velocity-floor.Velocity-realizedExternal,tangent);
                double position,speed;
                if(intent.Slide)
                {
                    double slopeAcceleration=gravity*tangent.Y;
                    double driven=relative+slopeAcceleration*h;
                    speed=Math.Sign(driven)*Math.Max(0,Math.Abs(driven)-intent.SlideDeceleration*h);
                    speed=Math.Clamp(speed,-intent.SlideMax,intent.SlideMax);position=(relative+speed)*.5*h;
                }
                else {var sample=ground.CreateTrajectory(0,relative,direction).Evaluate(h);position=sample.Position;speed=sample.Velocity;}
                realizedExternal=tangent*Dot(new Vector2D(external,0),tangent);
                delta=tangent*position+(floor.Velocity+realizedExternal)*h;
                velocity=tangent*speed+floor.Velocity+realizedExternal;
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
                else {double personalY=velocity.Y-realizedExternal.Y;double g=intent.Glide?gravity*intent.GlideGravity:gravity;
                    if(intent.Glide){personalY=Math.Max(personalY,-intent.GlideFallSpeed);vy=Math.Max(-intent.GlideFallSpeed,personalY+g*h);dy=(personalY+vy)*.5*h;}
                    else{dy=personalY*h+.5*g*h*h;vy=personalY+g*h;}}
                realizedExternal=new(external,0);
                delta=new(sample.Position+external*h,dy);velocity=new(sample.Velocity+external,vy);
            }
            var desired=bounds.Translated(delta);
            if(jumping&&reference is not null&&oldSupport is null&&intent.Override is null&&intent.Launch is null&&
                ceilingCorrections<intent.CeilingCorrectionsRemaining&&intent.CeilingCorrectionDistance>0&&
                TryCeilingCorrection(bounds,delta,surfaces,terrain,moving,t1,intent.CeilingCorrectionDistance,out var ceilingCorrectedBounds))
            {desired=ceilingCorrectedBounds;ceilingCorrections++;}
            var next=desired;
            var attemptedVelocity=velocity;var attemptedExternal=realizedExternal;var attemptedReference=reference;int firstContact=contacts.Count;
            var active=new Dictionary<int,(Surface Surface,Vector2D Normal,Vector2D Point)>();
            Aabb? priorPassStart=null;
            for(int pass=0;pass<32;pass++)
            {
                bool corrected=false;var before=next;var playerShape=RotatedShape.FromAabb(next);
                foreach(var s in surfaces)
                {
                    if(!NearSurface(next,s,Skin))continue;
                    var m=QuerySurface(playerShape,s);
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
                        if(!NearSurface(next,s,PenetrationTolerance))continue;
                        var m=QuerySurface(accepted,s);
                        if(m.Separation>PenetrationTolerance)continue;
                        var normal=-m.Normal;
                        // A resolved pose commonly has a tiny skin gap. Query
                        // the true shape at contact to recover its witness,
                        // not an arbitrary point on the bounding rectangle.
                        if(!m.Touching)
                        {
                            var probe=RotatedShape.FromAabb(next.Translated(-normal*(m.Separation+Skin)));
                            m=QuerySurface(probe,s);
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
                    var beforeSurfaces=WithOneWays(At(fixedSurfaces,moving,t0),priorOneWays,bounds);
                    // A curved projection can overshoot its skin and lose one
                    // witness. Check each actual candidate pose independently;
                    // never combine stale normals from different positions.
                    var crush=FindGeometricCrush(bounds,next,beforeSurfaces,surfaces,t1)??
                        FindGeometricCrush(bounds,desired,beforeSurfaces,surfaces,t1)??
                        FindGeometricCrush(bounds,bounds,beforeSurfaces,surfaces,t1);
                    if(crush is not null)return new(bounds,velocity,oldSupport,jumping,reference,contacts.ToArray(),crush,count,realizedExternal);
                    var playerShape=RotatedShape.FromAabb(next);
                    var detail=string.Join("; ",surfaces.Where(s=>NearSurface(next,s,PenetrationTolerance)).Select(s=>
                    {
                        var m=QuerySurface(playerShape,s);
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
            if(!intent.Swimming&&intent.Override is { } action&&!overrideBlocked)
            {
                bool blocked=false,verticalOnly=true;
                for(int i=firstContact;i<contacts.Count;i++)
                {
                    var c=contacts[i];
                    if(Dot(action,c.Normal)>=-1e-8||!(intent.Attachment||!intent.Roll&&action.Y!=0||Math.Abs(c.Normal.Y)<minNormal))continue;
                    blocked=true;
                    if(Math.Abs(c.Normal.Y)<minNormal)verticalOnly=false;
                }
                if(blocked)
                {
                    overrideBlocked=true;
                    retainedAttachment=intent.HoldRopeOnBlock||(intent.HoldClimbOnVerticalBlock&&verticalOnly&&Math.Abs(action.Y)>1e-8);
                    // Dash, roll, dive and other attachments still lose
                    // their blocked transport, exactly as before.
                }
            }
            bounds=next;t0=t1;
        }
        return new(bounds,velocity,support,jumping,reference,contacts.ToArray(),null,count,realizedExternal,overrideBlocked,retainedAttachment,ceilingCorrections);
    }
}
