using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Foundation.Performance;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class CM02AttachmentTraversalTests
{
    private static WorldSession World(double bottom,MovementLaunchZone[] zones,StaticAabbCollider[]? extra=null,AdvancedMovementSettings? settings=null,double x=0)
    {
        var terrain=new List<StaticAabbCollider>{new(1,new Aabb(new(-100,-2),new(100,0)))};
        if(extra is not null)terrain.AddRange(extra);
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var w=new WorldSession(terrain,[],motion,motion,jump,-20,releaseConstraints:new JumpReleaseConstraints(.7));
        w.ConfigureAdvancedMovement(settings??new AdvancedMovementSettings(),zones);
        w.AddPlayer(1,new Aabb(new(x-.3,bottom),new(x+.3,bottom+1.4)));return w;
    }
    private static WorldPlayerSnapshot Tick(WorldSession w,AdvancedMovementInput input=default,HorizontalDirection direction=HorizontalDirection.Neutral,bool jump=false)
    {w.Step([new WorldPlayerCommand(1,direction,JumpPressed:jump){Advanced=input}]);return w.GetPlayer(1);}
    private static MovementLaunchZone Climb(MovementLaunchKind kind)=>new(8801,kind,new Aabb(new(-.25,.7),new(.25,7)),default);
    private static MovementLaunchZone Anchor(MovementLaunchKind kind,double x,double y,double length)=>new(8801,kind,new Aabb(new(x-.25,y-.25),new(x+.25,y+.25)),new(length,0));
    [Theory]
    [InlineData(MovementLaunchKind.Ladder,AdvancedMovementMode.LadderClimb)]
    [InlineData(MovementLaunchKind.ClimbRope,AdvancedMovementMode.LadderClimb)]
    public void ClimbReversePauseAndJumpRelease(MovementLaunchKind kind,AdvancedMovementMode mode)
    {
        const bool grab=false;
        var w=World(0,[Climb(kind)]);var p=Tick(w,new(GrabHeld:grab,AimY:1));
        Assert.Equal(mode,p.Advanced.Mode);Assert.Equal(8801,p.Advanced.AttachmentId);
        for(int i=0;i<45;i++)p=Tick(w,new(GrabHeld:grab,AimY:1));double top=p.Bounds.Bottom;
        Assert.True(top>1.5);
        for(int i=0;i<15;i++)p=Tick(w,new(GrabHeld:grab,AimY:-1,Crouch:true));
        Assert.True(p.Bounds.Bottom<top);Assert.False(p.Advanced.ReducedHeight);
        var hold=Tick(w,new(GrabHeld:grab));p=Tick(w,new(GrabHeld:grab));Assert.Equal(hold.Bounds.Bottom,p.Bounds.Bottom,6);
        p=Tick(w,new(GrabHeld:grab,AimY:1));Assert.True(p.Bounds.Bottom>hold.Bounds.Bottom);
        int charges=p.Advanced.AirJumps;p=Tick(w,new(GrabHeld:grab),jump:true);
        Assert.Equal(0,p.Advanced.AttachmentId);Assert.Equal(AdvancedMovementMode.TraversalRelease,p.Advanced.Mode);
        Assert.Equal(charges,p.Advanced.AirJumps);Assert.True(p.Velocity.Y>0);
    }
    [Fact]
    public void LadderAcquiresOnVerticalInputAndContactNotGrabRadius()
    {
        var z=Climb(MovementLaunchKind.Ladder);
        var nearby=World(0,[z],x:.75); // Within old grab reach but not touching the ladder.
        Assert.Equal(0,Tick(nearby,new(GrabHeld:true,AimY:1)).Advanced.AttachmentId);
        var touching=World(0,[z],x:.5);
        Assert.Equal(0,Tick(touching,new(GrabHeld:true)).Advanced.AttachmentId);
        var p=Tick(touching,new(AimY:1));Assert.Equal(8801,p.Advanced.AttachmentId);
        for(int i=0;i<30;i++)p=Tick(touching,new(AimY:1));
        Assert.True(p.Bounds.Bottom>1);Assert.InRange(Math.Abs(p.Bounds.Center.X),0,.006);
        var high=World(3,[z]);p=Tick(high,new(AimY:-1,Crouch:true));
        Assert.Equal(8801,p.Advanced.AttachmentId);Assert.False(p.Advanced.ReducedHeight);Assert.True(p.Bounds.Bottom<3);
        var rope=World(0,[Climb(MovementLaunchKind.ClimbRope)]);
        Assert.Equal(0,Tick(rope,new(GrabHeld:true)).Advanced.AttachmentId);
        Assert.Equal(8801,Tick(rope,new(AimY:1)).Advanced.AttachmentId);
    }
    [Fact]
    public void LadderNeutralHoldsAndLateralInputOrJumpDismounts()
    {
        var w=World(0,[Climb(MovementLaunchKind.Ladder)]);
        WorldPlayerSnapshot p=Tick(w,new(AimY:1));
        for(int i=0;i<30;i++)p=Tick(w,new(AimY:1));
        var stopped=Tick(w);for(int i=0;i<12;i++)p=Tick(w);
        Assert.Equal(8801,p.Advanced.AttachmentId);Assert.Equal(stopped.Bounds.Bottom,p.Bounds.Bottom,6);
        p=Tick(w,new(AimX:1),HorizontalDirection.Right);Assert.Equal(0,p.Advanced.AttachmentId);
        Assert.True(p.Bounds.Center.X>stopped.Bounds.Center.X);
        var jump=World(0,[Climb(MovementLaunchKind.Ladder)]);
        for(int i=0;i<30;i++)p=Tick(jump,new(AimY:1));
        p=Tick(jump,new(AimY:1),jump:true);Assert.Equal(0,p.Advanced.AttachmentId);Assert.True(p.Velocity.Y>0);
        // Holding up across the jump must not instantly grab the same ladder.
        for(int i=0;i<10;i++)Assert.Equal(0,Tick(jump,new(AimY:1)).Advanced.AttachmentId);
        Tick(jump);Assert.Equal(8801,Tick(jump,new(AimY:1)).Advanced.AttachmentId);
    }
    [Theory]
    [InlineData(MovementLaunchKind.Ladder,1)]
    [InlineData(MovementLaunchKind.Ladder,-1)]
    [InlineData(MovementLaunchKind.ClimbRope,1)]
    [InlineData(MovementLaunchKind.ClimbRope,-1)]
    public void HeldClimbInputReacquiresInMidairAfterJump(MovementLaunchKind kind,int vertical)
    {
        var w=World(2,[Climb(kind)]);
        var input=new AdvancedMovementInput(AimY:vertical,Crouch:vertical<0);
        var p=Tick(w,input);
        Assert.Equal(8801,p.Advanced.AttachmentId);
        int charges=p.Advanced.AirJumps;
        p=Tick(w,input,jump:true);
        Assert.Equal(0,p.Advanced.AttachmentId);
        Assert.True(p.Velocity.Y>0);
        Assert.False(p.IsGrounded);
        for(int i=0;i<11;i++)
        {
            p=Tick(w,input);
            Assert.Equal(0,p.Advanced.AttachmentId);
            Assert.False(p.IsGrounded);
        }
        p=Tick(w,input);
        Assert.Equal(8801,p.Advanced.AttachmentId);
        Assert.Equal(AdvancedMovementMode.LadderClimb,p.Advanced.Mode);
        Assert.False(p.IsGrounded);
        Assert.Equal(charges,p.Advanced.AirJumps);
        double before=p.Bounds.Bottom;
        p=Tick(w,input);
        Assert.True((p.Bounds.Bottom-before)*vertical>0);
        Assert.Equal(8801,p.Advanced.AttachmentId);
    }
    [Theory]
    [InlineData(MovementLaunchKind.Ladder)]
    [InlineData(MovementLaunchKind.ClimbRope)]
    public void OrdinaryJumpCanAcquireClimbPathBeforeLanding(MovementLaunchKind kind)
    {
        var w=World(0,[Climb(kind)]);
        var p=Tick(w,jump:true);
        Assert.Equal(0,p.Advanced.AttachmentId);
        Assert.True(p.Velocity.Y>0);
        p=Tick(w,new(AimY:1));
        Assert.Equal(8801,p.Advanced.AttachmentId);
        Assert.False(p.IsGrounded);
    }
    [Theory]
    [InlineData(MovementLaunchKind.Ladder)]
    [InlineData(MovementLaunchKind.ClimbRope)]
    public void CeilingStopsClimbWithoutFallingAndDownReverses(MovementLaunchKind kind)
    {
        const bool grab=false;
        var w=World(0,[Climb(kind)],[new(2,new Aabb(new(-2,3),new(2,3.5)))]);
        WorldPlayerSnapshot p=Tick(w,new(GrabHeld:grab,AimY:1));
        for(int i=0;i<100;i++)
        {
            p=Tick(w,new(GrabHeld:grab,AimY:1));
            Assert.Equal(8801,p.Advanced.AttachmentId);Assert.True(p.Bounds.Top<=3.000001);
        }
        Assert.InRange(p.Bounds.Top,2.99999,3.000001);Assert.InRange(Math.Abs(p.Velocity.Y),0,1e-5);
        double bottom=p.Bounds.Bottom;
        for(int i=0;i<15;i++)p=Tick(w,new(GrabHeld:grab));
        Assert.Equal(bottom,p.Bounds.Bottom,6);Assert.Equal(8801,p.Advanced.AttachmentId);
        for(int i=0;i<15;i++)p=Tick(w,new(GrabHeld:grab,AimY:-1,Crouch:true));
        Assert.Equal(8801,p.Advanced.AttachmentId);Assert.True(p.Bounds.Bottom<bottom-.5);Assert.False(p.Advanced.ReducedHeight);
        for(int i=0;i<15;i++)p=Tick(w,new(GrabHeld:grab,AimY:1));
        Assert.InRange(p.Bounds.Top,2.99999,3.000001);Assert.Equal(8801,p.Advanced.AttachmentId);
    }
    [Theory]
    [InlineData(MovementLaunchKind.Ladder)]
    [InlineData(MovementLaunchKind.ClimbRope)]
    public void FloorStopsClimbWithoutLosingAttachment(MovementLaunchKind kind)
    {
        const bool grab=false;
        var zone=new MovementLaunchZone(8801,kind,new Aabb(new(-.25,-1),new(.25,7)),default);
        var w=World(2,[zone]);WorldPlayerSnapshot p=Tick(w,new(GrabHeld:grab,AimY:-1,Crouch:true));
        for(int i=0;i<100;i++)p=Tick(w,new(GrabHeld:grab,AimY:-1,Crouch:true));
        Assert.InRange(p.Bounds.Bottom,-1e-6,1e-5);Assert.Equal(8801,p.Advanced.AttachmentId);
        p=Tick(w,new(GrabHeld:grab,AimY:1));Assert.True(p.Bounds.Bottom>.02);Assert.Equal(8801,p.Advanced.AttachmentId);
    }
    [Theory]
    [InlineData(MovementLaunchKind.SwingPole,AdvancedMovementMode.PoleSwing)]
    [InlineData(MovementLaunchKind.GrappleSwing,AdvancedMovementMode.GrappleSwing)]
    public void SwingConstrainsRadiusAndReleaseKeepsMomentum(MovementLaunchKind kind,AdvancedMovementMode mode)
    {
        var z=Anchor(kind,0,6.7,kind==MovementLaunchKind.GrappleSwing?8:4);var w=World(2,[z]);
        var p=Tick(w,new(GrabHeld:true,AimX:1));Assert.Equal(mode,p.Advanced.Mode);
        for(int i=0;i<24;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimX:1));Assert.Equal(8801,p.Advanced.AttachmentId);
            Assert.InRange(TraversalGeometry.Length(p.Bounds.Center-z.Bounds.Center),3.985,4.015);
        }
        Assert.True(p.Velocity.X>1);double x=p.Bounds.Center.X;int charges=p.Advanced.AirJumps;
        p=Tick(w,default,HorizontalDirection.Right);Assert.Equal(0,p.Advanced.AttachmentId);
        Assert.True(p.Bounds.Center.X>x);Assert.True(p.Velocity.X>0);Assert.Equal(charges,p.Advanced.AirJumps);
    }
    [Theory]
    [InlineData(.25)] [InlineData(.5)] [InlineData(.9)]
    public void SegmentedRopeGrabsAtDifferentHeightsAndKeepsFreeTail(double fraction)
    {
        var zone=Anchor(MovementLaunchKind.SwingRope,0,9,6);
        var w=World(9-6*fraction-.7,[zone]);
        var p=Tick(w,new(GrabHeld:true));
        Assert.Equal(AdvancedMovementMode.RopeSwing,p.Advanced.Mode);
        Assert.InRange(p.Advanced.RopeGrip,fraction-.035,fraction+.035);
        double grip=p.Advanced.RopeGrip;var before=w.GetSegmentedRope(8801)!;
        for(int i=0;i<40;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimX:1));
            Assert.Equal(8801,p.Advanced.AttachmentId);
            Assert.Equal(grip,p.Advanced.RopeGrip,10);
        }
        var after=w.GetSegmentedRope(8801)!;
        Assert.Equal(zone.Bounds.Center,after.Points[0]);
        Assert.InRange(TraversalGeometry.Length(p.Bounds.Center-after.Position(grip)),0,.025);
        Assert.True(Math.Abs(after.Position(grip).X-before.Position(grip).X)>.01);
        Assert.True(after.LinkCount>=10);
        Assert.True(TraversalGeometry.Length(after.Points[^1]-after.Position(grip))>.15);
        for(int i=1;i<after.Points.Count;i++)Assert.InRange(TraversalGeometry.Length(after.Points[i]-after.Points[i-1]),after.LinkLength*.8,after.LinkLength*1.25);
        // Release uses the motor's actual velocity, not a radial projection or a new jump.
        int charges=p.Advanced.AirJumps;var velocity=p.Velocity;
        p=Tick(w,default,HorizontalDirection.Right);
        Assert.Equal(0,p.Advanced.AttachmentId);Assert.Equal(charges,p.Advanced.AirJumps);
        Assert.InRange(Math.Abs(p.Velocity.Y-velocity.Y),0,1);
    }
    [Fact]
    public void SwingRopeClimbReversesAndKeepsAttachmentAndCharges()
    {
        var zone=Anchor(MovementLaunchKind.SwingRope,0,9,6);
        var w=World(5.3,[zone]); // center at the midpoint of the hanging rope
        var p=Tick(w,new(GrabHeld:true));
        Assert.Equal(8801,p.Advanced.AttachmentId);
        double initial=p.Advanced.RopeGrip;int jumps=p.Advanced.AirJumps;
        for(int i=0;i<18;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimY:1));
            Assert.Equal(8801,p.Advanced.AttachmentId);
        }
        Assert.InRange(p.Advanced.RopeGrip,initial-.201,initial-.199);
        Assert.True(p.Bounds.Center.Y>6.9);
        var paused=Tick(w,new(GrabHeld:true));
        Assert.Equal(p.Advanced.RopeGrip,paused.Advanced.RopeGrip,10);
        for(int i=0;i<36;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimY:-1,Crouch:true));
            Assert.Equal(8801,p.Advanced.AttachmentId);Assert.False(p.Advanced.ReducedHeight);
        }
        Assert.InRange(p.Advanced.RopeGrip,initial+.199,initial+.201);
        Assert.Equal(jumps,p.Advanced.AirJumps);
        Assert.InRange(TraversalGeometry.Length(p.Bounds.Center-w.GetSegmentedRope(8801)!.Position(p.Advanced.RopeGrip)),0,.025);
    }
    [Fact]
    public void SwingRopeClimbingStopsBelowCeilingAndCanReverse()
    {
        var w=World(5.3,[Anchor(MovementLaunchKind.SwingRope,0,9,6)],
            [new(2,new Aabb(new(-2,9.3),new(2,10)))]);
        var p=Tick(w,new(GrabHeld:true));
        for(int i=0;i<100;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimY:1));
            Assert.Equal(8801,p.Advanced.AttachmentId);Assert.True(p.Bounds.Top<=9.300001);
        }
        Assert.InRange(p.Bounds.Top,9.15,9.300001);
        double grip=p.Advanced.RopeGrip;
        for(int i=0;i<12;i++)p=Tick(w,new(GrabHeld:true,AimY:-1));
        Assert.Equal(8801,p.Advanced.AttachmentId);Assert.True(p.Advanced.RopeGrip>grip+.1);
    }
    [Fact]
    public void RopeClimbUsesBoundedMaterialCoordinateAndStopsAtBothEnds()
    {
        var r=new SegmentedRope(Anchor(MovementLaunchKind.SwingRope,0,9,6));
        Assert.Equal(.5-4d/360,r.ClimbGrip(.5,1,4,1d/60),10);
        Assert.Equal(.5+4d/360,r.ClimbGrip(.5,-1,4,1d/60),10);
        Assert.Equal(.5,r.ClimbGrip(.5,0,4,1d/60),10);
        Assert.Equal(r.MinimumGrip,r.ClimbGrip(r.MinimumGrip,1,4,1d/60));
        Assert.Equal(1d,r.ClimbGrip(1,-1,4,1d/60));
        Assert.True(r.ClimbGrip(r.MinimumGrip,-1,4,1d/60)>r.MinimumGrip);
        Assert.True(r.ClimbGrip(1,1,4,1d/60)<1);
    }
    [Theory]
    [InlineData(.5,2.5)]
    [InlineData(.9,5.0)]
    public void DistributedRopeDriveBuildsUsefulMomentumWithoutDrivingTailDirectly(double grip,double minimumPeakSpeed)
    {
        var zone=Anchor(MovementLaunchKind.SwingRope,0,15,6);
        var settings=new AdvancedMovementSettings();var r=new SegmentedRope(zone);
        var actor=new RopeActor(new Aabb(new(-.3,10),new(.3,11.4)),Vector2D.Zero,grip,1);
        double peak=0;
        for(int i=0;i<60;i++)
        {
            r=r.Advance(1d/60,-20,settings,[],[actor]);
            peak=Math.Max(peak,TraversalGeometry.Length(r.Velocity(grip)));
            Assert.Equal(zone.Bounds.Center,r.Points[0]);
        }
        Assert.True(peak>minimumPeakSpeed,$"Peak speed {peak:R}");
        Assert.True(r.Position(grip).X>1);
        Assert.All(r.Points,p=>Assert.True(double.IsFinite(p.X)&&double.IsFinite(p.Y)));
        for(int i=1;i<r.Points.Count;i++)Assert.InRange(TraversalGeometry.Length(r.Points[i]-r.Points[i-1]),r.LinkLength*.8,r.LinkLength*1.25);
    }
    [Fact]
    public void RopeClimbAndPumpCanBeUsedSimultaneously()
    {
        var w=World(5.3,[Anchor(MovementLaunchKind.SwingRope,0,9,6)]);
        var p=Tick(w,new(GrabHeld:true));double start=p.Advanced.RopeGrip;
        for(int i=0;i<20;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimX:1,AimY:-1));
            Assert.Equal(8801,p.Advanced.AttachmentId);
        }
        Assert.True(p.Advanced.RopeGrip>start+.15);
        Assert.True(p.Bounds.Center.X>.2);
        Assert.InRange(TraversalGeometry.Length(p.Bounds.Center-w.GetSegmentedRope(8801)!.Position(p.Advanced.RopeGrip)),0,.025);
    }
    [Fact]
    public void SwingRopeWallContactRetainsGripAndAllowsReversal()
    {
        var zone=Anchor(MovementLaunchKind.SwingRope,0,7,5);
        var w=World(1.8,[zone],[new(2,new Aabb(new(1,-1),new(2,10)))]);
        var p=Tick(w,new(GrabHeld:true));Assert.Equal(8801,p.Advanced.AttachmentId);
        double grip=p.Advanced.RopeGrip,furthest=0;
        for(int i=0;i<120;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimX:1));
            Assert.Equal(8801,p.Advanced.AttachmentId);
            Assert.Equal(grip,p.Advanced.RopeGrip,10);
            Assert.True(p.Bounds.Right<=1.00001);
            furthest=Math.Max(furthest,p.Bounds.Right);
        }
        Assert.True(furthest>.94); // Actually approached the obstruction.
        double leftmost=p.Bounds.Center.X;
        for(int i=0;i<60;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimX:-1));
            Assert.Equal(8801,p.Advanced.AttachmentId);
            Assert.True(p.Bounds.Right<=1.00001);
            leftmost=Math.Min(leftmost,p.Bounds.Center.X);
        }
        Assert.True(leftmost<.3);
        Assert.Equal(0,Tick(w).Advanced.AttachmentId);
    }
    [Fact]
    public void SwingRopeOneWayLandingRetainsGripAndAllowsClimbingAway()
    {
        // The solid-body proxy does not see selective one-way surfaces;
        // this exercises the motor's actual retained-block path.
        var zone=Anchor(MovementLaunchKind.SwingRope,0,7,5.5);
        var platform=new MovementLaunchZone(8802,MovementLaunchKind.OneWay,
            new Aabb(new(-3,1.75),new(3,2)),default);
        var w=World(2.1,[zone,platform]);
        var p=Tick(w,new(GrabHeld:true));Assert.Equal(8801,p.Advanced.AttachmentId);
        for(int i=0;i<60;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimY:-1));
            Assert.Equal(8801,p.Advanced.AttachmentId);
            Assert.True(p.Bounds.Bottom>=1.99999);
        }
        Assert.InRange(p.Bounds.Bottom,1.99999,2.02);
        double grip=p.Advanced.RopeGrip;
        for(int i=0;i<24;i++)
        {
            p=Tick(w,new(GrabHeld:true,AimY:1));
            Assert.Equal(8801,p.Advanced.AttachmentId);
        }
        Assert.True(p.Advanced.RopeGrip<grip-.1);
        Assert.True(p.Bounds.Bottom>2.5);
        Assert.Equal(0,Tick(w,new(GrabHeld:true),jump:true).Advanced.AttachmentId);
    }
    [Fact]
    public void SwingRopeRiderContactProxyKeepsGripAboveSolidFloor()
    {
        var r=new SegmentedRope(Anchor(MovementLaunchKind.SwingRope,0,4,3.7));
        var floor=RotatedShape.FromAabb(new Aabb(new(-10,-2),new(10,0)));
        var rider=new RopeActor(new Aabb(new(-.3,0),new(.3,1.4)),default,1,0);
        for(int i=0;i<60;i++)r=r.Advance(1d/60,-20,new AdvancedMovementSettings(),[floor],[rider]);
        Assert.True(r.Position(1).Y>=.699);
        Assert.Equal(r.Definition.Bounds.Center,r.Points[0]);
        Assert.All(r.Points,p=>Assert.True(p.Y>=.07499));
    }
    [Fact]
    public void FreeRopeYieldsToWalkingPlayerAndContinuesAfterPassing()
    {
        var zone=Anchor(MovementLaunchKind.SwingRope,0,4,3.3);
        var w=World(0,[zone],x:-1.5);var initial=w.GetSegmentedRope(8801)!;
        var max=0d;WorldPlayerSnapshot p=default;
        for(int i=0;i<60;i++)
        {
            p=Tick(w,new(AimX:1),HorizontalDirection.Right);
            Assert.Equal(0,p.Advanced.AttachmentId);
            var rope=w.GetSegmentedRope(8801)!;
            max=Math.Max(max,rope.Points.Max(v=>Math.Abs(v.X)));
            Assert.Equal(zone.Bounds.Center,rope.Points[0]);
        }
        Assert.True(p.Bounds.Center.X>1);Assert.True(max>.2);
        Assert.All(initial.Points,v=>Assert.Equal(0,v.X)); // staged values are immutable
    }
    [Fact]
    public void SegmentedRopeTailHasIndependentMotion()
    {
        var zone=Anchor(MovementLaunchKind.SwingRope,0,7,5);
        var r=new SegmentedRope(zone);var settings=new AdvancedMovementSettings();
        var floor=RotatedShape.FromAabb(new Aabb(new(-10,-2),new(10,0)));
        var actor=new RopeActor(new Aabb(new(-.3,3),new(.3,4.4)),Vector2D.Zero,.5,1);
        for(int i=0;i<60;i++)r=r.Advance(1d/60,-20,settings,[floor],[actor]);
        var grip=r.Position(.5);var tip=r.Points[^1];var anchor=r.Points[0];
        var upper=grip-anchor;var lower=tip-grip;
        Assert.True(Math.Abs(upper.X*lower.Y-upper.Y*lower.X)>.02); // not a single rigid pendulum
        Assert.Equal(zone.Bounds.Center,anchor);
        Assert.All(r.Points,p=>Assert.True(p.Y>=.074));
    }
    [Fact]
    public void RopeNodesYieldToSolidFloorAndOldSnapshotsRemainUnchanged()
    {
        var zone=Anchor(MovementLaunchKind.SwingRope,0,4,4);
        var initial=new SegmentedRope(zone);
        var r=initial;var settings=new AdvancedMovementSettings();
        var floor=RotatedShape.FromAabb(new Aabb(new(-10,-2),new(10,0)));
        for(int i=0;i<15;i++)r=r.Advance(1d/60,-20,settings,[floor],[]);
        Assert.Equal(zone.Bounds.Center,r.Points[0]);
        Assert.All(r.Points,p=>Assert.True(p.Y>=.07499));
        Assert.Equal(0,initial.Points[^1].Y,8);
    }
    [Fact]
    public void RejectedWorldTickDoesNotAdvanceCommittedRope()
    {
        var zone=Anchor(MovementLaunchKind.SwingRope,0,6.7,4);
        var w=World(2,[zone]);Tick(w,new(GrabHeld:true));
        var rope=w.GetSegmentedRope(8801);long tick=w.WorldTick;
        // Invalid aim reaches the staged player validation; nothing may commit.
        Assert.Throws<ArgumentOutOfRangeException>(()=>Tick(w,new(GrabHeld:false,AimX:2)));
        Assert.Equal(tick,w.WorldTick);Assert.Same(rope,w.GetSegmentedRope(8801));
    }
    [Fact]
    public void PullGrappleEndsWithoutAutoReattachingWhileHeld()
    {
        var w=World(0,[Anchor(MovementLaunchKind.GrapplePull,0,6.7,8)]);
        var p=Tick(w,new(GrabHeld:true));Assert.Equal(AdvancedMovementMode.GrapplePull,p.Advanced.Mode);
        for(int i=0;i<20;i++)p=Tick(w,new(GrabHeld:true));Assert.True(p.Bounds.Bottom>2);
        for(int i=0;i<100;i++)p=Tick(w,new(GrabHeld:true));Assert.Equal(0,p.Advanced.AttachmentId);
    }
    [Fact]
    public void GrappleRejectsOccludedAndOutOfRangeTargets()
    {
        var blocked=World(2,[Anchor(MovementLaunchKind.GrapplePull,4,3,8)],[new(2,new Aabb(new(1,0),new(2,8)))]);
        Assert.Equal(0,Tick(blocked,new(GrabHeld:true)).Advanced.AttachmentId);
        var distant=World(0,[Anchor(MovementLaunchKind.GrapplePull,20,8,4)]);
        Assert.Equal(0,Tick(distant,new(GrabHeld:true)).Advanced.AttachmentId);
    }
    [Fact]
    public void GrappleBodyCollisionEndsConstraintEvenWithClearCenterLine()
    {
        var w=World(0,[Anchor(MovementLaunchKind.GrapplePull,0,7,8)],[new(2,new Aabb(new(.2,3),new(1,4)))]);
        var p=Tick(w,new(GrabHeld:true));Assert.Equal(8801,p.Advanced.AttachmentId);
        for(int i=0;i<45;i++)p=Tick(w,new(GrabHeld:true));
        Assert.Equal(0,p.Advanced.AttachmentId);Assert.True(p.Bounds.Top<=3.00001);
    }
    private static MovementLaunchZone NearbyZip()=>new(8802,MovementLaunchKind.ZipLine,new Aabb(new(.65,1.8),new(6.65,3.8)),default);
    [Theory]
    [InlineData(MovementLaunchKind.Ladder)]
    [InlineData(MovementLaunchKind.ClimbRope)]
    public void FreshGrabTransfersClimbDirectlyToZipLine(MovementLaunchKind kind)
    {
        var w=World(3,[Climb(kind),NearbyZip()]);
        var p=Tick(w,new(AimY:1));Assert.Equal(8801,p.Advanced.AttachmentId);
        int jumps=p.Advanced.AirJumps,dashes=p.Advanced.AirDashes;
        double x=p.Bounds.Center.X;
        // Up may remain held at the ladder/cable junction. No jump or dismount tick.
        p=Tick(w,new(GrabHeld:true,AimY:1));
        Assert.Equal(8802,p.Advanced.AttachmentId);Assert.Equal(AdvancedMovementMode.ZipLine,p.Advanced.Mode);
        Assert.True(p.Bounds.Center.X>x);Assert.False(p.IsGrounded);
        for(int i=0;i<15;i++)
        {
            p=Tick(w,new(GrabHeld:true));Assert.Equal(8802,p.Advanced.AttachmentId);
            Assert.Equal(jumps,p.Advanced.AirJumps);Assert.Equal(dashes,p.Advanced.AirDashes);
        }
        Assert.True(p.Bounds.Center.X>.65);
    }
    [Theory]
    [InlineData(MovementLaunchKind.Ladder)]
    [InlineData(MovementLaunchKind.ClimbRope)]
    public void ExplicitZipGrabBeatsAutomaticClimbAtJunction(MovementLaunchKind kind)
    {
        var w=World(3,[Climb(kind),NearbyZip()]);
        var p=Tick(w,new(GrabHeld:true,AimY:1));
        Assert.Equal(8802,p.Advanced.AttachmentId);Assert.Equal(AdvancedMovementMode.ZipLine,p.Advanced.Mode);
    }
    [Theory]
    [InlineData(0)] // Cable disabled.
    [InlineData(1)] // Cable outside grab reach.
    [InlineData(2)] // Solid between climber and cable.
    [InlineData(3)] // Center line and destination clear; body's swept path blocked.
    public void RejectedZipHandoffPreservesClimb(int failure)
    {
        var zip=failure==1?NearbyZip() with {Bounds=new Aabb(new(3,1.8),new(9,3.8))}:NearbyZip();
        StaticAabbCollider[] extra=failure switch
        {
            2=>[new(2,new Aabb(new(.4,3.2),new(.5,4)))],
            3=>[new(2,new Aabb(new(.31,4.1),new(.34,4.3)))],
            _=>[]
        };
        var w=World(3,[Climb(MovementLaunchKind.Ladder),zip],extra,new AdvancedMovementSettings{ZipLineEnabled=failure!=0});
        var p=Tick(w,new(AimY:1));Assert.Equal(8801,p.Advanced.AttachmentId);
        double y=p.Bounds.Center.Y;
        p=Tick(w,new(GrabHeld:true,AimY:1));
        Assert.Equal(8801,p.Advanced.AttachmentId);Assert.Equal(AdvancedMovementMode.LadderClimb,p.Advanced.Mode);
        Assert.True(p.Bounds.Center.Y>y);
    }
    [Fact]
    public void HeldGrabDoesNotStealClimbUntilNewPress()
    {
        var w=World(1,[Climb(MovementLaunchKind.Ladder),NearbyZip()]);
        var p=Tick(w,new(GrabHeld:true,AimY:1));Assert.Equal(8801,p.Advanced.AttachmentId);
        for(int i=0;i<30;i++)p=Tick(w,new(GrabHeld:true,AimY:1));
        Assert.Equal(8801,p.Advanced.AttachmentId);
        Tick(w);p=Tick(w,new(GrabHeld:true));Assert.Equal(8802,p.Advanced.AttachmentId);
    }
    [Fact]
    public void ZipLineMovesAlongPathAndAutomaticallyDismounts()
    {
        var z=new MovementLaunchZone(8801,MovementLaunchKind.ZipLine,new Aabb(new(0,2),new(8,8)),default);
        var w=World(7.3,[z]);var p=Tick(w,new(GrabHeld:true));Assert.Equal(AdvancedMovementMode.ZipLine,p.Advanced.Mode);
        for(int i=0;i<240&&p.Advanced.AttachmentId!=0;i++)
        {
            p=Tick(w,new(GrabHeld:true));
            if(p.Advanced.AttachmentId!=0)Assert.InRange(Math.Abs(p.Bounds.Center.Y-(8-.75*p.Bounds.Center.X)),0,.02);
        }
        Assert.Equal(0,p.Advanced.AttachmentId);Assert.True(p.Bounds.Center.X>=7.98);Assert.True(p.Velocity.X>0);
    }
    [Fact]
    public void DisabledTargetAndRespawnClearAttachment()
    {
        var zone=Climb(MovementLaunchKind.Ladder);
        var w=World(0,[zone]);
        Assert.Equal(8801,Tick(w,new(AimY:1)).Advanced.AttachmentId);
        w.ConfigureAdvancedMovement(new AdvancedMovementSettings{LadderEnabled=false},[zone]);
        // Disabling the ladder must release it even with vertical input held.
        Assert.Equal(0,Tick(w,new(AimY:1)).Advanced.AttachmentId);
        Assert.Equal(0,Tick(w,new(AimY:1)).Advanced.AttachmentId);
        w.ConfigureAdvancedMovement(new AdvancedMovementSettings(),[zone]);
        Tick(w); // Clear vertical input and any automatic regrab lock.
        Assert.Equal(0,Tick(w,new(GrabHeld:true)).Advanced.AttachmentId);
        Assert.Equal(8801,Tick(w,new(AimY:1)).Advanced.AttachmentId);
        w.RespawnPlayer(1,new Aabb(new(-.3,0),new(.3,1.4)));
        Assert.Equal(0,w.GetPlayer(1).Advanced.AttachmentId);
    }
    [Theory]
    [InlineData(30)] [InlineData(144)]
    public void AttachmentReplayIsIndependentOfRenderCadence(int fps)
    {
        WorldSession Create()=>World(2,[Anchor(MovementLaunchKind.SwingRope,0,6.7,4)]);
        void Advance(WorldSession w)=>Tick(w,new(GrabHeld:w.WorldTick<90,AimX:w.WorldTick<45?1:-1));
        var expected=Create();for(int i=0;i<120;i++)Advance(expected);
        var actual=Create();var scheduler=new FixedTickScheduler();long prev=0,end=2*TimeSpan.TicksPerSecond;int frame=0;
        while(prev<end){long next=Math.Min(end,(long)++frame*TimeSpan.TicksPerSecond/fps);scheduler.BeginUpdate(TimeSpan.FromTicks(next-prev));prev=next;while(scheduler.TryConsumeTick())Advance(actual);}
        Assert.Equal(120L,actual.WorldTick);Assert.Equal(expected.GetPlayer(1),actual.GetPlayer(1));
        Assert.Equal(expected.GetSegmentedRope(8801)!.Points.ToArray(),actual.GetSegmentedRope(8801)!.Points.ToArray());
    }
    [Fact]
    public void AuthoredAttachmentLevelsImportUsingActualRegistry()
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!Directory.Exists(Path.Combine(root,"Content","Levels")))root=Directory.GetParent(root)?.FullName;
        Assert.NotNull(root);
        var catalog=new HashSet<string>();
        foreach(string file in Directory.GetFiles(Path.Combine(root!,"Content","Levels"),"CM02_*.ldtk"))
        {
            var imported=LdtkConnectedWorldCatalog.FromFile(file);
            foreach(var level in imported.Levels.Values.Where(l=>GameLevelIds.IsAttachmentMovementLab(l.LevelId)))
            {catalog.Add(level.LevelId);Assert.Contains(level.Imported.World.MovementLaunchZones,z=>TraversalGeometry.IsTarget(z.Kind));Assert.All(level.Imported.World.MovementLaunchZones,z=>Assert.True(TraversalGeometry.Valid(z)));}
        }
        Assert.Equal(8,catalog.Count);
    }
    [Theory]
    [InlineData(MovementLaunchKind.SwingRope,12)]
    [InlineData(MovementLaunchKind.SwingPole,1)]
    public void AuthoredSwingsShareChainAndArbitraryGrip(MovementLaunchKind kind,int links)
    {
        var z=Anchor(kind,0,10,6) with {SwingSegments=links};
        var chain=new SegmentedRope(z);
        Assert.Equal(links,chain.LinkCount);Assert.Equal(6,chain.TotalLength,8);
        var hit=chain.ClosestGrip(chain.Position(.5));Assert.Equal(.5,hit.Grip,8);
        Assert.Equal(z.Bounds.Center,chain.Points[0]);
        Assert.True(chain.Points[^1].Y<10);
        var next=chain.ClimbGrip(.5,1,4,1d/60);
        Assert.True(next<.5);
    }
    private static MovementLaunchZone Vault()=>new(8801,MovementLaunchKind.PoleVault,
        new Aabb(new(-3,.25),new(3,2)),new(1.2,.15));
    private static StaticAabbCollider[] VaultDecks()=>[
        new(2,new Aabb(new(-8,0),new(-2,2))),new(3,new Aabb(new(2,0),new(8,2)))];
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VaultCrossesOnOnePressAndDropsAtOtherDeck(bool fromLeft)
    {
        var z=Vault();double start=fromLeft?-3:3,end=-start;
        var w=World(2,[z],VaultDecks(),x:start);
        var p=Tick(w);int jumps=p.Advanced.AirJumps,dashes=p.Advanced.AirDashes;
        Assert.Null(w.GetSegmentedRope(z.Id));Assert.False(TraversalGeometry.IsSwing(z.Kind));
        p=Tick(w,new(GrabHeld:true));Assert.Equal(AdvancedMovementMode.PoleVault,p.Advanced.Mode);
        double apex=p.Bounds.Bottom;
        for(int i=0;i<90&&p.Advanced.AttachmentId!=0;i++)
        {
            // Releasing grab, opposing aim and pressing dash do not steer or cancel the authored arc.
            p=Tick(w,new(AimX:fromLeft?-1:1,DashPressed:i==15),jump:i==25);
            apex=Math.Max(apex,p.Bounds.Bottom);
        }
        Assert.Equal(0,p.Advanced.AttachmentId);Assert.True(apex>3);
        Assert.InRange(Math.Abs(p.Bounds.Center.X-end),0,.02);
        Assert.InRange(Math.Abs(p.Velocity.X),0,.01);
        Assert.Equal(jumps,p.Advanced.AirJumps);Assert.Equal(dashes,p.Advanced.AirDashes);
        for(int i=0;i<30;i++)p=Tick(w);
        Assert.InRange(Math.Abs(p.Bounds.Bottom-2),0,.01);
        Assert.InRange(Math.Abs(p.Bounds.Center.X-end),0,.02);
    }
    [Fact]
    public void VaultCannotStartWhenBlockedDisabledAirborneOrOutsideApproach()
    {
        var z=Vault();var decks=VaultDecks();
        var blocked=World(2,[z],[..decks,new StaticAabbCollider(4,new Aabb(new(-.5,3.5),new(.5,6)))],x:-3);
        Tick(blocked);Assert.Equal(0,Tick(blocked,new(GrabHeld:true)).Advanced.AttachmentId);
        var disabled=World(2,[z],decks,new AdvancedMovementSettings{PoleVaultEnabled=false},x:-3);
        Tick(disabled);Assert.Equal(0,Tick(disabled,new(GrabHeld:true)).Advanced.AttachmentId);
        var airborne=World(2.2,[z],decks,x:-3);
        Assert.Equal(0,Tick(airborne,new(GrabHeld:true)).Advanced.AttachmentId);
        var far=World(2,[z],decks,x:-5);
        Tick(far);Assert.Equal(0,Tick(far,new(GrabHeld:true)).Advanced.AttachmentId);
    }
    [Fact]
    public void VaultHoldDoesNotRetriggerAndDisableReleasesSafely()
    {
        var z=Vault();var w=World(2,[z],VaultDecks(),x:-3);Tick(w);
        Assert.Equal(z.Id,Tick(w,new(GrabHeld:true)).Advanced.AttachmentId);
        for(int i=0;i<120;i++)Tick(w,new(GrabHeld:true));
        var p=w.GetPlayer(1);Assert.Equal(0,p.Advanced.AttachmentId);Assert.InRange(Math.Abs(p.Bounds.Center.X-3),0,.02);
        Tick(w);Assert.Equal(z.Id,Tick(w,new(GrabHeld:true)).Advanced.AttachmentId);
        for(int i=0;i<20;i++)Tick(w);
        w.ConfigureAdvancedMovement(new AdvancedMovementSettings{PoleVaultEnabled=false},[z]);
        p=Tick(w);Assert.Equal(0,p.Advanced.AttachmentId);Assert.InRange(Math.Abs(p.Velocity.X),0,.01);
    }
    [Fact]
    public void VaultArcIsReversibleAndKeepsConstantRadius()
    {
        var z=Vault();var pivot=TraversalGeometry.VaultPivot(z);
        double radius=TraversalGeometry.Length(TraversalGeometry.VaultEndpoint(z,true,1.4)-pivot);
        for(int i=0;i<=100;i++)
        {
            double t=i/100d;var a=TraversalGeometry.VaultArc(z,true,1.4,t);
            var b=TraversalGeometry.VaultArc(z,false,1.4,1-t);
            Assert.InRange(TraversalGeometry.Length(a-b),0,1e-8);
            Assert.Equal(radius,TraversalGeometry.Length(a-pivot),8);
        }
    }
    [Fact]
    public void RigidPoleInteriorCannotPassThroughWallWhileTipIsClear()
    {
        var z=Anchor(MovementLaunchKind.SwingPole,0,8,6);var chain=new SegmentedRope(z);
        var wall=RotatedShape.FromAabb(new Aabb(new(.9,4.5),new(1.2,5.5)));
        var actor=new RopeActor(new Aabb(new(-.3,1.3),new(.3,2.7)),default,1,1);
        for(int i=0;i<90;i++)
        {
            chain=chain.Advance(1d/60,-20,new AdvancedMovementSettings(),[wall],[actor]);
            var a=chain.Points[0];var b=chain.Points[1];var d=b-a;
            Assert.Equal(6,TraversalGeometry.Length(d),8);
            var shape=RotatedShape.Box((a+b)*.5,new(3,.075),Math.Atan2(d.Y,d.X));
            Assert.True(RotatedCollision.Query(wall,shape).Separation>=-1e-5);
        }
        Assert.True(chain.Points[1].X>.1);
    }
    [Fact]
    public void FlexibleGrappleChainExistsOnlyForAcceptedAttachment()
    {
        var z=Anchor(MovementLaunchKind.GrappleSwing,0,6.7,8) with {SwingSegments=12};
        var w=World(2,[z]);Assert.Null(w.GetSegmentedRope(z.Id));
        var p=Tick(w,new(GrabHeld:true));Assert.Equal(z.Id,p.Advanced.AttachmentId);
        var chain=w.GetSegmentedRope(z.Id)!;Assert.Equal(12,chain.LinkCount);Assert.Equal(4,chain.TotalLength,7);
        Assert.Equal(1,p.Advanced.RopeGrip,8);
        p=Tick(w,new(GrabHeld:true,AimY:1));Assert.True(p.Advanced.RopeGrip<1);
        p=Tick(w);Assert.Equal(0,p.Advanced.AttachmentId);Assert.Null(w.GetSegmentedRope(z.Id));
    }
    [Fact]
    public void DisabledDashDoesNotReleaseAttachedPoleAndDisabledPoleDoes()
    {
        var z=Anchor(MovementLaunchKind.SwingPole,0,6.7,4);var w=World(2,[z],settings:new AdvancedMovementSettings{DashEnabled=false});
        Assert.Equal(z.Id,Tick(w,new(GrabHeld:true)).Advanced.AttachmentId);
        Assert.Equal(z.Id,Tick(w,new(GrabHeld:true,DashPressed:true)).Advanced.AttachmentId);
        w.ConfigureAdvancedMovement(new AdvancedMovementSettings{DashEnabled=false,PoleSwingEnabled=false},[z]);
        Assert.Equal(0,Tick(w,new(GrabHeld:true)).Advanced.AttachmentId);
        Assert.NotNull(w.GetSegmentedRope(z.Id)); // feature lock does not delete world object
    }
    [Fact]
    public void DisabledAbilitiesDoNotReplaceOrdinaryMovement()
    {
        var disabled=new AdvancedMovementSettings{DashEnabled=false,GlideEnabled=false,CrouchEnabled=false,SlideEnabled=false,AirJumpEnabled=false};
        var w=World(0,[],settings:disabled);
        var p=Tick(w,new(Crouch:true,DashPressed:true));Assert.False(p.Advanced.ReducedHeight);Assert.Equal(0,p.Advanced.ActionTicks);
        p=Tick(w,jump:true);Assert.Equal(1,p.JumpsStarted);
        for(int i=0;i<5;i++)p=Tick(w);
        p=Tick(w,jump:true);Assert.Equal(1,p.JumpsStarted);Assert.Equal(0,p.Advanced.AirJumps);
        var falling=World(10,[],settings:disabled);Tick(falling);
        p=Tick(falling,new(GlideHeld:true));Assert.NotEqual(AdvancedMovementMode.Glide,p.Advanced.Mode);
    }
    [Fact]
    public void BounceAndPogoCanBeDisabledIndependently()
    {
        var b=new MovementLaunchZone(8801,MovementLaunchKind.Bounce,new Aabb(new(-1,-.1),new(1,2)),new(0,13));
        var pogo=b with {Kind=MovementLaunchKind.Pogo};
        var noBounce=new AdvancedMovementSettings{BounceEnabled=false};
        Assert.NotEqual(AdvancedMovementMode.Bounce,Tick(World(0,[b],settings:noBounce)).Advanced.Mode);
        var w=World(1,[pogo],settings:noBounce);Tick(w);Assert.Equal(AdvancedMovementMode.Bounce,Tick(w,new(PogoPressed:true)).Advanced.Mode);
        var noPogo=new AdvancedMovementSettings{PogoEnabled=false};
        Assert.Equal(AdvancedMovementMode.Bounce,Tick(World(0,[b],settings:noPogo)).Advanced.Mode);
        w=World(1,[pogo],settings:noPogo);Tick(w);Assert.NotEqual(AdvancedMovementMode.Bounce,Tick(w,new(PogoPressed:true)).Advanced.Mode);
    }
    [Fact]
    public void AttachmentTickWorkloadReport()
    {
        var rows=new List<string>{"workload,ticks,mean_ms,p95_ms,bytes_per_tick,substeps,attached_ticks"};
        foreach(string workload in new[]{"ordinary-fall","free-rope","rope-swing","pole-swing","scripted-vault","grapple-swing"})
        {
            bool swing=workload.EndsWith("-swing",StringComparison.Ordinal);
            var kind=workload switch {"pole-swing"=>MovementLaunchKind.SwingPole,"scripted-vault"=>MovementLaunchKind.PoleVault,"grapple-swing"=>MovementLaunchKind.GrappleSwing,_=>MovementLaunchKind.SwingRope};
            var z=kind==MovementLaunchKind.PoleVault?Vault():Anchor(kind,0,6.7,4);
            var w=kind==MovementLaunchKind.PoleVault?World(2,[z],VaultDecks(),x:-3):World(2,workload=="ordinary-fall"?[]:[z]);
            if(kind==MovementLaunchKind.PoleVault)Tick(w);
            var times=new double[120];long bytes=0,substeps=0,attached=0;
            for(int i=0;i<times.Length;i++)
            {
                long alloc=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();
                var p=Tick(w,new(GrabHeld:swing||kind==MovementLaunchKind.PoleVault&&i==0,AimX:i<60?1:-1));
                times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;bytes+=GC.GetAllocatedBytesForCurrentThread()-alloc;
                substeps+=p.SurfaceSubsteps;if(p.Advanced.AttachmentId!=0)attached++;
            }
            if(swing||kind==MovementLaunchKind.PoleVault)Assert.True(attached>0);
            Array.Sort(times);rows.Add(FormattableString.Invariant($"{workload},{times.Length},{times.Average():F6},{times[113]:F6},{bytes/(double)times.Length:F1},{substeps},{attached}"));
        }
        string? dir=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR");
        if(!string.IsNullOrEmpty(dir)){Directory.CreateDirectory(dir);File.WriteAllLines(Path.Combine(dir,"CM02_attachment_tick_workload.csv"),rows);}
    }
    [Fact]
    public void AttachmentLevelsHaveOwnDiscoverableMenu()
    {
        Assert.Equal(8,GameLevelIds.AttachmentMovementLabs.Count);
        var catalog=GameLevelMenuCatalog.WithDiscoveredLevels(GameLevelIds.AttachmentMovementLabs);
        Assert.Equal(8,catalog.Count(i=>GameLevelIds.IsAttachmentMovementLab(i.Destination?.LevelId)));
        Assert.Contains(GameLevelMenuCatalog.Primary(catalog),i=>i.Command==GameUiCommand.OpenAttachmentLevels);
        Assert.DoesNotContain(GameLevelMenuCatalog.Primary(catalog),i=>i.Command==GameUiCommand.OpenMovementLevels);
    }
}
