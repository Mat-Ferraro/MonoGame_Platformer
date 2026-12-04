using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.MovingPlatforms;

namespace PlatformerSandbox.Simulation.Physics;

[Flags]
public enum BodyCollisionLayer : uint { None=0, Terrain=1, Platform=2, Character=4, Dynamic=8, All=15, AngularDynamic=16 }

/// <summary>Symmetric category/mask test. A pair must consent on both sides.</summary>
public readonly record struct BodyCollisionFilter(BodyCollisionLayer Category, BodyCollisionLayer Mask)
{
    public bool IsValid => (Category is BodyCollisionLayer.Terrain or BodyCollisionLayer.Platform or BodyCollisionLayer.Character or BodyCollisionLayer.Dynamic or BodyCollisionLayer.AngularDynamic)
        && (Mask & ~(BodyCollisionLayer.All|BodyCollisionLayer.AngularDynamic))==0;
    public bool Allows(BodyCollisionFilter other) => IsValid && other.IsValid &&
        (Mask & other.Category)!=0 && (other.Mask & Category)!=0;
    public static BodyCollisionFilter Terrain => new(BodyCollisionLayer.Terrain,BodyCollisionLayer.Dynamic|BodyCollisionLayer.AngularDynamic);
    public static BodyCollisionFilter DynamicTerrain => new(BodyCollisionLayer.Dynamic,BodyCollisionLayer.Terrain);
    public static BodyCollisionFilter DynamicSolid => new(BodyCollisionLayer.Dynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.Dynamic);
    public static BodyCollisionFilter DynamicCharacterSolid => new(BodyCollisionLayer.Dynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.Dynamic|BodyCollisionLayer.Character);
    public static BodyCollisionFilter Character => new(BodyCollisionLayer.Character,BodyCollisionLayer.Dynamic|BodyCollisionLayer.AngularDynamic);
}

public enum RigidBodyCrushResponse { StopPlatform, Destroy }

/// <summary>Expected, uncommitted obstruction outcome. The caller may change
/// prescribed motion and retry from the same committed state.</summary>
public sealed class PlatformCompression
{
    public PlatformCompression(int[] platforms,int[] bodies)
    { PlatformIds=Array.AsReadOnly(platforms);BodyIds=Array.AsReadOnly(bodies); }
    public IReadOnlyList<int> PlatformIds { get; }
    public IReadOnlyList<int> BodyIds { get; }
    internal PlatformPropCompressionException ToException()=>new(PlatformIds.ToArray(),BodyIds.ToArray());
}
/// <summary>Compatibility exception for explicit throwing Advance/Preview calls.
/// Normal world scheduling uses the result-based APIs instead.</summary>
public sealed class PlatformPropCompressionException : InvalidOperationException
{
    public PlatformPropCompressionException(int[] platforms,int[] bodies):base($"Platform compression: platforms {string.Join(",",platforms)}; props {string.Join(",",bodies)}")
    { PlatformIds=Array.AsReadOnly(platforms);BodyIds=Array.AsReadOnly(bodies); }
    public IReadOnlyList<int> PlatformIds { get; }
    public IReadOnlyList<int> BodyIds { get; }
}
public sealed record DynamicBodySettings
{
    public RigidBodyCrushResponse CrushResponse { get; init; }=RigidBodyCrushResponse.StopPlatform;
    /// <summary>AngularDynamic is an opt-in shared contact lane for rotating and rotation-locked bodies. Locked boxes can opt into character coupling; rotated shapes cannot yet.</summary>
    public bool RotationEnabled { get; init; }
    public bool ShapeCharacterCoupling { get; init; }
    public bool AllowSleep { get; init; }
    public RotatedShapeKind ShapeKind { get; init; }=RotatedShapeKind.Box;
    public ConvexPolygon? Polygon { get; init; }
    public double AngularDamping { get; init; }
    public double GravityScale { get; init; }=1;
    public double MaxSpeed { get; init; }=120;
    /// <summary>Minimum inward impact speed for restitution (world units/second).
    /// The solver also suppresses impacts at or below one tick of sustained inward acceleration.</summary>
    public double BounceThreshold { get; init; }=.5;
    public BodyCollisionFilter Filter { get; init; }=BodyCollisionFilter.DynamicTerrain;
    public bool AngularContacts => Filter.Category==BodyCollisionLayer.AngularDynamic;
    internal void Validate()
    {
        if (!double.IsFinite(AngularDamping)||AngularDamping<0||
            !Enum.IsDefined(ShapeKind)||(ShapeKind==RotatedShapeKind.Polygon)!=(Polygon is not null)||
            (AngularContacts ? (!RotationEnabled&&ShapeKind!=RotatedShapeKind.Box)||(Filter.Mask&~(BodyCollisionLayer.Terrain|BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Platform|(RotationEnabled&&!ShapeCharacterCoupling?BodyCollisionLayer.None:BodyCollisionLayer.Character)))!=0 :
             (RotationEnabled&&Filter.Mask!=BodyCollisionLayer.None)||ShapeKind!=RotatedShapeKind.Box||(Filter.Mask&BodyCollisionLayer.AngularDynamic)!=0))
            throw new ArgumentException("Invalid angular collision category, mask, shape or damping.");
        if (!double.IsFinite(GravityScale)||GravityScale<0||!double.IsFinite(MaxSpeed)||MaxSpeed<=0||
            !double.IsFinite(BounceThreshold)||BounceThreshold<0||!Enum.IsDefined(CrushResponse)||!Filter.IsValid||(Filter.Category!=BodyCollisionLayer.Dynamic&&!AngularContacts))
            throw new ArgumentException("Invalid dynamic settings.");

    }
}

public readonly record struct DynamicBodyState(PhysicalBodyDefinition Definition, DynamicBodySettings Settings,
    Aabb Bounds, Vector2D Velocity, Vector2D PendingForce, Vector2D PendingImpulse)
{
    public PhysicalBodyId Id=>Definition.Id;
    public AngularMotion Angular { get; init; }
    public double RestSeconds { get; init; }
    public bool Sleeping { get; init; }
    // Bounds stores the unrotated dimensions and center; never use it as an angular collider.
    public RotatedShape Shape => ShapeAt(Bounds.Center,Angular.Angle);
    public RotatedShape ShapeAt(Vector2D center,double angle)=>Settings.ShapeKind switch {RotatedShapeKind.Circle=>RotatedShape.Circle(center,Definition.HalfExtents.X),RotatedShapeKind.Polygon=>RotatedShape.Polygon(center,Settings.Polygon!,angle),_=>RotatedShape.Box(center,Definition.HalfExtents,angle)};
    public Aabb VisualBounds => Settings.RotationEnabled ? Shape.Bounds : Bounds;
    public double Inertia(PhysicsMaterialCatalog materials) => Settings.ShapeKind switch {RotatedShapeKind.Circle=>AngularMotion.DiskInertia(Definition.ResolveMass(materials)!.Value,Definition.HalfExtents.X),RotatedShapeKind.Polygon=>AngularMotion.Finite(Definition.ResolveMass(materials)!.Value*Settings.Polygon!.UnitMassInertia),_=>AngularMotion.BoxInertia(Definition.ResolveMass(materials)!.Value,Definition.HalfExtents)};
    public PhysicalBodySnapshot Snapshot=>new(Id,VisualBounds,Velocity,Angular.Angle,Angular.Velocity);
}
/// <summary>A bounded force at a true character contact witness, resolved before the current tick commits.</summary>
public readonly record struct SurfaceCharacterPush(int BodyId,Vector2D Force,Vector2D Point);

