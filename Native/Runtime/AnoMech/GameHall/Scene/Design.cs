using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Starlit.World;

// Coordinates are local to the room. A model is always a reference into the running client's data.
internal readonly record struct ModelPose(Vector3 Position, Quaternion Rotation, Vector3 Scale);
internal readonly record struct Prop(string Key, int Model, ModelPose Pose, uint Dye = 0)
{
    public static string GamePath(int model) => $"bgcommon/hou/indoor/general/{model:D4}/bgparts/fun_b0_m{model:D4}.mdl";
}
internal readonly record struct Face(Vector3 Center, Quaternion Rotation, float Width, float Height)
{
    public Vector3 Right => Vector3.Transform(Vector3.UnitX, Rotation);
    public Vector3 Up => Vector3.Transform(Vector3.UnitY, Rotation);
    public Vector3 Normal => Vector3.Transform(Vector3.UnitZ, Rotation);
    public Vector3 At(float x, float y) => Center + Right * (Width * x) + Up * (Height * y);
    // The blank partition is 4 x 3 x .226 with its origin on the lower edge.
    internal Prop Board(string key, uint color, float thickness = .009f) => new(key, 766,
        new(At(0, -.5f), Rotation, new(Width / 4f, Height / 3f, thickness / .226f)), color);
}
internal enum Ink { Onyx, Red, Blue, Gold, Light, Selected, Subtle }
internal readonly record struct Marker(string Text, Vector3 Point, Ink Ink, int Size, float WorldWidth = 0, string? Anchor = null);
internal readonly record struct Target(Command Command, Face Area, float Extra = 0, string? Card = null);
internal sealed class SceneFrame
{
    public readonly List<Prop> Models = new(360);
    public readonly List<Marker> Marks = new(10);
    public readonly List<Target> Targets = new(30);
    internal readonly List<CardGroup> Cards = new(33);
    internal void Card(string key, Face face, int start, Row row, int index, int id = -1) =>
        Cards.Add(new(key, face, start, Models.Count-start, row, index, id));
    public void Add(Prop model) => Models.Add(model);
    public void Mark(string text, Vector3 point, Ink ink = Ink.Light, int size = 18, float width = 0) => Marks.Add(new(text, point, ink, size, width));
}

