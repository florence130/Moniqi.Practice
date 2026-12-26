using System.Collections.Generic;
using System.Linq;
using System.Numerics;
namespace Starlit.World;

internal readonly record struct Quad(Vector2 A, Vector2 B, Vector2 C, Vector2 D)
{
    private static float Side(Vector2 a,Vector2 b,Vector2 p) => (b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X);
    internal bool Contains(Vector2 point, float margin)
    {
        float winding=MathF.Sign(Side(A,B,C));
        if(winding==0) return false;
        bool Edge(Vector2 a,Vector2 b) => winding*Side(a,b,point) >= -margin*Vector2.Distance(a,b);
        return Edge(A,B)&&Edge(B,C)&&Edge(C,D)&&Edge(D,A);
    }
    internal Vector2 Center => (A+B+C+D)*.25f;
    internal bool FacesPlayer => Side(A,B,C)>0;
}
internal delegate bool Project(Vector3 world,out Vector2 point);
// Preserve the original silhouette of a selected row until release. Raised cards
// and the game's native mouse-drag camera must not move the next hit target.
internal sealed class HandSweep
{
    private readonly List<(int Index,Quad Shape)> areas=new(20);
    internal HandSweep(){}
    internal HandSweep(SceneFrame frame,Project project)
    {
        foreach(var target in frame.Targets)
            if(target.Command.Op==Op.Card && Picking.ProjectFace(target.Area,project,out var quad) && quad.FacesPlayer)
                Record(target.Command.Value,quad);
    }
    internal void Clear()=>areas.Clear();
    internal void Record(int index,Quad shape)=>areas.Add((index,shape));
    internal int StartAt(Vector2 point,Vector2 motion,Vector2 viewport,Vector2? lastPointer)
    {
        // Absolute pointing devices can deliver the entire sweep in the frame that
        // first reports a press. Their movement units span 0..65535, unlike the
        // pixel coordinates in PositionX/Y. Use a real preceding sample only when
        // it agrees with the motion. A gesture beginning off the hand stays free.
        if(lastPointer is {} last && viewport.X>0 && viewport.Y>0 && MathF.Abs(motion.X)>viewport.X*.5f)
        {
            var from=point-motion*viewport/65535f;
            if(Vector2.DistanceSquared(last,from)<12*12)return IndexAt(last);
        }
        return IndexAt(point);
    }
    internal int IndexAt(Vector2 point)
    {
        int picked=-1;float nearest=float.MaxValue;
        foreach(var (index,quad) in areas)
        {
            if(!quad.Contains(point,5))continue;
            float distance=Vector2.DistanceSquared(quad.Center,point);
            if(distance>=nearest)continue;
            nearest=distance;picked=index;
        }
        return picked;
    }
}
internal static class Picking
{
    internal static bool ProjectFace(Face face,Project project,out Quad quad)
    {
        quad=default;
        if(!project(face.At(-.5f,.5f),out var a)||!project(face.At(.5f,.5f),out var b)||
           !project(face.At(.5f,-.5f),out var c)||!project(face.At(-.5f,-.5f),out var d)) return false;
        quad=new(a,b,c,d); return true;
    }
    internal static Command Pick(SceneFrame frame,Project project,Vector2 cursor,HandSweep? capture=null,
        Func<Target,Face>? hitArea=null)
    {
        capture?.Clear();
        var best=float.MaxValue; Command command=default;
        foreach(var target in frame.Targets)
        {
            if(!ProjectFace(hitArea?.Invoke(target) ?? target.Area,project,out var quad)) continue;
            if(target.Command.Op!=Op.Deal && !quad.FacesPlayer)continue;
            if(target.Command.Op==Op.Card)capture?.Record(target.Command.Value,quad);
            if(!quad.Contains(cursor,target.Extra))continue;
            float d=Vector2.DistanceSquared(quad.Center,cursor);
            if(d>=best) continue;
            best=d; command=target.Command;
        }
        return command;
    }
}
