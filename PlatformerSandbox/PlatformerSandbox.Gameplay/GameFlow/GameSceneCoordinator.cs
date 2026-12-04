using System;
using System.Collections.Generic;
using System.Linq;

namespace PlatformerSandbox.Gameplay.GameFlow;

/// <summary>Stable authoring IDs used by this first application-flow vertical slice.</summary>
public static class GameLevelIds
{
    public const string MovementGym = "MOVEMENT_GYM";
    public const string SharedWorld = "SHARED_WORLD";
    public const string AuthoredWorld = "AUTHORED_WORLD";
    public const string MotionLab = "MOTION_LAB";
    public const string LightingBasics = "LIGHTING_BASICS";
    public const string LightingIntegrationTest = "LIGHTING_INTEGRATION_TEST";
    public const string MaterialShowcaseTest = "MATERIAL_SHOWCASE_TEST";
    public const string LightTypesLab = "LIGHT_TYPES_LAB";
    public const string EmissiveLightingLab = "EMISSIVE_LIGHTING_LAB";
    public const string Phase21LightingLab = "PHASE21_LIGHTING_LAB";
    public const string LightingPerformanceLab = "LIGHTING_PERFORMANCE_LAB";
    public const string EngineScalabilityLab = "ENGINE_SCALABILITY_LAB";
    public const string RotationLab = "ROTATION_LAB";
    public const string SurfaceInteractionLab = "SURFACE_INTERACTION_LAB";
    public const string PhysicsInteractionLab = "PHYSICS_INTERACTION_LAB";
    public const string EngineIntegrationLab = "ENGINE_INTEGRATION_LAB";
    public const string LightingQualityLab = "LIGHTING_QUALITY_LAB";
    public const string RouteA = "ROUTE_A";
    public const string RouteB = "ROUTE_B";
    public const string LdtkTest = "LDTK_TEST";
    public const string LdtkParallaxDemo = "LDTK_PARALLAX_DEMO";
    public const string LdtkSceneryDemo = "LDTK_SCENERY_DEMO";
    public const string LdtkTerrainDemo = "LDTK_TERRAIN_DEMO";
    public const string LdtkConnectedA = "CAVERN_A";
    public const string LdtkConnectedB = "CAVERN_B";
    public const string DefaultEntrance = "START";
    public static IReadOnlyList<string> AdvancedMovementLabs { get; }=Array.AsReadOnly(new[]{"CM02_GROUND_MOVEMENT_LAB","CM02_POSTURE_LAB","CM02_ROLL_SLIDE_LAB","CM02_JUMPING_LAB","CM02_DASH_LAB","CM02_AERIAL_MOVEMENT_LAB","CM02_LAUNCH_BOUNCE_LAB","CM02_MOVEMENT_FORGIVENESS_LAB","CM02_ATTACHMENT_FORGIVENESS_LAB","CM02_MOMENTUM_TRANSITIONS_LAB","CM02_ADVANCED_TRAVERSAL_LAB","CM02_ENGINE_INTEGRATION_LAB"});
    public static IReadOnlyList<string> WallMovementLabs { get; }=Array.AsReadOnly(new[]{"CM02_WALL_SLIDE_CLING_LAB","CM02_WALL_JUMP_LAB","CM02_WALL_CLIMBING_LAB","CM02_LEDGE_MANTLE_LAB","CM02_ONE_WAY_PLATFORM_LAB","CM02_WALL_CHALLENGE_LAB"});
    public static bool IsWallMovementLab(string? levelId)=>levelId is not null&&WallMovementLabs.Contains(levelId);
    public static IReadOnlyList<string> AttachmentMovementLabs { get; }=Array.AsReadOnly(new[]{"CM02_LADDER_LAB","CM02_ROPE_CLIMB_LAB","CM02_ROPE_SWING_LAB","CM02_POLE_SWING_LAB","CM02_POLE_VAULT_LAB","CM02_GRAPPLE_LAB","CM02_ZIP_LINE_LAB","CM02_ATTACHMENT_CHALLENGE_LAB"});
    public static bool IsAttachmentMovementLab(string? levelId)=>levelId is not null&&AttachmentMovementLabs.Contains(levelId);
    public static IReadOnlyList<string> AquaticMovementLabs { get; }=Array.AsReadOnly(new[]{"CM02_SWIMMING_LAB","CM02_DIVING_LAB","CM02_WATER_CURRENTS_LAB","CM02_WATER_TRANSITIONS_LAB","CM02_AQUATIC_CHALLENGE_LAB"});
    public static bool IsAquaticMovementLab(string? levelId)=>levelId is not null&&AquaticMovementLabs.Contains(levelId);
    public static IReadOnlyList<string> CombatLabs { get; }=Array.AsReadOnly(new[]{"GP01_COMBAT_BASICS_LAB","GP01_HIT_DETECTION_LAB","GP01_HITBOX_FORGIVENESS_LAB","GP01_MELEE_COMBAT_LAB","GP01_ATTACK_TELEGRAPHING_LAB","GP01_COMBAT_CHALLENGE_LAB"});
    public static bool IsCombatLab(string? id)=>id is not null&&CombatLabs.Contains(id);
    public static bool IsAdvancedMovementLab(string? levelId)=>levelId is not null&&(AdvancedMovementLabs.Contains(levelId)||IsWallMovementLab(levelId)||IsAttachmentMovementLab(levelId)||IsAquaticMovementLab(levelId));

