using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;

namespace PlatformerSandbox.Gameplay.Content;

/// <summary>Strict, graphics-independent LDtk entity data made available to
/// individual gameplay entity handlers. Field names are case-sensitive.</summary>
public sealed class LdtkAuthoredEntity
{
    private readonly IReadOnlyDictionary<string, JsonElement> _fields;
    internal LdtkAuthoredEntity(JsonElement entity, int levelWidth, int levelHeight)
    {
        Kind = entity.GetProperty("__identifier").GetString() ?? "";
        InstanceId = entity.GetProperty("iid").GetString() ?? "";
        X = entity.GetProperty("px")[0].GetInt32();
        Y = entity.GetProperty("px")[1].GetInt32();
        Width = entity.GetProperty("width").GetInt32();
        Height = entity.GetProperty("height").GetInt32();
        if (Width <= 0 || Height <= 0 || Width > 8192 || Height > 8192 ||
            X < 0 || Y < 0 || X + Width > levelWidth || Y + Height > levelHeight)
            throw new ArgumentException(Kind + " must have valid in-level bounds: " + InstanceId);
        Bounds = new Aabb(new Vector2D(X / LdtkLevelImporter.PixelsPerWorldUnit,
                (levelHeight - Y - Height) / LdtkLevelImporter.PixelsPerWorldUnit),
            new Vector2D((X + Width) / LdtkLevelImporter.PixelsPerWorldUnit,
                (levelHeight - Y) / LdtkLevelImporter.PixelsPerWorldUnit));
        LevelHeight = levelHeight;
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonElement field in entity.GetProperty("fieldInstances").EnumerateArray())
        {
            string key = field.GetProperty("__identifier").GetString() ?? "";
            if (!fields.TryAdd(key, field.GetProperty("__value")))
                throw new ArgumentException("Duplicate LDtk field: " + key + " on " + InstanceId);
        }
        _fields = fields;
    }
    public string Kind { get; }
    public string InstanceId { get; }
    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public int Height { get; }
    public int LevelHeight { get; }
    public Aabb Bounds { get; }

    public string RequiredString(string key)
    {
        if (!_fields.TryGetValue(key, out JsonElement value) ||
            value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()) ||
            value.GetString() != value.GetString()!.Trim())
            throw new ArgumentException("Missing or invalid string field: " + Kind + "." + key);
        return value.GetString()!;
    }
    public int PositiveId(string key)
    {
        if (!_fields.TryGetValue(key, out JsonElement value) ||
            value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int id) || id <= 0)
            throw new ArgumentException("Missing or invalid ID: " + Kind + "." + key);
        return id;
    }
    public double Number(string key, double min, double max)
    {
        if (!_fields.TryGetValue(key, out JsonElement value) || value.ValueKind != JsonValueKind.Number)
            throw new ArgumentException("Missing numeric field: " + Kind + "." + key);
        double number = value.GetDouble();
        if (!double.IsFinite(number) || number < min || number > max)
            throw new ArgumentException("Out-of-range numeric field: " + Kind + "." + key);
        return number;
    }
    public string OptionalString(string key,string fallback)
    {
        if(!_fields.TryGetValue(key,out var value)||value.ValueKind==JsonValueKind.Null)return fallback;
        if(value.ValueKind!=JsonValueKind.String)throw new ArgumentException("Invalid optional string field: "+Kind+"."+key);
        return string.IsNullOrWhiteSpace(value.GetString())?fallback:value.GetString()!.Trim();
    }
    public double OptionalNumber(string key,double min,double max,double fallback=0) => _fields.ContainsKey(key)?Number(key,min,max):fallback;
    public WorldSpawnPoint Spawn(string id)
    {
        double width = LdtkLevelImporter.PlayerWidthWorld;
        double height = LdtkLevelImporter.PlayerHeightWorld;
        double left = (X + (Width - width * LdtkLevelImporter.PixelsPerWorldUnit) / 2.0) /
            LdtkLevelImporter.PixelsPerWorldUnit;
        double bottom = (LevelHeight - Y - Height) / LdtkLevelImporter.PixelsPerWorldUnit;
        return new WorldSpawnPoint(id,
            new Aabb(new Vector2D(left, bottom), new Vector2D(left + width, bottom + height)));
    }
}

