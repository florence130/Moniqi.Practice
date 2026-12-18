using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    internal bool SourceOwnsP1Support { get; set; }
    internal enum P1SupportState { Planned, Pending, CommandConfirmed, Missed, Skipped }
    internal enum P1AxisKind { Support, RaidBuff, PersonalBurst }
    internal sealed record P1SupportStep(string Key, uint Job, uint Action, PartyRole Role, float From, float Until,
        Move? Move = null, PartyRole? RecipientRole = null, uint BossBase = 0, int Flow = 0, bool Recovery = false, bool PreparationGcd = false,
        P1AxisKind Axis = P1AxisKind.Support, ushort ExpectedStatus = 0, int ProviderIndex = -1, float? PreferredUntil = null, bool ExactRole = false, int ReferenceGcd = -1, float? ReferenceAt = null, string? Adaptation = null)
    { public float Preferred => From; }
    internal sealed class P1SupportEntry(P1SupportStep step, ActionActorSnapshot? owner, uint action)
    {
        public P1SupportStep Step { get; } = step;
        public ActionActorSnapshot? Owner { get; } = owner;
        public uint Action { get; } = action;
        public uint? SelectedAction { get; set; }
        public ActionActorSnapshot? ReservedRecipient { get; set; }
        public uint InputAction => SelectedAction ?? Action;
        public string? Deviation { get; set; } = step.Adaptation;
        public P1SupportState State { get; set; } = P1SupportState.Planned;
        public string Reason { get; set; } = "Fixed phase window; original resources and actual target required";
        public float? SubmittedAt { get; set; }
        public float? ConfirmedAt { get; set; }
        public float? CastReleasedAt { get; set; }
        public Func<bool>? Released { get; set; }
        public Func<bool>? Confirmed { get; set; }
        public Func<bool>? Failed { get; set; }
        public Func<bool>? Current { get; set; }
        public Vector3? GroundPosition { get; set; }
        public ActionActorSnapshot[] AxisRecipients { get; set; } = [];
        public int AxisRosterCount { get; set; }
        public string AxisCoverage { get; set; } = "NotSubmitted";
        public int AxisCoveredRecipients { get; set; }
        public float? AxisCoverageAt { get; set; }
        public readonly Dictionary<SimCharacter, (SimStatus Status, long Revision)> AxisStatusLeases = [];
    }
    internal sealed record P1SupportReservation(P1SupportEntry Entry, int Revision, Func<bool> Current);
    private const uint P1Adelphel = DragonsongConstants.BNpcBaseId.SerAdelphel;
    private const uint P1Grinnaux = DragonsongConstants.BNpcBaseId.SerGrinnaux;
    internal static readonly float[] P1SupportSnapshots = [9.85f, 23.31f, 26.35f, 28f, 28.6f, 44.87f, 51.95f, 60.64f, 68.84f, 88.62f, 101.89f, 121.97f];
    internal static IReadOnlyList<P1SupportStep> P1SupportSteps { get; } = new P1SupportStep[]
    {
        // TH9 fight 12: the Grinnaux holder used Rampart at 1.516, Camouflage at 2.496 and
        // Heart of Corundum at 11.911. The Adelphel holder used Rampart at 6.067.
        new("p1-opening-ot-rampart",19,7531,PartyRole.OffTank,.75f,2.2f),
        new("p1-opening-ot-bulwark",19,22,PartyRole.OffTank,1.9f,6.5f),
        new("p1-opening-mt-rampart",21,7531,PartyRole.MainTank,5,7.1f),
        new("p1-opening-ot-sheltron",19,25746,PartyRole.OffTank,10.6f,13.1f),
        // The second melee can Feint Adelphel on the first Holy. The other melee retains Feint for Grinnaux.
        new("p1-holy1-second-melee-feint",0,7549,PartyRole.MeleeDpsB,6.15f,9f,BossBase:P1Adelphel,ExactRole:true),
        new("p1-holy1-veil",19,3540,PartyRole.OffTank,4,8),
        new("p1-holy1-reprisal",0,0,PartyRole.MainTank,6,8.5f,Move.Reprisal,BossBase:P1Adelphel),
        new("p1-slash-ranged",0,0,PartyRole.PhysRangedDps,39.8f,41.7f,Move.RangedParty),
        new("p1-bash-holmgang",21,43,PartyRole.MainTank,20.5f,22.4f),
        new("p1-blaze-shake",21,7388,PartyRole.MainTank,17.8f,23f),
        // Holmgang leaves the WAR at 1 HP on the final Bladedance. Retain the existing Equilibrium
        // use for that HP loss instead of spending it on the earlier recoverable autos.
        new("p1-bash-equilibrium",21,3552,PartyRole.MainTank,30.7f,33.5f),
        new("p1-bash-bloodwhetting",21,25751,PartyRole.MainTank,28.8f,30.5f),
        new("p1-holy2-tetragrammaton",24,3570,PartyRole.RegenHealer,52f,59.6f),
        new("p1-holy2-lustrate",28,189,PartyRole.ShieldHealer,52f,59.6f,Flow:1),
        new("p1-holy2-aquaveil",24,25861,PartyRole.RegenHealer,54.5f,58.5f,RecipientRole:PartyRole.MeleeDpsB),
        new("p1-holy2-intervention",19,7382,PartyRole.OffTank,54.8f,58.8f,RecipientRole:PartyRole.MeleeDpsB),
        new("p1-holy2-bloodwhetting",21,25751,PartyRole.MainTank,56,60),
        new("p1-late-autos-sentinel",19,17,PartyRole.OffTank,76,80),
        new("p1-heavensflame-intervention",19,7382,PartyRole.OffTank,82.5f,85.5f,RecipientRole:PartyRole.MeleeDpsB),
        new("p1-opening-panhaima",40,24311,PartyRole.ShieldHealer,2.7f,7.4f),
        new("p1-blaze-kerachole",40,24298,PartyRole.ShieldHealer,20f,25.5f),
        new("p1-blaze-ixochole",40,24299,PartyRole.ShieldHealer,29.5f,34f,Recovery:true),
        new("p1-second-holy-kerachole",40,24298,PartyRole.ShieldHealer,54.2f,59f),
        // Apply Holos while stacked, even at full HP. Wait for the return from knockback to heal.
        new("p1-flame-physis",40,24302,PartyRole.ShieldHealer,78f,82f),
        new("p1-flame-holos",40,24310,PartyRole.ShieldHealer,81.5f,85f),
        new("p1-flame-ixochole",40,24299,PartyRole.ShieldHealer,90.5f,94f,Recovery:true),
        new("p1-third-holy-kerachole",40,24298,PartyRole.ShieldHealer,91f,97f),
        new("p1-blaze-aspected-helios",33,3601,PartyRole.RegenHealer,13.5f,18.8f,Recovery:true,ReferenceGcd:0,ReferenceAt:16.3f),
        new("p1-after-blaze-aspected-helios",33,3601,PartyRole.RegenHealer,27.5f,32f,Recovery:true,ReferenceGcd:1,ReferenceAt:29.6f),
        new("p1-slash-aspected-helios",33,3601,PartyRole.RegenHealer,39.8f,44f,Recovery:true,ReferenceGcd:2,ReferenceAt:42.3f),
        new("p1-push-aspected-helios",33,3601,PartyRole.RegenHealer,52f,57f,Recovery:true,ReferenceGcd:3,ReferenceAt:54.4f),
        new("p1-holy2-aspected-helios",33,3601,PartyRole.RegenHealer,60.9f,65f,Recovery:true,ReferenceGcd:4,ReferenceAt:62.9f),
        new("p1-post-execution-dignity",33,3614,PartyRole.RegenHealer,69f,74.5f,RecipientRole:PartyRole.MainTank,Recovery:true),
        new("p1-holy3-aspected-helios",33,3601,PartyRole.RegenHealer,101.9f,105f,Recovery:true,ReferenceGcd:5,ReferenceAt:102.6f),
        new("p1-holy4-aspected-helios",33,3601,PartyRole.RegenHealer,117f,120.5f,Recovery:true,ReferenceGcd:6,ReferenceAt:119.8f),
        new("p1-heavensflame-coat",42,34685,PartyRole.CasterDps,82f,86f),
        new("p1-heavensflame-aegis",27,25799,PartyRole.CasterDps,79f,85f),
        new("p1-heavensflame-crest",39,24404,PartyRole.MeleeDpsA,85f,87.5f),
        new("p1-heavensflame-shade-shift",30,2241,PartyRole.MeleeDpsA,82f,86f),
        new("p1-heavensflame-manaward",25,157,PartyRole.CasterDps,75,82),
        new("p1-heavensflame-earth",20,7394,PartyRole.MeleeDpsB,83.5f,87.5f),
        new("p1-heavensflame-tengentsu",34,36962,PartyRole.MeleeDpsA,86,88),
        new("p1-late-autos-vengeance",21,44,PartyRole.MainTank,79,83),
        new("p1-late-autos-bloodwhetting",21,25751,PartyRole.MainTank,85.5f,89),
        new("p1-late-autos-thrill",21,40,PartyRole.MainTank,94,98),
        new("p1-after-flame-sheltron",19,25746,PartyRole.OffTank,90f,93f),
        new("p1-after-flame-rampart",19,7531,PartyRole.OffTank,92f,95f),
        new("p1-holy3-soil",28,188,PartyRole.ShieldHealer,94.8f,99.5f,Flow:1),
        new("p1-final-holy-rampart",21,7531,PartyRole.MainTank,111,115),
        new("p1-final-autos-bloodwhetting",21,25751,PartyRole.MainTank,119.6f,121.6f),
        new("p1-opening-ot-reprisal",0,0,PartyRole.OffTank,7.8f,9.5f,Move.Reprisal,BossBase:P1Grinnaux),
        // The second melee in TH9 fight 12 used Bloodbath before Heavensblaze and Second Wind after it.
        new("p1-blaze-bloodbath",0,7542,PartyRole.MeleeDpsB,24.3f,26.1f,ExactRole:true),
        new("p1-blaze-second-wind",0,7541,PartyRole.MeleeDpsB,29.1f,31.3f,ExactRole:true),
        new("p1-slash-feint",0,0,PartyRole.MeleeDpsA,42.1f,44.2f,Move.Feint,BossBase:P1Grinnaux),
        new("p1-holy2-addle",0,0,PartyRole.CasterDps,56,58.7f,Move.Addle,BossBase:P1Adelphel),
        new("p1-execution-hallowed",19,30,PartyRole.OffTank,61,68,Adaptation:"First legal weave after Holy, retaining the original ten-second invulnerability through Execution"),
        new("p1-late-knights-holy3-veil",19,3540,PartyRole.OffTank,95,100),
        new("p1-late-knights-holy3-reprisal",0,0,PartyRole.MainTank,95,100,Move.Reprisal,BossBase:P1Adelphel),
        new("p1-late-knights-holy4-shake",21,7388,PartyRole.MainTank,116,119.5f),
        new("p1-late-knights-holy4-reprisal",0,0,PartyRole.OffTank,117,120,Move.Reprisal,BossBase:P1Adelphel),
    }.Concat(P1ReferenceGcdSteps()).Concat(P1ReferenceAbilitySteps()).Concat(P1RaidBuffSteps()).Concat(P1ResistanceSteps()).ToArray();
    private readonly Dictionary<SimCharacter,ActionActorSnapshot> p1OutputTargets = [];
    private int p1OutputGeneration = -1;
    internal SimEnemy SelectP1OutputTarget(SimWorld world, SimCharacter source, SimEnemy[] candidates, bool melee)
    {
        if(p1OutputGeneration!=PhaseGeneration){p1OutputTargets.Clear();p1OutputGeneration=PhaseGeneration;}
        static double HealthRatio(SimEnemy enemy) => enemy.Health / (double)Math.Max(1u, enemy.MaxHealth);
        bool Reachable(SimEnemy target) => Vector3.Distance(source.Position, target.Position) <=
            (melee ? 3f : 25f) + source.HitboxRadius + target.HitboxRadius;

        var preferred = candidates[0];
        // Grinnaux stays in the arena during both Slashes and the wall charges. Leave enough
        // of his health for those forced attacks before returning to ordinary HP balancing.
        if (LogTime(world) is >= 10f and < 38.4f && candidates.Length == 2 &&
            candidates.FirstOrDefault(e => e.BNpcBaseId == P1Adelphel) is { } sword &&
            candidates.FirstOrDefault(e => e.BNpcBaseId == P1Grinnaux) is { } axe &&
            HealthRatio(sword) > .35 && Reachable(sword) && HealthRatio(axe) - HealthRatio(sword) < .30)
        {
            if (ActionActorSnapshot.Capture(sword) is { } selected) p1OutputTargets[source] = selected;
            return sword;
        }

        var highest = HealthRatio(preferred);
        if (p1OutputTargets.TryGetValue(source, out var prior) && prior.IsCurrent && prior.Actor is SimEnemy previous &&
            candidates.Contains(previous) && Reachable(previous) &&
            highest - HealthRatio(previous) <= (highest < .20 ? Math.Min(.015, highest * .10) : .10))
            return previous;
        bool AboveReserve(SimEnemy enemy)=>enemy.Health/(double)Math.Max(1u,enemy.MaxHealth)>.15;
        if(!Reachable(preferred)&&candidates.FirstOrDefault(e=>Reachable(e)&&AboveReserve(e)) is{} nearby)
            preferred=nearby;
        else if(melee&&!Reachable(preferred))
        {
            bool RangedReachable(SimEnemy enemy)=>Vector3.Distance(source.Position,enemy.Position)<=20f+source.HitboxRadius+enemy.HitboxRadius;
            if(!RangedReachable(preferred)&&candidates.FirstOrDefault(e=>RangedReachable(e)&&AboveReserve(e)) is{} ranged)
                preferred=ranged;
        }
        if(ActionActorSnapshot.Capture(preferred) is{} snapshot)p1OutputTargets[source]=snapshot;
        return preferred;
    }

    private readonly List<P1SupportEntry> p1SupportEntries = [];
    private int p1SupportGeneration = -1, p1SupportRevision;
    private DamageEventContext? p1SupportContext;
    private ActionActorSnapshot? p1SupportPlayer;
    private float p1SupportClock = float.NegativeInfinity;
    internal object P1SupportSnapshot => new { Profile=P1ReferenceProfile, Revision=p1SupportRevision,
        Entries=p1SupportEntries.Select(e=>new { e.Step.Key,e.Action,e.Step.From,e.Step.Until,e.Step.PreparationGcd,
            Purpose=e.Step.Axis.ToString(),e.Step.ExpectedStatus,e.Step.PreferredUntil,e.Step.ReferenceGcd,e.Step.ReferenceAt,e.InputAction,e.Deviation,
            Owner=e.Owner?.EntityId,State=e.State.ToString(),e.Reason,e.SubmittedAt,e.CastReleasedAt,e.ConfirmedAt,e.GroundPosition,
            e.AxisCoverage,e.AxisCoveredRecipients,AxisExpectedRecipients=e.AxisRecipients.Length,e.AxisRosterCount,e.AxisCoverageAt,
            EffectSettlement="Original effect receipts; command confirmation does not assert HP/shield coverage" }).ToArray() };
    private bool P1Enabled(SimWorld world) => SourceOwnsP1Support && SourceOwnsActions && phase=="P1" && ReferenceEquals(Of(world),this);
    private static uint P1Job(SimCharacter actor) => actor is SimPartyNpc bot ? bot.ClassJob : (uint?)(actor.Proxy?.ClassJob)??0;
    private bool P1Eligible(SimWorld world, ActionActorSnapshot? owner) => owner is {IsCurrent:true} &&
        world.Party.AllMembers().Contains(owner.Actor) && (owner.Actor is SimPartyNpc bot && bot.AiEnabled && world.Party.IsBotDriven(bot) ||
        p1SupportPlayer is {IsCurrent:true} player && ReferenceEquals(owner.Actor,player.Actor) && owner.LifeRevision==player.LifeRevision);
    internal void SetP1PlayerSupportOwner(SimWorld world, SimPlayer? player)
    {
        var next=P1Enabled(world)&&ReferenceEquals(world.Party.Player,player)&&player!=null?ActionActorSnapshot.Capture(player):null;
        if(next?.Actor==p1SupportPlayer?.Actor&&next?.LifeRevision==p1SupportPlayer?.LifeRevision)return;
        p1SupportPlayer=next;
        // Only unsubmitted ownership may change when explicitly enabled AI joins late.
        for(var i=0;i<p1SupportEntries.Count;i++)
            if(p1SupportEntries[i] is {State:P1SupportState.Planned,SubmittedAt:null} entry)p1SupportEntries[i]=AssignP1(world,entry.Step);
    }
    // TH9 fight 12 keeps the same knight on each tank for the entire phase. The axe holder
    // immunes the Bash and Bladedance, and the sword holder takes Execution and Benediction.
    internal static bool P1ReferenceTankPair(SimWorld world) => Of(world) is
        { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
        world.Party.Get(PartyRole.MainTank) is { } sword && P1Job(sword) is 21 or 32 or 37 &&
        world.Party.Get(PartyRole.OffTank) is { } axe && P1Job(axe) == 19;

    internal static PartyRole P1ExecutionTank(SimWorld world) => P1ReferenceTankPair(world) ? PartyRole.MainTank : PartyRole.OffTank;
    internal static PartyRole P1BashTank(SimWorld world) => P1ReferenceTankPair(world) ? PartyRole.OffTank : PartyRole.MainTank;

    internal static IEnumerable<P1SupportStep> P1PartySteps(SimWorld world)
    {
        var executionRole = P1ExecutionTank(world);
        var steps = P1SupportSteps.Select(step => step.Key switch
        {
            "p1-post-execution-dignity" => step with { RecipientRole = executionRole },
            "p1-ref-benediction" => step with { RecipientRole = executionRole, Until = 75.5f, Recovery = true },
            _ => step,
        });
        if (executionRole == PartyRole.OffTank)
            return steps.Select(step => step.Key switch
            {
                "p1-blaze-shake" or "p1-late-knights-holy4-shake" when world.Party.Get(PartyRole.MainTank) is { } mt && P1Job(mt) != 21 =>
                    step with { Job = 0, Action = 0, Move = Move.TankParty, ExactRole = true },
                "p1-holy1-veil" when world.Party.Get(PartyRole.OffTank) is { } ot && P1Job(ot) != 19 =>
                    step with { Job = 0, Action = 0, Move = Move.TankParty, ExactRole = true },
                "p1-execution-hallowed" when world.Party.Get(PartyRole.OffTank) is { } executionTank && P1Job(executionTank) != 19 =>
                    step with { Job = 0, Action = 0, Move = Move.Invulnerability, ExactRole = true, From = 63.2f, Until = 66.5f },
                "p1-bash-holmgang" => step with { Job = 0, Action = 0, Move = Move.Invulnerability, ExactRole = true },
                "p1-opening-ot-bulwark" when world.Party.Get(PartyRole.OffTank) is { } off && P1Job(off) != 19 =>
                    step with { Job = 0, Action = 0, Move = Move.Major, ExactRole = true, From = 15f, Until = 18f },
                "p1-opening-ot-sheltron" => step with { Job = 0, Action = 0, Move = Move.Short, ExactRole = true, From = 23.5f, Until = 26.5f },
                "p1-after-flame-sheltron" => step with { Job = 0, Action = 0, Move = Move.Short, ExactRole = true },
                "p1-late-autos-sentinel" when world.Party.Get(PartyRole.OffTank) is { } late && P1Job(late) != 19 =>
                    step with { Job = 0, Action = 0, Move = P1Job(late) == 21 ? Move.ThrillOfBattle : Move.SecondaryDefense, ExactRole = true },
                // With Paladin on the axe in the main seat, the opener is at 5–7 s.
                // Its 90 s Rampart cannot reliably weave in the off-tank's 92–95 s slot.
                "p1-after-flame-rampart" when world.Party.Get(PartyRole.MainTank) is { } axe && P1Job(axe) == 19 =>
                    step with { Role = PartyRole.MainTank, ExactRole = true, From = 95f, Until = 102f },
                "p1-opening-ot-rampart" or "p1-opening-mt-rampart" or "p1-final-holy-rampart" => step with { Job = 0, Action = 7531, ExactRole = true },
                "p1-bash-bloodwhetting" or "p1-holy2-bloodwhetting" or "p1-late-autos-bloodwhetting" or "p1-final-autos-bloodwhetting" =>
                    step with { Job = 0, Action = 0, Move = Move.Short, ExactRole = true },
                "p1-late-autos-vengeance" => step with { Job = 0, Action = 0, Move = Move.Major, ExactRole = true },
                _ => step,
            });
        var alternativeMainTank = P1Job(world.Party.Get(PartyRole.MainTank)!) != 21;
        return steps.Select(step => step.Key switch
        {
            "p1-execution-hallowed" when alternativeMainTank => new("p1-execution-invulnerability",0,0,PartyRole.MainTank,63.2f,66.5f,Move.Invulnerability,ExactRole:true),
            "p1-opening-mt-rampart" or "p1-final-holy-rampart" when alternativeMainTank => step with { Job = 0, Action = 7531, ExactRole = true },
            "p1-blaze-shake" or "p1-late-knights-holy4-shake" when alternativeMainTank => step with { Job = 0, Action = 0, Move = Move.TankParty, ExactRole = true },
            "p1-bash-bloodwhetting" or "p1-holy2-bloodwhetting" or "p1-late-autos-bloodwhetting" or "p1-final-autos-bloodwhetting" when alternativeMainTank => step with { Job = 0, Action = 0, Move = Move.Short, ExactRole = true },
            "p1-late-autos-vengeance" when alternativeMainTank => step with { Job = 0, Action = 0, Move = Move.Major, ExactRole = true },
            "p1-bash-holmgang" => new("p1-bash-hallowed",19,30,PartyRole.OffTank,20.5f,22.4f),
            "p1-execution-hallowed" => new("p1-execution-holmgang",21,43,PartyRole.MainTank,63.2f,66.5f),
            "p1-ref-excog" => step with { RecipientRole = PartyRole.OffTank },
            // The axe swings at 77.6 and 92.8 can precede the delayed grants. Keep Sentinel
            // through the 89.8 swing and let Rampart bridge its expiry on the original recast.
            "p1-late-autos-sentinel" => step with { From = 74.75f },
            "p1-after-flame-rampart" => step with { From = 90.75f, Until = 93.5f },
            _ => step,
        }).Concat([
            new("p1-post-holy-sheltron",19,25746,PartyRole.OffTank,60.8f,63),
            new("p1-flame-sheltron",19,25746,PartyRole.OffTank,87.5f,90),
            new("p1-final-axe-bulwark",19,22,PartyRole.OffTank,104f,109f),
            new("p1-final-axe-sheltron",19,25746,PartyRole.OffTank,109.5f,113.5f),
        ]);
    }

    private P1SupportEntry AssignP1(SimWorld world,P1SupportStep step)
    {
        if(step.ProviderIndex>=0)return AssignP1RaidProvider(world,step);
        if (step.ExactRole)
        {
            var actorInSeat = world.Party.GetByJobSeat(step.Role);
            var owner = actorInSeat == null ? null : ActionActorSnapshot.Capture(actorInSeat);
            var action = step.Action != 0 ? step.Action : actorInSeat != null && step.Move is { } move ? Kit.For(P1Job(actorInSeat), move)?.ActionId ?? 0 : 0;
            return new(step, action != 0 && P1Eligible(world, owner) ? owner : null, action);
        }
        var actor=world.Party.AllMembers().Where(a=>P1Eligible(world,ActionActorSnapshot.Capture(a))&&
            (!step.PreparationGcd||a is SimPlayer)&&(step.Job>0?P1Job(a)==step.Job:Kit.For(P1Job(a),step.Move!.Value)!=null))
            .OrderBy(a=>(a as ISimPartyMember)?.Role==world.Party.SwapJobSeat(step.Role)?0:1).ThenBy(a=>(a as ISimPartyMember)?.Role).FirstOrDefault();
        return new(step,actor==null?null:ActionActorSnapshot.Capture(actor),step.Action!=0?step.Action:
            actor==null?0:Kit.For(P1Job(actor),step.Move!.Value)!.ActionId);
    }
    private bool P1PlanClock(SimWorld world,out float now)
    {
        now=LogTime(world)??float.NaN;
        if(!P1Enabled(world)||!float.IsFinite(now))return false;
        if(p1SupportGeneration!=PhaseGeneration||p1SupportContext!=world.DamageContext||now<p1SupportClock-.5f)
        {
            RetireP1SupportPlan();p1SupportEntries.Clear();p1SupportGeneration=PhaseGeneration;p1SupportContext=world.DamageContext;
            foreach(var step in P1PartySteps(world))p1SupportEntries.Add(AssignP1(world,step));
        }
        p1SupportClock=now;
        // Native party packets can finish after the first plan observation. Only an unsubmitted
        // opportunity may acquire a newly eligible owner, and only before its original deadline.
        // Do not change the plan revision: existing pending inputs retain their own actor/life.
        for(var i=0;i<p1SupportEntries.Count;i++)
        {
            var entry=p1SupportEntries[i];
            if(entry.State!=P1SupportState.Planned||entry.SubmittedAt!=null||now>entry.Step.Until||P1Eligible(world,entry.Owner))continue;
            var assigned=AssignP1(world,entry.Step);
            if(assigned.Owner==null)continue;
            assigned.Reason="Original owner became eligible before the unsubmitted opportunity expired";
            p1SupportEntries[i]=assigned;
        }
        foreach(var entry in p1SupportEntries)
        {
            if(entry.State is P1SupportState.CommandConfirmed or P1SupportState.Missed or P1SupportState.Skipped)continue;
            if(entry.State==P1SupportState.Pending)
            {
                if(entry.Failed?.Invoke()==true||!P1Eligible(world,entry.Owner))
                {entry.State=P1SupportState.Missed;entry.Reason="Original actor/input failed or changed life";}
                else
                {
                    if(entry.Step.ReferenceGcd>=0&&entry.Released?.Invoke()==true)entry.CastReleasedAt??=now;
                    if(entry.Confirmed?.Invoke()==true)
                    {entry.State=P1SupportState.CommandConfirmed;entry.ConfirmedAt=now;entry.Reason="Native command confirmed; original delayed effects remain authoritative";}
                    else if(now>entry.Step.Until+(entry.Step.ReferenceGcd>=0?6:2))
                    {entry.State=P1SupportState.Missed;entry.Reason="Native confirmation deadline missed; no replay";}
                }
            }
            else if(now>entry.Step.Until)
            {
                entry.State=P1SupportState.Missed;entry.Reason=entry.Owner==null?"No enabled original owner":"No legal original resource/target/weave in window; last admission: "+entry.Reason;
                Core.DiagnosticLog.Warn($"[P1SupportMiss] {entry.Step.Key} action={entry.Action} owner={entry.Owner?.EntityId} at={now:F3}: {entry.Reason}");
            }
        }
        ObserveP1AxisCoverage(world,now);
        return true;
    }
    internal bool HasUrgentP1Support(SimWorld world, SimPartyNpc source)
    {
        if (!P1Enabled(world) || LogTime(world) is not { } now) return false;
        return p1SupportEntries.Any(e => ReferenceEquals(e.Owner?.Actor, source) && e.State == P1SupportState.Planned &&
            e.Step.ReferenceGcd < 0 && e.Step.Axis == P1AxisKind.Support && e.Step.From <= now &&
            e.Step.Until >= now && e.Step.Until - now <= 1.3f);
    }

    internal IReadOnlyList<P1SupportEntry> PlannedP1Support(SimWorld world,SimCharacter source,out float now)
    {
        if(!P1PlanClock(world,out now))return [];
        var time=now;
        return p1SupportEntries.Where(e=>ReferenceEquals(e.Owner?.Actor,source)&&P1Eligible(world,e.Owner)&&e.State==P1SupportState.Planned&&
            time>=e.Step.From&&time<=e.Step.Until&&(e.Step.ReferenceGcd<0||IsNextP1ReferenceGcd(e,time))&&
            (e.Step.Key != "p1-ref-assize2" || time >= 45.4f || time < 44.87f && world.Party.AllMembers().Any(member =>
                member is { Dead: false, MaxHealth: > 0 } && P1Job(member) is not (19 or 21 or 32 or 37) &&
                P1RecoveryRatio(member) < .6m && Vector3.Distance(member.Position, source.Position) <= 15)))
            .OrderBy(e=>P1RecoveryGcdDue(e,time)?0:e.Step.ReferenceGcd>=0?1:2).ThenBy(e=>e.Step.Until).ToArray();
    }
    // Tengentsu and Riddle of Earth are personal. Give Intervention to the other melee
    // when exactly one has this planned cover; preserve the original D2 assignment on ties.
    internal static PartyRole HeavensflameInterventionRole(SimWorld world)
    {
        bool HasPersonal(PartyRole seat) => world.Party.Get(seat) is { } member && P1Job(member) is 20 or 34;
        return !HasPersonal(PartyRole.MeleeDpsA) && HasPersonal(PartyRole.MeleeDpsB)
            ? PartyRole.MeleeDpsA : PartyRole.MeleeDpsB;
    }

    internal static SimCharacter? HolyTwoAquaveilTarget(SimWorld world, SimCharacter source, float range)
    {
        var preferred = world.Party.Get(PartyRole.MeleeDpsB);
        if (DragonsongNumbers.P1Hit(DragonsongConstants.ActionId.HoliestOfHoly) is not { } hit) return preferred;
        return world.Party.ActiveMembers()
            .Where(member => member.Health < member.MaxHealth &&
                Vector3.Distance(source.Position, member.Position) <= range + source.HitboxRadius + member.HitboxRadius)
            .Select(member => (Member: member, Margin: (double)member.Health + member.ConfirmedShieldHp - hit.For(member)))
            .Where(candidate => candidate.Margin < 0)
            .OrderBy(candidate => candidate.Margin)
            .ThenBy(candidate => ReferenceEquals(candidate.Member, preferred) ? 0 : 1)
            .Select(candidate => candidate.Member).FirstOrDefault() ?? preferred;
    }

    private static bool IsHolyTwoRescue(P1SupportEntry entry) => entry.Step.Key is "p1-holy2-tetragrammaton" or "p1-holy2-lustrate";

    internal static SimCharacter? HolyTwoRescueTarget(SimWorld world, SimCharacter source, float range)
    {
        if (DragonsongNumbers.P1Hit(DragonsongConstants.ActionId.HoliestOfHoly) is not { } hit) return null;
        var lastWeave = Of(world)?.LogTime(world) is >= 56.6f and <= 59.6f;
        return world.Party.ActiveMembers().Where(member => member.IsAlive() && member.MaxHealth > 0 &&
                member.Health < (lastWeave ? .95m : .35m) * member.MaxHealth && Vector3.Distance(member.Position, source.Position) <= range + member.HitboxRadius + source.HitboxRadius)
            .Select(member => (Member: member, Deficit: (long)hit.For(member) - member.Health - member.ConfirmedShieldHp))
            .Where(patient => patient.Deficit > 0).OrderByDescending(patient => patient.Deficit)
            .Select(patient => patient.Member).FirstOrDefault();
    }

    internal bool TryP1SupportTarget(SimWorld world,SimCharacter source,P1SupportEntry entry,CombatJobActionMetadata metadata,out SimCharacter? target)
    {
        target=null;
        if(!P1Enabled(world)||!p1SupportEntries.Contains(entry)||!ReferenceEquals(entry.Owner?.Actor,source)||!P1Eligible(world,entry.Owner)||
            !metadata.HasTargetPermissions||metadata.ActionId!=entry.InputAction)return false;
        var hostile=metadata.CanTargetHostile&&!metadata.CanTargetSelf&&!metadata.CanTargetParty;
        var recipientRole = entry.Step.Key == "p1-heavensflame-intervention" ? HeavensflameInterventionRole(world) : entry.Step.RecipientRole;
        var rescues = IsHolyTwoRescue(entry);
        var candidate=entry.Step.Key == "p1-holy2-aquaveil" || rescues
            ? entry.State == P1SupportState.Pending ? (entry.ReservedRecipient is { IsCurrent: true } bound ? bound.Actor : null)
                : rescues ? HolyTwoRescueTarget(world, source, metadata.EffectiveRange) : HolyTwoAquaveilTarget(world,source,metadata.EffectiveRange)
            : hostile?world.Children.OfType<SimEnemy>().FirstOrDefault(e=>e.BNpcBaseId==entry.Step.BossBase&&e.IsAlive()&&e.Targetable):
            recipientRole is{} role?world.Party.Get(role):source;
        if(candidate?.Proxy is not {Exists:true} to||source.Proxy is not {Exists:true} from||candidate.Dead||
            !hostile&&(ReferenceEquals(candidate,source)?!metadata.CanTargetSelf:!metadata.CanTargetParty)||
            !float.IsFinite(metadata.EffectiveRange)||metadata.EffectiveRange<0||Vector3.Distance(from.Position,to.Position)>
            metadata.EffectiveRange+source.HitboxRadius+candidate.HitboxRadius)return false;
        if(entry.Step.Axis==P1AxisKind.RaidBuff&&entry.Step.BossBase==0&&
            !P1AxisPartyInRange(world,source,metadata.EffectRange))return false;
        if (entry.Action == 24299 && entry.State == P1SupportState.Planned &&
            !world.Party.AllMembers().Any(member => member.IsAlive() && member.Health < .9m * member.MaxHealth &&
                Vector3.Distance(member.Position, source.Position) <= metadata.EffectRange))
        {
            entry.Reason = "Waiting for an injured party member in Ixochole range";
            return false;
        }
        target=candidate;return true;
    }
    internal bool TryP1GroundPosition(SimWorld world,SimCharacter source,CombatGroundEffectRule rule,out Vector3 global,P1SupportEntry? entry=null)
    {
        global=world.Coordinates.ToGlobal(Vector3.Zero);
        if(!P1Enabled(world)||source.Proxy is not {Exists:true} from)return false;
        var party=world.Party.AllMembers().Where(a=>a.IsAlive()).ToArray();
        if(party.Length!=8)return false;
        var planned=entry?.Step.Key=="p1-ref-soil2"?P1HolyTwoGround(world):null;
        if(entry?.Step.Key=="p1-ref-soil2"&&planned==null)return false;
        var centre=planned??party.Aggregate(Vector3.Zero,(sum,a)=>sum+a.Position)/party.Length;
        if(party.Any(a=>Vector3.Distance(a.Position,centre)+1f>rule.HealingRadius))return false;
        global=world.Coordinates.ToGlobal(centre);
        return Vector3.Distance(from.Position,global)<=rule.PlacementRange;
    }
    internal enum P1SupportReadiness { Ready, Waiting, Skip }
    internal P1SupportReadiness EvaluateP1Support(SimWorld world,SimCharacter source,CombatJobModelBridge model,P1SupportEntry entry,float now,out string reason)
    {
        reason="Original action/target/weave checks still required";
        if(!P1Eligible(world,entry.Owner))return P1SupportReadiness.Waiting;
        if(entry.Step.Axis!=P1AxisKind.Support)return EvaluateP1Axis(world,source,model,entry,now,out reason);
        if(entry.Step.ReferenceGcd>=0&&!IsNextP1ReferenceGcd(entry,now))return P1SupportReadiness.Waiting;
        if (entry.Step.Key == "p1-post-holy-sheltron" && model.Resource("OATH_GAUGE") < 100 &&
            p1SupportEntries.Any(other => other.Step.Key == "p1-heavensflame-intervention" &&
                ReferenceEquals(other.Owner?.Actor, source) && other.State == P1SupportState.Planned))
        {
            reason = "Reserve 50 Oath for Intervention before Heavensflame";
            return now >= entry.Step.Until - .1f ? P1SupportReadiness.Skip : P1SupportReadiness.Waiting;
        }
        if (IsHolyTwoRescue(entry) && (HolyTwoRescueTarget(world, source, 30) == null ||
            entry.Action == 189 && model.Resource("AETHERFLOW") <= P1ReservedAetherflow(world, source, model)))
        {
            reason = "No critically injured in-range recipient or Aetherflow reserved for the scheduled party ability";
            return now >= entry.Step.Until - .1f ? P1SupportReadiness.Skip : P1SupportReadiness.Waiting;
        }
        if(entry.Step.PreparationGcd)
        {
            var pet=model.PersistentSummonRules.SingleOrDefault(r=>r.JobId==P1Job(source)&&r.InputActionId==entry.Action);
            if(pet==null)return P1SupportReadiness.Waiting;
            if(model.Summons.Any(p=>p.State=="ready"))return P1SupportReadiness.Skip;
            if(model.Summons.Count>0||model.Resource(pet.Resource)>0||pet.SuppressedResources.Concat(pet.InputBlockedResources).Any(k=>model.Resource(k)>0)||
                model.Resource("IN_COMBAT")>0&&world.Children.OfType<SimEnemy>().Any(e=>e.IsAlive()&&e.Targetable&&e.SpawnConfig.IsHostile))return P1SupportReadiness.Waiting;
        }
        if((entry.Action is 16543 or 16545)&&!model.Summons.Any(p=>p.PetRow==6&&p.State=="ready")||
            entry.Action is 16537 or 16538&&!model.Summons.Any(p=>p.PetRow is 6 or 15&&p.State=="ready")||
            entry.Action==16546&&!model.Summons.Any(p=>p.PetRow==15&&p.State=="ready"))return P1SupportReadiness.Waiting;
        if(entry.Step.Flow>0&&model.Resource("AETHERFLOW")<entry.Step.Flow&&!(entry.Action==3583&&model.Resource("RECITATION")>0))return P1SupportReadiness.Waiting;
        if(entry.Step.Recovery)
        {
            var targets=entry.Step.RecipientRole is{} role?new[]{world.Party.Get(role)}:world.Party.AllMembers().Cast<SimCharacter?>().ToArray();
            if(!targets.Any(a=>a is {Dead:false,MaxHealth:>0}&&a.Health/(decimal)a.MaxHealth<.9m))
            {reason="No injured actual recipient";return now>=entry.Step.Until-.1f?P1SupportReadiness.Skip:P1SupportReadiness.Waiting;}
        }
        if (entry.Action is 24298 or 24299 && model.Resource("ADDERSGALL") <= 1)
        {
            reason = "Wait for Addersgall to recharge without consuming the last stack";
            return P1SupportReadiness.Waiting;
        }
        return P1SupportReadiness.Ready;
    }
    internal void SkipP1Support(P1SupportEntry entry,string reason)
    {if(entry.State==P1SupportState.Planned){entry.State=P1SupportState.Skipped;entry.Reason=reason;}}
    internal P1SupportReservation? ReserveP1Support(SimWorld world,P1SupportEntry entry,Func<bool> targetCurrent,SimCharacter? effectTarget=null)
    {
        if(!P1PlanClock(world,out var now)||!p1SupportEntries.Contains(entry)||entry.State!=P1SupportState.Planned||
            now<entry.Step.From||now>entry.Step.Until||!P1Eligible(world,entry.Owner)||!targetCurrent())return null;
        if(entry.Step.Axis!=P1AxisKind.Support&&!CaptureP1AxisRecipients(world,entry,effectTarget))return null;
        var revision=p1SupportRevision;var context=world.DamageContext;var generation=PhaseGeneration;
        if ((entry.Step.Key == "p1-holy2-aquaveil" || IsHolyTwoRescue(entry)) && effectTarget != null)
            entry.ReservedRecipient = ActionActorSnapshot.Capture(effectTarget);
        entry.State=P1SupportState.Pending;entry.SubmittedAt=now;entry.Reason="Reserved; original input and native confirmation pending";
        bool Current()=>P1Enabled(world)&&p1SupportRevision==revision&&PhaseGeneration==generation&&world.DamageContext==context&&
            entry.State==P1SupportState.Pending&&P1Eligible(world,entry.Owner)&&targetCurrent()&&LogTime(world)<=entry.Step.Until+(entry.Step.ReferenceGcd>=0?4:0)&&
            (entry.Step.Axis==P1AxisKind.Support||P1AxisReservationCurrent(world,entry));
        entry.Current=Current;return new(entry,revision,Current);
    }
    internal void ResolveP1Support(SimWorld world,P1SupportReservation reservation,bool accepted,Func<bool> confirmed,Func<bool> failed,
        Func<bool>? released=null)
    {
        var entry=reservation.Entry;
        if(reservation.Revision!=p1SupportRevision||entry.State!=P1SupportState.Pending)return;
        if(!accepted)
        {entry.State=reservation.Current()&&!failed()?P1SupportState.Planned:P1SupportState.Missed;entry.Reason="Input rejected/cancelled; no fabricated effect";return;}
        entry.Confirmed=confirmed;entry.Failed=failed;entry.Released=released;P1PlanClock(world,out _);
    }
    internal readonly record struct P1SageReserve(bool Addersgall, bool Ixochole, bool Physis, bool Holos)
    {
        internal bool Holds(uint action) => action switch
        {
            24296 or 24298 or 24303 => Addersgall,
            24299 => Addersgall || Ixochole,
            24302 => Physis,
            24310 => Holos,
            _ => false,
        };
    }

    internal P1SageReserve P1SageReservations(SimWorld world, SimCharacter source, CombatJobModelBridge model)
    {
        if (P1Job(source) != 40 || !P1PlanClock(world, out var now) || !P1Eligible(world, ActionActorSnapshot.Capture(source)))
            return default;

        // The source model cancels the recurring timer at zero. Keep one stack plus the
        // cost of each upcoming sequence that cannot be replenished before its first weave.
        var reserve = 1;
        var spends = 0;
        var ixochole = false;
        var physis = false;
        var holos = false;
        foreach (var entry in p1SupportEntries)
        {
            if (entry.Step.Job != 40 || !ReferenceEquals(entry.Owner?.Actor, source) ||
                entry.State is not (P1SupportState.Planned or P1SupportState.Pending)) continue;
            var lead = Math.Max(0f, entry.Step.From - now);
            ixochole |= entry.Action == 24299 && lead <= 30f;
            physis |= entry.Action == 24302 && lead <= 60f;
            holos |= entry.Action == 24310;
            // Sage steps are in pull order. Count only complete 20s ticks, allowing one GCD for input.
            if (entry.Action is 24298 or 24299)
            {
                spends++;
                var ticks = (int)(Math.Max(0f, lead - 2.5f) / 20f);
                reserve = Math.Max(reserve, 1 + spends - ticks);
            }
        }
        return new(model.Resource("ADDERSGALL") <= reserve, ixochole, physis, holos);
    }

    internal int P1ReservedAetherflow(SimWorld world,SimCharacter source,CombatJobModelBridge? model=null)
    {
        if(!P1PlanClock(world,out var now)||P1Job(source)!=28)return 0;
        if(now<10.6f)return 0;
        var second=p1SupportEntries.FirstOrDefault(e=>e.Step.Key=="p1-ref-aetherflow2"&&ReferenceEquals(e.Owner?.Actor,source));
        var refill=second?.State==P1SupportState.CommandConfirmed;
        var keys=refill?new[]{"p1-ref-excog","p1-ref-indom2"}:new[]{"p1-ref-soil1","p1-ref-indom1","p1-ref-soil2"};
        var reserve=p1SupportEntries.Count(e=>keys.Contains(e.Step.Key)&&ReferenceEquals(e.Owner?.Actor,source)&&
            e.State is P1SupportState.Planned or P1SupportState.Pending);
        return Math.Min(3,reserve+(refill?1:0));
    }    internal float? P1NextSupportHit(SimWorld world)=>P1PlanClock(world,out var now)?P1SupportSnapshots.Where(t=>t>=now).Select(t=>(float?)(t-now)).FirstOrDefault():null;
    private void RetireP1SupportPlan()
    {
        p1SupportRevision++;
        foreach(var entry in p1SupportEntries.Where(e=>e.State is P1SupportState.Planned or P1SupportState.Pending))
        {entry.State=P1SupportState.Missed;entry.Reason="Phase/run/context retired";}
    }
}