    /// <summary>Physics validation requires a fresh world, not just a relocated player.</summary>
    public static bool ResetRestartsLevel(string? levelId) => IsCombatLab(levelId)||IsAdvancedMovementLab(levelId)||levelId is
        PhysicsInteractionLab or RotationLab or SurfaceInteractionLab or EngineIntegrationLab;

    // Single source of truth for the standalone playable fixtures. Routes have
    // their own validated entrance catalog and are intentionally excluded.
    public static bool IsStandalonePlayableLevel(string levelId) => IsCombatLab(levelId)||IsAdvancedMovementLab(levelId)||levelId is
        (MovementGym or SharedWorld or AuthoredWorld or MotionLab or LdtkTest or
         LdtkParallaxDemo or LdtkSceneryDemo or LdtkTerrainDemo or
         LdtkConnectedA or LdtkConnectedB or LightingBasics or LightingIntegrationTest or MaterialShowcaseTest or LightTypesLab or EmissiveLightingLab or Phase21LightingLab or LightingPerformanceLab or LightingQualityLab or EngineScalabilityLab or PhysicsInteractionLab or RotationLab or SurfaceInteractionLab or EngineIntegrationLab);
}

public sealed record SceneDestination
{
    public string LevelId { get; }
    public string EntranceId { get; }

    public SceneDestination(string levelId, string entranceId = GameLevelIds.DefaultEntrance)
    {
        if (string.IsNullOrWhiteSpace(levelId))
            throw new ArgumentException("A level ID is required.", nameof(levelId));
        if (string.IsNullOrWhiteSpace(entranceId))
            throw new ArgumentException("An entrance ID is required.", nameof(entranceId));
        LevelId = levelId;
        EntranceId = entranceId;
    }
}

public enum MajorSceneKind { Title, Gameplay }
public enum SceneTransitionKind { Play, Restart, ReturnToTitle, ChangeLevel }
public enum SceneQueueResult { Queued, Duplicate, Busy, Invalid }

public readonly record struct SceneTransitionRequest(
    SceneTransitionKind Kind, SceneDestination? Destination = null)
{
    public static SceneTransitionRequest Play(string levelId,
        string entranceId = GameLevelIds.DefaultEntrance) =>
        new(SceneTransitionKind.Play, new SceneDestination(levelId, entranceId));
    public static SceneTransitionRequest ChangeLevel(string levelId,
        string entranceId) =>
        new(SceneTransitionKind.ChangeLevel, new SceneDestination(levelId, entranceId));
    public static SceneTransitionRequest Restart() => new(SceneTransitionKind.Restart);
    public static SceneTransitionRequest ToTitle() => new(SceneTransitionKind.ReturnToTitle);
}

/// <summary>A prepared scene. No scene creates or replaces another scene.</summary>
public interface IGameFlowScene : IDisposable
{
    MajorSceneKind Kind { get; }
    SceneDestination? Destination { get; }
    void Enter();
    void Exit();
}

/// <summary>
/// Prepare happens before the previous scene is retired, allowing invalid
/// content to be rejected without destroying the currently usable scene.
/// </summary>
public interface IGameFlowSceneFactory
{
    bool Supports(MajorSceneKind kind, SceneDestination? destination);
    bool TryPrepare(MajorSceneKind kind, SceneDestination? destination,
        out IGameFlowScene? scene, out string? error);
}

/// <summary>
/// Owns exactly one active major scene and its lifecycle. Requesting a change
/// never performs it; the MonoGame host commits only at a safe update boundary.
/// </summary>
public sealed class GameSceneCoordinator : IDisposable
{
    private readonly IGameFlowSceneFactory _factory;
    private IGameFlowScene _active;
    private SceneTransitionRequest? _pending;
    private bool _disposed;
    public long PreparedSceneInstances { get; private set; }
    public long DisposedSceneInstances { get; private set; }
    public long LiveSceneInstances => PreparedSceneInstances - DisposedSceneInstances;
    public long PeakLiveSceneInstances { get; private set; }

    private void OnPrepared()
    {
        PreparedSceneInstances++;
        PeakLiveSceneInstances = Math.Max(PeakLiveSceneInstances, LiveSceneInstances);
    }

    private void OnDisposed() => DisposedSceneInstances++;