/// <summary>Per-level staging context. Handlers describe data only; the final
/// WorldDefinition checks duplicate spawns and overlapping geometry.</summary>
public sealed class LdtkEntityImportContext
{
    internal LdtkEntityImportContext(LdtkImportedLevel imported)
    {
        Imported = imported;
        Spawns = new List<WorldSpawnPoint>(imported.World.SpawnPoints);
        Entrances.Add(GameLevelIds.DefaultEntrance, imported.StartSpawnId);
    }
    public LdtkImportedLevel Imported { get; }
    internal List<WorldSpawnPoint> Spawns { get; }
    internal List<MovingPlatformTrajectory> Platforms { get; } = new();
    internal List<StaticAabbCollider> ShapedTerrain { get; } = new();
    internal List<WorldTriggerDefinition> Triggers { get; } = new();
    internal List<MovementLaunchZone> MovementLaunchZones { get; } = new();
    public void AddMovementLaunchZone(MovementLaunchZone zone)
    {
        AddTrigger(zone.Id,zone.Kind==MovementLaunchKind.Water?"WaterVolume":"MovementLaunch",zone.Bounds);MovementLaunchZones.Add(zone);
    }
    internal Dictionary<string, string> Entrances { get; } = new(StringComparer.Ordinal);
    internal Dictionary<int, LdtkExitLink> Exits { get; } = new();
    internal Dictionary<int, LdtkCheckpointLink> Checkpoints { get; } = new();
    internal Dictionary<int, LdtkWindRegion> Winds { get; } = new();
    private readonly HashSet<int> _triggerIds = new();

    public void AddEntrance(string entranceId, WorldSpawnPoint spawn)
    {
        if (entranceId == GameLevelIds.DefaultEntrance ||
            !Entrances.TryAdd(entranceId, spawn.Id))
            throw new ArgumentException("Duplicate/reserved entrance: " + entranceId);
        Spawns.Add(spawn);
    }
    public void AddExit(int triggerId, Aabb bounds, SceneDestination destination)
    {
        AddTrigger(triggerId, "LDtkExit", bounds);
        Exits.Add(triggerId, new LdtkExitLink(triggerId, destination));
    }
    public void AddCheckpoint(int triggerId, Aabb bounds, WorldSpawnPoint spawn)
    {
        AddTrigger(triggerId, "LDtkCheckpoint", bounds);
        Spawns.Add(spawn);
        Checkpoints.Add(triggerId, new LdtkCheckpointLink(triggerId, spawn.Id));
    }
    public void AddWind(int triggerId, Aabb bounds, double walkingSpeedFraction)
    {
        if (!double.IsFinite(walkingSpeedFraction) || walkingSpeedFraction < -1.5 || walkingSpeedFraction > 1.5)
            throw new ArgumentOutOfRangeException(nameof(walkingSpeedFraction));
        AddTrigger(triggerId, "LDtkWind", bounds);
        Winds.Add(triggerId, new LdtkWindRegion(triggerId, walkingSpeedFraction));
    }
    public void AddMovingPlatform(int colliderId, Aabb bounds, Vector2D velocity, double travelSeconds) =>
        Platforms.Add(new MovingPlatformTrajectory(colliderId, bounds, velocity, travelSeconds));
    public void AddRigidSurface(int id,RotatedShape shape,Vector2D offset,double duration,double angularTravel,double continuousSpin=0,IReadOnlyList<Vector2D>? waypoints=null)
    {
        if(angularTravel!=0&&continuousSpin!=0)throw new ArgumentException("Choose oscillating or continuous rotation, not both.");
        if(waypoints is { Count:>0 })
        {
            if(offset!=Vector2D.Zero)throw new ArgumentException("Use waypoint offsets or a single translation offset, not both.");
            Platforms.Add(MovingPlatformTrajectory.ForShapeWaypoints(id,shape,waypoints,duration,angularTravel,continuousSpin));
        }
        else if(continuousSpin!=0)Platforms.Add(MovingPlatformTrajectory.ForContinuousRotation(id,shape,offset,duration,continuousSpin));
        else if(offset==Vector2D.Zero&&angularTravel==0)ShapedTerrain.Add(StaticAabbCollider.FromShape(id,shape));
        else Platforms.Add(MovingPlatformTrajectory.ForShape(id,shape,offset,duration,angularTravel));
    }
    public void AddStaticCompound(int firstId,CompoundGeometry compound,Vector2D center,double angle)
    {
        ShapedTerrain.AddRange(compound.CreateStaticFixtures(firstId,center,angle));
    }
    private void AddTrigger(int id, string kind, Aabb bounds)
    {
        if (id <= 0 || !_triggerIds.Add(id))
            throw new ArgumentException("Missing or duplicate trigger ID: " + id);
        Triggers.Add(new WorldTriggerDefinition(id, kind, bounds));
    }
}

