using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Motion.Profiles;

namespace PlatformerSandbox.Simulation.CharacterMotor;

public enum AdvancedMovementMode { Ordinary, Sprint, Crouch, Roll, Slide, Dash, Glide, Dive, Bounce, AirJump=10, WallSlide, WallCling, WallClimb, WallJump, LedgeHang, Mantle, DropThrough, LadderClimb, RopeClimb, RopeSwing, PoleSwing, GrapplePull, GrappleSwing, ZipLine, TraversalRelease, PoleVault, SurfaceSwim, UnderwaterSwim, WaterExit }
public enum AdvancedDashAim { Horizontal, FourDirections, EightDirections, Analog }
public enum MovementLaunchKind { Bounce, Pogo, Wall, WallNoClimb, WallSlideOnly, OneWay, PogoSurface, Ladder, ClimbRope, SwingRope, SwingPole, GrapplePull, GrappleSwing, ZipLine, PoleVault, Water }
public readonly record struct AdvancedMovementInput(double AimX=0, double AimY=0,
    bool Sprint=false, bool Crouch=false, bool RollPressed=false, bool DashPressed=false,
    bool DivePressed=false, bool GlideHeld=false, bool PogoPressed=false, bool GrabHeld=false,
    bool JumpPressed=false);
public readonly record struct AdvancedMovementSnapshot(AdvancedMovementMode Mode,
    int AirJumps, int AirDashes, int ActionTicks, int DashCooldown, bool ReducedHeight,
    long Activations, long Impacts)
{
    public int WallId { get; init; }
    public int WallGraceTicks { get; init; }
    // -1 denotes an unlimited grab duration.
    public int WallGrabTicksRemaining { get; init; }
    public int DropPlatformId { get; init; }
    public int LedgeId { get; init; }
    public int AttachmentId { get; init; }
    public double AttachmentSpeed { get; init; }
    public double RopeGrip { get; init; } = -1;
    public int DashBufferTicks { get; init; }
    public int GrabBufferTicks { get; init; }
    public int CeilingCorrections { get; init; }
    public int WaterId { get; init; }
    public double Submersion { get; init; }
}
public sealed record MovementLaunchZone(int Id, MovementLaunchKind Kind, Aabb Bounds, Vector2D Velocity)
{
    // Swing authoring: 0 segments selects the kind's default. Angle is measured
    // from vertically down, positive toward +X. Limit is a symmetric half arc.
    public WaterMovementProfile Water { get; init; } = new();
    public int SwingSegments { get; init; }
    public double? SwingStartAngleDegrees { get; init; }
    public double? SwingLimitDegrees { get; init; }
    public double? SwingReturnStrength { get; init; }
    public bool SwingClimbEnabled { get; init; } = true;
    public bool SwingGrabAnywhere { get; init; } = true;
    public double SwingRestAngle => (SwingStartAngleDegrees??0)*Math.PI/180;
    public double SwingHalfArc => (SwingLimitDegrees??180)*Math.PI/180;
    public double SwingSpring => SwingReturnStrength??0;
    // For OneWay only, the existing authored LaunchX/Y fields specify the ping-pong offset.
    public Aabb BoundsAt(double time)=>Kind!=MovementLaunchKind.OneWay?Bounds:
        Bounds.Translated(Velocity*(1-Math.Abs(time%4/2-1)));
    public Vector2D PlatformVelocityAt(double time)=>Kind==MovementLaunchKind.OneWay?Velocity*(time%4<2 ? .5 : -.5):default;
}