public readonly record struct DynamicStepMetrics(long Steps,long Sweeps,long Contacts);

/// <summary>First translational integrator. Single authoritative tick owner calls Advance.
/// Terrain CCD uses the existing linear sweep; acceleration is semi-implicit per fixed tick.
/// Dynamic-to-dynamic contacts opt into the shared linear solver; kinematic coupling remains separate.</summary>
public sealed class DynamicBodyWorld
{
    private readonly IReadOnlyList<StaticAabbCollider> _terrain;
    private readonly Dictionary<int,StaticAabbCollider> _byId;
    private readonly Dictionary<int,string> _terrainMaterials;
    private SortedDictionary<int,DynamicBodyState> _bodies=new();
    private readonly BodyPairExclusions _ignored=new();
    private static PhysicalBodyId DynamicId(int id)=>new(PhysicalBodyKind.Dynamic,id);
    private static PhysicalBodyPair TerrainPair(int body,int terrain)=>new(DynamicId(body),new(PhysicalBodyKind.Static,terrain));
    // World-owned provider for validating edits against committed live characters.
    private readonly Func<IReadOnlyList<PhysicalBodySnapshot>>? _characters;
    private readonly bool _allowShapeCharacterCoupling;
    public PhysicsMaterialCatalog Materials { get; private set; }
    public bool UnifiedContactDomainEnabled { get; private set; }
    public bool AutomaticContactDomainSelection { get; }
    private long _revision;
    private long _restCacheRevision=-1;
    private double _restCacheEnd,_restCacheDt,_restCacheGravity;
    private IReadOnlyDictionary<AngularContactSolver.WarmKey,double>? _restCache;
    public int LastRestWarmStarts { get; private set; }
    public int CachedRestContacts => _restCacheRevision==_revision?_restCache?.Count??0:0;
    // Opt in for automatic-domain worlds until the A/B benchmark establishes
    // a benefit on target hardware. Existing accepted worlds keep cold solves.
    public bool RestWarmStartingEnabled { get; private set; }
    public void SetRestWarmStarting(bool enabled)
    {
        if(RestWarmStartingEnabled==enabled)return;
        RestWarmStartingEnabled=enabled;_restCache=null;LastRestWarmStarts=0;_revision++;
    }
    private void CommitRestCache(AngularContactSolver.Result result,double dt,double gravity,double end,bool safe)
    {
        LastRestWarmStarts=result.WarmStarts;
        _restCache=safe?result.RestImpulses:null;
        _restCacheRevision=_revision;_restCacheEnd=end;_restCacheDt=dt;_restCacheGravity=gravity;
    }
    public bool LastStepReusedShapePrediction { get; private set; }
    public long ReusedShapePredictions { get; private set; }
    public int LastSurfaceImpulsePushes { get; private set; }
    public long LastSurfaceImpulseContacts { get; private set; }
    public long LastAngularVelocityConstraintVisits { get; private set; }
    // An opaque transaction ticket. A prepared solve is never a committed world.
    public sealed class PreparedShapeStep
    {
        internal DynamicBodyWorld Owner { get; }
        internal long Revision { get; }
        internal double Dt { get; }
        internal double Gravity { get; }
        internal double StartTime { get; }
        internal (MovingPlatformTrajectory Path,long Revision)[] Platforms { get; }
        internal AngularContactSolver.Result Result { get; }
        internal int[] Destroyed { get; }
        internal double Milliseconds { get; }
        internal PreparedShapeStep(DynamicBodyWorld owner,double dt,double gravity,double startTime,
            IReadOnlyList<MovingPlatformTrajectory> platforms,AngularContactSolver.Result result,int[] destroyed,double milliseconds)
        { Owner=owner;Revision=owner._revision;Dt=dt;Gravity=gravity;StartTime=startTime;
          Platforms=platforms.Select(p=>(p,p.PlaybackRevision)).ToArray();Result=result;Destroyed=destroyed;Milliseconds=milliseconds; }
    }
    private bool CanReuse(PreparedShapeStep ticket,double dt,double gravity,double startTime,
        IReadOnlyList<MovingPlatformTrajectory>? platforms,IReadOnlyList<PhysicalBodySnapshot> characters,
        IReadOnlyDictionary<int,Vector2D>? pushes,IReadOnlySet<PhysicalBodyPair>? riderPairs)
    {
        if(!ReferenceEquals(ticket.Owner,this)||ticket.Revision!=_revision||ticket.Dt!=dt||ticket.Gravity!=gravity||ticket.StartTime!=startTime||
            (pushes?.Count??0)!=0||ticket.Platforms.Length!=(platforms?.Count??0))return false;
        for(int i=0;i<ticket.Platforms.Length;i++)if(!ReferenceEquals(ticket.Platforms[i].Path,platforms![i])||ticket.Platforms[i].Revision!=platforms[i].PlaybackRevision)return false;
        // Preview omits character boundaries. Reuse only when the original commit
        // would omit exactly the same boundaries. Final separation is still checked.
        foreach(var body in _bodies.Values.Where(b=>b.Settings.AngularContacts&&CharacterSolid(b)))
            foreach(var c in characters)if(!(riderPairs?.Contains(new PhysicalBodyPair(body.Id,c.Id))??false))return false;
        return true;
    }

    private static DynamicBodySettings NormalizeUnifiedSettings(DynamicBodySettings settings)
    {
        // Free rotation demonstrations remain intentionally non-solid.
        if (!settings.AngularContacts && settings.Filter.Mask == BodyCollisionLayer.None) return settings;
        var mask=settings.Filter.Mask;
        if ((mask & BodyCollisionLayer.Dynamic)!=0)
            mask=(mask & ~BodyCollisionLayer.Dynamic)|BodyCollisionLayer.AngularDynamic;
        return settings with { Filter=new(BodyCollisionLayer.AngularDynamic,mask) };
    }