/// <summary>
/// Registry of typed gameplay entity importers. Add new authored entity kinds
/// by registering a handler rather than modifying the LDtk project scanner,
/// scene factory, or physics engine. Visual-only entities are handled by their
/// separate presentation importers and cannot create collision implicitly.
/// </summary>
public sealed class LdtkEntityImportRegistry
{
    private readonly Dictionary<string, Action<LdtkEntityImportContext, LdtkAuthoredEntity>> _handlers =
        new(StringComparer.Ordinal);
    private static readonly HashSet<string> VisualOrSpawnKinds = new(StringComparer.Ordinal)
        { "PlayerSpawn", "ScenerySprite", "PaintedSprite", "TerrainArtwork", "ParticleZone", "LightSource", "LightBlocker" };

    public void Register(string kind, Action<LdtkEntityImportContext, LdtkAuthoredEntity> handler)
    {
        if (string.IsNullOrWhiteSpace(kind) || VisualOrSpawnKinds.Contains(kind))
            throw new ArgumentException("Invalid or reserved gameplay entity type.", nameof(kind));
        ArgumentNullException.ThrowIfNull(handler);
        if (!_handlers.TryAdd(kind, handler))
            throw new ArgumentException("Duplicate gameplay entity handler: " + kind, nameof(kind));
    }
    internal void Import(string kind, JsonElement raw, int width, int height,
        LdtkEntityImportContext context)
    {
        if (VisualOrSpawnKinds.Contains(kind)) return;
        if (!_handlers.TryGetValue(kind, out var handler))
            throw new NotSupportedException("Unsupported LDtk entity '" + kind +
                "'. Register a gameplay handler or use a recognized visual entity.");
        handler(context, new LdtkAuthoredEntity(raw, width, height));
    }

