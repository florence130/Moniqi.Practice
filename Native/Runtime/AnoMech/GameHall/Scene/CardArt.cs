using System.Linq;
using System.Numerics;

namespace Starlit.World;

// Every stroke is a small, opaque, stained scene object on the front of one physical card.
// Nothing on the HUD knows the point value or suit. A navy substrate covers the reverse.
internal static class CardArt
{
    internal const uint Navy=0x152d50, Ivory=0xfff3d8, Amber=0xffc458;
    private const uint Black=0x101a2c, Red=0xb10822;
    private const uint Foil=0xd1ab64;
    internal static void Reverse(SceneFrame frame,string key,Face face,float depth,bool behind)
    {
        Vector3 outward=face.Normal*(behind?-1:1);
        var foil=face with {Center=face.Center+outward*(depth*.5f+.0015f),Width=face.Width*.82f,Height=face.Height*.86f};
        frame.Add(foil.Board(key+".foil",Foil,.0018f));
        var inset=foil with {Center=foil.Center+outward*.002f,Width=foil.Width-.007f,Height=foil.Height-.007f};
        frame.Add(inset.Board(key+".back",Navy,.0018f));
        var seal=inset with {Center=inset.Center+outward*.002f,Rotation=inset.Rotation*Quaternion.CreateFromAxisAngle(Vector3.UnitZ,MathF.PI/4),
            Width=face.Width*.205f,Height=face.Width*.205f};
        frame.Add(seal.Board(key+".seal",Foil,.0018f));
    }
    private readonly record struct Stroke(float X,float Y,float U,float V);
    private static readonly Stroke[] Segments = [new(-.5f,.5f,.5f,.5f),new(.5f,.5f,.5f,0),new(.5f,0,.5f,-.5f),
        new(-.5f,-.5f,.5f,-.5f),new(-.5f,0,-.5f,-.5f),new(-.5f,.5f,-.5f,0),new(-.5f,0,.5f,0)];
    private static readonly string[] Digits=["012345","12","01643","01623","5612","05623","056234","012","0123456","012356"];
    private static readonly Stroke[][] Letters = [
        [new(-.31f,.5f,.5f,.5f),new(.26f,.5f,.26f,-.34f),new(.26f,-.34f,.08f,-.5f),new(.08f,-.5f,-.28f,-.5f),new(-.28f,-.5f,-.49f,-.26f)],
        [new(-.33f,.48f,.33f,.48f),new(.33f,.48f,.5f,.28f),new(.5f,.28f,.5f,-.25f),new(.5f,-.25f,.28f,-.44f),new(.28f,-.44f,-.3f,-.44f),new(-.3f,-.44f,-.5f,-.25f),new(-.5f,-.25f,-.5f,.28f),new(-.5f,.28f,-.33f,.48f),new(.06f,-.2f,.54f,-.56f)],
        [new(-.46f,.5f,-.46f,-.5f),new(-.46f,-.07f,.46f,.5f),new(-.14f,.13f,.47f,-.5f)],
        [new(-.51f,-.5f,-.03f,.49f),new(.03f,.49f,.51f,-.5f),new(-.32f,-.12f,.32f,-.12f)],
        [new(-.36f,.17f,-.49f,-.21f),new(0,.5f,0,-.45f),new(0,-.45f,-.15f,-.38f),new(.32f,.19f,.48f,-.19f)],
        [new(-.49f,.17f,.49f,.17f),new(0,.5f,0,.12f),new(0,.12f,-.22f,-.27f),new(-.22f,-.27f,-.48f,-.47f),new(0,.12f,.23f,-.27f),new(.23f,-.27f,.48f,-.47f)],
        [new(-.41f,.43f,.41f,.43f),new(-.36f,0,.36f,0),new(-.49f,-.44f,.49f,-.44f),new(0,.43f,0,-.44f)]
    ];
    internal static void Add(SceneFrame frame,string key,Face face,int card,bool selected)
    {
        if (card is <0 or >=54) throw new ArgumentOutOfRangeException(nameof(card));
        var ink=card==53 || card<52 && (card&1)!=0 ? Red : Black;
        var right=face.Right;var up=face.Up;var normal=face.Normal;
        frame.Add(face.Board(key,Navy,.008f));
        Reverse(frame,key,face,.008f,true);
        frame.Add((face with {Center=face.Center+normal*.0053f, Width=face.Width-.004f,Height=face.Height-.004f}).Board(key+".paper",selected?Amber:Ivory,.003f));
        int n=0;
        var rank=Cards.Rank(card);
        float w=Math.Min(face.Width*.60f,face.Height*.267f), h=face.Height*.326f;
        float weight=Math.Min(w*.207f,h*.152f);
        float top=face.Height*.182f, bottom=-face.Height*.223f;
        void Part(float x,float y,float width,float height,float roll)
        {
            var rot=face.Rotation*Quaternion.CreateFromAxisAngle(Vector3.UnitZ,roll);
            var shape=new Face(face.Center+right*x+up*y+normal*.0081f,rot,width,height);
            frame.Add(shape.Board(key+".ink."+n++,ink,.002f));
        }
        void Line(Stroke s,float dx,float dy,float width,float height,float pen)
        {
            var len=new Vector2((s.U-s.X)*width,(s.V-s.Y)*height);
            Part(dx+(s.X+s.U)*width*.5f,dy+(s.Y+s.V)*height*.5f,len.Length()+pen*.72f,pen,MathF.Atan2(len.Y,len.X));
        }
        void Letter(int index,float y,float height)
        {foreach(var s in Letters[index])Line(s,0,y,w,height,weight);}
        if(rank==7)
        {
            float pen=weight*.82f;
            Line(new(0,.48f,0,-.48f),-w*.53f,top,w,h,pen);
            foreach(var s in Digits[0])Line(Segments[s-'0'],w*.23f,top,w*.65f,h,pen);
        }
        else if(rank>=13){Letter(rank-9,top,h);Letter(6,bottom,h*.78f);return;}
        else if(rank is >=8 and <=11)Letter(rank-8,top,h);
        else foreach(var s in Digits[rank==12?2:rank+3])Line(Segments[s-'0'],0,top,w,h,weight);
        float unit=w*.87f;
        void Diamond(float x,float y,float size)=>Part(x*unit,bottom+y*unit,size*unit,size*unit,MathF.PI/4);
        void Lobe(float x,float y,float size)
        {
            Part(x*unit,bottom+y*unit,size*unit,size*unit,0);
            Diamond(x,y,size);
        }
        void Stem(){Part(0,bottom-unit*.27f,weight,unit*.49f,0);Part(0,bottom-unit*.50f,unit*.55f,weight*.80f,0);}
        switch(card%4)
        {
            case 0: Diamond(0,.13f,.66f);Lobe(-.235f,-.045f,.37f);Lobe(.235f,-.045f,.37f);Stem();break;
            case 1: Diamond(0,-.105f,.625f);Lobe(-.223f,.136f,.406f);Lobe(.223f,.136f,.406f);break;
            case 2: Lobe(0,.33f,.345f);Lobe(-.30f,-.016f,.346f);Lobe(.30f,-.016f,.346f);
                Part(0,bottom+.021f*unit,unit*.41f,weight*.90f,0);Stem();break;
            case 3: Diamond(0,0,.68f);break;
        }
    }
}