    /// <summary>Experimental whole-world migration. Stage ALL changes before
    /// committing; never enable a newly penetrating pair or migrate an active
    /// rider. Keep authored character masks, exclusions, velocities and inputs.
    /// Reload the level to restore the previous solver layout.</summary>
    public bool TryEnableUnifiedContactDomain(out string reason)
    {
        reason="";
        if(UnifiedContactDomainEnabled)return true;
        if(!TryStageUnifiedContactDomain(out var staged,out reason))return false;
        _bodies=staged;UnifiedContactDomainEnabled=true;_revision++;return true;
    }
    private bool TryStageUnifiedContactDomain(out SortedDictionary<int,DynamicBodyState> staged,out string reason)
    {
        reason="";staged=new();
        var characters=_characters?.Invoke()??Array.Empty<PhysicalBodySnapshot>();
        foreach(var body in _bodies.Values)
        {
            var settings=NormalizeUnifiedSettings(body.Settings);
            settings.Validate();
            if(settings!=body.Settings&&CharacterSolid(body))foreach(var c in characters)
            {
                var a=body.Bounds;var b=c.Bounds;
                if(b.Right>=a.Left-.01&&b.Left<=a.Right+.01&&b.Top>=a.Bottom-.01&&b.Bottom<=a.Top+.01)
                {reason=$"Move character away from body {body.Id.LocalId} before migration.";return false;}
            }
            staged.Add(body.Id.LocalId,body with {Settings=settings});
        }
        var bodies=staged.Values.ToArray();
        for(int i=0;i<bodies.Length;i++)for(int j=i+1;j<bodies.Length;j++)
            if(PairSolid(bodies[i],bodies[j])&&Penetrates(bodies[i],bodies[j]))
            {reason=$"Bodies {bodies[i].Id.LocalId}/{bodies[j].Id.LocalId} overlap in the unified domain.";return false;}
        return true;
    }
    // Runtime edits must not silently create a second collision domain. Stage
    // the existing migration AND the requested edit, then publish both together.
    private SortedDictionary<int,DynamicBodyState> StageDomainForEdit(ref DynamicBodySettings settings,out bool promote)
    {
        promote=AutomaticContactDomainSelection&&!UnifiedContactDomainEnabled&&settings.Filter.Mask!=BodyCollisionLayer.None&&
            (settings.AngularContacts||settings.RotationEnabled||settings.ShapeKind!=RotatedShapeKind.Box);
        if(!promote)
        {
            if(UnifiedContactDomainEnabled)settings=NormalizeUnifiedSettings(settings);
            return _bodies;
        }
        if(!TryStageUnifiedContactDomain(out var staged,out var reason))throw new InvalidOperationException(reason);
        settings=NormalizeUnifiedSettings(settings);
        return staged;
    }
    private void CommitDomainEdit(SortedDictionary<int,DynamicBodyState> staged,bool promote)
    {
        _bodies=staged;
        if(promote)UnifiedContactDomainEnabled=true;
        _revision++;
    }
    private readonly Func<IReadOnlyList<MovingPlatformSample>>? _platforms;
    public long AngularContacts { get; private set; }
    public int LastAngularSubsteps { get; private set; }
    public int SleepingBodies => _bodies.Values.Count(b=>b.Sleeping);
    /// <summary>Contact-point samples between a locked and rotating body in the last committed solve.</summary>
    public long LastMixedContactPoints { get; private set; }
    /// <summary>Projection sweeps in the last committed angular solve, excluding discarded retries.</summary>
    public long LastAngularProjectionPasses { get; private set; }
    /// <summary>Committed legacy platform impacts plus angular manifold contact-point samples (not unique collision pairs).</summary>
    public long PlatformContacts { get; private set; }
    public long DestroyedByPlatform { get; private set; }
    public IReadOnlyList<int> LastPlatformDestroyedBodyIds { get; private set; }=Array.Empty<int>();
    public static bool PlatformSolid(DynamicBodyState body)=>(body.Settings.Filter.Mask&BodyCollisionLayer.Platform)!=0;
    /// <summary>Committed legacy boundary impacts plus mixed-solver character contact-point samples.</summary>
    public long CharacterBoundaryImpacts { get; private set; }
    public long CharacterPushes { get; private set; }
    public static bool CharacterSolid(DynamicBodyState body)=>body.Settings.Filter.Allows(BodyCollisionFilter.Character);
    public DynamicStepMetrics Metrics { get; private set; }
    /// <summary>Applied prop-pair impact and inelastic closure responses, not unique
    /// collision pairs or passive touching faces. A subset of Metrics.Contacts.</summary>
    public long PairContacts { get; private set; }
    public int LargestContactIsland { get; private set; }
    /// <summary>Event-loop passes in successfully committed coupled solves only. Excludes previews, discarded retries and independent terrain solves.</summary>
    public long CoupledEventIterations { get; private set; }
    public double LastStepMilliseconds { get; private set; }
    public double TotalStepMilliseconds { get; private set; }
    public IReadOnlyList<DynamicBodyState> Bodies=>Array.AsReadOnly(_bodies.Values.ToArray());
    public DynamicBodyWorld(IReadOnlyList<StaticAabbCollider> terrain,PhysicsMaterialCatalog materials,
        IReadOnlyDictionary<int,string>? terrainMaterials=null, Func<IReadOnlyList<PhysicalBodySnapshot>>? characters=null, Func<IReadOnlyList<MovingPlatformSample>>? platforms=null,bool allowShapeCharacterCoupling=false,bool automaticContactDomain=false)
    {
        _allowShapeCharacterCoupling=allowShapeCharacterCoupling;AutomaticContactDomainSelection=automaticContactDomain;
        ArgumentNullException.ThrowIfNull(terrain); ArgumentNullException.ThrowIfNull(materials);
        _characters=characters; _platforms=platforms; _terrain=SpatialColliderSet.Wrap(terrain); _byId=_terrain.ToDictionary(c=>c.Id); Materials=materials;
        _terrainMaterials=terrainMaterials?.ToDictionary(p=>p.Key,p=>p.Value)??new();
        foreach(var pair in _terrainMaterials) { if(!_byId.ContainsKey(pair.Key)) throw new ArgumentException("Unknown terrain ID."); materials.Require(pair.Value); }
    }
    public string TerrainMaterial(int id)
    {
        if(!_byId.ContainsKey(id))throw new ArgumentOutOfRangeException(nameof(id));
        return Surface(id);
    }
    public void SetTerrainMaterial(int id,string material)
    {
        if(!_byId.ContainsKey(id))throw new ArgumentOutOfRangeException(nameof(id));
        Materials.Require(material);_terrainMaterials[id]=material;_revision++;
    }
    private string Surface(int id)=>_terrainMaterials.TryGetValue(id,out var material)?material:"Default";
    private bool Solid(DynamicBodyState body,StaticAabbCollider c)=>body.Settings.Filter.Allows(BodyCollisionFilter.Terrain)&&!_ignored.Contains(TerrainPair(body.Id.LocalId,c.Id));
    private bool PairSolid(DynamicBodyState a,DynamicBodyState b)=>a.Settings.Filter.Allows(b.Settings.Filter)&&!_ignored.Contains(new(a.Id,b.Id));
    private static bool Penetrates(DynamicBodyState a, Aabb b) => a.Settings.AngularContacts ? RotatedCollision.Query(a.Shape,RotatedShape.FromAabb(b)).Separation < -AngularContactSolver.PenetrationTolerance : AabbCollisionDetector.Overlaps(a.Bounds,b);
    private static bool Penetrates(DynamicBodyState a, DynamicBodyState b) => a.Settings.AngularContacts||b.Settings.AngularContacts ? RotatedCollision.Query(a.Shape,b.Shape).Separation < -AngularContactSolver.PenetrationTolerance : AabbCollisionDetector.Overlaps(a.Bounds,b.Bounds);
    private static bool Penetrates(DynamicBodyState a,StaticAabbCollider c)=>c.CollisionShape is { } shape?RotatedCollision.Query(a.Shape,shape).Separation < -AngularContactSolver.PenetrationTolerance:Penetrates(a,c.Bounds);
    private static bool Penetrates(DynamicBodyState a,MovingPlatformSample c)=>c.CollisionShape is { } shape?RotatedCollision.Query(a.Shape,shape).Separation < -AngularContactSolver.PenetrationTolerance:Penetrates(a,c.Bounds);
    private static bool CharacterPenetrates(DynamicBodyState state,Aabb bounds)=>state.Settings.RotationEnabled?RotatedCollision.Query(state.Shape,RotatedShape.FromAabb(bounds)).Separation < -1e-7:AabbCollisionDetector.Overlaps(state.Bounds,bounds);
    private void ValidateState(DynamicBodyState state,SortedDictionary<int,DynamicBodyState>? staged=null)
    {
        state.Settings.Validate(); _=state.Definition.ResolveMass(Materials)!.Value;
        if(state.Settings.ShapeCharacterCoupling&&!_allowShapeCharacterCoupling)throw new ArgumentException("Shape character coupling requires a surface-aware world.");
        if(_allowShapeCharacterCoupling&&CharacterSolid(state)&&!state.Settings.AngularContacts)throw new ArgumentException("Surface-aware character bodies require the shared solver.");
        if(!state.Settings.AngularContacts&&((state.Settings.Filter.Mask&BodyCollisionLayer.Terrain)!=0&&_terrain.Any(c=>c.IsShapeOnly)||PlatformSolid(state)&&(_platforms?.Invoke().Any(c=>c.CollisionShape is not null)??false)))
            throw new ArgumentException("Solid bodies on shaped surfaces require the shared contact solver.");
        if(state.Settings.RotationEnabled)
        {
            if(state.Settings.ShapeKind==RotatedShapeKind.Circle&&(state.Definition.HalfExtents.X!=state.Definition.HalfExtents.Y||state.Definition.MassOverride is null)) throw new ArgumentException("Circles require equal radii and explicit mass.");
            if(state.Settings.ShapeKind==RotatedShapeKind.Polygon&&(state.Settings.Polygon!.HalfExtents!=state.Definition.HalfExtents||state.Definition.MassOverride is null))throw new ArgumentException("Polygon requires hull extents and explicit mass.");
            _=state.Inertia(Materials);
            _=state.VisualBounds;
        }
        if(PlatformSolid(state)&&_platforms is not null&&_platforms().Any(c=>Penetrates(state,c)))
            throw new ArgumentException("Dynamic body overlaps a moving platform.");
        if(CharacterSolid(state)&&_characters is not null&&_characters().Any(c=>CharacterPenetrates(state,c.Bounds)))
            throw new ArgumentException("Dynamic body overlaps a live character.");
        if(_terrain.Any(c=>Solid(state,c)&&Penetrates(state,c)))
            throw new ArgumentException("Dynamic body overlaps solid terrain.");
        if((staged??_bodies).Values.Any(b=>b.Id!=state.Id&&PairSolid(state,b)&&Penetrates(state,b)))
            throw new ArgumentException("Dynamic body overlaps another solid body.");
    }
    public void Add(PhysicalBodyDefinition definition,DynamicBodySettings settings,Vector2D center,Vector2D velocity=default,double angle=0,double angularVelocity=0)
    {
        ArgumentNullException.ThrowIfNull(definition);ArgumentNullException.ThrowIfNull(settings);
        if(definition.Id.Kind!=PhysicalBodyKind.Dynamic||_bodies.ContainsKey(definition.Id.LocalId)) throw new ArgumentException("Invalid/duplicate dynamic ID.");
        var staged=StageDomainForEdit(ref settings,out bool promote);
        var state=new DynamicBodyState(definition,settings,Aabb.FromCenterAndHalfExtents(center,definition.HalfExtents),velocity,default,default);
        if(!settings.RotationEnabled&&(angle!=0||angularVelocity!=0)) throw new ArgumentException("Angular motion is locked.");
        state=state with {Angular=new(AngularMotion.Normalize(angle),AngularMotion.Finite(angularVelocity),0,0)};
        ValidateState(state,staged);staged.Add(definition.Id.LocalId,state);CommitDomainEdit(staged,promote);
    }
    public void Remove(int id) { _bodies.Remove(id);_ignored.Remove(DynamicId(id));_revision++; }
    public void Clear() { _bodies.Clear();_ignored.Clear();_revision++; }
    public DynamicBodyState Get(int id)=>_bodies[id];
    public void ApplyForce(int id,Vector2D force) { var s=Get(id);_bodies[id]=s with {PendingForce=s.PendingForce+force,Sleeping=false,RestSeconds=0};_revision++; }
    public void ApplyImpulse(int id,Vector2D impulse) { var s=Get(id);_bodies[id]=s with {PendingImpulse=s.PendingImpulse+impulse,Sleeping=false,RestSeconds=0};_revision++; }
    public double MomentOfInertia(int id)
    {
        var s=Get(id);return s.Inertia(Materials);
    }
    private DynamicBodyState RequireRotation(int id)
    {
        var s=Get(id);if(!s.Settings.RotationEnabled)throw new InvalidOperationException("Angular motion is locked.");return s;
    }
    public void ApplyTorque(int id,double torque)
    {
        var s=RequireRotation(id);_bodies[id]=s with {Angular=s.Angular with {PendingTorque=AngularMotion.Finite(s.Angular.PendingTorque+torque)},Sleeping=false,RestSeconds=0};_revision++;
    }
    public void ApplyAngularImpulse(int id,double impulse)
    {
        var s=RequireRotation(id);_bodies[id]=s with {Angular=s.Angular with {PendingImpulse=AngularMotion.Finite(s.Angular.PendingImpulse+impulse)},Sleeping=false,RestSeconds=0};_revision++;
    }
    /// <summary>World-axis offset from the committed center of mass, not an absolute position.</summary>
    public void ApplyImpulseAtOffset(int id,Vector2D impulse,Vector2D offset)
    {
        var s=RequireRotation(id);double spin=AngularMotion.Cross(offset,impulse);
        _bodies[id]=s with {PendingImpulse=s.PendingImpulse+impulse,Angular=s.Angular with {PendingImpulse=AngularMotion.Finite(s.Angular.PendingImpulse+spin)},Sleeping=false,RestSeconds=0};_revision++;
    }
    public void ApplyForceAtOffset(int id,Vector2D force,Vector2D offset)
    {
        var s=RequireRotation(id);double torque=AngularMotion.Cross(offset,force);
        _bodies[id]=s with {PendingForce=s.PendingForce+force,Angular=s.Angular with {PendingTorque=AngularMotion.Finite(s.Angular.PendingTorque+torque)},Sleeping=false,RestSeconds=0};_revision++;
    }
    private DynamicBodyState AdvanceAngular(DynamicBodyState state,double dt)
    {
        if(!state.Settings.RotationEnabled)return state;
        double inertia=state.Inertia(Materials);
        var next=state with {Angular=state.Angular.Advance(inertia,state.Settings.AngularDamping,dt)};
        _=next.VisualBounds;return next;
    }
    public void Configure(int id,string material,double? mass,DynamicBodySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _=Get(id);
        var staged=StageDomainForEdit(ref settings,out bool promote);
        var s=staged[id];var next=s with {Definition=new PhysicalBodyDefinition(s.Id,s.Definition.HalfExtents,material,mass),Settings=settings,Sleeping=false,RestSeconds=0};
        if(!settings.RotationEnabled)next=next with {Angular=default};
        ValidateState(next,staged);staged[id]=next;CommitDomainEdit(staged,promote);
    }
    public void ReloadMaterials(PhysicsMaterialCatalog materials)
    {
        ArgumentNullException.ThrowIfNull(materials);
        foreach(var s in _bodies.Values)
        {
            _=s.Definition.ResolveMass(materials)!.Value;
            if(s.Settings.RotationEnabled)_=s.Inertia(materials);
        }
        foreach(string id in _terrainMaterials.Values) materials.Require(id);
        Materials=materials;_revision++;
    }
    public bool IsExcluded(int body,int terrain)=>_ignored.Contains(TerrainPair(body,terrain));
    public void SetExcluded(int body,int terrain,bool excluded)
    {
        var s=Get(body);var c=_byId[terrain];
        if(excluded) _ignored.Set(TerrainPair(body,terrain),true);
        else { if(s.Settings.Filter.Allows(BodyCollisionFilter.Terrain)&&Penetrates(s,c)) throw new InvalidOperationException("Cannot restore a penetrating pair."); _ignored.Set(TerrainPair(body,terrain),false); }
        _revision++;
    }
    public bool IsBodyPairExcluded(int a,int b)=>_ignored.Contains(new(DynamicId(a),DynamicId(b)));
    public void SetBodyPairExcluded(int a,int b,bool excluded)
    {
        var first=Get(a);var second=Get(b);var pair=new PhysicalBodyPair(first.Id,second.Id);
        if(!excluded&&first.Settings.Filter.Allows(second.Settings.Filter)&&Penetrates(first,second))
            throw new InvalidOperationException("Cannot restore a penetrating dynamic pair.");
        _ignored.Set(pair,excluded);_revision++;
    }
    public void Advance(double dt,double gravity) => Advance(dt,gravity,Array.Empty<PhysicalBodySnapshot>(),null);

