using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Performance;
using PlatformerSandbox.Gameplay.Abilities;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02FixedClockDashPerformanceTests
{
    private const double Dt=FixedTickScheduler.FixedStepSeconds;
    private static PhysicsMaterialCatalog Ice()=>new([new PhysicsMaterial("Default",0,0,0,1,0)]);
    [Theory]
    [InlineData(10)] [InlineData(15)] [InlineData(30)] [InlineData(60)]
    [InlineData(120)] [InlineData(144)] [InlineData(240)]
    public void EqualWallTimeProducesEqualFixedTickCount(int fps)
    {
        var scheduler=new FixedTickScheduler();long previous=0;
        for(int frame=1;frame<=fps*10;frame++)
        {
            long elapsed=(long)frame*TimeSpan.TicksPerSecond/fps;
            scheduler.BeginUpdate(TimeSpan.FromTicks(elapsed-previous));previous=elapsed;
            while(scheduler.TryConsumeTick()){}
        }
        Assert.Equal(600L,scheduler.TotalTicks);
        Assert.Equal(0d,scheduler.PendingMilliseconds);
        Assert.Equal(0d,scheduler.DiscardedMilliseconds);
        Assert.Equal(0L,scheduler.OverloadUpdates);
    }
    [Fact]
    public void LongStallHasBoundedCatchupAndExplicitDiscardedTime()
    {
        var scheduler=new FixedTickScheduler();scheduler.BeginUpdate(TimeSpan.FromSeconds(1));
        while(scheduler.TryConsumeTick()){}
        Assert.Equal(FixedTickScheduler.MaxTicksPerUpdate,scheduler.TicksThisUpdate);
        Assert.True(scheduler.HasDueTick);Assert.Equal(750d,scheduler.DiscardedMilliseconds,6);
        Assert.Equal(1L,scheduler.OverloadUpdates);
        scheduler.BeginUpdate(TimeSpan.Zero);while(scheduler.TryConsumeTick()){}
        Assert.Equal(15L,scheduler.TotalTicks);Assert.False(scheduler.HasDueTick);
        Assert.Equal(0d,scheduler.PendingMilliseconds);
    }
    [Fact]
    public void WorkBudgetYieldPreservesUnconsumedTicks()
    {
        var scheduler=new FixedTickScheduler();scheduler.BeginUpdate(TimeSpan.FromMilliseconds(100));
        Assert.True(scheduler.TryConsumeTick()); // Simulate a costly tick and yield to Draw.
        Assert.True(scheduler.HasDueTick);scheduler.BeginUpdate(TimeSpan.Zero);
        while(scheduler.TryConsumeTick()){}
        Assert.Equal(6L,scheduler.TotalTicks);Assert.Equal(0d,scheduler.DiscardedMilliseconds);
    }
    [Theory]
    [InlineData(-1)] [InlineData(1)]
    public void FastDiskAlongThinFloorDoesNotRequireTinyNormalSteps(int side)
    {
        var floor=new StaticAabbCollider(1,new Aabb(new(-100,-.02),new(100,0)));
        var w=new DynamicBodyWorld([floor],Ice());
        w.Add(new(new(PhysicalBodyKind.Dynamic,1),new(.5,.5),"Default",1),new DynamicBodySettings
        {RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,GravityScale=0,
         Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain)},new(0,.5),new(120*side,0),angularVelocity:1000);
        w.Advance(Dt,0);
        Assert.InRange(w.LastAngularSubsteps,4,5);
        Assert.Equal(2*side,w.Get(1).Bounds.Center.X,9);Assert.Equal(.5,w.Get(1).Bounds.Center.Y,9);
        Assert.Equal(120*side,w.Get(1).Velocity.X,9);
    }
    [Fact]
    public void ThinFloorStillStopsHighSpeedNormalImpact()
    {
        var floor=new StaticAabbCollider(1,new Aabb(new(-100,-.02),new(100,0)));
        var w=new DynamicBodyWorld([floor],Ice());
        w.Add(new(new(PhysicalBodyKind.Dynamic,1),new(.5,.5),"Default",1),new DynamicBodySettings
        {RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,GravityScale=0,
         Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain)},new(0,1),new(0,-100));
        w.Advance(Dt,0);
        Assert.True(w.LastAngularSubsteps>4);
        Assert.InRange(w.Get(1).Bounds.Bottom,-1e-5,1e-5);
        Assert.InRange(Math.Abs(w.Get(1).Velocity.Y),0,1e-6);
    }
    private static WorldSession World()
    {
        var floor=new StaticAabbCollider(1,new Aabb(new(-20,-2),new(20,0)));
        var wall=new StaticAabbCollider(2,new Aabb(new(1.5,0),new(2.5,4)));
        var distant=StaticAabbCollider.FromShape(3,RotatedShape.Circle(new(50,50),1));
        var platform=MovingPlatformTrajectory.ForShape(8,RotatedShape.Box(new(-10,3),new(2,.25)),new(1,2),2);
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var world=new WorldSession([floor,wall,distant],[platform],motion,motion,jump,-20,releaseConstraints:new JumpReleaseConstraints(.7));
        world.InstallDynamicBodies(Ice(),[new WorldDynamicBodyFixtures.Fixture{Id=1,Material="Default",X=1,Y=.5,Mass=1,
            RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,ShapeCharacterCoupling=true,
            CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Character},
            new WorldDynamicBodyFixtures.Fixture{Id=2,Material="Default",X=-5,Y=.5,Mass=1,VelocityX=-.5,
            RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,ShapeCharacterCoupling=true,
            CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Character}]);
        world.AddPlayer(1,new Aabb(new(-.35,0),new(.25,1.4)));return world;
    }
    private static void Tick(WorldSession w)
    {
        long tick=w.WorldTick;
        w.Step([new(1,HorizontalDirection.Right)],[],tick%60==0?
            [new CharacterAbilityRequest(1,CharacterAbilityId.Pulse,CharacterAbilityRequestKind.Activate)]:Array.Empty<CharacterAbilityRequest>());
        var p=RotatedShape.FromAabb(w.GetPlayer(1).Bounds);
        foreach(var body in w.DynamicBodies!.Bodies)
            Assert.True(RotatedCollision.Query(p,body.Shape).Separation>=-1e-7,$"Player/body penetration at {tick}");
    }
    [Theory]
    [InlineData(15)] [InlineData(30)] [InlineData(144)] [InlineData(0)]
    public void RenderCadenceDoesNotChangeWorldReplay(int fps)
    {
        var expected=World();for(int i=0;i<120;i++)Tick(expected);
        var actual=World();var scheduler=new FixedTickScheduler();
        long previous=0,end=2*TimeSpan.TicksPerSecond;int frame=0;
        while(previous<end)
        {
            frame++;
            long next=fps==0?Math.Min(end,previous+new long[]{70000,340000,120000,810000}[frame%4]):Math.Min(end,(long)frame*TimeSpan.TicksPerSecond/fps);
            scheduler.BeginUpdate(TimeSpan.FromTicks(next-previous));previous=next;
            while(scheduler.TryConsumeTick())Tick(actual);
        }
        Assert.Equal(120L,actual.WorldTick);Assert.Equal(expected.WorldTimeSeconds,actual.WorldTimeSeconds);
        Assert.Equal(expected.GetPlayer(1),actual.GetPlayer(1));
        Assert.Equal(expected.DynamicBodies!.Bodies.ToArray(),actual.DynamicBodies!.Bodies.ToArray());
        Assert.Equal(expected.MovingPlatforms.ToArray(),actual.MovingPlatforms.ToArray());
        Assert.Equal(expected.GetPlayerAbilities(1),actual.GetPlayerAbilities(1));
        Assert.Equal(0d,scheduler.DiscardedMilliseconds);
    }
    [Fact]
    public void RepeatedDashIntoPinnedDiskReportsFullWorldStepCost()
    {
        var w=World();var d=w.DynamicBodies!;var rows=new List<string>{"tick,world_ms,player_substeps,angular_substeps,projection_passes,constraint_visits,pushes,recovery_attempts"};
        int pushes=0,activeDashes=0;
        for(int i=0;i<300;i++)
        {
            long start=Stopwatch.GetTimestamp();Tick(w);double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            pushes+=d.LastSurfaceImpulsePushes;
            if(i%60==0&&w.GetPlayerAbilities(1).Pulse.IsActive)activeDashes++;
            Assert.InRange(w.GetPlayer(1).SurfaceSubsteps,1,64);
            Assert.InRange(d.LastAngularSubsteps,1,64);
            rows.Add(FormattableString.Invariant($"{w.WorldTick},{ms:F6},{w.GetPlayer(1).SurfaceSubsteps},{d.LastAngularSubsteps},{d.LastAngularProjectionPasses},{d.LastAngularVelocityConstraintVisits},{d.LastSurfaceImpulsePushes},{w.PropPlatformRecoveryAttempts}"));
        }
        Assert.True(pushes>0);Assert.Equal(5,activeDashes);
        var target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR");
        if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,"PB02_repeated_dash_world.csv"),rows);}
    }
}
