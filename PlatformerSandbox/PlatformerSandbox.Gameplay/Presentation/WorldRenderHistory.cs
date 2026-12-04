using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Gameplay.Presentation;

/// <summary>Presentation-only interpolation between consecutive committed
/// poses. Never feeds render geometry into collision, triggers, or gameplay.
/// A changed committed pose outside Step (teleport/edit) snaps immediately.
/// </summary>
public sealed class WorldRenderHistory
{
    private sealed record Frame(WorldSession World,long Tick,
        Dictionary<int,WorldPlayerSnapshot> Players,Dictionary<int,DynamicBodyState> Bodies,
        Dictionary<int,MovingPlatformSample> Platforms);
    private Frame? _before,_after;
    private readonly HashSet<int> _discontinuousPlayers=new();
    private static Frame Capture(WorldSession world)=>new(world,world.WorldTick,
        world.Snapshot().Players.ToDictionary(p=>p.PlayerId),
        (world.DynamicBodies?.Bodies??Array.Empty<DynamicBodyState>()).ToDictionary(p=>p.Id.LocalId),
        world.MovingPlatforms.ToDictionary(p=>p.PlatformId));
    public void Reset(){_before=null;_after=null;_discontinuousPlayers.Clear();}
    public void Begin(WorldSession world){_before=Capture(world);_after=null;_discontinuousPlayers.Clear();}
    public void Complete(WorldSession world,WorldStepResult committed)
    {
        if(_before is null||!ReferenceEquals(_before.World,world)||_before.Tick+1!=world.WorldTick||committed.WorldTick!=world.WorldTick){Reset();return;}
        _after=Capture(world);
        foreach(var e in committed.Events)if(e.Kind is WorldGameplayEventKind.PlayerDied or WorldGameplayEventKind.PlayerRespawned or WorldGameplayEventKind.PlayerJoined or WorldGameplayEventKind.PlayerRemoved or WorldGameplayEventKind.PlayerCrushed)
            _discontinuousPlayers.Add(e.PlayerId);
    }
    private bool Valid(WorldSession world)=>_before is not null&&_after is not null&&ReferenceEquals(_after.World,world)&&_after.Tick==world.WorldTick;
    private static double Alpha(double alpha)=>double.IsFinite(alpha)?Math.Clamp(alpha,0,1):1;
    private static Vector2D Lerp(Vector2D a,Vector2D b,double t)=>t<=0?a:t>=1?b:a+(b-a)*t;
    public static double InterpolateAngle(double a,double b,double alpha)=>AngularMotion.Normalize(a+AngularMotion.Normalize(b-a)*Alpha(alpha));
    private static Aabb Lerp(Aabb a,Aabb b,double t)=>new(Lerp(a.Min,b.Min,t),Lerp(a.Max,b.Max,t));
    public Aabb PlayerBounds(WorldSession world,WorldPlayerSnapshot player,double alpha)
    {
        if(!Valid(world)||_discontinuousPlayers.Contains(player.PlayerId)||player.IsDead||
            !_after!.Players.TryGetValue(player.PlayerId,out var end)||end.Bounds!=player.Bounds||end.Life!=player.Life||
            !_before!.Players.TryGetValue(player.PlayerId,out var start)||start.IsDead||start.Life.RespawnsUsed!=player.Life.RespawnsUsed||Math.Abs(start.Bounds.Height-end.Bounds.Height)>1e-7)return player.Bounds;
        return Lerp(start.Bounds,end.Bounds,Alpha(alpha));
    }
    public DynamicBodyState Body(WorldSession world,DynamicBodyState body,double alpha)
    {
        if(!Valid(world)||!_after!.Bodies.TryGetValue(body.Id.LocalId,out var end)||end!=body||
            !_before!.Bodies.TryGetValue(body.Id.LocalId,out var start)||start.Definition!=body.Definition||start.Settings!=body.Settings)return body;
        double t=Alpha(alpha);if(t>=1)return body;
        // A shortest-arc interpolation is ambiguous beyond a half-turn.
        double angle=Math.Max(Math.Abs(start.Angular.Velocity),Math.Abs(end.Angular.Velocity))*world.FixedStepSeconds>=Math.PI
            ?end.Angular.Angle:InterpolateAngle(start.Angular.Angle,end.Angular.Angle,t);
        return body with {Bounds=Lerp(start.Bounds,end.Bounds,t),Angular=body.Angular with {Angle=angle}};
    }
    public MovingPlatformSample Platform(WorldSession world,MovingPlatformSample sample,double alpha)
    {
        if(!Valid(world)||!_after!.Platforms.TryGetValue(sample.PlatformId,out var end)||end!=sample||
            !_before!.Platforms.TryGetValue(sample.PlatformId,out var start))return sample;
        double t=Alpha(alpha);if(t>=1)return sample;
        if(start.CollisionShape is { } a&&end.CollisionShape is { } b&&a.Kind==b.Kind)
        {
            double angle=Math.Max(Math.Abs(start.AngularVelocity),Math.Abs(end.AngularVelocity))*world.FixedStepSeconds>=Math.PI
                ?b.Angle:InterpolateAngle(a.Angle,b.Angle,t);
            var shape=b.WithPose(Lerp(a.Center,b.Center,t),angle);
            return sample with {Bounds=shape.Bounds,CollisionShape=shape};
        }
        return start.CollisionShape is null&&end.CollisionShape is null?sample with {Bounds=Lerp(start.Bounds,end.Bounds,t)}:sample;
    }
}
