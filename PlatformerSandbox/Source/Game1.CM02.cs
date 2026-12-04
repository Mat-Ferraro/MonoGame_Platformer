using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using PlatformerSandbox.Input;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gyms;
using PlatformerSandbox.Presentation;
using PlatformerSandbox.Simulation.CharacterMotor;

namespace PlatformerSandbox;
public sealed partial class Game1
{
    private static readonly string CmInputPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PlatformerSandbox","Settings","input.json");
    private bool _cmBindingsPage,_cmRequireNeutral;
    private string _cmBindingNotice="SELECT AN UNUSED BINDING";
    private void ClearCmInput()
    {
        _cmRequireNeutral=true;
        _gpRequireNeutral=true;
        if(_worldClockTest is { } world&&world.HasPlayer(1))world.ClearPendingPlayerInput(1);
    }
    private AdvancedMovementInput CaptureCmAdvanced(KeyboardState keys,GamePadState pad)
    {
        var b=_inputBindings;
        if(_cmRequireNeutral)
        {
            // Physical release is required after UI capture, source changes or remapping.
            bool held=_inputRouter.Source==PlatformerSandbox.Gameplay.Input.Local.LocalInputSource.Keyboard?
                new[]{b.JumpKey,b.DashKey,b.DashAlternateKey,b.RollKey,b.DiveKey,b.PogoKey,b.GrabKey}.Any(keys.IsKeyDown):
                new[]{b.GamepadJumpButton,b.PadDash,b.PadRoll,b.PadDive,b.PadPogo,b.PadGrab}.Any(pad.IsButtonDown);
            if(held)return default;
            _cmRequireNeutral=false;
        }
        return b.CaptureAdvanced(keys,_previousKeyboard,pad,_previousGamepad,_inputRouter.Source);
    }
    private void SaveCmBindings(MonoGameLocalInputBindings next)
    {
        try
        {
            next.Save(CmInputPath);_inputBindings=next;ClearCmInput();
            _inputRouter.SelectSource(_inputRouter.Source,_inputRouter.Source==PlatformerSandbox.Gameplay.Input.Local.LocalInputSource.Keyboard?next.CaptureKeyboard(Keyboard.GetState()):next.CaptureGamepad(GamePad.GetState(PlayerIndex.One)));
            _cmBindingNotice="SAVED";
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
        { _cmBindingNotice="SAVE FAILED: "+ex.GetType().Name; }
    }
    private void BuildCmBindingControls(InteractiveControlPanel ui)
    {
        var b=_inputBindings;
        ui.Add("BACK TO MOVEMENT","BACK",()=>{_cmBindingsPage=false;ui.GoToFirstPage();});
        ui.Add("INPUT SETTINGS",_cmBindingNotice,null);
        foreach(string action in MonoGameLocalInputBindings.KeyboardActions)
        {
            var choices=MonoGameLocalInputBindings.BindableKeys.Where(k=>b.WithKey(action,k).IsValid()).ToArray();
            ui.Choice(action,b.KeyFor(action).ToString(),choices.Select(k=>k.ToString()).ToArray(),i=>SaveCmBindings(b.WithKey(action,choices[i])));
        }
        foreach(string action in MonoGameLocalInputBindings.PadActions)
        {
            var choices=MonoGameLocalInputBindings.BindableButtons.Where(k=>b.WithButton(action,k).IsValid()).ToArray();
            ui.Choice(action,b.ButtonFor(action).ToString(),choices.Select(k=>k.ToString()).ToArray(),i=>SaveCmBindings(b.WithButton(action,choices[i])));
        }
        double[] thresholds={.2,.35,.5,.65,.8};
        ui.Choice("STICK DIRECTION THRESHOLD",b.StickThreshold.ToString("0.##"),thresholds.Select(x=>x.ToString("0.##")).ToArray(),i=>SaveCmBindings(b with {StickThreshold=thresholds[i]}));
        ui.Choice("AIM DEADZONE",b.AimDeadzone.ToString("0.##"),thresholds.Select(x=>x.ToString("0.##")).ToArray(),i=>SaveCmBindings(b with {AimDeadzone=thresholds[i]}));
        ui.Add("RESTORE DEFAULT BINDINGS","RESET",()=>SaveCmBindings(new MonoGameLocalInputBindings()));
    }
    private bool _cmControlsOpen;
    private bool _cmTuningPage;
    private AdvancedMovementSettings? _cmMovementSettingsOverride;
    private bool IsAdvancedMovementLab=>(GameLevelIds.IsAdvancedMovementLab(_ldtkLevel?.World.LevelId)||GameLevelIds.IsCombatLab(_ldtkLevel?.World.LevelId));
    private static AdvancedMovementSettings LoadAdvancedMovementSettings()
    {
        var options=new JsonSerializerOptions();options.Converters.Add(new JsonStringEnumConverter());
        var s=JsonSerializer.Deserialize<AdvancedMovementSettings>(File.ReadAllText(PbContent("CM02Movement.json")),options)??throw new InvalidOperationException("Missing CM02 movement settings.");s.Validate();return s;
    }
    private void DrawMovementReference(SpriteBatch batch,Texture2D pixel)
    {
        var b=_inputBindings;bool advanced=_worldClockTest?.AdvancedSettings is not null;
        string[] lines=advanced?new[]{
            $"MOVE {b.LeftKey}/{b.LeftAlternateKey} {b.RightKey}/{b.RightAlternateKey} / STICK",
            $"UP/DOWN {b.UpKey}/{b.DownKey} OR UP/DOWN ARROWS",
            $"JUMP/AIR JUMP {b.JumpKey} / {b.GamepadJumpButton}; HOLD TO GLIDE",
            $"SPRINT {b.SprintKey} / {b.PadSprint}",
            $"CROUCH/SLIDE {b.DownKey} / DOWN",
            $"ROLL {b.RollKey} / {b.PadRoll}",
            $"DASH {b.DashKey}/{b.DashAlternateKey} / {b.PadDash}",
            $"DIVE {b.DiveKey} / {b.PadDive}",
            $"POGO {b.PogoKey} / {b.PadPogo} (GOLD TARGET)",
            $"GRAB WALL/SWING {b.GrabKey} / {b.PadGrab}",
            $"WALL SLIDE: TOWARD WALL; JUMP: {b.JumpKey}/{b.GamepadJumpButton}",
            "LEDGE: UP/JUMP MANTLE; DOWN RELEASE",
            "ONE WAY: DOWN + JUMP TO DROP",
            "GREEN ZONE: AUTO BOUNCE ON GROUND",
            "LADDER / CLIMB ROPE: UP/DOWN ON CONTACT",
            "CLIMB: STOP TO HOLD; SIDE/JUMP TO EXIT",
            "VAULT: WALK TO END; TAP GRAB TO CROSS",
            "OTHER ATTACH: PRESS/HOLD GRAB NEAR TARGET",
            "SWINGS: HOLD GRAB; UP/DOWN CLIMB",
            "SWINGS: LEFT/RIGHT BUILD MOMENTUM",
            "CLIMB TO ZIP: GRAB PRESS AT CABLE",
            "ZIP: AUTO TRAVEL; LEFT BRAKES",
            "OTHER ATTACH: RELEASE GRAB OR JUMP",
            "WATER: STICK / MOVE + UP/DOWN TO SWIM",
            $"WATER DIVE: DOWN OR {b.DiveKey} / {b.PadDive}",
            $"SURFACE EXIT: {b.JumpKey} / {b.GamepadJumpButton}; GRAB TO ATTACH",
            "R/T RESTART | TAB / LB: TUNING + BINDINGS | F8 DEVICE",
            "P/START PAUSE | ESC MENU"
        }:new[]{
            $"MOVE {b.LeftKey}/{b.LeftAlternateKey} {b.RightKey}/{b.RightAlternateKey} / STICK",
            $"JUMP {b.JumpKey} / {b.GamepadJumpButton}",
            "WORLD LAB: B PULSE/DASH | G FOCUS | H/K CANCEL",
            "R RESET | T RELOAD WORLD | P/START PAUSE",
            "F8 DEVICE | ESC MENU | CTRL+F1 LEGACY SHORTCUT",
            "TAB / RB: DEV PANEL WHERE AVAILABLE"
        };
        if(_worldClockTest?.Combat is not null)lines=lines.Concat(new[]{$"ATTACK {b.AttackKey} / {b.PadAttack}; UP/DOWN AIM","COMBAT: TAB/LB TUNING; R/T RESET"}).ToArray();
        int width=Math.Min(426,GraphicsDevice.Viewport.Width-20), x=10,y=10;
        string title=$"{b.HelpKey}/{b.PadHelp} CONTROLS - {(_cmControlsOpen?"HIDE":"SHOW")}".ToUpperInvariant();
        batch.Draw(pixel,new Rectangle(x,y,width,_cmControlsOpen?28+lines.Length*15:20),new Color(14,23,34)*.95f);
        GymDebugText.Draw(batch,pixel,x+6,y+6,title,new Color(110,223,194),1);
        if(_cmControlsOpen)for(int i=0;i<lines.Length;i++)GymDebugText.Draw(batch,pixel,x+6,y+25+i*15,lines[i].ToUpperInvariant(),Color.White,1);
        if(_worldClockTest is { } world&&advanced&&world.HasPlayer(1))
        {
            var p=world.GetPlayer(1);var a=p.Advanced;
            string[] info={world.Definition?.LevelId??"CM02",$"{a.Mode} / {(p.IsGrounded?"GROUND":"AIR")} / {(a.ReducedHeight?"LOW":"STAND")}",
                $"VX {p.Velocity.X:F2} VY {p.Velocity.Y:F2} HEIGHT {p.Bounds.Height:F2}",$"AIR JUMP {a.AirJumps} DASH {a.AirDashes} CD {a.DashCooldown}",
                $"ACTION {a.ActionTicks} TICKS | IMPACTS {a.Impacts} | ACTIVATIONS {a.Activations}",$"WALL {a.WallId} GRACE {a.WallGraceTicks} LEDGE {a.LedgeId}",
                $"WATER {a.WaterId} SUBMERGED {a.Submersion:P0}",
                $"QUEUE DASH {a.DashBufferTicks} GRAB {a.GrabBufferTicks} CORNER {a.CeilingCorrections}",
                $"GRAB TIME {(a.WallGrabTicksRemaining<0?"UNLIMITED":(a.WallGrabTicksRemaining/60d).ToString("F2")+" S")}",$"DROP {a.DropPlatformId} TICK {world.WorldTick} SUBSTEPS {p.SurfaceSubsteps}",$"ATTACH {a.AttachmentId} SPEED {a.AttachmentSpeed:F2} GRIP {(a.RopeGrip>=0?a.RopeGrip.ToString("P0"):"-")}"};
            int iy=Math.Max(y+(_cmControlsOpen?28+lines.Length*15:20)+6,GraphicsDevice.Viewport.Height-176);
            batch.Draw(pixel,new Rectangle(x,iy,width,161),new Color(14,23,34)*.94f);
            for(int i=0;i<info.Length;i++)GymDebugText.Draw(batch,pixel,x+6,iy+4+i*14,info[i].ToUpperInvariant(),i==0?Color.MediumTurquoise:Color.White,1);
        }
    }
    private void BuildAdvancedMovementControls(InteractiveControlPanel ui)
    {
        if(_worldClockTest is not WorldSession world||world.AdvancedSettings is not AdvancedMovementSettings s)return;
        if(_cmBindingsPage){BuildCmBindingControls(ui);return;}
        if(world.Combat is not null){if(_gpTuning){BuildGpControls(ui,world.Combat);return;}ui.Add("COMBAT TUNING","OPEN",()=>{_gpTuning=true;ui.GoToFirstPage();});}
        ui.Add("INPUT BINDINGS","OPEN",()=>{_cmBindingsPage=true;ui.GoToFirstPage();});
        void Set(AdvancedMovementSettings next){world.ConfigureAdvancedMovement(next,world.MovementLaunchZones);_cmMovementSettingsOverride=next;}
        void Choice(string name,double value,double[] options,Func<double,AdvancedMovementSettings> change)=>
            ui.Choice(name,value.ToString("0.##"),options.Select(v=>v.ToString("0.##")).ToArray(),i=>Set(change(options[i])));
        ui.Add(_cmTuningPage?"BACK TO ABILITIES":"MOVEMENT TUNING",_cmTuningPage?"BACK":"OPEN",()=>{_cmTuningPage=!_cmTuningPage;ui.GoToFirstPage();});
        ui.Add("RESTART LAB","R/T",()=>_flow.RequestRestart());
        if(!_cmTuningPage)
        {
            ui.Toggle("SWIMMING",s.SwimmingEnabled,()=>Set(s with{SwimmingEnabled=!s.SwimmingEnabled}));
            ui.Toggle("SPRINT",s.SprintEnabled,()=>Set(s with {SprintEnabled=!s.SprintEnabled}));
            ui.Toggle("CROUCH",s.CrouchEnabled,()=>Set(s with{CrouchEnabled=!s.CrouchEnabled}));
            ui.Toggle("ROLL",s.RollEnabled,()=>Set(s with{RollEnabled=!s.RollEnabled}));
            ui.Toggle("SLIDE",s.SlideEnabled,()=>Set(s with{SlideEnabled=!s.SlideEnabled}));
            ui.Toggle("DASH",s.DashEnabled,()=>Set(s with{DashEnabled=!s.DashEnabled}));
            ui.Toggle("FLOAT / GLIDE",s.GlideEnabled,()=>Set(s with{GlideEnabled=!s.GlideEnabled}));
            ui.Toggle("AIR JUMP",s.AirJumpEnabled,()=>Set(s with{AirJumpEnabled=!s.AirJumpEnabled}));
            ui.Toggle("BOUNCE PADS",s.BounceEnabled,()=>Set(s with{BounceEnabled=!s.BounceEnabled}));
            ui.Toggle("POGO",s.PogoEnabled,()=>Set(s with{PogoEnabled=!s.PogoEnabled}));
            ui.Toggle("DIVE",s.DiveEnabled,()=>Set(s with{DiveEnabled=!s.DiveEnabled}));
            ui.Toggle("WALL SLIDE",s.WallSlideEnabled,()=>Set(s with{WallSlideEnabled=!s.WallSlideEnabled}));
            ui.Toggle("WALL CLING",s.WallClingEnabled,()=>Set(s with{WallClingEnabled=!s.WallClingEnabled}));
            ui.Toggle("WALL JUMP",s.WallJumpEnabled,()=>Set(s with{WallJumpEnabled=!s.WallJumpEnabled}));
            ui.Toggle("WALL CLIMB",s.WallClimbEnabled,()=>Set(s with{WallClimbEnabled=!s.WallClimbEnabled}));
            ui.Toggle("LEDGE GRAB/MANTLE",s.LedgeEnabled,()=>Set(s with{LedgeEnabled=!s.LedgeEnabled}));
            ui.Toggle("DROP THROUGH",s.DropThroughEnabled,()=>Set(s with{DropThroughEnabled=!s.DropThroughEnabled}));
            ui.Toggle("LADDER / ROPE CLIMB",s.LadderEnabled,()=>Set(s with{LadderEnabled=!s.LadderEnabled}));
            ui.Toggle("ROPE SWING",s.RopeSwingEnabled,()=>Set(s with{RopeSwingEnabled=!s.RopeSwingEnabled}));
            ui.Toggle("POLE SWING",s.PoleSwingEnabled,()=>Set(s with{PoleSwingEnabled=!s.PoleSwingEnabled}));
            ui.Toggle("ZIP LINE",s.ZipLineEnabled,()=>Set(s with{ZipLineEnabled=!s.ZipLineEnabled}));
            ui.Toggle("POLE VAULT",s.PoleVaultEnabled,()=>Set(s with{PoleVaultEnabled=!s.PoleVaultEnabled}));
            ui.Toggle("GRAPPLE PULL",s.GrapplePullEnabled,()=>Set(s with{GrapplePullEnabled=!s.GrapplePullEnabled}));
            ui.Toggle("GRAPPLE SWING",s.GrappleSwingEnabled,()=>Set(s with{GrappleSwingEnabled=!s.GrappleSwingEnabled}));
            ui.Toggle("LAUNCH MASTER",s.LaunchEnabled,()=>Set(s with{LaunchEnabled=!s.LaunchEnabled}));
            ui.Toggle("GRAPPLE MASTER",s.GrappleEnabled,()=>Set(s with{GrappleEnabled=!s.GrappleEnabled}));
            ui.Add("RESTORE FILE SETTINGS","RELOAD",()=>Set(LoadAdvancedMovementSettings()));
            return;
        }
        Choice("DASH BUFFER TICKS",s.DashBufferTicks,[0,3,6,9,12],v=>s with{DashBufferTicks=(int)v});
        Choice("GRAB BUFFER TICKS",s.GrabBufferTicks,[0,3,6,9,12],v=>s with{GrabBufferTicks=(int)v});
        Choice("WALL GRACE TICKS",s.WallGraceTicks,[0,3,6,9,12],v=>s with{WallGraceTicks=(int)v});
        Choice("CLIMB REGRAB TICKS",s.ClimbRegrabTicks,[0,6,9,12,18],v=>s with{ClimbRegrabTicks=(int)v});
        Choice("COYOTE SECONDS",s.CoyoteTimeSeconds??.10,[0,.05,.10,.15,.20],v=>s with{CoyoteTimeSeconds=v});
        Choice("JUMP BUFFER SECONDS",s.JumpBufferSeconds??.10,[0,.05,.10,.12,.15,.20],v=>s with{JumpBufferSeconds=v});
        Choice("CEILING CORRECTION WIDTH",s.CeilingCorrectionWidthFraction,[0,.10,.15,.20,.25],v=>s with{CeilingCorrectionWidthFraction=v});
        Choice("LEDGE TOLERANCE",s.LedgeGrabTolerance,[0,.15,.25,.35,.50],v=>s with{LedgeGrabTolerance=v});
        Choice("SWIM SPEED MULT",s.SwimSpeedMultiplier,[.5,1,1.5,2],v=>s with{SwimSpeedMultiplier=v});
        Choice("SPRINT MULTIPLIER",s.SprintSpeedMultiplier,[1.2,1.55,2],v=>s with{SprintSpeedMultiplier=v});
        Choice("CROUCH HEIGHT",s.CrouchHeightFraction,[.4,.55,.75],v=>s with{CrouchHeightFraction=v});
        Choice("ROLL SPEED",s.RollSpeed,[6,10,14],v=>s with{RollSpeed=v});
        Choice("SLIDE DECELERATION",s.SlideDeceleration,[3,9,15],v=>s with{SlideDeceleration=v});
        Choice("AIR JUMPS",s.AirJumps,[0,1,2,3],v=>s with{AirJumps=(int)v});
        Choice("DASH SPEED",s.DashSpeed,[8,15,22],v=>s with{DashSpeed=v});
        Choice("DASH TICKS",s.DashTicks,[8,16,24],v=>s with{DashTicks=(int)v});
        Choice("AIR DASHES",s.AirDashes,[0,1,2,3],v=>s with{AirDashes=(int)v});
        var modes=Enum.GetValues<AdvancedDashAim>();ui.Choice("DASH AIM",s.DashAim.ToString(),modes.Select(m=>m.ToString()).ToArray(),i=>Set(s with{DashAim=modes[i]}));
        Choice("GLIDE FALL SPEED",s.GlideFallSpeed,[1,3,5],v=>s with{GlideFallSpeed=v});
        Choice("DIVE SPEED",s.DiveSpeed,[10,20,30],v=>s with{DiveSpeed=v});
        Choice("WALL SLIDE SPEED",s.WallSlideSpeed,[1,2.5,5],v=>s with{WallSlideSpeed=v});
        ui.Choice("GRAB LIMIT",s.WallClingTicks==0?"UNLIMITED":$"{s.WallClingTicks/60d:0.##} S",new[]{"UNLIMITED","3 S","6 S","10 S"},i=>Set(s with{WallClingTicks=new[]{0,180,360,600}[i]}));
        Choice("WALL JUMP SPEED",s.WallJumpSpeed,[4,6,9],v=>s with{WallJumpSpeed=v});
        Choice("WALL CLIMB SPEED",s.WallClimbSpeed,[1.5,3,5],v=>s with{WallClimbSpeed=v});
        Choice("WALL ANGLE",s.WallAngleDegrees,[5,15,30],v=>s with{WallAngleDegrees=v});
        ui.Toggle("WALL CHARGE RESET",s.WallResetsCharges,()=>Set(s with{WallResetsCharges=!s.WallResetsCharges}));
        Choice("CLIMB SPEED",s.LadderSpeed,[2,4,6],v=>s with{LadderSpeed=v});
        Choice("SWING MAX SPEED",s.SwingMaxSpeed,[10,18,25],v=>s with{SwingMaxSpeed=v});
        Choice("GRAPPLE PULL SPEED",s.GrapplePullSpeed,[6,12,18],v=>s with{GrapplePullSpeed=v});
        Choice("ZIP SPEED LIMIT",s.ZipMaxSpeed,[8,15,22],v=>s with{ZipMaxSpeed=v});
        Choice("ATTACH REACH",s.TraversalGrabReach,[.5,.9,1.5],v=>s with{TraversalGrabReach=v});
        Choice("SWING PUMP",s.SwingPumpAcceleration,[14,24,36,48],v=>s with{SwingPumpAcceleration=v});
        ui.Add("RESTORE FILE SETTINGS","RELOAD",()=>Set(LoadAdvancedMovementSettings()));
    }
}
