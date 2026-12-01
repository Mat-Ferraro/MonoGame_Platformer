using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02FinalArchitectureTests
{
    private const double Dt=1d/60;
    private static PhysicsMaterialCatalog Materials()=>new([new PhysicsMaterial("Default",0,0,0,1,0)]);
    private static StaticAabbCollider Floor()=>new(1,new Aabb(new(-1000,-2),new(1000,0)));
    private static PhysicalBodyDefinition Def(int id)=>new(new(PhysicalBodyKind.Dynamic,id),new(.5,.5),"Default",1);
    private static DynamicBodySettings Locked(bool sleep=false)=>new(){AllowSleep=sleep,Filter=BodyCollisionFilter.DynamicCharacterSolid};
    private static DynamicBodySettings Disk()=>new(){RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,ShapeCharacterCoupling=true,
        Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Dynamic|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain|BodyCollisionLayer.Character)};
    private static DynamicBodyWorld World(params StaticAabbCollider[] terrain)=>new(terrain,Materials(),allowShapeCharacterCoupling:true,automaticContactDomain:true);
    private static DynamicBodyWorld Shared(params StaticAabbCollider[] terrain)
    {
        var w=World(terrain);Assert.True(w.TryEnableUnifiedContactDomain(out var reason),reason);return w;
    }
    private static void ApplySurfacePush(DynamicBodyWorld w,SurfaceCharacterPush push,double gravity=0,double time=0)
    {
        var paths=Array.Empty<MovingPlatformTrajectory>();var ids=w.Bodies.Select(b=>b.Id.LocalId).ToArray();
        Assert.Null(w.TryPrepareShapeMotion(Dt,gravity,paths,time,ids,out var trace,out var prepared));Assert.NotNull(prepared);
        var expected=trace.ToDictionary(p=>p.Key,p=>p.Value[^1].CollisionShape!);
        Assert.Null(w.TryAdvance(Dt,gravity,Array.Empty<PhysicalBodySnapshot>(),null,paths,time,expectedShapes:expected,prepared:prepared,surfacePushes:[push]));
        Assert.True(w.LastStepReusedShapePrediction);Assert.Equal(1,w.LastSurfaceImpulsePushes);
        foreach(var p in expected)Assert.Equal(p.Value,w.Get(p.Key).Shape);
        Assert.All(w.Bodies,b=>{Assert.Equal(Vector2D.Zero,b.PendingForce);Assert.Equal(Vector2D.Zero,b.PendingImpulse);Assert.Equal(0,b.Angular.PendingTorque);Assert.Equal(0,b.Angular.PendingImpulse);});
    }
    [Fact]
    public void CharacterPushTransfersMomentumThroughTouchingMixedChainInSameTick()
    {
        var w=Shared();w.Add(Def(1),Locked(),new(0,0));w.Add(Def(2),Disk(),new(1,0));
        var before=w.Bodies.Select(b=>b.Bounds).ToArray();
        ApplySurfacePush(w,new(1,new(120,0),new(-.5,0)));
        Assert.Equal(before,w.Bodies.Select(b=>b.Bounds).ToArray());
        Assert.Equal(1,w.Get(1).Velocity.X,8);Assert.Equal(1,w.Get(2).Velocity.X,8);
        Assert.Equal(0,w.Get(2).Angular.Velocity,8);Assert.Equal(default(AngularMotion),w.Get(1).Angular);
        Assert.True(w.LastSurfaceImpulseContacts>0);Assert.Equal(1L,w.CharacterPushes);
        // The next tick integrates the committed velocity; it must not consume the push again.
        w.Advance(Dt,0);Assert.Equal(1,w.Get(1).Velocity.X,8);Assert.Equal(1,w.Get(2).Velocity.X,8);
        Assert.Equal(0,w.LastSurfaceImpulsePushes);
    }
    [Fact]
    public void OffCenterPushCommitsAngularMomentumWithoutChangingPredictedPose()
    {
        var w=Shared();w.Add(Def(1),Disk(),default);
        ApplySurfacePush(w,new(1,new(120,0),new(-.4,.3)));
        Assert.Equal(2,w.Get(1).Velocity.X,10);Assert.Equal(-4.8,w.Get(1).Angular.Velocity,10);
        Assert.Equal(0,w.Get(1).Angular.Angle);Assert.Equal(0,w.LastSurfaceImpulseContacts);
    }
    [Fact]
    public void ExcludedTouchingPairDoesNotReceiveCharacterImpulse()
    {
        var w=Shared();w.Add(Def(1),Locked(),default);w.Add(Def(2),Disk(),new(1,0));w.SetBodyPairExcluded(1,2,true);
        ApplySurfacePush(w,new(1,new(120,0),new(-.5,0)));
        Assert.Equal(2,w.Get(1).Velocity.X,10);Assert.Equal(Vector2D.Zero,w.Get(2).Velocity);Assert.Equal(0,w.LastSurfaceImpulseContacts);
    }
    [Fact]
    public void PushAgainstFixedWallResolvesWithoutReboundOrPenetration()
    {
        var w=Shared(new StaticAabbCollider(1,new Aabb(new(1.5,-2),new(2.5,2))));
        w.Add(Def(1),Locked(),default);w.Add(Def(2),Locked(),new(1,0));
        ApplySurfacePush(w,new(1,new(120,0),new(-.5,0)));
        Assert.InRange(w.Get(1).Velocity.X,-.001,.001);Assert.InRange(w.Get(2).Velocity.X,-.001,.001);
        Assert.True(RotatedCollision.Query(w.Get(1).Shape,w.Get(2).Shape).Separation>=-1e-5);
    }
    [Fact]
    public void FailedEndpointValidationDoesNotCommitPushOrMetrics()
    {
        var w=Shared();w.Add(Def(1),Locked(),default);var before=w.Get(1);
        Assert.Null(w.TryPrepareShapeMotion(Dt,0,[],0,[1],out _,out var ticket));Assert.NotNull(ticket);
        var expected=new Dictionary<int,RotatedShape>{{1,RotatedShape.Box(new(5,0),new(.5,.5))}};
        Assert.Throws<InvalidOperationException>(()=>w.TryAdvance(Dt,0,[],null,[],0,expectedShapes:expected,prepared:ticket,
            surfacePushes:[new(1,new(120,0),new(-.5,0))]));
        Assert.Equal(before,w.Get(1));Assert.Equal(0L,w.Metrics.Steps);Assert.Equal(0L,w.CharacterPushes);Assert.Equal(0,w.LastSurfaceImpulsePushes);
    }
    [Fact]
    public void RuntimeSolidDiskPromotesExistingLockedWorldAtomically()
    {
        // No shaped-character motor in a rectangular world; this disk is
        // terrain/prop-solid, not character-solid until that capability exists.
        var w=new DynamicBodyWorld([],Materials(),automaticContactDomain:true);
        w.Add(Def(1),Locked(),default);Assert.False(w.UnifiedContactDomainEnabled);
        var disk=Disk() with {ShapeCharacterCoupling=false,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain)};
        w.Add(Def(2),disk,new(2,0));
        Assert.True(w.UnifiedContactDomainEnabled);Assert.All(w.Bodies,b=>Assert.True(b.Settings.AngularContacts));Assert.True(DynamicBodyWorld.CharacterSolid(w.Get(1)));
    }
    [Fact]
    public void RejectedRuntimePromotionLeavesDomainAndBodiesUnchanged()
    {
        var w=new DynamicBodyWorld([],Materials(),automaticContactDomain:true);w.Add(Def(1),Locked(),default);var before=w.Bodies.ToArray();
        var disk=Disk() with {ShapeCharacterCoupling=false,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain)};
        Assert.Throws<ArgumentException>(()=>w.Add(Def(2),disk,new(.25,0)));
        Assert.False(w.UnifiedContactDomainEnabled);Assert.Equal(before,w.Bodies.ToArray());
    }
    [Fact]
    public void ReconfiguringSolidBodyPromotesButInvalidEditDoesNot()
    {
        var w=new DynamicBodyWorld([],Materials(),automaticContactDomain:true);w.Add(Def(1),Locked(),default);
        var demo=new DynamicBodySettings{RotationEnabled=true,Filter=new(BodyCollisionLayer.Dynamic,BodyCollisionLayer.None)};
        w.Add(Def(2),demo,new(0,0));var before=w.Bodies.ToArray();
        var disk=Disk() with {ShapeCharacterCoupling=false,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain)};
        Assert.Throws<ArgumentException>(()=>w.Configure(2,"Default",1,disk));Assert.Equal(before,w.Bodies.ToArray());Assert.False(w.UnifiedContactDomainEnabled);
        w.Remove(2);w.Add(Def(2),demo,new(2,0));w.Configure(2,"Default",1,disk);
        Assert.True(w.UnifiedContactDomainEnabled);Assert.All(w.Bodies,b=>Assert.True(b.Settings.AngularContacts));
    }
    [Fact]
    public void SurfacePushWakesTouchingStackBeforeCommit()
    {
        var w=Shared(Floor());w.Add(Def(1),Locked(true),new(0,.5));w.Add(Def(2),Locked(true),new(0,1.5));
        for(int i=0;i<90;i++)w.Advance(Dt,-20);
        Assert.Equal(2,w.SleepingBodies);
        ApplySurfacePush(w,new(1,new(120,0),new(-.5,.5)),-20,90*Dt);
        Assert.Equal(0,w.SleepingBodies);Assert.True(w.Get(1).Velocity.X>0);
    }
    [Fact]
    public void IndependentContactIslandsPreserveMotionAndReduceConstraintVisits()
    {
        var a=Shared(Floor());var b=Shared(Floor());a.Add(Def(1),Locked(),new(0,.5));b.Add(Def(1),Locked(),new(0,.5));
        b.Add(Def(2),Locked(),new(5,.5));b.Add(Def(3),Locked(),new(5,1.5));
        for(int i=0;i<60;i++)
        {
            long prior=b.AngularContacts;a.Advance(Dt,-20);b.Advance(Dt,-20);
            Assert.Equal(a.Get(1),b.Get(1));Assert.InRange(b.LastAngularVelocityConstraintVisits,1,16*(b.AngularContacts-prior));
        }
        Assert.True(a.LastAngularVelocityConstraintVisits<16*a.AngularContacts/60);
    }
    [Fact]
    public void ContactIslandScalingReportsVisitReductionAndCpuCost()
    {
        var rows=new List<string>{"bodies,ticks,mean_ms,p95_ms,bytes_per_tick,actual_constraint_visits,fixed_16_pass_visit_budget"};
        foreach(int count in new[]{8,32,64})
        {
            var w=Shared(Floor());for(int i=0;i<count;i++)w.Add(Def(i+1),Locked(),new(2*i,.5));
            var times=new double[24];long visits=0,budget=0,bytes=0;
            for(int i=-6;i<times.Length;i++)
            {
                long before=w.AngularContacts;long start=Stopwatch.GetTimestamp(),mem=GC.GetAllocatedBytesForCurrentThread();w.Advance(Dt,-20);
                if(i<0)continue;times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;bytes+=GC.GetAllocatedBytesForCurrentThread()-mem;
                visits+=w.LastAngularVelocityConstraintVisits;budget+=16*(w.AngularContacts-before);
            }
            Assert.True(visits>0&&visits<budget);Array.Sort(times);
            rows.Add(FormattableString.Invariant($"{count},{times.Length},{times.Average():F6},{times[(int)Math.Ceiling(times.Length*.95)-1]:F6},{(double)bytes/times.Length:F3},{visits},{budget}"));
        }
        var target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR");if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,"PB02_contact_island_scaling.csv"),rows);}
    }
}