internal static class CardRoomDesign
{
    internal const float TableHeight = .846f;
    internal const float Radius = 1.365f;
    internal const float ChairDistance = 1.59f;
    internal const float PlayerDistance = 1.64f;
    private const uint Indigo = 0x243b58, Gold = 0xffcf7a, Jade = 0x1a6b5d;
    internal static readonly RoomSpec Room = new("星灯牌室 · 斗地主", 662, new(280,-75.86f,360), new(0,0,3.95f),
        2002872, 6891157, 6891156, new(280.110f,-75.86f,341.058f), 0, SeatAt(0,"你"), SeatAt(-120,Round.Names[Round.Left]), SeatAt(120,Round.Names[Round.Right]));
    internal const float CushionHeight=.192f;
    internal static readonly int[] RequiredModels = [402, 4, 1312, 510, 567, 566, 1393, 766, 1, 525];
    private static Seat SeatAt(float angle, string name)
    {
        float rad = angle * MathF.PI / 180;
        float radius=angle==0?PlayerDistance:ChairDistance;
        return new(new(radius * MathF.Sin(rad), .017f, radius * MathF.Cos(rad)), MathF.IEEERemainder(rad + MathF.PI, MathF.Tau), name);
    }
    private static Quaternion Yaw(float yaw) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
    private static Face Plane(Vector3 center, float width, float height, float yaw = 0, float pitch = -MathF.PI / 2) =>
        new(center, Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0), width, height);
    internal static readonly Prop[] Furnishings = BuildRoom();
    private static Prop[] BuildRoom()
    {
        var props = new List<Prop>();
        void Put(string key, int model, Vector3 pos, float yaw, Vector3 scale) => props.Add(new(key, model, new(pos, Yaw(yaw), scale)));
        Put("floor.rug",1312,new(0,.004f,0),MathF.PI/4,new(1.58f,1,1.58f));
        Put("table",402,new(0,.022f,0),0,new(Radius,1.64f,Radius));
        props.Add(new("table.felt",1,new(new(0,.797f,0),Yaw(0),new(1.225f,.062f,1.225f)),0x24635a));
        foreach (var (tag, seat) in new[] { ("player",Room.Player), ("left",Room.Left), ("right",Room.Right) })
        {
            Put("chair."+tag,4,seat.Position,seat.Yaw,Vector3.One);
            if(tag!="player")
                Put("cushion."+tag,525,seat.Position+new Vector3(0,.494f,0),seat.Yaw,new(.57f,CushionHeight/.093f,.55f));
        }
        Put("backdrop",1393,new(0,.001f,-3.55f),0,new(1.06f));
        foreach (int side in new[] {-1,1})
        {
            Put("screen."+side,510,new(3.47f*side,0,-2.14f),-side*.88f,new(.94f));
            Put("bamboo."+side,566,new(2.62f*side,.005f,-2.79f),-side*.45f,new(.54f));
            Put("lantern."+side,567,new(1.81f*side,.012f,-2.06f),-side*.3f,new(1.12f));
            Put("welcome."+side,567,new(2.18f*side,.004f,1.67f),side*.4f,new(.86f));
        }
        return [..props];
    }
    internal static readonly Vector3 PromptCenter=new(0,1.175f,-1.49f);
    internal static readonly Vector3 HandCenter=new(0,1.014f,1.035f);
    internal static readonly Vector3 ControlsCenter=new(0,.930f,.246f);
    internal static readonly Vector3 KittyCenter=new(0,1.015f,-1.105f);
    internal static readonly Vector3 PlayCenter=new(0,.927f,-.359f);

    // The full score table lives in Tataru. Keep only the current instruction at the far rim.
    private static string Points(int n) => n.ToString("+0;-0;0");
    internal static string Prompt(TableSession table,Round r)
    {
        string status=r.Step switch
        {
            Step.Finished => $"{(r.Won(0)?"胜利":"落败")}　{(r.Spring==Bonus.Spring?"春天　":r.Spring==Bonus.CounterSpring?"反春　":"")}本局 {Points(r.Score(0))} 分",
            Step.Bidding => r.IsHumanTurn?"请叫分":$"{table.SeatName(r.Turn)}正在叫分",
            _ when r.IsHumanTurn && r.Lead.Empty => "轮到你领出",
            _ when r.IsHumanTurn => $"轮到你出牌　跟{table.SeatName(r.LeadSeat)}的{r.Lead.Label}",
            _ => $"{table.SeatName(r.Turn)}正在出牌"
        };
        if(table.MyPlay && table.Selected!=0 && table.Notice.Length==0)
            status=table.Selection.Empty?"所选手牌无法组成牌型":$"已选  {table.Selection.Label}　{table.Selection.Count}张"+(table.CanPlay?"":"　未压过上家");
        if(table.Notice.Length>0)status=table.Notice;
        if(table.WaitMessage.Length!=0)status=table.WaitMessage;
        if(table.Layer==Layer.ConfirmLeave)status="离开将结束本次牌局";
        if(table.Folded)status="已暂时离座　点击牌桌继续";
        return status;
    }
    private static void Sign(SceneFrame f,string text)
    {
        var sign=Plane(PromptCenter,1.98f,.212f,0,-.86f);
        f.Add(sign.Board("prompt.rim",0xbe904c,.029f));
        var inner=sign with {Center=sign.Center+sign.Normal*.017f,Width=sign.Width-.022f,Height=sign.Height-.022f};
        f.Add(inner.Board("prompt",Indigo,.009f));
        f.Marks.Add(new(text,inner.Center+sign.Normal*.007f,Ink.Gold,20,1.89f,"prompt"));
    }
    internal static SceneFrame Build(TableSession table, int hover = -1)
    {
        var f = new SceneFrame(); f.Models.AddRange(Furnishings);
        if (table.Place == Place.Ready || table.Folded)
        {
            for(int i=0;i<3;i++) Back(f,"deck."+i,Plane(new((i-1)*.17f,.891f,-.005f),.16f,.24f,(i-1)*.16f),.076f);
            if(table.Folded) Sign(f,table.Layer==Layer.ConfirmLeave?"离开将结束本次牌局":"已暂时离座");
            f.Mark(table.Folded?"点击牌桌继续":"点击牌桌入座",new(0,1.24f,0),Ink.Gold,21);
            if(table.Layer!=Layer.ConfirmLeave) f.Targets.Add(new(new(Op.Deal),Plane(new(0,.85f,0),1.76f,1.94f),12));
            if(table.Layer!=Layer.ConfirmLeave) f.Targets.Add(new(new(Op.Deal),Plane(Room.Player.Position+new Vector3(0,.60f,0),.85f,1.16f,0,-.35f),8));
            if(table.Layer==Layer.ConfirmLeave) Buttons(f,[("继续",new(Op.Back)),("离开",new(Op.AcceptLeave))]);
            else Token(f,"exit","离场",new(table.Folded?Op.Leave:Op.AcceptLeave),1.045f,.06f,.31f,0x632f2d);
            return f;
        }
        if(table.Place==Place.Seated && table.Round==null)
        {
            Sign(f,table.WaitMessage);
            Token(f,"view","回正",new(Op.View),-.571f,KittyCenter.Z,.306f,0x2c4856);
            if(table.Layer==Layer.ConfirmLeave) Buttons(f,[("继续",new(Op.Back)),("离开",new(Op.AcceptLeave))]);
            else Token(f,"exit","离场",new(Op.Leave),.571f,KittyCenter.Z,.306f,0x632f2d);
            return f;
        }
        if (table.Place != Place.Seated || table.Round is not { } r) return f;
        Sign(f,Prompt(table,r));
        var hand = table.Hand;
        AddRacks(f);
        for (var i = 0; i < hand.Length; i++)
        {
            int card=hand[i]; bool picked=(table.Selected & (1UL<<card))!=0;
            var plane=HandFace(i,hand.Length,picked,i==hover);
            var key="hand."+card;
            int start=f.Models.Count;
            CardArt.Add(f,key,plane,card,picked);
            f.Card(key,plane,start,Row.Hand,i,card);
            if(table.MyPlay)f.Targets.Add(new(new(Op.Card,i),plane,2,key));
        }
        foreach(var (seat,index) in new[]{(Room.Left,Round.Left),(Room.Right,Round.Right)})
        {
            var outward=Vector3.Normalize(new Vector3(seat.Position.X,0,seat.Position.Z));
            var tangent=Vector3.Cross(Vector3.UnitY,outward);
            int visible=Math.Min(r.Count(index),5);
            for(int i=0;i<visible;i++)
            {
                var offset=i-(visible-1)*.5f;
                var point=outward*(1.14f+.01f*MathF.Abs(offset)) + tangent*offset*.058f + new Vector3(0,.919f+i*.003f,0);
                var face=Plane(point,.103f,.145f,seat.Yaw+offset*.08f,-.36f);
                string key=$"back.{index}.{i}";
                int start=f.Models.Count;
                Back(f,key,face);
                f.Card(key,face,start,Row.Opponent,i);
            }
        }
        var bottom=Cards.Descending(r.Bottom).ToArray();
        for(int i=0;i<3;i++)
        {
            var face=Plane(KittyCenter+new Vector3((i-1)*.19f,0,0),.166f,.254f,0,-.72f);
            int start=f.Models.Count;
            var key=(bottom.Length==0?"covered.":"kitty.")+i;
            if(bottom.Length==0) Back(f,key,face);
            else CardArt.Add(f,key,face,bottom[i],false);
            f.Card(key,face,start,Row.Kitty,i,bottom.Length==0?-1:bottom[i]);
        }
        if (!r.Lead.Empty)
        {
            // Long sets use two rows, never a compressed strip with illegible rank and suit.
            var cards=Cards.Descending(r.Lead.Bits).ToArray();
            for(int i=0;i<cards.Length;i++)
            {
                int start=f.Models.Count;
                var key="play."+cards[i];
                var face=PlayFace(i,cards.Length);
                CardArt.Add(f,key,face,cards[i],false);
                f.Card(key,face,start,Row.Play,i,cards[i]);
            }
        }
        Token(f,"view","回正",new(Op.View),-.571f,KittyCenter.Z,.306f,0x2c4856);
        if (table.Layer==Layer.ConfirmLeave)
            Buttons(f,[("继续",new(Op.Back)),("离开",new(Op.AcceptLeave))]);
        else if (r.Step == Step.Finished) Buttons(f,table.CanNext?[("再来一局",new(Op.Next)),("离开",new(Op.AcceptLeave))]:[("离开",new(Op.AcceptLeave))]);
        else
        {
            Token(f,"exit","离场",new(Op.Leave),.571f,KittyCenter.Z,.306f,0x632f2d);
            if (r.IsHumanTurn && r.Step==Step.Bidding)
            {
                var options=new List<(string,Command)>{("不叫",new(Op.Bid,0))};
                for(int i=r.Bid+1;i<=3;i++) options.Add(($"{i}分",new(Op.Bid,i)));
                Buttons(f,options);
            }
            else if(table.MyPlay)
            {
                var buttons=new List<(string,Command)>();
                if(r.CanPass)buttons.Add(("不出",new(Op.Pass)));
                buttons.Add(("提示",new(Op.Hint)));
                if(table.Selected!=0) buttons.Add(("重选",new(Op.Clear)));
                buttons.Add(("出牌",new(Op.Play)));
                Buttons(f,buttons);
            }
        }
        return f;
    }
    internal static Face PlayFace(int i,int length)
    {
        bool split=length>12;
        int columns=split?(length+1)/2:length;
        int row=i/columns, count=Math.Min(columns,length-row*columns);
        float spacing=Math.Min(split?.153f:.175f,1.76f/Math.Max(1,count-1));
        float z=!split?PlayCenter.Z:row==0?-.628f:-.147f;
        return Plane(new((i%columns-(count-1)*.5f)*spacing,PlayCenter.Y,z),spacing*.90f,split?.177f:.235f,0,-.85f);
    }
    // Follow the curved lower edge of the hand. The rack stays on the felt when
    // individual cards rise and when the player looks across from the far seat.
    private static float Curve(float x)=>-.145f*x*x;
    private static void AddRacks(SceneFrame f)
    {
        void Rail(string key,float x,float z,float yaw,float width,float top,float depth)
        {
            var face=Plane(new(x,(top+TableHeight)/2,z),width,top-TableHeight,yaw,0);
            f.Add(face.Board(key,0x452f27,depth));
            var lip=face with {Center=new(x,top-.015f,z),Height=.006f};
            f.Add(lip.Board(key+".trim",Gold,depth+.003f));
        }
        const int sections=7;
        const float span=2.116f;
        for(int i=0;i<sections;i++)
        {
            float a=span*(i/(float)sections-.5f),b=span*((i+1)/(float)sections-.5f);
            float dz=Curve(b)-Curve(a);
            Rail("rack."+i,(a+b)*.5f,HandCenter.Z+.078f+(Curve(a)+Curve(b))*.5f,
                MathF.Atan2(-dz,b-a),MathF.Sqrt((b-a)*(b-a)+dz*dz)+.009f,.919f,.068f);
        }
        Rail("rack.kitty",0,KittyCenter.Z+.083f,0,.57f,.923f,.048f);
    }
    internal static Face HandFace(int i,int length,bool selected,bool hover)
    {
        float index=i-(length-1)*.5f, spacing=Math.Min(.185f,2.008f/Math.Max(1,length-1));
        float x=index*spacing;
        float lift=selected?.051f:hover?.013f:0;
        return Plane(HandCenter+new Vector3(x,lift,Curve(x)-lift*.15f),spacing*.903f,.253f,-x*.068f,-.66f);
    }
    private static void Back(SceneFrame f,string key,Face face,float depth=.011f)
    {
        f.Add(face.Board(key,CardArt.Navy,depth));
        CardArt.Reverse(f,key,face,depth,false);
    }
    private static void Token(SceneFrame f,string key,string text,Command command,float x,float z,float width,uint tint)
    {
        var face=Plane(new(x,ControlsCenter.Y,z),width,.154f,0,-.92f);
        f.Add(face.Board(key,tint,.027f));
        f.Marks.Add(new(text,face.Center+face.Normal*.017f,tint==Jade?Ink.Gold:Ink.Light,19,width*.94f,key));
        f.Targets.Add(new(command,face,3));
    }
    private static void Buttons(SceneFrame f,IReadOnlyList<(string Text,Command Command)> items)
    {
        for(int i=0;i<items.Count;i++)
        {
            var option=items[i];
            bool main=option.Command.Op is Op.Play or Op.Next || option.Command is { Op:Op.Bid,Value:3 };
            Token(f,"move."+option.Command.Op+"."+option.Command.Value,option.Text,option.Command,(i-(items.Count-1)*.5f)*.405f,ControlsCenter.Z,.36f,main?Jade:Indigo);
        }
    }
}
