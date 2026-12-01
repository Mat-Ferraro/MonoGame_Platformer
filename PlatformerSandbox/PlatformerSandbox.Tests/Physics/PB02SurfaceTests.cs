using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Spatial;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.Movement.Gyms;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Simulation.Collision.Detection;
using PlatformerSandbox.Simulation.Diagnostics;
using PlatformerSandbox.Simulation.Motion.Profiles;
using PlatformerSandbox.Simulation.MovingPlatforms;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02SurfaceTests
{
    private static Aabb Box(double x,double y,double hx,double hy)=>Aabb.FromCenterAndHalfExtents(new(x,y),new(hx,hy));
    private static ConvexPolygon Triangle()=>new(new Vector2D[]{new(-2,-1),new(2,-1),new(2,1)});
    private static RotatedShape Ramp()=>RotatedShape.Polygon(new(0,0),Triangle());
    private static PhysicsMaterialCatalog Materials()=>new(new[]{new PhysicsMaterial("Default",.8,.6,0,1,0)});
    private static DynamicBodySettings Solid(RotatedShapeKind kind=RotatedShapeKind.Circle,ConvexPolygon? hull=null)=>new(){RotationEnabled=true,ShapeKind=kind,Polygon=hull,Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.Terrain|BodyCollisionLayer.Platform|BodyCollisionLayer.AngularDynamic),AngularDamping=.15};
    private static PhysicalBodyDefinition Def(int id,Vector2D half)=>new(new(PhysicalBodyKind.Dynamic,id),half,"Default",1);
    private static void Separated(RotatedShape a,RotatedShape b)=>Assert.True(RotatedCollision.Query(a,b).Separation>=-1e-5);
    [Fact]
    public void ConvexHullHasCentroidInertiaAndValueSemantics()
    {
        var h=new ConvexPolygon(new Vector2D[]{new(0,0),new(4,0),new(4,2),new(0,2)});
        Assert.Equal(8,h.Area,12);Assert.Equal(new Vector2D(2,1),h.HalfExtents);
        Assert.Equal(5d/3,h.UnitMassInertia,12);Assert.Equal(1,h.FeatureRadius,12);
        Assert.Equal(Triangle(),Triangle());Assert.Equal(Ramp(),Ramp());
        Assert.Throws<ArgumentException>(()=>new ConvexPolygon(new Vector2D[]{new(0,0),new(2,0),new(1,.2),new(2,2),new(0,2)}));
        Assert.Throws<ArgumentException>(()=>new ConvexPolygon(new Vector2D[]{new(0,0),new(2,2),new(0,2),new(2,0)}));
    }
    [Fact]
    public void TriangleEmptyEnvelopeCornerDoesNotCollide()
    {
        var ramp=Ramp();var disk=RotatedShape.Circle(new(ramp.Bounds.Left+.2,ramp.Bounds.Top-.2),.15);
        Assert.True(AabbCollisionDetector.Overlaps(disk.Bounds,ramp.Bounds));
        Assert.True(RotatedCollision.Query(disk,ramp).Separation>0);
        var box=RotatedShape.FromAabb(Box(disk.Center.X,disk.Center.Y,.1,.1));Assert.True(RotatedCollision.Query(box,ramp).Separation>0);
    }
    [Fact]
    public void PolygonFaceClippingProducesTwoSurfaceWitnesses()
    {
        var hull=new ConvexPolygon(new Vector2D[]{new(-2,-1),new(2,-1),new(2,1),new(-2,1)});
        var a=RotatedShape.Polygon(default,hull);var b=RotatedShape.Box(new(0,1.5),new(.5,.5));
        var m=RotatedCollision.Query(a,b);Assert.Equal(2,m.Count);Assert.Equal(0,m.Separation,10);Assert.Equal(new Vector2D(0,1),m.Normal);
        Assert.All(new[]{m.First,m.Second},c=>{Assert.Equal(1,c.PointA.Y,10);Assert.Equal(1,c.PointB.Y,10);});
        var reverse=RotatedCollision.Query(b,a);Assert.Equal(m.Separation,reverse.Separation,10);Assert.Equal(-m.Normal,reverse.Normal);
    }
    [Fact]
    public void CircleTouchesTrueSlopeWithCorrectNormalAndWitnesses()
    {
        var a=Ramp();var p=(a.Vertex(0)+a.Vertex(2))*.5;double k=1/Math.Sqrt(5);var n=new Vector2D(-k,2*k);
        var b=RotatedShape.Circle(p+n*.5,.5);var m=RotatedCollision.Query(a,b);
        Assert.Equal(1,m.Count);Assert.Equal(0,m.Separation,9);Assert.Equal(n.X,m.Normal.X,9);Assert.Equal(n.Y,m.Normal.Y,9);
        Assert.Equal(p.X,m.First.PointA.X,9);Assert.Equal(p.Y,m.First.PointA.Y,9);
    }
    [Theory]
    [InlineData(15,false)] [InlineData(30,true)] [InlineData(45,true)]
    public void CharacterSizedProbeDistinguishesWalkableSlope(int limit,bool walkable)
    {
        var result=CharacterSurfaceQuery.ProbeGround(Box(0,3,.4,.8),Ramp(),5,limit);
        Assert.Equal(SurfaceProbeStatus.Hit,result.Status);Assert.Equal(walkable,result.Walkable);
        Assert.Equal(2/Math.Sqrt(5),result.Normal.Y,8);
    }
    [Fact]
    public void CircleProbeUsesCurvedNormalNotEnvelope()
    {
        var surface=RotatedShape.Circle(default,2);
        var center=CharacterSurfaceQuery.ProbeGround(Box(0,4,.4,.8),surface,5);
        var edge=CharacterSurfaceQuery.ProbeGround(Box(1.9,4,.4,.8),surface,5);
        Assert.Equal(SurfaceProbeStatus.Hit,center.Status);Assert.Equal(SurfaceProbeStatus.Hit,edge.Status);
        Assert.True(center.Walkable);Assert.False(edge.Walkable);Assert.True(edge.Distance>center.Distance);Assert.True(edge.Normal.X>0);
        Assert.Equal(SurfaceProbeStatus.Miss,CharacterSurfaceQuery.ProbeGround(Box(4,4,.4,.8),surface,5).Status);
        Assert.Equal(SurfaceProbeStatus.InitialPenetration,CharacterSurfaceQuery.ProbeGround(Box(0,0,.4,.8),surface,5).Status);
    }
    [Fact]
    public void RoundedHullMeetsChordErrorAndRotationalBounds()
    {
        var h=ConvexPolygon.RoundedCapsule(2,1,.005);var s=RotatedShape.Polygon(new(3,4),h,.6);
        Assert.InRange(h.Vertices.Count,8,128);Assert.InRange(Math.Abs(h.Area-(8+Math.PI)),0,.05);
        for(int i=0;i<s.VertexCount;i++) {var v=s.Vertex(i);Assert.InRange(v.X,s.Bounds.Left,s.Bounds.Right);Assert.InRange(v.Y,s.Bounds.Bottom,s.Bounds.Top);}
        Assert.Throws<ArgumentOutOfRangeException>(()=>ConvexPolygon.RoundedCapsule(2,1,1e-20));
    }
    [Fact]
    public void ShapeSweepCannotHitEmptyCornerButFindsActualHull()
    {
        var a=RotatedShape.Circle(new(-5,0),.2);var b=Ramp();
        var hit=RotatedCollision.Sweep(a,new(10,0),0,b,default,0,1);
        Assert.Equal(RotatedSweepStatus.Hit,hit.Status);Assert.InRange(hit.Time,0,1);
        var miss=RotatedCollision.Sweep(a.WithPose(new(-5,b.Bounds.Top+.5),0),new(10,0),0,b,default,0,1);
        Assert.Equal(RotatedSweepStatus.Miss,miss.Status);
    }
    [Fact]
    public void TranslatingAndTiltingPlatformPlaybackPreservesPoseAndPointVelocity()
    {
        var path=MovingPlatformTrajectory.ForShape(8,RotatedShape.Box(default,new(2,.2)),new(2,1),2,Math.PI/2).CreateRuntimeCopy();
        var s=path.Evaluate(1);Assert.Equal(new Vector2D(1,.5),s.CollisionShape!.Center);Assert.Equal(Math.PI/4,s.CollisionShape.Angle,12);
        var v=s.PointVelocity(s.CollisionShape.Center+new Vector2D(1,0));Assert.Equal(1,v.X,12);Assert.Equal(.5+Math.PI/4,v.Y,12);
        path.ApplyPlayback(PlatformPlaybackCommand.Pause,1);var paused=path.Evaluate(1.5);
        Assert.Equal(s.CollisionShape,paused.CollisionShape);Assert.Equal(Vector2D.Zero,paused.Velocity);Assert.Equal(0,paused.AngularVelocity);
        path.ApplyPlayback(PlatformPlaybackCommand.Reverse,1.5);Assert.Equal(paused.CollisionShape,path.Evaluate(1.5).CollisionShape);
        path.ApplyPlayback(PlatformPlaybackCommand.Resume,1.5);var reversed=path.Evaluate(1.5);
        Assert.Equal(s.CollisionShape,reversed.CollisionShape);Assert.Equal(-s.Velocity,reversed.Velocity);Assert.Equal(-s.AngularVelocity,reversed.AngularVelocity);
        Assert.Equal(0,path.Evaluate(2.5).CollisionShape!.Angle,12);
    }
    [Fact]
    public void DiskRollsOnTrueRampAndNotOnItsEnvelope()
    {
        var slope=Ramp();var world=new DynamicBodyWorld(new[]{StaticAabbCollider.FromShape(1,slope)},Materials());
        double k=1/Math.Sqrt(5);var n=new Vector2D(-k,2*k);var start=(slope.Vertex(0)+slope.Vertex(2))*.5+n*.5;
        world.Add(Def(1,new(.5,.5)),Solid(),start);
        for(int i=0;i<60;i++){world.Advance(1d/60,-10);Separated(world.Get(1).Shape,slope);}
        Assert.True(world.Get(1).Bounds.Center.X<start.X-.2);Assert.True(world.AngularContacts>0);Assert.True(world.Get(1).Angular.Velocity>0);
    }
    [Fact]
    public void RotatingCirclePlatformTransfersContactPointMomentum()
    {
        var path=MovingPlatformTrajectory.ForShape(8,RotatedShape.Circle(default,2),default,4,Math.PI);
        var w=new DynamicBodyWorld(Array.Empty<StaticAabbCollider>(),Materials());w.Add(Def(1,new(.5,.5)),Solid(),new(0,2.5));
        for(int i=0;i<15;i++)
        {
            w.Advance(1d/60,-10,Array.Empty<PhysicalBodySnapshot>(),null,new[]{path},i/60d);
            Separated(w.Get(1).Shape,path.Evaluate((i+1)/60d).CollisionShape!);
        }
        Assert.True(w.PlatformContacts>0);Assert.True(w.Get(1).Velocity.X<-.01);
    }
    [Fact]
    public void ShapeWorldRejectsLegacyBodyRatherThanUsingAabbAsSolid()
    {
        var w=new DynamicBodyWorld(new[]{StaticAabbCollider.FromShape(1,Ramp())},Materials());
        Assert.Throws<ArgumentException>(()=>w.Add(Def(1,new(.5,.5)),new DynamicBodySettings(),new(0,4)));
        var hull=Triangle();w.Add(Def(1,hull.HalfExtents),Solid(RotatedShapeKind.Polygon,hull),new(0,4));
        Assert.Equal(hull.UnitMassInertia,w.MomentOfInertia(1),12);
    }
    private static string Root()
    {
        string? root=AppContext.BaseDirectory;while(root is not null&&!File.Exists(Path.Combine(root,"Content","Physics","DynamicBodies.json")))root=Directory.GetParent(root)?.FullName;
        return root??throw new DirectoryNotFoundException("PB02 content missing.");
    }
    private static WorldSession Lab()
    {
        string root=Root();var content=LdtkContentCatalog.Discover(Path.Combine(root,"Content","Levels")).Prepare(new SceneDestination(GameLevelIds.SurfaceInteractionLab));
        var world=LdtkLevelGym.Create(content.Imported,MovementGymSession.PlayableAssistancePreset,SimulationFaultSensitivity.Strict,1,2027);
        var fixtures=WorldDynamicBodyFixtures.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","DynamicBodies.json")));
        var materials=PhysicsMaterialCatalog.FromJson(File.ReadAllText(Path.Combine(root,"Content","Physics","Materials.json")));
        Assert.True(fixtures.TryInstall(world,GameLevelIds.SurfaceInteractionLab,materials));Assert.True(world.DynamicBodies!.TryEnableUnifiedContactDomain(out var reason),reason);return world;
    }
    [Fact]
    public void AuthoredSurfaceLabHasSharedGeometryAndDeterministicReplay()
    {
        var a=Lab();var b=Lab();Assert.Equal(13,a.StaticColliders.Count(c=>c.IsShapeOnly));Assert.Equal(4,a.MovingPlatformTrajectories.Count(p=>p.IsShapeOnly));Assert.Equal(15,a.DynamicBodies!.Bodies.Count);
        var commands=new WorldPlayerCommand[]{new(1,HorizontalDirection.Neutral)};
        for(int i=0;i<240;i++)
        {
            a.Step(commands);b.Step(commands);Assert.Equal(a.DynamicBodies!.Bodies.ToArray(),b.DynamicBodies!.Bodies.ToArray());Assert.Equal(a.MovingPlatforms.ToArray(),b.MovingPlatforms.ToArray());
            foreach(var body in a.DynamicBodies.Bodies)
            {
                foreach(var c in a.StaticColliders)Separated(body.Shape,c.CollisionShape??RotatedShape.FromAabb(c.Bounds));
                foreach(var p in a.MovingPlatforms)Separated(body.Shape,p.CollisionShape??RotatedShape.FromAabb(p.Bounds));
            }
        }
        Assert.True(a.DynamicBodies!.AngularContacts>0);Assert.True(a.DynamicBodies.PlatformContacts>0);
        Assert.Equal(240L,a.WorldTick);Assert.True(a.GetPlayer(1).IsGrounded);
    }
    [Fact]
    public void SurfaceQueryScalingProducesCpuEvidence()
    {
        var hull=ConvexPolygon.RoundedCapsule(2,1,.005);var rows=new List<string>{"pairs,samples,mean_ms,p95_ms,bytes_per_batch,hits"};
        foreach(int count in new[]{8,32,64})
        {
            var shapes=Enumerable.Range(0,count).Select(i=>RotatedShape.Polygon(new(i*8,0),hull,(i%8)*.08)).ToArray();
            var probes=shapes.Select(s=>Box(s.Center.X,4,.4,.8)).ToArray();var times=new double[120];long bytes=0,hits=0;
            for(int i=-10;i<times.Length;i++)
            {
                long start=Stopwatch.GetTimestamp(),mem=GC.GetAllocatedBytesForCurrentThread();int h=0;
                for(int j=0;j<count;j++)if(CharacterSurfaceQuery.ProbeGround(probes[j],shapes[j],6).Status==SurfaceProbeStatus.Hit)h++;
                if(i<0)continue;times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;bytes+=GC.GetAllocatedBytesForCurrentThread()-mem;hits+=h;
            }
            Assert.Equal((long)count*times.Length,hits);Array.Sort(times);
            rows.Add(FormattableString.Invariant($"{count},{times.Length},{times.Average():F6},{times[113]:F6},{(double)bytes/times.Length:F3},{hits}"));
        }
        string? target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR");if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,"PB02_surface_query_scaling.csv"),rows);}
    }
}
