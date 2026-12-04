using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.Movement.Gyms;
using PlatformerSandbox.Simulation.Diagnostics;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Motion.Constraints;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.Motion.Solvers;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class CM02AquaticMovementTests
{
    private static MovementLaunchZone Pool(int id=9001,Vector2D current=default,WaterMovementProfile? profile=null)=>
        new(id,MovementLaunchKind.Water,new Aabb(new(-8,0),new(8,5)),current){Water=profile??new()};
    private static WorldSession World(double bottom,MovementLaunchZone[] zones,StaticAabbCollider[]? obstacles=null,AdvancedMovementSettings? settings=null)
    {
        var terrain=new List<StaticAabbCollider>{new(1,new Aabb(new(-100,-2),new(100,0)))};
        if(obstacles is not null)terrain.AddRange(obstacles);
        var motion=HorizontalMotionSolver.Solve(new HorizontalMotionConstraints(4,.2,.1,.25));
        var jump=JumpFlightSolver.ForHeldJump(JumpConstraintSolver.Solve(new JumpConstraints(2,.35,.3)));
        var w=new WorldSession(terrain,[],motion,motion,jump,-20,releaseConstraints:new JumpReleaseConstraints(.7));
        w.ConfigureAdvancedMovement(settings??new(),zones);
        w.AddPlayer(1,new Aabb(new(-.3,bottom),new(.3,bottom+1.4)));return w;
    }
    private static WorldPlayerSnapshot Tick(WorldSession world,double x=0,double y=0,bool jump=false,bool dive=false)
    {
        world.Step([new WorldPlayerCommand(1,x>0?HorizontalDirection.Right:x<0?HorizontalDirection.Left:HorizontalDirection.Neutral,JumpPressed:jump)
            {Advanced=new AdvancedMovementInput(AimX:x,AimY:y,DivePressed:dive)}]);return world.GetPlayer(1);
    }
    [Fact]
    public void OverlapIsAreaBasedStableAndHysteretic()
    {
        var body=new Aabb(new(-.5,4.5),new(.5,5.5));var a=Pool(9002);var b=Pool(9001);
        Assert.Equal(.5,WaterMovement.Submersion(body,a.Bounds),8);
        Assert.Equal(9001,WaterMovement.Select(body,new[]{a,b})!.Id);
        var edge=new Aabb(new(-.5,4.9),new(.5,5.9));
        Assert.Null(WaterMovement.Select(edge,new[]{a}));Assert.Equal(a.Id,WaterMovement.Select(edge,new[]{a},a.Id)!.Id);
    }
    [Fact]
    public void EntryDiveBuoyancyAndExitUseCommittedMotor()
    {
        var w=World(7,[Pool()]);var p=w.GetPlayer(1);
        for(int i=0;i<180;i++)p=Tick(w);
        Assert.Equal(AdvancedMovementMode.SurfaceSwim,p.Advanced.Mode);
        Assert.InRange(p.Bounds.Center.Y,4.75,5.00001);Assert.False(p.IsGrounded);
        for(int i=0;i<40;i++)p=Tick(w,y:-1);
        Assert.Equal(AdvancedMovementMode.UnderwaterSwim,p.Advanced.Mode);Assert.True(p.Bounds.Center.Y<4);
        Assert.True(p.Advanced.Submersion>.8);
        for(int i=0;i<180;i++)p=Tick(w);
        Assert.Equal(AdvancedMovementMode.SurfaceSwim,p.Advanced.Mode);
        p=Tick(w,jump:true);Assert.Equal(AdvancedMovementMode.WaterExit,p.Advanced.Mode);Assert.True(p.Velocity.Y>0);
        double departure=p.Bounds.Center.Y;
        for(int i=0;i<12;i++)p=Tick(w);
        Assert.Equal(0,p.Advanced.WaterId);Assert.True(p.Bounds.Center.Y>departure+.5);
    }
    [Fact]
    public void CurrentsDriftAndCanBeSwumAgainst()
    {
        var w=World(2,[Pool(current:new(2,0),profile:new WaterMovementProfile{Buoyancy=0})]);
        WorldPlayerSnapshot p=default;
        for(int i=0;i<60;i++)p=Tick(w);
        Assert.True(p.Bounds.Center.X>.5);double drift=p.Bounds.Center.X;
        for(int i=0;i<60;i++)p=Tick(w,x:-1);
        Assert.True(p.Bounds.Center.X<drift);Assert.True(p.Velocity.X<0);
    }
    [Fact]
    public void SwimAgainstSolidWallAndFloorThenReverseWithoutPenetration()
    {
        var wall=new StaticAabbCollider(2,new Aabb(new(2,0),new(3,6)));
        var w=World(2,[Pool(profile:new WaterMovementProfile{Buoyancy=0})],[wall]);var p=w.GetPlayer(1);
        for(int i=0;i<120;i++)p=Tick(w,1,-1);
        Assert.True(p.Bounds.Right<=2.00001);Assert.True(p.Bounds.Bottom>=-1e-6);Assert.False(p.IsGrounded);
        Assert.Equal(AdvancedMovementMode.UnderwaterSwim,p.Advanced.Mode);
        var before=p.Bounds.Center;for(int i=0;i<30;i++)p=Tick(w,-1,1);
        Assert.True(p.Bounds.Center.X<before.X-.1);Assert.True(p.Bounds.Center.Y>before.Y+.1);
    }
    [Fact]
    public void DisableSwimmingAndDisableSurfaceJump()
    {
        var disabled=World(2,[Pool()],settings:new AdvancedMovementSettings{SwimmingEnabled=false});
        Assert.Equal(0,Tick(disabled).Advanced.WaterId);
        var w=World(4.3,[Pool(profile:new WaterMovementProfile{SurfaceJumpEnabled=false})]);
        var p=Tick(w,jump:true);Assert.Equal(AdvancedMovementMode.SurfaceSwim,p.Advanced.Mode);Assert.Equal(9001,p.Advanced.WaterId);
    }
    [Fact]
    public void DeterministicReplayAndBoundedSubsteps()
    {
        var baseline=World(7,[]);var dryTimer=Stopwatch.StartNew();
        for(int i=0;i<600;i++)Tick(baseline,i%120<60?1:-1,i%180<90?-1:1,i%180==0);
        dryTimer.Stop();
        var a=World(7,[Pool()]);var b=World(7,[Pool()]);var timer=Stopwatch.StartNew();int max=0;
        for(int i=0;i<600;i++)
        {
            double x=i%120<60?1:-1,y=i%180<90?-1:1;
            var p=Tick(a,x,y,i%180==0);Assert.Equal(p,Tick(b,x,y,i%180==0));max=Math.Max(max,p.SurfaceSubsteps);
        }
        Assert.InRange(max,1,1024);
        string? dir=Environment.GetEnvironmentVariable("PS_CM02_BENCHMARK_DIR");
        if(!string.IsNullOrWhiteSpace(dir)){Directory.CreateDirectory(dir);File.WriteAllLines(Path.Combine(dir,"CM02_aquatic_tick_workload.csv"),new[]{"ticks,worlds,elapsed_ms,max_substeps,dry_baseline_ms",FormattableString.Invariant($"600,2,{timer.Elapsed.TotalMilliseconds:F3},{max},{dryTimer.Elapsed.TotalMilliseconds:F3}")});}
    }
    [Fact]
    public void AquaticChallengeRunsSharedWorldWithPlatformRopeAndBodies()
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!Directory.Exists(Path.Combine(root,"Content","Levels")))root=Directory.GetParent(root)?.FullName;
        Assert.NotNull(root);
        var content=LdtkConnectedWorldCatalog.FromFile(Path.Combine(root!,"Content","Levels","CM02_AquaticChallenge.ldtk"));
        var level=content.Levels["CM02_AQUATIC_CHALLENGE_LAB"];
        var w=LdtkLevelGym.Create(level.Imported,MovementGymSession.PlayableAssistancePreset,SimulationFaultSensitivity.Strict,1,2027,new AdvancedMovementSettings());
        var fixtures=WorldDynamicBodyFixtures.FromJson(File.ReadAllText(Path.Combine(root!,"Content","Physics","DynamicBodies.json")));
        var materials=PhysicsMaterialCatalog.FromJson(File.ReadAllText(Path.Combine(root!,"Content","Physics","Materials.json")));
        Assert.True(fixtures.TryInstall(w,level.LevelId,materials,true));
        Assert.NotEmpty(w.MovingPlatforms);Assert.NotNull(w.GetSegmentedRope(9103));
        bool wet=false;
        for(int i=0;i<240;i++)
        {
            var p=Tick(w,1,i<90?0:i<160?-1:1);
            wet|=p.Advanced.WaterId!=0;
            Assert.True(p.Bounds.IsValid);Assert.InRange(p.SurfaceSubsteps,0,1024);
        }
        Assert.True(wet);
    }
    [Fact]
    public void AuthoredAquaticLevelsImportAndAreDiscoverable()
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!Directory.Exists(Path.Combine(root,"Content","Levels")))root=Directory.GetParent(root)?.FullName;
        Assert.NotNull(root);var found=new HashSet<string>();
        foreach(string file in Directory.GetFiles(Path.Combine(root!,"Content","Levels"),"CM02_*.ldtk"))
        {
            var imported=LdtkConnectedWorldCatalog.FromFile(file);
            foreach(var level in imported.Levels.Values.Where(l=>GameLevelIds.IsAquaticMovementLab(l.LevelId)))
            {
                found.Add(level.LevelId);Assert.Contains(level.Imported.World.MovementLaunchZones,z=>z.Kind==MovementLaunchKind.Water);
                Assert.All(level.Imported.World.MovementLaunchZones,z=>Assert.True(TraversalGeometry.Valid(z)));
            }
        }
        Assert.Equal(5,found.Count);var menu=GameLevelMenuCatalog.WithDiscoveredLevels(found);
        Assert.Contains(GameLevelMenuCatalog.Primary(menu),i=>i.Command==GameUiCommand.OpenAquaticLevels);
    }
}