    public static LdtkEntityImportRegistry CreateDefault()
    {
        var registry = new LdtkEntityImportRegistry();
        registry.Register("LevelEntrance", (c, e) =>
        {
            string id = e.RequiredString("EntranceId");
            c.AddEntrance(id, e.Spawn(id));
        });
        registry.Register("LevelExit", (c, e) =>
            c.AddExit(e.PositiveId("TriggerId"), e.Bounds,
                new SceneDestination(e.RequiredString("TargetLevel"),
                    e.RequiredString("TargetEntrance"))));
        registry.Register("Checkpoint", (c, e) =>
            c.AddCheckpoint(e.PositiveId("TriggerId"), e.Bounds,
                e.Spawn(e.RequiredString("SpawnId"))));
        registry.Register("WindZone", (c, e) =>
            c.AddWind(e.PositiveId("TriggerId"), e.Bounds,
                e.Number("SpeedPercent", -150, 150) / 100.0));
        registry.Register("WaterVolume",(c,e)=>
        {
            c.AddMovementLaunchZone(new MovementLaunchZone(e.PositiveId("TriggerId"),MovementLaunchKind.Water,e.Bounds,
                new Vector2D(e.OptionalNumber("CurrentVelocityX",-20,20),e.OptionalNumber("CurrentVelocityY",-20,20)))
            { Water=new WaterMovementProfile{
                Buoyancy=e.OptionalNumber("Buoyancy",-10,10,5),
                LinearDrag=e.OptionalNumber("LinearDrag",0,30,3),
                SwimMaxSpeed=e.OptionalNumber("SwimMaxSpeed",.1,30,5),
                SwimAcceleration=e.OptionalNumber("SwimAcceleration",.1,100,24),
                SurfaceJumpEnabled=e.OptionalNumber("SurfaceJumpEnabled",0,1,1)==1,
                SurfaceJumpSpeed=e.OptionalNumber("SurfaceJumpSpeed",.1,30,11)} });
        });
        registry.Register("MovementLaunch",(c,e)=>
        {
            if(!Enum.TryParse<MovementLaunchKind>(e.RequiredString("Kind"),false,out var kind)||!Enum.IsDefined(kind)||kind==MovementLaunchKind.Water)throw new ArgumentException("Unknown movement launch kind; use WaterVolume for water.");
            double segments=e.OptionalNumber("SwingSegments",0,100);
            if(segments!=Math.Truncate(segments))throw new ArgumentException("SwingSegments must be integral.");
            c.AddMovementLaunchZone(new MovementLaunchZone(e.PositiveId("TriggerId"),kind,e.Bounds,new Vector2D(e.Number("LaunchX",-50,50),e.Number("LaunchY",-50,50)))
            {
                SwingSegments=(int)segments,
                SwingStartAngleDegrees=e.OptionalNumber("SwingStartAngle",-360,360,0),
                SwingLimitDegrees=e.OptionalNumber("SwingLimit",1,180,180),
                SwingReturnStrength=e.OptionalNumber("SwingReturn",0,100,0),
                SwingClimbEnabled=e.OptionalNumber("SwingClimb",0,1,1)==1,
                SwingGrabAnywhere=e.OptionalNumber("SwingGrabAnywhere",0,1,1)==1
            });
        });
        registry.Register("MovingPlatform", (c, e) =>
            c.AddMovingPlatform(e.PositiveId("ColliderId"), e.Bounds,
                new Vector2D(e.Number("VelocityX", -50, 50),
                    e.Number("VelocityY", -50, 50)),
                e.Number("TravelSeconds", 0.01, 60)));
        registry.Register("RigidSurface", (c,e)=>
        {
            var bounds=e.Bounds;double hx=bounds.Width/2,hy=bounds.Height/2;
            double angle=e.Number("AngleDegrees",-360,360)*Math.PI/180;
            string kind=e.RequiredString("Shape");
            if(kind=="CompoundBoxes")
            {
                // Reuse the existing string field for the explicitly documented
                // local fixture rows [x,y,halfWidth,halfHeight,angleDegrees].
                // This is static terrain only; reject moving compounds rather
                // than pretending their independent children are one body.
                if(e.Number("VelocityX",-50,50)!=0||e.Number("VelocityY",-50,50)!=0||
                    e.Number("AngularTravelDegrees",-360,360)!=0||e.OptionalNumber("ContinuousSpinDegreesPerSecond",-720,720)!=0||
                    (JsonSerializer.Deserialize<double[][]>(e.OptionalString("WaypointOffsets","[]"))??throw new ArgumentException("Missing waypoint offsets.")).Length!=0)
                    throw new NotSupportedException("CompoundBoxes currently supports static terrain only.");
                var rows=JsonSerializer.Deserialize<double[][]>(e.RequiredString("Vertices"))??throw new ArgumentException("Missing compound fixtures.");
                var compound=new CompoundGeometry(rows.Select(r=>r.Length==5&&r.All(double.IsFinite)&&r[2]>0&&r[3]>0&&r.All(v=>Math.Abs(v)<=360)
                    ?RotatedShape.Box(new(r[0],r[1]),new(r[2],r[3]),r[4]*Math.PI/180):throw new ArgumentException("Invalid compound fixture row.")));
                var shapes=compound.At(default,angle);
                var envelope=new Aabb(new(shapes.Min(p=>p.Bounds.Left),shapes.Min(p=>p.Bounds.Bottom)),new(shapes.Max(p=>p.Bounds.Right),shapes.Max(p=>p.Bounds.Top)));
                // Marker represents the complete envelope, not the centroid.
                if(Math.Abs(envelope.Width-bounds.Width)>1e-7||Math.Abs(envelope.Height-bounds.Height)>1e-7)
                    throw new ArgumentException("CompoundBoxes marker dimensions must match the rotated fixture envelope.");
                c.AddStaticCompound(e.PositiveId("ColliderId"),compound,bounds.Center-envelope.Center,angle);
                return;
            }
            var shape=kind switch
            {
                "Box"=>RotatedShape.Box(bounds.Center,new(hx,hy),angle),
                "Circle" when hx==hy=>RotatedShape.Circle(bounds.Center,hx),
                "Ramp"=>RotatedShape.Polygon(bounds.Center,new ConvexPolygon(new Vector2D[]{new(-hx,-hy),new(hx,-hy),new(hx,hy)}),angle),
                "Capsule" when hx>hy=>RotatedShape.Polygon(bounds.Center,ConvexPolygon.RoundedCapsule(hx-hy,hy,.005),angle),
                "Polygon"=>RotatedShape.Polygon(bounds.Center,new ConvexPolygon((JsonSerializer.Deserialize<double[][]>(e.RequiredString("Vertices"))??throw new ArgumentException("Missing hull vertices.")).Select(v=>v.Length==2?new Vector2D(v[0],v[1]):throw new ArgumentException("Invalid hull vertex."))),angle),
                _=>throw new ArgumentException("Invalid RigidSurface shape or dimensions.")
            };
            // The LDtk marker is the initial envelope's center, not the mass centroid.
            shape=shape.WithPose(shape.Center+bounds.Center-shape.Bounds.Center,shape.Angle);
            var offsets=(JsonSerializer.Deserialize<double[][]>(e.OptionalString("WaypointOffsets","[]"))??throw new ArgumentException("Missing waypoint offsets."))
                .Select(v=>v.Length==2&&v.All(x=>double.IsFinite(x)&&Math.Abs(x)<=50)?new Vector2D(v[0],v[1]):throw new ArgumentException("Invalid waypoint offset.")).ToArray();
            c.AddRigidSurface(e.PositiveId("ColliderId"),shape,new(e.Number("VelocityX",-50,50),e.Number("VelocityY",-50,50)),e.Number("TravelSeconds",.01,60),e.Number("AngularTravelDegrees",-360,360)*Math.PI/180,e.OptionalNumber("ContinuousSpinDegreesPerSecond",-720,720)*Math.PI/180,offsets);
        });
        return registry;
    }
}