    /// <summary>Staged character boundaries are fixed for this prop pass. The player
    /// remains kinematic; pushes are bounded forces, not a mass/impulse response.
    /// Neither pending forces nor state are committed on failure.</summary>
    public void Advance(double dt,double gravity,IReadOnlyList<PhysicalBodySnapshot> characters,
        IReadOnlyDictionary<int,Vector2D>? pushes, IReadOnlyList<MovingPlatformTrajectory>? platforms=null,double startTime=0,
        IReadOnlySet<PhysicalBodyPair>? riderPairs=null,IReadOnlyDictionary<int,Aabb>? expectedSupports=null)
        {
        if(TryAdvance(dt,gravity,characters,pushes,platforms,startTime,riderPairs,expectedSupports) is { } blocked)
            throw blocked.ToException();
    }

    /// <summary>Null means committed; a compression result means no state or inputs committed.</summary>
    public PlatformCompression? TryAdvance(double dt,double gravity,IReadOnlyList<PhysicalBodySnapshot> characters,
        IReadOnlyDictionary<int,Vector2D>? pushes, IReadOnlyList<MovingPlatformTrajectory>? platforms=null,double startTime=0,
        IReadOnlySet<PhysicalBodyPair>? riderPairs=null,IReadOnlyDictionary<int,Aabb>? expectedSupports=null,
        IReadOnlyDictionary<int,RotatedShape>? expectedShapes=null,PreparedShapeStep? prepared=null,
        IReadOnlyList<SurfaceCharacterPush>? surfacePushes=null)
        =>AdvanceCore(dt,gravity,characters,pushes,platforms,startTime,riderPairs,expectedSupports,null,expectedShapes:expectedShapes,prepared:prepared,surfacePushes:surfacePushes);

