using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed unsafe class SourceJobGaugeMirrorTests
{
    [Test]
    public void QueenCommandRequiresTheExactLiveMachinistPawnAndRestoresThePreviousBuddy()
    {
        const uint owner = 101;
        var member = new FFXIVClientStructs.FFXIV.Client.Game.UI.Buddy.BuddyMember
            { EntityId = 0xE0000000, CurrentHealth = 3, MaxHealth = 7, Synced = 1 };
        byte order = 0, stance = 0;
        var queen = new CombatPetIdentity(200, owner, 2618, 2);
        var summon = new CombatSummonView(Guid.NewGuid(), "queen", 1, "QUEEN", 18, 2618,
            new(Guid.NewGuid(), 1, Guid.NewGuid(), queen.EntityId, queen.EntityId), "ready", "");
        var view = summon.ReadyCommandPet;
        try
        {
            foreach (var invalid in new[] { summon with { State = "pending" }, summon with { PetRow = 6 },
                summon with { Resource = "SERAPH_SUMMON_TIMER" }, summon with { Pawn = null }, null })
                SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 31, queen, 70, 100, invalid?.ReadyCommandPet);
            foreach (var other in new[] { queen with { OwnerEntityId = 102 }, queen with { EntityId = 201 },
                queen with { ModelCharaId = 407 }, queen with { SubKind = 1 }, null })
                SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 31, other, 70, 100, view);
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, queen, 70, 100, view);
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 31, queen, 0, 100, view);
            Assert.That((member.EntityId, member.DataId), Is.EqualTo((0xE0000000u, (byte)0)));
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 31, queen, 70, 100, view);
            Assert.That((member.EntityId, member.DataId, member.CurrentHealth, member.MaxHealth), Is.EqualTo((200u, (byte)18, 70u, 100u)));
            Assert.That(SourceJobGaugeMirror.IsMirroredArenaBuddyPet(owner, 200), Is.True);
            member.DataId = 0;
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 31, queen, 65, 100, view);
            Assert.That((member.DataId, member.CurrentHealth), Is.EqualTo(((byte)18, 65u)));
            // The two finishing hits still own the pawn when the command closes.
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 31, queen, 65, 100, null);
            Assert.That((member.EntityId, member.DataId, member.CurrentHealth, member.MaxHealth, member.Synced, order, stance),
                Is.EqualTo((0xE0000000u, (byte)0, 3u, 7u, (byte)1, (byte)0, (byte)0)));
            Assert.That(SourceJobGaugeMirror.IsMirroredArenaBuddyPet(owner, 200), Is.False);
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 31, queen, 65, 100, view);
            member.EntityId = 333;
            member.DataId = 23;
            SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, null);
            Assert.That((member.EntityId, member.DataId), Is.EqualTo((333u, (byte)23)));
        }
        finally { SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, null); }
    }

    [Test]
    public void ScholarBuddyRequiresTheReadyOwnedPawnAndRestoresAfterReplacement()
    {
        const uint owner = 101;
        var member = new FFXIVClientStructs.FFXIV.Client.Game.UI.Buddy.BuddyMember { EntityId = 0xE0000000, Synced = 1 };
        byte order = 0, stance = 0;
        var eos = new CombatPetIdentity(200, owner, 407, 2);
        var seraph = new CombatPetIdentity(201, owner, 2619, 2);
        CombatSummonView View(CombatPetIdentity pet, uint row, string key) => new(Guid.NewGuid(), "cast", 1, key, row,
            pet.ModelCharaId, new(Guid.NewGuid(), 1, Guid.NewGuid(), pet.EntityId, pet.EntityId), "ready", "");
        var eosView = View(eos, 6, "MONIQI_PERSISTENT_EOS");
        var seraphView = View(seraph, 15, "SERAPH_SUMMON_TIMER");
        var fairy = eosView.ReadyCommandPet;
        var angel = seraphView.ReadyCommandPet;
        try
        {
            foreach (var invalid in new[] { eosView with { State = "pending" }, eosView with { PetRow = 15 }, seraphView, null })
                SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, eos, 70, 100, invalid?.ReadyCommandPet);
            foreach (var other in new[] { eos with { OwnerEntityId = 99 }, eos with { EntityId = 199 }, eos with { ModelCharaId = 411 } })
                SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, other, 70, 100, fairy);
            Assert.That(member.EntityId, Is.EqualTo(0xE0000000));
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, eos, 70, 100, fairy);
            Assert.That((member.EntityId, member.DataId, member.CurrentHealth, member.MaxHealth), Is.EqualTo((200u, (byte)6, 70u, 100u)));
            Assert.That(SourceJobGaugeMirror.IsMirroredArenaBuddyPet(owner, 200), Is.True);
            member.DataId = 0;
            order = stance = 0;
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, eos, 65, 100, fairy);
            Assert.That((member.EntityId, member.DataId, member.CurrentHealth, order, stance), Is.EqualTo((200u, (byte)6, 65u, (byte)2, (byte)5)));
            member.EntityId = 0xE0000000;
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, eos, 60, 100, fairy);
            Assert.That(member.EntityId, Is.EqualTo(200u));
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, seraph, 90, 100, angel);
            Assert.That((member.EntityId, member.DataId), Is.EqualTo((201u, (byte)15)));
            Assert.That(SourceJobGaugeMirror.IsMirroredArenaBuddyPet(owner, 200), Is.False);
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, null, 0, 0, null);
            Assert.That((member.EntityId, member.DataId, member.CurrentHealth, member.MaxHealth, member.Synced, order, stance),
                Is.EqualTo((0xE0000000u, (byte)0, 0u, 0u, (byte)1, (byte)0, (byte)0)));
            member.EntityId = eos.EntityId;
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, eos, 70, 100, fairy);
            Assert.That(member.DataId, Is.EqualTo(6));
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, seraph, 90, 100, angel);
            Assert.That((member.EntityId, member.DataId), Is.EqualTo((201u, (byte)15)));
            SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, null);
            Assert.That((member.EntityId, member.DataId), Is.EqualTo((0xE0000000u, (byte)0)));
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, eos, 70, 100, fairy);
            member.EntityId = 333;
            member.DataId = 23;
            SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, null);
            SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, eos, 70, 100, fairy);
            Assert.That((member.EntityId, member.DataId), Is.EqualTo((333u, (byte)23)));
        }
        finally { SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, null); }
    }

    [TestCase(90)] [TestCase(100)]
    public void BardProjectsEarnedSongResourcesWithTheSameMappingAtBothLevels(int level)
    {
        var resources = new Dictionary<string, int> { ["WANDERERS_MINUET"] = 1, ["WANDERERS_CODA"] = 1,
            ["MAGES_BALLAD"] = 0, ["ARMYS_PAEON"] = 0, ["MAGES_CODA"] = 0, ["ARMYS_CODA"] = 0,
            ["PITCH_PERFECT"] = 2, ["REPERTOIRE"] = 0, ["SOUL_VOICE"] = 85 };
        var state = JsonSerializer.SerializeToElement(new { job = "BRD", level, ruleProfile = "cn-2026.10.06-shell7.5-additions-v1",
            resources = resources.Select(p => new { key = p.Key, value = p.Value, remaining = p.Key == "WANDERERS_MINUET" ? 21 : 0 }) });
        var gauge = new JobGaugeManager();
        if (level == 100) Assert.Throws<InvalidOperationException>(() => Project(ref gauge, 23, state));
        Project(ref gauge, 23, state, level == 100 ? CombatBardSongPolicy.Level100 : null);
        Assert.That(gauge.Bard.SoulVoice, Is.EqualTo(85));
        Assert.That(gauge.Bard.Repertoire, Is.EqualTo(2));
        Assert.That(gauge.Bard.SongTimer, Is.EqualTo(21000));
        var flags = FFXIVClientStructs.FFXIV.Client.Game.Gauge.SongFlags.WanderersMinuet |
            FFXIVClientStructs.FFXIV.Client.Game.Gauge.SongFlags.WanderersMinuetCoda;
        Assert.That(gauge.Bard.SongFlags, Is.EqualTo(flags));
    }

    [Test]
    public void Ninja100ProjectsOnlyEarnedResourcesForItsSelectedProfile()
    {
        static JsonElement State(int ninki, int kazematoi) => JsonSerializer.SerializeToElement(new
        {
            job = "NIN", level = 100, ruleProfile = "cn-2026.10.06-shell7.5-additions-v1",
            resources = new[] { new { key = "NINKI", value = ninki }, new { key = "KAZEMATOI", value = kazematoi } }
        });
        var gauge = new JobGaugeManager();
        foreach (var (ninki, kazematoi) in new[] { (0, 0), (85, 2), (35, 1) })
        {
            Project(ref gauge, 30, State(ninki, kazematoi), CombatNinja90Rotation.Level100);
            Assert.That(gauge.Ninja.Ninki, Is.EqualTo(ninki));
            Assert.That(gauge.Ninja.Kazematoi, Is.EqualTo(kazematoi));
        }
        var changed = State(50, 0);
        Assert.Throws<InvalidOperationException>(() => Project(ref gauge, 30, changed));
        Assert.Throws<InvalidOperationException>(() => Project(ref gauge, 30, changed, CombatJobActionPolicy.Samurai100));
        Assert.Throws<InvalidOperationException>(() => Project(ref gauge, 34, changed, CombatNinja90Rotation.Level100));
        Assert.Throws<InvalidOperationException>(() => Project(ref gauge, 30, State(100, 6), CombatNinja90Rotation.Level100));
        Assert.That(gauge.Ninja.Ninki, Is.EqualTo(35));
        Assert.That(gauge.Ninja.Kazematoi, Is.EqualTo(1));
    }

    [Test]
    public void SelectedBardAddsOnlyItsLevelSpecificProcs()
    {
        var shared = CombatJobNativeData.LoadEmbedded();
        var brd90 = shared.WithBarrage90();
        var brd100 = shared.WithBardStatuses(100);
        foreach (var data in new[] { brd90, brd100 })
        {
            Assert.That(data.Status("BRD", "BARRAGE"), Is.EqualTo(128));
            Assert.That(data.Status("BRD", "HAWKS_EYE"), Is.EqualTo(3861));
            Assert.That(data.Status("BRD", "BLAST_ARROW_READY"), Is.EqualTo(2692));
        }
        Assert.That(brd100.Status("BRD", "RADIANT_ENCORE_READY"), Is.EqualTo(3863));
        Assert.That(brd90.Status("BRD", "RADIANT_ENCORE_READY"), Is.Null);
        Assert.That(shared.Status("BRD", "HAWKS_EYE"), Is.Null);
    }

    [TestCase(0, 0, false, 0)]
    [TestCase(1, 1, false, 2)] [TestCase(2, 1, false, 2)]
    [TestCase(3, 1, false, 3)] [TestCase(4, 1, false, 3)]
    [TestCase(4, 0, false, 0)] [TestCase(0, 0, true, 4)]
    public void Samurai100ProjectsOnlyEarnedSenAndActiveReturns(int tracker, int ready, bool ogi, int expected)
    {
        var resources = new Dictionary<string, int> { ["KENKI"] = 55, ["MEDITATION"] = 2, ["SETSU"] = 1,
            ["GETSU"] = 1, ["KA_SEN"] = 0, ["KAESHI_OGI_READY"] = ogi ? 1 : 0, ["KAESHI_TRACKER"] = tracker,
            ["TSUBAME_GAESHI_READY"] = ready };
        var state = JsonSerializer.SerializeToElement(new { job = "SAM", level = 100,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1", resources = resources.Select(p => new { key = p.Key, value = p.Value }) });
        var gauge = new JobGaugeManager();
        Assert.Throws<InvalidOperationException>(() => Project(ref gauge, 34, state));
        Project(ref gauge, 34, state, CombatJobActionPolicy.Samurai100);
        Assert.That((int)gauge.Samurai.Kaeshi, Is.EqualTo(expected));
        Assert.That(gauge.Samurai.SenFlags, Is.EqualTo(FFXIVClientStructs.FFXIV.Client.Game.Gauge.SenFlags.Setsu | FFXIVClientStructs.FFXIV.Client.Game.Gauge.SenFlags.Getsu));
        Assert.That(gauge.Samurai.Kenki, Is.EqualTo(55));
    }

    [TestCase(0, false)] [TestCase(1, true)]
    public void SamuraiFollowUpGaugeProjectsOnlyActiveNamikiri(int ready, bool armed)
    {
        var state = JsonSerializer.SerializeToElement(new { job = "SAM", level = 90,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1", resources =
                new[] { "KENKI", "MEDITATION", "SETSU", "GETSU", "KA_SEN", "KAESHI_OGI_READY" }
                    .Select(key => new { key, value = key == "KAESHI_OGI_READY" ? ready : 0 }) });
        var gauge = new JobGaugeManager();
        gauge.Samurai.Kaeshi = FFXIVClientStructs.FFXIV.Client.Game.Gauge.KaeshiAction.Namikiri;
        SourceJobGaugeMirror.Project(&gauge, 34, state, samuraiFollowUps: true);
        Assert.That(gauge.Samurai.Kaeshi.ToString() == "Namikiri", Is.EqualTo(armed));
    }

    [TestCase(0, 0xe0)]
    [TestCase(1, 0xe4)]
    public void SummonerDemiGaugeMatchesRecordedResourceFlagsAndReturnPet(int cycle, int expectedFlags)
    {
        var resources = new Dictionary<string, int> { ["AETHERFLOW"] = 0, ["NEXT_DEMI_CYCLE"] = cycle,
            ["RUBY_ARCANUM"] = 1, ["TOPAZ_ARCANUM"] = 1, ["EMERALD_ARCANUM"] = 1,
            ["FIRE_ATTUNEMENT"] = 0, ["EARTH_ATTUNEMENT"] = 0, ["WIND_ATTUNEMENT"] = 0, ["ACTIVE_DEMI"] = 1 };
        var state = JsonSerializer.SerializeToElement(new { job = "SMN", level = 90,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1",
            resources = resources.Select(pair => new { key = pair.Key, value = pair.Value, remaining = pair.Key == "ACTIVE_DEMI" ? 15 : 0 }) });
        var gauge = new JobGaugeManager();
        gauge.Summoner.ReturnSummon = 7;
        SourceJobGaugeMirror.Project(&gauge, 27, state);
        Assert.That(gauge.Summoner.ReturnSummon, Is.EqualTo(7));
        SourceJobGaugeMirror.Project(&gauge, 27, state, returnPet: 23);
        Assert.That((int)gauge.Summoner.AetherFlags, Is.EqualTo(expectedFlags));
        Assert.That(gauge.Summoner.SummonTimer, Is.EqualTo(15000));
        Assert.That(gauge.Summoner.ReturnSummon, Is.EqualTo(23));
        SourceJobGaugeMirror.Project(&gauge, 27, state, returnPet: 0);
        Assert.That(gauge.Summoner.ReturnSummon, Is.Zero);
    }

    [Test]
    public void ViperNativeGaugeDecodesTheFinisherAndBothCoilBranches()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "viper-native-followups";
        engine.Dispatch(new { op = "create", id, job = "VPR", level = 90 });
        var native = new JobGaugeManager();
        void Press(string action, double elapsed)
        {
            Assert.That(engine.Dispatch(new { op = "press", id, action, sequence = action }).GetProperty("accepted").GetBoolean(), Is.True, action);
            var state = engine.Dispatch(new { op = "advance", id, seconds = elapsed });
            Project(ref native, 41, state);
        }
        Press("STEEL_FANGS", 3);
        Press("HUNTERS_STING", 3);
        Press("FLANKSTING_STRIKE", 1);
        Assert.That(native.Viper.SerpentCombo.ToString(), Is.EqualTo("DeathRattle"));
        Press("DEATH_RATTLE", 3);
        Assert.That((int)native.Viper.SerpentCombo, Is.Zero);
        Press("VICEWINDER", 3.2);
        Assert.That(native.Viper.DreadCombo.ToString(), Is.EqualTo("Dreadwinder"));
        Press("HUNTERS_COIL", 3.2);
        Assert.That(native.Viper.DreadCombo.ToString(), Is.EqualTo("HuntersCoil"));
    }

    [TestCase(24u,"WHM","LILLIES","LILY_TIMER")]
    [TestCase(40u,"SGE","ADDERSGALL","ADDERSGALL")]
    public void RefillGaugesDisplaySourceElapsedTimeAndStopAtCap(uint job,string key,string amount,string timer)
    {
        JsonElement State(int value) => JsonSerializer.SerializeToElement(new{job=key,level=90,ruleProfile="cn-2026.10.06-shell7.5-additions-v1",
            resources=(amount==timer?new[]{new{key=amount,value,timerDuration=20d,remaining=13d}}:
                new[]{new{key=amount,value,timerDuration=0d,remaining=0d},new{key=timer,value=1,timerDuration=20d,remaining=13d}})
                .Concat(job==24?new[]{new{key="BLOOD_LILY",value=0,timerDuration=0d,remaining=0d}}:
                    new[]{new{key="ADDERSTING",value=0,timerDuration=0d,remaining=0d},new{key="EUKRASIA",value=0,timerDuration=0d,remaining=0d}})});
        var native=new JobGaugeManager();Project(ref native,job,State(1));
        Assert.That(job==24?native.WhiteMage.LilyTimer:native.Sage.AddersgallTimer,Is.EqualTo(7000));
        Project(ref native,job,State(3));
        Assert.That(job==24?native.WhiteMage.LilyTimer:native.Sage.AddersgallTimer,Is.Zero);
    }

    [TestCase(24u,"WHM","AFFLATUS_SOLACE",6470)]
    [TestCase(40u,"SGE","DRUOCHOLE",7000)]
    public void ActualSourceRefillEventsDriveTheNativeElapsedRing(uint job,string key,string spender,int expected)
    {
        using var engine=new EmbeddedJobEngine();var id="refill-"+key;
        engine.Dispatch(new{op="create",id,job=key,level=90});
        if(job==24)
        {
            Assert.That(engine.Dispatch(new{op="press",id,action="GLARE_III",sequence="combat"}).GetProperty("accepted").GetBoolean(),Is.True);
            engine.Dispatch(new{op="advance",id,seconds=3});
        }
        Assert.That(engine.Dispatch(new{op="press",id,action=spender,sequence="spend"}).GetProperty("accepted").GetBoolean(),Is.True);
        var state=engine.Dispatch(new{op="advance",id,seconds=7});
        var native=new JobGaugeManager();Project(ref native,job,state);
        Assert.That(job==24?native.WhiteMage.LilyTimer:native.Sage.AddersgallTimer,Is.EqualTo(expected));
    }

    [TestCase(80)]
    [TestCase(90)]
    [TestCase(100)]
    public void EmptyAddersgallKeepsTheOriginalFillClockThroughRecovery(int level)
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "sage-empty";
        engine.Dispatch(new { op = "create", id, job = "SGE", level, ownedParty = true,
            numericProfile = $"cn-2026.10.06-numeric{level}-v1", healingProfile = $"cn-2026.10.06-healing{level}-v1" });
        void Advance(double seconds, int expectedCount, int expectedElapsed)
        {
            var state = engine.Dispatch(new { op = "advance", id, seconds });
            var native = new JobGaugeManager();
            SourceJobGaugeMirror.Project(&native, 40, state, synced80: level == 80,
                localGaugeProfile: level == 100 ? CombatJobActionPolicy.Level100GaugeProfile("SGE") : null);
            Assert.That(native.Sage.Addersgall, Is.EqualTo(expectedCount));
            Assert.That(native.Sage.AddersgallTimer, Is.EqualTo(expectedElapsed).Within(1));
        }
        for (var i = 0; i < 3; i++)
        {
            var result = engine.Dispatch(new { op = "press", id, action = "DRUOCHOLE", sequence = $"use{i}", healTargetCount = 1 });
            Assert.That(result.GetProperty("accepted").GetBoolean(), Is.True);
            Advance(1.25, 2 - i, 1250 * (i + 1));
        }
        Advance(3.25, 0, 7000);
        Advance(12.99, 0, 19990);
        Advance(.02, 1, 10);
        Advance(20, 2, 10);
        Advance(25, 3, 0);
    }

    [Test]
    public void EveryActualSourceJobSnapshotProjectsBeforeAndAfterAnActionWithoutChangingItsRules()
    {
        using var engine=new EmbeddedJobEngine();
        var sourceJobs=engine.Dispatch(new{op="catalog"}).GetProperty("jobs").EnumerateArray().ToArray();
        Assert.That(sourceJobs,Has.Length.EqualTo(21));
        foreach(var job in CombatJobCatalog.Jobs)
        {
            var id="gauge-"+job.Key;
            var state=engine.Dispatch(new{op="create",id,job=job.Key,level=90});
            var native=new JobGaugeManager();
            Assert.DoesNotThrow(()=>Project(ref native,job.JobId,state),job.Key);
            var input=sourceJobs.Single(j=>j.GetProperty("job").GetString()==job.Key).GetProperty("probeAction").GetString();
            Assert.That(engine.Dispatch(new{op="press",id,action=input,sequence="gauge-action"}).GetProperty("accepted").GetBoolean(),Is.True,job.Key);
            state=engine.Dispatch(new{op="advance",id,seconds=5});
            Assert.DoesNotThrow(()=>Project(ref native,job.JobId,state),job.Key);
            Assert.That(state.GetProperty("job").GetString(),Is.EqualTo(job.Key));
            engine.Dispatch(new{op="dispose",id});
        }
    }

    private static void Project(ref JobGaugeManager value,uint job,JsonElement state, string? bardProfile = null)
    { fixed(JobGaugeManager* pointer=&value) SourceJobGaugeMirror.Project(pointer,job,state,localGaugeProfile: bardProfile); }

    [Test]
    public void ChangedSourceIdentityOrInvalidResourcesCannotPartiallyWriteTheGauge()
    {
        var native=new JobGaugeManager(); native.Warrior.BeastGauge=37;
        var state=JsonSerializer.SerializeToElement(new{job="WAR",level=90,ruleProfile="cn-2026.10.06-shell7.5-additions-v1",resources=new[]{new{key="BEAST_GAUGE",value=101}}});
        Assert.Throws<InvalidOperationException>(()=>Project(ref native,21,state));
        Assert.That(native.Warrior.BeastGauge,Is.EqualTo(37));
        var other=JsonSerializer.SerializeToElement(new{job="PLD",level=90,resources=Array.Empty<object>()});
        Assert.Throws<InvalidOperationException>(()=>Project(ref native,21,other));
        Assert.That(native.Warrior.BeastGauge,Is.EqualTo(37));
    }

    [Test]
    public void SummonerBuddyPetRowFollowsActiveDemiAtLevel90And100AndReturnsToCarbuncle()
    {
        using var engine = new EmbeddedJobEngine();
        var state90 = engine.Dispatch(new { op = "create", id = "smn90-buddy", job = "SMN", level = 90 });
        Assert.That(SourceJobGaugeMirror.ExpectedSummonerBuddyPetRow(state90), Is.EqualTo(23));
        Assert.That(engine.Dispatch(new { op = "press", id = "smn90-buddy", action = "SUMMON_BAHAMUT", sequence = "b90" }).GetProperty("accepted").GetBoolean(), Is.True);
        state90 = engine.Dispatch(new { op = "advance", id = "smn90-buddy", seconds = 0.2 });
        Assert.That(SourceJobGaugeMirror.ExpectedSummonerBuddyPetRow(state90), Is.EqualTo(10));
        state90 = engine.Dispatch(new { op = "advance", id = "smn90-buddy", seconds = 25 });
        Assert.That(SourceJobGaugeMirror.ExpectedSummonerBuddyPetRow(state90), Is.EqualTo(23));
        state90 = engine.Dispatch(new { op = "advance", id = "smn90-buddy", seconds = 25 });
        state90 = engine.Dispatch(new { op = "advance", id = "smn90-buddy", seconds = 15 });
        Assert.That(engine.Dispatch(new { op = "press", id = "smn90-buddy", action = "SUMMON_PHOENIX", sequence = "p90" }).GetProperty("accepted").GetBoolean(), Is.True);
        state90 = engine.Dispatch(new { op = "advance", id = "smn90-buddy", seconds = 0.2 });
        Assert.That(SourceJobGaugeMirror.ExpectedSummonerBuddyPetRow(state90), Is.EqualTo(14));
        state90 = engine.Dispatch(new { op = "advance", id = "smn90-buddy", seconds = 16 });
        Assert.That(SourceJobGaugeMirror.ExpectedSummonerBuddyPetRow(state90), Is.EqualTo(23));
        engine.Dispatch(new { op = "dispose", id = "smn90-buddy" });

        var profile100 = CombatJobActionPolicy.Level100GaugeProfile("SMN");
        var state100 = engine.Dispatch(new { op = "create", id = "smn100-buddy", job = "SMN", level = 100 });
        Assert.That(engine.Dispatch(new { op = "press", id = "smn100-buddy", action = "SUMMON_SOLAR_BAHAMUT", sequence = "sb100" }).GetProperty("accepted").GetBoolean(), Is.True);
        state100 = engine.Dispatch(new { op = "advance", id = "smn100-buddy", seconds = 0.2 });
        Assert.That(SourceJobGaugeMirror.ExpectedSummonerBuddyPetRow(state100, profile100), Is.EqualTo(46));
        state100 = engine.Dispatch(new { op = "advance", id = "smn100-buddy", seconds = 16 });
        Assert.That(SourceJobGaugeMirror.ExpectedSummonerBuddyPetRow(state100, profile100), Is.EqualTo(23));
        engine.Dispatch(new { op = "dispose", id = "smn100-buddy" });
    }

    [Test]
    public void ArenaSpawnedAndInnRegisteredSummonerPetsMirrorAndRestoreExactBuddyBaseline()
    {
        using var engine = new EmbeddedJobEngine();
        var profile100 = CombatJobActionPolicy.Level100GaugeProfile("SMN");
        var state = engine.Dispatch(new { op = "create", id = "smn100-arena-buddy", job = "SMN", level = 100 });
        const uint ownerId = 0x10001234;
        var member = new FFXIVClientStructs.FFXIV.Client.Game.UI.Buddy.BuddyMember
        {
            EntityId = 0xE0000000,
            CurrentHealth = 0,
            MaxHealth = 0,
            DataId = 0,
            Synced = 0
        };
        byte order = 0;
        byte stance = 0;
        var carbuncle = new AnoMech.Core.Native.Interfaces.CombatPetIdentity(0x4000FE09, ownerId, 411, 2);

        SourceJobGaugeMirror.SyncSummonerBuddyPetBuffer(&member, ref order, ref stance, ownerId, carbuncle, 149191, 149191, state, profile100, hasOwnedArenaSummon: false);
        Assert.That(member.DataId, Is.Zero);
        Assert.That(member.EntityId, Is.EqualTo(0xE0000000u));

        SourceJobGaugeMirror.SyncSummonerBuddyPetBuffer(&member, ref order, ref stance, ownerId, carbuncle, 149191, 149191, state, profile100, hasOwnedArenaSummon: true);
        Assert.That(member.EntityId, Is.EqualTo(carbuncle.EntityId));
        Assert.That(member.DataId, Is.EqualTo(23));
        Assert.That(member.CurrentHealth, Is.EqualTo(149191u));
        Assert.That(member.MaxHealth, Is.EqualTo(149191u));
        Assert.That(order, Is.EqualTo(2));
        Assert.That(stance, Is.EqualTo(5));
        Assert.That(SourceJobGaugeMirror.IsMirroredArenaBuddyPet(ownerId, carbuncle.EntityId), Is.True);

        Assert.That(engine.Dispatch(new { op = "press", id = "smn100-arena-buddy", action = "SUMMON_SOLAR_BAHAMUT", sequence = "sb1" }).GetProperty("accepted").GetBoolean(), Is.True);
        state = engine.Dispatch(new { op = "advance", id = "smn100-arena-buddy", seconds = 0.2 });
        var solar = new AnoMech.Core.Native.Interfaces.CombatPetIdentity(0x4000FE22, ownerId, 4038, 2);
        SourceJobGaugeMirror.SyncSummonerBuddyPetBuffer(&member, ref order, ref stance, ownerId, solar, 149191, 149191, state, profile100, hasOwnedArenaSummon: true);
        Assert.That(member.EntityId, Is.EqualTo(solar.EntityId));
        Assert.That(member.DataId, Is.EqualTo(46));

        state = engine.Dispatch(new { op = "advance", id = "smn100-arena-buddy", seconds = 15.5 });
        // While the returning Carbuncle packet spawn is still pending (lookupPet == null), DataId immediately returns to 23.
        SourceJobGaugeMirror.SyncSummonerBuddyPetBuffer(&member, ref order, ref stance, ownerId, null, 0, 0, state, profile100, hasOwnedArenaSummon: true);
        Assert.That(member.DataId, Is.EqualTo(23));

        var titan = new AnoMech.Core.Native.Interfaces.CombatPetIdentity(0x4000FE25, ownerId, 3124, 2);
        SourceJobGaugeMirror.SyncSummonerBuddyPetBuffer(&member, ref order, ref stance, ownerId, titan, 149191, 149191, state, profile100, hasOwnedArenaSummon: true);
        Assert.That(member.EntityId, Is.EqualTo(titan.EntityId));
        Assert.That(member.DataId, Is.EqualTo(23));

        SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, null);
        Assert.That(member.EntityId, Is.EqualTo(0xE0000000u));
        Assert.That(member.DataId, Is.Zero);
        Assert.That(member.CurrentHealth, Is.Zero);
        Assert.That(member.MaxHealth, Is.Zero);
        Assert.That(order, Is.Zero);
        Assert.That(stance, Is.Zero);
        Assert.That(SourceJobGaugeMirror.IsMirroredArenaBuddyPet(ownerId, titan.EntityId), Is.False);

        // Pre-registered inn Carbuncle path preserves its entity and restores DataId 23 without marking MirroredArenaBuddy.
        var innPet = new AnoMech.Core.Native.Interfaces.CombatPetIdentity(0x40018888, ownerId, 411, 2);
        member.EntityId = innPet.EntityId;
        member.CurrentHealth = 50000;
        member.MaxHealth = 50000;
        member.DataId = 23;
        order = 1;
        stance = 5;
        state = engine.Dispatch(new { op = "advance", id = "smn100-arena-buddy", seconds = 25 });
        state = engine.Dispatch(new { op = "advance", id = "smn100-arena-buddy", seconds = 25 });
        Assert.That(engine.Dispatch(new { op = "press", id = "smn100-arena-buddy", action = "SUMMON_BAHAMUT", sequence = "b1" }).GetProperty("accepted").GetBoolean(), Is.True);
        state = engine.Dispatch(new { op = "advance", id = "smn100-arena-buddy", seconds = 0.2 });
        SourceJobGaugeMirror.SyncSummonerBuddyPetBuffer(&member, ref order, ref stance, ownerId, innPet, 50000, 50000, state, profile100, hasOwnedArenaSummon: true);
        Assert.That(member.EntityId, Is.EqualTo(innPet.EntityId));
        Assert.That(member.DataId, Is.EqualTo(10));
        Assert.That(SourceJobGaugeMirror.IsMirroredArenaBuddyPet(ownerId, innPet.EntityId), Is.False);
        SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, innPet);
        Assert.That(member.EntityId, Is.EqualTo(innPet.EntityId));
        Assert.That(member.DataId, Is.EqualTo(23));
        engine.Dispatch(new { op = "dispose", id = "smn100-arena-buddy" });
    }

    [Test]
    public void AutomaticInputRecoveryWakesOnExactGcdEndAndAll21Level90PresetsHaveCalibratedSubstats()
    {
        var input = new CombatAutomaticInput();
        int polls = 0;
        input.Tick(2.41f, true, () => { polls++; return null; });
        Assert.That(polls, Is.EqualTo(1));
        input.ObserveRecovery(2.41f, 0.01);
        input.Tick(2.415f, true, () => { polls++; return null; });
        Assert.That(polls, Is.EqualTo(1));
        input.Tick(2.423f, true, () => { polls++; return (true, 1, 2); });
        Assert.That(polls, Is.EqualTo(2));
        Assert.That(input.Accepted, Is.EqualTo(1));

        foreach (var job in CombatJobCatalog.Jobs)
        {
            Assert.That(NpcCombatPresets.TryGet(job.JobId, out var preset), Is.True, job.Key);
            Assert.That(preset!.CriticalHit + preset.DirectHit, Is.GreaterThanOrEqualTo(2380), job.Key);
            Assert.That(preset.CriticalHit, Is.GreaterThanOrEqualTo(1485), job.Key);
        }
    }

    [Test]
    public void ViperFollowUpGaugeProjectsCoilDenAndUncoiledOgcdReadyStates()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "viper-ogcd-followups";
        engine.Dispatch(new { op = "create", id, job = "VPR", level = 100 });
        var native = new JobGaugeManager();
        var profile = CombatJobActionPolicy.Level100GaugeProfile("VPR");
        void Press(string action, double elapsed)
        {
            Assert.That(engine.Dispatch(new { op = "press", id, action, sequence = id + "-" + action + "-" + elapsed }).GetProperty("accepted").GetBoolean(), Is.True, action);
            var state = engine.Dispatch(new { op = "advance", id, seconds = elapsed });
            Project(ref native, 41, state, profile);
        }
        Press("VICEWINDER", 3.1);
        Press("HUNTERS_COIL", 1.0);
        Assert.That((int)native.Viper.SerpentComboState >> 2, Is.EqualTo(7));
        Press("TWINFANG_BITE", 1.0);
        Press("TWINBLOOD_BITE", 2.0);
        Assert.That((int)native.Viper.SerpentComboState >> 2, Is.Zero);
        Press("SWIFTSKINS_COIL", 1.0);
        Press("TWINBLOOD_BITE", 1.0);
        Press("TWINFANG_BITE", 2.0);
        Press("VICEPIT", 3.1);
        Press("HUNTERS_DEN", 1.0);
        Assert.That((int)native.Viper.SerpentComboState >> 2, Is.EqualTo(8));
        Press("TWINFANG_THRESH", 1.0);
        Press("TWINBLOOD_THRESH", 2.0);
        Press("SWIFTSKINS_DEN", 1.0);
        Press("TWINBLOOD_THRESH", 1.0);
        Press("TWINFANG_THRESH", 2.0);
        Press("UNCOILED_FURY", 1.0);
        Assert.That((int)native.Viper.SerpentComboState >> 2, Is.EqualTo(9));
    }

    [TestCase(1, 1, 2)]
    [TestCase(3, 1, 3)]
    [TestCase(3, 0, 0)]
    public void SamuraiLevel90FollowUpsProjectTsubameGaeshiReadyAndKaeshiTracker(int tracker, int ready, int expected)
    {
        var state = JsonSerializer.SerializeToElement(new
        {
            job = "SAM",
            level = 90,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1",
            resources = new Dictionary<string, int>
            {
                ["KENKI"] = 25, ["MEDITATION"] = 1, ["SETSU"] = 1, ["GETSU"] = 1, ["KA_SEN"] = 1,
                ["KAESHI_OGI_READY"] = 0, ["TSUBAME_GAESHI_READY"] = ready, ["KAESHI_TRACKER"] = tracker
            }.Select(p => new { key = p.Key, value = p.Value })
        });
        var gauge = new JobGaugeManager();
        SourceJobGaugeMirror.Project(&gauge, 34, state, samuraiFollowUps: true);
        Assert.That((int)gauge.Samurai.Kaeshi, Is.EqualTo(expected));
    }
}
