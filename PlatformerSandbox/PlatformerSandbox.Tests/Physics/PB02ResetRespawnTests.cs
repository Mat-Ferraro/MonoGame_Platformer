using System.Runtime.ExceptionServices;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02ResetRespawnTests
{
    private static Aabb Box(double l,double b,double r,double t)=>new(new(l,b),new(r,t));
    private static Aabb Spawn=>Box(0,0,.8,1.6);
    private static Aabb Away=>Box(8,0,8.8,1.6);
    private static PhysicsMaterialCatalog Materials()=>new(new[]{new PhysicsMaterial("Default",.6,.4,0,1,0)});
    private static WorldSession World(params MovingPlatformTrajectory[] paths)
    {
        var definition=new WorldDefinition("RESET_TEST",new[]{new StaticAabbCollider(1,Box(-20,-1,20,0))},paths,new[]{new WorldSpawnPoint("START",Spawn)});
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(10,.2,.1,.35));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(4,.4,.3)));
        var world=new WorldSession(definition,motion,motion,jump,-20);
        world.AddPlayer(new WorldPlayerSlotRegistration(1,1001,"START"));
        return world;
    }
    private static void WithoutInvalidOperationThrows(Action action)
    {
        int count=0,thread=Environment.CurrentManagedThreadId;
        EventHandler<FirstChanceExceptionEventArgs> handler=(_,e)=>
        {if(Environment.CurrentManagedThreadId==thread&&e.Exception is InvalidOperationException) count++;};
        AppDomain.CurrentDomain.FirstChanceException+=handler;
        try{action();}finally{AppDomain.CurrentDomain.FirstChanceException-=handler;}
        Assert.Equal(0,count);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void OccupiedNamedSpawnDoesNotThrowOrMutateCommittedState(bool unified)
    {
        var w=World();w.RespawnPlayer(1,Away);
        w.InstallDynamicBodies(Materials(),new[]{new WorldDynamicBodyFixtures.Fixture
        {Id=7,Material="Default",X=.4,Y=.5,Mass=1,CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.Dynamic|BodyCollisionLayer.Character}});
        if(unified)Assert.True(w.DynamicBodies!.TryEnableUnifiedContactDomain(out var migration),migration);
        var player=w.GetPlayer(1);var crate=w.DynamicBodies!.Get(7);long tick=w.WorldTick;
        WithoutInvalidOperationThrows(()=>
        {
            for(int i=0;i<5;i++)
            {
                Assert.False(w.TryRespawnPlayer(1,out var reason));Assert.Equal("SPAWN BLOCKED BY BODY 7",reason);
                Assert.Equal(player,w.GetPlayer(1));Assert.Equal(crate,w.DynamicBodies.Get(7));Assert.Equal(tick,w.WorldTick);
            }
        });
        // Strict administrative API must still reject penetration rather than conceal it.
        var failure=Assert.Throws<InvalidOperationException>(()=>w.RespawnPlayer(1));
        Assert.Contains((int.MaxValue-7).ToString(),failure.Message);
        Assert.Equal(player,w.GetPlayer(1));
    }
    [Fact]
    public void TerrainOverlapReturnsBlockedButBoundaryContactIsValid()
    {
        var w=World();w.RespawnPlayer(1,Away);var player=w.GetPlayer(1);
        WithoutInvalidOperationThrows(()=>
        {
            Assert.False(w.TryRespawnPlayer(1,Box(0,-.5,.8,1.1),out var blocked));
            Assert.Equal("SPAWN BLOCKED BY TERRAIN 1",blocked);Assert.Equal(player,w.GetPlayer(1));
            Assert.True(w.TryRespawnPlayer(1,out var success));Assert.Equal("RESPAWNED",success);
        });
        Assert.Equal(Spawn,w.GetPlayer(1).Bounds);Assert.True(w.GetPlayer(1).IsGrounded);Assert.Equal(0L,w.WorldTick);
    }
    [Fact]
    public void MovingPlatformBlocksOnlyAtItsCurrentPose()
    {
        var path=new MovingPlatformTrajectory(8,Box(2,.2,3,1.2),new(-2,0),1);
        var w=World(path);w.RespawnPlayer(1,Away);
        for(int i=0;i<60;i++)w.Step([]);
        var player=w.GetPlayer(1);var sample=w.MovingPlatforms.Single();
        WithoutInvalidOperationThrows(()=>
        {
            Assert.False(w.TryRespawnPlayer(1,out var blocked));Assert.Equal("SPAWN BLOCKED BY PLATFORM 8",blocked);
        });
        Assert.Equal(player,w.GetPlayer(1));Assert.Equal(sample,w.MovingPlatforms.Single());Assert.Equal(60L,w.WorldTick);
        for(int i=0;i<60;i++)w.Step([]);
        Assert.True(w.TryRespawnPlayer(1,out _));Assert.Equal(Spawn,w.GetPlayer(1).Bounds);Assert.Equal(120L,w.WorldTick);
    }
    [Theory]
    [InlineData(GameLevelIds.PhysicsInteractionLab,true)]
    [InlineData(GameLevelIds.RotationLab,true)]
    [InlineData(GameLevelIds.SurfaceInteractionLab,true)]
    [InlineData(GameLevelIds.EngineIntegrationLab,true)]
    [InlineData(GameLevelIds.LdtkConnectedA,false)]
    [InlineData(GameLevelIds.LightingQualityLab,false)]
    [InlineData(GameLevelIds.SharedWorld,false)]
    [InlineData(null,false)]
    public void ResetPolicyDistinguishesPhysicsLabsFromPlayerRespawn(string? level,bool expected)
        =>Assert.Equal(expected,GameLevelIds.ResetRestartsLevel(level));
}
