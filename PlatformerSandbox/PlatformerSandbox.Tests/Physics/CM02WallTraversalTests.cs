using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;

namespace PlatformerSandbox.Tests.Physics;

public sealed class CM02WallTraversalTests
{
    private static WorldSession World(double y,MovementLaunchZone[] zones, bool wall=false, double wallTop=12,AdvancedMovementSettings? settings=null)
    {
        var terrain=new List<StaticAabbCollider>{new(1,new Aabb(new(-100,-2),new(100,0)))};
        if(wall)terrain.Add(new(2,new Aabb(new(.31,0),new(2,wallTop))));
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var w=new WorldSession(terrain,[],motion,motion,jump,-20,releaseConstraints:new JumpReleaseConstraints(.7));
        w.ConfigureAdvancedMovement(settings??new AdvancedMovementSettings(),zones);
        w.AddPlayer(1,new Aabb(new(-.3,y),new(.3,y+1.4)));return w;
    }
    private static WorldPlayerSnapshot Tick(WorldSession w,AdvancedMovementInput input=default,HorizontalDirection direction=HorizontalDirection.Neutral,bool jump=false)
    {w.Step([new WorldPlayerCommand(1,direction,JumpPressed:jump){Advanced=input}]);return w.GetPlayer(1);}
    private static MovementLaunchZone OneWay(int id,double top,Vector2D offset=default)=>new(id,MovementLaunchKind.OneWay,new Aabb(new(-3,top-.25),new(3,top)),offset);
    private static MovementLaunchZone Wall(MovementLaunchKind kind=MovementLaunchKind.Wall)=>new(8701,kind,new Aabb(new(.25,0),new(2.1,12)),default);
    [Fact]
    public void JumpThroughLandThenCommandDropToOrdinaryFloor()
    {
        var w=World(0,[OneWay(8701,1)]);var p=Tick(w,jump:true);double peak=p.Bounds.Bottom;
        for(int i=0;i<120;i++){p=Tick(w);peak=Math.Max(peak,p.Bounds.Bottom);}
        Assert.True(peak>1.5);Assert.True(p.IsGrounded);Assert.Equal(1,p.Bounds.Bottom,6);
        int jumps=p.JumpsStarted;p=Tick(w,new(AimY:-1,Crouch:true),jump:true);
        Assert.Equal(8701,p.Advanced.DropPlatformId);Assert.Equal(jumps,p.JumpsStarted);Assert.True(p.Bounds.Bottom<1);
        for(int i=0;i<120;i++)p=Tick(w);
        Assert.True(p.IsGrounded);Assert.Equal(0,p.Bounds.Bottom,6);
    }
    [Fact]
    public void DropThroughIgnoresOnlySelectedPlatformAndCanRepeat()
    {
        var w=World(5,[OneWay(8701,4),OneWay(8702,2)]);var p=Tick(w);
        for(int i=0;i<120;i++)p=Tick(w);
        Assert.Equal(4,p.Bounds.Bottom,6);
        p=Tick(w,new(AimY:-1,Crouch:true),jump:true);Assert.Equal(8701,p.Advanced.DropPlatformId);
        for(int i=0;i<120;i++)p=Tick(w);
        Assert.Equal(2,p.Bounds.Bottom,6);Assert.True(p.IsGrounded);
        p=Tick(w,new(AimY:-1,Crouch:true),jump:true);Assert.Equal(8702,p.Advanced.DropPlatformId);
        for(int i=0;i<120;i++)p=Tick(w);
        Assert.Equal(0,p.Bounds.Bottom,6);
    }
    [Fact]
    public void RisingThroughPlatformDoesNotBlockHeadOrSide()
    {
        var w=World(0,[OneWay(8701,1.5)]);var p=Tick(w,new(AimY:1,DashPressed:true));
        for(int i=0;i<8;i++)p=Tick(w);
        Assert.True(p.Bounds.Bottom>1.5);Assert.Equal(0,p.Advanced.Impacts);
    }
    [Fact]
    public void MovingOneWayCarriesRiderAndAllowsDrop()
    {
        var w=World(3,[OneWay(8701,3,new(2,0))]);var p=Tick(w);
        for(int i=0;i<45;i++)p=Tick(w);
        Assert.True(p.IsGrounded);Assert.Equal(3,p.Bounds.Bottom,6);Assert.True(p.Bounds.Center.X>.4);
        p=Tick(w,new(AimY:-1,Crouch:true),jump:true);Assert.Equal(8701,p.Advanced.DropPlatformId);
        for(int i=0;i<120;i++)p=Tick(w);
        Assert.Equal(0,p.Bounds.Bottom,6);
    }
    [Fact]
    public void WallClingAndClimbRequireAuthoredPermission()
    {
        var allowed=World(4,[Wall()],true);var denied=World(4,[Wall(MovementLaunchKind.WallNoClimb)],true);
        var a=Tick(allowed,new(GrabHeld:true,AimY:1));var b=Tick(denied,new(GrabHeld:true,AimY:1));
        Assert.Equal(AdvancedMovementMode.WallClimb,a.Advanced.Mode);Assert.Equal(AdvancedMovementMode.WallCling,b.Advanced.Mode);
        Assert.True(a.Bounds.Bottom>4);Assert.Equal(4,b.Bounds.Bottom,6);
        Assert.True(a.Bounds.Right<=.310001);Assert.True(b.Bounds.Right<=.310001);
    }
    [Fact]
    public void ContinuousGrabCanReverseClimbBeyondOldThreeSecondLimit()
    {
        var w=World(8,[Wall()],true);var p=Tick(w,new(GrabHeld:true));
        for(int i=0;i<100;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimY:-1,Crouch:true));
            Assert.Equal(AdvancedMovementMode.WallClimb,p.Advanced.Mode);
            Assert.False(p.Advanced.ReducedHeight);
        }
        Assert.InRange(p.Bounds.Bottom,2.99,3.01);
        for(int i=0;i<30;i++){p=Tick(w,new(GrabHeld:true));Assert.Equal(AdvancedMovementMode.WallCling,p.Advanced.Mode);}
        for(int i=0;i<100;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimY:1));
            Assert.Equal(AdvancedMovementMode.WallClimb,p.Advanced.Mode);
            Assert.Equal(-1,p.Advanced.WallGrabTicksRemaining);
        }
        Assert.InRange(p.Bounds.Bottom,7.99,8.01);
    }
    [Fact]
    public void CanClimbUpAgainAfterDescendingToFloorWithoutReleasingGrab()
    {
        var w=World(.4,[Wall()],true);var p=Tick(w,new(GrabHeld:true));
        for(int i=0;i<30;i++)p=Tick(w,new(GrabHeld:true,AimY:-1,Crouch:true));
        Assert.True(p.IsGrounded);Assert.InRange(p.Bounds.Bottom,-1e-6,1e-6);
        for(int i=0;i<20;i++)p=Tick(w,new(GrabHeld:true,AimY:1));
        Assert.False(p.IsGrounded);Assert.Equal(AdvancedMovementMode.WallClimb,p.Advanced.Mode);
        Assert.False(p.Advanced.ReducedHeight);Assert.True(p.Bounds.Bottom>.9);
    }
    [Fact]
    public void GroundedGrabCannotClimbRestrictedWall()
    {
        var w=World(0,[Wall(MovementLaunchKind.WallNoClimb)],true);var p=Tick(w,new(GrabHeld:true,AimY:1));
        Assert.True(p.IsGrounded);Assert.NotEqual(AdvancedMovementMode.WallClimb,p.Advanced.Mode);
    }
    [Fact]
    public void OptionalTimedGrabExpiresAndReleaseStartsNewBudget()
    {
        var w=World(4,[Wall()],true,settings:new AdvancedMovementSettings{WallClingTicks=3});
        for(int i=0;i<3;i++){var held=Tick(w,new(GrabHeld:true));Assert.Equal(AdvancedMovementMode.WallCling,held.Advanced.Mode);Assert.Equal(2-i,held.Advanced.WallGrabTicksRemaining);}
        var p=Tick(w,new(GrabHeld:true,AimY:1));Assert.NotEqual(AdvancedMovementMode.WallClimb,p.Advanced.Mode);
        Tick(w);p=Tick(w,new(GrabHeld:true,AimY:1));Assert.Equal(AdvancedMovementMode.WallClimb,p.Advanced.Mode);Assert.Equal(2,p.Advanced.WallGrabTicksRemaining);
    }
    [Fact]
    public void WallJumpUsesOutwardVelocityAndNotAirCharge()
    {
        var w=World(4,[Wall()],true);var before=Tick(w,new(GrabHeld:true));
        var p=Tick(w,new(AimX:1),HorizontalDirection.Right,jump:true);
        Assert.Equal(AdvancedMovementMode.WallJump,p.Advanced.Mode);Assert.True(p.Velocity.X<0);Assert.True(p.Velocity.Y>0);
        Assert.Equal(before.Advanced.AirJumps,p.Advanced.AirJumps);
        for(int i=0;i<4;i++){p=Tick(w,new(AimX:1),HorizontalDirection.Right);Assert.True(p.Velocity.X<0);}
    }
    [Fact]
    public void SlideOnlyWallCannotClingOrJumpFromContact()
    {
        var w=World(4,[Wall(MovementLaunchKind.WallSlideOnly)],true);var p=Tick(w,new(AimX:1,GrabHeld:true),HorizontalDirection.Right);
        Assert.NotEqual(AdvancedMovementMode.WallCling,p.Advanced.Mode);
        for(int i=0;i<25;i++)p=Tick(w,new(AimX:1),HorizontalDirection.Right);
        Assert.Equal(AdvancedMovementMode.WallSlide,p.Advanced.Mode);Assert.InRange(p.Velocity.Y,-2.500001,0);
        p=Tick(w,new(AimX:1),HorizontalDirection.Right,jump:true);Assert.NotEqual(AdvancedMovementMode.WallJump,p.Advanced.Mode);
    }
    [Fact]
    public void UnmarkedWallDoesNotGrantCling()
    {
        var w=World(4,[],true);var p=Tick(w,new(GrabHeld:true,AimY:1));
        Assert.Equal(0,p.Advanced.WallId);Assert.NotEqual(AdvancedMovementMode.WallClimb,p.Advanced.Mode);Assert.True(p.Bounds.Bottom<4);
    }
    [Fact]
    public void LedgeHangAndMantleFollowCollisionCheckedPath()
    {
        var w=World(3.6,[Wall()],true,5);Tick(w);var p=Tick(w,new(GrabHeld:true));
        Assert.Equal(AdvancedMovementMode.LedgeHang,p.Advanced.Mode);
        for(int i=0;i<90;i++){p=Tick(w,new(GrabHeld:true,AimY:1));if(p.Advanced.LedgeId==0&&p.IsGrounded)break;}
        Assert.Equal(5,p.Bounds.Bottom,5);Assert.True(p.Bounds.Left>=.31-1e-6);Assert.True(p.IsGrounded);
    }
    [Fact]
    public void PhysicalPogoRequiresARealSurfaceBelow()
    {
        var zone=new MovementLaunchZone(8701,MovementLaunchKind.PogoSurface,new Aabb(new(-2,-.2),new(2,.5)),new(0,14));
        var close=World(.3,[zone]);Tick(close);var p=Tick(close,new(PogoPressed:true));Assert.Equal(AdvancedMovementMode.Bounce,p.Advanced.Mode);Assert.True(p.Velocity.Y>0);
        var far=World(2,[zone]);Tick(far);p=Tick(far,new(PogoPressed:true));Assert.True(p.Velocity.Y<0);
    }
    [Fact]
    public void WallLevelsAreSeparateAndDiscoverable()
    {
        Assert.Equal(6,GameLevelIds.WallMovementLabs.Count);
        var catalog=GameLevelMenuCatalog.WithDiscoveredLevels(GameLevelIds.WallMovementLabs);
        Assert.Equal(6,catalog.Count(i=>GameLevelIds.IsWallMovementLab(i.Destination?.LevelId)));
        Assert.Contains(GameLevelMenuCatalog.Primary(catalog),i=>i.Command==GameUiCommand.OpenWallLevels);
    }
}
