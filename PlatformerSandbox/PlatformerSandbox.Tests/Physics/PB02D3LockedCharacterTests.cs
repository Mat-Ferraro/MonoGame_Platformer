using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Spatial;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02D3LockedCharacterTests
{
    private static Aabb Box(double l,double b,double r,double t)=>new(new(l,b),new(r,t));
    private static PhysicsMaterialCatalog Materials()=>new(new[]{new PhysicsMaterial("Default",0,0,0,1,0)});
    private static BodyCollisionLayer Mask=>BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Character|BodyCollisionLayer.Platform;
    private static WorldDynamicBodyFixtures.Fixture Crate(double x,double y,double vx=0,double vy=0)=>new(){Id=1,Material="Default",X=x,Y=y,Mass=1,UseAngularContacts=true,CollisionMask=Mask,VelocityX=vx,VelocityY=vy};
    private static WorldSession World(IReadOnlyList<StaticAabbCollider> terrain,IReadOnlyList<MovingPlatformTrajectory> platforms,long tick=0)
    {
        var m=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(10,.2,.1,.35));
        var j=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(4,.4,.3)));
        return new WorldSession(terrain,platforms,m,m,j,-20,initialWorldTick:tick);
    }
    private static WorldPlayerCommand[] Neutral=>[new(1,HorizontalDirection.Neutral)];
    private static WorldPlayerCommand[] Right=>[new(1,HorizontalDirection.Right)];
    private static void Separate(WorldSession w)=>Assert.False(AabbCollisionDetector.Overlaps(w.GetPlayer(1).Bounds,w.DynamicBodies!.Get(1).Bounds));
    [Theory]
    [InlineData(SpatialQueryMode.Reference)] [InlineData(SpatialQueryMode.Indexed)] [InlineData(SpatialQueryMode.Verify)]
    public void LockedMixedCrateBlocksThenRespondsToBoundedPush(SpatialQueryMode mode)
    {
        using var scope=SpatialQueryPolicy.Use(mode);
        var w=World(new[]{new StaticAabbCollider(1,Box(-100,-1,100,0))},Array.Empty<MovingPlatformTrajectory>());
        w.InstallDynamicBodies(Materials(),new[]{Crate(2,.5)});w.AddPlayer(1,Box(0,0,.8,1.6));
        w.SetCharacterPushForce(0);
        for(int i=0;i<60;i++){w.Step(Right);Separate(w);}
        Assert.Equal(2d,w.DynamicBodies!.Get(1).Bounds.Center.X,8);
        Assert.Equal(w.DynamicBodies.Get(1).Bounds.Left,w.GetPlayer(1).Bounds.Right,7);
        w.SetCharacterPushForce(120);
        for(int i=0;i<30;i++){w.Step(Right);Separate(w);}
        Assert.True(w.DynamicBodies.Get(1).Bounds.Center.X>2);
        Assert.Equal(default(AngularMotion),w.DynamicBodies.Get(1).Angular);
        Assert.True(w.DynamicBodies.CharacterPushes>0);
        Assert.Equal(MotionAuthority.CharacterController,WorldPhysicalBodyView.Capture(w).Bodies.Single(b=>b.Id.Kind==PhysicalBodyKind.KinematicCharacter).Authority);
    }
    [Fact]
    public void LockedMixedCrateSupportsPlayerAndAllowsJump()
    {
        var w=World(new[]{new StaticAabbCollider(1,Box(-100,-1,100,0))},Array.Empty<MovingPlatformTrajectory>());
        w.InstallDynamicBodies(Materials(),new[]{Crate(2,.5)});w.AddPlayer(1,Box(1.6,1,2.4,2.6));
        for(int i=0;i<30;i++){w.Step(Neutral);Separate(w);Assert.True(w.GetPlayer(1).IsGrounded);}
        w.Step([new(1,HorizontalDirection.Neutral,true)]);Separate(w);Assert.True(w.GetPlayer(1).JumpStartedThisTick);
    }
    [Theory]
    [InlineData(SpatialQueryMode.Reference)] [InlineData(SpatialQueryMode.Indexed)] [InlineData(SpatialQueryMode.Verify)]
    public void LandingOnDescendingLockedMixedCrateUsesChronologicalPreview(SpatialQueryMode mode)
    {
        using var scope=SpatialQueryPolicy.Use(mode);
        var path=new MovingPlatformTrajectory(8,Box(0,0,3,1),new(0,6),3);
        var w=World(Array.Empty<StaticAabbCollider>(),new[]{path},210);
        var sample=w.MovingPlatforms.Single();Assert.True(sample.Velocity.Y<0);
        w.InstallDynamicBodies(Materials(),new[]{Crate(1,sample.Bounds.Top+.5,vy:sample.Velocity.Y)});
        double bottom=w.DynamicBodies!.Get(1).Bounds.Top+.2;w.AddPlayer(1,Box(.6,bottom,1.4,bottom+1.6));
        bool landed=false;int count=0;
        for(int i=0;i<60;i++)
        {
            var r=w.Step(Neutral);Separate(w);var player=w.GetPlayer(1);
            count+=r.Events.Count(e=>e.Kind==WorldGameplayEventKind.Landed);
            if(player.IsGrounded)landed=true;
            if(landed){Assert.True(player.IsGrounded);Assert.Equal(w.DynamicBodies.Get(1).Bounds.Top,player.Bounds.Bottom,8);}
        }
        Assert.True(landed);Assert.Equal(1,count);Assert.False(w.IsPropObstructed(8));
    }
    [Fact]
    public void MixedCrateTransfersPlayerPushToRotationEnabledDisk()
    {
        var w=World(new[]{new StaticAabbCollider(1,Box(-100,-1,100,0))},Array.Empty<MovingPlatformTrajectory>());
        w.InstallDynamicBodies(Materials(),new[]{Crate(2,.5),new WorldDynamicBodyFixtures.Fixture{Id=2,Material="Default",X=3,Y=.5,Mass=1,RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,CollisionMask=BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain}});
        w.AddPlayer(1,Box(0,0,.8,1.6));w.SetCharacterPushForce(60);long contacts=0;
        for(int i=0;i<80;i++){w.Step(Right);Separate(w);contacts+=w.DynamicBodies!.LastMixedContactPoints;}
        Assert.True(w.DynamicBodies!.Get(2).Bounds.Center.X>3);Assert.True(contacts>0);
        Assert.False(DynamicBodyWorld.CharacterSolid(w.DynamicBodies.Get(2)));
    }
    [Fact]
    public void PreviewDoesNotConsumeInputsAndChangedEndpointRejectsCommit()
    {
        var w=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());Crate(0,0).AddTo(w);
        var c=new PhysicalBodySnapshot(new(PhysicalBodyKind.KinematicCharacter,1),Box(-.4,.5,.4,2.1),default);
        var rider=new HashSet<PhysicalBodyPair>{new(w.Get(1).Id,c.Id)};
        w.ApplyImpulse(1,new(1,0));var original=w.Get(1);var metrics=w.Metrics;
        var trace=w.PreviewSupportMotion(1d/60,0,new[]{c},Array.Empty<MovingPlatformTrajectory>(),0,rider,new[]{1});
        Assert.True(trace[1].Count>=2);Assert.Equal(0,trace[1][0].Time);Assert.Equal(1d/60,trace[1][^1].Time);Assert.Equal(original,w.Get(1));Assert.Equal(metrics,w.Metrics);
        Assert.Throws<InvalidOperationException>(()=>w.Advance(1d/60,0,new[]{c},new Dictionary<int,Vector2D>{{1,new(60,0)}},riderPairs:rider,expectedSupports:new Dictionary<int,Aabb>{{1,trace[1][^1].Bounds}}));
        Assert.Equal(original,w.Get(1));Assert.Equal(metrics,w.Metrics);
    }
}
