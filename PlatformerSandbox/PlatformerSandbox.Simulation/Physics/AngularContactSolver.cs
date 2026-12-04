using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.MovingPlatforms;

namespace PlatformerSandbox.Simulation.Physics;

/// <summary>PB02C opt-in planar contact solver. Bounded adaptive discrete substeps,
/// accumulated normal/friction impulses, and mass-weighted positional projection.
/// Prescribed platforms are opt-in moving infinite-mass boundaries. Rotation-locked boxes can share contacts with rotating bodies; locked boxes may also couple to staged kinematic character boundaries.</summary>
internal static class AngularContactSolver
{
    internal const double PenetrationTolerance=1e-5;
    private const int MaxSubsteps=512, VelocityIterations=16, PositionIterations=64;
    // Small gameplay rest thresholds, independent of angular damping. These are
    // applied only to fully supported, isolated boxes with no queued inputs.
    private const double RestAngle=0.002, RestLinearSpeed=0.02, RestAngularSpeed=0.02;
    internal readonly record struct WarmKey(int A,int B,int TerrainId,Vector2D Normal,Vector2D PointA,Vector2D PointB);
    internal readonly record struct Result(DynamicBodyState[] Bodies,long Contacts,int Substeps,long PlatformContacts=0,long ProjectionPasses=0,long MixedContacts=0,long CharacterContacts=0, PlatformCompression? Compression=null,long VelocityConstraintVisits=0, IReadOnlyDictionary<WarmKey,double>? RestImpulses=null,int WarmStarts=0);
    private sealed class Node
    {
        public readonly DynamicBodyState Input;
        public readonly double InvMass, InvI;
        public Vector2D Center, V;
        public double Angle,W;
        public bool Sleeping,Woke;
        public double RestSeconds;
        // Scratch, reused for every velocity pass within this solve.
        public Node? IslandParent;
        public List<Constraint>? IslandConstraints;
        public bool IslandSolved;
        public Node(DynamicBodyState s,PhysicsMaterialCatalog materials,double dt,double gravity)
        {
            Input=s;InvMass=1/s.Definition.ResolveMass(materials)!.Value;InvI=s.Settings.RotationEnabled?1/s.Inertia(materials):0;
            Center=s.Bounds.Center;Angle=s.Settings.RotationEnabled?s.Angular.Angle:0;
            var material=materials.Require(s.Definition.MaterialId);
            var v=(s.Velocity+s.PendingImpulse*InvMass+(s.PendingForce*InvMass+new Vector2D(0,gravity*s.Settings.GravityScale))*dt)*Math.Exp(-material.LinearDamping*dt);
            V=new(Math.Clamp(v.X,-s.Settings.MaxSpeed,s.Settings.MaxSpeed),Math.Clamp(v.Y,-s.Settings.MaxSpeed,s.Settings.MaxSpeed));
            W=s.Settings.RotationEnabled?AngularMotion.Finite((s.Angular.Velocity+s.Angular.PendingImpulse*InvI+s.Angular.PendingTorque*InvI*dt)*Math.Exp(-s.Settings.AngularDamping*dt)):0;
        }
        private RotatedShape? _shape;
        private double _shapeAngle;
        public RotatedShape Shape
        {
            get
            {
                if(_shape is null||_shape.Center!=Center||(Input.Settings.ShapeKind!=RotatedShapeKind.Circle&&_shapeAngle!=Angle))
                {
                    _shape=Input.ShapeAt(Center,Angle);
                    _shapeAngle=Angle;
                }
                return _shape;
            }
        }
        // Spin affects contact-point velocity, but only boxes change occupied
        // geometry as they spin. A disk's orientation cannot cause tunneling.
        public double RotationTravelSpeed=>Input.Settings.ShapeKind!=RotatedShapeKind.Circle?Math.Abs(W)*Shape.Radius:0;
        public DynamicBodyState Commit()=>Input with {Bounds=Aabb.FromCenterAndHalfExtents(Center,Input.Definition.HalfExtents),Velocity=V,PendingForce=default,PendingImpulse=default,Angular=Input.Settings.RotationEnabled?new AngularMotion(AngularMotion.Normalize(Angle),AngularMotion.Finite(W),0,0):default,Sleeping=Sleeping,RestSeconds=RestSeconds};
    }
    private sealed record Pair(Node A,Node? B,RotatedShape? Terrain,ContactMaterial Material,double Cutoff,MovingPlatformTrajectory? Platform=null,Aabb? CharacterBounds=null,int TerrainId=-1)
    {
        public RotatedShape? PlatformShape { get; private set; }
        public Vector2D PlatformVelocity { get; private set; }
        public double PlatformAngularVelocity { get; private set; }
        public Vector2D BoundaryPointVelocity(Vector2D point)
        {var r=point-Boundary.Center;return PlatformVelocity+new Vector2D(-r.Y,r.X)*PlatformAngularVelocity;}
        public RotatedShape Boundary => PlatformShape??Terrain!;
        public void Sample(RotatedShape shape,Vector2D velocity,double spin,bool updateVelocity)
        {
            PlatformShape=shape;
            if(updateVelocity){PlatformVelocity=velocity;PlatformAngularVelocity=spin;}
        }
        public double StepLimit(double horizon)
        {
            var a=A.Shape;var b=B?.Shape??Boundary;
            var relative=A.V-(B?.V??PlatformVelocity);
            double rotation=A.RotationTravelSpeed+(B?.RotationTravelSpeed??(b.Kind==RotatedShapeKind.Circle?0:Math.Abs(PlatformAngularVelocity)*b.Radius));
            var x=a.Bounds;var y=b.Bounds;
            double speed=Length(relative)+rotation;
            // Fast translation along a long, flat static face cannot cross that
            // face tangentially. Use only normal travel if the entire swept
            // footprint remains strictly inside the face for this horizon.
            // Near an edge, a rotating box, or a moving boundary, retain the
            // original full relative-speed rule. In particular a thin wall
            // approached head-on still forces the small collision step.
            if(B is null&&Platform is null&&CharacterBounds is null&&rotation==0&&
                b.Kind==RotatedShapeKind.Box&&b.Angle==0&&
                (a.Kind==RotatedShapeKind.Circle||a.Kind==RotatedShapeKind.Box&&a.Angle==0))
            {
                double dx=relative.X*horizon,dy=relative.Y*horizon;
                const double margin=RotatedCollision.ContactTolerance;
                if(x.Left+Math.Min(0,dx)>y.Left+margin&&x.Right+Math.Max(0,dx)<y.Right-margin)
                    speed=Math.Abs(relative.Y);
                else if(x.Bottom+Math.Min(0,dy)>y.Bottom+margin&&x.Top+Math.Max(0,dy)<y.Top-margin)
                    speed=Math.Abs(relative.X);
            }
            if(speed==0)return horizon;
            double gap=Math.Max(Math.Max(y.Left-x.Right,x.Left-y.Right),Math.Max(y.Bottom-x.Top,x.Bottom-y.Top));
            // A separating world axis cannot close faster than the relative
            // translation plus the maximum rotation-driven surface travel.
            // Distant pairs therefore cannot constrain this proposed step.
            if(gap>speed*horizon+RotatedCollision.ContactTolerance)return horizon;
            double feature=Math.Min(a.FeatureRadius,b.FeatureRadius);
            return Math.Min(horizon,feature*.1/speed);
        }
        // Contact witnesses depend on geometry, not velocity. Every velocity
        // pass, rest test and crush classifier may revisit this pair. Reuse
        // the exact result until either immutable shape instance changes.
        private RotatedShape? _queriedA,_queriedB;
        private RotatedManifold _cachedManifold;
        public RotatedManifold Query()
        {
            var a=A.Shape;var b=B?.Shape??Boundary;
            if(ReferenceEquals(a,_queriedA)&&ReferenceEquals(b,_queriedB))return _cachedManifold;
            _queriedA=a;_queriedB=b;
            _cachedManifold=BoundsMayTouch(a.Bounds,b.Bounds)?RotatedCollision.Query(a,b):
                new RotatedManifold(default,double.PositiveInfinity,default,default,0);
            return _cachedManifold;
        }
    }
    private static bool BoundsMayTouch(Aabb a,Aabb b)
    {
        const double t=RotatedCollision.ContactTolerance;
        return !(a.Right<b.Left-t||b.Right<a.Left-t||a.Top<b.Bottom-t||b.Top<a.Bottom-t);
    }
    private sealed class Constraint
    {
        public readonly Pair Pair;
        public readonly Vector2D N,T,RA,RB,BoundaryWitness;
        public readonly double NormalMass,TangentMass,Target;
        public double NormalImpulse,TangentImpulse;
        public Constraint(Pair pair,Vector2D n,RotatedContact point)
        {
            Pair=pair;N=n;T=new(-n.Y,n.X);BoundaryWitness=point.PointB;
            // Each body's lever arm is measured to its own surface witness.
            RA=point.PointA-pair.A.Center;RB=pair.B is null?default:point.PointB-pair.B.Center;
            NormalMass=Effective(n);TangentMass=Effective(T);
            double vn=Dot(RelativeVelocity(),n);
            Target=vn < -pair.Cutoff ? -vn*pair.Material.Restitution : 0;
        }
        private double Effective(Vector2D axis)
        {
            double a=AngularMotion.Cross(RA,axis),b=AngularMotion.Cross(RB,axis);
            return 1/(Pair.A.InvMass+a*a*Pair.A.InvI+(Pair.B?.InvMass??0)+b*b*(Pair.B?.InvI??0));
        }
        private Vector2D RelativeVelocity()=>(Pair.B is null?Pair.BoundaryPointVelocity(BoundaryWitness):PointVelocity(Pair.B,RB))-PointVelocity(Pair.A,RA);
        private static Vector2D PointVelocity(Node? node,Vector2D r)=>node is null?default:node.V+new Vector2D(-r.Y,r.X)*node.W;
        private void Apply(Vector2D impulse)
        {
            Pair.A.V-=impulse*Pair.A.InvMass;Pair.A.W-=AngularMotion.Cross(RA,impulse)*Pair.A.InvI;
            if(Pair.B is { } b){b.V+=impulse*b.InvMass;b.W+=AngularMotion.Cross(RB,impulse)*b.InvI;}
        }
        public void WarmStart(double impulse)
        {
            if(impulse<=0||!double.IsFinite(impulse)||Target!=0)return;
            NormalImpulse=impulse;Apply(N*impulse);
        }
        public bool Solve()
        {
            double next=Math.Max(0,NormalImpulse+(Target-Dot(RelativeVelocity(),N))*NormalMass);
            double dn=next-NormalImpulse;
            if(dn!=0)Apply(N*dn);NormalImpulse=next;
            double candidate=TangentImpulse-Dot(RelativeVelocity(),T)*TangentMass;
            double limit=Pair.Material.StaticFriction*NormalImpulse;
            if(Math.Abs(candidate)>limit){double sliding=Pair.Material.DynamicFriction*NormalImpulse;candidate=Math.Clamp(candidate,-sliding,sliding);}
            double dt=candidate-TangentImpulse;
            if(dt!=0)Apply(T*dt);TangentImpulse=candidate;
            return dn!=0||dt!=0;
        }
    }
    // Only movable nodes join islands; a shared floor or platform is an anchor,
    // not a bridge. Keep the original constraint order within each island.
    // Early exit is exact (no epsilon or reduction of the iteration budget).
    private static long SolveIslands(List<Constraint> constraints)
    {
        long visits=0;
        if(constraints.Count==0)return visits;
        if(constraints.Count==1)
        {
            for(int i=0;i<VelocityIterations;i++){visits++;if(!constraints[0].Solve())break;}
            return visits;
        }
        void Reset(Node n){n.IslandParent=n;n.IslandSolved=false;n.IslandConstraints?.Clear();}
        Node Root(Node n)
        {
            var root=n;
            while(!ReferenceEquals(root.IslandParent,root))root=root.IslandParent!;
            while(!ReferenceEquals(n,root)){var next=n.IslandParent!;n.IslandParent=root;n=next;}
            return root;
        }
        foreach(var c in constraints){Reset(c.Pair.A);if(c.Pair.B is { } b)Reset(b);}
        foreach(var c in constraints)
        {
            var a=Root(c.Pair.A);
            if(c.Pair.B is { } b){var root=Root(b);if(!ReferenceEquals(a,root))root.IslandParent=a;}
        }
        foreach(var c in constraints)
        {
            var root=Root(c.Pair.A);
            (root.IslandConstraints??=new()).Add(c);
        }
        // Process roots in first-contact order, not hash table order.
        foreach(var c in constraints)
        {
            var root=Root(c.Pair.A);
            if(root.IslandSolved)continue;
            root.IslandSolved=true;
            var island=root.IslandConstraints!;
            for(int i=0;i<VelocityIterations;i++)
            {
                bool changed=false;
                foreach(var constraint in island){visits++;changed|=constraint.Solve();}
                if(!changed)break;
            }
        }
        return visits;
    }

