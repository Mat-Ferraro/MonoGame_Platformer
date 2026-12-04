using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using PlatformerSandbox.Foundation.Geometry;

namespace PlatformerSandbox.Gameplay.Combat;

public enum AttackDirection { Left, Right, Up, Down }
public enum AttackPhase { Ready, Startup, Active, Recovery }
public enum CombatEventKind { AttackStarted, AttackActive, AttackCancelled, Hit, Immune, Defeated, Healed }
public sealed record CombatProfile
{
    public string Team { get; init; } = "Enemy";
    public double MaxHealth { get; init; } = 30;
    public double HurtScale { get; init; } = 1.1;
    public int ImmunityTicks { get; init; }
    public Dictionary<string,double> DamageMultipliers { get; init; } = new();
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(Team)||!double.IsFinite(MaxHealth)||MaxHealth<=0||!double.IsFinite(HurtScale)||HurtScale<=0||HurtScale>2||ImmunityTicks<0||DamageMultipliers is null||DamageMultipliers.Any(x=>string.IsNullOrWhiteSpace(x.Key)||!double.IsFinite(x.Value)||x.Value<0||x.Value>100))throw new ArgumentException("Invalid combat profile.");
    }
}
public sealed record AttackDefinition
{
    public int StartupTicks { get; init; }=2;
    public int ActiveTicks { get; init; }=4;
    public int RecoveryTicks { get; init; }=6;
    public int BufferTicks { get; init; }=7;
    public bool CancelRecoveryOnMovement { get; init; }=true;
    public double Damage { get; init; }=10;
    public string DamageType { get; init; }="Physical";
    public double Reach { get; init; }=1.2;
    public double Thickness { get; init; }=.9;
    public double HitScale { get; init; }=1.1;
    public int Duration => StartupTicks+ActiveTicks+RecoveryTicks;
    public void Validate()
    {
        if(StartupTicks<0||ActiveTicks<=0||RecoveryTicks<0||BufferTicks<0||StartupTicks>3600||ActiveTicks>3600||RecoveryTicks>3600||BufferTicks>3600||!double.IsFinite(Damage)||Damage<0||Damage>1e9||string.IsNullOrWhiteSpace(DamageType)||!double.IsFinite(Reach)||Reach<=0||Reach>100||!double.IsFinite(Thickness)||Thickness<=0||Thickness>100||!double.IsFinite(HitScale)||HitScale<=0||HitScale>2)throw new ArgumentException("Invalid attack definition.");
    }
}
public readonly record struct CombatInput(bool AttackPressed, AttackDirection Direction, bool CancelRecovery=false);
public readonly record struct CombatEvent(long Tick, int Sequence, CombatEventKind Kind,int SourceId,int TargetId,Vector2D Position,double Amount=0);
public readonly record struct CombatantView(int Id,Aabb Bounds,Aabb Hurtbox,double Health,double MaxHealth,AttackPhase Phase,AttackDirection Direction,int PhaseTick,bool Invulnerable,bool Scripted,Aabb? AttackBox,Aabb? VisualAttackBox);

