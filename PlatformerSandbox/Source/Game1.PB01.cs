using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using PlatformerSandbox.Gyms;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Presentation;
using PlatformerSandbox.Simulation.Physics;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.MovingPlatforms;
using System.Collections.Generic;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Presentation;

namespace PlatformerSandbox;

public sealed partial class Game1
{
    private PhysicsMaterialCatalog? _bodyLabMaterials;
    private string? _bodyLabMaterialError;
    private string _bodyLabFirst="Wood",_bodyLabSecond="Ice";
    private int _pbRotationSelected=1;
    private bool _pbGeometryProbe=true,_pbGeometryCircle,_pbAngularContactOverlay=true;
    private int _pbGeometryOffsetIndex=1,_pbGeometryAngleIndex=1;
    private static readonly double[] PbProbeOffsets={.6,1.25,2.0,3.0};
    private static readonly double[] PbProbeAngles={0,Math.PI/6,Math.PI/4,Math.PI/2};
    private RotatedShape PbProbeTarget(DynamicBodyState body)
    {
        // Fixed query target at the authored station; independent of the moving fixture.
        double x=body.Settings.AngularContacts?body.Bounds.Center.X:body.Id.LocalId==15?13:8+5*(body.Id.LocalId-1);
        double y=body.Settings.AngularContacts?body.Bounds.Center.Y:body.Id.LocalId==15?27:8;
        var center=new Vector2D(x+PbProbeOffsets[_pbGeometryOffsetIndex],y);
        return _pbGeometryCircle?RotatedShape.Circle(center,.65):RotatedShape.Box(center,new(.65,.45),PbProbeAngles[_pbGeometryAngleIndex]);
    }
    private int _pbSelected=1,_pbTerrainId=-1,_pbPlatformId=-1,_pbOtherBodyId=-1;
    private bool _pbContactObservation;
    private bool _pbIntegrationPage;
    private string _pbNotice="READY";
    private int _pbVisible;
    private bool _pbVisualTargetVisible;
    private int PbVisualTargetId=>int.TryParse(Environment.GetEnvironmentVariable("PS_PB01_VISUAL_BODY"),out int n)&&n>0?n:1;
    private long? _pbWarmupStartTick;
    private bool _pbTickWarmupComplete;
    private long _pbStartSweeps,_pbStartContacts,_pbStartPairContacts,_pbStartCharacterPushes,_pbStartCharacterImpacts,_pbStartPlatformContacts,_pbStartPlatformStops,_pbStartRecoveryAttempts,_pbStartEventIterations,_pbStartDestroyed;
    private double _pbStartDynamicMs;
    private int _pbMeasuredPlaybackRequests,_pbMeasuredDeaths,_pbMeasuredRespawns;
    private int PbWarmupTicks=>int.TryParse(Environment.GetEnvironmentVariable("PS_PB01_WARMUP_TICKS"),out int n)&&n>0?n:60;
    private int PbRecordedTicks=>int.TryParse(Environment.GetEnvironmentVariable("PS_PB01_RECORDED_TICKS"),out int n)&&n>0?n:300;
    // Absolute world-tick windows, shared by every PB01 graphical configuration.
    private const long PbStartupAllowanceTicks=120;
    private long PbTargetStartTick=>PbStartupAllowanceTicks+PbWarmupTicks;
    private bool PbScriptEnabled=>PoAutomated||Environment.GetEnvironmentVariable("PS_PB01_TICK_BENCHMARK")=="1";
    private bool PbBenchmarkBoundaryReached=>PbTickBenchmark&&PerfCaptureActive&&_worldClockTest is WorldSession w&&
        w.WorldTick>=(_pbTickWarmupComplete?_pbMeasurementStartTick+PbRecordedTicks:PbTargetStartTick);
    private bool PbTickBenchmark=>_poAutoStarted&&Environment.GetEnvironmentVariable("PS_PB01_TICK_BENCHMARK")=="1";
    private void ResetPbBenchmark(){_pbWarmupStartTick=null;_pbTickWarmupComplete=false;_pbStartSweeps=_pbStartContacts=_pbStartPairContacts=_pbStartCharacterPushes=_pbStartCharacterImpacts=_pbStartPlatformContacts=_pbStartPlatformStops=_pbStartRecoveryAttempts=_pbStartEventIterations=_pbStartDestroyed=0;_pbStartDynamicMs=0;_pbMeasuredPlaybackRequests=_pbMeasuredDeaths=_pbMeasuredRespawns=0;}
    private void ApplyPbScript(WorldSession world)
    {
        if(!PbScriptEnabled||world.DynamicBodies is not DynamicBodyWorld d)return;
        long tick=world.WorldTick;
        if(tick%60==0&&d.Bodies.Any(b=>b.Id.LocalId==1))d.ApplyImpulse(1,new(0,2));
        // Version 3: repeatedly impulse the lower member of the authored prop stack.
        int stackId=d.Bodies.Any(b=>b.Id.LocalId==9)?9:6;
        if(tick%60==15&&d.Bodies.Any(b=>b.Id.LocalId==stackId))d.ApplyImpulse(stackId,new(0,4));
        if(Environment.GetEnvironmentVariable("PS_PB01_PLATFORM_SCRIPT")!="1")return;
        // Same chronological commands on all compared runs, including warmup.
        if(world.MovingPlatformTrajectories.Count>0&&tick%180 is 30 or 90 or 120)
        {
            int id=world.MovingPlatformTrajectories[0].Id;
            var command=tick%180==30?PlatformPlaybackCommand.Pause:tick%180==90?PlatformPlaybackCommand.Resume:PlatformPlaybackCommand.Reverse;
            world.ControlPlatform(id,command);
            if(PbTickBenchmark&&_pbTickWarmupComplete)_pbMeasuredPlaybackRequests++;
        }
        if(tick%300==200&&world.HasPlayer(1))world.RequestPlayerDeath(1);
    }
    private static string PbContent(string name)=>Path.Combine(Directory.GetParent(FindLdtkDirectory())!.FullName,"Physics",name);
    private static PhysicsMaterialCatalog LoadPbMaterials()=>PhysicsMaterialCatalog.FromJson(File.ReadAllText(PbContent("Materials.json")));
    private static WorldDynamicBodyFixtures LoadPbFixtures()=>WorldDynamicBodyFixtures.FromJson(File.ReadAllText(PbContent("DynamicBodies.json")));
    private static void PreparePbWorld(WorldSession world,string levelId)
    {
        // All authored worlds share the gameplay policy, not a level-specific exception handler.
        string lifecycle=PbContent("CrushLifecycle.json");
        var policy=File.Exists(lifecycle)?WorldCrushSettingsFile.FromJson(File.ReadAllText(lifecycle)).ForLevel(levelId):new WorldCrushSettingsFile();
        // Benchmarks explicitly use the standard death/immediate response, not edited player preferences.
        if(Environment.GetEnvironmentVariable("PS_PB01_PLATFORM_SCRIPT")=="1")world.ConfigureCrushLifecycle(WorldCrushPolicy.Death,new());
        else world.ConfigureCrushLifecycle(policy.Crush,policy.Respawn);
        string path=PbContent("DynamicBodies.json");
        if(!File.Exists(path))
        {
            if(levelId is GameLevelIds.PhysicsInteractionLab or GameLevelIds.RotationLab or GameLevelIds.SurfaceInteractionLab or GameLevelIds.EngineIntegrationLab) throw new FileNotFoundException("Missing PB01 fixtures",path);
            return;
        }
        var fixtures=LoadPbFixtures();
        if(fixtures.Levels.ContainsKey(levelId)) fixtures.TryInstall(world,levelId,LoadPbMaterials(),automaticContactDomain:Environment.GetEnvironmentVariable("PS_PB01_PLATFORM_SCRIPT")!="1"&&Environment.GetEnvironmentVariable("PS_PB02_LEGACY_COMPARISON")!="1");
        if(levelId==GameLevelIds.SurfaceInteractionLab)
        {
            if(world.DynamicBodies is not { } bodies)throw new InvalidOperationException("Missing surface lab body fixtures.");
            if(!bodies.TryEnableUnifiedContactDomain(out string reason))throw new InvalidOperationException(reason);
        }
    }
    private void PbEdit(Action operation)
    {
        try { operation(); _pbNotice="APPLIED"; }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
        { _pbNotice=ex.Message; }
    }
    private void BuildBodyFoundationControls(InteractiveControlPanel ui)
    {
        if(_worldClockTest?.DynamicBodies?.Bodies.Any(b=>b.Settings.RotationEnabled||b.Settings.AngularContacts)==true) BuildRotationControls(ui);
        ui.Add("PB01 PHYSICS", "DYNAMIC CONTACTS / PLATFORM / LIFE", null);
        if(_worldClockTest is not WorldSession world) return;
        var frame=WorldPhysicalBodyView.Capture(world);
        ui.Add("STATIC / PLATFORMS",$"{world.StaticColliders.Count} / {world.MovingPlatforms.Count}",null);
        ui.Add("KINEMATIC CHARACTERS",frame.Bodies.Count(b=>b.Authority==MotionAuthority.CharacterController).ToString(),null);
        var crushPolicies=new[]{WorldCrushPolicy.Death,WorldCrushPolicy.RespawnAtNamedSpawn,WorldCrushPolicy.Throw};
        ui.Choice("CRUSH RESPONSE",world.CrushPolicy.ToString(),crushPolicies.Select(p=>p.ToString()).ToArray(),i=>PbEdit(()=>world.ConfigureCrushLifecycle(crushPolicies[i],world.RespawnSettings)));
        var modes=new[]{WorldRespawnMode.None,WorldRespawnMode.Immediate,WorldRespawnMode.Delayed,WorldRespawnMode.Manual};
        ui.Choice("DEATH RESPAWN MODE",world.RespawnSettings.Mode.ToString(),modes.Select(m=>m.ToString()).ToArray(),i=>PbEdit(()=>world.ConfigureCrushLifecycle(world.CrushPolicy,world.RespawnSettings with {Mode=modes[i],DelayTicks=modes[i]==WorldRespawnMode.Delayed?Math.Max(60,world.RespawnSettings.DelayTicks):0})));
        if(world.RespawnSettings.Mode==WorldRespawnMode.Delayed)
            ui.Choice("DELAY TICKS",world.RespawnSettings.DelayTicks.ToString(),new[]{"30","60","90","180"},i=>PbEdit(()=>world.ConfigureCrushLifecycle(world.CrushPolicy,world.RespawnSettings with {DelayTicks=new[]{30,60,90,180}[i]})));
        ui.Choice("MAXIMUM RESPAWNS",world.RespawnSettings.MaximumRespawns?.ToString()??"UNLIMITED",new[]{"UNLIMITED","0","1","3","5"},i=>PbEdit(()=>world.ConfigureCrushLifecycle(world.CrushPolicy,world.RespawnSettings with {MaximumRespawns=new int?[]{null,0,1,3,5}[i]})));
        if(world.HasPlayer(1))
        {
            var life=world.GetPlayer(1).Life;
            ui.Add("PLAYER 1 LIFE",life.IsDead?"DEAD / "+life.Mode:"ALIVE",null);
            ui.Add("RESPAWNS USED",life.RespawnsUsed.ToString(),null);
            ui.Add("TEST DEATH","NEXT TICK",()=>PbEdit(()=>world.RequestPlayerDeath(1)));
            if(life.IsDead&&life.Mode==WorldRespawnMode.Manual&&life.RespawnAllowed)
                ui.Add("REQUEST RESPAWN","WHEN SAFE",()=>PbEdit(()=>world.RequestPlayerRespawn(1)));
        }
        var platforms=world.MovingPlatformTrajectories.ToArray();
        if(platforms.Length>0)
        {
            if(!platforms.Any(p=>p.Id==_pbPlatformId)) _pbPlatformId=platforms[0].Id;
            var selected=platforms.Single(p=>p.Id==_pbPlatformId); int pid=selected.Id;
            ui.Choice("SELECT PLATFORM",pid.ToString(),platforms.Select(p=>p.Id.ToString()).ToArray(),i=>_pbPlatformId=platforms[i].Id);
            ui.Toggle("PLATFORM PAUSED",selected.IsPaused(world.WorldTimeSeconds),()=>PbEdit(()=>world.ControlPlatform(pid,selected.IsPaused(world.WorldTimeSeconds)?PlatformPlaybackCommand.Resume:PlatformPlaybackCommand.Pause)));
            ui.Add("REVERSE PLATFORM","AT CURRENT TICK",()=>PbEdit(()=>world.ControlPlatform(pid,PlatformPlaybackCommand.Reverse)));
            var sample=selected.Evaluate(world.WorldTimeSeconds);
            double?[] recoveryOptions={null,.1,.25,.5,1,2};
            string[] recoveryLabels={"HOLD","100 MS","250 MS","500 MS","1 S","2 S"};
            var recovery=world.GetPlatformObstructionRecoverySeconds(pid);
            ui.Choice("OBSTRUCTION RECOVERY",recovery is double seconds?$"{seconds*1000:F0} MS":"HOLD",recoveryLabels,
                i=>PbEdit(()=>world.ConfigurePlatformObstructionRecovery(pid,recoveryOptions[i])));
            var remaining=world.GetPlatformObstructionRemainingSeconds(pid);
            ui.Add("PROP OBSTRUCTION",!world.IsPropObstructed(pid)?"CLEAR":remaining is double wait?$"RETURN IN {wait*1000:F0} MS":"BLOCKED / MANUAL HOLD",null);
            if(world.IsPropObstructed(pid))
                ui.Add("HOLD PLATFORM","CANCEL AUTO RECOVERY",()=>PbEdit(()=>world.ControlPlatform(pid,PlatformPlaybackCommand.Pause)));
            ui.Add("PLATFORM VELOCITY",$"{sample.Velocity.X:F2}, {sample.Velocity.Y:F2}",null);
        }
        ui.Toggle("OBSERVE FACE CONTACTS",_pbContactObservation,()=>_pbContactObservation=!_pbContactObservation);
        if(_pbContactObservation)
        {
            var edges=new List<PhysicalBodyPair>(); var observed=frame.Bodies;
            // Geometry-only observation. Excludes fixed/fixed pairs. Not a solver or an active contact list.
            foreach(var a in observed.Where(b=>b.Id.Kind is PhysicalBodyKind.Dynamic or PhysicalBodyKind.KinematicCharacter))
                foreach(var b in observed)
                    if(a.Id!=b.Id && BodyContactGraph.TouchingFaces(a.Bounds,b.Bounds)) edges.Add(new(a.Id,b.Id));
            var islands=BodyContactGraph.Build(edges);
            ui.Add("FACE CANDIDATES / ISLANDS",$"{edges.Distinct().Count()} / {islands.Count}",null);
            ui.Add("CONTACT OBSERVATION","GEOMETRY ONLY / NOT RESOLVED",null);
        }
        if(world.DynamicBodies is not DynamicBodyWorld dynamics) {ui.Add("DYNAMIC BODIES","NO AUTHORED FIXTURES",null);return;}
        _bodyLabMaterials=dynamics.Materials;
        ui.Add("DYNAMIC BODIES",dynamics.Bodies.Count.ToString(),null);
        ui.Add("SWEEPS / CONTACTS",$"{dynamics.Metrics.Sweeps} / {dynamics.Metrics.Contacts}",null);
        ui.Add("PLATFORM CONTACTS / STOPS",$"{dynamics.PlatformContacts} / {world.PropPlatformStops}",null);
        ui.Add("PLATFORM RECOVERY ATTEMPTS",world.PropPlatformRecoveryAttempts.ToString(),null);
        ui.Add("PROPS CRUSH DESTROYED",dynamics.DestroyedByPlatform.ToString(),null);
        ui.Add("PROP PAIR IMPACTS",dynamics.PairContacts.ToString(),null);
        ui.Add("LARGEST CONTACT ISLAND",dynamics.LargestContactIsland.ToString(),null);
        ui.Add("LAST DYNAMIC STEP",$"{dynamics.LastStepMilliseconds:F3} MS",null);
        ui.Add("RESET BODIES","RELOAD FIXTURES",()=>PbEdit(()=>{LoadPbFixtures().TryInstall(world,_ldtkLevel!.World.LevelId,LoadPbMaterials(),automaticContactDomain:world.AutomaticContactDomainSelection);_pbSelected=1;_pbTerrainId=-1;}));
        ui.Add("RELOAD PHYSICS MATERIALS","READ JSON",()=>PbEdit(()=>dynamics.ReloadMaterials(LoadPbMaterials())));
        ui.Add("SPAWN WOOD CRATE","ABOVE PLAYER",()=>PbEdit(()=>{
            int id=dynamics.Bodies.Select(b=>b.Id.LocalId).DefaultIfEmpty(0).Max()+1;
            dynamics.Add(new(new(PhysicalBodyKind.Dynamic,id),new(.5,.5),"Wood"),new DynamicBodySettings{Filter=new(BodyCollisionLayer.Dynamic,BodyCollisionLayer.All)},world.GetPlayer(1).Bounds.Center+new Vector2D(0,3));_pbSelected=id;
        }));
        if(!dynamics.Bodies.Any(b=>b.Settings.RotationEnabled||b.Settings.AngularContacts)) BuildUnifiedDomainControls(ui,dynamics);
        var bodies=dynamics.Bodies.ToArray();
        if(bodies.Length>0)
        {
            if(!bodies.Any(b=>b.Id.LocalId==_pbSelected)) _pbSelected=bodies[0].Id.LocalId;
            var body=dynamics.Get(_pbSelected);int id=body.Id.LocalId;
            ui.Choice("SELECT BODY",id.ToString(),bodies.Select(b=>b.Id.LocalId.ToString()).ToArray(),i=>{_pbSelected=bodies[i].Id.LocalId;_pbTerrainId=-1;});
            ui.Add("REMOVE SELECTED BODY","REMOVE",()=>PbEdit(()=>dynamics.Remove(id)));
            string[] names=dynamics.Materials.Materials.Keys.ToArray();
            ui.Choice("BODY MATERIAL",body.Definition.MaterialId,names,i=>PbEdit(()=>dynamics.Configure(id,names[i],body.Definition.MassOverride,body.Settings)));
            ui.Choice("MASS OVERRIDE",body.Definition.MassOverride?.ToString("F1")??"DENSITY",new[]{"DENSITY","1","5","20"},i=>PbEdit(()=>dynamics.Configure(id,body.Definition.MaterialId,new double?[]{null,1,5,20}[i],body.Settings)));
            ui.Add("EFFECTIVE MASS",body.Definition.ResolveMass(dynamics.Materials)!.Value.ToString("F2"),null);
            ui.Choice("GRAVITY SCALE",body.Settings.GravityScale.ToString("F1"),new[]{"0","0.5","1","2"},i=>PbEdit(()=>dynamics.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {GravityScale=new[]{0d,.5,1,2}[i]})));
            ui.Choice("BOUNCE CUTOFF (UNITS/S)",body.Settings.BounceThreshold.ToString("F2"),new[]{"0","0.25","0.5","1","2","5"},i=>PbEdit(()=>dynamics.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {BounceThreshold=new[]{0d,.25,.5,1,2,5}[i]})));
            if(!body.Settings.RotationEnabled||body.Settings.AngularContacts)ui.Toggle("TERRAIN COLLISION",(body.Settings.Filter.Mask&BodyCollisionLayer.Terrain)!=0,()=>PbEdit(()=>dynamics.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {Filter=new(body.Settings.Filter.Category,body.Settings.Filter.Mask^BodyCollisionLayer.Terrain)})));
            if(!body.Settings.RotationEnabled&&!dynamics.UnifiedContactDomainEnabled&&!world.AutomaticContactDomainSelection)
            {
                // Rotation-locked boxes now support the motor in either lane.
                bool mixed=body.Settings.AngularContacts;
                ui.Add("CONTACT SOLVER",mixed?"MIXED / LOCKED":"PB01 / LOCKED",()=>PbEdit(()=>{
                    var current=dynamics.Get(id);var mask=current.Settings.Filter.Mask;
                    bool toMixed=!current.Settings.AngularContacts;
                    // Do not change a collision lane while a character is touching it.
                    var a=current.Bounds;
                    foreach(var player in WorldPhysicalBodyView.Capture(world).Bodies.Where(b=>b.Id.Kind==PhysicalBodyKind.KinematicCharacter))
                    {
                        var q=player.Bounds;
                        if(q.Right>=a.Left-.01&&q.Left<=a.Right+.01&&q.Top>=a.Bottom-.01&&q.Bottom<=a.Top+.01)
                            throw new InvalidOperationException("MOVE PLAYER AWAY BEFORE CHANGING SOLVER");
                    }
                    var retained=mask&(BodyCollisionLayer.Terrain|BodyCollisionLayer.Platform|BodyCollisionLayer.Character);
                    if(toMixed&&(mask&BodyCollisionLayer.Dynamic)!=0)retained|=BodyCollisionLayer.AngularDynamic;
                    if(!toMixed&&(mask&BodyCollisionLayer.AngularDynamic)!=0)retained|=BodyCollisionLayer.Dynamic;
                    dynamics.Configure(id,current.Definition.MaterialId,current.Definition.MassOverride,current.Settings with
                    {Filter=new(toMixed?BodyCollisionLayer.AngularDynamic:BodyCollisionLayer.Dynamic,retained)});
                }));
                ui.Add("SOLVER MIGRATION", "TOGGLE CONTACT SOLVER / RETAIN PLAYER MASK",null);
            }
            var propLayer=body.Settings.AngularContacts?BodyCollisionLayer.AngularDynamic:BodyCollisionLayer.Dynamic;
            if(!body.Settings.RotationEnabled||body.Settings.AngularContacts)ui.Toggle("PROP COLLISION",(body.Settings.Filter.Mask&propLayer)!=0,()=>PbEdit(()=>dynamics.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {Filter=new(body.Settings.Filter.Category,body.Settings.Filter.Mask^propLayer)})));
            if(!body.Settings.RotationEnabled||body.Settings.ShapeCharacterCoupling)ui.Toggle("CHARACTER COLLISION",DynamicBodyWorld.CharacterSolid(body),()=>PbEdit(()=>dynamics.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {Filter=new(body.Settings.Filter.Category,body.Settings.Filter.Mask^BodyCollisionLayer.Character)})));
            if(!body.Settings.RotationEnabled||body.Settings.AngularContacts)ui.Toggle("PLATFORM COLLISION",DynamicBodyWorld.PlatformSolid(body),()=>PbEdit(()=>dynamics.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {Filter=new(body.Settings.Filter.Category,body.Settings.Filter.Mask^BodyCollisionLayer.Platform)})));
            var responses=new[]{RigidBodyCrushResponse.StopPlatform,RigidBodyCrushResponse.Destroy};
            ui.Choice("PROP CRUSH RESPONSE",body.Settings.CrushResponse.ToString(),responses.Select(r=>r.ToString()).ToArray(),i=>PbEdit(()=>dynamics.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {CrushResponse=responses[i]})));
            var others=bodies.Where(b=>b.Id.LocalId!=id).Select(b=>b.Id.LocalId).ToArray();
            if(others.Length>0)
            {
                if(!others.Contains(_pbOtherBodyId))_pbOtherBodyId=others[0];int other=_pbOtherBodyId;
                ui.Choice("PROP PAIR ID",other.ToString(),others.Select(x=>x.ToString()).ToArray(),i=>_pbOtherBodyId=others[i]);
                ui.Toggle("IGNORE PROP PAIR",dynamics.IsBodyPairExcluded(id,other),()=>PbEdit(()=>dynamics.SetBodyPairExcluded(id,other,!dynamics.IsBodyPairExcluded(id,other))));
            }
            ui.Add("IMPULSE LEFT","-5",()=>PbEdit(()=>dynamics.ApplyImpulse(id,new(-5,0))));
            ui.Add("IMPULSE RIGHT","+5",()=>PbEdit(()=>dynamics.ApplyImpulse(id,new(5,0))));
            ui.Add("IMPULSE UP","+8",()=>PbEdit(()=>dynamics.ApplyImpulse(id,new(0,8))));
            ui.Add("FORCE NEXT TICK","+120 X",()=>PbEdit(()=>dynamics.ApplyForce(id,new(120,0))));
            if(world.StaticColliders.Count>0)
            {
                if(!world.StaticColliders.Any(c=>c.Id==_pbTerrainId)) _pbTerrainId=world.StaticColliders.OrderBy(c=>Math.Abs(c.Bounds.Center.X-body.Bounds.Center.X)+Math.Abs(c.Bounds.Center.Y-body.Bounds.Center.Y)).First().Id;
                var ids=world.StaticColliders.Select(c=>c.Id).OrderBy(x=>x).ToArray();int terrain=_pbTerrainId;
                ui.Choice("TERRAIN PAIR ID",terrain.ToString(),ids.Select(x=>x.ToString()).ToArray(),i=>_pbTerrainId=ids[i]);
                ui.Choice("TERRAIN MATERIAL",dynamics.TerrainMaterial(terrain),names,i=>PbEdit(()=>dynamics.SetTerrainMaterial(terrain,names[i])));
                ui.Toggle("IGNORE SELECTED PAIR",dynamics.IsExcluded(id,terrain),()=>PbEdit(()=>dynamics.SetExcluded(id,terrain,!dynamics.IsExcluded(id,terrain))));
            }
            ui.Add("VELOCITY",$"{body.Velocity.X:F2}, {body.Velocity.Y:F2}",null);
        }
        ui.Choice("CHARACTER PUSH FORCE",world.CharacterPushForce.ToString("F0"),new[]{"0","30","60","120","240"},i=>PbEdit(()=>world.SetCharacterPushForce(new[]{0d,30,60,120,240}[i])));
        ui.Add("CHAR PUSH REQUESTS / IMPACTS",$"{dynamics.CharacterPushes} / {dynamics.CharacterBoundaryImpacts}",null);
        ui.Add("CHARACTER / PROP CONTACTS","STAGED / NO MOVING SUPPORT",null);
        ui.Add("STATUS",_pbNotice,null);
        var materials=dynamics.Materials;var materialNames=materials.Materials.Keys.ToArray();
        if(!materials.Materials.ContainsKey(_bodyLabFirst)) _bodyLabFirst="Default";
        if(!materials.Materials.ContainsKey(_bodyLabSecond)) _bodyLabSecond="Default";
        ui.Choice("PREVIEW MATERIAL A",_bodyLabFirst,materialNames,i=>_bodyLabFirst=materialNames[i]);
        ui.Choice("PREVIEW MATERIAL B",_bodyLabSecond,materialNames,i=>_bodyLabSecond=materialNames[i]);
        var contact=materials.ResolveContact(_bodyLabFirst,_bodyLabSecond);
        ui.Add("STATIC / SLIDING FRICTION",$"{contact.StaticFriction:F3} / {contact.DynamicFriction:F3}",null);
        ui.Add("RESTITUTION",contact.Restitution.ToString("F3"),null);
    }
    private void BuildUnifiedDomainControls(InteractiveControlPanel ui,DynamicBodyWorld world)
    {
        ui.Toggle("RENDER INTERPOLATION (UNLIT)",_interpolatePhysics,()=>{_interpolatePhysics=!_interpolatePhysics;_worldRenderHistory.Reset();});
        ui.Toggle("REST CONTACT WARM START",world.RestWarmStartingEnabled,()=>world.SetRestWarmStarting(!world.RestWarmStartingEnabled));
        ui.Add("REST CACHE / WARM STARTS",$"{world.CachedRestContacts} / {world.LastRestWarmStarts}",null);
        ui.Add("UNIFIED CONTACT DOMAIN",world.UnifiedContactDomainEnabled?"SHARED / ACTIVE":world.AutomaticContactDomainSelection?"AUTO / ANALYTICAL":"ANALYTICAL OR COMPARISON",world.UnifiedContactDomainEnabled||world.AutomaticContactDomainSelection?null:()=>
        {
            _pbNotice=world.TryEnableUnifiedContactDomain(out var reason)?"MIGRATED / RESTART LEVEL TO RESTORE":reason;
        });
    }
    private void BuildRotationControls(InteractiveControlPanel ui)
    {
        ui.Add("PB02 ANGULAR / GEOMETRY","MIXED PROPS / TERRAIN / PLATFORMS",null);
        if(_worldClockTest is not WorldSession world||world.DynamicBodies is not DynamicBodyWorld d)return;
        BuildUnifiedDomainControls(ui,d);
        var bodies=d.Bodies.Where(b=>b.Settings.RotationEnabled||b.Settings.AngularContacts).ToArray();
        ui.Add(IsSurfaceLab?"RESET SURFACE LAB":"RESET ROTATION LAB","R/T / RESTART ALL FIXTURES",()=>{_flow.RequestRestart();});
        if ((IsRotationLab || IsSurfaceLab) && world.HasPlayer(1))
        {
            var life = world.GetPlayer(1).Life;
            if (life.IsDead && life.Mode == WorldRespawnMode.Manual && life.RespawnAllowed)
                ui.Add("REQUEST RESPAWN", "WHEN SAFE", () => PbEdit(() => world.RequestPlayerRespawn(1)));
        }
        if(bodies.Length==0)return;
        if(!bodies.Any(b=>b.Id.LocalId==_pbRotationSelected))_pbRotationSelected=bodies[0].Id.LocalId;
        int id=_pbRotationSelected;var body=d.Get(id);
        ui.Choice("SELECT ROTATING / MIXED BODY",id.ToString(),bodies.Select(b=>b.Id.LocalId.ToString()).ToArray(),i=>_pbRotationSelected=bodies[i].Id.LocalId);
        ui.Add("CONTACT MODE",body.Settings.AngularContacts?(DynamicBodyWorld.PlatformSolid(body)?"TERRAIN / ANGULAR / PLATFORM":"TERRAIN / ANGULAR ONLY"):"FREE / NON-SOLID",null);
        ui.Add("SHAPE / ROTATION",$"{body.Settings.ShapeKind.ToString().ToUpperInvariant()} / {(body.Settings.RotationEnabled?"FREE":"LOCKED")}",null);
        ui.Add("MIXED CONTACT SAMPLES / TICK",d.LastMixedContactPoints.ToString(),null);
        ui.Add("ANGULAR CONTACT POINTS / SUBSTEPS",$"{d.AngularContacts} / {d.LastAngularSubsteps}",null);
        ui.Add("LAST DYNAMIC MS / PROJECT PASSES",$"{d.LastStepMilliseconds:F3} / {d.LastAngularProjectionPasses}",null);
        ui.Add("LINEAR SPEED X / Y",$"{body.Velocity.X:F3} / {body.Velocity.Y:F3}",null);
        ui.Add("ANGLE (DEG)",(body.Angular.Angle*180/Math.PI).ToString("F1"),null);
        ui.Add("ANGULAR SPEED (RAD/S)",body.Angular.Velocity.ToString("F3"),null);
        ui.Add("MASS / INERTIA",$"{body.Definition.ResolveMass(d.Materials):F2} / {(body.Settings.RotationEnabled?d.MomentOfInertia(id).ToString("F3"):"LOCKED")}",null);
        if(body.Settings.RotationEnabled)
        {
            ui.Add("ANGULAR IMPULSE CCW","+1",()=>PbEdit(()=>d.ApplyAngularImpulse(id,1)));
            ui.Add("ANGULAR IMPULSE CW","-1",()=>PbEdit(()=>d.ApplyAngularImpulse(id,-1)));
            ui.Add("TORQUE NEXT TICK","+60",()=>PbEdit(()=>d.ApplyTorque(id,60)));
            ui.Add("OFF-CENTER IMPULSE","+1 X AT LOCAL TOP",()=>PbEdit(()=>{
                var current=d.Get(id);
                d.ApplyImpulseAtOffset(id,new(1,0),current.Angular.TransformOffset(new(0,current.Definition.HalfExtents.Y)));
            }));
            ui.Add("STOP ANGULAR SPEED","COUNTER IMPULSE",()=>PbEdit(()=>{
                var current=d.Get(id);d.ApplyAngularImpulse(id,-d.MomentOfInertia(id)*current.Angular.Velocity);
            }));
            ui.Choice("ANGULAR DAMPING",body.Settings.AngularDamping.ToString("F1"),new[]{"0","0.5","1","2"},i=>PbEdit(()=>d.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {AngularDamping=new[]{0d,.5,1,2}[i]})));
        }
        ui.Add("CENTER IMPULSE","+1 X / NO TORQUE",()=>PbEdit(()=>d.ApplyImpulse(id,new(1,0))));
        if(body.Settings.AngularContacts)
        {
            ui.Add("KICK LEFT","-5 X AT CENTER",()=>PbEdit(()=>d.ApplyImpulse(id,new(-5,0))));
            ui.Add("KICK RIGHT","+5 X AT CENTER",()=>PbEdit(()=>d.ApplyImpulse(id,new(5,0))));
            if(body.Settings.RotationEnabled)ui.Add("TIP RIGHT","+5 X AT LOCAL TOP",()=>PbEdit(()=>{
                var current=d.Get(id);d.ApplyImpulseAtOffset(id,new(5,0),current.Angular.TransformOffset(new(0,current.Definition.HalfExtents.Y)));
            }));
            if(!body.Settings.RotationEnabled||body.Settings.ShapeCharacterCoupling)ui.Toggle("CHARACTER COLLISION",DynamicBodyWorld.CharacterSolid(body),()=>PbEdit(()=>d.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {Filter=new(body.Settings.Filter.Category,body.Settings.Filter.Mask^BodyCollisionLayer.Character)})));
            ui.Toggle("MIXED PROP COLLISION",(body.Settings.Filter.Mask&BodyCollisionLayer.AngularDynamic)!=0,()=>PbEdit(()=>d.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {Filter=new(BodyCollisionLayer.AngularDynamic,body.Settings.Filter.Mask^BodyCollisionLayer.AngularDynamic)})));
            ui.Toggle("PLATFORM COLLISION",DynamicBodyWorld.PlatformSolid(body),()=>PbEdit(()=>d.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {Filter=new(BodyCollisionLayer.AngularDynamic,body.Settings.Filter.Mask^BodyCollisionLayer.Platform)})));
            ui.Choice("CRUSH RESPONSE",body.Settings.CrushResponse.ToString(),new[]{"StopPlatform","Destroy"},i=>PbEdit(()=>d.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {CrushResponse=i==0?RigidBodyCrushResponse.StopPlatform:RigidBodyCrushResponse.Destroy})));
            ui.Toggle("ALLOW BODY SLEEP",body.Settings.AllowSleep,()=>PbEdit(()=>d.Configure(id,body.Definition.MaterialId,body.Definition.MassOverride,body.Settings with {AllowSleep=!body.Settings.AllowSleep})));
            ui.Add("REST STATE",body.Sleeping?"SLEEPING":$"ACTIVE / {body.RestSeconds:F2} S",null);
            ui.Toggle("ACTUAL CONTACT OVERLAY",_pbAngularContactOverlay,()=>_pbAngularContactOverlay=!_pbAngularContactOverlay);
        }
        var paths=world.MovingPlatformTrajectories.ToArray();
        if(paths.Length>0)
        {
            if(!paths.Any(p=>p.Id==_pbPlatformId))_pbPlatformId=paths[0].Id;
            var path=paths.Single(p=>p.Id==_pbPlatformId);int pid=path.Id;
            ui.Choice("SELECT PLATFORM",pid.ToString(),paths.Select(p=>p.Id.ToString()).ToArray(),i=>_pbPlatformId=paths[i].Id);
            ui.Toggle("PLATFORM PAUSED",path.IsPaused(world.WorldTimeSeconds),()=>PbEdit(()=>world.ControlPlatform(pid,path.IsPaused(world.WorldTimeSeconds)?PlatformPlaybackCommand.Resume:PlatformPlaybackCommand.Pause)));
            ui.Add("REVERSE PLATFORM","AT CURRENT TICK",()=>PbEdit(()=>world.ControlPlatform(pid,PlatformPlaybackCommand.Reverse)));
            ui.Add("PLATFORM CONTACTS / STOPS",$"{d.PlatformContacts} / {world.PropPlatformStops}",null);
            double?[] delays={null,.1,.25,.5,1,2};
            var recovery=world.GetPlatformObstructionRecoverySeconds(pid);
            ui.Choice("OBSTRUCTION RECOVERY",recovery is double seconds?$"{seconds*1000:F0} MS":"HOLD",new[]{"HOLD","100 MS","250 MS","500 MS","1 S","2 S"},i=>PbEdit(()=>world.ConfigurePlatformObstructionRecovery(pid,delays[i])));
            var remaining=world.GetPlatformObstructionRemainingSeconds(pid);
            ui.Add("PROP OBSTRUCTION",!world.IsPropObstructed(pid)?"CLEAR":remaining is double wait?$"RETURN IN {wait*1000:F0} MS":"BLOCKED / HOLD",null);
        }
        ui.Toggle("PB02B CONTACT PROBE",_pbGeometryProbe,()=>_pbGeometryProbe=!_pbGeometryProbe);
        if(_pbGeometryProbe)
        {
            ui.Choice("PROBE TARGET",_pbGeometryCircle?"CIRCLE":"BOX",new[]{"BOX","CIRCLE"},i=>_pbGeometryCircle=i==1);
            ui.Choice("TARGET OFFSET",PbProbeOffsets[_pbGeometryOffsetIndex].ToString("F2"),new[]{"0.60","1.25","2.00","3.00"},i=>_pbGeometryOffsetIndex=i);
            if(!_pbGeometryCircle)ui.Choice("TARGET ANGLE",(PbProbeAngles[_pbGeometryAngleIndex]*180/Math.PI).ToString("F0"),new[]{"0","30","45","90"},i=>_pbGeometryAngleIndex=i);
            var shape=RotatedShape.FromBody(body);var target=PbProbeTarget(body);var contact=RotatedCollision.Query(shape,target);
            var sweep=RotatedCollision.Sweep(shape,body.Velocity,body.Angular.Velocity,target,Vector2D.Zero,0,.25);
            ui.Add("SIGNED SEPARATION",contact.Separation.ToString("F6"),null);
            ui.Add("CONTACTS / NORMAL",$"{contact.Count} / {contact.Normal.X:F2},{contact.Normal.Y:F2}",null);
            ui.Add("SWEEP NEXT 250MS",sweep.Status==RotatedSweepStatus.Hit?$"HIT {sweep.Time*1000:F2} MS":sweep.Status.ToString().ToUpperInvariant(),null);
        }
        ui.Add("STATUS",_pbNotice,null);
        if(IsRotationLab||IsSurfaceLab){ui.Toggle("GRID OVERLAY",_spatialGrid,()=>_spatialGrid=!_spatialGrid);ui.Toggle("QUERY OVERLAY",_spatialQuery,()=>_spatialQuery=!_spatialQuery);}
    }
    private void DrawRotationFixture(Camera2DView camera,DynamicBodyState body,WorldSession world)
    {
        Vector2 Screen(Vector2D p)=>new((float)((p.X-camera.Left)*camera.PixelsPerWorldUnit),(float)(camera.ViewportHeight-(p.Y-camera.Bottom)*camera.PixelsPerWorldUnit));
        var h=body.Definition.HalfExtents;var center=body.Bounds.Center;
        var shape=RotatedShape.FromBody(body);
        Vector2 Point(Vector2D offset)=>Screen(center+body.Angular.TransformOffset(offset));
        var color=!AutomatedLaunch&&body.Id.LocalId==_pbRotationSelected?Color.Yellow:body.Sleeping?Color.LightGreen:body.Settings.RotationEnabled?Color.MediumPurple:Color.MediumTurquoise;
        void Line(Vector2 a,Vector2 b)
        {
            var delta=b-a;
            _spriteBatch!.Draw(_pixel!,a,null,color,(float)Math.Atan2(delta.Y,delta.X),Vector2.Zero,new Vector2(delta.Length(),2),Microsoft.Xna.Framework.Graphics.SpriteEffects.None,0);
        }
        if(body.Settings.AngularContacts)
        {
            var fill=body.Definition.MaterialId switch {"Rubber"=>Color.IndianRed,"Ice"=>Color.LightSkyBlue,"Metal"=>Color.SlateGray,"Stone"=>Color.Gray,_=>Color.SandyBrown};
            var screen=Screen(center);float scale=(float)camera.PixelsPerWorldUnit;
            if(shape.Kind==RotatedShapeKind.Box)
                _spriteBatch!.Draw(_pixel!,screen,null,fill,-(float)body.Angular.Angle,new Vector2(.5f,.5f),new Vector2((float)(2*h.X)*scale,(float)(2*h.Y)*scale),Microsoft.Xna.Framework.Graphics.SpriteEffects.None,0);
            else if(shape.Kind==RotatedShapeKind.Polygon)ShapeDebugRenderer.Draw(_spriteBatch!,_pixel!,camera,shape,fill,color);
            else
            {
                float radius=(float)shape.Radius*scale;
                int top=Math.Max(0,(int)Math.Floor(screen.Y-radius)),bottom=Math.Min(camera.ViewportHeight-1,(int)Math.Ceiling(screen.Y+radius));
                for(int y=top;y<=bottom;y++)
                {
                    float dy=y+.5f-screen.Y;if(Math.Abs(dy)>radius)continue;
                    float dx=MathF.Sqrt(Math.Max(0,radius*radius-dy*dy));
                    int left=(int)Math.Ceiling(screen.X-dx),right=(int)Math.Floor(screen.X+dx);
                    if(right>=left)_spriteBatch!.Draw(_pixel!,new Rectangle(left,y,right-left+1,1),fill);
                }
            }
        }
        if(shape.Kind!=RotatedShapeKind.Circle)for(int i=0;i<shape.VertexCount;i++)Line(Screen(shape.Vertex(i)),Screen(shape.Vertex((i+1)%shape.VertexCount)));
        else for(int i=0;i<48;i++)
        {
            double a=i*Math.Tau/48,b=(i+1)*Math.Tau/48;
            Line(Screen(center+new Vector2D(Math.Cos(a),Math.Sin(a))*shape.Radius),Screen(center+new Vector2D(Math.Cos(b),Math.Sin(b))*shape.Radius));
        }
        Line(Screen(center),Point(new(h.X,0)));
        if(!AutomatedLaunch&&_pbGeometryProbe&&body.Id.LocalId==_pbRotationSelected)
            DrawPbGeometryProbe(camera,world.DynamicBodies!.Get(body.Id.LocalId));
        if(!AutomatedLaunch&&_pbAngularContactOverlay&&body.Settings.AngularContacts&&body.Id.LocalId==_pbRotationSelected&&world.DynamicBodies is { } dynamics)
        {
            void Contact(RotatedShape other)
            {
                var m=RotatedCollision.Query(dynamics.Get(body.Id.LocalId).Shape,other);
                for(int i=0;i<m.Count;i++)
                {
                    var point=m.Contact(i).PointA;var a=Screen(point);var b=Screen(point-m.Normal*.65);var delta=b-a;
                    _spriteBatch!.Draw(_pixel!,new Rectangle((int)a.X-3,(int)a.Y-3,6,6),Color.LimeGreen);
                    _spriteBatch.Draw(_pixel!,a,null,Color.LimeGreen,(float)Math.Atan2(delta.Y,delta.X),Vector2.Zero,new Vector2(delta.Length(),2),Microsoft.Xna.Framework.Graphics.SpriteEffects.None,0);
                }
            }
            if(body.Settings.Filter.Allows(BodyCollisionFilter.Terrain))foreach(var terrain in world.StaticColliders)
                if(!dynamics.IsExcluded(body.Id.LocalId,terrain.Id))Contact(terrain.CollisionShape??RotatedShape.FromAabb(terrain.Bounds));
            if(DynamicBodyWorld.PlatformSolid(body))foreach(var platform in world.MovingPlatforms)Contact(platform.CollisionShape??RotatedShape.FromAabb(platform.Bounds));
            foreach(var other in dynamics.Bodies)
                if(other.Id!=body.Id&&body.Settings.Filter.Allows(other.Settings.Filter)&&!dynamics.IsBodyPairExcluded(body.Id.LocalId,other.Id.LocalId))Contact(other.Shape);
        }
        var r=camera.WorldRect(body.VisualBounds);
        GymDebugText.Draw(_spriteBatch!,_pixel!,r.X,r.Y-11,$"{body.Id.LocalId} {(body.Settings.AngularContacts?(body.Settings.RotationEnabled?(DynamicBodyWorld.CharacterSolid(body)?"ANGULAR / PLAYER":"ANGULAR / NO PLAYER"):(DynamicBodyWorld.CharacterSolid(body)?"LOCKED / MIXED / PLAYER":"LOCKED / MIXED / NO PLAYER")):"NON-SOLID")}{(body.Sleeping?" / SLEEP":"")}",color,1);
    }
    private void DrawPbGeometryProbe(Camera2DView camera,DynamicBodyState body)
    {
        var shape=RotatedShape.FromBody(body);var target=PbProbeTarget(body);var m=RotatedCollision.Query(shape,target);
        Vector2 Screen(Vector2D p)=>new((float)((p.X-camera.Left)*camera.PixelsPerWorldUnit),(float)(camera.ViewportHeight-(p.Y-camera.Bottom)*camera.PixelsPerWorldUnit));
        void Line(Vector2D p,Vector2D q,Color color)
        {
            var a=Screen(p);var delta=Screen(q)-a;
            _spriteBatch!.Draw(_pixel!,a,null,color,(float)Math.Atan2(delta.Y,delta.X),Vector2.Zero,new Vector2(delta.Length(),2),Microsoft.Xna.Framework.Graphics.SpriteEffects.None,0);
        }
        void Box(Aabb b,Color color)
        {
            var p=new Vector2D(b.Left,b.Top);var q=new Vector2D(b.Right,b.Bottom);
            Line(b.Min,p,color);Line(p,b.Max,color);Line(b.Max,q,color);Line(q,b.Min,color);
        }
        Color c=m.Touching?Color.OrangeRed:Color.LightGreen;
        Box(shape.Bounds,Color.SlateGray);Box(target.Bounds,Color.SlateGray);
        if(target.Kind==RotatedShapeKind.Box)for(int i=0;i<4;i++)Line(target.Vertex(i),target.Vertex((i+1)%4),c);
        else for(int i=0;i<48;i++)
        {
            double a=i*Math.Tau/48,b=(i+1)*Math.Tau/48;
            Line(target.Center+new Vector2D(Math.Cos(a),Math.Sin(a))*target.Radius,target.Center+new Vector2D(Math.Cos(b),Math.Sin(b))*target.Radius,c);
        }
        for(int i=0;i<m.Count;i++)
        {
            var p=m.Contact(i).Midpoint;var q=Screen(p);
            _spriteBatch!.Draw(_pixel!,new Rectangle((int)q.X-3,(int)q.Y-3,6,6),Color.White);
            Line(p,p+m.Normal*.7,Color.Cyan);
        }
        var sweep=RotatedCollision.Sweep(shape,body.Velocity,body.Angular.Velocity,target,Vector2D.Zero,0,.25);
        if(sweep.Status==RotatedSweepStatus.Hit&&sweep.Time>0)
        {
            var hit=shape.At(body.Velocity,body.Angular.Velocity,sweep.Time);
            if(hit.Kind!=RotatedShapeKind.Circle)for(int i=0;i<hit.VertexCount;i++)Line(hit.Vertex(i),hit.Vertex((i+1)%hit.VertexCount),Color.DeepSkyBlue);
            else for(int i=0;i<48;i++)
            {
                double a=i*Math.Tau/48,b=(i+1)*Math.Tau/48;
                Line(hit.Center+new Vector2D(Math.Cos(a),Math.Sin(a))*hit.Radius,hit.Center+new Vector2D(Math.Cos(b),Math.Sin(b))*hit.Radius,Color.DeepSkyBlue);
            }
        }
        var r=camera.WorldRect(target.Bounds);
        GymDebugText.Draw(_spriteBatch!,_pixel!,r.X,r.Y+r.Height+3,"QUERY ONLY",c,1);
    }
    private int _surfaceProbeId=8101,_surfaceProbeFraction=2,_surfaceProbeSlope=2;
    private bool _surfaceProbeVisible=true;
    private static readonly double[] SurfaceFractions={.05,.25,.5,.75,.95};
    private static readonly double[] SurfaceSlopes={15,30,45,60,75};
    private static (int Id,RotatedShape Shape,MovingPlatformSample? Sample)[] SurfaceShapes(WorldSession world)
    {
        return world.StaticColliders.Where(c=>c.CollisionShape is not null).Select(c=>(c.Id,c.CollisionShape!,(MovingPlatformSample?)null))
            .Concat(world.MovingPlatforms.Where(p=>p.CollisionShape is not null).Select(p=>(p.PlatformId,p.CollisionShape!,(MovingPlatformSample?)p))).OrderBy(p=>p.Item1).ToArray();
    }
    private (Aabb Box,SurfaceProbeResult Result) SurfaceProbe(RotatedShape shape)
    {
        var b=shape.Bounds;double x=b.Left+b.Width*SurfaceFractions[_surfaceProbeFraction];
        var box=Aabb.FromCenterAndHalfExtents(new(x,b.Top+1.05),new(.4,.8));
        return (box,CharacterSurfaceQuery.ProbeGround(box,shape,b.Height+1,SurfaceSlopes[_surfaceProbeSlope]));
    }
    private void BuildSurfaceControls(InteractiveControlPanel ui)
    {
        if(_worldClockTest is not WorldSession world)return;
        // The scene restart restores the authored slope setting. Keep the UI
        // probe and actual character limit synchronized.
        int slopeIndex=Array.IndexOf(SurfaceSlopes,world.SurfaceMaxSlopeDegrees);
        if(slopeIndex>=0)_surfaceProbeSlope=slopeIndex;
        ui.Add("SURFACE INTERACTION","PLAYER + RIGID BODY / EXPERIMENTAL",null);
        ui.Add("SIM BACKLOG / DISCARDED TIME",$"{_fixedScheduler.PendingMilliseconds:F1} / {_fixedScheduler.DiscardedMilliseconds:F1} MS",null);
        ui.Add("SIM OVERLOAD UPDATES",_fixedScheduler.OverloadUpdates.ToString(),null);
        ui.Add("WORLD TICK LAST / P95 / PEAK",$"{_worldStepTimes.Latest:F2} / {_worldStepTimes.P95:F2} / {_worldStepTimes.Peak:F2} MS",null);
        if(world.HasPlayer(1))ui.Add("PLAYER SUBSTEPS / SPEED",$"{world.GetPlayer(1).SurfaceSubsteps} / {world.GetPlayer(1).Velocity.X:F2}, {world.GetPlayer(1).Velocity.Y:F2}",null);
        if(world.DynamicBodies is { } bodies)
        {
            ui.Add("SLEEPING BODIES",$"{bodies.SleepingBodies}/{bodies.Bodies.Count}",null);
            ui.Add("VELOCITY CONSTRAINT VISITS",bodies.LastAngularVelocityConstraintVisits.ToString(),null);
            ui.Add("CONTACT IMPULSES / POINTS",$"{bodies.LastSurfaceImpulsePushes} / {bodies.LastSurfaceImpulseContacts}",null);
            ui.Add("SHAPE SOLVE REUSE",$"{(bodies.LastStepReusedShapePrediction?"REUSED":"DIRECT")} / {bodies.ReusedShapePredictions} TICKS",null);
            if(bodies.Bodies.Any(b=>b.Id.LocalId==16))ui.Add("DROP PLAYER NEAR MIXED REST STACK","BODIES 16 / 17",()=>
            {
                if(!world.HasPlayer(1)||!bodies.Bodies.Any(b=>b.Id.LocalId==16))return;
                var crate=bodies.Get(16).Bounds;var player=world.GetPlayer(1).Bounds;
                var target=Aabb.FromCenterAndHalfExtents(new(crate.Left-player.Width/2-.25,crate.Top+player.Height/2+.4),new(player.Width/2,player.Height/2));
                _pbNotice=world.TryRespawnPlayer(1,target,out var reason)?"PLAYER REPOSITIONED":reason;
            });
            if(bodies.Bodies.Any(b=>b.Id.LocalId==14))ui.Add("DROP PLAYER NEAR PUSH CHAIN","BODIES 14 / 15",()=>
            {
                if(!world.HasPlayer(1)||!bodies.Bodies.Any(b=>b.Id.LocalId==14))return;
                var crate=bodies.Get(14).Bounds;var player=world.GetPlayer(1).Bounds;
                var target=Aabb.FromCenterAndHalfExtents(new(crate.Left-player.Width/2-.35,crate.Bottom+player.Height/2+.15),new(player.Width/2,player.Height/2));
                _pbNotice=world.TryRespawnPlayer(1,target,out var reason)?"PLAYER REPOSITIONED":reason;
            });
        }
        var shapes=SurfaceShapes(world);if(shapes.Length==0)return;
        if(!shapes.Any(p=>p.Id==_surfaceProbeId))_surfaceProbeId=shapes[0].Id;
        ui.Choice("SELECT SURFACE",SurfaceStationLabel(_surfaceProbeId),shapes.Select(p=>SurfaceStationLabel(p.Id)).ToArray(),i=>_surfaceProbeId=shapes[i].Id);
        ui.Toggle("GROUND QUERY OVERLAY",_surfaceProbeVisible,()=>_surfaceProbeVisible=!_surfaceProbeVisible);
        ui.Choice("PROBE X POSITION",$"{SurfaceFractions[_surfaceProbeFraction]*100:F0}%",new[]{"5%","25%","50%","75%","95%"},i=>_surfaceProbeFraction=i);
        ui.Choice("MAX WALKABLE ANGLE",$"{SurfaceSlopes[_surfaceProbeSlope]:F0} DEG",new[]{"15","30","45","60","75"},i=>{_surfaceProbeSlope=i;world.SurfaceMaxSlopeDegrees=SurfaceSlopes[i];});
        var selected=shapes.Single(p=>p.Id==_surfaceProbeId);var probe=SurfaceProbe(selected.Shape).Result;
        ui.Add("DROP PLAYER AT SURFACE","CURRENT POSE / PROBE X",()=>
        {
            if(!world.HasPlayer(1))return;
            var b=selected.Shape.Bounds;var player=world.GetPlayer(1).Bounds;
            var target=Aabb.FromCenterAndHalfExtents(new(b.Left+b.Width*SurfaceFractions[_surfaceProbeFraction],b.Top+player.Height/2+.15),new(player.Width/2,player.Height/2));
            _pbNotice=world.TryRespawnPlayer(1,target,out var reason)?"PLAYER REPOSITIONED":reason;
        });
        ui.Add("GROUND QUERY",probe.Status==SurfaceProbeStatus.Hit?(probe.Walkable?"WALKABLE":"STEEP / SIDE"):probe.Status.ToString(),null);
        ui.Add("SURFACE NORMAL",$"{probe.Normal.X:F3}, {probe.Normal.Y:F3}",null);
        if(selected.Sample is { } sample)
        {
            ui.Add("ANGULAR SPEED",$"{sample.AngularVelocity:F3} RAD/S",null);
            if(probe.Status==SurfaceProbeStatus.Hit){var v=sample.PointVelocity(probe.Point);ui.Add("POINT VELOCITY",$"{v.X:F3}, {v.Y:F3}",null);}
        }
    }
    private static string SurfaceStationLabel(int id)=>id switch {8104=>"8104 / WAYPOINT RAMP",8107=>"8107 / CONTINUOUS SPIN",8116=>"8116 / 60 DEG RAMP",8117=>"8117 / 76 DEG RAMP",8118=>"8118 / COMPOUND BASE",8119=>"8119 / COMPOUND LEFT",8120=>"8120 / COMPOUND RIGHT",_=>id.ToString()};
    private void DrawSurfaceProbes(Camera2DView camera,WorldSession world)
    {
        foreach(var surface in SurfaceShapes(world))
        {
            var b=surface.Shape.Bounds;if(b.Right<camera.Left||b.Left>camera.Left+camera.VisibleWidth||b.Top<camera.Bottom||b.Bottom>camera.Bottom+camera.VisibleHeight)continue;
            var r=camera.WorldRect(b);var color=surface.Id==_surfaceProbeId?Color.Yellow:Color.MediumTurquoise;
            GymDebugText.Draw(_spriteBatch!,_pixel!,r.X,r.Y-12,$"{SurfaceStationLabel(surface.Id)} / SOLID",color,1);
            if(!_surfaceProbeVisible||surface.Id!=_surfaceProbeId)continue;
            var (box,probe)=SurfaceProbe(surface.Shape);
            ShapeDebugRenderer.Draw(_spriteBatch!,_pixel!,camera,RotatedShape.FromAabb(box),Color.Transparent,Color.SlateGray,false);
            if(probe.Status!=SurfaceProbeStatus.Hit)continue;
            var at=box.Translated(new(0,-probe.Distance));color=probe.Walkable?Color.LimeGreen:Color.OrangeRed;
            ShapeDebugRenderer.Draw(_spriteBatch!,_pixel!,camera,RotatedShape.FromAabb(at),Color.Transparent,color,false);
            var a=ShapeDebugRenderer.Screen(camera,probe.Point);var end=ShapeDebugRenderer.Screen(camera,probe.Point+probe.Normal*.8);
            ShapeDebugRenderer.Line(_spriteBatch!,_pixel!,a,end,color);
            GymDebugText.Draw(_spriteBatch!,_pixel!,r.X,r.Y+r.Height+3,"GROUND QUERY PROBE",color,1);
        }
    }
    private void DrawPbBodies(Camera2DView camera,WorldSession world)
    {
        _pbVisible=0;_pbVisualTargetVisible=false;
        if(world.DynamicBodies is not DynamicBodyWorld dynamics||_spriteBatch is null||_pixel is null) return;
        if(IsSurfaceLab)DrawSurfaceProbes(camera,world);
        foreach(var committedBody in dynamics.Bodies)
        {
            var b=_interpolateThisDraw?_worldRenderHistory.Body(world,committedBody,WorldRenderAlpha):committedBody;
            var q=b.VisualBounds;
            if(q.Right<camera.Left||q.Left>camera.Left+camera.VisibleWidth||q.Top<camera.Bottom||q.Bottom>camera.Bottom+camera.VisibleHeight) continue;
            var r=camera.WorldRect(q);_pbVisible++;if(b.Id.LocalId==PbVisualTargetId)_pbVisualTargetVisible=true;
            if(b.Settings.RotationEnabled||b.Settings.AngularContacts){DrawRotationFixture(camera,b,world);continue;}
            var color=b.Definition.MaterialId switch {"Rubber"=>Color.IndianRed,"Ice"=>Color.LightSkyBlue,"Metal"=>Color.SlateGray,"Stone"=>Color.Gray,_=>Color.SandyBrown};
            _spriteBatch.Draw(_pixel,new Rectangle(r.X,r.Y,r.Width,r.Height),color);
            _spriteBatch.Draw(_pixel,new Rectangle(r.X+2,r.Y+2,Math.Max(1,r.Width-4),Math.Max(1,r.Height-4)),color*.65f);
            if(!AutomatedLaunch&&b.Id.LocalId==_pbSelected) _spriteBatch.Draw(_pixel,new Rectangle(r.X,r.Y,r.Width,2),Color.Yellow);
        }
    }
    private string PbBodySignature()=>_worldClockTest?.DynamicBodies is DynamicBodyWorld d
        ?string.Join(";",d.Bodies.Select(b=>FormattableString.Invariant($"{b.Id.LocalId}:{b.Bounds.Left:R},{b.Bounds.Bottom:R},{b.Velocity.X:R},{b.Velocity.Y:R},{b.Angular.Angle:R},{b.Angular.Velocity:R}"))):"";
}
