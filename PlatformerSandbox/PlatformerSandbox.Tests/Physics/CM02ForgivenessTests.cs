using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.Input.Buffering;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;

namespace PlatformerSandbox.Tests.Physics;

public sealed class CM02ForgivenessTests
{
    private static WorldSession World(AdvancedMovementSettings settings, StaticAabbCollider[]? obstacles=null, MovementLaunchZone[]? zones=null)
    {
        var terrain=new List<StaticAabbCollider>{new(1,new Aabb(new(-100,-2),new(100,0)))};
        if(obstacles is not null)terrain.AddRange(obstacles);
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var world=new WorldSession(terrain,[],motion,motion,jump,-20,releaseConstraints:new JumpReleaseConstraints(.7));
        world.ConfigureAdvancedMovement(settings,zones);
        world.AddPlayer(1,new Aabb(new(-.3,0),new(.3,1.4)));return world;
    }
    private static WorldPlayerSnapshot Tick(WorldSession w,AdvancedMovementInput input=default,HorizontalDirection direction=HorizontalDirection.Neutral,bool jump=false,bool release=false)
    {
        w.Step([new WorldPlayerCommand(1,direction,JumpPressed:jump,JumpReleased:release){Advanced=input}]);return w.GetPlayer(1);
    }
    private static AdvancedMovementSettings DashSettings(int buffer)=>new(){DashTicks=3,DashCooldownTicks=8,DashBufferTicks=buffer};
    [Fact]
    public void DashBufferFiresOnceWhenCooldownEnds()
    {
        var w=World(DashSettings(6));var p=Tick(w,new(AimX:1,DashPressed:true));
        Assert.Equal(1,p.Advanced.Activations);
        Tick(w);p=Tick(w,new(AimX:1,DashPressed:true));Assert.True(p.Advanced.DashBufferTicks>0);
        Assert.Equal(6,p.Advanced.DashCooldown);
        for(int i=0;i<5;i++)
        {
            p=Tick(w);Assert.Equal(1,p.Advanced.Activations);Assert.True(p.Advanced.DashBufferTicks>0);
        }
        p=Tick(w);Assert.Equal(2,p.Advanced.Activations);Assert.Equal(0,p.Advanced.DashBufferTicks);
        for(int i=0;i<30;i++)p=Tick(w);
        Assert.Equal(2,p.Advanced.Activations);Assert.Equal(0,p.Advanced.DashBufferTicks);
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(6)]
    public void DisabledOrExpiredDashNeverReplays(int ticks)
    {
        var w=World(DashSettings(ticks));Tick(w,new(DashPressed:true));Tick(w,new(DashPressed:true));
        WorldPlayerSnapshot p=default;for(int i=0;i<30;i++)p=Tick(w);
        Assert.Equal(1,p.Advanced.Activations);Assert.Equal(0,p.Advanced.DashBufferTicks);
    }
    [Fact]
    public void ExplicitInputBoundaryDropsPendingDash()
    {
        var w=World(DashSettings(6));Tick(w,new(DashPressed:true));Tick(w);
        var queued=Tick(w,new(DashPressed:true));Assert.True(queued.Advanced.DashBufferTicks>0);
        w.ClearPendingPlayerInput(1);WorldPlayerSnapshot p=default;
        for(int i=0;i<30;i++)p=Tick(w);
        Assert.Equal(1,p.Advanced.Activations);Assert.Equal(0,p.Advanced.DashBufferTicks);
    }
    [Fact]
    public void EarlyHeldGrabAcquiresOnlyWithinWindow()
    {
        var target=new MovementLaunchZone(90,MovementLaunchKind.GrapplePull,new Aabb(new(.99,.65),new(1.09,.75)),new(1,0));
        var enabled=World(new(){GrabBufferTicks=9},zones:[target]);
        var disabled=World(new(){GrabBufferTicks=0},zones:[target]);
        bool acquired=false,unassisted=false;
        for(int i=0;i<10;i++)
        {
            var input=new AdvancedMovementInput(AimX:1,GrabHeld:true);
            acquired|=Tick(enabled,input,HorizontalDirection.Right).Advanced.AttachmentId==90;
            unassisted|=Tick(disabled,input,HorizontalDirection.Right).Advanced.AttachmentId==90;
        }
        Assert.True(acquired);Assert.False(unassisted);
    }
    [Fact]
    public void ReleasedGrabDoesNotLatchLater()
    {
        var target=new MovementLaunchZone(90,MovementLaunchKind.GrapplePull,new Aabb(new(.99,.65),new(1.09,.75)),new(1,0));
        var w=World(new(){GrabBufferTicks=9},zones:[target]);Tick(w,new(AimX:1,GrabHeld:true),HorizontalDirection.Right);
        for(int i=0;i<15;i++)Assert.Equal(0,Tick(w,new(AimX:1),HorizontalDirection.Right).Advanced.AttachmentId);
    }
    [Fact]
    public void StaticCeilingCorrectionRetainsJumpAndRespectsBudget()
    {
        var roof=new StaticAabbCollider(2,new Aabb(new(.25,1.7),new(3,2.2)));
        var assisted=World(new(){CeilingCorrectionWidthFraction=.15},[roof]);
        var ordinary=World(new(){CeilingCorrectionWidthFraction=0},[roof]);
        var a=Tick(assisted,jump:true);var b=Tick(ordinary,jump:true);
        for(int i=0;i<12;i++){a=Tick(assisted);b=Tick(ordinary);}
        Assert.Equal(1,a.Advanced.CeilingCorrections);Assert.Equal(0,b.Advanced.CeilingCorrections);
        Assert.True(a.Bounds.Top>b.Bounds.Top+.1);Assert.True(a.Bounds.Right<=roof.Bounds.Left+1e-6);
    }
    [Fact]
    public void InvalidWindowsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(()=>new AdvancedMovementSettings{DashBufferTicks=-1}.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(()=>new AdvancedMovementSettings{GrabBufferTicks=61}.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(()=>new AdvancedMovementSettings{CeilingCorrectionWidthFraction=.5}.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(()=>new AdvancedMovementSettings{JumpBufferSeconds=double.NaN}.Validate());
    }
    [Fact]
    public void JumpWindowBoundaryUsesExistingCommittedBuffer()
    {
        var buffer=new BufferedJumpInput(new JumpTimingConstraints(.10,.12));
        var early=buffer.Plan(0,false,false,true,false);buffer.Commit(early,.01,false,false,false);
        Assert.True(buffer.Plan(.12,true,false,false,false).StartJump);
        Assert.False(buffer.Plan(.12001,true,false,false,false).StartJump);
        buffer.Reset();var neutral=buffer.Plan(0,true,false,false,false);buffer.Commit(neutral,.01,true,false,false);
        Assert.True(buffer.Plan(.109,false,false,true,false).AuthorizeCoyote);
        Assert.False(buffer.Plan(.111,false,false,true,false).AuthorizeCoyote);
    }
    [Fact]
    public void DeterministicMixedInputReplayAndWorkload()
    {
        var settings=new AdvancedMovementSettings{DashBufferTicks=6,GrabBufferTicks=9,CeilingCorrectionWidthFraction=.15};
        var a=World(settings);var b=World(settings);var baseline=World(new());
        int max=0;WorldPlayerSnapshot Run(WorldSession w,int i)=>Tick(w,new(AimX:i%120<60?1:-1,DashPressed:i%23==0,RollPressed:i%71==0,GrabHeld:i%90<9),i%120<60?HorizontalDirection.Right:HorizontalDirection.Left,i%91==0,i%91==10);
        var timer=Stopwatch.StartNew();for(int i=0;i<600;i++)Run(baseline,i);timer.Stop();double baselineMs=timer.Elapsed.TotalMilliseconds;
        timer.Restart();for(int i=0;i<600;i++){var p=Run(a,i);max=Math.Max(max,p.SurfaceSubsteps);}timer.Stop();double candidateMs=timer.Elapsed.TotalMilliseconds;
        for(int i=0;i<600;i++)Run(b,i);
        Assert.Equal(a.GetPlayer(1),b.GetPlayer(1));Assert.InRange(max,1,1024);
        string? dir=Environment.GetEnvironmentVariable("PS_CM02_BENCHMARK_DIR");
        if(!string.IsNullOrWhiteSpace(dir)){Directory.CreateDirectory(dir);File.WriteAllLines(Path.Combine(dir,"CM02_forgiveness_tick_workload.csv"),new[]{"ticks,baseline_ms,candidate_ms,max_substeps",FormattableString.Invariant($"600,{baselineMs:F3},{candidateMs:F3},{max}")});}
    }
    [Fact]
    public void AllFiveNewLabsImportAndAreSelectable()
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!Directory.Exists(Path.Combine(root,"Content","Levels")))root=Directory.GetParent(root)?.FullName;
        Assert.NotNull(root);
        string[] names={"MovementForgiveness","AttachmentForgiveness","MomentumTransitions","AdvancedTraversal","EngineIntegration"};
        var ids=new List<string>();
        foreach(string name in names)
        {
            var catalog=LdtkConnectedWorldCatalog.FromFile(Path.Combine(root!,"Content","Levels","CM02_"+name+".ldtk"));
            var level=Assert.Single(catalog.Levels.Values);Assert.True(GameLevelIds.IsAdvancedMovementLab(level.LevelId));ids.Add(level.LevelId);
            Assert.All(level.Imported.World.MovementLaunchZones,z=>Assert.True(TraversalGeometry.Valid(z)));
        }
        var menu=GameLevelMenuCatalog.WithDiscoveredLevels(ids);
        Assert.All(ids,id=>Assert.Contains(menu,item=>item.Destination?.LevelId==id));
    }
}
