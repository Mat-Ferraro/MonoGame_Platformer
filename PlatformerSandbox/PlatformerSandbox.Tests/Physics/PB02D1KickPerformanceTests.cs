using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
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

public sealed class PB02D1KickPerformanceTests
{
    private static Aabb Box(double l,double b,double r,double t)=>new(new(l,b),new(r,t));
    private static StaticAabbCollider Floor()=>new(1,Box(-100,-1,100,0));
    private static PhysicsMaterialCatalog Ice()=>new(new[]{new PhysicsMaterial("Default",0,0,0,1,0)});
    private static DynamicBodySettings Disk()=>new(){RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,
        GravityScale=0,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Platform)};
    private static void Add(DynamicBodyWorld world,double spin=0,double speed=0)=>world.Add(new(new(PhysicalBodyKind.Dynamic,13),new(.5,.5),"Default",1),Disk(),new(0,.5),new(speed,0),angularVelocity:spin);
    private const double Dt=1d/60;
    [Theory]
    [InlineData(-1000d)] [InlineData(1000d)]
    public void DiskSpinDoesNotIncreaseGeometrySubsteps(double spin)
    {
        var a=new DynamicBodyWorld(new[]{Floor()},Ice());var b=new DynamicBodyWorld(new[]{Floor()},Ice());
        Add(a);Add(b,spin);
        a.Advance(Dt,0);b.Advance(Dt,0);
        Assert.Equal(a.LastAngularSubsteps,b.LastAngularSubsteps);
        Assert.InRange(b.LastAngularSubsteps,4,5);
        Assert.Equal(a.Get(13).Bounds,b.Get(13).Bounds);
        Assert.Equal(spin,b.Get(13).Angular.Velocity,10);
        Assert.Equal(AngularMotion.Normalize(spin*Dt),b.Get(13).Angular.Angle,10);
    }
    [Fact]
    public void DistantThinPlatformDoesNotThrottleFastDisk()
    {
        var a=new DynamicBodyWorld(new[]{Floor()},Ice());var b=new DynamicBodyWorld(new[]{Floor()},Ice());
        Add(a,speed:25);Add(b,speed:25);
        var far=new MovingPlatformTrajectory(8003,Box(50,10,52,10.02),new(0,1),1);
        a.Advance(Dt,0);b.Advance(Dt,0,Array.Empty<PhysicalBodySnapshot>(),null,new[]{far},0);
        Assert.Equal(a.LastAngularSubsteps,b.LastAngularSubsteps);
        Assert.InRange(b.LastAngularSubsteps,4,12);
        Assert.Equal(a.Get(13),b.Get(13));
    }
    [Fact]
    public void NearbyThinWallStillLimitsHighSpeedTranslation()
    {
        var wall=new StaticAabbCollider(2,Box(.9,-2,1,2));
        var w=new DynamicBodyWorld(new[]{Floor(),wall},Ice());Add(w,speed:120);
        w.Advance(Dt,0);
        var s=w.Get(13);
        Assert.True(RotatedCollision.Query(s.Shape,RotatedShape.FromAabb(wall.Bounds)).Separation>=-1e-5);
        Assert.InRange(s.Bounds.Center.X,.39,.40001);
        Assert.True(w.LastAngularSubsteps>4);
    }
    [Theory]
    [InlineData(-1d)] [InlineData(1d)]
    public void RepeatedKicksInAuthoredRotationLab(double sign)
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!File.Exists(Path.Combine(root,"Content","Physics","DynamicBodies.json")))root=Directory.GetParent(root)?.FullName;
        if(root is null)throw new DirectoryNotFoundException("PB02 fixture content missing.");
        var content=LdtkContentCatalog.Discover(Path.Combine(root,"Content","Levels")).Prepare(new SceneDestination(GameLevelIds.RotationLab));
        var world=LdtkLevelGym.Create(content.Imported,MovementGymSession.PlayableAssistancePreset,SimulationFaultSensitivity.Strict,1,2027);
        var fixtures=WorldDynamicBodyFixtures.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","DynamicBodies.json")));
        var materials=PhysicsMaterialCatalog.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","Materials.json")));
        Assert.True(fixtures.TryInstall(world,GameLevelIds.RotationLab,materials));
        var d=world.DynamicBodies!;world.ConfigurePlatformObstructionRecovery(8003,.25);
        const int ticks=360;var times=new double[ticks];int peakSteps=0;long peakProjection=0;double maxSpeed=0;
        var neutral=new WorldPlayerCommand[]{new(1,HorizontalDirection.Neutral)};
        for(int i=0;i<ticks;i++)
        {
            // Five rapid UI-equivalent kicks, not an artificial velocity clamp.
            if(i>=24&&i<=32&&i%2==0)d.ApplyImpulse(13,new(5*sign,0));
            long start=Stopwatch.GetTimestamp();world.Step(neutral);times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            peakSteps=Math.Max(peakSteps,d.LastAngularSubsteps);peakProjection=Math.Max(peakProjection,d.LastAngularProjectionPasses);
            var s=d.Get(13);maxSpeed=Math.Max(maxSpeed,Math.Abs(s.Velocity.X));
            foreach(var body in d.Bodies.Where(b=>b.Settings.AngularContacts))
            {
                foreach(var terrain in world.StaticColliders)if(body.Settings.Filter.Allows(BodyCollisionFilter.Terrain))
                    Assert.True(RotatedCollision.Query(body.Shape,RotatedShape.FromAabb(terrain.Bounds)).Separation>=-1e-5,$"tick {i}, body {body.Id.LocalId}, terrain {terrain.Id}");
                if(DynamicBodyWorld.PlatformSolid(body))foreach(var platform in world.MovingPlatforms)
                    Assert.True(RotatedCollision.Query(body.Shape,RotatedShape.FromAabb(platform.Bounds)).Separation>=-1e-5,$"tick {i}, body {body.Id.LocalId}, platform {platform.PlatformId}");
                foreach(var other in d.Bodies.Where(b=>b.Id.LocalId>body.Id.LocalId&&body.Settings.Filter.Allows(b.Settings.Filter)))
                    Assert.True(RotatedCollision.Query(body.Shape,other.Shape).Separation>=-1e-5,$"tick {i}, bodies {body.Id.LocalId}/{other.Id.LocalId}");
            }
        }
        Assert.True(maxSpeed>4);Assert.True(peakSteps>0);
        Array.Sort(times);
        string? target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR")??Environment.GetEnvironmentVariable("PS_PB01_REPORT_DIR");
        if(!string.IsNullOrWhiteSpace(target))
        {
            Directory.CreateDirectory(target);
            File.WriteAllLines(Path.Combine(target,sign<0?"PB02D1_kicks_left.csv":"PB02D1_kicks_right.csv"),new[]{
                "ticks,mean_world_ms,p95_world_ms,max_world_ms,peak_committed_substeps,peak_committed_projection_passes,peak_disk_x_speed,platform_stops,recovery_attempts",
                FormattableString.Invariant($"{ticks},{times.Average():F6},{times[(int)Math.Ceiling(.95*ticks)-1]:F6},{times[^1]:F6},{peakSteps},{peakProjection},{maxSpeed:F6},{world.PropPlatformStops},{world.PropPlatformRecoveryAttempts}")});
        }
    }
}
