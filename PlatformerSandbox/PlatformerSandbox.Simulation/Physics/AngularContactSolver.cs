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
    internal readonly record struct Result(DynamicBodyState[] Bodies,long Contacts,int Substeps,long PlatformContacts=0,long ProjectionPasses=0,long MixedContacts=0,long CharacterContacts=0, PlatformCompression? Compression=null);
    private sealed class Node
    {
        public readonly DynamicBodyState Input;
        public readonly double InvMass, InvI;
        public Vector2D Center, V;
        public double Angle,W;
        public bool Sleeping,Woke;
        public double RestSeconds;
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
    private sealed record Pair(Node A,Node? B,RotatedShape? Terrain,ContactMaterial Material,double Cutoff,MovingPlatformTrajectory? Platform=null,Aabb? CharacterBounds=null)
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
            double speed=Length(A.V-(B?.V??PlatformVelocity))+A.RotationTravelSpeed+(B?.RotationTravelSpeed??(b.Kind==RotatedShapeKind.Circle?0:Math.Abs(PlatformAngularVelocity)*b.Radius));
            if(speed==0)return horizon;
            var x=a.Bounds;var y=b.Bounds;
            double gap=Math.Max(Math.Max(y.Left-x.Right,x.Left-y.Right),Math.Max(y.Bottom-x.Top,x.Bottom-y.Top));
            // A separating world axis cannot close faster than the relative
            // translation plus the maximum rotation-driven surface travel.
            // Distant pairs therefore cannot constrain this proposed step.
            if(gap>speed*horizon+RotatedCollision.ContactTolerance)return horizon;
            double feature=Math.Min(a.FeatureRadius,b.FeatureRadius);
            return Math.Min(horizon,feature*.1/speed);
        }
        public RotatedManifold Query()
        {
            var a=A.Shape;var b=B?.Shape??Boundary;var x=a.Bounds;var y=b.Bounds;
            const double t=RotatedCollision.ContactTolerance;
            if(x.Right<y.Left-t||y.Right<x.Left-t||x.Top<y.Bottom-t||y.Top<x.Bottom-t)return new RotatedManifold(default,double.PositiveInfinity,default,default,0);
            return RotatedCollision.Query(a,b);
        }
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
        public void Solve()
        {
            double next=Math.Max(0,NormalImpulse+(Target-Dot(RelativeVelocity(),N))*NormalMass);
            Apply(N*(next-NormalImpulse));NormalImpulse=next;
            double candidate=TangentImpulse-Dot(RelativeVelocity(),T)*TangentMass;
            double limit=Pair.Material.StaticFriction*NormalImpulse;
            if(Math.Abs(candidate)>limit){double sliding=Pair.Material.DynamicFriction*NormalImpulse;candidate=Math.Clamp(candidate,-sliding,sliding);}
            Apply(T*(candidate-TangentImpulse));TangentImpulse=candidate;
        }
    }
    private static double Dot(Vector2D a,Vector2D b)=>a.X*b.X+a.Y*b.Y;
    private static double Length(Vector2D v)=>Math.Sqrt(Dot(v,v));
    internal static Result Advance(IEnumerable<DynamicBodyState> states,IReadOnlyList<StaticAabbCollider> terrain,
        PhysicsMaterialCatalog materials,Func<int,string> surface,Func<DynamicBodyState,StaticAabbCollider,bool> solid,
        Func<DynamicBodyState,DynamicBodyState,bool> pairSolid,double dt,double gravity,IReadOnlyList<MovingPlatformTrajectory>? platforms=null,double startTime=0,
        IReadOnlyList<PhysicalBodySnapshot>? characters=null,IReadOnlySet<PhysicalBodyPair>? riderPairs=null,
        Dictionary<int,List<(double Time,Aabb Bounds)>>? trace=null,Dictionary<int,List<MovingPlatformSample>>? shapeTrace=null)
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
                pairs.Add(new(a,null,c.Shape,materials.ResolveContact(a.Input.Definition.MaterialId,surface(c.Collider.Id)),Cutoff(a)));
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
        foreach(var n in nodes)
        {
            if(n.Input.Sleeping&&n.Input.Velocity==default&&n.Input.Angular.Velocity==0&&StableFloor(n))
            {n.Sleeping=true;n.RestSeconds=n.Input.RestSeconds;n.V=default;n.W=0;}
            else if(n.Input.Sleeping)n.Woke=true;
        }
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
        long contacts=0,platformContacts=0,projectionPasses=0,mixedContacts=0,characterContacts=0;
        var beforeProjection=new Vector2D[nodes.Length];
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
            foreach(var pair in pairs)
            {
                if(pair.A.Sleeping&&(pair.B?.Sleeping??(pair.Platform is null&&pair.CharacterBounds is null)))continue;
                var m=pair.Query();for(int i=0;i<m.Count;i++)constraints.Add(new(pair,m.Normal,m.Contact(i)));
                if(pair.Platform is not null)platformContacts=checked(platformContacts+m.Count);
                if(pair.CharacterBounds is not null)characterContacts=checked(characterContacts+m.Count);
                if(pair.B is { } b&&pair.A.Input.Settings.RotationEnabled!=b.Input.Settings.RotationEnabled)
                    mixedContacts=checked(mixedContacts+m.Count);
            }
            contacts=checked(contacts+constraints.Count);
            for(int i=0;i<VelocityIterations;i++)foreach(var c in constraints)c.Solve();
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
            if(h>0&&remaining-h<=8*(Math.BitIncrement(remaining)-remaining))h=remaining;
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
        foreach(var n in nodes)
        {
            if(!n.Woke&&n.V==default&&n.W==0&&StableFloor(n))
            {n.RestSeconds=Math.Min(.5,n.Input.RestSeconds+dt);n.Sleeping=n.RestSeconds>=.5-1e-12;}
            else {n.RestSeconds=0;n.Sleeping=false;}
        }
        var result=nodes.Select(n=>n.Commit()).ToArray();
        // Validate reconstructed committed geometry as well as solver-local centers.
        var byId=result.ToDictionary(b=>b.Id.LocalId,b=>b.Shape);
        foreach(var pair in pairs)
        {
            var a=byId[pair.A.Input.Id.LocalId];var b=pair.B is { } other?byId[other.Input.Id.LocalId]:pair.Boundary;
            if(RotatedCollision.Query(a,b).Separation < -PenetrationTolerance)throw new InvalidOperationException("Unresolved angular endpoint penetration; tick not committed.");
        }
        return new(result,contacts,steps,platformContacts,projectionPasses,mixedContacts,characterContacts);
    }
}
