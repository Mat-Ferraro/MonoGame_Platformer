using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.Abilities;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02BlockedDashJumpTests
{
    private const double Dt = 1d/60;
    private const double WalkSpeed = 4;
    private static readonly CharacterAbilityRequest Pulse = new(1,CharacterAbilityId.Pulse,CharacterAbilityRequestKind.Activate);
    private static Aabb Floor => new(new(-100,-2),new(100,0));
    private static Aabb Barrier => new(new(-.5,0),new(.5,.4));
    private static WorldSession Make(int side,bool shaped)
    {
        var floor=new StaticAabbCollider(1,Floor);
        var barrier=shaped?StaticAabbCollider.FromShape(2,RotatedShape.FromAabb(Barrier)):new StaticAabbCollider(2,Barrier);
        var profile=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(WalkSpeed,.2,.1,.25));
        var flight=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var w=new WorldSession([floor,barrier],[],profile,profile,flight,-20);
        double x=side*.82;
        w.AddPlayer(1,new Aabb(new(x-.3,0),new(x+.3,1.4)));
        return w;
    }
    [Theory]
    [InlineData(-1,false,false)] [InlineData(1,false,false)]
    [InlineData(-1,true,false)] [InlineData(1,true,false)]
    [InlineData(-1,false,true)] [InlineData(1,false,true)]
    [InlineData(-1,true,true)] [InlineData(1,true,true)]
    public void RepeatedBlockedDashesCannotBeReleasedByJump(int side,bool shaped,bool waitForExpiry)
    {
        var w=Make(side,shaped);var dir=(HorizontalDirection)(-side);
        void Tick(bool dash=false,bool jump=false)
        {
            w.Step([new WorldPlayerCommand(1,dir,JumpPressed:jump)],[],dash?[Pulse]:Array.Empty<CharacterAbilityRequest>());
            var p=w.GetPlayer(1);
            Assert.True(RotatedCollision.Query(RotatedShape.FromAabb(p.Bounds),RotatedShape.FromAabb(Barrier)).Separation>=-1e-7);
        }
        for(int attempt=0;attempt<3;attempt++)
        {
            Tick(dash:true);
            Assert.True(w.GetPlayerAbilities(1).Pulse.IsActive,"Pulse must actually activate.");
            Assert.Equal(0d,w.GetPlayerMotion(1).DashVelocityX);
            Assert.True(Math.Abs(w.GetPlayer(1).Velocity.X)<1e-6);
            if(attempt<2)for(int i=0;i<59;i++)Tick();
        }
        if(waitForExpiry)for(int i=0;i<20;i++)Tick();
        else Assert.True(w.GetPlayerAbilities(1).Pulse.IsActive);
        // Hold toward the barrier and jump over its low top while the last
        // dash would otherwise still be active. Check velocity AND per-tick
        // displacement, not just the final location after the flight.
        double before=w.GetPlayer(1).Bounds.Center.X;bool cleared=false;
        for(int i=0;i<50;i++)
        {
            Tick(jump:i==0);var p=w.GetPlayer(1);
            if(i==0)Assert.True(p.JumpStartedThisTick);
            Assert.InRange(-side*p.Velocity.X,-1e-6,WalkSpeed+1e-6);
            Assert.InRange(-side*(p.Bounds.Center.X-before),-1e-6,WalkSpeed*Dt+1e-6);
            Assert.Equal(0d,w.GetPlayerMotion(1).DashVelocityX);
            before=p.Bounds.Center.X;cleared|=-side*p.Bounds.Center.X>0.85;
        }
        Assert.True(cleared,"Player must actually cross the wall top.");
        for(int i=0;i<20;i++)Tick();
        Tick(dash:true);
        Assert.True(-side*w.GetPlayerMotion(1).DashVelocityX>0,"A fresh dash in clear space must still work.");
        Assert.True(-side*w.GetPlayer(1).Velocity.X>WalkSpeed);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void BlockedDashDoesNotCancelIndependentWind(bool shaped)
    {
        var w=Make(-1,shaped);
        w.Step([new WorldPlayerCommand(1,HorizontalDirection.Right)],[],[Pulse],
            [new WorldMotionRequest(1,WorldMotionRequestKind.SetEnvironmentVelocity,1)]);
        var motion=w.GetPlayerMotion(1);
        Assert.Equal(0d,motion.DashVelocityX);
        Assert.Equal(1d,motion.EnvironmentVelocityX);
        Assert.Equal(1d,motion.CombinedExternalVelocityX);
        for(int i=0;i<12;i++)w.Step([new WorldPlayerCommand(1,HorizontalDirection.Right,JumpPressed:i==0)]);
        Assert.Equal(1d,w.GetPlayerMotion(1).EnvironmentVelocityX);
        Assert.InRange(w.GetPlayer(1).Velocity.X,0,WalkSpeed+1+1e-6);
    }
    [Theory]
    [InlineData(-1)] [InlineData(1)]
    public void AnalyticalJumpReappliesOnlyLiveTransportWhenWallContactEnds(int side)
    {
        var profile=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(WalkSpeed,.2,.1,.25));
        var flight=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        double x=side*.8;
        var motor=new SteerableJumpMotor(new Aabb(new(x-.3,0),new(x+.3,1.4)),0,profile,flight,
            [new StaticAabbCollider(2,Barrier)],-20);
        var dir=(HorizontalDirection)(-side);
        motor.Step(Dt,dir,externalHorizontalSpeed:-side*8);
        Assert.InRange(Math.Abs(motor.Velocity.X),0,1e-7);
        double last=motor.Bounds.Center.X;
        for(int i=0;i<25;i++)
        {
            motor.Step(Dt,dir,externalHorizontalSpeed:0);
            Assert.InRange(-side*motor.Velocity.X,-1e-6,WalkSpeed+1e-6);
            Assert.InRange(-side*(motor.Bounds.Center.X-last),-1e-6,WalkSpeed*Dt+1e-6);
            last=motor.Bounds.Center.X;
        }
    }
    [Theory]
    [InlineData(-1,false)] [InlineData(1,false)]
    [InlineData(-1,true)] [InlineData(1,true)]
    public void RepeatedDashThenJumpAgainstCircularBarrier(int side,bool dynamicBody)
    {
        var floor=new StaticAabbCollider(1,Floor);
        var circle=RotatedShape.Circle(new(0,1),1);
        var terrain=dynamicBody?new[]{floor,StaticAabbCollider.FromShape(2,RotatedShape.Circle(new(50,50),1))}
            :new[]{floor,StaticAabbCollider.FromShape(2,circle)};
        var profile=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(WalkSpeed,.2,.1,.25));
        var flight=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var w=new WorldSession(terrain,[],profile,profile,flight,-20);
        if(dynamicBody)
        {
            w.InstallDynamicBodies(new PhysicsMaterialCatalog([new PhysicsMaterial("Default",0,0,0,1,0)]),
                [new WorldDynamicBodyFixtures.Fixture{Id=1,Material="Default",X=0,Y=1,HalfWidth=1,HalfHeight=1,Mass=1,
                    RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,ShapeCharacterCoupling=true,
                    CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Character}]);
            w.SetCharacterPushForce(0);
        }
        double x=side*1.32;var dir=(HorizontalDirection)(-side);
        w.AddPlayer(1,new Aabb(new(x-.3,0),new(x+.3,1.4)));
        for(int attempt=0;attempt<3;attempt++)
        {
            w.Step([new WorldPlayerCommand(1,dir)],[],[Pulse]);
            Assert.True(w.GetPlayerAbilities(1).Pulse.IsActive);
            Assert.Equal(0d,w.GetPlayerMotion(1).DashVelocityX);
            if(attempt<2)for(int j=0;j<59;j++)w.Step([new WorldPlayerCommand(1,dir)]);
        }
        double last=w.GetPlayer(1).Bounds.Center.X;
        for(int i=0;i<18;i++)
        {
            w.Step([new WorldPlayerCommand(1,dir,JumpPressed:i==0)]);
            var p=w.GetPlayer(1);
            if(i==0)Assert.True(p.JumpStartedThisTick);
            Assert.Equal(0d,w.GetPlayerMotion(1).DashVelocityX);
            Assert.InRange(Math.Abs(p.Velocity.X),0,WalkSpeed+1e-6);
            Assert.True(-side*(p.Bounds.Center.X-last)<=WalkSpeed*Dt+1e-6);
            Assert.True(RotatedCollision.Query(RotatedShape.FromAabb(p.Bounds),dynamicBody?w.DynamicBodies!.Get(1).Shape:circle).Separation>=-1e-7);
            last=p.Bounds.Center.X;
        }
    }

}
