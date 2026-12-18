using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    internal const string P1ReferenceProfile = "dsr90-p1-th9-12-default-party-axis-v1";
    private static IEnumerable<P1SupportStep> P1ReferenceGcdSteps() =>
    [
        new("p1-ref-24-gcd-0",24,25859,PartyRole.RegenHealer,0,5.622f,BossBase:P1Adelphel,ReferenceGcd:0,ReferenceAt:0.622f),
        new("p1-ref-24-gcd-1",24,16532,PartyRole.RegenHealer,0,7.094f,BossBase:P1Grinnaux,ReferenceGcd:1,ReferenceAt:2.094f),
        new("p1-ref-24-gcd-2",24,16532,PartyRole.RegenHealer,0,9.013f,BossBase:P1Adelphel,ReferenceGcd:2,ReferenceAt:4.013f),
        new("p1-ref-24-gcd-3",24,25859,PartyRole.RegenHealer,0,11.511f,BossBase:P1Adelphel,ReferenceGcd:3,ReferenceAt:6.511f),
        new("p1-ref-24-gcd-4",24,16535,PartyRole.RegenHealer,0,12.805f,BossBase:P1Grinnaux,ReferenceGcd:4,ReferenceAt:7.805f),
        new("p1-ref-24-gcd-5",24,25859,PartyRole.RegenHealer,0,15.349f,BossBase:P1Adelphel,ReferenceGcd:5,ReferenceAt:10.349f),
        new("p1-ref-24-gcd-6",24,25859,PartyRole.RegenHealer,0,17.312f,BossBase:P1Adelphel,ReferenceGcd:6,ReferenceAt:12.312f),
        new("p1-ref-24-gcd-7",24,25859,PartyRole.RegenHealer,0,19.231f,BossBase:P1Adelphel,ReferenceGcd:7,ReferenceAt:14.231f),
        new("p1-ref-24-gcd-8",24,25859,PartyRole.RegenHealer,0,21.151f,BossBase:P1Adelphel,ReferenceGcd:8,ReferenceAt:16.151f),
        new("p1-ref-24-gcd-9",24,25859,PartyRole.RegenHealer,0,23.34f,BossBase:P1Adelphel,ReferenceGcd:9,ReferenceAt:18.34f),
        new("p1-ref-24-gcd-10",24,16534,PartyRole.RegenHealer,0,24.86f,BossBase:0,ReferenceGcd:10,ReferenceAt:19.86f),
        new("p1-ref-24-gcd-11",24,16534,PartyRole.RegenHealer,0,27.226f,BossBase:0,ReferenceGcd:11,ReferenceAt:22.226f),
        new("p1-ref-24-gcd-12",24,25859,PartyRole.RegenHealer,0,30.525f,BossBase:P1Adelphel,ReferenceGcd:12,ReferenceAt:25.525f),
        new("p1-ref-24-gcd-13",24,25859,PartyRole.RegenHealer,0,32.934f,BossBase:P1Adelphel,ReferenceGcd:13,ReferenceAt:27.934f),
        new("p1-ref-24-gcd-14",24,25859,PartyRole.RegenHealer,0,35.339f,BossBase:P1Adelphel,ReferenceGcd:14,ReferenceAt:30.339f),
        new("p1-ref-24-gcd-15",24,16534,PartyRole.RegenHealer,0,36.902f,BossBase:0,ReferenceGcd:15,ReferenceAt:31.902f),
        new("p1-ref-24-gcd-16",24,16535,PartyRole.RegenHealer,0,39.263f,BossBase:P1Grinnaux,ReferenceGcd:16,ReferenceAt:34.263f),
        new("p1-ref-24-gcd-17",24,25859,PartyRole.RegenHealer,0,42.515f,BossBase:P1Grinnaux,ReferenceGcd:17,ReferenceAt:37.515f),
        new("p1-ref-24-gcd-18",24,16532,PartyRole.RegenHealer,0,44.032f,BossBase:P1Grinnaux,ReferenceGcd:18,ReferenceAt:39.032f),
        new("p1-ref-24-gcd-19",24,25859,PartyRole.RegenHealer,0,47.331f,BossBase:P1Grinnaux,ReferenceGcd:19,ReferenceAt:42.331f),
        new("p1-ref-24-gcd-20",24,25859,PartyRole.RegenHealer,0,50.186f,BossBase:P1Grinnaux,ReferenceGcd:20,ReferenceAt:45.186f),
        new("p1-ref-24-gcd-21",24,25859,PartyRole.RegenHealer,0,53.262f,BossBase:P1Grinnaux,ReferenceGcd:21,ReferenceAt:48.262f),
        new("p1-ref-24-gcd-22",24,25859,PartyRole.RegenHealer,0,55.623f,BossBase:P1Grinnaux,ReferenceGcd:22,ReferenceAt:50.623f),
        new("p1-ref-24-gcd-23",24,25859,PartyRole.RegenHealer,0,58.028f,BossBase:P1Grinnaux,ReferenceGcd:23,ReferenceAt:53.028f),
        new("p1-ref-24-gcd-24",24,16534,PartyRole.RegenHealer,52.35f,59.542f,BossBase:0,ReferenceGcd:24,ReferenceAt:54.542f),
        new("p1-ref-24-gcd-25",24,25859,PartyRole.RegenHealer,0,64.222f,BossBase:P1Grinnaux,ReferenceGcd:25,ReferenceAt:59.222f),
        new("p1-ref-24-gcd-26",24,25859,PartyRole.RegenHealer,0,66.631f,BossBase:P1Grinnaux,ReferenceGcd:26,ReferenceAt:61.631f),
        new("p1-ref-24-gcd-27",24,16534,PartyRole.RegenHealer,61.1f,68.105f,BossBase:0,ReferenceGcd:27,ReferenceAt:63.105f),
        new("p1-ref-24-gcd-28",24,25859,PartyRole.RegenHealer,0,71.893f,BossBase:P1Grinnaux,ReferenceGcd:28,ReferenceAt:66.893f),
        new("p1-ref-24-gcd-29",24,25859,PartyRole.RegenHealer,0,74.261f,BossBase:P1Grinnaux,ReferenceGcd:29,ReferenceAt:69.261f),
        new("p1-ref-24-gcd-30",24,25859,PartyRole.RegenHealer,0,77.028f,BossBase:P1Grinnaux,ReferenceGcd:30,ReferenceAt:72.028f),
        new("p1-ref-24-gcd-31",24,16532,PartyRole.RegenHealer,0,78.498f,BossBase:P1Grinnaux,ReferenceGcd:31,ReferenceAt:73.498f),
        new("p1-ref-24-gcd-32",24,16532,PartyRole.RegenHealer,0,80.908f,BossBase:P1Adelphel,ReferenceGcd:32,ReferenceAt:75.908f),
        new("p1-ref-24-gcd-33",24,25859,PartyRole.RegenHealer,0,84.209f,BossBase:P1Grinnaux,ReferenceGcd:33,ReferenceAt:79.209f),
        new("p1-ref-24-gcd-34",24,25859,PartyRole.RegenHealer,0,86.616f,BossBase:P1Adelphel,ReferenceGcd:34,ReferenceAt:81.616f),
        new("p1-ref-24-gcd-35",24,25859,PartyRole.RegenHealer,0,89.289f,BossBase:P1Adelphel,ReferenceGcd:35,ReferenceAt:84.289f),
        new("p1-ref-24-gcd-36",24,25859,PartyRole.RegenHealer,0,93.925f,BossBase:P1Adelphel,ReferenceGcd:36,ReferenceAt:88.925f),
        new("p1-ref-24-gcd-37",24,25859,PartyRole.RegenHealer,0,96.912f,BossBase:P1Adelphel,ReferenceGcd:37,ReferenceAt:91.912f),
        new("p1-ref-24-gcd-38",24,16534,PartyRole.RegenHealer,92.878f,98.378f,BossBase:0,ReferenceGcd:38,ReferenceAt:93.378f),
        new("p1-ref-24-gcd-39",24,16535,PartyRole.RegenHealer,0,100.787f,BossBase:P1Grinnaux,ReferenceGcd:39,ReferenceAt:95.787f),
        new("p1-ref-24-gcd-40",24,25859,PartyRole.RegenHealer,0,104.043f,BossBase:P1Grinnaux,ReferenceGcd:40,ReferenceAt:99.043f),
        new("p1-ref-24-gcd-41",24,25859,PartyRole.RegenHealer,0,106.454f,BossBase:P1Grinnaux,ReferenceGcd:41,ReferenceAt:101.454f),
        new("p1-ref-28-gcd-0",28,16540,PartyRole.ShieldHealer,0,5.801f,BossBase:P1Adelphel,ReferenceGcd:0,ReferenceAt:0.801f),
        new("p1-ref-28-gcd-1",28,16540,PartyRole.ShieldHealer,0,8.254f,BossBase:P1Grinnaux,ReferenceGcd:1,ReferenceAt:3.254f),
        new("p1-ref-28-gcd-2",28,25866,PartyRole.ShieldHealer,0,10.664f,BossBase:P1Grinnaux,ReferenceGcd:2,ReferenceAt:5.664f),
        new("p1-ref-28-gcd-3",28,25866,PartyRole.ShieldHealer,0,13.117f,BossBase:P1Grinnaux,ReferenceGcd:3,ReferenceAt:8.117f),
        new("p1-ref-28-gcd-4",28,25866,PartyRole.ShieldHealer,0,15.573f,BossBase:P1Grinnaux,ReferenceGcd:4,ReferenceAt:10.573f),
        new("p1-ref-28-gcd-5",28,25866,PartyRole.ShieldHealer,0,18.026f,BossBase:P1Grinnaux,ReferenceGcd:5,ReferenceAt:13.026f),
        new("p1-ref-28-gcd-6",28,25866,PartyRole.ShieldHealer,0,20.435f,BossBase:P1Grinnaux,ReferenceGcd:6,ReferenceAt:15.435f),
        new("p1-ref-28-gcd-7",28,25866,PartyRole.ShieldHealer,0,22.892f,BossBase:P1Grinnaux,ReferenceGcd:7,ReferenceAt:17.892f),
        new("p1-ref-28-gcd-8",28,25866,PartyRole.ShieldHealer,0,25.353f,BossBase:P1Grinnaux,ReferenceGcd:8,ReferenceAt:20.353f),
        new("p1-ref-28-gcd-9",28,25866,PartyRole.ShieldHealer,0,27.759f,BossBase:P1Grinnaux,ReferenceGcd:9,ReferenceAt:22.759f),
        new("p1-ref-28-gcd-10",28,25866,PartyRole.ShieldHealer,0,30.257f,BossBase:P1Grinnaux,ReferenceGcd:10,ReferenceAt:25.257f),
        new("p1-ref-28-gcd-11",28,25866,PartyRole.ShieldHealer,0,32.666f,BossBase:P1Grinnaux,ReferenceGcd:11,ReferenceAt:27.666f),
        new("p1-ref-28-gcd-12",28,25866,PartyRole.ShieldHealer,0,35.697f,BossBase:P1Grinnaux,ReferenceGcd:12,ReferenceAt:30.697f),
        new("p1-ref-28-gcd-13",28,186,PartyRole.ShieldHealer,31.1f,38.107f,BossBase:0,ReferenceGcd:13,ReferenceAt:33.107f),
        new("p1-ref-28-gcd-14",28,25866,PartyRole.ShieldHealer,0,40.557f,BossBase:P1Grinnaux,ReferenceGcd:14,ReferenceAt:35.557f),
        new("p1-ref-28-gcd-15",28,16540,PartyRole.ShieldHealer,0,43.006f,BossBase:P1Adelphel,ReferenceGcd:15,ReferenceAt:38.006f),
        new("p1-ref-28-gcd-16",28,16540,PartyRole.ShieldHealer,0,45.458f,BossBase:P1Grinnaux,ReferenceGcd:16,ReferenceAt:40.458f),
        new("p1-ref-28-gcd-17",28,17870,PartyRole.ShieldHealer,0,47.955f,BossBase:P1Grinnaux,ReferenceGcd:17,ReferenceAt:42.955f),
        new("p1-ref-28-gcd-18",28,25865,PartyRole.ShieldHealer,0,51.3f,BossBase:P1Grinnaux,ReferenceGcd:18,ReferenceAt:46.3f),
        new("p1-ref-28-gcd-19",28,25865,PartyRole.ShieldHealer,0,54.154f,BossBase:P1Grinnaux,ReferenceGcd:19,ReferenceAt:49.154f),
        new("p1-ref-28-gcd-20",28,25865,PartyRole.ShieldHealer,0,56.558f,BossBase:P1Grinnaux,ReferenceGcd:20,ReferenceAt:51.558f),
        new("p1-ref-28-gcd-21",28,25865,PartyRole.ShieldHealer,0,59.008f,BossBase:P1Grinnaux,ReferenceGcd:21,ReferenceAt:54.008f),
        new("p1-ref-28-gcd-22",28,25865,PartyRole.ShieldHealer,0,61.544f,BossBase:P1Grinnaux,ReferenceGcd:22,ReferenceAt:56.544f),
        new("p1-ref-28-gcd-23",28,17870,PartyRole.ShieldHealer,0,64.357f,BossBase:P1Grinnaux,ReferenceGcd:23,ReferenceAt:59.357f,
            Adaptation:"Fixed original Ruin II replaces this Broil slot to admit original Surecast before Faith; original level90 potency cost is75"),
        new("p1-ref-28-gcd-24",28,25865,PartyRole.ShieldHealer,0,66.765f,BossBase:P1Grinnaux,ReferenceGcd:24,ReferenceAt:61.765f),
        new("p1-ref-28-gcd-25",28,17870,PartyRole.ShieldHealer,0,69.084f,BossBase:P1Grinnaux,ReferenceGcd:25,ReferenceAt:64.084f),
        new("p1-ref-28-gcd-26",28,25865,PartyRole.ShieldHealer,0,72.429f,BossBase:P1Grinnaux,ReferenceGcd:26,ReferenceAt:67.429f),
        new("p1-ref-28-gcd-27",28,25865,PartyRole.ShieldHealer,0,74.842f,BossBase:P1Grinnaux,ReferenceGcd:27,ReferenceAt:69.842f),
        new("p1-ref-28-gcd-28",28,25865,PartyRole.ShieldHealer,0,77.339f,BossBase:P1Grinnaux,ReferenceGcd:28,ReferenceAt:72.339f),
        new("p1-ref-28-gcd-29",28,16540,PartyRole.ShieldHealer,0,78.856f,BossBase:P1Adelphel,ReferenceGcd:29,ReferenceAt:73.856f),
        new("p1-ref-28-gcd-30",28,16540,PartyRole.ShieldHealer,0,81.308f,BossBase:P1Grinnaux,ReferenceGcd:30,ReferenceAt:76.308f),
        new("p1-ref-28-gcd-31",28,25866,PartyRole.ShieldHealer,0,83.718f,BossBase:P1Grinnaux,ReferenceGcd:31,ReferenceAt:78.718f),
        new("p1-ref-28-gcd-32",28,25866,PartyRole.ShieldHealer,0,86.171f,BossBase:P1Grinnaux,ReferenceGcd:32,ReferenceAt:81.171f),
        new("p1-ref-28-gcd-33",28,25866,PartyRole.ShieldHealer,0,88.622f,BossBase:P1Grinnaux,ReferenceGcd:33,ReferenceAt:83.622f),
        new("p1-ref-28-gcd-34",28,25866,PartyRole.ShieldHealer,0,91.07f,BossBase:P1Grinnaux,ReferenceGcd:34,ReferenceAt:86.07f),
        new("p1-ref-28-gcd-35",28,17870,PartyRole.ShieldHealer,0,95.933f,BossBase:P1Adelphel,ReferenceGcd:35,ReferenceAt:90.933f),
        new("p1-ref-28-gcd-36",28,25866,PartyRole.ShieldHealer,0,98.647f,BossBase:P1Grinnaux,ReferenceGcd:36,ReferenceAt:93.647f),
        new("p1-ref-28-gcd-37",28,25866,PartyRole.ShieldHealer,0,101.054f,BossBase:P1Grinnaux,ReferenceGcd:37,ReferenceAt:96.054f),
        new("p1-ref-28-gcd-38",28,25866,PartyRole.ShieldHealer,0,103.642f,BossBase:P1Grinnaux,ReferenceGcd:38,ReferenceAt:98.642f),
        new("p1-ref-28-gcd-39",28,25866,PartyRole.ShieldHealer,0,106.05f,BossBase:P1Grinnaux,ReferenceGcd:39,ReferenceAt:101.05f),
    ];

    private static IEnumerable<P1SupportStep> P1ReferenceAbilitySteps() =>
    [
        new("p1-ref-dissipation",28,3587,PartyRole.ShieldHealer,.7f,2.2f),
        new("p1-ref-drain1",28,167,PartyRole.ShieldHealer,5.5f,7.3f,BossBase:P1Adelphel),
        // A countdown Broil leaves about one second of GCD at pull. Keep the next two
        // original instant weaves available before refreshing Aetherflow.
        new("p1-ref-drain2",28,167,PartyRole.ShieldHealer,7.9f,10.2f,BossBase:P1Adelphel),
        new("p1-ref-drain3",28,167,PartyRole.ShieldHealer,10.3f,12.9f,BossBase:P1Adelphel,Adaptation:"Third original Drain moves to the next instant GCD weave; original one-second Drain CD and GCD preserved"),
        new("p1-ref-aetherflow1",28,166,PartyRole.ShieldHealer,11.1f,18.5f,Adaptation:"Retain the original cooldown; recover the first legal weave after emergency healing"),
        new("p1-ref-sch-lucid1",28,7562,PartyRole.ShieldHealer,13,20),
        new("p1-ref-soil1",28,188,PartyRole.ShieldHealer,20.7f,22.4f,Flow:1),
        new("p1-ref-sch-swift",28,7561,PartyRole.ShieldHealer,28,30),
        new("p1-ref-illumination",28,16538,PartyRole.ShieldHealer,42.8f,45.1f),
        new("p1-ref-indom1",28,3583,PartyRole.ShieldHealer,46.3f,49.5f,Flow:1),
        new("p1-ref-seraph",28,16545,PartyRole.ShieldHealer,48.8f,51),
        new("p1-ref-consolation1",28,16546,PartyRole.ShieldHealer,52.1f,58.2f),
        new("p1-ref-soil2",28,188,PartyRole.ShieldHealer,53.8f,60f,Flow:1),
        new("p1-ref-whisper",28,16537,PartyRole.ShieldHealer,59.4f,61.5f),
        new("p1-ref-consolation2",28,16546,PartyRole.ShieldHealer,57.5f,59.5f),
        new("p1-ref-aetherflow2",28,166,PartyRole.ShieldHealer,72.4f,82),
        new("p1-ref-sch-lucid2",28,7562,PartyRole.ShieldHealer,74.5f,77.5f),
        new("p1-ref-excog",28,7434,PartyRole.ShieldHealer,78.7f,81,RecipientRole:PartyRole.MainTank,Flow:1),
        new("p1-ref-expedient",28,25868,PartyRole.ShieldHealer,81.5f,84),
        new("p1-ref-indom2",28,3583,PartyRole.ShieldHealer,92.1f,95.4f,Flow:1),
        new("p1-ref-blessing",28,16543,PartyRole.ShieldHealer,92.1f,99.6f,Recovery:true,
            Adaptation:"Use the Ruin II weave after Heavensflame. Indomitability and third Holy Soil retain earlier deadlines."),
        new("p1-ref-assize1",24,3571,PartyRole.RegenHealer,2.5f,5.1f),
        new("p1-ref-whm-lucid1",24,7562,PartyRole.RegenHealer,5.1f,6,
            Adaptation:"Original Lucid uses the second Dia weave; earlier recovery may waste MP at cap"),
        new("p1-ref-asylum",24,3569,PartyRole.RegenHealer,8.9f,12.5f,
            Adaptation:"Original Asylum uses the first legal Misery weave; retain a bounded recovery opportunity after opener drift"),
        new("p1-ref-plenary",24,7433,PartyRole.RegenHealer,22.2f,24.8f),
        new("p1-ref-temperance",24,16536,PartyRole.RegenHealer,39.4f,43.7f,
            Adaptation:"Allow the Misery weave before Medica locks the final Temperance slot. Both Slashes remain within the party aura."),
        new("p1-ref-bell",24,25862,PartyRole.RegenHealer,42.4f,45.1f),
        new("p1-ref-assize2",24,3571,PartyRole.RegenHealer,42.5f,48,
            Adaptation:"Use the second Assize before the first Slash only for a vulnerable party member. Keep the original recovery window otherwise."),
        new("p1-ref-benediction",24,140,PartyRole.RegenHealer,69.8f,72,RecipientRole:PartyRole.OffTank),
        new("p1-ref-whm-lucid2",24,7562,PartyRole.RegenHealer,73.6f,77),
        new("p1-ref-benison",24,7432,PartyRole.RegenHealer,84.3f,86.5f,RecipientRole:PartyRole.MainTank),
        new("p1-ref-assize3",24,3571,PartyRole.RegenHealer,90,95.8f),
        new("p1-ref-asylum2",24,3569,PartyRole.RegenHealer,101,110),
        new("p1-ref-plenary2",24,7433,PartyRole.RegenHealer,91.9f,96,Recovery:true,
            Adaptation:"Weave after Assize so Confession can cover the post-Heavensflame Medica and Cure III casts."),
    ];

    private static IEnumerable<P1SupportStep> P1ResistanceSteps()
    {
        foreach(var role in Enum.GetValues<PartyRole>())
        {
            var caster=role is PartyRole.RegenHealer or PartyRole.ShieldHealer or PartyRole.CasterDps;
            yield return new("p1-faith-immunity-"+role,0,caster?7559u:7548u,role,55.4f,58f,
                Axis:P1AxisKind.PersonalBurst,ExpectedStatus:caster?(ushort)160:(ushort)1209,ExactRole:true);
        }
    }

    private int p1HolyTwoGroundGeneration=-1;
    private DamageEventContext? p1HolyTwoGroundContext;
    private Vector3? p1HolyTwoGround;
    internal void BindP1HolyTwoGround(SimWorld world,Vector3 localPosition)
    {
        if(!P1Enabled(world)||!float.IsFinite(localPosition.X)||!float.IsFinite(localPosition.Y)||!float.IsFinite(localPosition.Z))return;
        p1HolyTwoGround=localPosition;p1HolyTwoGroundGeneration=PhaseGeneration;p1HolyTwoGroundContext=world.DamageContext;
    }
    internal Vector3? P1HolyTwoGround(SimWorld world)=>P1Enabled(world)&&p1HolyTwoGroundGeneration==PhaseGeneration&&
        p1HolyTwoGroundContext==world.DamageContext?p1HolyTwoGround:null;

    private static bool P1RecoveryGcdDue(P1SupportEntry entry, float now)
        => entry.Step.ReferenceGcd >= 0 && entry.Step.BossBase == 0 && entry.Step.ReferenceAt is { } at && now >= at - .5f;

    private bool IsNextP1ReferenceGcd(P1SupportEntry entry, float now)
    {
        // A pending or earlier healing cast still owns its slot. A delayed, unstarted attack
        // cannot consume the next GCD reserved for an actual reference heal.
        var recoveryDue = P1RecoveryGcdDue(entry, now);
        return entry.Step.ReferenceGcd >= 0 && !p1SupportEntries.Any(e => ReferenceEquals(e.Owner?.Actor,entry.Owner?.Actor) &&
            e.Step.ReferenceGcd >= 0 && e.Step.ReferenceGcd < entry.Step.ReferenceGcd &&
            (e.State == P1SupportState.Pending && e.CastReleasedAt == null ||
             e.State == P1SupportState.Planned && (!recoveryDue || e.Step.BossBase == 0)));
    }

    internal bool UsesP1ReferenceHealer(SimWorld world,SimCharacter source,CombatJobModelBridge model)
        =>P1Enabled(world)&&model.Snapshot.GetProperty("level").GetInt32()==90&&P1Job(source) is 24 or 28&&
            P1Eligible(world,ActionActorSnapshot.Capture(source));

    internal P1SupportEntry? NextP1ReferenceGcd(SimWorld world,SimCharacter source)
        =>P1PlanClock(world,out _)?p1SupportEntries.Where(e=>ReferenceEquals(e.Owner?.Actor,source)&&e.Step.ReferenceGcd>=0&&
            (e.State==P1SupportState.Planned||e.State==P1SupportState.Pending&&e.CastReleasedAt==null))
            .OrderBy(e=>e.Step.ReferenceGcd).FirstOrDefault():null;

    internal bool P1ReferenceWeaveDue(SimWorld world,SimCharacter source)
        => P1PlanClock(world,out var now) && p1SupportEntries.Any(e=>ReferenceEquals(e.Owner?.Actor,source)&&
            e.State==P1SupportState.Planned&&e.Step.ReferenceGcd<0&&!e.Step.PreparationGcd&&e.Step.From<=now+2.5f&&e.Step.Until>=now);

    internal static decimal P1RecoveryRatio(SimCharacter actor)
    {
        if(actor.MaxHealth==0)return 1;
        var health=actor.Health/(decimal)actor.MaxHealth;
        return health<=.35m?health:Math.Min(1m,(actor.Health+(decimal)actor.ConfirmedShieldHp)/actor.MaxHealth);
    }

    internal bool P1ReferenceRecoveryRequired(SimWorld world,SimCharacter source,CombatJobModelBridge model)
    {
        if(!UsesP1ReferenceHealer(world,source,model)||!P1PlanClock(world,out var now))return true;
        var imminent=P1SupportSnapshots.FirstOrDefault(t=>t>=now,float.PositiveInfinity)-now;
        var failedRecovery=p1SupportEntries.Any(e=>e.Step.Job is 24 or 28&&e.State==P1SupportState.Missed&&
            e.Step.Until>=now-6&&(e.Step.ReferenceGcd>=0&&e.Step.BossBase==0||e.Action is 25862 or 3583 or 16546));
        // Let the regen healer cover a real party deficit before the hit; tank autos alone must not
        // replace the fixed damage opener or drain the shield healer's reserved Aetherflow.
        var groupRecovery=imminent<=6 && (P1Job(source)==24 || !world.Party.AllMembers().Any(a=>!a.Dead&&P1Job(a)==24)) &&
            world.Party.AllMembers().Count(a=>a is{Dead:false,MaxHealth:>0}&&P1Job(a) is not(19 or 21 or 32 or 37)&&P1RecoveryRatio(a)<.95m)>=3;
        var sustainedDeficit=now>31.5f && imminent<=9 && world.Party.AllMembers().Count(a=>
            a is {Dead:false,MaxHealth:>0} && P1Job(a) is not(19 or 21 or 32 or 37) && P1RecoveryRatio(a)<.7m)>=3;
        return world.Party.AllMembers().Any(a=>a is {Dead:false,MaxHealth:>0}&&
            (a.Health/(decimal)a.MaxHealth<=.3m||
                (failedRecovery&&imminent<=4||groupRecovery||sustainedDeficit)&&P1RecoveryRatio(a)<.95m));
    }

    internal void RecordP1ReferenceDeviation(P1SupportEntry entry,uint actual,string reason)
    {
        if(entry.State!=P1SupportState.Planned)return;
        entry.SelectedAction=actual;entry.Deviation=reason;
    }
}
