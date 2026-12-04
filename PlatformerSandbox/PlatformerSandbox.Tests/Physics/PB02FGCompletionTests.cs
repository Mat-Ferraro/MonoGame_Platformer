using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Performance;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.Presentation;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02FGCompletionTests
{
    private const double Dt=1d/60;
    private static PhysicsMaterialCatalog Materials()=>new([new PhysicsMaterial("Default",.8,.6,0,1,0)]);
    private static StaticAabbCollider Floor()=>new(1,new Aabb(new(-100,-2),new(100,0)));
    private static DynamicBodyWorld World(bool warm=true)
    {
        var w=new DynamicBodyWorld([Floor()],Materials(),allowShapeCharacterCoupling:true,automaticContactDomain:true);
        Assert.True(w.TryEnableUnifiedContactDomain(out var reason),reason);w.SetRestWarmStarting(warm);return w;
    }
    private static void Box(DynamicBodyWorld w,int id,double x,double y,double hx=.5,bool sleep=false)
        =>w.Add(new(new(PhysicalBodyKind.Dynamic,id),new(hx,.5),"Default",1),new DynamicBodySettings
        {AllowSleep=sleep,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain)},new(x,y));
    private static void Advance(DynamicBodyWorld w,int tick)=>w.Advance(Dt,-20,Array.Empty<PhysicalBodySnapshot>(),null,startTime:tick*Dt);
    [Fact]
    public void ExactRestContactsWarmStartAndEditsInvalidateCache()
    {
        var w=World();Box(w,1,0,.5);Advance(w,0);
        Assert.True(w.CachedRestContacts>0);Assert.Equal(0,w.LastRestWarmStarts);
        var before=w.Get(1);
        Assert.Null(w.TryPrepareShapeMotion(Dt,-20,[],Dt,[1],out var trace,out var ticket));
        Assert.Equal(before,w.Get(1));Assert.Equal(0,w.LastRestWarmStarts);
        Assert.Null(w.TryAdvance(Dt,-20,[],null,[],Dt,expectedShapes:trace.ToDictionary(p=>p.Key,p=>p.Value[^1].CollisionShape!),prepared:ticket));
        Assert.True(w.LastStepReusedShapePrediction);
        Assert.True(w.LastRestWarmStarts>0);Assert.Equal(before.Bounds,w.Get(1).Bounds);
        w.ApplyImpulse(1,new(1,0));Assert.Equal(0,w.CachedRestContacts);
        Advance(w,2);Assert.Equal(0,w.LastRestWarmStarts);
    }
    [Fact]
    public void DistantMovingPlatformDoesNotDisableRestCache()
    {
        var w=World();Box(w,1,0,.5);
        var path=MovingPlatformTrajectory.ForShape(8,RotatedShape.Box(new(50,5),new(1,.25)),new(2,0),1);
        w.Advance(Dt,-20,[],null,[path],0);w.Advance(Dt,-20,[],null,[path],Dt);
        Assert.True(w.LastRestWarmStarts>0);
    }
    [Fact]
    public void MixedDiskAndLockedBoxCanSleepAndWakeTogether()
    {
        var w=World(false);Box(w,1,0,.5,.8,true);
        w.Add(new(new(PhysicalBodyKind.Dynamic,2),new(.5,.5),"Default",1),new DynamicBodySettings
        {AllowSleep=true,RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,
         Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain)},new(0,1.5));
        for(int i=0;i<180;i++)Advance(w,i);
        Assert.Equal(2,w.SleepingBodies);w.Remove(1);Advance(w,180);
        Assert.False(w.Get(2).Sleeping);Assert.True(w.Get(2).Velocity.Y<0);
    }
    [Fact]
    public void WarmStartBenchmarkReportsActualVisitsAndCpuTime()
    {
        var rows=new List<string>{"bodies,mode,ticks,mean_ms,p95_ms,bytes_per_tick,warm_starts,constraint_visits"};
        foreach(int n in new[]{8,32,64})foreach(bool warm in new[]{false,true})
        {
            var w=World(warm);for(int i=0;i<n;i++)Box(w,i+1,-90+i*2,.5);
            var times=new double[60];long bytes=0,seeds=0,visits=0;
            Advance(w,0);
            for(int i=0;i<times.Length;i++)
            {
                long alloc=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();Advance(w,i+1);
                times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;bytes+=GC.GetAllocatedBytesForCurrentThread()-alloc;
                seeds+=w.LastRestWarmStarts;visits+=w.LastAngularVelocityConstraintVisits;
            }
            if(warm)Assert.True(seeds>0);else Assert.Equal(0L,seeds);
            Assert.All(w.Bodies,b=>Assert.Equal(.5,b.Bounds.Center.Y,8));Array.Sort(times);
            rows.Add(FormattableString.Invariant($"{n},{(warm?"warm":"cold")},{times.Length},{times.Average():F6},{times[56]:F6},{bytes/(double)times.Length:F1},{seeds},{visits}"));
        }
        string? dir=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR");if(!string.IsNullOrEmpty(dir)){Directory.CreateDirectory(dir);File.WriteAllLines(Path.Combine(dir,"PB02_rest_contact_cache.csv"),rows);}
    }
    [Theory]
    [InlineData(1,0,1,0)] [InlineData(-1,0,-1,0)] [InlineData(0,1,0,1)] [InlineData(0,-1,0,-1)] [InlineData(1,1,1,0)]
    public void AxisAlignedContactFastPathPreservesNormalAndWitnesses(double x,double y,double nx,double ny)
    {
        var a=RotatedShape.Box(default,new(.5,.5));var b=RotatedShape.Box(new(x,y),new(.5,.5));
        var m=RotatedCollision.Query(a,b);Assert.Equal(new Vector2D(nx,ny),m.Normal);Assert.Equal(0,m.Separation,10);
        Assert.True(m.Touching);for(int i=0;i<m.Count;i++)Assert.Equal(0,m.Contact(i).Separation,10);
    }
    [Fact]
    public void CompoundMassPropertiesAndGapUseRealChildGeometry()
    {
        var compound=new CompoundGeometry([RotatedShape.Box(new(-1,0),new(.5,.5)),RotatedShape.Box(new(1,0),new(.5,.5))]);
        Assert.Equal(2,compound.Area,10);Assert.Equal(Vector2D.Zero,compound.Centroid);
        Assert.Equal(7d/6,compound.UnitMassInertia,10);
        var parts=compound.CreateStaticFixtures(80,new(4,5),Math.PI/2);
        Assert.Equal(new[]{80,81},parts.Select(p=>p.Id).ToArray());
        Assert.All(parts,p=>Assert.False(RotatedCollision.Query(RotatedShape.Circle(new(4,5),.2),p.CollisionShape!).Touching));
        Assert.Equal(4,parts[0].Bounds.Center.X,10);Assert.Equal(4,parts[0].Bounds.Center.Y,10);
        Assert.Throws<ArgumentException>(()=>new CompoundGeometry([RotatedShape.Box(default,new(1,1)),RotatedShape.Circle(default,.5)]));
    }
    [Fact]
    public void AuthoredCompoundHasThreeChildrenAndOpenCavity()
    {
        string? root=AppContext.BaseDirectory;while(root is not null&&!File.Exists(Path.Combine(root,"Content","Physics","DynamicBodies.json")))root=Directory.GetParent(root)?.FullName;
        Assert.NotNull(root);var content=LdtkContentCatalog.Discover(Path.Combine(root!,"Content","Levels")).Prepare(new SceneDestination(GameLevelIds.SurfaceInteractionLab));
        var parts=content.Imported.World.StaticColliders.Where(p=>p.Id>=8118&&p.Id<=8120).ToArray();Assert.Equal(3,parts.Length);
        Assert.All(parts,p=>Assert.False(RotatedCollision.Query(RotatedShape.Circle(new(18,5),.2),p.CollisionShape!).Touching));
    }
    [Fact]
    public void InterpolationFractionClampsDuringBacklog()
    {
        var scheduler=new FixedTickScheduler();scheduler.BeginUpdate(TimeSpan.FromMilliseconds(25));Assert.True(scheduler.TryConsumeTick());
        Assert.Equal(.5,scheduler.RenderAlpha,10);scheduler.BeginUpdate(TimeSpan.FromMilliseconds(100));Assert.Equal(1,scheduler.RenderAlpha);
        scheduler.ClearPending();Assert.Equal(0,scheduler.RenderAlpha);
        Assert.Equal(Math.PI,Math.Abs(WorldRenderHistory.InterpolateAngle(Math.PI-.1,-Math.PI+.1,.5)),10);
    }
    [Fact]
    public void RenderPoseDoesNotChangeWorldAndTeleportSnaps()
    {
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var platform=MovingPlatformTrajectory.ForShape(8,RotatedShape.Box(new(-10,3),new(1,.25)),new(2,0),2);
        var w=new WorldSession([Floor()],[platform],motion,motion,jump,-20);
        w.InstallDynamicBodies(Materials(),[new WorldDynamicBodyFixtures.Fixture{Id=1,Material="Default",X=5,Y=5,Mass=1,
            GravityScale=0,VelocityX=2,RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,AngularVelocity=1,
            CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic}]);
        w.AddPlayer(1,new Aabb(new(-.3,0),new(.3,1.4)));
        var history=new WorldRenderHistory();
        // The first committed tick delivers the queued PlayerJoined event.
        // Even if the new player moves, that discontinuous frame must snap.
        var joinedStart=w.GetPlayer(1);
        history.Begin(w);var joined=w.Step([new(1,HorizontalDirection.Right)]);history.Complete(w,joined);
        Assert.Contains(joined.Events,e=>e.Kind==WorldGameplayEventKind.PlayerJoined&&e.PlayerId==1);
        var start=w.GetPlayer(1);Assert.NotEqual(joinedStart.Bounds,start.Bounds);
        Assert.Equal(start.Bounds,history.PlayerBounds(w,start,0));
        Assert.Equal(start.Bounds,history.PlayerBounds(w,start,.5));
        // Interpolation is tested on a subsequent, ordinary movement tick.
        var startPlatform=w.MovingPlatforms[0];var startBody=w.DynamicBodies!.Get(1);
        history.Begin(w);var committed=w.Step([new(1,HorizontalDirection.Right)]);history.Complete(w,committed);
        var end=w.GetPlayer(1);var endPlatform=w.MovingPlatforms[0];
        Assert.Equal(start.Bounds,history.PlayerBounds(w,end,0));Assert.Equal(end.Bounds,history.PlayerBounds(w,end,1));
        Assert.Equal((start.Bounds.Center.X+end.Bounds.Center.X)/2,history.PlayerBounds(w,end,.5).Center.X,10);
        Assert.Equal((startPlatform.Bounds.Center.X+endPlatform.Bounds.Center.X)/2,history.Platform(w,endPlatform,.5).Bounds.Center.X,10);
        var endBody=w.DynamicBodies!.Get(1);var renderedBody=history.Body(w,endBody,.5);
        Assert.Equal((startBody.Bounds.Center.X+endBody.Bounds.Center.X)/2,renderedBody.Bounds.Center.X,10);
        Assert.Equal((startBody.Angular.Angle+endBody.Angular.Angle)/2,renderedBody.Angular.Angle,10);
        Assert.Equal(endBody,w.DynamicBodies.Get(1));Assert.Equal(end,w.GetPlayer(1));Assert.Equal(endPlatform,w.MovingPlatforms[0]);
        Assert.True(w.TryRespawnPlayer(1,new Aabb(new(10,0),new(10.6,1.4)),out var reason),reason);
        var teleported=w.GetPlayer(1);Assert.Equal(teleported.Bounds,history.PlayerBounds(w,teleported,0));
        history.Reset();Assert.Equal(teleported.Bounds,history.PlayerBounds(w,teleported,.5));
        // The deferred respawn event must also suppress interpolation on its
        // delivery tick, after which ordinary interpolation resumes.
        history.Begin(w);var respawned=w.Step([new(1,HorizontalDirection.Right)]);history.Complete(w,respawned);
        Assert.Contains(respawned.Events,e=>e.Kind==WorldGameplayEventKind.PlayerRespawned&&e.PlayerId==1);
        var respawnEnd=w.GetPlayer(1);Assert.Equal(respawnEnd.Bounds,history.PlayerBounds(w,respawnEnd,0));
        history.Begin(w);var resumed=w.Step([new(1,HorizontalDirection.Right)]);history.Complete(w,resumed);
        var resumedEnd=w.GetPlayer(1);Assert.NotEqual(respawnEnd.Bounds,resumedEnd.Bounds);
        Assert.Equal(respawnEnd.Bounds,history.PlayerBounds(w,resumedEnd,0));
        Assert.Equal(resumedEnd.Bounds,history.PlayerBounds(w,resumedEnd,1));
    }
}
