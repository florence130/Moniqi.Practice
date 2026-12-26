using System.Linq;
using System.Security.Cryptography;

namespace Starlit.Online;

// One authoritative Round, shared with offline play. Guests never run a second dealing or scoring path.
internal sealed class Match(Guid owner,string alias,bool allowBot,Func<int,int>? random=null)
{
    private readonly Guid[] people=[owner,Guid.Empty,Guid.Empty];
    private readonly string[] names=[alias,Round.Names[1],Round.Names[2]];
    private readonly TableAvatar?[] avatars = new TableAvatar?[3];
    private readonly bool[] ready=new bool[3];
    private readonly int[] totals=new int[3];
    private int number=1;
    private double botTime;
    internal Round? Game {get;private set;}
    internal int Seat(Guid id)=>id==Guid.Empty?-1:Array.IndexOf(people,id);
    internal bool CanStart=>Game==null && people.Count(x=>x!=Guid.Empty)>=(allowBot?2:3) &&
        Enumerable.Range(0,3).All(i=>people[i]==Guid.Empty || ready[i]);
    internal bool Join(Guid peer,string name)
    {
        if(!Names.Valid(name) || peer==Guid.Empty || Seat(peer)!=-1 || Game!=null)return false;
        int index=Array.IndexOf(people,Guid.Empty);if(index<1)return false;
        people[index]=peer;names[index]=name;ready[index]=false;return true;
    }
    internal bool Release(Guid peer)
    {
        int seat=Seat(peer);if(seat<1)return false;
        avatars[seat]=null;people[seat]=Guid.Empty;ready[seat]=false;names[seat]=Round.Names[seat];return true;
    }
    internal TableView View(Guid who)
    {
        int seat=Seat(who);if(seat<0)throw new InvalidOperationException("Seat no longer present.");
        var seats=Enumerable.Range(0,3).Select(i=>(seat+i)%3).Select(i=>new Player(names[i],people[i]!=Guid.Empty,ready[i],i==0,avatars[i])).ToArray();
        return new(seats,Game==null?null:SeatSnapshot.For(Game,number,totals,seat));
    }
    // A refresh or a new arrival receives held expressions, never a past one-shot.
    internal void ForgetGestures()
    {
        for (int i = 0; i < avatars.Length; ++i) avatars[i] = avatars[i]?.Held();
    }
    private void Changed()
    {
        var r=Game!;
        botTime=r.Step==Step.Bidding?1.05:1.18;
        if(r.Step==Step.Finished)for(int i=0;i<3;i++)totals[i]+=r.Score(i);
    }
    internal bool Apply(Guid actor,Request command)
    {
        int seat=Seat(actor);if(seat<0)return false;
        if(command.Action=="avatar")
        {
            if(command.Avatar is not { } avatar || !avatar.Valid())return false;
            var previous=avatars[seat];
            if(previous!=null && (avatar.GestureId < previous.GestureId ||
                avatar.Motion.Gesture!=0 && avatar.GestureId==previous.GestureId))return false;
            avatars[seat]=avatar;
            return true;
        }
        if(Game==null)
        {
            if(command.Action is "ready" or "away"){ready[seat]=command.Action=="ready";return true;}
            if(command.Action!="start" || actor!=owner || !CanStart)return false;
            Game=new Round(random??RandomNumberGenerator.GetInt32);Changed();return true;
        }
        if(command.Revision!=Game.Revision)return false;
        bool changed=command.Action switch
        {
            "bid"=>Game.Call(seat,command.Bid),
            "pass"=>Game.Pass(seat),
            "play"=>Game.Play(seat,command.Cards),
            "next" when actor==owner=>Game.Next(),
            _=>false
        };
        if(!changed)return false;
        if(command.Action=="next")number++;
        Changed();return true;
    }
    internal bool Tick(double delta)
    {
        if(Game is not {Step:not Step.Finished} r || people[r.Turn]!=Guid.Empty || (botTime-=Math.Clamp(delta,0,.25))>0)return false;
        if(!r.Act())return false;Changed();return true;
    }
}
