using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using PlatformerSandbox.Foundation.Audio;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Presentation;
using PlatformerSandbox.Gameplay.Combat;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.Input.Local;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gyms;
using PlatformerSandbox.Presentation;

namespace PlatformerSandbox;
public sealed partial class Game1
{
    private bool _gpTuning,_gpRequireNeutral=true,_gpDebug=true,_gpFeedback=true;
    private double _gpHeal;
    private readonly List<CombatEvent> _gpRecent=new();
    private AttackDirection _gpFacing=AttackDirection.Right;
    private void ResetGpPresentation(){_gpRecent.Clear();_gpTuning=false;_gpRequireNeutral=true;_gpHeal=0;_gpFacing=AttackDirection.Right;}
    private static void PrepareGpCombat(WorldSession world,string levelId)
    {
        if(!GameLevelIds.IsCombatLab(levelId))return;
        var lab=CombatLabCatalog.Load(File.ReadAllText(PbContent("GP01Combat.json")),levelId);
        world.Combat=lab.Create(world.GetPlayer(1).Bounds);
        world.ConfigureCrushLifecycle(world.CrushPolicy,new WorldRespawnSettings{Mode=WorldRespawnMode.Delayed,DelayTicks=45});
    }
    private CombatInput CaptureGpCombatInput(WorldSession world,KeyboardState keys,GamePadState pad,bool captured,WorldPlayerCommand command)
    {
        if(world.Combat is null)return default;
        var b=_inputBindings;
        bool keyboard=_inputRouter.Source==LocalInputSource.Keyboard;
        bool held=keyboard?keys.IsKeyDown(b.AttackKey):pad.IsConnected&&pad.IsButtonDown(b.PadAttack);
        if(captured){_gpRequireNeutral=true;return default;}
        if(_gpRequireNeutral){if(held)return default;_gpRequireNeutral=false;}
        bool edge=held&&(keyboard?_previousKeyboard.IsKeyUp(b.AttackKey):_previousGamepad.IsConnected&&!_previousGamepad.IsButtonDown(b.PadAttack));
        double x=command.Advanced.AimX,y=command.Advanced.AimY;
        if(x!=0)_gpFacing=x<0?AttackDirection.Left:AttackDirection.Right;
        var direction=Math.Abs(y)>.5&&Math.Abs(y)>=Math.Abs(x)?(y>0?AttackDirection.Up:AttackDirection.Down):_gpFacing;
        return new CombatInput(edge,direction,command.JumpPressed||command.Advanced.DashPressed);
    }
    private void PresentGpCombat(WorldSession world,WorldStepResult result)
    {
        if(world.Combat is not { } combat)return;
        var events=result.CombatEvents;_gpHeal=0;
        _gpRecent.RemoveAll(e=>combat.Tick-e.Tick>24);
        foreach(var e in events)
        {
            _gpRecent.Add(e);
            if(!_gpFeedback)continue;
            string? cue=e.Kind switch{CombatEventKind.AttackActive=>"combat.swing",CombatEventKind.Hit=>"combat.hit",CombatEventKind.Immune=>"combat.immune",CombatEventKind.Defeated=>"combat.defeated",_=>null};
            if(cue is not null)_audio?.Play(new AudioCueRequest(cue,"level","combat:"+e.SourceId,world.WorldInstanceId+"/combat/"+e.Tick+"/"+e.Sequence,new AudioEmitterPosition(e.Position.X,e.Position.Y,InnerRadius:2.5,OuterRadius:22)));
        }
    }
    private void BuildGpControls(InteractiveControlPanel ui,CombatWorld combat)
    {
        ui.Add("BACK TO MOVEMENT","BACK",()=>{_gpTuning=false;ui.GoToFirstPage();});
        ui.Toggle("PLAYER-FAVORED GEOMETRY",combat.ForgivenessEnabled,()=>combat.ForgivenessEnabled=!combat.ForgivenessEnabled);
        ui.Toggle("HITBOX DEBUG",_gpDebug,()=>_gpDebug=!_gpDebug);
        ui.Toggle("IMPACT FEEDBACK",_gpFeedback,()=>_gpFeedback=!_gpFeedback);
        ui.Add("HEAL PLAYER 25","HEAL",()=>_gpHeal+=25);
        ui.Add("RESET ENCOUNTER","R/T",()=>_flow.RequestRestart());
        var attack=combat.GetAttack(1);
        void Ticks(string name,int current,int[] options,Func<int,AttackDefinition> change)=>ui.Choice(name,current.ToString(),options.Select(x=>x.ToString()).ToArray(),i=>combat.SetAttack(1,change(options[i])));
        Ticks("PLAYER STARTUP TICKS",attack.StartupTicks,new[]{0,1,2,3,6,12},x=>attack with{StartupTicks=x});
        Ticks("PLAYER ACTIVE TICKS",attack.ActiveTicks,new[]{1,2,4,6,10},x=>attack with{ActiveTicks=x});
        Ticks("PLAYER RECOVERY TICKS",attack.RecoveryTicks,new[]{0,3,6,12,24},x=>attack with{RecoveryTicks=x});
        Ticks("PLAYER BUFFER TICKS",attack.BufferTicks,new[]{0,3,7,10,15},x=>attack with{BufferTicks=x});
        ui.Toggle("RECOVERY CANCEL",attack.CancelRecoveryOnMovement,()=>combat.SetAttack(1,attack with{CancelRecoveryOnMovement=!attack.CancelRecoveryOnMovement}));
        foreach(var actor in combat.Snapshot().Where(a=>a.Scripted))
        {
            var enemyAttack=combat.GetAttack(actor.Id);
            ui.Choice("ENEMY "+actor.Id+" WINDUP",enemyAttack.StartupTicks.ToString(),new[]{"12","27","45","60"},i=>combat.SetAttack(actor.Id,enemyAttack with{StartupTicks=new[]{12,27,45,60}[i]}));
        }
    }
    private void DrawGpCombatWorld(Camera2DView view,CombatWorld combat)
    {
        Rectangle Rect(Aabb b)=>new((int)Math.Round((b.Left-view.Left)*view.PixelsPerWorldUnit),(int)Math.Round(view.ViewportHeight-(b.Top-view.Bottom)*view.PixelsPerWorldUnit),Math.Max(1,(int)Math.Round(b.Width*view.PixelsPerWorldUnit)),Math.Max(1,(int)Math.Round(b.Height*view.PixelsPerWorldUnit)));
        void Fill(Rectangle r,Color c)=>_spriteBatch.Draw(_pixel,r,c);
        void Outline(Rectangle r,Color c){Fill(new Rectangle(r.Left,r.Top,r.Width,1),c);Fill(new Rectangle(r.Left,r.Bottom-1,r.Width,1),c);Fill(new Rectangle(r.Left,r.Top,1,r.Height),c);Fill(new Rectangle(r.Right-1,r.Top,1,r.Height),c);}
        foreach(var a in combat.Snapshot())
        {
            var r=Rect(a.Bounds);bool flash=_gpFeedback&&_gpRecent.Any(e=>e.TargetId==a.Id&&e.Kind==CombatEventKind.Hit&&combat.Tick-e.Tick<5);
            if(a.Id!=1)Fill(r,a.Health<=0?new Color(65,68,75):flash?Color.White:a.Scripted?new Color(175,92,72):new Color(145,121,86));
            else if(flash)Fill(r,Color.White*.45f);
            if(a.Health<=0)continue;
            if(a.VisualAttackBox is Aabb visual)
            {
                var vr=Rect(visual);var c=a.Id==1?Color.LightSkyBlue:Color.OrangeRed;
                if(a.Phase==AttackPhase.Startup){if(a.Scripted){Fill(vr,c*.16f);Outline(vr,c*.75f);}}
                else {Fill(vr,c*.40f);Outline(vr,c);}
            }
            if(_gpDebug){Outline(Rect(a.Hurtbox),Color.LimeGreen);if(a.AttackBox is Aabb hit)Outline(Rect(hit),Color.Red);}
            if(a.Id!=1){Fill(new Rectangle(r.X,r.Y-9,r.Width,4),Color.DarkSlateGray);int w=(int)(r.Width*a.Health/a.MaxHealth);if(w>0)Fill(new Rectangle(r.X,r.Y-9,w,4),Color.LimeGreen);GymDebugText.Draw(_spriteBatch,_pixel,r.X,r.Y-22,a.Id+" "+a.Phase.ToString().ToUpperInvariant(),Color.White,1);
                double multiplier=combat.DamageMultiplier(a.Id,"Physical");if(multiplier!=1)GymDebugText.Draw(_spriteBatch,_pixel,r.X,r.Y-34,multiplier==0?"IMMUNE":"PHYSICAL X"+multiplier.ToString("0.##"),Color.LightSkyBlue,1);}
        }
        if(_gpFeedback)foreach(var e in _gpRecent.Where(e=>e.Kind is CombatEventKind.Hit or CombatEventKind.Immune or CombatEventKind.Defeated))
        {
            long age=combat.Tick-e.Tick;if(age>12)continue;float fade=1-age/13f;
            var p=new Vector2((float)((e.Position.X-view.Left)*view.PixelsPerWorldUnit),(float)(view.ViewportHeight-(e.Position.Y-view.Bottom)*view.PixelsPerWorldUnit));
            Color c=e.Kind==CombatEventKind.Immune?Color.LightSkyBlue:Color.Gold;
            for(int i=0;i<8;i++){double angle=i*Math.PI/4;var d=new Vector2((float)Math.Cos(angle),(float)Math.Sin(angle));var q=p+d*(4+age*1.7f);_spriteBatch.Draw(_pixel,q,null,c*fade,(float)angle,Vector2.Zero,new Vector2(7,2),SpriteEffects.None,0);}
        }
    }
    private void DrawGpCombatHud(CombatWorld combat)
    {
        var a=combat.Get(1);int x=Math.Max(8,GraphicsDevice.Viewport.Width-335),y=72;
        _spriteBatch.Draw(_pixel,new Rectangle(x,y,325,83),new Color(14,23,34)*.94f);
        GymDebugText.Draw(_spriteBatch,_pixel,x+6,y+6,$"HP {a.Health:0.#}/{a.MaxHealth:0.#} | {a.Phase} {a.PhaseTick}".ToUpperInvariant(),Color.White,1);
        GymDebugText.Draw(_spriteBatch,_pixel,x+6,y+20,$"ATTACK {_inputBindings.AttackKey}/{_inputBindings.PadAttack}; TAB TUNE".ToUpperInvariant(),Color.LightSkyBlue,1);
        GymDebugText.Draw(_spriteBatch,_pixel,x+6,y+34,$"FORGIVENESS {(combat.ForgivenessEnabled?"ON":"OFF")} | CHECKS {combat.CandidateChecks}",Color.White,1);
        GymDebugText.Draw(_spriteBatch,_pixel,x+6,y+48,$"{(a.Invulnerable?"IMMUNE":"VULNERABLE")} | R/T RESET",Color.White,1);
        var last=_gpRecent.LastOrDefault(e=>e.Kind is CombatEventKind.Hit or CombatEventKind.Immune or CombatEventKind.Defeated or CombatEventKind.Healed);
        if(last.Tick>0)GymDebugText.Draw(_spriteBatch,_pixel,x+6,y+62,$"{last.Kind} {last.SourceId}>{last.TargetId} {last.Amount:0.#}".ToUpperInvariant(),Color.Gold,1);
    }
}
