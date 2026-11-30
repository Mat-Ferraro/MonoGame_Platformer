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
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02D2MixedBodyTests
{
    private static Aabb Box(double l,double b,double r,double t)=>new(new(l,b),new(r,t));
    private static readonly StaticAabbCollider Floor=new(1,Box(-100,-1,100,0));
    private static PhysicsMaterialCatalog Materials()=>new(new[]{new PhysicsMaterial("Default",.6,.45,0,1,0),new PhysicsMaterial("Ice",0,0,0,1,0)});
    private static DynamicBodySettings Mixed(bool rotate=false,RotatedShapeKind kind=RotatedShapeKind.Box,double gravity=0)=>new()
    {RotationEnabled=rotate,ShapeKind=kind,GravityScale=gravity,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Platform)};
    private static PhysicalBodyDefinition Def(int id,string material="Ice",double mass=1)=>new(new(PhysicalBodyKind.Dynamic,id),new(.5,.5),material,mass);
    private static DynamicBodyWorld World(params StaticAabbCollider[] terrain)=>new(terrain,Materials());
    private static void Separate(DynamicBodyState a,RotatedShape b)=>Assert.True(RotatedCollision.Query(a.Shape,b).Separation>=-1e-5);
    private static void Locked(DynamicBodyState body){Assert.False(body.Settings.RotationEnabled);Assert.Equal(default(AngularMotion),body.Angular);}
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void MixedCenterImpactTransfersLinearMomentumBothWays(bool rotatingStriker)
    {
        var w=World();w.Add(Def(1),Mixed(rotatingStriker,rotatingStriker?RotatedShapeKind.Circle:RotatedShapeKind.Box),new(-2,0),new(5,0));
        w.Add(Def(2),Mixed(!rotatingStriker,!rotatingStriker?RotatedShapeKind.Circle:RotatedShapeKind.Box),new(0,0));
        long mixed=0;
        for(int i=0;i<45;i++){w.Advance(1d/60,0);mixed+=w.LastMixedContactPoints;Separate(w.Get(1),w.Get(2).Shape);Locked(w.Get(rotatingStriker?2:1));}
        Assert.True(mixed>0);Assert.Equal(2.5,w.Get(1).Velocity.X,8);Assert.Equal(2.5,w.Get(2).Velocity.X,8);
        Assert.Equal(5,w.Get(1).Velocity.X+w.Get(2).Velocity.X,8);
        Assert.Equal(0,w.Get(rotatingStriker?1:2).Angular.Velocity,8);
    }
    [Fact]
    public void OffCenterLockedCrateImpactSpinsOnlyRotatingBody()
    {
        var w=World();w.Add(Def(1),Mixed(),new(-2,.65),new(5,0));w.Add(Def(2),Mixed(true),new(0,0));
        bool spin=false;
        for(int i=0;i<30;i++){w.Advance(1d/60,0);Locked(w.Get(1));Separate(w.Get(1),w.Get(2).Shape);spin|=Math.Abs(w.Get(2).Angular.Velocity)>.01;}
        Assert.True(spin);Assert.Equal(5,w.Get(1).Velocity.X+w.Get(2).Velocity.X,8);Assert.Equal(0,w.Get(1).Velocity.Y+w.Get(2).Velocity.Y,8);
    }
    [Fact]
    public void MixedStackSupportsRotatingBoxOnLockedCrate()
    {
        var w=World(Floor);w.Add(Def(1,"Default"),Mixed(gravity:1),new(0,.5));w.Add(Def(2,"Default"),Mixed(true,gravity:1),new(0,1.5));
        for(int i=0;i<180;i++){w.Advance(1d/60,-10);Locked(w.Get(1));Separate(w.Get(1),w.Get(2).Shape);Separate(w.Get(1),RotatedShape.FromAabb(Floor.Bounds));Separate(w.Get(2),RotatedShape.FromAabb(Floor.Bounds));}
        Assert.InRange(w.Get(1).Bounds.Center.Y,.499,.501);Assert.InRange(w.Get(2).Bounds.Center.Y,1.48,1.52);
        Assert.InRange(Math.Abs(w.Get(2).Angular.Velocity),0,.05);Assert.InRange(Math.Abs(w.Get(2).Angular.Angle),0,.05);
    }
    [Fact]
    public void PlatformPushesFreeMixedChainWithoutStopping()
    {
        var w=World();var p=new MovingPlatformTrajectory(8,Box(0,-2,1,2),new(3,0),2);
        w.Add(Def(1),Mixed(true,RotatedShapeKind.Circle),new(2,0));w.Add(Def(2),Mixed(),new(3,0));w.Add(Def(3),Mixed(),new(4,0));
        for(int i=0;i<90;i++)
        {
            w.Advance(1d/60,0,Array.Empty<PhysicalBodySnapshot>(),null,new[]{p},i/60d);
            var bodies=w.Bodies;
            for(int a=0;a<bodies.Count;a++)
            {
                Separate(bodies[a],RotatedShape.FromAabb(p.Evaluate((i+1)/60d).Bounds));
                for(int b=a+1;b<bodies.Count;b++)Separate(bodies[a],bodies[b].Shape);
            }
            Locked(w.Get(2));Locked(w.Get(3));
        }
        Assert.True(w.Get(3).Bounds.Center.X>5);Assert.True(w.PlatformContacts>0);Assert.Equal(0L,w.DestroyedByPlatform);
    }
    [Fact]
    public void MixedChainUsesExistingWorldRetreatPolicy()
    {
        var p=new MovingPlatformTrajectory(8,Box(0,-2,1,2),new(2,0),1);
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(10,.2,.1,.35));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(4,.4,.3)));
        var world=new WorldSession(new[]{new StaticAabbCollider(1,Box(4,-2,5,2))},new[]{p},motion,motion,jump,-20,fixedStepSeconds:1d/60);
        var mask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Platform;
        world.InstallDynamicBodies(Materials(),new[]{
            new WorldDynamicBodyFixtures.Fixture{Id=1,Material="Ice",X=2.5,Y=0,Mass=1,GravityScale=0,ShapeKind=RotatedShapeKind.Circle,RotationEnabled=true,CollisionMask=mask},
            new WorldDynamicBodyFixtures.Fixture{Id=2,Material="Ice",X=3.5,Y=0,Mass=1,GravityScale=0,UseAngularContacts=true,CollisionMask=mask}});
        world.ConfigurePlatformObstructionRecovery(8,.25);bool stopped=false,retreated=false;double stopX=0;var d=world.DynamicBodies!;
        for(int i=0;i<120;i++)
        {
            world.Step(Array.Empty<WorldPlayerCommand>());var sample=world.MovingPlatforms.Single();
            Separate(d.Get(1),RotatedShape.FromAabb(sample.Bounds));Separate(d.Get(1),d.Get(2).Shape);Locked(d.Get(2));
            if(!stopped&&world.IsPropObstructed(8)){stopped=true;stopX=sample.Bounds.Left;}
            if(stopped&&sample.Bounds.Left<stopX-.01)retreated=true;
        }
        Assert.True(stopped);Assert.True(retreated);Assert.Equal(2,d.Bodies.Count);Assert.True(world.PropPlatformRecoveryAttempts>0);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void MixedCompressionRespectsStopPrecedenceAndTransactionalDestroy(bool allDestroy)
    {
        var w=World(new StaticAabbCollider(1,Box(3,-2,4,2)));
        var p=new MovingPlatformTrajectory(8,Box(0,-2,1,2),new(2,0),1);
        w.Add(Def(1),Mixed(true,RotatedShapeKind.Circle) with {CrushResponse=RigidBodyCrushResponse.Destroy},new(1.5,0));
        w.Add(Def(2),Mixed() with {CrushResponse=allDestroy?RigidBodyCrushResponse.Destroy:RigidBodyCrushResponse.StopPlatform},new(2.5,0));
        var before=w.Bodies.ToArray();
        void Step()=>w.Advance(.1,0,Array.Empty<PhysicalBodySnapshot>(),null,new[]{p},0);
        if(allDestroy)
        {
            Step();Assert.Equal(new[]{1},w.LastPlatformDestroyedBodyIds.ToArray());Assert.Single(w.Bodies);Locked(w.Get(2));Assert.Equal(1L,w.DestroyedByPlatform);
        }
        else
        {
            var ex=Assert.Throws<PlatformPropCompressionException>(Step);
            Assert.Equal(new[]{8},ex.PlatformIds.ToArray());Assert.Equal(new[]{1,2},ex.BodyIds.ToArray());
            Assert.Equal(before,w.Bodies.ToArray());Assert.Equal(0L,w.Metrics.Steps);Assert.Equal(0L,w.DestroyedByPlatform);Assert.Equal(0L,w.LastMixedContactPoints);
        }
    }
    [Fact]
    public void MixedPairExclusionAndMigrationValidateActualGeometry()
    {
        var w=World();w.Add(Def(1),Mixed(true,RotatedShapeKind.Circle),new(0,0));
        var legacy=new DynamicBodySettings{GravityScale=0,Filter=BodyCollisionFilter.DynamicCharacterSolid};
        w.Add(Def(2),legacy,new(.75,0)); // explicitly separate lanes, even if bounds overlap
        Assert.Throws<ArgumentException>(()=>w.Configure(2,"Ice",1,Mixed()));
        Assert.Equal(legacy,w.Get(2).Settings);
        w.SetBodyPairExcluded(1,2,true);w.Configure(2,"Ice",1,Mixed());
        Assert.Throws<InvalidOperationException>(()=>w.SetBodyPairExcluded(1,2,false));
        Assert.Throws<ArgumentException>(()=>w.Configure(2,"Ice",1,Mixed(kind:RotatedShapeKind.Circle)));
        Assert.Throws<ArgumentException>(()=>w.Configure(2,"Ice",1,Mixed(true) with {Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Character)}));
        Assert.Throws<InvalidOperationException>(()=>w.ApplyAngularImpulse(2,1));
        w.ApplyImpulse(2,new(5,0));w.Advance(.1,0);Locked(w.Get(2));w.SetBodyPairExcluded(1,2,false);
        Assert.Equal(0L,w.LastMixedContactPoints);
    }
    [Theory]
    [InlineData(SpatialQueryMode.Reference)] [InlineData(SpatialQueryMode.Indexed)] [InlineData(SpatialQueryMode.Verify)]
    public void MixedReplayIsRegistrationOrderIndependentAndLegacyUnaffected(SpatialQueryMode mode)
    {
        using var scope=SpatialQueryPolicy.Use(mode);
        var a=World(Floor);var b=World(Floor);var legacy=World(Floor);
        var old=new DynamicBodySettings{Filter=BodyCollisionFilter.DynamicSolid};
        foreach(var w in new[]{a,b,legacy})w.Add(Def(99,"Default"),old,new(0,4),new(2,0));
        void Add(DynamicBodyWorld w,int id)
        {
            if(id==1)w.Add(Def(id,"Default"),Mixed(true,RotatedShapeKind.Circle,1),new(0,.5),new(3,0));
            else w.Add(Def(id,"Default"),Mixed(gravity:1),new(2,.5));
        }
        Add(a,1);Add(a,2);Add(b,2);Add(b,1);
        long hits=0;for(int i=0;i<240;i++)
        {
            foreach(var w in new[]{a,b,legacy})w.Advance(1d/60,-10);
            Assert.Equal(a.Bodies.ToArray(),b.Bodies.ToArray());Assert.Equal(legacy.Get(99),a.Get(99));
            Locked(a.Get(2));Separate(a.Get(1),a.Get(2).Shape);hits+=a.LastMixedContactPoints;
        }
        Assert.True(hits>0);
    }
    [Theory]
    [InlineData(GameLevelIds.RotationLab,14,15)] [InlineData(GameLevelIds.EngineIntegrationLab,20,19)]
    public void AuthoredMixedStationHasRealContacts(string level,int disk,int crate)
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!File.Exists(Path.Combine(root,"Content","Physics","DynamicBodies.json")))root=Directory.GetParent(root)?.FullName;
        if(root is null)throw new DirectoryNotFoundException("PB02 fixture content missing.");
        var content=LdtkContentCatalog.Discover(Path.Combine(root,"Content","Levels")).Prepare(new SceneDestination(level));
        var world=LdtkLevelGym.Create(content.Imported,MovementGymSession.PlayableAssistancePreset,SimulationFaultSensitivity.Strict,1,2027);
        var fixtures=WorldDynamicBodyFixtures.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","DynamicBodies.json")));
        var materials=PhysicsMaterialCatalog.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","Materials.json")));
        Assert.True(fixtures.TryInstall(world,level,materials));var d=world.DynamicBodies!;
        var initial=d.Get(crate);Assert.True(initial.Settings.AngularContacts);Locked(initial);Assert.True(DynamicBodyWorld.CharacterSolid(initial));
        long hits=0;for(int i=0;i<240;i++)
        {
            world.Step(new WorldPlayerCommand[]{new(1,HorizontalDirection.Neutral)});hits+=d.LastMixedContactPoints;
            Separate(d.Get(disk),d.Get(crate).Shape);Locked(d.Get(crate));
        }
        Assert.True(hits>0);Assert.NotEqual(initial.Bounds.Center.X,d.Get(crate).Bounds.Center.X);
    }
    [Fact]
    public void MixedScalingBaseline()
    {
        var rows=new List<string>{"body_count,ticks,mean_ms,p95_ms,allocated_bytes_per_tick,mixed_contact_samples,substeps"};
        foreach(int count in new[]{8,32,64})
        {
            var w=World(new StaticAabbCollider(1,Box(-10,-1,400,0)));
            for(int i=0;i<count;i+=2)
            {
                w.Add(Def(i+1,"Default"),Mixed(true,RotatedShapeKind.Circle,1),new(i*2,.5),new(1,0));
                w.Add(Def(i+2,"Default"),Mixed(gravity:1),new(i*2+1,.5));
            }
            const int ticks=120;var times=new double[ticks];long allocated=0,hits=0,substeps=0;
            for(int i=0;i<ticks;i++)
            {
                long bytes=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();w.Advance(1d/60,-10);
                times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;allocated+=GC.GetAllocatedBytesForCurrentThread()-bytes;
                hits+=w.LastMixedContactPoints;substeps+=w.LastAngularSubsteps;
            }
            Assert.True(hits>0);Assert.All(w.Bodies.Where(b=>!b.Settings.RotationEnabled),Locked);Array.Sort(times);
            rows.Add(FormattableString.Invariant($"{count},{ticks},{times.Average():F6},{times[113]:F6},{(double)allocated/ticks:F3},{hits},{substeps}"));
        }
        string? target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR")??Environment.GetEnvironmentVariable("PS_PB01_REPORT_DIR");
        if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,"PB02D2_mixed_scaling.csv"),rows);}
    }
}
