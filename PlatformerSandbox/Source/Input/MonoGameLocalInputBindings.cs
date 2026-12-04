using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework.Input;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Gameplay.Input.Local;

namespace PlatformerSandbox.Input;

/// <summary>
/// Host-only, configurable local bindings. No MonoGame types cross into
/// Gameplay or Simulation; curated bindings are persisted in user settings.
/// </summary>
public sealed record MonoGameLocalInputBindings
{
    public double StickThreshold { get; init; } = .50;
    public double AimDeadzone { get; init; } = .20;
    public Keys LeftKey { get; init; } = Keys.A;
    public Keys LeftAlternateKey { get; init; } = Keys.Left;
    public Keys RightKey { get; init; } = Keys.D;
    public Keys RightAlternateKey { get; init; } = Keys.Right;
    public Keys JumpKey { get; init; } = Keys.Space;
    public Buttons GamepadJumpButton { get; init; } = Buttons.A;
    public Keys UpKey { get; init; }=Keys.W;
    public Keys DownKey { get; init; }=Keys.S;
    public Keys DashKey { get; init; }=Keys.LeftShift;
    public Keys DashAlternateKey { get; init; }=Keys.B;
    public Keys SprintKey { get; init; }=Keys.LeftControl;
    public Keys RollKey { get; init; }=Keys.LeftAlt;
    public Keys DiveKey { get; init; }=Keys.F;
    public Keys PogoKey { get; init; }=Keys.Q;
    public Keys GrabKey { get; init; }=Keys.E;
    public Keys AttackKey { get; init; }=Keys.J;
    public Buttons PadAttack { get; init; }=Buttons.RightTrigger;
    public Keys HelpKey { get; init; }=Keys.F1;
    public Buttons PadHelp { get; init; }=Buttons.Back;
    public Buttons PadDash { get; init; }=Buttons.RightShoulder;
    public Buttons PadRoll { get; init; }=Buttons.B;
    public Buttons PadSprint { get; init; }=Buttons.LeftStick;
    public Buttons PadDive { get; init; }=Buttons.Y;
    public Buttons PadGrab { get; init; }=Buttons.X;
    public Buttons PadPogo { get; init; }=Buttons.LeftTrigger;
    public static readonly string[] KeyboardActions = {nameof(LeftKey),nameof(LeftAlternateKey),nameof(RightKey),nameof(RightAlternateKey),nameof(UpKey),nameof(DownKey),nameof(JumpKey),nameof(SprintKey),nameof(RollKey),nameof(DashKey),nameof(DashAlternateKey),nameof(DiveKey),nameof(PogoKey),nameof(GrabKey),nameof(AttackKey),nameof(HelpKey)};
    public static readonly string[] PadActions = {nameof(GamepadJumpButton),nameof(PadSprint),nameof(PadRoll),nameof(PadDash),nameof(PadDive),nameof(PadPogo),nameof(PadGrab),nameof(PadAttack),nameof(PadHelp)};
    // Host menu/debug keys are intentionally not offered as movement bindings.
    public static readonly Keys[] BindableKeys = {Keys.J,Keys.A,Keys.B,Keys.D,Keys.E,Keys.F,Keys.Q,Keys.S,Keys.W,Keys.Space,Keys.Left,Keys.Right,Keys.LeftControl,Keys.LeftShift,Keys.LeftAlt,Keys.RightControl,Keys.RightShift,Keys.RightAlt,Keys.OemComma,Keys.OemPeriod,Keys.OemQuestion,Keys.OemSemicolon,Keys.OemQuotes,Keys.OemOpenBrackets,Keys.OemCloseBrackets,Keys.OemPipe,Keys.F1};
    public static readonly Buttons[] BindableButtons = {Buttons.A,Buttons.B,Buttons.X,Buttons.Y,Buttons.LeftStick,Buttons.RightStick,Buttons.RightShoulder,Buttons.LeftTrigger,Buttons.RightTrigger,Buttons.Back};
    public Keys KeyFor(string name)=>(Keys)GetType().GetProperty(name)!.GetValue(this)!;
    public Buttons ButtonFor(string name)=>(Buttons)GetType().GetProperty(name)!.GetValue(this)!;
    public MonoGameLocalInputBindings WithKey(string name,Keys key)=>name switch
    {
        nameof(LeftKey)=>this with {LeftKey=key},
        nameof(LeftAlternateKey)=>this with {LeftAlternateKey=key},
        nameof(RightKey)=>this with {RightKey=key},
        nameof(RightAlternateKey)=>this with {RightAlternateKey=key},
        nameof(UpKey)=>this with {UpKey=key},
        nameof(DownKey)=>this with {DownKey=key},
        nameof(JumpKey)=>this with {JumpKey=key},
        nameof(SprintKey)=>this with {SprintKey=key},
        nameof(RollKey)=>this with {RollKey=key},
        nameof(DashKey)=>this with {DashKey=key},
        nameof(DashAlternateKey)=>this with {DashAlternateKey=key},
        nameof(DiveKey)=>this with {DiveKey=key},
        nameof(PogoKey)=>this with {PogoKey=key},
        nameof(GrabKey)=>this with {GrabKey=key},
        nameof(AttackKey)=>this with {AttackKey=key},
        nameof(HelpKey)=>this with {HelpKey=key},
        _=>throw new ArgumentException(nameof(name))
    };
    public MonoGameLocalInputBindings WithButton(string name,Buttons button)=>name switch
    {
        nameof(GamepadJumpButton)=>this with {GamepadJumpButton=button},
        nameof(PadSprint)=>this with {PadSprint=button},
        nameof(PadRoll)=>this with {PadRoll=button},
        nameof(PadDash)=>this with {PadDash=button},
        nameof(PadDive)=>this with {PadDive=button},
        nameof(PadPogo)=>this with {PadPogo=button},
        nameof(PadGrab)=>this with {PadGrab=button},
        nameof(PadAttack)=>this with {PadAttack=button},
        nameof(PadHelp)=>this with {PadHelp=button},
        _=>throw new ArgumentException(nameof(name))
    };
    public bool IsValid()
    {
        var keys=KeyboardActions.Select(n=>(Keys)GetType().GetProperty(n)!.GetValue(this)!).ToArray();
        var buttons=PadActions.Select(n=>(Buttons)GetType().GetProperty(n)!.GetValue(this)!).ToArray();
        return !keys.Where((k,i)=>KeyboardActions[i]!=nameof(AttackKey)).Contains(Keys.J)&&!keys.Where((k,i)=>KeyboardActions[i]!=nameof(HelpKey)).Contains(Keys.F1)&&keys.All(k=>BindableKeys.Contains(k))&&keys.Distinct().Count()==keys.Length&&
            GamepadJumpButton!=Buttons.B&&buttons.All(b=>BindableButtons.Contains(b))&&buttons.Distinct().Count()==buttons.Length&&
            double.IsFinite(StickThreshold)&&StickThreshold>=.1&&StickThreshold<=.9&&
            double.IsFinite(AimDeadzone)&&AimDeadzone>=0&&AimDeadzone<=.9;
    }
    private static JsonSerializerOptions JsonOptions()=>new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    public static MonoGameLocalInputBindings Load(string path)
    {
        try { if(File.Exists(path)&&JsonSerializer.Deserialize<MonoGameLocalInputBindings>(File.ReadAllText(path),JsonOptions()) is { } b)
        {
            if(b.IsValid())return b;
            // Preserve legacy bindings when the new attack default was already occupied.
            foreach(var button in BindableButtons){var migrated=b with {PadAttack=button};if(migrated.IsValid())return migrated;}
        } }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
        return new();
    }
    public void Save(string path)
    {
        if(!IsValid())throw new ArgumentException("Conflicting or reserved input binding.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(this,JsonOptions()));File.Move(path+".tmp",path,true);
    }
    public AdvancedMovementInput CaptureAdvanced(KeyboardState now,KeyboardState prior,GamePadState pad,GamePadState oldPad,LocalInputSource source)
    {
        if(source==LocalInputSource.GamepadOne)
        {
            if(!pad.IsConnected)return default;
            bool Edge(Buttons b)=>oldPad.IsConnected&&pad.IsButtonDown(b)&&!oldPad.IsButtonDown(b);
            double x=pad.DPad.Right==ButtonState.Pressed?1:pad.DPad.Left==ButtonState.Pressed?-1:pad.ThumbSticks.Left.X;
            double y=pad.DPad.Up==ButtonState.Pressed?1:pad.DPad.Down==ButtonState.Pressed?-1:pad.ThumbSticks.Left.Y;
            if(Math.Abs(x)<AimDeadzone)x=0;if(Math.Abs(y)<AimDeadzone)y=0;
            return new(x,y,pad.IsButtonDown(PadSprint),y<-.5,Edge(PadRoll),Edge(PadDash),Edge(PadDive),pad.IsButtonDown(GamepadJumpButton),Edge(PadPogo),pad.IsButtonDown(PadGrab));
        }
        bool Down(Keys k)=>now.IsKeyDown(k);
        bool EdgeKey(Keys k)=>Down(k)&&prior.IsKeyUp(k);
        double xx=(Down(RightKey)||Down(RightAlternateKey)?1:0)-(Down(LeftKey)||Down(LeftAlternateKey)?1:0);
        double yy=(Down(UpKey)||Down(Keys.Up)?1:0)-(Down(DownKey)||Down(Keys.Down)?1:0);
        bool debugChord=Down(Keys.LeftControl)&&Down(Keys.LeftShift);
        return new(xx,yy,Down(SprintKey),yy<0,EdgeKey(RollKey),!debugChord&&(EdgeKey(DashKey)||EdgeKey(DashAlternateKey)),!debugChord&&EdgeKey(DiveKey),Down(JumpKey),EdgeKey(PogoKey),Down(GrabKey));
    }

    public LocalDeviceInput CaptureKeyboard(KeyboardState keyboard) => new(
        IsConnected: true,
        LeftDown: keyboard.IsKeyDown(LeftKey) || keyboard.IsKeyDown(LeftAlternateKey),
        RightDown: keyboard.IsKeyDown(RightKey) || keyboard.IsKeyDown(RightAlternateKey),
        JumpDown: keyboard.IsKeyDown(JumpKey));

    public LocalDeviceInput CaptureGamepad(GamePadState gamepad) => new(
        IsConnected: gamepad.IsConnected,
        LeftDown: gamepad.DPad.Left == ButtonState.Pressed,
        RightDown: gamepad.DPad.Right == ButtonState.Pressed,
        JumpDown: gamepad.IsButtonDown(GamepadJumpButton),
        StickX: gamepad.IsConnected ? (Math.Abs(gamepad.ThumbSticks.Left.X)>=StickThreshold?gamepad.ThumbSticks.Left.X>=0?1:-1:0) : 0.0);
}