// Immutable per-world settings, copied by reference with staged motors. All times are ticks.
public sealed record AdvancedMovementSettings
{
    // Zero retains immediate-only CM02F behavior. Windows count fixed updates.
    public int DashBufferTicks { get; init; }
    public int GrabBufferTicks { get; init; }
    public double CeilingCorrectionWidthFraction { get; init; }
    public int MaximumCeilingCorrections { get; init; } = 1;
    public int ClimbRegrabTicks { get; init; } = 12;
    public double LedgeGrabTolerance { get; init; } = .25;
    public double? CoyoteTimeSeconds { get; init; }
    public double? JumpBufferSeconds { get; init; }
    public bool SwimmingEnabled { get; init; } = true;
    public double SwimSpeedMultiplier { get; init; } = 1;
    public bool SprintEnabled { get; init; } = true;
    public bool CrouchEnabled { get; init; } = true;
    public bool RollEnabled { get; init; } = true;
    public bool SlideEnabled { get; init; } = true;
    public bool DashEnabled { get; init; } = true;
    public bool DiveEnabled { get; init; } = true;
    public bool GlideEnabled { get; init; } = true;
    public bool LaunchEnabled { get; init; } = true;
    public bool AirJumpEnabled { get; init; } = true;
    public bool BounceEnabled { get; init; } = true;
    public bool PogoEnabled { get; init; } = true;
    public int AvailableAirJumps => AirJumpEnabled?AirJumps:0;
    public int AirJumps { get; init; } = 1;
    public int AirDashes { get; init; } = 1;
    public double CrouchHeightFraction { get; init; } = .55;
    public double CrawlSpeedMultiplier { get; init; } = .45;
    public double SprintSpeedMultiplier { get; init; } = 1.55;
    public double RollSpeed { get; init; } = 10;
    public int RollTicks { get; init; } = 18;
    public double SlideEntrySpeed { get; init; } = 4;
    public double SlideDeceleration { get; init; } = 9;
    public double SlideMaximumSpeed { get; init; } = 16;
    public AdvancedDashAim DashAim { get; init; } = AdvancedDashAim.EightDirections;
    public double DashSpeed { get; init; } = 15;
    public int DashTicks { get; init; } = 16;
    public int DashCooldownTicks { get; init; } = 25;
    public double DiveSpeed { get; init; } = 20;
    public double GlideGravityMultiplier { get; init; } = .2;
    public double GlideFallSpeed { get; init; } = 3;
    public bool WallSlideEnabled { get; init; } = true;
    public bool WallClingEnabled { get; init; } = true;
    public bool WallJumpEnabled { get; init; } = true;
    public bool WallClimbEnabled { get; init; } = true;
    public bool LedgeEnabled { get; init; } = true;
    public bool DropThroughEnabled { get; init; } = true;
    public bool WallResetsCharges { get; init; } = false;
    public double WallSlideSpeed { get; init; } = 2.5;
    public double WallClimbSpeed { get; init; } = 3;
    public double WallJumpSpeed { get; init; } = 6;
    public double WallJumpRise { get; init; } = 10;
    public double WallAngleDegrees { get; init; } = 15;
    public int WallGraceTicks { get; init; } = 6;
    public int WallJumpLockTicks { get; init; } = 9;
    // Zero is unlimited; positive values limit each continuous grab.
    public int WallClingTicks { get; init; } = 0;
    public double MantleSpeed { get; init; } = 5;
    public double PogoReach { get; init; } = .45;
    public bool LadderEnabled { get; init; } = true;
    public bool RopeSwingEnabled { get; init; } = true;
    public bool PoleSwingEnabled { get; init; } = true;
    public bool PoleVaultEnabled { get; init; } = true;
    public bool GrapplePullEnabled { get; init; } = true;
    public bool GrappleSwingEnabled { get; init; } = true;
    public bool GrappleEnabled { get; init; } = true;
    public bool ZipLineEnabled { get; init; } = true;
    public double TraversalGrabReach { get; init; } = .9;
    public double TraversalAlignSpeed { get; init; } = 8;
    public double LadderSpeed { get; init; } = 4;
    public double SwingPumpAcceleration { get; init; } = 24;
    public double SwingDamping { get; init; } = .15;
    public double SwingMaxSpeed { get; init; } = 18;
    public double GrapplePullSpeed { get; init; } = 12;
    public double ZipAcceleration { get; init; } = 8;
    public double ZipMaxSpeed { get; init; } = 15;
    public double TraversalJumpRise { get; init; } = 7;
    public void Validate()
    {
        if(!double.IsFinite(CeilingCorrectionWidthFraction)||CeilingCorrectionWidthFraction<0||CeilingCorrectionWidthFraction>.25||MaximumCeilingCorrections is <0 or >2)throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
        if(DashBufferTicks is <0 or >60 || GrabBufferTicks is <0 or >60 || ClimbRegrabTicks is <0 or >60 ||
            !double.IsFinite(LedgeGrabTolerance) || LedgeGrabTolerance<0 || LedgeGrabTolerance>.5)throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
        foreach(double? seconds in new[]{CoyoteTimeSeconds,JumpBufferSeconds})
            if(seconds is double t&&(!double.IsFinite(t)||t<0||t>1))throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
        if(!double.IsFinite(SwimSpeedMultiplier)||SwimSpeedMultiplier<.25||SwimSpeedMultiplier>2)throw new ArgumentOutOfRangeException(nameof(SwimSpeedMultiplier));
        foreach(double v in new[]{TraversalGrabReach,TraversalAlignSpeed,LadderSpeed,SwingPumpAcceleration,SwingDamping,SwingMaxSpeed,GrapplePullSpeed,ZipAcceleration,ZipMaxSpeed,TraversalJumpRise})
            if(!double.IsFinite(v)||v<=0||v>100)throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
        if(TraversalGrabReach>3||SwingDamping>10)throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
        if(AirJumps is <0 or >8 || AirDashes is <0 or >8 || RollTicks is <1 or >600 || DashTicks is <1 or >600 || DashCooldownTicks is <0 or >600 || !Enum.IsDefined(DashAim)) throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
        foreach(double v in new[]{CrouchHeightFraction,CrawlSpeedMultiplier,SprintSpeedMultiplier,RollSpeed,SlideEntrySpeed,SlideDeceleration,SlideMaximumSpeed,DashSpeed,DiveSpeed,GlideGravityMultiplier,GlideFallSpeed,WallSlideSpeed,WallClimbSpeed,WallJumpSpeed,WallJumpRise,WallAngleDegrees,MantleSpeed,PogoReach})
            if(!double.IsFinite(v)||v<=0||v>100)throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
        if(WallAngleDegrees>45||WallGraceTicks is <0 or >60||WallJumpLockTicks is <0 or >60||WallClingTicks is <0 or >3600||PogoReach>2)throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
        if(CrouchHeightFraction>=1||GlideGravityMultiplier>1||CrawlSpeedMultiplier>1||SlideMaximumSpeed<SlideEntrySpeed)throw new ArgumentOutOfRangeException(nameof(AdvancedMovementSettings));
    }
    public static Vector2D Aim(AdvancedDashAim mode,double x,double y,int facing)
    {
        if(!double.IsFinite(x)||!double.IsFinite(y)||Math.Abs(x)>1||Math.Abs(y)>1)throw new ArgumentOutOfRangeException(nameof(x));
        if(mode==AdvancedDashAim.Horizontal)return new(x==0?facing:Math.Sign(x),0);
        if(x*x+y*y<.04)return new(facing,0);
        double a=Math.Atan2(y,x);
        if(mode!=AdvancedDashAim.Analog){double sector=mode==AdvancedDashAim.FourDirections?Math.PI/2:Math.PI/4;a=Math.Round(a/sector,MidpointRounding.AwayFromZero)*sector;}
        double dx=Math.Cos(a),dy=Math.Sin(a);return new(Math.Abs(dx)<1e-12?0:dx,Math.Abs(dy)<1e-12?0:dy);
    }
}
internal readonly record struct AdvancedSurfaceIntent(Vector2D? Launch, Vector2D? Override,
    bool Roll, bool Slide, double SlideDeceleration, double SlideMax, bool Glide, double GlideGravity, double GlideFallSpeed)
{
    public MovementLaunchZone[]? OneWays { get; init; }
    public int IgnoredOneWay { get; init; }
    public double CeilingCorrectionDistance { get; init; }
    public int CeilingCorrectionsRemaining { get; init; }
    public bool Swimming { get; init; }
    public bool Attachment { get; init; }
    public bool HoldClimbOnVerticalBlock { get; init; }
    public bool HoldRopeOnBlock { get; init; }
}
