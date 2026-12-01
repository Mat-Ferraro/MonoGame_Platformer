using System.Runtime.ExceptionServices;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gameplay.Abilities;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02SurfaceLocomotionTests
{
    private static Aabb Box(double x,double bottom,double halfWidth=.3,double height=1.4)=>new(new(x-halfWidth,bottom),new(x+halfWidth,bottom+height));
    private static WorldSession World(StaticAabbCollider[] terrain,MovingPlatformTrajectory[]? paths=null)
    {
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        return new WorldSession(terrain,paths??[],motion,motion,jump,-20,releaseConstraints:new JumpReleaseConstraints(.7));
    }
    private static StaticAabbCollider Floor()=>new(1,new(new(-20,-2),new(20,0)));
    private static StaticAabbCollider Shape(int id,RotatedShape shape)=>StaticAabbCollider.FromShape(id,shape);
    private static RotatedShape Ramp()=>RotatedShape.Polygon(new(0,0),new ConvexPolygon(new Vector2D[]{new(-4,-1),new(4,-1),new(4,3)}));
    private static WorldPlayerCommand[] Input(HorizontalDirection direction=HorizontalDirection.Neutral,bool jump=false,bool release=false)=>[new(1,direction,jump,release)];
    private static void Separated(WorldSession w)
    {
        var p=RotatedShape.FromAabb(w.GetPlayer(1).Bounds);
        foreach(var s in w.StaticColliders)Assert.True(RotatedCollision.Query(p,s.CollisionShape??RotatedShape.FromAabb(s.Bounds)).Separation>=-1e-7,$"Terrain {s.Id}");
        foreach(var s in w.MovingPlatforms)Assert.True(RotatedCollision.Query(p,s.CollisionShape??RotatedShape.FromAabb(s.Bounds)).Separation>=-1e-7,$"Platform {s.PlatformId}");
        if(w.DynamicBodies is {} bodies)foreach(var b in bodies.Bodies.Where(DynamicBodyWorld.CharacterSolid))Assert.True(RotatedCollision.Query(p,b.Shape).Separation>=-1e-7,$"Body {b.Id.LocalId}");
    }
    private static Aabb On(RotatedShape s,double x)
    {
        var b=Box(x,s.Bounds.Top+1);var probe=CharacterSurfaceQuery.ProbeGround(b,s,s.Bounds.Height+2);
        Assert.Equal(SurfaceProbeStatus.Hit,probe.Status);Assert.True(probe.Walkable);
        return b.Translated(new(0,-probe.Distance+2e-8));
    }
    [Fact]
    public void WalkUphillDownhillWithoutRepeatedLandings()
    {
        var ramp=Ramp();var w=World([Shape(2,ramp)]);w.AddPlayer(1,On(ramp,-.5));
        var initial=w.GetPlayer(1).Bounds.Center;int landings=0;
        for(int i=0;i<22;i++){landings+=w.Step(Input(HorizontalDirection.Right)).Events.Count(e=>e.Kind==WorldGameplayEventKind.Landed);Separated(w);Assert.True(w.GetPlayer(1).IsGrounded);}
        var high=w.GetPlayer(1).Bounds.Center;Assert.True(high.X>initial.X+.4);Assert.True(high.Y>initial.Y+.2);
        for(int i=0;i<28;i++){landings+=w.Step(Input(HorizontalDirection.Left)).Events.Count(e=>e.Kind==WorldGameplayEventKind.Landed);Separated(w);Assert.True(w.GetPlayer(1).IsGrounded);}
        Assert.True(w.GetPlayer(1).Bounds.Center.Y<high.Y-.2);Assert.Equal(0,landings);
    }
    [Fact]
    public void CurveSupportAndJumpUseTrueCircle()
    {
        var circle=RotatedShape.Circle(new(0,0),4);var w=World([Shape(2,circle)]);w.AddPlayer(1,On(circle,-1));
        for(int i=0;i<30;i++){w.Step(Input(HorizontalDirection.Right));Separated(w);Assert.True(w.GetPlayer(1).IsGrounded);}
        Assert.True(w.GetPlayer(1).Bounds.Center.X>0);
        w.Step(Input(jump:true));Assert.True(w.GetPlayer(1).JumpStartedThisTick);Assert.False(w.GetPlayer(1).IsGrounded);
        for(int i=0;i<9;i++){w.Step(Input());Separated(w);}
        Assert.True(w.GetPlayer(1).Velocity.Y>0);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ShapedElevatorCarriesUprightPlayer(bool rotating)
    {
        var shape=rotating?RotatedShape.Box(new(0,3),new(4,.25)):RotatedShape.Polygon(new(0,3),ConvexPolygon.RoundedCapsule(3,.5,.005));
        var path=MovingPlatformTrajectory.ForShape(8,shape,new(1,2),2,rotating ? .15 : 0);
        var w=World([Floor()],[path]);w.AddPlayer(1,On(shape,0));var initial=w.GetPlayer(1).Bounds.Center;
        for(int i=0;i<30;i++){w.Step(Input());Separated(w);Assert.True(w.GetPlayer(1).IsGrounded);Assert.Equal(8,w.GetPlayer(1).MovingSupportId);}
        var final=w.GetPlayer(1).Bounds.Center;Assert.True(final.Y>initial.Y+.3);Assert.True(final.X>initial.X+.05);
    }
    [Fact]
    public void ShapedSpawnChecksActualGeometryNotEnvelope()
    {
        var c=RotatedShape.Circle(default,2);var w=World([Shape(2,c)]);
        w.AddPlayer(1,Box(1.85,1.7,.1,.25)); // Inside the envelope, outside the actual disk.
        Assert.False(w.TryRespawnPlayer(1,Box(0,-.2),out var reason));Assert.Contains("TERRAIN 2",reason);Separated(w);
    }
    [Fact]
    public void ShapedPlatformCrushReturnsOutcomeRatherThanThrowing()
    {
        var top=RotatedShape.Box(new(0,3),new(2,.25));var path=MovingPlatformTrajectory.ForShape(8,top,new(0,-2),1);
        var w=World([Floor()],[path]);w.ConfigureCrushLifecycle(WorldCrushPolicy.Death,new());w.AddPlayer(1,Box(0,0));
        int thread=Environment.CurrentManagedThreadId;var faults=new List<Exception>();EventHandler<FirstChanceExceptionEventArgs> listener=(_,e)=>{if(Environment.CurrentManagedThreadId==thread&&e.Exception is CharacterCrushException)faults.Add(e.Exception);};
        AppDomain.CurrentDomain.FirstChanceException+=listener;
        bool crushed=false;
        try{for(int i=0;i<60&&!crushed;i++)crushed=w.Step(Input()).Events.Any(e=>e.Kind==WorldGameplayEventKind.PlayerCrushed);}
        finally{AppDomain.CurrentDomain.FirstChanceException-=listener;}
        Assert.True(crushed);Assert.Empty(faults);
    }
    private static PhysicsMaterialCatalog Materials()=>new([new PhysicsMaterial("Default",.8,.6,0,1,0)]);
    [Fact]
    public void RotatingDiskIsCharacterSolidAndPushCommitsSameTick()
    {
        var w=World([Floor(),Shape(2,RotatedShape.Circle(new(50,50),1))]);
        w.InstallDynamicBodies(Materials(),[new WorldDynamicBodyFixtures.Fixture{Id=1,Material="Default",X=2,Y=.5,Mass=1,RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,ShapeCharacterCoupling=true,CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Character}]);
        w.AddPlayer(1,Box(0,0));w.SetCharacterPushForce(30);
        bool pushed=false;
        for(int i=0;i<45;i++)
        {
            w.Step(Input(HorizontalDirection.Right));Separated(w);
            if(w.DynamicBodies!.LastSurfaceImpulsePushes>0)
            {
                if(!pushed)Assert.True(w.DynamicBodies.Get(1).Velocity.X>0);
                pushed=true;
                Assert.Equal(Vector2D.Zero,w.DynamicBodies.Get(1).PendingForce);
                Assert.Equal(0,w.DynamicBodies.Get(1).Angular.PendingTorque);
            }
        }
        Assert.True(pushed);Assert.True(w.DynamicBodies!.Get(1).Bounds.Center.X>2.1);Assert.True(w.DynamicBodies.CharacterPushes>0);
        Assert.True(w.DynamicBodies.UnifiedContactDomainEnabled);
    }
    [Fact]
    public void SleepingFlatBodyWakesOnImpulseAndSupportRemoval()
    {
        var world=new DynamicBodyWorld([Floor()],Materials());
        world.Add(new(new(PhysicalBodyKind.Dynamic,1),new(.5,.5),"Default",1),new DynamicBodySettings{AllowSleep=true,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic)},new(0,.5));
        for(int i=0;i<90;i++)world.Advance(1d/60,-20);
        Assert.True(world.Get(1).Sleeping);Assert.Equal(1,world.SleepingBodies);world.ApplyImpulse(1,new(2,0));Assert.False(world.Get(1).Sleeping);
        world.Advance(1d/60,-20);Assert.True(world.Get(1).Bounds.Center.X>0);
        for(int i=0;i<240;i++)world.Advance(1d/60,-20);
        Assert.True(world.Get(1).Sleeping);world.SetExcluded(1,1,true);world.Advance(1d/60,-20);Assert.False(world.Get(1).Sleeping);Assert.True(world.Get(1).Velocity.Y<0);
    }
    [Fact]
    public void ConcaveValleySeamTraversalRemainsSupported()
    {
        // Two convex pieces share the exact low point and a vertical edge.
        var left=RotatedShape.Polygon(new(-2,0),new ConvexPolygon(new Vector2D[]{new(-2,-1),new(2,-1),new(2,0),new(-2,2)}));
        var right=RotatedShape.Polygon(new(2,0),new ConvexPolygon(new Vector2D[]{new(-2,-1),new(2,-1),new(2,2),new(-2,0)}));
        // Center the envelopes, preserving the shared slope endpoints at x=0.
        left=left.WithPose(left.Center+new Vector2D(-2,.5)-left.Bounds.Center,0);
        right=right.WithPose(right.Center+new Vector2D(2,.5)-right.Bounds.Center,0);
        var w=World([Shape(2,left),Shape(3,right)]);w.AddPlayer(1,On(left,-1.5));int landings=0;
        for(int i=0;i<65;i++){landings+=w.Step(Input(HorizontalDirection.Right)).Events.Count(e=>e.Kind==WorldGameplayEventKind.Landed);Separated(w);}
        Assert.True(w.GetPlayer(1).Bounds.Center.X>.5);Assert.Equal(0,landings);Assert.True(w.GetPlayer(1).IsGrounded);
    }
    [Fact]
    public void ShapeTracePreservesEndpointAndPointVelocity()
    {
        var a=RotatedShape.Box(default,new(2,.25));var b=a.WithPose(new(1,0),.2);
        var path=MovingPlatformTrajectory.FromShapeTickMotion(8,[new MovingPlatformSample(8,a.Bounds,new(1,0),0){CollisionShape=a,AngularVelocity=.2},new MovingPlatformSample(8,b.Bounds,new(1,0),1){CollisionShape=b,AngularVelocity=.2}]);
        Assert.Equal(a,path.Evaluate(0).CollisionShape);Assert.Equal(b,path.Evaluate(1).CollisionShape);
        var mid=path.Evaluate(.5);Assert.Equal(.1,mid.CollisionShape!.Angle,12);Assert.Equal(new Vector2D(.5,0),mid.CollisionShape.Center);
        Assert.Equal(.2,mid.AngularVelocity,12);Assert.Equal(1,mid.PointVelocity(mid.CollisionShape.Center).X,12);
    }
    [Fact]
    public void TraceProjectionSpeedIsNotPhysicalContactVelocity()
    {
        var a=RotatedShape.Box(default,new(1,.5));var b=a.WithPose(new(0,.01),.02);
        const double dt=1e-8;
        var path=MovingPlatformTrajectory.FromShapeTickMotion(8,[new MovingPlatformSample(8,a.Bounds,new(0,2),0){CollisionShape=a,AngularVelocity=.25},new MovingPlatformSample(8,b.Bounds,new(0,2),dt){CollisionShape=b,AngularVelocity=.25}]);
        var sample=path.Evaluate(dt/2);
        Assert.Equal(new Vector2D(0,2),sample.Velocity);Assert.Equal(.25,sample.AngularVelocity);
        Assert.True(path.GeometricPointSpeed(dt/2)>100000);Assert.Equal(b,path.Evaluate(dt).CollisionShape);
        Assert.Equal(dt/2,path.TimeUntilNextTurn(dt/2));
    }
    [Theory]
    [InlineData(-1)] [InlineData(1)]
    public void CircleWallApproachAndJumpDoNotLaunchCharacter(int side)
    {
        var disk=RotatedShape.Circle(new(0,2),2);var w=World([Floor(),Shape(2,disk)]);
        w.AddPlayer(1,Box(side*3.5,0));
        var dir=side<0?HorizontalDirection.Right:HorizontalDirection.Left;
        var timings=new List<string>{"tick,phase,full_world_step_ms,player_substeps,player_y,vy"};
        void TimedStep(string phase,bool jump=false)
        {
            long t=System.Diagnostics.Stopwatch.GetTimestamp();w.Step(Input(dir,jump));
            double ms=System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;var state=w.GetPlayer(1);
            timings.Add(FormattableString.Invariant($"{w.WorldTick},{phase},{ms:F6},{state.SurfaceSubsteps},{state.Bounds.Bottom:F6},{state.Velocity.Y:F6}"));
        }
        for(int i=0;i<60;i++)
        {
            TimedStep("approach");Separated(w);
            Assert.InRange(w.GetPlayer(1).SurfaceSubsteps,1,32);
            Assert.True(w.GetPlayer(1).Bounds.Bottom<.05,"Steep side must not lift a grounded character.");
        }
        double start=w.GetPlayer(1).Bounds.Bottom,max=start;
        TimedStep("jump",true);Assert.True(w.GetPlayer(1).JumpStartedThisTick);
        for(int i=0;i<75;i++)
        {
            TimedStep("flight");Separated(w);max=Math.Max(max,w.GetPlayer(1).Bounds.Bottom);
            Assert.InRange(w.GetPlayer(1).SurfaceSubsteps,1,32);
        }
        Assert.InRange(max-start,1.5,2.05);
        string? target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR");
        if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,$"PB02_circle_jump_{side}.csv"),timings);}
    }
    [Theory]
    [InlineData(-2.1)] [InlineData(2.1)]
    public void CircleGroundProbeHandlesVerticalTangentWithoutIterativeSweep(double x)
    {
        var disk=RotatedShape.Circle(default,2);var box=Box(x,3,.1,.5);
        var hit=CharacterSurfaceQuery.ProbeGround(box,disk,4);
        Assert.Equal(SurfaceProbeStatus.Hit,hit.Status);Assert.False(hit.Walkable);
        Assert.Equal(3,hit.Distance,7);Assert.Equal(0,hit.Normal.Y,7);
    }
    [Fact]
    public void DistantHighFrequencyShapeTraceDoesNotSubdivideCharacterMotion()
    {
        var floor=Floor();var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var motor=new CharacterMovementController(Box(0,0),[floor],motion,motion,jump,-20);
        const double dt=1d/60;
        var samples=Enumerable.Range(0,101).Select(i=>{
            var s=RotatedShape.Circle(new(100+i*.0001,10),.5);
            return new MovingPlatformSample(8,s.Bounds,default,dt*i/100){CollisionShape=s};
        }).ToArray();
        motor.UseSurfaceGeometry([floor],[MovingPlatformTrajectory.FromShapeTickMotion(8,samples)]);
        motor.Step(dt,HorizontalDirection.Right,false);
        Assert.InRange(motor.LastSurfaceSubsteps,1,6);
    }
    private static RotatedShape SteepRamp(double angle)
    {
        double rise=4*Math.Tan(angle*Math.PI/180);
        var shape=RotatedShape.Polygon(default,new ConvexPolygon(new Vector2D[]{new(-2,0),new(2,0),new(2,rise)}));
        return shape.WithPose(shape.Center+new Vector2D(0,rise/2)-shape.Bounds.Center,0);
    }
    [Theory]
    [InlineData(60,45)] [InlineData(76,75)]
    public void ExcessiveSlopeBlocksGroundedWalking(double angle,double limit)
    {
        var ramp=SteepRamp(angle);var w=World([Floor(),Shape(2,ramp)]);
        w.SurfaceMaxSlopeDegrees=limit;w.AddPlayer(1,Box(-3,0));
        for(int i=0;i<90;i++)
        {
            w.Step(Input(HorizontalDirection.Right));Separated(w);
            var player=w.GetPlayer(1);
            Assert.InRange(player.Bounds.Bottom,-1e-7,.05);
            Assert.True(player.Velocity.X>=-1e-7,"A stationary steep face must not create backward speed.");
        }
        Assert.InRange(w.GetPlayer(1).Bounds.Center.X,-2.45,-2.25);
    }
    [Fact]
    public void RaisingSlopeLimitAllowsSameRampToBeClimbed()
    {
        var ramp=SteepRamp(60);var w=World([Floor(),Shape(2,ramp)]);
        w.SurfaceMaxSlopeDegrees=75;w.AddPlayer(1,Box(-3,0));
        for(int i=0;i<90;i++){w.Step(Input(HorizontalDirection.Right));Separated(w);}
        Assert.True(w.GetPlayer(1).Bounds.Bottom>1);
        Assert.True(w.GetPlayer(1).Bounds.Center.X>-2);
    }
    [Theory]
    [InlineData(-1,false)] [InlineData(1,false)]
    [InlineData(-1,true)] [InlineData(1,true)]
    public void PulseDashIntoStationaryShapeDoesNotRebound(int side,bool circle)
    {
        var obstacle=circle?RotatedShape.Circle(new(0,2),2):RotatedShape.Box(new(0,2),new(.5,2));
        var w=World([Floor(),Shape(2,obstacle)]);
        w.AddPlayer(1,Box(side*(circle?2.65:1.15),0));
        var direction=side<0?HorizontalDirection.Right:HorizontalDirection.Left;
        var pulse=new CharacterAbilityRequest(1,CharacterAbilityId.Pulse,CharacterAbilityRequestKind.Activate);
        double last=w.GetPlayer(1).Bounds.Center.X;bool blockedWhileActive=false;
        for(int i=0;i<40;i++)
        {
            w.Step(Input(i==0?direction:HorizontalDirection.Neutral),[],i==0?[pulse]:Array.Empty<CharacterAbilityRequest>());
            var player=w.GetPlayer(1);Separated(w);
            Assert.True(-side*player.Velocity.X>=-1e-7,$"Rebound at tick {i}: {player.Velocity}");
            Assert.True(-side*(player.Bounds.Center.X-last)>=-1e-6,$"Backward displacement at tick {i}");
            Assert.InRange(player.Bounds.Bottom,-1e-7,.05);
            if(w.GetPlayerAbilities(1).Pulse.IsActive&&Math.Abs(player.Velocity.X)<1e-6)blockedWhileActive=true;
            last=player.Bounds.Center.X;
        }
        Assert.True(blockedWhileActive,"The test must actually reach the solid during the dash.");
        Assert.False(w.GetPlayerAbilities(1).Pulse.IsActive);
        Assert.InRange(Math.Abs(w.GetPlayer(1).Velocity.X),0,1e-6);
    }
    [Theory]
    [InlineData(-1)] [InlineData(1)]
    public void DashIntoStationaryDynamicDiskDoesNotInventRecoil(int side)
    {
        var w=World([Floor(),Shape(2,RotatedShape.Circle(new(50,50),1))]);
        w.InstallDynamicBodies(Materials(),[new WorldDynamicBodyFixtures.Fixture{Id=1,Material="Default",X=0,Y=.5,Mass=1,RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,ShapeCharacterCoupling=true,CollisionMask=BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Character}]);
        // Isolate source accounting from actual body acceleration. The separate
        // rotating-disk push test keeps the normal push behavior covered.
        w.SetCharacterPushForce(0);w.AddPlayer(1,Box(side*1.1,0));
        var direction=side<0?HorizontalDirection.Right:HorizontalDirection.Left;
        var pulse=new CharacterAbilityRequest(1,CharacterAbilityId.Pulse,CharacterAbilityRequestKind.Activate);
        bool blocked=false;
        for(int i=0;i<40;i++)
        {
            w.Step(Input(i==0?direction:HorizontalDirection.Neutral),[],i==0?[pulse]:Array.Empty<CharacterAbilityRequest>());
            Separated(w);var player=w.GetPlayer(1);
            Assert.True(-side*player.Velocity.X>=-1e-6);
            if(w.GetPlayerAbilities(1).Pulse.IsActive&&Math.Abs(player.Velocity.X)<1e-6)blocked=true;
        }
        Assert.True(blocked);Assert.InRange(Math.Abs(w.GetPlayer(1).Velocity.X),0,1e-6);
    }
    [Theory]
    [InlineData(-1)] [InlineData(1)]
    public void BlockedTransportRemovalAndReversalDoNotInventMomentum(int side)
    {
        var floor=Floor();var obstacle=Shape(2,RotatedShape.Box(new(0,2),new(.5,2)));
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var motor=new CharacterMovementController(Box(side*.9,0),[floor],motion,motion,jump,-20);
        motor.UseSurfaceGeometry([floor,obstacle],[]);
        const double dt=1d/60;
        for(int i=0;i<12;i++)
        {
            motor.Step(dt,HorizontalDirection.Neutral,false,externalHorizontalSpeed:-side*8);
            Assert.True(-side*motor.Velocity.X>=-1e-7);
        }
        Assert.InRange(Math.Abs(motor.RealizedExternalVelocity.X),0,1e-7);
        motor.Step(dt,HorizontalDirection.Neutral,false);
        Assert.InRange(Math.Abs(motor.Velocity.X),0,1e-7);
        motor.Step(dt,HorizontalDirection.Neutral,false,externalHorizontalSpeed:side*8);
        Assert.Equal(side*8,motor.Velocity.X,7);
    }
    [Theory]
    [InlineData(-1)] [InlineData(1)]
    public void UnobstructedTransportRemovalPreservesAuthoredWalking(int direction)
    {
        var floor=Floor();var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var motor=new CharacterMovementController(Box(0,0),[floor],motion,motion,jump,-20);
        motor.UseSurfaceGeometry([floor],[]);
        var input=(HorizontalDirection)direction;
        for(int i=0;i<24;i++)motor.Step(1d/60,input,false,externalHorizontalSpeed:direction*8);
        Assert.Equal(direction*12,motor.Velocity.X,7);
        motor.Step(1d/60,input,false);
        Assert.Equal(direction*4,motor.Velocity.X,7);
    }
    [Fact]
    public void ShapedMotionReplayIsDeterministic()
    {
        var shape=RotatedShape.Box(new(0,3),new(3,.25));WorldSession Make(){var w=World([Floor()],[MovingPlatformTrajectory.ForShape(8,shape,new(1,2),1,.15)]);w.AddPlayer(1,On(shape,0));return w;}
        var a=Make();var b=Make();
        for(int i=0;i<180;i++)
        {
            var input=Input(i%90<45?HorizontalDirection.Right:HorizontalDirection.Left,i==20,i==27);
            a.Step(input);b.Step(input);Assert.Equal(a.GetPlayer(1),b.GetPlayer(1));Separated(a);Separated(b);
        }
    }
}
