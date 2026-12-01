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

public sealed class PB02CloseoutCandidateTests
{
    private const double Dt=1d/60;
    private static PhysicsMaterialCatalog Materials()=>new([new PhysicsMaterial("Default",.8,.6,0,1,0)]);
    private static StaticAabbCollider Floor()=>new(1,new Aabb(new(-1000,-2),new(1000,0)));
    private static PhysicalBodySnapshot[] NoCharacters=>Array.Empty<PhysicalBodySnapshot>();
    private static MovingPlatformTrajectory[] NoPlatforms=>Array.Empty<MovingPlatformTrajectory>();
    private static DynamicBodyWorld Shared()=>new([Floor()],Materials(),allowShapeCharacterCoupling:true);
    private static void AddBox(DynamicBodyWorld w,int id,double x,double y,double hx=.5,bool sleep=false)
        =>w.Add(new(new(PhysicalBodyKind.Dynamic,id),new(hx,.5),"Default",1),new DynamicBodySettings
            {AllowSleep=sleep,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain|BodyCollisionLayer.Platform)},new(x,y));
    private static DynamicBodyWorld PreparedWorld(int count=2)
    {
        var w=Shared();Assert.True(w.TryEnableUnifiedContactDomain(out var reason),reason);
        for(int i=0;i<count;i++)AddBox(w,i+1,3*i,.5);
        return w;
    }
    [Fact]
    public void PreparedStepMatchesDirectSolveWithoutConsumingInputsTwice()
    {
        var a=PreparedWorld();var b=PreparedWorld();a.ApplyImpulse(1,new(3,0));b.ApplyImpulse(1,new(3,0));
        for(int i=0;i<60;i++)
        {
            var before=a.Bodies.ToArray();double time=i*Dt;
            Assert.Null(a.TryPrepareShapeMotion(Dt,-20,NoPlatforms,time,[1,2],out var trace,out var ticket));
            Assert.NotNull(ticket);Assert.Equal(before,a.Bodies.ToArray());
            var expected=trace.ToDictionary(p=>p.Key,p=>p.Value[^1].CollisionShape!);
            Assert.Null(a.TryAdvance(Dt,-20,NoCharacters,null,NoPlatforms,time,expectedShapes:expected,prepared:ticket));
            b.Advance(Dt,-20,NoCharacters,null,NoPlatforms,time);
            Assert.Equal(b.Bodies.ToArray(),a.Bodies.ToArray());Assert.True(a.LastStepReusedShapePrediction);
            Assert.Equal(b.AngularContacts,a.AngularContacts);Assert.Equal(b.Metrics,a.Metrics);
        }
        Assert.Equal(60L,a.ReusedShapePredictions);
    }
    [Theory]
    [InlineData("impulse")] [InlineData("terrain")] [InlineData("pair")] [InlineData("playback")] [InlineData("commit")]
    public void ChangedInputsInvalidatePreparedResult(string mutation)
    {
        var w=PreparedWorld();var path=MovingPlatformTrajectory.ForContinuousRotation(8,RotatedShape.Circle(new(100,5),1),default,1,1).CreateRuntimeCopy();
        var paths=new[]{path};Assert.Null(w.TryPrepareShapeMotion(Dt,-20,paths,0,[1],out _,out var ticket));Assert.NotNull(ticket);
        switch(mutation)
        {
            case "impulse":w.ApplyImpulse(1,new(3,0));break;
            case "terrain":w.SetExcluded(1,1,true);break;
            case "pair":w.SetBodyPairExcluded(1,2,true);break;
            case "playback":path.ApplyPlayback(PlatformPlaybackCommand.Pause,0);break;
            case "commit":w.Advance(Dt,-20,NoCharacters,null,paths,0);break;
        }
        Assert.Null(w.TryAdvance(Dt,-20,NoCharacters,null,paths,0,prepared:ticket));Assert.False(w.LastStepReusedShapePrediction);
        if(mutation=="impulse")Assert.True(w.Get(1).Bounds.Center.X>0);
        if(mutation=="terrain")Assert.True(w.Get(1).Bounds.Center.Y<.5);
    }
    [Fact]
    public void PreparedResultCannotBypassFinalCharacterSeparation()
    {
        var w=Shared();Assert.True(w.TryEnableUnifiedContactDomain(out _));
        w.Add(new(new(PhysicalBodyKind.Dynamic,1),new(.5,.5),"Default",1),new DynamicBodySettings{Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.Character)},new(0,.5));
        Assert.Null(w.TryPrepareShapeMotion(Dt,-20,NoPlatforms,0,[1],out _,out var ticket));
        var body=w.Get(1);var c=new PhysicalBodySnapshot(new(PhysicalBodyKind.KinematicCharacter,1),body.Bounds,default);
        var excluded=new HashSet<PhysicalBodyPair>{new(body.Id,c.Id)};
        Assert.Throws<InvalidOperationException>(()=>w.TryAdvance(Dt,-20,[c],null,NoPlatforms,0,excluded,prepared:ticket));
        Assert.Equal(body,w.Get(1));Assert.Equal(0L,w.Metrics.Steps);Assert.Equal(0L,w.ReusedShapePredictions);
    }
    [Fact]
    public void ContinuousRotationSurvivesTranslationTurnPauseReverseAndRollback()
    {
        var p=MovingPlatformTrajectory.ForContinuousRotation(8,RotatedShape.Box(default,new(2,.25)),new(4,0),2,Math.PI).CreateRuntimeCopy();
        Assert.Equal(Math.PI,p.Evaluate(1.9).AngularVelocity,12);Assert.Equal(Math.PI,p.Evaluate(2.1).AngularVelocity,12);
        Assert.True(p.Evaluate(1.9).Velocity.X>0);Assert.True(p.Evaluate(2.1).Velocity.X<0);
        var anchor=p.Evaluate(2.5);p.ApplyPlayback(PlatformPlaybackCommand.Pause,2.5);
        Assert.Equal(anchor.CollisionShape,p.Evaluate(4).CollisionShape);Assert.Equal(0,p.Evaluate(4).AngularVelocity);
        p.ApplyPlayback(PlatformPlaybackCommand.Resume,4);Assert.Equal(anchor.CollisionShape,p.Evaluate(4).CollisionShape);
        var rollback=p.CapturePlaybackRollback();var before=p.Evaluate(4.25);p.ApplyPlayback(PlatformPlaybackCommand.Reverse,4.25);
        Assert.Equal(before.CollisionShape,p.Evaluate(4.25).CollisionShape);Assert.Equal(-Math.PI,p.Evaluate(4.3).AngularVelocity,12);
        rollback();Assert.Equal(Math.PI,p.Evaluate(4.3).AngularVelocity,12);
    }
    [Fact]
    public void WaypointCornersAreExplicitRightHandVelocityEvents()
    {
        var p=MovingPlatformTrajectory.ForShapeWaypoints(8,RotatedShape.Box(default,new(1,.25)),[new(0,0),new(0,2),new(3,2)],4).CreateRuntimeCopy();
        Assert.Equal(new Vector2D(0,1),p.Evaluate(1).Velocity);Assert.Equal(1,p.TimeUntilNextTurn(1),12);
        Assert.Equal(new Vector2D(0,2),p.Evaluate(2).CollisionShape!.Center);
        Assert.Equal(new Vector2D(1.5,0),p.Evaluate(2).Velocity);
        Assert.Equal(new Vector2D(-1.5,0),p.Evaluate(4).Velocity);
        Assert.Equal(new Vector2D(0,-1),p.Evaluate(6).Velocity);
        Assert.Equal(2,p.TimeUntilNextTurn(6),12);
        var at=p.Evaluate(2.5);p.ApplyPlayback(PlatformPlaybackCommand.Reverse,2.5);
        Assert.Equal(at.CollisionShape,p.Evaluate(2.5).CollisionShape);Assert.Equal(-at.Velocity,p.Evaluate(2.5).Velocity);
        p.ApplyPlayback(PlatformPlaybackCommand.Pause,3);var frozen=p.Evaluate(3);Assert.Equal(frozen.CollisionShape,p.Evaluate(5).CollisionShape);
        p.ApplyPlayback(PlatformPlaybackCommand.Resume,5);Assert.Equal(frozen.CollisionShape,p.Evaluate(5).CollisionShape);
    }
    [Fact]
    public void BlockedShapePredictionCannotPublishATicket()
    {
        var w=new DynamicBodyWorld([new StaticAabbCollider(1,new Aabb(new(3,-2),new(4,2)))],Materials(),allowShapeCharacterCoupling:true);
        Assert.True(w.TryEnableUnifiedContactDomain(out _));
        w.Add(new(new(PhysicalBodyKind.Dynamic,1),new(.5,.5),"Default",1),new DynamicBodySettings{GravityScale=0,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.Platform)},new(2.5,0));
        var path=new MovingPlatformTrajectory(8,new Aabb(new(0,-2),new(1,2)),new(2,0),1);
        var before=w.Get(1);var outcome=w.TryPrepareShapeMotion(.6,0,[path],0,[1],out var trace,out var ticket);
        Assert.NotNull(outcome);Assert.Null(ticket);Assert.Empty(trace);Assert.Equal(before,w.Get(1));Assert.Equal(0L,w.Metrics.Steps);
    }
    [Fact]
    public void LockedStackSleepsTogetherAndWakesOnSupportRemoval()
    {
        var w=Shared();AddBox(w,1,0,.5,.8,true);AddBox(w,2,0,1.5,.6,true);AddBox(w,3,0,2.5,.4,true);
        for(int i=0;i<180;i++)w.Advance(Dt,-20);
        Assert.Equal(3,w.SleepingBodies);var before=w.Bodies.ToArray();w.Advance(Dt,-20);Assert.Equal(before,w.Bodies.ToArray());
        w.Remove(1);w.Advance(Dt,-20);Assert.Equal(0,w.SleepingBodies);Assert.True(w.Get(2).Velocity.Y<0);
    }
    [Fact]
    public void LockedStackWakesTogetherOnImpulse()
    {
        var w=Shared();AddBox(w,1,0,.5,.8,true);AddBox(w,2,0,1.5,.6,true);
        for(int i=0;i<180;i++)w.Advance(Dt,-20);
        Assert.Equal(2,w.SleepingBodies);w.ApplyImpulse(1,new(4,0));w.Advance(Dt,-20);Assert.Equal(0,w.SleepingBodies);
    }
    private static WorldSession Authored(string level,bool automatic)
    {
        string? root=AppContext.BaseDirectory;while(root is not null&&!File.Exists(Path.Combine(root,"Content","Physics","DynamicBodies.json")))root=Directory.GetParent(root)?.FullName;
        if(root is null)throw new DirectoryNotFoundException("PB02 fixture root missing.");
        var content=LdtkContentCatalog.Discover(Path.Combine(root,"Content","Levels")).Prepare(new SceneDestination(level));
        var w=LdtkLevelGym.Create(content.Imported,MovementGymSession.PlayableAssistancePreset,SimulationFaultSensitivity.Strict,1,2027);
        var fixtures=WorldDynamicBodyFixtures.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","DynamicBodies.json")));
        var materials=PhysicsMaterialCatalog.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","Materials.json")));
        Assert.True(fixtures.TryInstall(w,level,materials,automatic));w.ConfigureCrushLifecycle(WorldCrushPolicy.Death,new());return w;
    }
    [Theory]
    [InlineData(GameLevelIds.PhysicsInteractionLab,false)] [InlineData(GameLevelIds.RotationLab,true)]
    [InlineData(GameLevelIds.EngineIntegrationLab,true)] [InlineData(GameLevelIds.SurfaceInteractionLab,true)]
    public void AutomaticDomainSelectsOnceAndPreservesDeterministicReplay(string level,bool shared)
    {
        var a=Authored(level,true);var b=Authored(level,true);Assert.Equal(shared,a.DynamicBodies!.UnifiedContactDomainEnabled);
        if(shared)Assert.All(a.DynamicBodies.Bodies.Where(x=>x.Settings.Filter.Mask!=BodyCollisionLayer.None),x=>Assert.True(x.Settings.AngularContacts));
        for(int i=0;i<240;i++)
        {
            var command=new WorldPlayerCommand[]{new(1,i<60?HorizontalDirection.Right:i<120?HorizontalDirection.Left:HorizontalDirection.Neutral,i==30)};
            var x=a.Step(command);var y=b.Step(command);Assert.Equal(x.Players.ToArray(),y.Players.ToArray());Assert.Equal(x.Events.ToArray(),y.Events.ToArray());
            Assert.Equal(a.DynamicBodies.Bodies.ToArray(),b.DynamicBodies!.Bodies.ToArray());
            var d=a.DynamicBodies;var bodies=d.Bodies;
            for(int k=0;k<bodies.Count;k++)
            {
                var body=bodies[k];
                foreach(var terrain in a.StaticColliders.Where(c=>body.Settings.Filter.Allows(BodyCollisionFilter.Terrain)&&!d.IsExcluded(body.Id.LocalId,c.Id)))
                    Assert.True(RotatedCollision.Query(body.Shape,terrain.CollisionShape??RotatedShape.FromAabb(terrain.Bounds)).Separation>=-1e-5,$"{level}/{i}/body {body.Id.LocalId}/terrain {terrain.Id}");
                if(DynamicBodyWorld.PlatformSolid(body))foreach(var platform in a.MovingPlatforms)
                    Assert.True(RotatedCollision.Query(body.Shape,platform.CollisionShape??RotatedShape.FromAabb(platform.Bounds)).Separation>=-1e-5);
                for(int j=k+1;j<bodies.Count;j++)if(body.Settings.Filter.Allows(bodies[j].Settings.Filter)&&!d.IsBodyPairExcluded(body.Id.LocalId,bodies[j].Id.LocalId))
                    Assert.True(RotatedCollision.Query(body.Shape,bodies[j].Shape).Separation>=-1e-5);
                if(DynamicBodyWorld.CharacterSolid(body))foreach(var player in x.Players.Where(p=>!p.IsDead))
                    Assert.True(RotatedCollision.Query(body.Shape,RotatedShape.FromAabb(player.Bounds)).Separation>=-1e-7);
            }
        }
        if(a.UsesSurfaceLocomotion)Assert.True(a.DynamicBodies.ReusedShapePredictions>0);
    }
    [Fact]
    public void PreparedSolveScalingReportsActualCostAgainstDoubleSolve()
    {
        var rows=new List<string>{"bodies,ticks,mode,mean_ms,p95_ms,p99_ms,bytes_per_tick,reused_ticks"};
        foreach(int count in new[]{8,32,64,128,256})
        {
            foreach(bool reuse in new[]{false,true})
            {
                var w=PreparedWorld(count);int ticks=count>=128?12:30;var times=new double[ticks];long bytes=0;
                var ids=w.Bodies.Select(x=>x.Id.LocalId).ToArray();
                for(int i=0;i<ticks;i++)
                {
                    long allocated=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();
                    Assert.Null(w.TryPrepareShapeMotion(Dt,-20,NoPlatforms,i*Dt,ids,out var trace,out var ticket));
                    Assert.Null(w.TryAdvance(Dt,-20,NoCharacters,null,NoPlatforms,i*Dt,expectedShapes:trace.ToDictionary(p=>p.Key,p=>p.Value[^1].CollisionShape!),prepared:reuse?ticket:null));
                    times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;bytes+=GC.GetAllocatedBytesForCurrentThread()-allocated;
                }
                Assert.Equal(reuse?(long)ticks:0L,w.ReusedShapePredictions);Array.Sort(times);
                rows.Add(FormattableString.Invariant($"{count},{ticks},{(reuse?"reuse":"double")},{times.Average():F6},{times[(int)Math.Ceiling(ticks*.95)-1]:F6},{times[(int)Math.Ceiling(ticks*.99)-1]:F6},{(double)bytes/ticks:F1},{w.ReusedShapePredictions}"));
            }
        }
        string? dir=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR");if(!string.IsNullOrEmpty(dir)){Directory.CreateDirectory(dir);File.WriteAllLines(Path.Combine(dir,"PB02_prepared_solve_scaling.csv"),rows);}
    }
}