    public Dictionary<int,List<(double Time,Aabb Bounds)>> PreviewSupportMotion(double dt,double gravity,
        IReadOnlyList<PhysicalBodySnapshot> characters,IReadOnlyList<MovingPlatformTrajectory> platforms,double startTime,
        IReadOnlySet<PhysicalBodyPair> riderPairs,IEnumerable<int> supportIds)
    {
        if(TryPreviewSupportMotion(dt,gravity,characters,platforms,startTime,riderPairs,supportIds,out var trace) is { } blocked)
            throw blocked.ToException();
        return trace;
    }
    /// <summary>Preview without consuming state. A blocked preview returns no partial trace.</summary>
    public PlatformCompression? TryPreviewSupportMotion(double dt,double gravity,
        IReadOnlyList<PhysicalBodySnapshot> characters,IReadOnlyList<MovingPlatformTrajectory> platforms,double startTime,
        IReadOnlySet<PhysicalBodyPair> riderPairs,IEnumerable<int> supportIds,
        out Dictionary<int,List<(double Time,Aabb Bounds)>> trace)
    {
        trace=supportIds.Distinct().ToDictionary(id=>id,id=>new List<(double Time,Aabb Bounds)>());
        var blocked=AdvanceCore(dt,gravity,characters,null,platforms,startTime,riderPairs,null,trace);
        if(blocked is not null)trace.Clear();
        return blocked;
    }
    /// <summary>Predict actual shape poses without consuming queued inputs or committing bodies.</summary>
    public PlatformCompression? TryPreviewShapeMotion(double dt,double gravity,IReadOnlyList<MovingPlatformTrajectory> platforms,double startTime,
        IEnumerable<int> bodyIds,out Dictionary<int,List<MovingPlatformSample>> shapeTrace)
    {
        return TryPrepareShapeMotion(dt,gravity,platforms,startTime,bodyIds,out shapeTrace,out _);
    }
    public PlatformCompression? TryPrepareShapeMotion(double dt,double gravity,IReadOnlyList<MovingPlatformTrajectory> platforms,double startTime,
        IEnumerable<int> bodyIds,out Dictionary<int,List<MovingPlatformSample>> shapeTrace,out PreparedShapeStep? prepared)
    {
        if(!_allowShapeCharacterCoupling)throw new InvalidOperationException("Surface coupling is not enabled for this world.");
        shapeTrace=bodyIds.Distinct().ToDictionary(id=>id,id=>new List<MovingPlatformSample>());
        PreparedShapeStep? ticket=null;
        var blocked=AdvanceCore(dt,gravity,Array.Empty<PhysicalBodySnapshot>(),null,platforms,startTime,null,null,new(),shapeTrace,
            capture: (result,destroyed,ms)=>ticket=new PreparedShapeStep(this,dt,gravity,startTime,platforms,result,destroyed,ms));
        if(blocked is not null){shapeTrace.Clear();ticket=null;}
        prepared=ticket;return blocked;
    }
    private PlatformCompression? AdvanceCore(double dt,double gravity,IReadOnlyList<PhysicalBodySnapshot> characters,
        IReadOnlyDictionary<int,Vector2D>? pushes,IReadOnlyList<MovingPlatformTrajectory>? platforms,double startTime,
        IReadOnlySet<PhysicalBodyPair>? riderPairs,IReadOnlyDictionary<int,Aabb>? expectedSupports,
        Dictionary<int,List<(double Time,Aabb Bounds)>>? trace,Dictionary<int,List<MovingPlatformSample>>? shapeTrace=null,
        IReadOnlyDictionary<int,RotatedShape>? expectedShapes=null,PreparedShapeStep? prepared=null,
        Action<AngularContactSolver.Result,int[],double>? capture=null,
        IReadOnlyList<SurfaceCharacterPush>? surfacePushes=null)
    {
        if(!double.IsFinite(dt)||dt<=0||!double.IsFinite(gravity)||gravity>0) throw new ArgumentOutOfRangeException(nameof(dt));
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        ArgumentNullException.ThrowIfNull(characters);
        if(characters.Any(c=>c.Id.Kind!=PhysicalBodyKind.KinematicCharacter)||characters.Select(c=>c.Id).Distinct().Count()!=characters.Count)
            throw new ArgumentException("Invalid character boundaries.",nameof(characters));
        if(pushes is not null && pushes.Keys.Any(id=>!_bodies.ContainsKey(id))) throw new ArgumentException("Unknown push body.",nameof(pushes));
        if(surfacePushes is {Count:>0}&&(!_allowShapeCharacterCoupling||!UnifiedContactDomainEnabled||
            surfacePushes.Any(p=>!_bodies.TryGetValue(p.BodyId,out var b)||!b.Settings.AngularContacts||!CharacterSolid(b))))
            throw new ArgumentException("Invalid surface character push.",nameof(surfacePushes));
        // Preview and commit run the same angular solver. Only previewed locked
        // bodies publish AABB trajectories; rotating shapes still cannot use the motor.
        // An omitted angular preview has an empty result, not a null body array.
        AngularContactSolver.Result angular=new(Array.Empty<DynamicBodyState>(),0,0);
        var angularDestroyed=new HashSet<int>();
        var legacy = _bodies.Values.Where(b=>!b.Settings.AngularContacts).ToArray();
        var activeAngular=_bodies.Values.Where(b=>b.Settings.AngularContacts).ToArray();
        if((platforms?.Any(p=>p.IsShapeOnly)??false)&&legacy.Any(PlatformSolid))throw new InvalidOperationException("Shaped platforms require shared-solver solid bodies.");
        bool cacheRest=AutomaticContactDomainSelection&&RestWarmStartingEnabled&&(pushes?.Count??0)==0;
        var restSeed=cacheRest&&_restCacheRevision==_revision&&_restCacheEnd==startTime&&
            Math.Abs(_restCacheDt-dt)<=1e-12&&_restCacheGravity==gravity?_restCache:null;
        bool reused=trace is null&&prepared is not null&&CanReuse(prepared,dt,gravity,startTime,platforms,characters,pushes,riderPairs);
        if(reused)
        {
            angular=prepared!.Result;angularDestroyed.UnionWith(prepared.Destroyed);
        }
        else if(trace is null||activeAngular.Any(b=>trace.ContainsKey(b.Id.LocalId)||(shapeTrace?.ContainsKey(b.Id.LocalId)??false)))
        {
            activeAngular=activeAngular.Select(b=>pushes is not null&&CharacterSolid(b)&&pushes.TryGetValue(b.Id.LocalId,out var f)
                ?b with {PendingForce=b.PendingForce+f}:b).ToArray();
            while(true)
            {
                if(trace is not null)foreach(var b in activeAngular)if(trace.TryGetValue(b.Id.LocalId,out var points))points.Clear();
                if(shapeTrace is not null)foreach(var b in activeAngular)if(shapeTrace.TryGetValue(b.Id.LocalId,out var shapePoints))shapePoints.Clear();
                angular=AngularContactSolver.Advance(activeAngular,_terrain,Materials,Surface,Solid,PairSolid,dt,gravity,platforms,startTime,characters,riderPairs,trace,shapeTrace,restSeed,cacheRest);
                if(angular.Compression is not { } blocked)break;
                if(blocked.BodyIds.Any(id=>Get(id).Settings.CrushResponse==RigidBodyCrushResponse.StopPlatform))return blocked;
                int id=blocked.BodyIds.First();
                if(!angularDestroyed.Add(id))throw new InvalidOperationException("Repeated staged angular destruction; tick not committed.");
                if(trace is not null&&trace.TryGetValue(id,out var destroyedPoints))destroyedPoints.Clear();
                if(shapeTrace is not null&&shapeTrace.TryGetValue(id,out var destroyedShapes))destroyedShapes.Clear();
                activeAngular=activeAngular.Where(b=>b.Id.LocalId!=id).ToArray();
            }
        }
        // Only share a complete angular result from a unified shape world.
        // Non-solid legacy demos remain independent and are advanced on commit.
        if(capture is not null&&UnifiedContactDomainEnabled&&legacy.All(b=>b.Settings.Filter.Mask==BodyCollisionLayer.None))
            capture(angular,angularDestroyed.OrderBy(id=>id).ToArray(),System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        // Verify previewed support endpoints and all character-solid angular boxes
        // before committing either collision lane. No overlap exemptions at tick end.
        if(trace is null)
        {
            if(expectedSupports is not null)foreach(var expected in expectedSupports)
                if(_bodies[expected.Key].Settings.AngularContacts&&
                    !angular.Bodies.Any(b=>b.Id.LocalId==expected.Key&&b.Bounds==expected.Value))
                    throw new InvalidOperationException($"Mixed support {expected.Key} changed during character coupling; tick not committed.");
            if(expectedShapes is not null)foreach(var expected in expectedShapes)
                if(!angular.Bodies.Any(b=>b.Id.LocalId==expected.Key&&b.Shape==expected.Value))
                    throw new InvalidOperationException($"Predicted shape {expected.Key} changed; tick not committed.");
            foreach(var b in angular.Bodies)if(CharacterSolid(b))foreach(var c in characters)
                if(CharacterPenetrates(b,c.Bounds))
                    throw new InvalidOperationException($"Mixed character/body overlap: {c.Id.LocalId}/{b.Id.LocalId}; tick not committed.");
        }
        int appliedSurfacePushes=0;long impulseContacts=0;
        if(trace is null&&surfacePushes is {Count:>0})
        {
            var impulse=AngularContactSolver.ResolveCharacterImpulses(angular.Bodies,surfacePushes,dt,startTime+dt,
                _terrain,Materials,Surface,Solid,PairSolid,platforms);
            angular=angular with {Bodies=impulse.Bodies,Contacts=checked(angular.Contacts+impulse.Contacts),
                VelocityConstraintVisits=checked(angular.VelocityConstraintVisits+impulse.Visits)};
            appliedSurfacePushes=impulse.Applied;impulseContacts=impulse.Contacts;
        }
        long nextAngularContacts=checked(AngularContacts+angular.Contacts);
        long nextSurfacePushes=checked(CharacterPushes+appliedSurfacePushes+(pushes?.Count??0));
        bool useCharacters=characters.Count>0&&legacy.Any(CharacterSolid);
        if(useCharacters||legacy.Any(b=>(b.Settings.Filter.Mask&BodyCollisionLayer.Dynamic)!=0||PlatformSolid(b)))
        {
            // Allocate temporary collider IDs in the solver adapter only; body identities remain typed.
            var boundaries=new Dictionary<int,PhysicalBodySnapshot>();
            int nextId=int.MaxValue;
            if(useCharacters)foreach(var character in characters.OrderBy(c=>c.Id.LocalId))
            {
                while(_byId.ContainsKey(nextId)||(platforms?.Any(p=>p.Id==nextId)??false))nextId--;
                boundaries.Add(nextId--,character);
            }
            var terrain=boundaries.Count==0?_terrain:SpatialColliderSet.Wrap(_terrain.Concat(boundaries.Select(p=>new StaticAabbCollider(p.Key,p.Value.Bounds))).ToArray());
            var inputs=legacy.Select(b=>pushes is not null&&pushes.TryGetValue(b.Id.LocalId,out var f)&&CharacterSolid(b)
                ?b with {PendingForce=b.PendingForce+f}:b);
            var active=inputs.ToArray();var destroyed=new HashSet<int>(angularDestroyed);
            DynamicContactSolver.Result result;
            while(true)
            {
                if(trace is not null)foreach(var body in legacy)if(trace.TryGetValue(body.Id.LocalId,out var points))points.Clear();
                result=DynamicContactSolver.Advance(active,terrain,Materials,Surface,
                    (b,c)=>boundaries.TryGetValue(c.Id,out var character)?CharacterSolid(b)&&
                        !(riderPairs?.Contains(new PhysicalBodyPair(b.Id,character.Id))??false):Solid(b,c),PairSolid,dt,gravity,
                    boundaries.Keys.ToHashSet(),platforms,startTime,trace);
                if(result.Compression is not { } blocked)break;
                // Stop takes precedence; destruction is staged until both lanes succeed.
                if(blocked.BodyIds.Any(id=>Get(id).Settings.CrushResponse==RigidBodyCrushResponse.StopPlatform))return blocked;
                int id=blocked.BodyIds.First();
                if(!destroyed.Add(id))throw new InvalidOperationException("Repeated staged linear destruction; tick not committed.");
                active=active.Where(b=>b.Id.LocalId!=id).ToArray();
            }
            if(trace is not null)return null; // No bodies, exclusions, impulses or metrics committed.
            // The rider/support pair was swept by the motor against the preview.
            // Reject a changed support path endpoint or penetration BEFORE any commit.
            if(expectedSupports is not null)foreach(var expected in expectedSupports)
                if(!_bodies[expected.Key].Settings.AngularContacts&&(!result.Bodies.TryGetValue(expected.Key,out var support)||support.Bounds!=expected.Value))
                    throw new InvalidOperationException($"Dynamic support {expected.Key} changed during character coupling; tick not committed.");
            if(riderPairs is not null)foreach(var character in characters)foreach(var body in result.Bodies.Values)
                if(riderPairs.Contains(new PhysicalBodyPair(body.Id,character.Id))&&AabbCollisionDetector.Overlaps(body.Bounds,character.Bounds))
                    throw new InvalidOperationException("Rider/support coupling ended in penetration; tick not committed.");
            var nextMetrics=new DynamicStepMetrics(checked(Metrics.Steps+1),checked(Metrics.Sweeps+result.Sweeps),checked(Metrics.Contacts+result.Contacts));
            long nextPairs=checked(PairContacts+result.Pairs);
            long nextIterations=checked(CoupledEventIterations+result.EventIterations);
            long nextCharacterImpacts=checked(CharacterBoundaryImpacts+result.CharacterImpacts+angular.CharacterContacts);
            long nextPushes=nextSurfacePushes;
            long nextPlatformContacts=checked(PlatformContacts+result.PlatformImpacts+angular.PlatformContacts);
            long nextDestroyed=checked(DestroyedByPlatform+destroyed.Count);
            // Angular inputs commit only after the coupled solve and support checks succeed.
            // Stage every update before assigning _bodies, including on numerical failure.
            foreach(var input in active)
                if(input.Settings.RotationEnabled)result.Bodies[input.Id.LocalId]=AdvanceAngular(result.Bodies[input.Id.LocalId],dt);
            foreach(var body in angular.Bodies)result.Bodies.Add(body.Id.LocalId,body);
            AngularContacts=nextAngularContacts;LastAngularSubsteps=angular.Substeps;LastAngularVelocityConstraintVisits=angular.VelocityConstraintVisits;LastAngularProjectionPasses=angular.ProjectionPasses;LastMixedContactPoints=angular.MixedContacts;
            _bodies=result.Bodies;foreach(int id in destroyed)_ignored.Remove(DynamicId(id));
            PlatformContacts=nextPlatformContacts;DestroyedByPlatform=nextDestroyed;LastPlatformDestroyedBodyIds=Array.AsReadOnly(destroyed.OrderBy(id=>id).ToArray());Metrics=nextMetrics;PairContacts=nextPairs;LargestContactIsland=result.LargestIsland;
            CharacterBoundaryImpacts=nextCharacterImpacts;CharacterPushes=nextPushes;CoupledEventIterations=nextIterations;
            LastSurfaceImpulsePushes=appliedSurfacePushes;LastSurfaceImpulseContacts=impulseContacts;
            FinishStep(start,reused,prepared);
            CommitRestCache(angular,dt,gravity,startTime+dt,(cacheRest||reused)&&destroyed.Count==0&&appliedSurfacePushes==0);
            return null;
        }
        if(trace is not null)return null;
        var staged=new SortedDictionary<int,DynamicBodyState>();long sweeps=0,contacts=0;
        foreach(var s in legacy)
        {
            double inverse=1/s.Definition.ResolveMass(Materials)!.Value;
            var mat=Materials.Require(s.Definition.MaterialId);
            // Keep sustained acceleration separate from impulses: a resting body receives
            // this velocity increment every tick even when its previous velocity was zero.
            var accelerationStep=(s.PendingForce*inverse+new Vector2D(0,gravity*s.Settings.GravityScale))*dt;
            var v=(s.Velocity+s.PendingImpulse*inverse+accelerationStep)*Math.Exp(-mat.LinearDamping*dt);
            v=new(Math.Clamp(v.X,-s.Settings.MaxSpeed,s.Settings.MaxSpeed),Math.Clamp(v.Y,-s.Settings.MaxSpeed,s.Settings.MaxSpeed));
            var box=s.Bounds;double remaining=dt;int iteration=0;bool bouncedOnX=false,bouncedOnY=false;
            // Filter before sweep; one-way semantics for authored platforms will be added with platform coupling.
            var solid=s.Settings.Filter.Mask==BodyCollisionLayer.Terrain&&!_ignored.Has(s.Id)
                ?_terrain:SpatialColliderSet.Wrap(_terrain.Where(c=>Solid(s,c)).ToArray());
            while(remaining>0&&v!=Vector2D.Zero)
            {
                if(++iteration>16) throw new InvalidOperationException("Dynamic terrain contact budget exhausted.");
                var delta=v*remaining;sweeps++;
                var hit=AabbCollisionDetector.SweepFirst(box,delta,solid);
                if(hit is null) { box=box.Translated(delta);break; }
                var h=hit.Value;var target=_byId[h.ColliderId].Bounds;contacts++;
                box=box.Translated(delta*h.TimeOfImpact);
                var n=h.Normal;
                // Snap only the contacting face, exactly to the terrain boundary. Prevent roundoff penetration.
                if(n.X<0) box=new(new(target.Left-box.Width,box.Bottom),new(target.Left,box.Top));
                else if(n.X>0) box=new(new(target.Right,box.Bottom),new(target.Right+box.Width,box.Top));
                else if(n.Y<0) box=new(new(box.Left,target.Bottom-box.Height),new(box.Right,target.Bottom));
                else box=new(new(box.Left,target.Top),new(box.Right,target.Top+box.Height));
                double inward=-(v.X*n.X+v.Y*n.Y);
                if(inward<=0) throw new InvalidOperationException("Non-inward swept contact.");
                var m=Materials.ResolveContact(s.Definition.MaterialId,Surface(h.ColliderId));
                // A material must not bounce from the inward velocity that a resting body
                // acquires solely through this tick's sustained force/gravity. Otherwise
                // the fixed-step integrator can sustain a perpetual micro-bounce at rest.
                // Use the normal component only; tangential movement is not clamped.
                double supportSpeed=Math.Max(0,-(accelerationStep.X*n.X+accelerationStep.Y*n.Y));
                double cutoff=Math.Max(s.Settings.BounceThreshold,supportSpeed);
                // The linear sweep uses the full-tick velocity. Do not let the unelapsed
                // portion of sustained inward acceleration also feed the rebound. Apply
                // this correction at most once per axis, since acceleration is integrated once.
                bool firstOnAxis=n.X!=0?!bouncedOnX:!bouncedOnY;
                if(n.X!=0)bouncedOnX=true;else bouncedOnY=true;
                double unelapsedFraction=Math.Clamp((remaining/dt)*(1-h.TimeOfImpact),0,1);
                double impactSpeed=Math.Max(0,inward-(firstOnAxis?supportSpeed*unelapsedFraction:0));
                double reboundSpeed=impactSpeed<=cutoff?0:impactSpeed*m.Restitution;
                var tangent=new Vector2D(-n.Y,n.X);double vt=v.X*tangent.X+v.Y*tangent.Y;
                double normalImpulse=inward+reboundSpeed;
                double friction=Math.Abs(vt)<=m.StaticFriction*normalImpulse?Math.Abs(vt):Math.Min(Math.Abs(vt),m.DynamicFriction*normalImpulse);
                v=n*reboundSpeed+tangent*(vt-Math.Sign(vt)*friction);
                remaining*=1-h.TimeOfImpact;
            }
            var next=s with {Bounds=box,Velocity=v,PendingForce=default,PendingImpulse=default};
            if(solid.Any(c=>AabbCollisionDetector.Overlaps(box,c.Bounds))) throw new InvalidOperationException("Unresolved dynamic terrain overlap.");
            staged.Add(s.Id.LocalId,AdvanceAngular(next,dt));
        }
        var metrics=new DynamicStepMetrics(checked(Metrics.Steps+1),checked(Metrics.Sweeps+sweeps),checked(Metrics.Contacts+contacts));
        foreach(var body in angular.Bodies)staged.Add(body.Id.LocalId,body);
        long nextPlatformTotal=checked(PlatformContacts+angular.PlatformContacts);
        long nextDestroyedTotal=checked(DestroyedByPlatform+angularDestroyed.Count);
        long nextAngularCharacterImpacts=checked(CharacterBoundaryImpacts+angular.CharacterContacts);
        AngularContacts=nextAngularContacts;LastAngularSubsteps=angular.Substeps;LastAngularVelocityConstraintVisits=angular.VelocityConstraintVisits;LastAngularProjectionPasses=angular.ProjectionPasses;LastMixedContactPoints=angular.MixedContacts;
        _bodies=staged;foreach(int id in angularDestroyed)_ignored.Remove(DynamicId(id));
        PlatformContacts=nextPlatformTotal;DestroyedByPlatform=nextDestroyedTotal;
        LastPlatformDestroyedBodyIds=Array.AsReadOnly(angularDestroyed.OrderBy(id=>id).ToArray());Metrics=metrics;LargestContactIsland=0;CharacterPushes=nextSurfacePushes;CharacterBoundaryImpacts=nextAngularCharacterImpacts;
        LastSurfaceImpulsePushes=appliedSurfacePushes;LastSurfaceImpulseContacts=impulseContacts;FinishStep(start,reused,prepared);
        CommitRestCache(angular,dt,gravity,startTime+dt,(cacheRest||reused)&&angularDestroyed.Count==0&&appliedSurfacePushes==0);
        return null;
    }
    private void FinishStep(long start,bool reused,PreparedShapeStep? prepared)
    {
        _revision++;LastStepReusedShapePrediction=reused;
        if(reused)ReusedShapePredictions++;
        LastStepMilliseconds=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds+(reused?prepared!.Milliseconds:0);
        TotalStepMilliseconds+=LastStepMilliseconds;
    }

}
