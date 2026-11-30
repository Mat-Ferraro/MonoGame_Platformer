using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Foundation.Presentation;
using PlatformerSandbox.Simulation.Physics;

namespace PlatformerSandbox.Gyms;

/// <summary>Development artwork from the same narrow-phase shape used by physics.
/// Scanline fill is clipped to the viewport and never feeds simulation.</summary>
internal static class ShapeDebugRenderer
{
    public static Vector2 Screen(Camera2DView camera,Vector2D p)=>new((float)((p.X-camera.Left)*camera.PixelsPerWorldUnit),(float)(camera.ViewportHeight-(p.Y-camera.Bottom)*camera.PixelsPerWorldUnit));
    public static void Line(SpriteBatch batch,Texture2D pixel,Vector2 a,Vector2 b,Color color)
    {
        var d=b-a;if(d.LengthSquared()==0)return;
        batch.Draw(pixel,a,null,color,(float)Math.Atan2(d.Y,d.X),Vector2.Zero,new Vector2(d.Length(),2),SpriteEffects.None,0);
    }
    public static void Draw(SpriteBatch batch,Texture2D pixel,Camera2DView camera,RotatedShape shape,Color fill,Color outline,bool fillEnabled=true)
    {
        var bounds=shape.Bounds;
        if(bounds.Right<camera.Left||bounds.Left>camera.Left+camera.VisibleWidth||bounds.Top<camera.Bottom||bounds.Bottom>camera.Bottom+camera.VisibleHeight)return;
        var lo=Screen(camera,new(bounds.Left,bounds.Top));var hi=Screen(camera,new(bounds.Right,bounds.Bottom));
        int top=Math.Max(0,(int)Math.Floor(lo.Y)),bottom=Math.Min(camera.ViewportHeight-1,(int)Math.Ceiling(hi.Y));
        if(shape.Kind==RotatedShapeKind.Circle)
        {
            var c=Screen(camera,shape.Center);double r=shape.Radius*camera.PixelsPerWorldUnit;
            if(fillEnabled)for(int y=top;y<=bottom;y++)
            {
                double dy=y+.5-c.Y;if(Math.Abs(dy)>r)continue;
                double dx=Math.Sqrt(Math.Max(0,r*r-dy*dy));Span(y,c.X-dx,c.X+dx);
            }
            for(int i=0;i<64;i++)
            {
                double a=i*Math.Tau/64,b=(i+1)*Math.Tau/64;
                Line(batch,pixel,c+new Vector2((float)(Math.Cos(a)*r),(float)(Math.Sin(a)*r)),c+new Vector2((float)(Math.Cos(b)*r),(float)(Math.Sin(b)*r)),outline);
            }
            return;
        }
        var vertices=new Vector2[shape.VertexCount];for(int i=0;i<vertices.Length;i++)vertices[i]=Screen(camera,shape.Vertex(i));
        if(fillEnabled)for(int y=top;y<=bottom;y++)
        {
            double scan=y+.5,left=double.PositiveInfinity,right=double.NegativeInfinity;
            for(int i=0;i<vertices.Length;i++)
            {
                var a=vertices[i];var b=vertices[(i+1)%vertices.Length];
                if((a.Y<=scan&&scan<b.Y)||(b.Y<=scan&&scan<a.Y))
                {double x=a.X+(b.X-a.X)*(scan-a.Y)/(b.Y-a.Y);left=Math.Min(left,x);right=Math.Max(right,x);}
            }
            if(left<=right)Span(y,left,right);
        }
        for(int i=0;i<vertices.Length;i++)Line(batch,pixel,vertices[i],vertices[(i+1)%vertices.Length],outline);
        void Span(int y,double left,double right)
        {
            int x0=Math.Max(0,(int)Math.Ceiling(left-.5)),x1=Math.Min(camera.ViewportWidth-1,(int)Math.Floor(right-.5));
            if(x1>=x0)batch.Draw(pixel,new Rectangle(x0,y,x1-x0+1,1),fill);
        }
    }
}