    // A character has already swept the predicted shapes. Its bounded contact
    // force becomes an impulse at the tick boundary, before committing bodies.
    // Solve the touching rigid-body island at fixed poses: no second positional
    // integration, no changed support endpoints, no next-tick queued force.
    // This is a split impulse pass, not a simultaneous positional motor solve.
    internal static (DynamicBodyState[] Bodies,int Applied,long Contacts,long Visits) ResolveCharacterImpulses(
        DynamicBodyState[] states,IReadOnlyList<SurfaceCharacterPush> pushes,double dt,double time,
        IReadOnlyList<StaticAabbCollider> terrain,PhysicsMaterialCatalog materials,Func<int,string> surface,
        Func<DynamicBodyState,StaticAabbCollider,bool> solid,Func<DynamicBodyState,DynamicBodyState,bool> pairSolid,
        IReadOnlyList<MovingPlatformTrajectory>? platforms)
    {
        var nodes=states.OrderBy(s=>s.Id.LocalId).Select(s=>new Node(s,materials,0,0)).ToArray();
        var byId=nodes.ToDictionary(n=>n.Input.Id.LocalId);
        foreach(var n in nodes){n.V=n.Input.Velocity;n.W=n.Input.Angular.Velocity;}
        var affected=new HashSet<Node>();var queue=new Queue<Node>();int applied=0;
        foreach(var push in pushes)
        {
            // Destruction may have removed a previously contacted body.
            if(!byId.TryGetValue(push.BodyId,out var n)||!DynamicBodyWorld.CharacterSolid(n.Input)||push.Force==Vector2D.Zero)continue;
            var impulse=push.Force*dt;
            n.V+=impulse*n.InvMass;
            n.W=AngularMotion.Finite(n.W+AngularMotion.Cross(push.Point-n.Center,impulse)*n.InvI);
            if(affected.Add(n))queue.Enqueue(n);
            applied++;
        }
        if(applied==0)return (states,0,0,0);
        foreach(var n in affected)
            n.V=new(Math.Clamp(n.V.X,-n.Input.Settings.MaxSpeed,n.Input.Settings.MaxSpeed),Math.Clamp(n.V.Y,-n.Input.Settings.MaxSpeed,n.Input.Settings.MaxSpeed));
        var pairs=new List<Pair>();var tested=new HashSet<(int,int)>();
        while(queue.Count>0)
        {
            var n=queue.Dequeue();
            foreach(var other in nodes)
            {
                if(ReferenceEquals(n,other))continue;
                var a=n.Input.Id.LocalId<other.Input.Id.LocalId?n:other;
                var b=ReferenceEquals(a,n)?other:n;
                if(!tested.Add((a.Input.Id.LocalId,b.Input.Id.LocalId))||!BoundsMayTouch(a.Shape.Bounds,b.Shape.Bounds)||!pairSolid(a.Input,b.Input))continue;
                var pair=new Pair(a,b,null,materials.ResolveContact(a.Input.Definition.MaterialId,b.Input.Definition.MaterialId),double.PositiveInfinity);
                if(!pair.Query().Touching)continue;
                pairs.Add(pair);
                if(affected.Add(other))queue.Enqueue(other);
            }
        }
        // Static and prescribed boundaries remain immutable anchors. Suppress
        // restitution: this pass resolves sustained pushing, not new impacts.
        var fixedShapes=terrain.OrderBy(c=>c.Id).Select(c=>(Collider:c,Shape:c.CollisionShape??RotatedShape.FromAabb(c.Bounds))).ToArray();
        var moving=(platforms??Array.Empty<MovingPlatformTrajectory>()).OrderBy(p=>p.Id).Select(p=>(Path:p,Sample:p.Evaluate(time))).ToArray();
        var constraints=new List<Constraint>();
        void Add(Pair pair)
        {
            var m=pair.Query();for(int i=0;i<m.Count;i++)constraints.Add(new(pair,m.Normal,m.Contact(i)));
        }
        // Match the normal angular solver's stable ordering: terrain,
        // prescribed platforms, then increasing dynamic pair ID.
        var byFirst=pairs.ToLookup(p=>p.A);
        foreach(var n in nodes.Where(affected.Contains))
        {
            foreach(var c in fixedShapes)if(BoundsMayTouch(n.Shape.Bounds,c.Shape.Bounds)&&solid(n.Input,c.Collider))
                Add(new(n,null,c.Shape,materials.ResolveContact(n.Input.Definition.MaterialId,surface(c.Collider.Id)),double.PositiveInfinity));
            if(DynamicBodyWorld.PlatformSolid(n.Input))foreach(var p in moving)
            {
                var shape=p.Sample.CollisionShape??RotatedShape.FromAabb(p.Sample.Bounds);
                if(!BoundsMayTouch(n.Shape.Bounds,shape.Bounds))continue;
                var pair=new Pair(n,null,null,materials.ResolveContact(n.Input.Definition.MaterialId,"Default"),double.PositiveInfinity,p.Path);
                pair.Sample(shape,p.Sample.Velocity,p.Sample.AngularVelocity,true);
                Add(pair);
            }
            foreach(var pair in byFirst[n].OrderBy(p=>p.B!.Input.Id.LocalId))Add(pair);
        }
        long visits=SolveIslands(constraints);
        var result=nodes.Select(n=>affected.Contains(n)?n.Input with
        {Velocity=n.V,Angular=n.Input.Angular with {Velocity=AngularMotion.Finite(n.W)},Sleeping=false,RestSeconds=0}:n.Input).ToArray();
        return (result,applied,constraints.Count,visits);
    }
    private static double Dot(Vector2D a,Vector2D b)=>a.X*b.X+a.Y*b.Y;
    private static double Length(Vector2D v)=>Math.Sqrt(Dot(v,v));
    internal static Result Advance(IEnumerable<DynamicBodyState> states,IReadOnlyList<StaticAabbCollider> terrain,
        PhysicsMaterialCatalog materials,Func<int,string> surface,Func<DynamicBodyState,StaticAabbCollider,bool> solid,
        Func<DynamicBodyState,DynamicBodyState,bool> pairSolid,double dt,double gravity,IReadOnlyList<MovingPlatformTrajectory>? platforms=null,double startTime=0,
        IReadOnlyList<PhysicalBodySnapshot>? characters=null,IReadOnlySet<PhysicalBodyPair>? riderPairs=null,
        Dictionary<int,List<(double Time,Aabb Bounds)>>? trace=null,Dictionary<int,List<MovingPlatformSample>>? shapeTrace=null,
        IReadOnlyDictionary<WarmKey,double>? restImpulses=null,bool cacheRestImpulses=false)
    {
        var nodes=states.OrderBy(s=>s.Id.LocalId).Select(s=>new Node(s,materials,dt,gravity)).ToArray();
        if(nodes.Length==0)return new(Array.Empty<DynamicBodyState>(),0,0);
        var pairs=new List<Pair>();
        var sortedTerrain=terrain.OrderBy(c=>c.Id).Select(c=>(Collider:c,Shape:c.CollisionShape??RotatedShape.FromAabb(c.Bounds))).ToArray();
        var sortedPlatforms=platforms?.OrderBy(p=>p.Id).ToArray()??Array.Empty<MovingPlatformTrajectory>();
        double Cutoff(Node n)=>Math.Max(n.Input.Settings.BounceThreshold,Length(n.Input.PendingForce*n.InvMass+new Vector2D(0,gravity*n.Input.Settings.GravityScale))*dt);
        for(int i=0;i<nodes.Length;i++)
        {
            var a=nodes[i];
            foreach(var c in sortedTerrain)if(solid(a.Input,c.Collider))
                pairs.Add(new(a,null,c.Shape,materials.ResolveContact(a.Input.Definition.MaterialId,surface(c.Collider.Id)),Cutoff(a),TerrainId:c.Collider.Id));
            if(DynamicBodyWorld.PlatformSolid(a.Input))
                foreach(var path in sortedPlatforms)
                    pairs.Add(new(a,null,null,materials.ResolveContact(a.Input.Definition.MaterialId,"Default"),Cutoff(a),path));
            if(DynamicBodyWorld.CharacterSolid(a.Input)&&characters is not null)
                foreach(var character in characters.OrderBy(c=>c.Id.LocalId))
                    if(!(riderPairs?.Contains(new PhysicalBodyPair(a.Input.Id,character.Id))??false))
                        // Match legacy staged character semantics: no bounce or tangential drag.
                        pairs.Add(new(a,null,RotatedShape.FromAabb(character.Bounds),new ContactMaterial(0,0,0),0,CharacterBounds:character.Bounds));
            for(int j=i+1;j<nodes.Length;j++)if(pairSolid(a.Input,nodes[j].Input))
            {
                var b=nodes[j];pairs.Add(new(a,b,null,materials.ResolveContact(a.Input.Definition.MaterialId,b.Input.Definition.MaterialId),Math.Max(Cutoff(a),Cutoff(b))));
            }
        }
        var moving=pairs.Where(p=>p.Platform is not null).GroupBy(p=>p.Platform!).Select(g=>(Path:g.Key,Pairs:g.ToArray())).ToArray();
        void SamplePlatforms(double time,bool updateVelocity)
        {
            foreach(var group in moving)
            {
                var sample=group.Path.Evaluate(time);var shape=sample.CollisionShape??RotatedShape.FromAabb(sample.Bounds);
                foreach(var p in group.Pairs)p.Sample(shape,sample.Velocity,sample.AngularVelocity,updateVelocity);
            }
        }
        SamplePlatforms(startTime,true);
        foreach(var pair in pairs)if(pair.Query().Separation < -PenetrationTolerance||
            (pair.CharacterBounds is { } characterBox&&!pair.A.Input.Settings.RotationEnabled&&AabbCollisionDetector.Overlaps(pair.A.Input.Bounds,characterBox)))
            throw new InvalidOperationException("Initial angular body penetration.");
        void Record(double at)
        {
            if(trace is null&&shapeTrace is null)return;
            foreach(var node in nodes)
            {
                if(shapeTrace is not null&&shapeTrace.TryGetValue(node.Input.Id.LocalId,out var shapePoints))
                {
                    var state=at==startTime?node.Input:node.Commit();var shape=state.Shape;
                    var sample=new MovingPlatformSample(node.Input.Id.LocalId,shape.Bounds,state.Velocity,at){CollisionShape=shape,AngularVelocity=state.Angular.Velocity};
                    if(shapePoints.Count>0&&shapePoints[^1].TimeSeconds==at)shapePoints[^1]=sample;else shapePoints.Add(sample);
                }
                if(trace is null||!trace.TryGetValue(node.Input.Id.LocalId,out var points))continue;
                var box=at==startTime?node.Input.Bounds:node.Commit().Bounds;
                if(points.Count>0&&points[^1].Time==at)points[^1]=(at,box);
                else points.Add((at,box));
            }
        }
        Record(startTime);
        // Keep incident pairs in deterministic construction order. Rest stabilization
        // must never bypass another active contact or the final penetration validator.
        var incident=nodes.ToDictionary(n=>n,n=>new List<Pair>());
        foreach(var pair in pairs)
        {
            incident[pair.A].Add(pair);
            if(pair.B is { } b)incident[b].Add(pair);
        }
        bool StableFloor(Node n)
        {
            // Deliberately limited to isolated, fully supported bodies on a fixed horizontal box.
            // Stacks, slopes and moving supports remain active; a sleep flag never removes collision geometry.
            if(!n.Input.Settings.AllowSleep||gravity*n.Input.Settings.GravityScale>=0||
                n.Input.PendingForce!=default||n.Input.PendingImpulse!=default||n.Input.Angular.PendingTorque!=0||n.Input.Angular.PendingImpulse!=0)return false;
            Pair? floor=null;
            foreach(var pair in incident[n])
            {
                var m=pair.Query();if(!m.Touching)continue;
                if(pair.B is not null||pair.Platform is not null||pair.CharacterBounds is not null||pair.Terrain!.Kind!=RotatedShapeKind.Box||pair.Terrain.Angle!=0||m.Normal.Y>-.999999||Math.Abs(m.Normal.X)>.001||floor is not null)return false;
                floor=pair;
            }
            if(floor is null)return false;
            if(n.Shape.Kind==RotatedShapeKind.Polygon||n.Shape.Kind==RotatedShapeKind.Box&&Math.Abs(AngularMotion.Normalize(n.Angle-Math.Round(n.Angle/(Math.PI/2))*(Math.PI/2)))>1e-9)return false;
            var b=n.Shape.Bounds;var support=floor.Terrain!.Bounds;
            return b.Left>=support.Left&&b.Right<=support.Right&&Math.Abs(b.Bottom-support.Top)<=RotatedCollision.ContactTolerance;
        }
        // Conservative contact islands: flat rotation-enabled boxes and convex
        // polygons can participate when their actual bottom face and the
        // support's actual top face cover the entire footprint. Disks can
        // rest on such faces but cannot support another sleeping body.
        // Tilted, side-loaded, overhanging and moving-supported islands stay active.
        bool FullFace(RotatedShape shape,bool top)
        {
            if(shape.Kind==RotatedShapeKind.Circle)return !top;
            double y=top?shape.Bounds.Top:shape.Bounds.Bottom;
            double lo=double.PositiveInfinity,hi=double.NegativeInfinity;
            for(int i=0;i<shape.VertexCount;i++)
            {
                var v=shape.Vertex(i);
                if(Math.Abs(v.Y-y)>RotatedCollision.ContactTolerance)continue;
                lo=Math.Min(lo,v.X);hi=Math.Max(hi,v.X);
            }
            return lo<=shape.Bounds.Left+RotatedCollision.ContactTolerance&&hi>=shape.Bounds.Right-RotatedCollision.ContactTolerance;
        }
        List<Node[]> RestGroups()
        {
            var groups=new List<Node[]>();var visited=new HashSet<Node>();
            foreach(var seed in nodes)
            {
                if(!visited.Add(seed))continue;
                var group=new List<Node>{seed};
                for(int i=0;i<group.Count;i++)foreach(var pair in incident[group[i]])
                {
                    if(pair.B is null||!pair.Query().Touching)continue;
                    var other=ReferenceEquals(pair.A,group[i])?pair.B:pair.A;
                    if(visited.Add(other))group.Add(other);
                }
                if(group.Count==1&&StableFloor(seed)){groups.Add(group.ToArray());continue;}
                if(group.Any(n=>!n.Input.Settings.AllowSleep||!FullFace(n.Shape,false)||gravity*n.Input.Settings.GravityScale>=0||
                    n.Input.PendingForce!=default||n.Input.PendingImpulse!=default||
                    n.Input.Angular.PendingTorque!=0||n.Input.Angular.PendingImpulse!=0))continue;
                var supported=new HashSet<Node>();bool valid=true;
                foreach(var n in group.OrderBy(n=>n.Shape.Bounds.Bottom).ThenBy(n=>n.Input.Id.LocalId))
                {
                    bool hasSupport=false;
                    foreach(var pair in incident[n])
                    {
                        var m=pair.Query();if(!m.Touching)continue;
                        var isA=ReferenceEquals(pair.A,n);var normal=isA?m.Normal:-m.Normal;
                        if(Math.Abs(normal.Y)<.999999||pair.Platform is not null||pair.CharacterBounds is not null)
                        {valid=false;break;}
                        if(normal.Y>0)
                        {
                            if(pair.B is null){valid=false;break;}
                            continue; // Supported neighbor above this node.
                        }
                        var lower=isA?pair.B:pair.A;
                        var support=lower?.Shape??pair.Terrain!;
                        var upper=n.Shape.Bounds;var bottom=support.Bounds;
                        if(FullFace(support,true)&&
                            (lower is null||supported.Contains(lower))&&
                            upper.Left>=bottom.Left&&upper.Right<=bottom.Right&&
                            Math.Abs(upper.Bottom-bottom.Top)<=RotatedCollision.ContactTolerance)
                            hasSupport=true;
                    }
                    if(!valid||!hasSupport){valid=false;break;}supported.Add(n);
                }
                if(valid)groups.Add(group.ToArray());
            }
            return groups;
        }
        var sleepingAtStart=new HashSet<Node>();
        if(nodes.Any(n=>n.Input.Sleeping))foreach(var group in RestGroups())
        {
            if(!group.All(n=>n.Input.Sleeping&&n.Input.Velocity==default&&n.Input.Angular.Velocity==0))continue;
            foreach(var n in group){n.Sleeping=true;n.RestSeconds=n.Input.RestSeconds;n.V=default;n.W=0;sleepingAtStart.Add(n);}
        }
        foreach(var n in nodes)if(n.Input.Sleeping&&!sleepingAtStart.Contains(n))n.Woke=true;
        void Wake(Node n){if(n.Sleeping){n.Sleeping=false;n.Woke=true;n.RestSeconds=0;}}
        void StabilizeFlatRest()
        {
            foreach(var n in nodes)
            {
                var input=n.Input;
                if(n.Sleeping||!input.Settings.RotationEnabled||input.Settings.ShapeKind!=RotatedShapeKind.Box||gravity*input.Settings.GravityScale>=0||
                    input.PendingForce!=default||input.PendingImpulse!=default||
                    input.Angular.PendingTorque!=0||input.Angular.PendingImpulse!=0||
                    Length(n.V)>RestLinearSpeed||Math.Abs(n.W)>RestAngularSpeed||
                    Math.Abs(n.W)*n.Shape.Radius>RestLinearSpeed)continue;
                double flat=AngularMotion.Normalize(Math.Round(n.Angle/(Math.PI/2))*(Math.PI/2));
                if(Math.Abs(AngularMotion.Normalize(n.Angle-flat))>RestAngle)continue;
                // Require actual contact with one horizontal static support. A wall,
                // ledge, stack, or another body in contact remains a solver problem.
                Pair? floor=null;bool otherContact=false;
                foreach(var pair in incident[n])
                {
                    var m=pair.Query();if(!m.Touching)continue;
                    if(pair.B is null&&pair.Platform is null&&pair.Terrain!.Kind==RotatedShapeKind.Box&&pair.Terrain.Angle==0&&pair.CharacterBounds is null&&m.Normal.Y < -0.999999&&Math.Abs(m.Normal.X)<0.001&&
                        pair.Material.StaticFriction>0&&pair.Material.DynamicFriction>0&&floor is null)
                        floor=pair;
                    else {otherContact=true;break;}
                }
                if(otherContact||floor is null)continue;
                var top=floor.Terrain!.Bounds;
                var flatShape=RotatedShape.Box(n.Center,input.Definition.HalfExtents,flat);
                var envelope=flatShape.Bounds;
                // Both the existing and snapped shapes must have their entire footprint
                // above the support: do not suppress tipping off an edge.
                var current=n.Shape.Bounds;
                if(Math.Min(current.Left,envelope.Left)<top.Left||Math.Max(current.Right,envelope.Right)>top.Right)continue;
                double dy=top.Top-envelope.Bottom;
                if(Math.Abs(dy)>n.Shape.Radius*RestAngle+PenetrationTolerance)continue;
                // Build the same world-space resting height every tick (rather than
                // accumulating roundoff through incremental center translations).
                var half=input.Definition.HalfExtents;
                double height=Math.Abs(Math.Sin(flat))*half.X+Math.Abs(Math.Cos(flat))*half.Y;
                var candidate=RotatedShape.Box(new Vector2D(n.Center.X,top.Top+height),half,flat);
                if(RotatedCollision.Query(candidate,floor.Terrain!).Separation < -RotatedCollision.ContactTolerance)continue;
                bool safe=true;
                foreach(var pair in incident[n])
                {
                    if(ReferenceEquals(pair,floor))continue;
                    var other=ReferenceEquals(pair.A,n)?pair.B?.Shape??pair.Boundary:pair.A.Shape;
                    if(RotatedCollision.Query(candidate,other).Touching){safe=false;break;}
                }
                if(!safe)continue;
                // Canonicalize a genuine resting pose, not its rendered representation.
                // No persistent sleep flag: new inputs/contacts can move it immediately.
                n.Center=candidate.Center;n.Angle=flat;n.V=default;n.W=0;
            }
        }
        long contacts=0,platformContacts=0,projectionPasses=0,mixedContacts=0,characterContacts=0,velocityVisits=0;
        var beforeProjection=new Vector2D[nodes.Length];
        var nextRestImpulses=cacheRestImpulses?new Dictionary<WarmKey,double>():null;
        int warmStarts=0;
        bool firstVelocityPass=true;
        bool RestSeedEligible(Node n)=>!n.Sleeping&&!n.Input.Settings.RotationEnabled&&n.Input.Velocity==default&&
            n.Input.PendingForce==default&&n.Input.PendingImpulse==default;
        void SolveVelocity()
        {
            // Wake at first contact with an active dynamic body or a prescribed platform.
            // Propagate to adjacent sleeping contacts before building any constraints.
            bool changed;
            do
            {
                changed=false;
                foreach(var p in pairs)
                {
                    if(!p.A.Sleeping&&!(p.B?.Sleeping??false))continue;
                    if(!p.Query().Touching)continue;
                    if(p.A.Sleeping&&(p.B is {Sleeping:false}||p.Platform is not null||p.CharacterBounds is not null)){Wake(p.A);changed=true;}
                    if(p.B is {Sleeping:true} other&&!p.A.Sleeping){Wake(other);changed=true;}
                }
            }while(changed);
            var constraints=new List<Constraint>();
            // Cache only the initial, non-bouncing, stationary locked-box normal
            // constraints. Exact world witnesses and stable typed IDs are required.
            // Moving boundaries, impacts and rotation are deliberately excluded.
            var seeds=firstVelocityPass&&nextRestImpulses is not null?new List<(WarmKey Key,Constraint Contact)>():null;
            HashSet<Node>? eligible=null;
            if(seeds is not null)
            {
                eligible=nodes.Where(RestSeedEligible).ToHashSet();
                // A moving/character boundary or an active neighbor invalidates
                // seeds for the entire touching island, but not distant islands.
                bool removed;
                do
                {
                    removed=false;
                    foreach(var pair in pairs)
                    {
                        bool a=eligible.Contains(pair.A),b=pair.B is { } other&&eligible.Contains(other);
                        if(!a&&!b||!pair.Query().Touching)continue;
                        if(pair.Platform is not null||pair.CharacterBounds is not null||pair.B is not null&&a!=b)
                        {
                            removed|=eligible.Remove(pair.A);
                            if(pair.B is { } neighbor)removed|=eligible.Remove(neighbor);
                        }
                    }
                }while(removed&&eligible.Count>0);
            }
            foreach(var pair in pairs)
            {
                if(pair.A.Sleeping&&(pair.B?.Sleeping??(pair.Platform is null&&pair.CharacterBounds is null)))continue;
                var m=pair.Query();for(int i=0;i<m.Count;i++)
                {
                    var point=m.Contact(i);var c=new Constraint(pair,m.Normal,point);constraints.Add(c);
                    if(seeds is null||c.Target!=0||pair.Platform is not null||pair.CharacterBounds is not null||
                        !eligible!.Contains(pair.A)||(pair.B is { } other&&!eligible!.Contains(other))||
                        (pair.B is null&&pair.TerrainId<0)||Math.Abs(m.Normal.Y)<.999999)continue;
                    var key=new WarmKey(pair.A.Input.Id.LocalId,pair.B?.Input.Id.LocalId??-1,pair.TerrainId,m.Normal,point.PointA,point.PointB);
                    seeds.Add((key,c));
                }
                if(pair.Platform is not null)platformContacts=checked(platformContacts+m.Count);
                if(pair.CharacterBounds is not null)characterContacts=checked(characterContacts+m.Count);
                if(pair.B is { } b&&pair.A.Input.Settings.RotationEnabled!=b.Input.Settings.RotationEnabled)
                    mixedContacts=checked(mixedContacts+m.Count);
            }
            // Build every constraint before applying any seed so restitution
            // targets are calculated from unmodified incoming velocities.
            if(seeds is not null&&restImpulses is not null)foreach(var seed in seeds)
                if(restImpulses.TryGetValue(seed.Key,out double impulse)&&impulse>0)
                {seed.Contact.WarmStart(impulse);warmStarts++;}
            contacts=checked(contacts+constraints.Count);
            velocityVisits=checked(velocityVisits+SolveIslands(constraints));
            if(seeds is not null)foreach(var seed in seeds)
                if(seed.Contact.NormalImpulse>0)nextRestImpulses![seed.Key]=seed.Contact.NormalImpulse;
            firstVelocityPass=false;
        }
        PlatformCompression? Project()
        {
            for(int iteration=0;iteration<PositionIterations;iteration++)
            {
                projectionPasses++;
                for(int i=0;i<nodes.Length;i++)beforeProjection[i]=nodes[i].Center;
                bool moved=false;
                foreach(var pair in pairs)
                {
                    var m=pair.Query();
                    if(pair.CharacterBounds is { } boundary&&!pair.A.Input.Settings.RotationEnabled)
                    {
                        var aBox=pair.A.Commit().Bounds;
                        if(!AabbCollisionDetector.Overlaps(aBox,boundary))continue;
                        var half=pair.A.Input.Definition.HalfExtents;
                        // Exact AABB face correction for the locked-box motor adapter.
                        // Round outward only if reconstructing the box still overlaps.
                        double left=aBox.Right-boundary.Left,right=boundary.Right-aBox.Left;
                        double down=aBox.Top-boundary.Bottom,up=boundary.Top-aBox.Bottom;
                        double least=Math.Min(Math.Min(left,right),Math.Min(down,up));
                        var center=pair.A.Center;
                        bool x=least==left||least==right,negative=least==left||(!x&&least==down);
                        double coordinate=x?(negative?boundary.Left-half.X:boundary.Right+half.X):
                            (negative?boundary.Bottom-half.Y:boundary.Top+half.Y);
                        pair.A.Center=x?new Vector2D(coordinate,center.Y):new Vector2D(center.X,coordinate);
                        if(AabbCollisionDetector.Overlaps(pair.A.Commit().Bounds,boundary))
                        {
                            coordinate=negative?Math.BitDecrement(coordinate):Math.BitIncrement(coordinate);
                            pair.A.Center=x?new Vector2D(coordinate,center.Y):new Vector2D(center.X,coordinate);
                        }
                        moved=true;continue;
                    }
                    if(m.Separation>=-RotatedCollision.ContactTolerance)continue;
                    double a=pair.A.InvMass,b=pair.B?.InvMass??0;
                    var correction=m.Normal*(-m.Separation/(a+b));
                    pair.A.Center-=correction*a;if(pair.B is { } other)other.Center+=correction*b;
                    moved=true;
                }
                if(!moved)return null;
                // A full pass is a deterministic function of positions (angles and
                // boundary poses are fixed). If every center is identical, repeating
                // the pass cannot resolve anything. Run the SAME unresolved-contact
                // classifier now, rather than wasting the rest of the 64 passes.
                bool identical=true;
                for(int i=0;i<nodes.Length;i++)if(nodes[i].Center!=beforeProjection[i]){identical=false;break;}
                if(identical)break;
            }
            var unresolved=pairs.Where(p=>p.Query().Separation < -PenetrationTolerance||
                (p.CharacterBounds is { } cb&&!p.A.Input.Settings.RotationEnabled&&AabbCollisionDetector.Overlaps(p.A.Commit().Bounds,cb))).ToArray();
            if(unresolved.Length==0)return null;
            // Only classify an unresolved connected island when a prescribed boundary
            // is closing into it and another boundary anchors the island. Otherwise
            // retain the strict numerical fault (no generic exception swallowing).
            foreach(var seed in unresolved)
            {
                var island=new HashSet<Node>{seed.A};if(seed.B is { } sb)island.Add(sb);
                var active=pairs.Where(p=>p.Query().Separation<=PenetrationTolerance).ToArray();
                bool changed;
                do {changed=false;foreach(var p in active)if(p.B is { } b&&(island.Contains(p.A)||island.Contains(b))) {changed|=island.Add(p.A);changed|=island.Add(b);}}while(changed);
                var boundaries=active.Where(p=>p.B is null&&island.Contains(p.A)).ToArray();
                var closing=boundaries.Where(p=>{
                    if(p.Platform is null)return false;
                    var m=p.Query();
                    return m.Count>0?Enumerable.Range(0,m.Count).Any(i=>Dot(p.BoundaryPointVelocity(m.Contact(i).PointB),m.Normal)<-1e-9):Dot(p.BoundaryPointVelocity(p.A.Center),m.Normal)<-1e-9;
                }).ToArray();
                // Opposing boundary normals are required, not merely any nearby floor.
                var blocked=closing.Where(p=>boundaries.Any(q=>!ReferenceEquals(p,q)&&q.Platform?.Id!=p.Platform!.Id&&Dot(p.Query().Normal,q.Query().Normal)<-.5)).Select(p=>p.Platform!.Id).Distinct().OrderBy(id=>id).ToArray();
                if(blocked.Length>0)return new PlatformCompression(blocked,island.Select(n=>n.Input.Id.LocalId).OrderBy(id=>id).ToArray());
            }
            throw new InvalidOperationException("Angular positional contact budget exhausted; tick not committed.");
        }
        double remaining=dt;int steps=0;
        while(remaining>0)
        {
            if(++steps>MaxSubsteps)throw new InvalidOperationException("Angular substep budget exhausted; tick not committed.");
            double now=startTime+(dt-remaining);
            SamplePlatforms(now,true);
            SolveVelocity();StabilizeFlatRest();
            // Preserve the 240 Hz maximum step and the 10% feature-travel rule,
            // but use each potentially interacting pair's relative geometry speed
            // and feature size instead of an unrelated global minimum/maximum.
            // Still adaptive discrete detection, NOT certified rotational CCD.
            double h=Math.Min(remaining,1d/240);
            foreach(var group in moving)h=Math.Min(h,group.Path.TimeUntilNextTurn(now));
            // Keep the existing bounded integration contract for solid spinning
            // boxes even in an otherwise empty scene (transactional budget fault).
            foreach(var n in nodes)
                if(n.RotationTravelSpeed>0)
                    h=Math.Min(h,n.Shape.FeatureRadius*.1/n.RotationTravelSpeed);
            foreach(var pair in pairs)h=pair.StepLimit(h);
            // Absorb only a representational tick-end remainder. Otherwise a
            // four-way 60 Hz split can publish a final ~3e-18 s support segment.
            double tickEnd=startTime+dt;
            double timeRounding=Math.Min(1e-10,8*(Math.BitIncrement(tickEnd)-tickEnd));
            if(h>0&&remaining-h<=Math.Max(timeRounding,8*(Math.BitIncrement(remaining)-remaining)))h=remaining;
            if(!double.IsFinite(h)||h<=0||remaining-h==remaining)throw new InvalidOperationException("Angular substep cannot advance time.");
            foreach(var n in nodes){n.Center+=n.V*h;n.Angle=AngularMotion.Normalize(n.Angle+n.W*h);}
            SamplePlatforms(h==remaining?startTime+dt:now+h,false);
            // Capture impact witnesses before projection changes the contact geometry.
            SolveVelocity();
            if(Project() is { } compression)
                return new(Array.Empty<DynamicBodyState>(),0,0,Compression:compression);
            StabilizeFlatRest();
            Record(h==remaining?startTime+dt:now+h);
            remaining=h==remaining?0:remaining-h;
        }
        // Sleep as a group only after a shared, uninterrupted settling window.
        // Small residual speeds are accepted for locked stacks, but not for
        // isolated bodies (preserve existing single-body behavior).
        var resting=new HashSet<Node>();
        if(nodes.Any(n=>n.Input.Settings.AllowSleep))foreach(var group in RestGroups())
        {
            if(!group.All(n=>!n.Woke&&(group.Length==1?n.W==0&&n.V==default:
                Length(n.V)<=RestLinearSpeed&&Math.Abs(n.W)<=RestAngularSpeed&&Math.Abs(n.W)*n.Shape.Radius<=RestLinearSpeed)))continue;
            double seconds=Math.Min(.5,group.Min(n=>n.Input.RestSeconds)+dt);
            bool sleep=seconds>=.5-1e-12;
            foreach(var n in group){resting.Add(n);n.RestSeconds=seconds;n.Sleeping=sleep;if(sleep){n.V=default;n.W=0;}}
        }
        foreach(var n in nodes)if(!resting.Contains(n)){n.RestSeconds=0;n.Sleeping=false;}
        var result=nodes.Select(n=>n.Commit()).ToArray();
        // Validate reconstructed committed geometry as well as solver-local centers.
        var byId=result.ToDictionary(b=>b.Id.LocalId,b=>b.Shape);
        foreach(var pair in pairs)
        {
            var a=byId[pair.A.Input.Id.LocalId];var b=pair.B is { } other?byId[other.Input.Id.LocalId]:pair.Boundary;
            var x=a.Bounds;var y=b.Bounds;
            if(x.Right<y.Left||y.Right<x.Left||x.Top<y.Bottom||y.Top<x.Bottom)continue;
            if(RotatedCollision.Query(a,b).Separation < -PenetrationTolerance)throw new InvalidOperationException("Unresolved angular endpoint penetration; tick not committed.");
        }
        return new(result,contacts,steps,platformContacts,projectionPasses,mixedContacts,characterContacts,VelocityConstraintVisits:velocityVisits,RestImpulses:nextRestImpulses,WarmStarts:warmStarts);
    }
}