    public GameSceneCoordinator(IGameFlowSceneFactory factory)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        if (!_factory.TryPrepare(MajorSceneKind.Title, null,
            out IGameFlowScene? title, out string? error) || title is null)
            throw new InvalidOperationException("Cannot initialize Title: " + error);
        if (title.Kind != MajorSceneKind.Title || title.Destination is not null)
        {
            // A bad startup factory result is still an owned prepared scene.
            // Dispose it before failing fast on the invalid contract.
            OnPrepared();
            title.Dispose();
            OnDisposed();
            throw new InvalidOperationException("Scene factory returned an invalid Title scene.");
        }
        _active = title;
        OnPrepared();
        _active.Enter();
    }

    public MajorSceneKind ActiveKind => _active.Kind;
    public SceneDestination? ActiveDestination => _active.Destination;
    public SceneTransitionRequest? Pending => _pending;
    public string? LastFailure { get; private set; }
    public long CommitCount { get; private set; }

    public SceneQueueResult Request(SceneTransitionRequest request)
    {
        EnsureAlive();
        if (!Enum.IsDefined(request.Kind))
            return Reject("Unknown scene transition type.");
        if (_pending is SceneTransitionRequest existing)
        {
            if (existing == request)
                return SceneQueueResult.Duplicate;
            return SceneQueueResult.Busy;
        }

        MajorSceneKind target;
        SceneDestination? destination;
        switch (request.Kind)
        {
            case SceneTransitionKind.Play:
                target = MajorSceneKind.Gameplay;
                destination = request.Destination;
                if (destination is null)
                    return Reject("Play requires a level destination.");
                break;
            case SceneTransitionKind.ChangeLevel:
                if (_active.Kind != MajorSceneKind.Gameplay || request.Destination is null)
                    return Reject("Level changes require active gameplay and a destination.");
                target = MajorSceneKind.Gameplay;
                destination = request.Destination;
                break;
            case SceneTransitionKind.Restart:
                if (request.Destination is not null)
                    return Reject("Restart uses the active level destination.");
                if (_active.Kind != MajorSceneKind.Gameplay)
                    return Reject("Cannot restart outside gameplay.");
                target = MajorSceneKind.Gameplay;
                destination = _active.Destination;
                break;
            case SceneTransitionKind.ReturnToTitle:
                if (request.Destination is not null || _active.Kind == MajorSceneKind.Title)
                    return Reject("Return to Title is only valid from gameplay.");
                target = MajorSceneKind.Title;
                destination = null;
                break;
            default:
                return Reject("Invalid transition.");
        }

        if (!_factory.Supports(target, destination))
            return Reject("Unknown or unsupported destination: " + destination?.LevelId +
                " / " + destination?.EntranceId);
        _pending = request;
        LastFailure = null;
        return SceneQueueResult.Queued;
    }

    /// <summary>Returns true only if the active scene was successfully replaced.</summary>
    public bool CommitPending()
    {
        EnsureAlive();
        if (_pending is not SceneTransitionRequest request)
            return false;
        // Clear before preparing so a rejected request does not strand a busy gate.
        _pending = null;
        MajorSceneKind target = request.Kind == SceneTransitionKind.ReturnToTitle
            ? MajorSceneKind.Title : MajorSceneKind.Gameplay;
        SceneDestination? destination = request.Kind switch
        {
            SceneTransitionKind.Play => request.Destination,
            SceneTransitionKind.ChangeLevel => request.Destination,
            SceneTransitionKind.Restart => _active.Destination,
            _ => null
        };

        if (!_factory.TryPrepare(target, destination,
            out IGameFlowScene? next, out string? error) || next is null)
        {
            LastFailure = error ?? "Scene preparation failed.";
            if (next is not null)
            {
                OnPrepared();
                next.Dispose();
                OnDisposed();
            }
            return false;
        }
        OnPrepared();
        if (next.Kind != target || next.Destination != destination)
        {
            next.Dispose();
            OnDisposed();
            LastFailure = "Scene factory produced the wrong destination.";
            return false;
        }

        // No simulation is running during CommitPending. Prepare precedes exit;
        // do not suppress programmer faults in Enter/Exit with broad catches.
        IGameFlowScene previous = _active;
        try
        {
            previous.Exit();
        }
        catch
        {
            // A programming fault in Exit is not treated as a recoverable
            // content failure. Release the unused candidate, then rethrow.
            next.Dispose();
            OnDisposed();
            throw;
        }
        try
        {
            next.Enter();
        }
        catch
        {
            next.Dispose();
            OnDisposed();
            previous.Enter();
            throw;
        }
        _active = next;
        previous.Dispose();
        OnDisposed();
        CommitCount++;
        LastFailure = null;
        return true;
    }

    private SceneQueueResult Reject(string message)
    {
        LastFailure = message;
        return SceneQueueResult.Invalid;
    }

    private void EnsureAlive()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(GameSceneCoordinator));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pending = null;
        _active.Exit();
        _active.Dispose();
        OnDisposed();
    }
}