/// <summary>Fixed-tick, framework-independent combat. Physical positions are supplied by their owner.
/// Stable actor ordering and simultaneous hit collection allow trades, with no presentation callbacks.</summary>
public sealed class CombatWorld
{
    private sealed class Actor
    {
        public int Id; public Aabb Bounds, Previous; public CombatProfile Profile=null!; public AttackDefinition Attack=null!;
        public double Health; public long ImmuneUntil, NextScript, BufferedUntil=-1; public int Age=-1; public bool Scripted; public double ScriptRange; public int ScriptInterval;
        public AttackDirection Direction, BufferedDirection; public HashSet<int> Hit=new();
        public AttackPhase Phase=>Age<0?AttackPhase.Ready:Age<Attack.StartupTicks?AttackPhase.Startup:Age<Attack.StartupTicks+Attack.ActiveTicks?AttackPhase.Active:AttackPhase.Recovery;
    }
    private readonly SortedDictionary<int,Actor> _actors=new();
    private readonly List<CombatEvent> _events=new();
    public long Tick { get; private set; }
    public int CandidateChecks { get; private set; }
    public bool ForgivenessEnabled { get; set; }=true;
    public IReadOnlyList<CombatEvent> Events=>_events.AsReadOnly();
    public void Add(int id,Aabb bounds,CombatProfile profile,AttackDefinition attack,bool scripted=false,double scriptRange=2,int scriptInterval=90)
    {
        profile.Validate();attack.Validate();if(id<=0||!bounds.IsValid||!double.IsFinite(scriptRange)||scriptRange<=0||scriptInterval<=0)throw new ArgumentException("Invalid combatant.");
        _actors.Add(id,new Actor{Id=id,Bounds=bounds,Previous=bounds,Profile=profile with {DamageMultipliers=new(profile.DamageMultipliers)},Attack=attack,Health=profile.MaxHealth,Scripted=scripted,ScriptRange=scriptRange,ScriptInterval=scriptInterval,Direction=AttackDirection.Right,NextScript=Tick+1});
    }
    public void SetBounds(int id,Aabb bounds){if(!bounds.IsValid)throw new ArgumentException("Invalid combat bounds.");_actors[id].Bounds=bounds;}
    public void ResetLife(int id,Aabb bounds){var a=_actors[id];a.Bounds=a.Previous=bounds;a.Health=a.Profile.MaxHealth;a.ImmuneUntil=Tick+a.Profile.ImmunityTicks;a.Age=-1;a.BufferedUntil=-1;a.Hit.Clear();}
    public void Disable(int id){var a=_actors[id];a.Health=0;a.Age=-1;a.BufferedUntil=-1;a.Hit.Clear();}
    public void ClearInput(int id)=>_actors[id].BufferedUntil=-1;
    public void SetAttack(int id,AttackDefinition attack){attack.Validate();var a=_actors[id];a.Attack=attack;a.Age=-1;a.BufferedUntil=-1;a.Hit.Clear();}
    public AttackDefinition GetAttack(int id)=>_actors[id].Attack;
    public double DamageMultiplier(int id,string type)=>_actors[id].Profile.DamageMultipliers.TryGetValue(type,out var value)?value:1;
    public CombatantView Get(int id)=>View(_actors[id]);
    public IReadOnlyList<CombatantView> Snapshot()=>_actors.Values.Select(View).ToArray();
    private CombatantView View(Actor a)=>new(a.Id,a.Bounds,Hurt(a,a.Bounds),a.Health,a.Profile.MaxHealth,a.Phase,a.Direction,a.Age,Tick<a.ImmuneUntil,a.Scripted,a.Phase==AttackPhase.Active?Box(a,a.Bounds,true):null,a.Phase is AttackPhase.Active or AttackPhase.Startup?Box(a,a.Bounds,false):null);
    private Aabb Hurt(Actor a,Aabb b)=>Scale(b,ForgivenessEnabled?a.Profile.HurtScale:1);
    private static Aabb Scale(Aabb b,double scale)=>Aabb.FromCenterAndHalfExtents(b.Center,new(b.Width*scale/2,b.Height*scale/2));
    private Aabb Box(Actor a,Aabb b,bool actual)
    {
        bool vertical=a.Direction is AttackDirection.Up or AttackDirection.Down;
        double sign=a.Direction is AttackDirection.Left or AttackDirection.Down?-1:1;
        double distance=(vertical?b.Height:b.Width)/2+a.Attack.Reach/2;
        Vector2D center=b.Center+(vertical?new Vector2D(0,sign*distance):new Vector2D(sign*distance,0));
        return Scale(Aabb.FromCenterAndHalfExtents(center,new(vertical?a.Attack.Thickness/2:a.Attack.Reach/2,vertical?a.Attack.Reach/2:a.Attack.Thickness/2)),actual&&ForgivenessEnabled?a.Attack.HitScale:1);
    }
    private void Emit(CombatEventKind kind,int source,int target,Vector2D pos,double amount=0)=>_events.Add(new(Tick,_events.Count,kind,source,target,pos,amount));
    private void Start(Actor a,AttackDirection d){a.Age=0;a.Direction=d;a.BufferedUntil=-1;a.Hit.Clear();Emit(CombatEventKind.AttackStarted,a.Id,0,a.Bounds.Center);}
    public void Step(IReadOnlyDictionary<int,CombatInput> inputs,IReadOnlyList<Aabb>? blockers=null,IReadOnlyDictionary<int,double>? healing=null)
    {
        Tick++;_events.Clear();CandidateChecks=0;
        if(healing is not null)foreach(var item in healing.OrderBy(x=>x.Key))
        {
            var a=_actors[item.Key];if(!double.IsFinite(item.Value)||item.Value<0)throw new ArgumentException("Invalid healing.");
            if(a.Health>0){double before=a.Health;a.Health=Math.Min(a.Profile.MaxHealth,a.Health+item.Value);if(a.Health>before)Emit(CombatEventKind.Healed,a.Id,a.Id,a.Bounds.Center,a.Health-before);}
        }
        foreach(var a in _actors.Values)
        {
            if(a.Health<=0)continue;
            if(a.Age>=0&&++a.Age>=a.Attack.Duration)a.Age=-1;
            if(inputs.TryGetValue(a.Id,out var input))
            {
                if(input.CancelRecovery&&a.Phase==AttackPhase.Recovery&&a.Attack.CancelRecoveryOnMovement){a.Age=-1;a.BufferedUntil=-1;Emit(CombatEventKind.AttackCancelled,a.Id,0,a.Bounds.Center);}
                if(input.AttackPressed){if(a.Phase==AttackPhase.Ready)Start(a,input.Direction);else if(a.Attack.BufferTicks>0){a.BufferedDirection=input.Direction;a.BufferedUntil=Tick+a.Attack.BufferTicks;}}
            }
            if(a.Phase==AttackPhase.Ready&&a.BufferedUntil>=Tick)Start(a,a.BufferedDirection);
            if(a.BufferedUntil<Tick)a.BufferedUntil=-1;
            if(a.Scripted&&a.Phase==AttackPhase.Ready&&Tick>=a.NextScript)
            {
                var target=_actors.Values.Where(b=>b.Health>0&&b.Profile.Team!=a.Profile.Team&&Math.Abs(b.Bounds.Center.Y-a.Bounds.Center.Y)<1.5&&Math.Abs(b.Bounds.Center.X-a.Bounds.Center.X)<=a.ScriptRange).OrderBy(b=>Math.Abs(b.Bounds.Center.X-a.Bounds.Center.X)).ThenBy(b=>b.Id).FirstOrDefault();
                if(target is not null){Start(a,target.Bounds.Center.X<a.Bounds.Center.X?AttackDirection.Left:AttackDirection.Right);a.NextScript=Tick+a.ScriptInterval;}
            }
            if(a.Age==a.Attack.StartupTicks)Emit(CombatEventKind.AttackActive,a.Id,0,a.Bounds.Center);
        }
        var hits=new List<(Actor Source,Actor Target)>();
        foreach(var a in _actors.Values)
        {
            if(a.Health<=0||a.Phase!=AttackPhase.Active)continue;
            var end=Box(a,a.Bounds,true);var start=Box(a,a.Previous,true);
            foreach(var b in _actors.Values)
            {
                if(b.Health<=0||b.Profile.Team==a.Profile.Team||a.Hit.Contains(b.Id))continue;
                CandidateChecks++;
                var target=Hurt(b,b.Bounds);var previous=Hurt(b,b.Previous);
                if(!SweptOverlap(start,end,previous,target))continue;
                if(blockers is not null&&blockers.Any(w=>SegmentBlocked(a.Bounds.Center,b.Bounds.Center,w)))continue;
                a.Hit.Add(b.Id);hits.Add((a,b));
            }
        }
        // Candidates are collected before damage. A killed attacker can still trade this tick.
        foreach(var (a,b) in hits)
        {
            if(b.Health<=0)continue;
            double multiplier=b.Profile.DamageMultipliers.TryGetValue(a.Attack.DamageType,out var m)?m:1;
            if(Tick<b.ImmuneUntil||multiplier==0){Emit(CombatEventKind.Immune,a.Id,b.Id,b.Bounds.Center);continue;}
            double damage=Math.Min(b.Health,a.Attack.Damage*multiplier);if(damage<=0)continue;
            b.Health-=damage;b.ImmuneUntil=Tick+(b.Profile.ImmunityTicks>0?b.Profile.ImmunityTicks+1:0);
            Emit(CombatEventKind.Hit,a.Id,b.Id,b.Bounds.Center,damage);
            if(b.Health<=0){b.Age=-1;b.BufferedUntil=-1;Emit(CombatEventKind.Defeated,a.Id,b.Id,b.Bounds.Center);}
        }
        foreach(var a in _actors.Values)a.Previous=a.Bounds;
    }
    private static bool Axis(double p,double v,double h,ref double enter,ref double exit)
    {
        if(Math.Abs(v)<1e-12)return Math.Abs(p)<h;
        double t1=(-h-p)/v,t2=(h-p)/v;enter=Math.Max(enter,Math.Min(t1,t2));exit=Math.Min(exit,Math.Max(t1,t2));return enter<exit;
    }
    public static bool SweptOverlap(Aabb a0,Aabb a1,Aabb b0,Aabb b1)
    {
        // Exact for translating fixed-size AABBs. Posture size changes use the larger endpoint extents.
        var p=a0.Center-b0.Center;var v=(a1.Center-b1.Center)-p;double enter=0,exit=1;
        return Axis(p.X,v.X,(Math.Max(a0.Width,a1.Width)+Math.Max(b0.Width,b1.Width))/2,ref enter,ref exit)&&Axis(p.Y,v.Y,(Math.Max(a0.Height,a1.Height)+Math.Max(b0.Height,b1.Height))/2,ref enter,ref exit);
    }
    private static bool SegmentBlocked(Vector2D a,Vector2D b,Aabb w)
    {var p=a-w.Center;var v=b-a;double enter=0,exit=1;return Axis(p.X,v.X,w.Width/2,ref enter,ref exit)&&Axis(p.Y,v.Y,w.Height/2,ref enter,ref exit);}
}
