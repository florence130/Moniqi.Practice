using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DsrEncounterIncomingHookTests
{
    [TestCase(true)] [TestCase(false)]
    public void OriginalRaidwideKeepsItsMarkHitRecipientsAndHasOneReleaseOwner(bool takeOwnership)
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};
        fake.Timeline.Clock=()=>game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        void Frame()=>fake.Frame(.025f,game.Tick);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
        var resolver=new Resolver(takeOwnership);var scenario=new DsrScenario(DsrStart.P1Knights,()=>true,resolver);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,19));Frame();
        Assert.That(resolver.StartupBots,Is.EqualTo(7));
        Assert.That(game.World.Party.AllMembers().OfType<SimPartyNpc>().All(bot=>!bot.AiEnabled),Is.True);
        while(scenario.Encounter.Time<10)Frame();
        Assert.That(resolver.Preparations,Is.EqualTo(1));Assert.That(resolver.Releases,Is.EqualTo(1));
        var row=fake.Timeline.Rows.Single(r=>r["kind"]=="ability"&&r["id"]=="25300");
        Assert.That(row["actor"],Is.EqualTo(resolver.Source.ToString("X8")));
        Assert.That(row["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries),Is.EquivalentTo(resolver.Hits.Select(id=>id.ToString("X8"))));
        Assert.That(resolver.Hits,Has.Length.EqualTo(8));
    }

    private sealed class Resolver(bool own):IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal int Preparations,Releases,StartupBots;internal uint Source;internal uint[] Hits=[];
        public void ConfigurePartyAtStart(SimWorld world)
        {
            var bots=world.Party.AllMembers().OfType<SimPartyNpc>().ToArray();StartupBots=bots.Length;
            foreach(var bot in bots)bot.AiEnabled=false;
        }
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,AnoMech.Scenarios.Dsr.Rules.Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId!=25300||cue.Kind!="CastStart")return;
            Preparations++;Source=context.Caster.EntityId;Hits=context.Hits.Select(t=>t.EntityId).ToArray();
            Assert.That(context.Outcomes.Select(o=>o.Target.EntityId),Is.EquivalentTo(Hits));
            Assert.That(context.Outcomes.All(o=>o.VisualHit&&o.Damage==null&&o.Push==null&&!o.Dodged&&o.StatusGains.Count==0),Is.True);
            context.RegisterExternalResponse(()=>
            {
                Releases++;
                if(!own)return EnemyActionResponseDisposition.Fallback;
                context.Caster.Casting.NativeActionEffect(25300,.6f,25300,0,ActionType.Action,0,
                    position:context.Caster.Position,animationTargetId:context.Caster.GameObjectId,
                    targets:context.Hits.Select(t=>new ActionEffectTarget(t.GameObjectId,[ActionEffectEntry.ActionMarker(25300)])).ToArray());
                return EnemyActionResponseDisposition.Owned;
            });
        }
    }
}
