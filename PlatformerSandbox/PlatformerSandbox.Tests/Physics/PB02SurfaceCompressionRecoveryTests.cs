using System.Runtime.ExceptionServices;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02SurfaceCompressionRecoveryTests
{
    private const int Body8Collider=int.MaxValue-8;
    private const double Tick=1d/60;
    private static Aabb Player(double x,double bottom)=>new(new(x-.3,bottom),new(x+.3,bottom+1.4));
    private static StaticAabbCollider Floor()=>new(1,new(new(-20,-2),new(20,0)));
    private static StaticAabbCollider Wall()=>new(2,new(new(-2,0),new(0,4)));
    private static HorizontalMotionProfile Motion()=>HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
    private static JumpFlightTrajectory Jump()=>JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
    private static CharacterMovementController Motor(Aabb player,StaticAabbCollider[] terrain,MovingPlatformTrajectory[] paths)
    {
        var motion=Motion();var motor=new CharacterMovementController(player,[],motion,motion,Jump(),-20);
        motor.UseSurfaceGeometry(terrain,paths);return motor;
    }
    private static MovingPlatformTrajectory Trace(RotatedShape a,RotatedShape b,Vector2D velocity=default)=>
        MovingPlatformTrajectory.FromShapeTickMotion(Body8Collider,[
            new MovingPlatformSample(Body8Collider,a.Bounds,velocity,0){CollisionShape=a},
            new MovingPlatformSample(Body8Collider,b.Bounds,velocity,Tick){CollisionShape=b}]);
    private static void Clear(Aabb player,RotatedShape obstacle)=>Assert.True(
        RotatedCollision.Query(RotatedShape.FromAabb(player),obstacle).Separation>=-1e-7);

    [Theory]
    [InlineData(0)] [InlineData(1)]
    public void DiskPoseClosesGapEvenWithZeroOrSeparatingPhysicalVelocity(double physicalX)
    {
        var initial=Player(.3,0);var a=RotatedShape.Circle(new(1.1,.7),.5);
        var b=a.WithPose(new(1.05,.7),0);
        var motor=Motor(initial,[Floor(),Wall()],[Trace(a,b,new(physicalX,0))]);
        var result=motor.StepOutcome(Tick,HorizontalDirection.Neutral,false);
        var crush=Assert.IsType<CharacterCrushEvent>(result.Crush);
        Assert.Equal(Body8Collider,crush.PushingColliderId);
        Assert.Equal(2,crush.OpposingColliderId);
        Assert.Equal(CharacterCrushAxis.Horizontal,crush.Axis);
        Assert.Equal(initial,motor.Bounds); // failed tick never commits an overlap
        Assert.Equal(initial,result.Bounds);
    }

    [Fact]
    public void RetreatingTraceDoesNotCrushEvenWithClosingPhysicalVelocity()
    {
        var a=RotatedShape.Circle(new(1.1,.7),.5);var b=a.WithPose(new(1.15,.7),0);
        var motor=Motor(Player(.3,0),[Floor(),Wall()],[Trace(a,b,new(-3,0))]);
        var result=motor.StepOutcome(Tick,HorizontalDirection.Neutral,false);
        Assert.Null(result.Crush);Clear(result.Bounds,b);Clear(result.Bounds,RotatedShape.FromAabb(Wall().Bounds));
    }

    [Fact]
    public void TwoSteepCircularContactsCanResolveUpwardWithoutLaunchOrFalseCrush()
    {
        // Both preferred horizontal corrections oppose each other, but the
        // true surface normals admit a small upward geometric correction.
        double x=.3+Math.Sqrt(.8*.8-.4*.4);
        var a=RotatedShape.Circle(new(-x,1),.8);var b=a.WithPose(new(-x+.02,1),0);
        var right=RotatedShape.Circle(new(x,1),.8);
        var initial=Player(0,1.4);var motor=Motor(initial,[StaticAabbCollider.FromShape(2,right)],[Trace(a,b)]);
        var result=motor.StepOutcome(Tick,HorizontalDirection.Neutral,false);
        Assert.Null(result.Crush);Clear(result.Bounds,b);Clear(result.Bounds,right);
        Assert.InRange(result.Bounds.Bottom,initial.Bottom,initial.Bottom+.1);
        Assert.InRange(result.Velocity.Y,-1,1); // geometric escape is not jump energy
    }

    [Fact]
    public void WorldDiskCrushCommitsDeathOnceWithoutExpectedExceptions()
    {
        var motion=Motion();var world=new WorldSession([Floor(),Wall(),StaticAabbCollider.FromShape(3,RotatedShape.Circle(new(50,50),1))],[],motion,motion,Jump(),-20);
        world.InstallDynamicBodies(new PhysicsMaterialCatalog([new PhysicsMaterial("Default",.8,.6,0,1,0)]),[
            new WorldDynamicBodyFixtures.Fixture{Id=8,Material="Default",X=1.4,Y=.5,Mass=1,RotationEnabled=true,
                ShapeKind=RotatedShapeKind.Circle,ShapeCharacterCoupling=true,VelocityX=-4,
                CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Character}]);
        world.ConfigureCrushLifecycle(WorldCrushPolicy.Death,new WorldRespawnSettings{Mode=WorldRespawnMode.Delayed,DelayTicks=60});
        world.AddPlayer(1,Player(.3,0));
        int thread=Environment.CurrentManagedThreadId,crushes=0,deaths=0;var faults=new List<Exception>();
        EventHandler<FirstChanceExceptionEventArgs> listener=(_,e)=>{
            if(Environment.CurrentManagedThreadId==thread&&(e.Exception is CharacterCrushException||e.Exception is InvalidOperationException))faults.Add(e.Exception);};
        AppDomain.CurrentDomain.FirstChanceException+=listener;
        try
        {
            for(int i=0;i<30&&!world.GetPlayer(1).IsDead;i++)
            {
                var step=world.Step([new WorldPlayerCommand(1,HorizontalDirection.Neutral)]);
                crushes+=step.Events.Count(e=>e.Kind==WorldGameplayEventKind.PlayerCrushed);
                deaths+=step.Events.Count(e=>e.Kind==WorldGameplayEventKind.PlayerDied);
            }
            Assert.True(world.GetPlayer(1).IsDead);Assert.Equal(1,crushes);Assert.Equal(1,deaths);
            for(int i=0;i<10;i++)
            {
                var step=world.Step([new WorldPlayerCommand(1,HorizontalDirection.Neutral)]);
                Assert.True(world.GetPlayer(1).IsDead);
                Assert.DoesNotContain(step.Events,e=>e.Kind==WorldGameplayEventKind.PlayerDied||e.Kind==WorldGameplayEventKind.PlayerRespawned);
            }
        }
        finally{AppDomain.CurrentDomain.FirstChanceException-=listener;}
        Assert.Empty(faults);
    }
}
