using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Spatial;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.Movement.Gyms;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Diagnostics;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02AngularMotionTests
{
    private static PhysicsMaterialCatalog Materials()=>new(new[]{new PhysicsMaterial("Default",.5,.4,0,1,0)});
    private static DynamicBodySettings Spin=>new(){RotationEnabled=true,GravityScale=0,Filter=new(BodyCollisionLayer.Dynamic,BodyCollisionLayer.None)};
    private static PhysicalBodyDefinition Def(int id=1,double mass=1)=>new(new(PhysicalBodyKind.Dynamic,id),new(1,.5),"Default",mass);
    private static DynamicBodyWorld World(bool coupled=false)
    {
        var w=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());
        if(coupled)w.Add(Def(99),new DynamicBodySettings{GravityScale=0,Filter=BodyCollisionFilter.DynamicSolid},new(100,100));
        return w;
    }
    [Fact]
    public void UniformBoxInertiaDependsOnSizeAndMass()
    {
        Assert.Equal(5d/12,AngularMotion.BoxInertia(1,new(1,.5)),12);
        Assert.Equal(20d/12,AngularMotion.BoxInertia(4,new(1,.5)),12);
        Assert.Equal(20d/12,AngularMotion.BoxInertia(1,new(2,1)),12);
        Assert.Throws<ArgumentOutOfRangeException>(()=>AngularMotion.BoxInertia(0,new(1,.5)));
        Assert.Throws<ArgumentOutOfRangeException>(()=>AngularMotion.BoxInertia(1,new(0,.5)));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TorqueAndImpulseCommitExactlyOnceInBothPaths(bool coupled)
    {
        var w=World(coupled);w.Add(Def(),Spin,new(0,0));double i=w.MomentOfInertia(1);
        w.ApplyTorque(1,4*i);w.ApplyAngularImpulse(1,i);
        w.Advance(.25,0);var a=w.Get(1);
        Assert.Equal(2,a.Angular.Velocity,12);Assert.Equal(.5,a.Angular.Angle,12);
        Assert.Equal(0,a.Angular.PendingTorque);Assert.Equal(0,a.Angular.PendingImpulse);
        Assert.Equal(Vector2D.Zero,a.Velocity);
        w.Advance(.25,0);Assert.Equal(1,w.Get(1).Angular.Angle,12);Assert.Equal(2,w.Get(1).Angular.Velocity,12);
    }
    [Theory]
    [InlineData(-1d)] [InlineData(1d)]
    public void CenterAndOffCenterImpulsesTransferLinearAndAngularMomentum(double sign)
    {
        var w=World();w.Add(Def(),Spin,new(0,0));w.Add(Def(2),Spin,new(10,0));
        w.ApplyImpulse(1,new(2*sign,0));w.ApplyImpulseAtOffset(2,new(2*sign,0),new(0,.5));
        w.Advance(.1,0);
        Assert.Equal(w.Get(1).Velocity,w.Get(2).Velocity);
        Assert.Equal(2*sign,w.Get(2).Velocity.X,12);
        Assert.Equal(0,w.Get(1).Angular.Velocity);
        Assert.Equal(-sign/w.MomentOfInertia(2),w.Get(2).Angular.Velocity,12);
    }
    [Fact]
    public void OffCenterSustainedForceIsConsumedOnceAndPureTorqueDoesNotTranslate()
    {
        var w=World();w.Add(Def(),Spin,new(0,0));w.ApplyForceAtOffset(1,new(4,0),new(0,.5));
        w.Advance(.25,0);Assert.Equal(1,w.Get(1).Velocity.X,12);Assert.Equal(-.5/w.MomentOfInertia(1),w.Get(1).Angular.Velocity,12);
        var previous=w.Get(1).Velocity;w.ApplyTorque(1,10);w.Advance(.25,0);Assert.Equal(previous,w.Get(1).Velocity);
        Assert.Equal(Vector2D.Zero,w.Get(1).PendingForce);
    }
    [Fact]
    public void HeavierBodySpinsLessAndDampingIsIndependentOfLinearDamping()
    {
        var w=World();w.Add(Def(),Spin,new(0,0));w.Add(Def(2,4),Spin,new(5,0));
        w.Add(Def(3),Spin with {AngularDamping=2},new(10,0));
        for(int id=1;id<=3;id++)w.ApplyAngularImpulse(id,1);
        w.Advance(.5,0);
        Assert.Equal(w.Get(1).Angular.Velocity/4,w.Get(2).Angular.Velocity,12);
        Assert.Equal(w.Get(1).Angular.Velocity*Math.Exp(-1),w.Get(3).Angular.Velocity,12);
        Assert.Equal(Vector2D.Zero,w.Get(3).Velocity);
    }
    [Fact]
    public void RotatedGeometryAndObservationAgree()
    {
        var w=World();w.Add(Def(),Spin,new(5,5),angle:Math.PI/2);
        var s=w.Get(1);var corner=s.Angular.TransformOffset(new(1,.5));
        Assert.Equal(-.5,corner.X,12);Assert.Equal(1,corner.Y,12);
        Assert.Equal(1,s.VisualBounds.Width,12);Assert.Equal(2,s.VisualBounds.Height,12);
        Assert.Equal(s.VisualBounds,s.Snapshot.Bounds);Assert.Equal(Math.PI/2,s.Snapshot.Angle,12);
        Assert.Equal(2,s.Bounds.Width,12); // PB01 collision proxy is not silently rotated.
    }
    [Fact]
    public void SolidRotationIsRejectedAndLockedBodiesAreUnchanged()
    {
        var w=World();w.Add(Def(),new DynamicBodySettings{GravityScale=0},new(0,0));var before=w.Get(1);
        Assert.Throws<ArgumentException>(()=>w.Add(Def(2),Spin with {Filter=BodyCollisionFilter.DynamicSolid},new(5,0)));
        Assert.Throws<ArgumentException>(()=>w.Configure(1,"Default",1,before.Settings with {RotationEnabled=true}));
        Assert.Throws<InvalidOperationException>(()=>w.ApplyAngularImpulse(1,1));
        Assert.Throws<ArgumentException>(()=>w.Add(Def(2),new(),new(5,0),angle:.5));
        w.Advance(.1,0);Assert.Equal(before,w.Get(1));
        w.Add(Def(2),Spin,new(5,0),angularVelocity:1);var rotating=w.Get(2);
        Assert.Throws<ArgumentException>(()=>w.Configure(2,"Default",1,Spin with {Filter=BodyCollisionFilter.DynamicSolid}));
        Assert.Equal(rotating,w.Get(2));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void InvalidAngularStepLeavesAllCommittedStateAndInputsIntact(bool coupled)
    {
        var w=World(coupled);w.Add(Def(),Spin,new(0,0),new(1,0));w.Add(Def(2),Spin,new(5,0));
        w.ApplyAngularImpulse(1,1);w.ApplyAngularImpulse(2,double.MaxValue);
        var before=w.Bodies.ToArray();var metrics=w.Metrics;
        Assert.Throws<ArgumentOutOfRangeException>(()=>w.Advance(.1,0));
        Assert.Equal(before,w.Bodies.ToArray());Assert.Equal(metrics,w.Metrics);
    }
    [Fact]
    public void PredictionDoesNotConsumeAngularInputsOrAdvancePose()
    {
        var w=World(true);w.Add(Def(),Spin,new(0,0));w.ApplyAngularImpulse(1,1);var before=w.Bodies.ToArray();
        w.PreviewSupportMotion(.1,0,Array.Empty<PhysicalBodySnapshot>(),Array.Empty<MovingPlatformTrajectory>(),0,new HashSet<PhysicalBodyPair>(),new[]{99});
        Assert.Equal(before,w.Bodies.ToArray());Assert.Equal(0L,w.Metrics.Steps);
        w.Advance(.1,0);Assert.Equal(1/w.MomentOfInertia(1),w.Get(1).Angular.Velocity,12);
    }
    [Theory]
    [InlineData(SpatialQueryMode.Reference)] [InlineData(SpatialQueryMode.Indexed)] [InlineData(SpatialQueryMode.Verify)]
    public void DeterministicAngularReplayPreservesLockedBodyBaseline(SpatialQueryMode mode)
    {
        using var scope=SpatialQueryPolicy.Use(mode);
        var a=World(true);var b=World(true);var baseline=World(true);
        foreach(var w in new[]{a,b})w.Add(Def(),Spin,new(0,0),angle:.3,angularVelocity:-1);
        int ticks=Environment.GetEnvironmentVariable("PS_PB01_TIER")=="full"?10000:600;
        for(int tick=0;tick<ticks;tick++)
        {
            foreach(var w in new[]{a,b}){if(tick%60==0)w.ApplyAngularImpulse(1,(tick%120==0?1:-1)*.1);w.Advance(1d/60,0);}
            baseline.Advance(1d/60,0);
            Assert.Equal(a.Bodies.ToArray(),b.Bodies.ToArray());Assert.Equal(baseline.Get(99),a.Get(99));
            Assert.InRange(a.Get(1).Angular.Angle,-Math.PI,Math.PI);
        }
    }
    private static string Root()
    {
        string? path=AppContext.BaseDirectory;
        while(path is not null&&!File.Exists(Path.Combine(path,"Content","Physics","DynamicBodies.json")))path=Directory.GetParent(path)?.FullName;
        return path??throw new DirectoryNotFoundException("PB02 authored content missing.");
    }
    [Theory]
    [InlineData(GameLevelIds.RotationLab)] [InlineData(GameLevelIds.EngineIntegrationLab)]
    public void AuthoredRotationFixturesAreDiscoverableAndAdvanceWithWorld(string level)
    {
        string root=Root();var content=LdtkContentCatalog.Discover(Path.Combine(root,"Content","Levels")).Prepare(new SceneDestination(level));
        var world=LdtkLevelGym.Create(content.Imported,MovementGymSession.PlayableAssistancePreset,SimulationFaultSensitivity.Strict,1,2027);
        var fixtures=WorldDynamicBodyFixtures.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","DynamicBodies.json")));
        var materials=PhysicsMaterialCatalog.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","Materials.json")));
        Assert.True(fixtures.TryInstall(world,level,materials));
        var d=world.DynamicBodies!;var spinning=d.Bodies.Where(b=>b.Settings.RotationEnabled&&!b.Settings.AngularContacts).ToArray();
        Assert.Equal(level==GameLevelIds.RotationLab?4:1,spinning.Length);
        Assert.All(spinning,b=>Assert.Equal(BodyCollisionLayer.None,b.Settings.Filter.Mask));
        var first=spinning[0];var neutral=new WorldPlayerCommand[]{new(1,HorizontalDirection.Neutral)};
        for(int tick=0;tick<60;tick++)world.Step(neutral);
        Assert.NotEqual(first.Angular.Angle,d.Get(first.Id.LocalId).Angular.Angle);
        Assert.Equal(first.Bounds,d.Get(first.Id.LocalId).Bounds);
        Assert.Equal(d.Get(first.Id.LocalId).Angular.Angle,WorldPhysicalBodyView.Capture(world).Bodies.Single(b=>b.Id==first.Id).Angle);
    }
    [Fact]
    public void RotationScalingBaseline()
    {
        var rows=new List<string>{"body_count,rotation_enabled,ticks,mean_ms,p95_ms,allocated_bytes_per_tick"};
        foreach(int count in new[]{8,32,64})foreach(bool enabled in new[]{false,true})
        {
            var w=World();for(int id=1;id<=count;id++)w.Add(Def(id),Spin with {RotationEnabled=enabled},new(id*4,0),angularVelocity:enabled?1:0);
            for(int tick=0;tick<60;tick++)w.Advance(1d/60,0);
            var times=new double[600];long allocated=0;
            for(int tick=0;tick<times.Length;tick++)
            {
                long bytes=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();w.Advance(1d/60,0);
                times[tick]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;allocated+=GC.GetAllocatedBytesForCurrentThread()-bytes;
            }
            Array.Sort(times);Assert.Equal(count,w.Bodies.Count);Assert.All(w.Bodies,b=>Assert.Equal(enabled?1d:0d,b.Angular.Velocity,12));
            rows.Add(FormattableString.Invariant($"{count},{enabled},{times.Length},{times.Average():F6},{times[569]:F6},{(double)allocated/times.Length:F3}"));
        }
        string? target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR")??Environment.GetEnvironmentVariable("PS_PB01_REPORT_DIR");
        if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,"PB02A_rotation_scaling.csv"),rows);}
    }
}
