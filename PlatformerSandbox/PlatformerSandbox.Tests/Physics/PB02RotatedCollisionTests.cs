using System.Diagnostics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02RotatedCollisionTests
{
    private static RotatedShape Box(double x,double y,double hx=1,double hy=1,double angle=0)=>RotatedShape.Box(new(x,y),new(hx,hy),angle);
    private static RotatedShape Circle(double x,double y,double radius=.5)=>RotatedShape.Circle(new(x,y),radius);
    private static void Near(double expected,double actual)=>Assert.InRange(actual,expected-1e-7,expected+1e-7);
    [Fact]
    public void AlignedFacesProduceTwoSurfaceWitnesses()
    {
        var m=RotatedCollision.Query(Box(0,0),Box(1.75,0));
        Assert.Equal(2,m.Count);Assert.Equal(new Vector2D(1,0),m.Normal);Near(-.25,m.Separation);
        for(int i=0;i<m.Count;i++){var c=m.Contact(i);Near(1,c.PointA.X);Near(.75,c.PointB.X);Near(-.25,c.Separation);Near(c.PointA.Y,c.PointB.Y);}
        Assert.NotEqual(m.First.Midpoint,m.Second.Midpoint);
    }
    [Fact]
    public void AabbOverlapDoesNotImplyRotatedContact()
    {
        double t=Math.PI/4;var a=Box(0,0,2,.2,t);var b=Box(0,1,2,.2,t);
        Assert.True(a.Bounds.Right>b.Bounds.Left&&a.Bounds.Top>b.Bounds.Bottom);
        Assert.False(RotatedCollision.Query(a,b).Touching);
    }
    [Theory]
    [InlineData(0d)] [InlineData(.3)] [InlineData(1.1)] [InlineData(-.8)]
    public void RotatedCornerAndFaceContactsAreSymmetric(double angle)
    {
        var a=Box(0,0,1,.6,angle);var b=Circle(1.1*Math.Cos(angle),1.1*Math.Sin(angle),.3);
        var ab=RotatedCollision.Query(a,b);var ba=RotatedCollision.Query(b,a);
        Assert.Equal(1,ab.Count);Assert.Equal(1,ba.Count);Near(-.2,ab.Separation);Near(ab.Separation,ba.Separation);
        Assert.Equal(-ab.Normal,ba.Normal);Assert.Equal(ab.First.PointA,ba.First.PointB);Assert.Equal(ab.First.PointB,ba.First.PointA);
    }
    [Fact]
    public void CircleContainmentUsesNearestExitFace()
    {
        var m=RotatedCollision.Query(Box(0,0,2,1),Circle(0,.75,.2));
        Assert.Equal(new Vector2D(0,1),m.Normal);Near(-.45,m.Separation);Near(1,m.First.PointA.Y);Near(.55,m.First.PointB.Y);
        var c=RotatedCollision.Query(Circle(0,0,1),Circle(1.5,0,1));Near(-.5,c.Separation);Assert.Equal(1,c.Count);
    }
    [Fact]
    public void CornerCircleDoesNotCollideWithBoxEnvelope()
    {
        Assert.False(RotatedCollision.Query(Box(0,0),Circle(1.4,1.4,.5)).Touching);
        Assert.True(RotatedCollision.Query(Box(0,0),Circle(1.3,1.3,.5)).Touching);
    }
    [Fact]
    public void RotatedBoxClippingProducesFiniteSurfaceWitnesses()
    {
        var a=Box(0,0);var b=Box(1.5,.1,.8,.5,.4);
        var m=RotatedCollision.Query(a,b);Assert.InRange(m.Count,1,2);Assert.True(m.Separation<0);
        Near(1,m.Normal.X*m.Normal.X+m.Normal.Y*m.Normal.Y);
        for(int i=0;i<m.Count;i++){var p=m.Contact(i);var d=p.PointB-p.PointA;Near(p.Separation,d.X*m.Normal.X+d.Y*m.Normal.Y);Assert.True(p.Separation<=RotatedCollision.ContactTolerance);}
        Near(m.Separation,RotatedCollision.Query(b,a).Separation);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void FastTranslationCannotTunnelThroughTarget(bool circle)
    {
        var a=circle?Circle(-10,0):Box(-10,0,.5,.5);var b=Box(0,0,.5,2);
        var m=RotatedCollision.Sweep(a,new(100,0),0,b,Vector2D.Zero,0,.2);
        Assert.Equal(RotatedSweepStatus.Hit,m.Status);Near(.09,m.Time);Assert.True(m.Manifold.Touching);
    }
    [Fact]
    public void RotationAloneCanHitBetweenSeparatedEndpoints()
    {
        var a=Box(0,0,2,.1);var b=Circle(0,1.7,.2);
        Assert.False(RotatedCollision.Query(a,b).Touching);
        Assert.False(RotatedCollision.Query(a.At(Vector2D.Zero,Math.PI,1),b).Touching);
        var hit=RotatedCollision.Sweep(a,Vector2D.Zero,Math.PI,b,Vector2D.Zero,0,1);
        Assert.Equal(RotatedSweepStatus.Hit,hit.Status);Assert.InRange(hit.Time,.3,.5);
    }
    [Fact]
    public void BothBodiesMoveAndRotateAndResultsReplayExactly()
    {
        var a=Box(-3,0,1,.3,.1);var b=Box(3,0,1,.3,-.1);
        var r=RotatedCollision.Sweep(a,new(4,0),1,b,new(-4,0),-1,1);
        Assert.Equal(RotatedSweepStatus.Hit,r.Status);
        Assert.Equal(r,RotatedCollision.Sweep(a,new(4,0),1,b,new(-4,0),-1,1));
    }
    [Fact]
    public void InitialContactStationaryMissAndBudgetExhaustionAreDistinct()
    {
        var a=Box(0,0);var b=Box(2,0);var far=Box(10,0);
        var hit=RotatedCollision.Sweep(a,Vector2D.Zero,0,b,Vector2D.Zero,0,1);Assert.Equal(RotatedSweepStatus.Hit,hit.Status);Assert.Equal(0d,hit.Time);
        Assert.Equal(RotatedSweepStatus.Miss,RotatedCollision.Sweep(a,Vector2D.Zero,0,far,Vector2D.Zero,0,1).Status);
        Assert.Equal(RotatedSweepStatus.Indeterminate,RotatedCollision.Sweep(a,new(20,0),0,far,Vector2D.Zero,0,1,1).Status);
    }
    [Fact]
    public void SweptEnvelopeContainsEverySampledVertex()
    {
        var a=Box(2,3,3,.2,.4);var v=new Vector2D(-4,2);var bounds=a.SweptBounds(v,1);
        for(int i=0;i<=100;i++)for(int j=0;j<4;j++)
        {
            var p=a.At(v,13,i/100d).Vertex(j);Assert.InRange(p.X,bounds.Left,bounds.Right);Assert.InRange(p.Y,bounds.Bottom,bounds.Top);
        }
    }
    [Fact]
    public void SeededSweepsNeverReportMissAtSampledContacts()
    {
        var rng=new Random(2027);double Between(double lo,double hi)=>lo+(hi-lo)*rng.NextDouble();
        for(int i=0;i<200;i++)
        {
            var a=Box(Between(-2,2),Between(-2,2),Between(.2,1.5),Between(.2,1.5),Between(-3,3));
            var b=i%2==0?Box(Between(-2,2),Between(-2,2),Between(.2,1.5),Between(.2,1.5),Between(-3,3)):Circle(Between(-2,2),Between(-2,2),Between(.2,1));
            var va=new Vector2D(Between(-5,5),Between(-5,5));var vb=new Vector2D(Between(-5,5),Between(-5,5));
            double wa=Between(-8,8),wb=Between(-8,8);var r=RotatedCollision.Sweep(a,va,wa,b,vb,wb,1);
            Assert.Equal(r,RotatedCollision.Sweep(a,va,wa,b,vb,wb,1));
            if(r.Status==RotatedSweepStatus.Hit)Assert.True(RotatedCollision.Query(a.At(va,wa,r.Time),b.At(vb,wb,r.Time)).Touching);
            if(r.Status==RotatedSweepStatus.Miss)for(int j=0;j<=200;j++)
                Assert.False(RotatedCollision.Query(a.At(va,wa,j/200d),b.At(vb,wb,j/200d)).Touching);
        }
    }
    [Fact]
    public void GeometryScalingBaseline()
    {
        var rows=new List<string>{"pair_count,batches,mean_ms,p95_ms,allocated_bytes_per_batch,hits,misses,indeterminate"};
        foreach(int count in new[]{8,32,64})
        {
            var a=Enumerable.Range(0,count).Select(i=>Box(-3,i*4,1,.3,i*.11)).ToArray();
            var b=Enumerable.Range(0,count).Select(i=>Circle(0,i*4+(i%2==0?0:2),.4)).ToArray();
            var times=new double[200];long bytes=0;int hits=0,misses=0,unknown=0;
            for(int batch=-20;batch<times.Length;batch++)
            {
                long mem=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();int h=0,m=0,u=0;
                for(int i=0;i<count;i++)switch(RotatedCollision.Sweep(a[i],new(8,0),.5,b[i],Vector2D.Zero,0,.5).Status)
                {case RotatedSweepStatus.Hit:h++;break;case RotatedSweepStatus.Miss:m++;break;default:u++;break;}
                if(batch<0)continue;
                times[batch]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;bytes+=GC.GetAllocatedBytesForCurrentThread()-mem;hits+=h;misses+=m;unknown+=u;
            }
            Assert.True(hits>0&&misses>0);Assert.Equal(count*times.Length,hits+misses+unknown);
            Array.Sort(times);rows.Add(FormattableString.Invariant($"{count},{times.Length},{times.Average():F6},{times[189]:F6},{(double)bytes/times.Length:F3},{hits},{misses},{unknown}"));
        }
        string? target=Environment.GetEnvironmentVariable("PS_PB02_REPORT_DIR")??Environment.GetEnvironmentVariable("PS_PB01_REPORT_DIR");
        if(!string.IsNullOrWhiteSpace(target)){Directory.CreateDirectory(target);File.WriteAllLines(Path.Combine(target,"PB02B_geometry_scaling.csv"),rows);}
    }
}
