using System.Runtime.ExceptionServices;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.Movement.Gyms;
using PlatformerSandbox.Simulation.Diagnostics;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02D3CompressionOutcomeTests
{
    private static Aabb Box(double l,double b,double r,double t)=>new(new(l,b),new(r,t));
    private static PhysicsMaterialCatalog Materials()=>new(new[]{new PhysicsMaterial("Default",.6,.45,0,1,0)});
    private static StaticAabbCollider Wall()=>new(1,Box(3,-2,4,2));
    private static MovingPlatformTrajectory Platform()=>new(8,Box(0,-2,1,2),new(2,0),1);
    private static BodyCollisionLayer Mask(bool angular)=>BodyCollisionLayer.Terrain|BodyCollisionLayer.Platform|
        (angular?BodyCollisionLayer.AngularDynamic:BodyCollisionLayer.Dynamic);
    private static DynamicBodyWorld BodyWorld(bool angular,bool destroy=false)
    {
        var w=new DynamicBodyWorld(new[]{Wall()},Materials());
        w.Add(new(new(PhysicalBodyKind.Dynamic,1),new(.5,.5),"Default",1),new DynamicBodySettings
        {
            RotationEnabled=angular,ShapeKind=angular?RotatedShapeKind.Circle:RotatedShapeKind.Box,
            GravityScale=0,Filter=new(angular?BodyCollisionLayer.AngularDynamic:BodyCollisionLayer.Dynamic,Mask(angular)),
            CrushResponse=destroy?RigidBodyCrushResponse.Destroy:RigidBodyCrushResponse.StopPlatform
        },new(2.5,0));
        return w;
    }
    // A handled exception is still a first-chance event. Count only the test's
    // thread to avoid unrelated parallel xUnit work affecting the assertion.
    private static void WithoutCompressionThrows(Action action)
    {
        int thread=Environment.CurrentManagedThreadId, count=0;
        EventHandler<FirstChanceExceptionEventArgs> handler=(_,e)=>
        {
            if(Environment.CurrentManagedThreadId==thread&&e.Exception is PlatformPropCompressionException)count++;
        };
        AppDomain.CurrentDomain.FirstChanceException+=handler;
        try {action();}
        finally {AppDomain.CurrentDomain.FirstChanceException-=handler;}
        Assert.Equal(0,count);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void BlockedPreviewAndAdvanceReturnOutcomeWithoutThrowing(bool angular)
    {
        var w=BodyWorld(angular);var p=Platform();
        w.ApplyImpulse(1,new(.1,0));var before=w.Get(1);
        WithoutCompressionThrows(()=>
        {
            var preview=w.TryPreviewSupportMotion(.6,0,Array.Empty<PhysicalBodySnapshot>(),new[]{p},0,
                new HashSet<PhysicalBodyPair>(),new[]{1},out var trace);
            Assert.NotNull(preview);Assert.Equal(new[]{8},preview!.PlatformIds.ToArray());Assert.Empty(trace);
            Assert.Equal(before,w.Get(1));Assert.Equal(0L,w.Metrics.Steps);
            var blocked=w.TryAdvance(.6,0,Array.Empty<PhysicalBodySnapshot>(),null,new[]{p},0);
            Assert.NotNull(blocked);Assert.Equal(new[]{8},blocked!.PlatformIds.ToArray());Assert.Equal(new[]{1},blocked.BodyIds.ToArray());
            Assert.Equal(before,w.Get(1));Assert.Equal(0L,w.Metrics.Steps);Assert.Equal(0L,w.DestroyedByPlatform);
        });
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void DestroyPolicyCommitsWithoutException(bool angular)
    {
        var w=BodyWorld(angular,true);var p=Platform();
        WithoutCompressionThrows(()=>
        {
            Assert.Null(w.TryAdvance(.6,0,Array.Empty<PhysicalBodySnapshot>(),null,new[]{p},0));
            Assert.Empty(w.Bodies);Assert.Equal(1L,w.DestroyedByPlatform);Assert.Equal(1L,w.Metrics.Steps);
        });
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void RepeatedWorldRecoveryDoesNotThrowCompressionExceptions(bool angular)
    {
        var p=Platform();
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(10,.2,.1,.35));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(4,.4,.3)));
        var world=new WorldSession(new[]{Wall()},new[]{p},motion,motion,jump,-20,fixedStepSeconds:1d/60);
        world.InstallDynamicBodies(Materials(),new[]{new WorldDynamicBodyFixtures.Fixture
        {
            Id=1,Material="Default",X=2.5,Y=0,Mass=1,GravityScale=0,RotationEnabled=angular,
            ShapeKind=angular?RotatedShapeKind.Circle:RotatedShapeKind.Box,CollisionMask=Mask(angular)
        }});
        world.ConfigurePlatformObstructionRecovery(8,.25);
        WithoutCompressionThrows(()=>
        {
            for(int i=0;i<360;i++)world.Step(Array.Empty<WorldPlayerCommand>());
        });
        Assert.Equal(360L,world.WorldTick);Assert.Single(world.DynamicBodies!.Bodies);
        Assert.True(world.PropPlatformStops>1);Assert.True(world.PropPlatformRecoveryAttempts>1);
    }
    [Fact]
    public void AuthoredRotationLabCompressionDoesNotThrow()
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!File.Exists(Path.Combine(root,"Content","Physics","DynamicBodies.json")))root=Directory.GetParent(root)?.FullName;
        if(root is null)throw new DirectoryNotFoundException("PB02 fixture content missing.");
        var content=LdtkContentCatalog.Discover(Path.Combine(root,"Content","Levels")).Prepare(new SceneDestination(GameLevelIds.RotationLab));
        var world=LdtkLevelGym.Create(content.Imported,MovementGymSession.PlayableAssistancePreset,SimulationFaultSensitivity.Strict,1,2027);
        var fixtures=WorldDynamicBodyFixtures.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","DynamicBodies.json")));
        var materials=PhysicsMaterialCatalog.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","Materials.json")));
        Assert.True(fixtures.TryInstall(world,GameLevelIds.RotationLab,materials));
        world.ConfigurePlatformObstructionRecovery(8003,.25);
        var commands=new WorldPlayerCommand[]{new(1,HorizontalDirection.Neutral)};
        WithoutCompressionThrows(()=>
        {
            for(int i=0;i<900;i++)world.Step(commands);
        });
        Assert.True(world.PropPlatformStops>0);
        Assert.True(world.PropPlatformRecoveryAttempts>0);
        Assert.Contains(world.DynamicBodies!.Bodies,b=>b.Id.LocalId==13);
    }
}
