using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Performance;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;

namespace PlatformerSandbox.Tests.Physics;

public sealed class CM02AdvancedMovementTests
{
    private static WorldSession World(double y=0, bool roof=false, bool wall=false, MovementLaunchZone[]? zones=null)
    {
        var terrain=new List<StaticAabbCollider>{new(1,new Aabb(new(-100,-2),new(100,0)))};
        if(roof)terrain.Add(new(2,new Aabb(new(1,.9),new(4,3))));
        if(wall)terrain.Add(new(3,new Aabb(new(.31,0),new(1,4))));
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var w=new WorldSession(terrain,[],motion,motion,jump,-20,releaseConstraints:new JumpReleaseConstraints(.7));
        w.ConfigureAdvancedMovement(new AdvancedMovementSettings(),zones);
        w.AddPlayer(1,new Aabb(new(-.3,y),new(.3,y+1.4)));return w;
    }
    private static WorldPlayerSnapshot Tick(WorldSession w,AdvancedMovementInput input=default,HorizontalDirection direction=HorizontalDirection.Neutral,bool jump=false)
    {w.Step([new WorldPlayerCommand(1,direction,JumpPressed:jump){Advanced=input}]);return w.GetPlayer(1);}
    [Fact]
    public void CrouchPreservesFeetAndCannotExpandIntoRoof()
    {
        var w=World(roof:true);var p=Tick(w,new(Crouch:true));
        Assert.Equal(0,p.Bounds.Bottom,6);Assert.True(p.Advanced.ReducedHeight);
        for(int i=0;i<95;i++)p=Tick(w,new(Crouch:true),HorizontalDirection.Right);
        Assert.InRange(p.Bounds.Center.X,1.4,3.5);
        p=Tick(w);Assert.True(p.Advanced.ReducedHeight);Assert.Equal(0,p.Bounds.Bottom,6);
        for(int i=0;i<160;i++)p=Tick(w,default,HorizontalDirection.Right);
        Assert.False(p.Advanced.ReducedHeight);Assert.Equal(1.4,p.Bounds.Height,8);
    }
    [Fact]
    public void SprintHasHigherGroundSpeed()
    {
        var normal=World();var sprint=World();WorldPlayerSnapshot a=default,b=default;
        for(int i=0;i<60;i++){a=Tick(normal,default,HorizontalDirection.Right);b=Tick(sprint,new(Sprint:true),HorizontalDirection.Right);}
        Assert.True(b.Velocity.X>a.Velocity.X);Assert.True(b.Bounds.Center.X>a.Bounds.Center.X);
        Assert.Equal(AdvancedMovementMode.Sprint,b.Advanced.Mode);
    }
    [Fact]
    public void RollAndSlideUseReducedProfile()
    {
        var w=World();var p=Tick(w,new(RollPressed:true),HorizontalDirection.Right);
        Assert.Equal(AdvancedMovementMode.Roll,p.Advanced.Mode);Assert.True(p.Advanced.ReducedHeight);
        for(int i=0;i<80;i++)p=Tick(w,new(Sprint:true),HorizontalDirection.Right);
        p=Tick(w,new(Crouch:true),HorizontalDirection.Right);
        Assert.Equal(AdvancedMovementMode.Slide,p.Advanced.Mode);Assert.True(p.Advanced.ReducedHeight);
        double v=p.Velocity.X;p=Tick(w,new(Crouch:true));Assert.True(p.Velocity.X<v);
    }
    [Fact]
    public void FreshAirJumpUsesOnlyOneCharge()
    {
        var w=World();var p=Tick(w,jump:true);Assert.Equal(1,p.JumpsStarted);
        for(int i=0;i<5;i++)p=Tick(w);
        p=Tick(w,jump:true);Assert.Equal(2,p.JumpsStarted);Assert.Equal(0,p.Advanced.AirJumps);
        p=Tick(w,jump:true);Assert.Equal(2,p.JumpsStarted);
    }
    [Theory]
    [InlineData(1,0)] [InlineData(0,1)] [InlineData(1,1)] [InlineData(-1,-1)]
    public void DirectionalAimNormalizes(double x,double y)
    {var v=AdvancedMovementSettings.Aim(AdvancedDashAim.EightDirections,x,y,1);Assert.Equal(1,v.X*v.X+v.Y*v.Y,10);Assert.Equal(Math.Sign(x),Math.Sign(v.X));Assert.Equal(Math.Sign(y),Math.Sign(v.Y));}
    [Fact]
    public void DashIntoWallConsumesActionAndDoesNotReappear()
    {
        var w=World(wall:true);var p=Tick(w,new(AimX:1,DashPressed:true),HorizontalDirection.Right);
        Assert.Equal(0,p.Advanced.ActionTicks);Assert.True(p.Advanced.Impacts>0);
        for(int i=0;i<10;i++){p=Tick(w,default,HorizontalDirection.Right);Assert.True(p.Bounds.Right<=.310001);}
        p=Tick(w,jump:true);Assert.Equal(0,p.Advanced.ActionTicks);Assert.True(p.Bounds.Right<=.310001);
    }
    [Fact]
    public void UpwardDashAndGlideAndDiveHaveDistinctMotion()
    {
        var dash=World();var p=Tick(dash,new(AimY:1,DashPressed:true));Assert.True(p.Bounds.Bottom>.1);
        var glide=World(10);var dive=World(10);Tick(glide);Tick(dive);
        var g=Tick(glide,new(GlideHeld:true));var d=Tick(dive,new(DivePressed:true));
        for(int i=0;i<8;i++){g=Tick(glide,new(GlideHeld:true));d=Tick(dive);}
        Assert.Equal(AdvancedMovementMode.Glide,g.Advanced.Mode);Assert.Equal(AdvancedMovementMode.Dive,d.Advanced.Mode);Assert.True(g.Velocity.Y>d.Velocity.Y);
    }
    [Fact]
    public void AuthoredLaunchZonesUseSweptMotor()
    {
        var bounds=new Aabb(new(-1,-.1),new(1,2));
        var bounce=World(zones:[new(1,MovementLaunchKind.Bounce,bounds,new(0,13))]);
        var p=Tick(bounce);Assert.True(p.Velocity.Y>0);Assert.Equal(AdvancedMovementMode.Bounce,p.Advanced.Mode);
        var pogo=World(1,zones:[new(3,MovementLaunchKind.Pogo,new Aabb(new(-1,0),new(1,3)),new(0,14))]);
        Tick(pogo);p=Tick(pogo,new(PogoPressed:true));Assert.True(p.Velocity.Y>0);
    }
    [Theory]
    [InlineData(15)] [InlineData(30)] [InlineData(144)]
    public void TickReplayDoesNotDependOnRenderCadence(int fps)
    {
        static void Advance(WorldSession w)
        {long t=w.WorldTick;Tick(w,new(AimX:1,Sprint:t<30,Crouch:t>=30&&t<45,DashPressed:t==70),HorizontalDirection.Right,jump:t==50||t==60);}
        var expected=World();for(int i=0;i<120;i++)Advance(expected);
        var actual=World();var scheduler=new FixedTickScheduler();long prev=0,end=2*TimeSpan.TicksPerSecond;int frame=0;
        while(prev<end){long next=Math.Min(end,(long)++frame*TimeSpan.TicksPerSecond/fps);scheduler.BeginUpdate(TimeSpan.FromTicks(next-prev));prev=next;while(scheduler.TryConsumeTick())Advance(actual);}
        Assert.Equal(120L,actual.WorldTick);Assert.Equal(expected.GetPlayer(1),actual.GetPlayer(1));
    }
}
