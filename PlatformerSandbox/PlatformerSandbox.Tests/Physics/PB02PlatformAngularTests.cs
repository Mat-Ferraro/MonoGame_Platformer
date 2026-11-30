using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Spatial;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02PlatformAngularTests
{
    private static Aabb Box(double l,double b,double r,double t)=>new(new(l,b),new(r,t));
    private static PhysicsMaterialCatalog Materials()=>new(new[]{new PhysicsMaterial("Default",.6,.45,0,1,0)});
    private static DynamicBodySettings Settings(RotatedShapeKind shape=RotatedShapeKind.Box,double gravity=0,RigidBodyCrushResponse response=RigidBodyCrushResponse.StopPlatform)=>new()
    {RotationEnabled=true,ShapeKind=shape,GravityScale=gravity,CrushResponse=response,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Platform)};
    private static void Add(DynamicBodyWorld world,int id,Vector2D center,DynamicBodySettings settings,double angle=0)=>world.Add(new(new(PhysicalBodyKind.Dynamic,id),new(.5,.5),"Default",1),settings,center,angle:angle);
    private static void Step(DynamicBodyWorld w,MovingPlatformTrajectory p,double time,double gravity=0,double dt=1d/60)=>w.Advance(dt,gravity,Array.Empty<PhysicalBodySnapshot>(),null,new[]{p},time);
    private static void Separate(DynamicBodyState s,Aabb a)=>Assert.True(RotatedCollision.Query(s.Shape,RotatedShape.FromAabb(a)).Separation>=-1e-5);

    [Theory]
    [InlineData(-1d)] [InlineData(1d)]
    public void WallPushesFreeDiskWithoutBeingBlocked(double sign)
    {
        var w=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());
        var p=new MovingPlatformTrajectory(8001,Box(-.5,-1,.5,1),new(4*sign,0),2);
        Add(w,1,new(2*sign,0),Settings(RotatedShapeKind.Circle));
        for(int i=0;i<90;i++){Step(w,p,i/60d);Separate(w.Get(1),p.Evaluate((i+1)/60d).Bounds);}
        Assert.True(sign*w.Get(1).Bounds.Center.X>3.5);Assert.True(w.PlatformContacts>0);
    }
    [Theory]
    [InlineData(SpatialQueryMode.Reference)] [InlineData(SpatialQueryMode.Indexed)] [InlineData(SpatialQueryMode.Verify)]
    public void ElevatorCarriesBoxAcrossTurnAndReplaysDeterministically(SpatialQueryMode mode)
    {
        using var scope=SpatialQueryPolicy.Use(mode);
        var a=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());var b=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());
        var p=new MovingPlatformTrajectory(8002,Box(-2,0,2,.5),new(0,1),1);
        foreach(var w in new[]{a,b})Add(w,1,new(0,1),Settings(gravity:1));
        for(int i=0;i<240;i++)
        {
            foreach(var w in new[]{a,b}){Step(w,p,i/60d,-10);Separate(w.Get(1),p.Evaluate((i+1)/60d).Bounds);}
            Assert.Equal(a.Get(1),b.Get(1));
            Assert.InRange(a.Get(1).Shape.Bounds.Bottom-p.Evaluate((i+1)/60d).Bounds.Top,-1e-5,.2);
        }
        Assert.True(a.PlatformContacts>0);
    }
    [Fact]
    public void OffCenterMovingWallImpactSpinsBox()
    {
        var w=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());
        var p=new MovingPlatformTrajectory(8,Box(-1,.25,0,1),new(3,0),1);
        Add(w,1,new(.8,0),Settings());
        bool spin=false;
        for(int i=0;i<25;i++){Step(w,p,i/60d);spin|=Math.Abs(w.Get(1).Angular.Velocity)>.05;Separate(w.Get(1),p.Evaluate((i+1)/60d).Bounds);}
        Assert.True(spin);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void CompressionIsTransactionalAndPolicyCanDestroy(bool destroy)
    {
        var wall=new StaticAabbCollider(1,Box(3,-2,4,2));
        var w=new DynamicBodyWorld(new[]{wall},Materials());var p=new MovingPlatformTrajectory(8,Box(0,-2,1,2),new(2,0),1);
        Add(w,1,new(2.5,0),Settings(RotatedShapeKind.Circle,response:destroy?RigidBodyCrushResponse.Destroy:RigidBodyCrushResponse.StopPlatform));
        var before=w.Get(1);
        if(destroy){Step(w,p,0,dt:.6);Assert.Empty(w.Bodies);Assert.Equal(1L,w.DestroyedByPlatform);Assert.Equal(new[]{1},w.LastPlatformDestroyedBodyIds.ToArray());}
        else
        {
            var ex=Assert.Throws<PlatformPropCompressionException>(()=>Step(w,p,0,dt:.6));
            Assert.Equal(new[]{8},ex.PlatformIds.ToArray());Assert.Equal(new[]{1},ex.BodyIds.ToArray());
            Assert.Equal(before,w.Get(1));Assert.Equal(0L,w.Metrics.Steps);Assert.Equal(0L,w.PlatformContacts);
        }
    }
    [Fact]
    public void WorldRecoveryPausesAndRetreatsWithAngularCratePreserved()
    {
        var p=new MovingPlatformTrajectory(8,Box(0,-2,1,2),new(2,0),1);
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(10,.2,.1,.35));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(4,.4,.3)));
        var world=new WorldSession(new[]{new StaticAabbCollider(1,Box(3,-2,4,2))},new[]{p},motion,motion,jump,-20,fixedStepSeconds:1d/60);
        world.InstallDynamicBodies(Materials(),new[]{new WorldDynamicBodyFixtures.Fixture{Id=1,Material="Default",X=2.5,Y=0,Mass=1,GravityScale=0,ShapeKind=RotatedShapeKind.Circle,RotationEnabled=true,CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Platform}});
        var d=world.DynamicBodies!;world.ConfigurePlatformObstructionRecovery(8,.25);
        bool stopped=false,retreated=false;double stoppedX=0;
        for(int i=0;i<100;i++)
        {
            world.Step(Array.Empty<WorldPlayerCommand>());var sample=world.MovingPlatforms.Single();Separate(d.Get(1),sample.Bounds);
            if(!stopped&&world.IsPropObstructed(8)){stopped=true;stoppedX=sample.Bounds.Left;}
            if(stopped&&sample.Bounds.Left<stoppedX-.01)retreated=true;
        }
        Assert.True(stopped);Assert.True(retreated);Assert.Single(d.Bodies);Assert.True(world.PropPlatformRecoveryAttempts>0);
    }
    [Fact]
    public void PlatformMaskDisabledRemainsNonColliding()
    {
        var w=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());var p=new MovingPlatformTrajectory(8,Box(0,-1,1,1),new(3,0),1);
        Add(w,1,new(2,0),Settings() with {Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain)});
        var old=w.Get(1);Step(w,p,0,dt:.5);Assert.Equal(old,w.Get(1));Assert.Equal(0L,w.PlatformContacts);
    }
    [Fact]
    public void PlatformScalingBaseline()
    {
        var rows=new List<string>{"body_count,ticks,mean_ms,p95_ms,allocated_bytes_per_tick,platform_contact_points,substeps"};
        foreach(int count in new[]{8,32,64})
        {
            var w=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());
            var p=new MovingPlatformTrajectory(8,Box(-2,0,2*count+2,.5),new(0,1),1);
            for(int i=0;i<count;i++)Add(w,i+1,new(i*2,1),Settings(RotatedShapeKind.Circle,1));
            for(int i=0;i<10;i++)Step(w,p,i/60d,-10);
            var times=new double[120];long bytes=0,steps=0,contacts=w.PlatformContacts;
            for(int i=0;i<times.Length;i++)
            {
                long alloc=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();Step(w,p,(10+i)/60d,-10);
                times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;bytes+=GC.GetAllocatedBytesForCurrentThread()-alloc;steps+=w.LastAngularSubsteps;
            }
            Array.Sort(times);Assert.True(w.PlatformContacts>contacts);
            rows.Add(FormattableString.Invariant($"{count},{times.Length},{times.Average():F6},{times[113]:F6},{(double)bytes/times.Length:F3},{w.PlatformContacts-contacts},{steps}"));
        }
        string? target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR")??Environment.GetEnvironmentVariable("PS_PB01_REPORT_DIR");
        if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,"PB02D1_platform_scaling.csv"),rows);}
    }
}
