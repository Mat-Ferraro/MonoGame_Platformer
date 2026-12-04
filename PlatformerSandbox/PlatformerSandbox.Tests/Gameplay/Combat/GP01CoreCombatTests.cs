using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.Combat;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Diagnostics;
using PlatformerSandbox.Simulation.Motion.Profiles;

namespace PlatformerSandbox.Tests.Gameplay.Combat;
public sealed class GP01CoreCombatTests
{
    private static Aabb Box(double x,double y=0,double w=1,double h=1)=>Aabb.FromCenterAndHalfExtents(new(x,y),new(w/2,h/2));
    private static CombatProfile Player=>new(){Team="Player",MaxHealth=100,HurtScale=.9};
    private static CombatProfile Enemy=>new(){Team="Enemy",MaxHealth=30,HurtScale=1.1};
    private static AttackDefinition Attack=>new(){StartupTicks=0,ActiveTicks=3,RecoveryTicks=2,Reach=1,Thickness=1,HitScale=1};
    private static Dictionary<int,CombatInput> Press(int id=1,AttackDirection d=AttackDirection.Right)=>new(){{id,new(true,d)}};
    private static Dictionary<int,CombatInput> None=>new();
    private static CombatWorld Pair(AttackDefinition? attack=null,CombatProfile? enemy=null,double x=1.4)
    {var world=new CombatWorld();world.Add(1,Box(0),Player,attack??Attack);world.Add(2,Box(x),enemy??Enemy,Attack);return world;}
    [Fact] public void StartupActiveRecoveryAndSingleHit()
    {
        var w=Pair(Attack with {StartupTicks=2});w.Step(Press());Assert.Equal(AttackPhase.Startup,w.Get(1).Phase);Assert.Equal(30d,w.Get(2).Health);
        w.Step(None);Assert.Equal(30d,w.Get(2).Health);w.Step(None);Assert.Equal(AttackPhase.Active,w.Get(1).Phase);Assert.Equal(20d,w.Get(2).Health);
        w.Step(None);w.Step(None);Assert.Equal(20d,w.Get(2).Health);w.Step(None);Assert.Equal(AttackPhase.Recovery,w.Get(1).Phase);
    }
    [Fact] public void ResistanceImmunityAndHealing()
    {
        var w=Pair(enemy:Enemy with{DamageMultipliers=new(){{"Physical",.5}}});w.Step(Press());Assert.Equal(25d,w.Get(2).Health);
        w.Step(None,healing:new Dictionary<int,double>{{2,100}});Assert.Equal(30d,w.Get(2).Health);Assert.Contains(w.Events,e=>e.Kind==CombatEventKind.Healed);
        w=Pair(enemy:Enemy with{DamageMultipliers=new(){{"Physical",0}}});w.Step(Press());Assert.Equal(30d,w.Get(2).Health);Assert.Contains(w.Events,e=>e.Kind==CombatEventKind.Immune);
    }
    [Fact] public void ForgivenessChangesMarginalContactNotBody()
    {
        var w=Pair(Attack with{HitScale=1.1},x:2.06);w.Step(Press());Assert.Equal(20d,w.Get(2).Health);
        w=Pair(Attack with{HitScale=1.1},x:2.06);w.ForgivenessEnabled=false;w.Step(Press());Assert.Equal(30d,w.Get(2).Health);Assert.Equal(Box(2.06),w.Get(2).Bounds);
    }
    [Fact] public void DirectionAndTerrainBlock()
    {
        var w=Pair();w.Step(Press(d:AttackDirection.Left));Assert.Equal(30d,w.Get(2).Health);
        w=Pair();w.Step(Press(),new[]{Box(.7,0,.1,2)});Assert.Equal(30d,w.Get(2).Health);
        w=new CombatWorld();w.Add(1,Box(0),Player,Attack);w.Add(2,Box(0,1.4),Enemy,Attack);w.Step(Press(d:AttackDirection.Up));Assert.Equal(20d,w.Get(2).Health);
    }
    [Fact] public void HighSpeedRelativeSweep()
    {
        Assert.True(CombatWorld.SweptOverlap(Box(-5),Box(5),Box(5),Box(-5)));
        Assert.False(CombatWorld.SweptOverlap(Box(-5,2),Box(5,2),Box(0),Box(0)));
        var w=Pair(x:7);w.Step(Press());w.SetBounds(1,Box(9));w.Step(None);Assert.Equal(20d,w.Get(2).Health);
    }
    [Fact] public void BufferExecutesOnceAndExpires()
    {
        var w=Pair(Attack with {BufferTicks=3});w.Step(Press());w.Step(None);w.Step(None);w.Step(Press());w.Step(None);w.Step(None);Assert.Contains(w.Events,e=>e.Kind==CombatEventKind.AttackStarted);
        w=Pair(Attack with {BufferTicks=1});w.Step(Press());w.Step(Press());for(int i=0;i<8;i++)w.Step(None);Assert.Equal(20d,w.Get(2).Health);
    }
    [Fact] public void RecoveryCancellationAndExplicitClear()
    {
        var w=Pair();w.Step(Press());w.Step(None);w.Step(None);w.Step(Press());w.ClearInput(1);w.Step(new Dictionary<int,CombatInput>{{1,new(false,AttackDirection.Right,true)}});Assert.Equal(AttackPhase.Ready,w.Get(1).Phase);Assert.Contains(w.Events,e=>e.Kind==CombatEventKind.AttackCancelled);
    }
    [Fact] public void DeathOnceAndSimultaneousTrade()
    {
        var w=new CombatWorld();var lethal=Attack with{Damage=100};w.Add(1,Box(0),Player,lethal);w.Add(2,Box(1.4),Enemy,lethal);
        w.Step(new Dictionary<int,CombatInput>{{1,new(true,AttackDirection.Right)},{2,new(true,AttackDirection.Left)}});
        Assert.Equal(0d,w.Get(1).Health);Assert.Equal(0d,w.Get(2).Health);Assert.Equal(2,w.Events.Count(e=>e.Kind==CombatEventKind.Defeated));w.Step(None);Assert.Empty(w.Events);
    }
    [Fact] public void EnemyTelegraphLocksFacing()
    {
        var w=new CombatWorld();w.Add(1,Box(0),Player,Attack);w.Add(2,Box(1.4),Enemy,Attack with{StartupTicks=5},true,3,90);w.Step(None);Assert.Equal(AttackDirection.Left,w.Get(2).Direction);Assert.Equal(AttackPhase.Startup,w.Get(2).Phase);w.SetBounds(1,Box(3));for(int i=0;i<5;i++)w.Step(None);Assert.Equal(AttackDirection.Left,w.Get(2).Direction);Assert.Equal(100d,w.Get(1).Health);
    }
    [Fact] public void ImmunityPreventsRepeatedAttackDamage()
    {
        var w=Pair(Attack with{ActiveTicks=1,RecoveryTicks=0},Enemy with{ImmunityTicks=5});w.Step(Press());w.Step(Press());Assert.Equal(20d,w.Get(2).Health);Assert.Contains(w.Events,e=>e.Kind==CombatEventKind.Immune);
    }
    private static string Root()
    {var dir=new DirectoryInfo(AppContext.BaseDirectory);while(dir is not null&&!File.Exists(Path.Combine(dir.FullName,"Content","Physics","GP01Combat.json")))dir=dir.Parent;return dir?.FullName??throw new DirectoryNotFoundException("GP01 content root");}
    [Fact] public void AllLabsImportAndAdvanceWorldCombatExactlyOnce()
    {
        var root=Root();var catalog=File.ReadAllText(Path.Combine(root,"Content","Physics","GP01Combat.json"));
        var entries=LdtkContentCatalog.Discover(Path.Combine(root,"Content","Levels"));
        foreach(string id in GameLevelIds.CombatLabs)
        {
            var level=entries.Prepare(new SceneDestination(id)).Imported;
            var world=LdtkLevelGym.Create(level,CollisionAssistancePolicy.Disabled,SimulationFaultSensitivity.Strict,1,1,advanced:new AdvancedMovementSettings());
            world.Combat=CombatLabCatalog.Load(catalog,id).Create(world.GetPlayer(1).Bounds);
            var result=world.Step([new WorldPlayerCommand(1,HorizontalDirection.Neutral){CombatInput=new(true,AttackDirection.Right)}]);
            Assert.Equal(world.WorldTick,world.Combat.Tick);Assert.Contains(result.CombatEvents,e=>e.Kind==CombatEventKind.AttackStarted);Assert.Empty(world.Snapshot().CombatEvents);
        }
    }
    [Fact] public void DeterministicCombatWorkload()
    {
        string Replay(out long checks,out double ms)
        {
            var w=new CombatWorld();w.Add(1,Box(0),Player,Attack);for(int id=2;id<=65;id++)w.Add(id,Box(id*.75),Enemy with{MaxHealth=10000},Attack);
            checks=0;var sw=Stopwatch.StartNew();var log=new List<string>();
            for(int tick=0;tick<600;tick++){w.SetBounds(1,Box((tick%120)*.35));w.Step(tick%8==0?Press():None);checks+=w.CandidateChecks;log.AddRange(w.Events.Select(e=>$"{e.Tick}/{e.Kind}/{e.SourceId}/{e.TargetId}/{e.Amount:R}"));}
            ms=sw.Elapsed.TotalMilliseconds;return string.Join(";",log);
        }
        var first=Replay(out var checks,out var ms);var second=Replay(out var checks2,out var ms2);Assert.Equal(first,second);Assert.Equal(checks,checks2);Assert.InRange(checks,1L,600L*64);
        var folder=Environment.GetEnvironmentVariable("PS_GP01_BENCHMARK_DIR");if(!string.IsNullOrWhiteSpace(folder)){Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"gp01_core_workload.csv"),FormattableString.Invariant($"ticks,targets,candidate_checks,elapsed_ms\n600,64,{checks},{ms:R}\n600,64,{checks2},{ms2:R}\n"));}
    }
}
