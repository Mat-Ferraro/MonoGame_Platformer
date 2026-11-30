using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Physics;
using PlatformerSandbox.Foundation.Spatial;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.Movement.Gyms;
using PlatformerSandbox.Simulation.Diagnostics;
using PlatformerSandbox.Simulation.Motion.Profiles;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02AngularContactTests
{
    private static readonly StaticAabbCollider Floor=new(1,new(new(-100,-1),new(100,0)));
    private static PhysicsMaterialCatalog Materials()=>new(new[]{new PhysicsMaterial("Default",.6,.45,0,1,0),new PhysicsMaterial("Ice",0,0,0,1,0),new PhysicsMaterial("Rubber",.6,.45,.8,1,0)});
    private static DynamicBodySettings Settings(RotatedShapeKind kind=RotatedShapeKind.Box)=>new(){RotationEnabled=true,ShapeKind=kind,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic)};
    private static PhysicalBodyDefinition Def(int id=1,string material="Default",double mass=1)=>new(new(PhysicalBodyKind.Dynamic,id),new(.5,.5),material,mass);
    private static DynamicBodyWorld World(params StaticAabbCollider[] terrain)=>new(terrain,Materials());
    private static void Separate(DynamicBodyState a,RotatedShape b)=>Assert.True(RotatedCollision.Query(a.Shape,b).Separation>=-1e-5);
    [Fact]
    public void DiskInertiaAndPhysicalMasksAreExplicit()
    {
        var w=World(Floor);w.Add(Def(),Settings(RotatedShapeKind.Circle),new(0,1));
        Assert.Equal(.125,w.MomentOfInertia(1),12);
        Assert.False(DynamicBodyWorld.CharacterSolid(w.Get(1)));Assert.False(DynamicBodyWorld.PlatformSolid(w.Get(1)));
        Assert.False(w.Get(1).Settings.Filter.Allows(BodyCollisionFilter.DynamicSolid));
        Assert.Throws<ArgumentException>(()=>w.Configure(1,"Default",1,Settings() with {Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Character)}));
        Assert.Throws<ArgumentException>(()=>w.Add(Def(2),Settings(),new(0,1)));
    }
    [Theory]
    [InlineData(-1d)] [InlineData(1d)]
    public void SlidingDiskAcquiresRollingSpin(double sign)
    {
        var w=World(Floor);w.Add(Def(),Settings(RotatedShapeKind.Circle),new(0,.5),new(4*sign,0));
        for(int i=0;i<120;i++){w.Advance(1d/60,-10);Separate(w.Get(1),RotatedShape.FromAabb(Floor.Bounds));}
        var s=w.Get(1);Assert.True(sign*s.Velocity.X>1);Assert.True(sign*s.Angular.Velocity<0);
        Assert.InRange(Math.Abs(s.Velocity.X+s.Angular.Velocity*.5),0,1e-4);
    }
    [Fact]
    public void FrictionlessDiskDoesNotAcquireSpin()
    {
        var w=World(Floor);w.Add(Def(1,"Ice"),Settings(RotatedShapeKind.Circle),new(0,.5),new(4,0));
        for(int i=0;i<120;i++)w.Advance(1d/60,-10);
        Assert.Equal(4,w.Get(1).Velocity.X,10);Assert.Equal(0,w.Get(1).Angular.Velocity,10);
    }
    [Fact]
    public void OffCenterBoxImpactGeneratesRotationAndPreservesMomentum()
    {
        var w=World();var settings=Settings() with {GravityScale=0};
        w.Add(Def(1,"Ice"),settings,new(-2,.65),new(5,0));w.Add(Def(2,"Ice"),settings,new(0,0));
        for(int i=0;i<30;i++){w.Advance(1d/60,0);Separate(w.Get(1),w.Get(2).Shape);}
        Assert.True(Math.Abs(w.Get(2).Angular.Velocity)>.01);
        Assert.Equal(5,w.Get(1).Velocity.X+w.Get(2).Velocity.X,9);
        Assert.Equal(0,w.Get(1).Velocity.Y+w.Get(2).Velocity.Y,9);
    }
    [Fact]
    public void FlatBoxSettlesAndDoesNotGeneratePersistentSpin()
    {
        var w=World(Floor);w.Add(Def(),Settings(),new(0,2));
        for(int i=0;i<240;i++){w.Advance(1d/60,-10);Separate(w.Get(1),RotatedShape.FromAabb(Floor.Bounds));}
        var s=w.Get(1);Assert.InRange(Math.Abs(s.Angular.Velocity),0,.02);Assert.InRange(Math.Abs(s.Velocity.Y),0,.02);
        Assert.InRange(s.Shape.Bounds.Bottom,-1e-5,.02);
    }
    [Theory]
    [InlineData(-1d)] [InlineData(1d)]
    public void BoxFiveSettlesExactlyAfterAngularImpulseAndCanWake(double sign)
    {
        var w=World(Floor);
        // Same dimensions, mass, initial tilt and angular damping as Rotation Lab #5.
        var def=new PhysicalBodyDefinition(new(PhysicalBodyKind.Dynamic,5),new(.65,.45),"Default",1);
        w.Add(def,Settings() with {AngularDamping=.15},new(8,2),angle:.35);
        for(int i=0;i<600;i++)w.Advance(1d/60,-10);
        w.ApplyAngularImpulse(5,sign);
        w.Advance(1d/60,-10);
        Assert.True(Math.Abs(w.Get(5).Angular.Velocity)>.02);
        for(int i=0;i<900;i++){w.Advance(1d/60,-10);Separate(w.Get(5),RotatedShape.FromAabb(Floor.Bounds));}
        var rest=w.Get(5);
        Assert.Equal(Vector2D.Zero,rest.Velocity);
        Assert.Equal(0d,rest.Angular.Velocity);
        Assert.Equal(0d,Math.IEEERemainder(rest.Angular.Angle,Math.PI/2),12);
        for(int i=0;i<600;i++)
        {
            w.Advance(1d/60,-10);
            Assert.Equal(rest.Angular,w.Get(5).Angular);
            Assert.Equal(rest.Velocity,w.Get(5).Velocity);
            Assert.Equal(rest.Bounds, w.Get(5).Bounds);
        }
        w.ApplyImpulseAtOffset(5,new(5,0),new(0,.4));
        w.Advance(1d/60,-10);
        Assert.NotEqual(rest.Bounds,w.Get(5).Bounds);
        Assert.True(Math.Abs(w.Get(5).Angular.Velocity)>.02);
    }
    [Fact]
    public void TinyAirborneSpinAndFrictionlessSlidingRemainPhysical()
    {
        var w=World(Floor);
        w.Add(Def(1),Settings(),new(0,5),angularVelocity:.001);
        w.Add(Def(2,"Ice"),Settings(),new(5,.5),new(.01,0));
        w.Advance(1d/60,-10);
        Assert.Equal(.001,w.Get(1).Angular.Velocity,12);
        Assert.Equal(.001/60,w.Get(1).Angular.Angle,12);
        Assert.Equal(.01,w.Get(2).Velocity.X,10);
        Assert.True(w.Get(2).Bounds.Center.X>5);
    }
    [Fact]
    public void SettledBoxRespondsToAnotherAngularBody()
    {
        var w=World(Floor);
        w.Add(Def(),Settings(),new(0,.5));
        for(int i=0;i<120;i++)w.Advance(1d/60,-10);
        var rest=w.Get(1);
        Assert.Equal(Vector2D.Zero,rest.Velocity);
        w.Add(Def(2),Settings(RotatedShapeKind.Circle) with {GravityScale=0},new(-2,.7),new(6,0));
        bool moved=false;
        for(int i=0;i<40;i++)
        {
            w.Advance(1d/60,-10);
            moved|=Math.Abs(w.Get(1).Bounds.Center.X-rest.Bounds.Center.X)>.001;
            Separate(w.Get(1),w.Get(2).Shape);
        }
        Assert.True(moved);
    }
    [Fact]
    public void ThreeBoxStackRemainsSeparatedAndSupported()
    {
        var w=World(Floor);for(int i=1;i<=3;i++)w.Add(Def(i),Settings(),new(0,i-.5));
        for(int tick=0;tick<240;tick++)
        {
            w.Advance(1d/60,-10);
            for(int i=1;i<=3;i++){Separate(w.Get(i),RotatedShape.FromAabb(Floor.Bounds));for(int j=i+1;j<=3;j++)Separate(w.Get(i),w.Get(j).Shape);}
        }
        Assert.InRange(w.Get(3).Bounds.Center.Y,2.3,2.7);
    }
    [Fact]
    public void RestitutionProducesUpwardRebound()
    {
        var w=World(Floor);w.Add(Def(1,"Rubber"),Settings(RotatedShapeKind.Circle),new(0,2),new(0,-5));
        bool rebound=false;for(int i=0;i<60;i++){w.Advance(1d/60,-10);rebound|=w.Get(1).Velocity.Y>1;}
        Assert.True(rebound);
    }
    [Fact]
    public void FailureIsTransactionalAcrossBothLanes()
    {
        var w=World();w.Add(Def(),Settings(),new(0,0));w.Add(Def(2),new(){GravityScale=0},new(10,0));
        w.ApplyImpulse(2,new(1,0));w.ApplyAngularImpulse(1,1e7);var before=w.Bodies.ToArray();var metrics=w.Metrics;
        Assert.Throws<InvalidOperationException>(()=>w.Advance(1d/60,0));
        Assert.Equal(before,w.Bodies.ToArray());Assert.Equal(metrics,w.Metrics);Assert.Equal(0L,w.AngularContacts);
    }
    [Theory]
    [InlineData(SpatialQueryMode.Reference)] [InlineData(SpatialQueryMode.Indexed)] [InlineData(SpatialQueryMode.Verify)]
    public void ReplayAndLegacyLaneRemainDeterministic(SpatialQueryMode mode)
    {
        using var scope=SpatialQueryPolicy.Use(mode);
        var a=World(Floor);var b=World(Floor);var baseline=World(Floor);
        foreach(var w in new[]{a,b,baseline})w.Add(Def(99),new(),new(20,.5));
        foreach(var w in new[]{a,b}){w.Add(Def(),Settings(),new(0,2),angle:.3);w.Add(Def(2),Settings(RotatedShapeKind.Circle),new(3,.5),new(-1,0));}
        int ticks=Environment.GetEnvironmentVariable("PS_PB01_TIER")=="full"?3000:600;
        for(int i=0;i<ticks;i++)
        {
            foreach(var w in new[]{a,b,baseline})w.Advance(1d/60,-10);
            Assert.Equal(a.Bodies.ToArray(),b.Bodies.ToArray());Assert.Equal(baseline.Get(99),a.Get(99));
            Separate(a.Get(1),a.Get(2).Shape);
        }
        Assert.True(a.AngularContacts>0);
    }
    [Theory]
    [InlineData(GameLevelIds.RotationLab,12)] [InlineData(GameLevelIds.EngineIntegrationLab,6)]
    public void AuthoredAngularStationsAdvanceAndRemainSeparated(string level,int count)
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!File.Exists(Path.Combine(root,"Content","Physics","DynamicBodies.json")))root=Directory.GetParent(root)?.FullName;
        if(root is null)throw new DirectoryNotFoundException("PB02 fixture content missing.");
        var content=LdtkContentCatalog.Discover(Path.Combine(root,"Content","Levels")).Prepare(new SceneDestination(level));
        var world=LdtkLevelGym.Create(content.Imported,MovementGymSession.PlayableAssistancePreset,SimulationFaultSensitivity.Strict,1,2027);
        var fixtures=WorldDynamicBodyFixtures.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","DynamicBodies.json")));
        var materials=PhysicsMaterialCatalog.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","Materials.json")));
        Assert.True(fixtures.TryInstall(world,level,materials));var d=world.DynamicBodies!;
        Assert.Equal(count,d.Bodies.Count(b=>b.Settings.AngularContacts));
        for(int i=0;i<240;i++)
        {
            world.Step(new WorldPlayerCommand[]{new(1,HorizontalDirection.Neutral)});
            var bodies=d.Bodies.Where(b=>b.Settings.AngularContacts).ToArray();
            for(int a=0;a<bodies.Length;a++)
            {
                foreach(var terrain in world.StaticColliders)Separate(bodies[a],RotatedShape.FromAabb(terrain.Bounds));
                if(DynamicBodyWorld.PlatformSolid(bodies[a]))foreach(var platform in world.MovingPlatforms)Separate(bodies[a],RotatedShape.FromAabb(platform.Bounds));
                for(int b=a+1;b<bodies.Length;b++)Separate(bodies[a],bodies[b].Shape);
            }
        }
        Assert.True(d.AngularContacts>0);
    }
    [Fact]
    public void ContactScalingBaseline()
    {
        var rows=new List<string>{"body_count,ticks,mean_ms,p95_ms,allocated_bytes_per_tick,contact_points,substeps"};
        foreach(int count in new[]{8,32,64})
        {
            var w=World(Floor);for(int i=1;i<=count;i++)w.Add(Def(i),Settings(RotatedShapeKind.Circle),new(i*1.5-50,.5));
            for(int i=0;i<10;i++)w.Advance(1d/60,-10);
            var times=new double[120];long bytes=0,steps=0,contacts=w.AngularContacts;
            for(int i=0;i<times.Length;i++)
            {
                long startBytes=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();w.Advance(1d/60,-10);
                times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;bytes+=GC.GetAllocatedBytesForCurrentThread()-startBytes;steps+=w.LastAngularSubsteps;
            }
            Array.Sort(times);Assert.True(w.AngularContacts>contacts);
            rows.Add(FormattableString.Invariant($"{count},{times.Length},{times.Average():F6},{times[113]:F6},{(double)bytes/times.Length:F3},{w.AngularContacts-contacts},{steps}"));
        }
        string? target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR")??Environment.GetEnvironmentVariable("PS_PB01_REPORT_DIR");
        if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,"PB02C_contact_scaling.csv"),rows);}
    }
}
