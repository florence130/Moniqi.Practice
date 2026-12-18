using AnoMech.Control;using System.Numerics;using System.Text.Json;
using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatPersistentPetTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;private EmbeddedJobEngine engine=null!;private CombatJobModelBridge model=null!;private CombatJobNativeData data=null!;private SimPartyNpc caster=null!;private CombatActorToken source=null!;
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var a in game.World.Party.AllMembers().OfType<SimPartyNpc>())a.AiEnabled=false;
        caster=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==28);caster.SetPosition(Vector3.Zero);
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);data=CombatJobNativeData.LoadEmbedded();engine=new();Assert.That(owned.TryBind(caster,out var token),Is.True);source=token!;
    }
    private void Job(string job,uint id,bool localPlayer=false)
    {
        fake.BattleCharas.Find(source.EntityId)!.ClassJob=(byte)id;NpcCombatPresets.TryGet(id,out var preset);
        model=new(engine.Dispatch,owned,data.Action,_=>{},"persistent-"+job,job,source,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:localPlayer);
    }
    private void Advance(double seconds)
    {for(var t=0d;t<seconds-1e-6;t+=.1){var step=Math.Min(.1,seconds-t);model.Advance(step);fake.Frame((float)step,game.World.Tick);Natives.Tick((float)step);}}
    private void Input(string key,string sequence)
    {Assert.That(model.Press(key,sequence,[source],true,true),Is.True,model.Failure);Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);}
    [TearDown]public void Stop(){model?.Dispose();game.Dispose();for(var i=0;i<22;i++)fake.Frame(.016f,_=>Natives.Tick(.016f));engine.Dispose();}
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void LocalRegisteredCarbuncleCanOpenDemiWithoutBecomingAnEmitter(bool enabled, bool matchingBuddy)
    {
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true) { ObserveRegisteredSummonerPet = enabled };
        Assert.That(owned.TryBind(game.Player!, out var player), Is.True);
        source = player!;
        Job("SMN", 27, localPlayer: true);
        var real = game.World.SpawnEnemy(new EnemySpawnConfig(13498, Level: 90, EnemyList: EnemyListMode.Never,
            IsHostile: false, ModelCharaId: 411, PetOwnership: new(source.EntityId, 23)))!;
        var identity = fake.BattleCharas.ReadOwnedPets(source.EntityId)!.Single();
        fake.BattleCharas.PetContext = new(source.EntityId, identity, true, matchingBuddy ? identity.EntityId : 0u, 23, 2, 5, "fixture");
        Assert.That(model.Press("SUMMON_CARBUNCLE", "carbuncle", [source], true, true, nativeSequence: 1), Is.True);
        Assert.That(model.CompleteInput("carbuncle"), Is.True);
        Advance(3);
        var persistent = model.Summons.Single();
        Assert.That(persistent.Pawn, Is.Null);
        Assert.That(model.HasReadyCarbuncle(), Is.EqualTo(enabled && matchingBuddy));
        if (enabled && matchingBuddy)
        {
            var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.Targetable && e.SpawnConfig.IsHostile);
            Assert.That(owned.TryBind(enemy, out var target), Is.True);
            Assert.That(model.Press("SUMMON_BAHAMUT", "demi", [target!], false, true, nativeSequence: 2), Is.True, model.Failure);
            Assert.That(model.CompleteInput("demi"), Is.True);
            fake.BattleCharas.PetContext = fake.BattleCharas.PetContext! with { BuddyPetRow = 10 };
            Advance(1);
            var demi = model.Summons.Single();
            Assert.That(demi.State, Is.EqualTo("ready"), demi.Reason);
            Assert.That(demi.Pawn!.EntityId, Is.Not.EqualTo(real.EntityId));
            Advance(17);
            fake.BattleCharas.PetContext = fake.BattleCharas.PetContext! with { BuddyPetRow = 23 };
            Advance(.2);
            Assert.That(model.HasReadyCarbuncle(), Is.True);
            fake.BattleCharas.PetContext = null;
            Advance(.2);
            Assert.That(model.HasReadyCarbuncle(), Is.False);
        }
        model.Dispose();
        Assert.That(fake.BattleCharas.ReadOwnedPets(source.EntityId), Is.EqualTo(new[] { identity }));
        Assert.That(real.Proxy!.Exists, Is.True);
    }
    [TestCase("SCH",28u,"SUMMON_EOS",17215u,6u,407u,200u)]
    [TestCase("SMN",27u,"SUMMON_CARBUNCLE",25798u,23u,411u,400u)]
    public void ExplicitOriginalSpellCreatesOnlyOneConfirmedPersistentPawn(string job,uint id,string key,uint action,uint petRow,uint modelId,uint mana)
    {
        Job(job,id);var skill=model.Actions().Single(a=>a.Key==key);Assert.That(skill.Ready,Is.True);Assert.That(skill.ManaCost,Is.EqualTo(mana));Assert.That(skill.Kind,Is.EqualTo("spell"));Assert.That(skill.CooldownKey,Is.EqualTo("cd_GCD"));
        Assert.That(model.Summons,Is.Empty);Assert.That(model.Press(key,"s",[source],true,true),Is.True);Advance(2);Assert.That(model.Summons,Is.Empty,"Predicted source grant is not a native-confirmed actor");
        Assert.That(model.CompleteInput("s"),Is.True);Advance(.5);var pet=model.Summons.Single();Assert.That(pet.PetRow,Is.EqualTo(petRow));Assert.That(pet.ModelCharaId,Is.EqualTo(modelId));Assert.That(pet.State,Is.EqualTo("ready"));
        var first=pet.Pawn;model.CompleteInput("s");Advance(31);Assert.That(model.Summons.Single().Pawn,Is.EqualTo(first));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==action),Is.EqualTo(1));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [TestCase("SCH",28u,"SUMMON_EOS",.2)]
    [TestCase("SCH",28u,"SUMMON_EOS",1.2)]
    [TestCase("SCH",28u,"SUMMON_EOS",2)]
    [TestCase("SMN",27u,"SUMMON_CARBUNCLE",.2)]
    [TestCase("SMN",27u,"SUMMON_CARBUNCLE",1.2)]
    [TestCase("SMN",27u,"SUMMON_CARBUNCLE",2)]
    public void CancelledPersistentSummonCanRetryWithoutAnUnconfirmedResource(string job,uint id,string key,double cancellationAt)
    {
        Job(job,id);
        var rule=model.PersistentSummonRules.Single(r=>r.Job==job);
        Assert.That(model.Press(key,"interrupted",[source],true,true),Is.True);
        Advance(cancellationAt);
        Assert.That(model.CancelInput("interrupted"),Is.True);
        Advance(3);
        Assert.That(model.Resource(rule.Resource),Is.Zero);
        Assert.That(model.Summons,Is.Empty);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==rule.InputActionId),Is.Zero);
        Input(key,"retry");Advance(3);
        Assert.That(model.Summons,Has.Count.EqualTo(1));
        Assert.That(model.Summons.Single().State,Is.EqualTo("ready"));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==rule.InputActionId),Is.EqualTo(1));
    }

    [Test]public void EosIsReplacedByOriginalSeraphTimerAndReturnsWithANewLease()
    {
        Job("SCH",28);Input("SUMMON_EOS","eos");Advance(3);var old=model.Summons.Single();Input("SUMMON_SERAPH","seraph");Advance(.5);Assert.That(model.Summons.Single().PetRow,Is.EqualTo(15));Assert.That(model.Summons.Single().Pawn,Is.Not.EqualTo(old.Pawn));
        Advance(22);var returned=model.Summons.Single();Assert.That(returned.PetRow,Is.EqualTo(6));Assert.That(returned.Revision,Is.GreaterThan(old.Revision));Assert.That(returned.Pawn,Is.Not.EqualTo(old.Pawn));Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==17215),Is.EqualTo(1),"Return must not replay a summon action");
    }
    [Test]public void CarbuncleIsSuppressedByOriginalDemiAndReturnsWithoutANewInput()
    {
        Job("SMN",27);Input("SUMMON_CARBUNCLE","carb");Advance(3);var old=model.Summons.Single();Input("SUMMON_BAHAMUT","baha");Advance(1);Assert.That(model.Summons.Single().PetRow,Is.EqualTo(10));Advance(16);Assert.That(model.Summons.Single().PetRow,Is.EqualTo(23));Assert.That(model.Summons.Single().Revision,Is.GreaterThan(old.Revision));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test] public void SummonerColdStartPreparesCarbuncleOnlyWhileNoPetOwnsTheSlot()
    {
        Job("SMN", 27);
        Assert.That(model.MissingPersistentPetSpell()?.ActionId, Is.EqualTo(25798));
        Input("SUMMON_CARBUNCLE", "carb");
        Advance(3);
        Assert.That(model.MissingPersistentPetSpell(), Is.Null);
        Input("SUMMON_BAHAMUT", "demi");
        Advance(1);
        Assert.That(model.Summons.Single().PetRow, Is.EqualTo(10));
        Assert.That(model.MissingPersistentPetSpell(), Is.Null);
        Advance(16);
        Assert.That(model.Summons.Single().PetRow, Is.EqualTo(23));
        Assert.That(model.MissingPersistentPetSpell(), Is.Null);
    }

    [Test]public void CancelledSummonNeverSpawnsAfterLateCompletionOrDuplicateInput()
    {
        Job("SCH",28);Assert.That(model.Press("SUMMON_EOS","cancel",[source],true,true),Is.True);Assert.That(model.CancelInput("cancel"),Is.True);Advance(2);model.CompleteInput("cancel");Advance(1);Assert.That(model.Summons,Is.Empty);Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==17215),Is.False);
    }
    [Test]public void DeathDuringReplacementPermanentlyRetiresTheOldPersistentOrigin()
    {
        Job("SCH",28);Input("SUMMON_EOS","eos");Advance(3);Input("SUMMON_SERAPH","seraph");Advance(1);fake.BattleCharas.Find(source.EntityId)!.Health=0;Advance(.1);fake.BattleCharas.Find(source.EntityId)!.Health=fake.BattleCharas.Find(source.EntityId)!.MaxHealth;Advance(23);Assert.That(model.Summons,Is.Empty,"An expired temporary summon must not resurrect its dead owner's old fairy lease");
        Input("SUMMON_EOS","fresh-eos");Advance(2);Assert.That(model.Summons.Single().PetRow,Is.EqualTo(6));
    }
    [Test]public void PersistentSelfSpellRejectsAnotherOwnedPartyRecipient()
    {
        Job("SCH",28);var other=game.World.Party.AllMembers().First(a=>a!=caster);Assert.That(owned.TryBind(other,out var token),Is.True);Assert.Throws<InvalidOperationException>(()=>model.Press("SUMMON_EOS","wrong-target",[token!],true,true));Assert.That(model.Summons,Is.Empty);
    }
    [Test]public void PendingNativeSpawnIsRetiredByTheExistingWorldLeaveQueue()
    {
        Job("SCH",28);fake.BattleCharas.PacketSpawnFrames=(4,4);Input("SUMMON_EOS","pending");model.Advance(2);Assert.That(model.Summons.Single().State,Is.EqualTo("pending"));model.Dispose();game.Leave();Assert.That((Natives.BattleCharas as ICombatPetRetirement)!.PendingPetRetirements,Is.GreaterThan(0));
        for(var i=0;i<25;i++)fake.Frame(.016f,_=>Natives.Tick(.016f));Assert.That((Natives.BattleCharas as ICombatPetRetirement)!.PendingPetRetirements,Is.Zero);Assert.That((Natives.BattleCharas as ICombatPetRegistry)!.ReadOwnedPets(source.EntityId),Is.Empty);
    }
    [Test]public void EosReturnsAfterOriginalDissipationTimeoutWithoutReplayingSummon()
    {
        Job("SCH",28);Input("SUMMON_EOS","eos");Advance(3);var old=model.Summons.Single();
        var hostile=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile);hostile.SetPosition(Vector3.Zero);Assert.That(owned.TryBind(hostile,out var enemy),Is.True);Assert.That(model.Press("BROIL_IV","combat",[enemy!],false,true),Is.True);model.CompleteInput("combat");Advance(3);
        Input("DISSIPATION","dissipate");Advance(.1);Assert.That(model.Summons,Is.Empty);Assert.That(model.Actions().Single(a=>a.Key=="SUMMON_EOS").Ready,Is.False,"Actual CN Dissipation forbids Summon Eos during its original resource window");Advance(30.2);Assert.That(model.Summons.Single().PetRow,Is.EqualTo(6));Assert.That(model.Summons.Single().Revision,Is.GreaterThan(old.Revision));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==17215),Is.EqualTo(1));
    }
    [Test]
    public void SummonerDemiRequiresConfirmedCarbuncleThroughReplacementAndReturn()
    {
        Job("SMN", 27);
        Assert.That(model.HasReadyCarbuncle(), Is.False);
        Assert.That(model.Press("SUMMON_CARBUNCLE", "precast", [source], true, true), Is.True);
        Advance(2);
        Assert.That(model.HasReadyCarbuncle(), Is.False);
        Assert.That(model.CompleteInput("precast"), Is.True);
        Advance(1);
        Assert.That(model.HasReadyCarbuncle(), Is.True);
        Input("SUMMON_BAHAMUT", "demi");
        Advance(1);
        Assert.That(model.HasReadyCarbuncle(), Is.False);
        Advance(16);
        Assert.That(model.HasReadyCarbuncle(), Is.True);
    }

    [TestCase("SMN", 27u, "SUMMON_CARBUNCLE", "SUMMON_BAHAMUT", 23u)]
    [TestCase("SCH", 28u, "SUMMON_EOS", "SUMMON_SERAPH", 6u)]
    public void RevivedOwnerPreparesAFreshPetAfterTemporarySummon(string job, uint jobId, string persistent, string temporary, uint petRow)
    {
        Job(job, jobId);
        Input(persistent, "original");
        Advance(3);
        Input(temporary, "temporary");
        Advance(1);
        var owner = fake.BattleCharas.Find(source.EntityId)!;
        owner.Health = 0;
        Advance(.1);
        Assert.That(model.MissingPersistentPetSpell(), Is.Null);
        owner.Health = owner.MaxHealth;
        Advance(24);
        Assert.That(model.Summons, Is.Empty);
        Assert.That(model.MissingPersistentPetSpell()?.Key, Is.EqualTo(persistent));
        Input(persistent, "after-revival");
        Advance(3);
        Assert.That(model.Summons.Single().PetRow, Is.EqualTo(petRow));
        Assert.That(model.MissingPersistentPetSpell(), Is.Null);
    }

    [Test]public void ReviewedTemporaryActionDirectoryDoesNotAuthorizeUnrelatedAbilities()
    {
        var rules=CombatPersistentPetRules.Embedded;Assert.That(rules.Find("SCH",17215,90),Is.Not.Null);Assert.That(rules.Find("SMN",25798,90)!.PetRow,Is.EqualTo(23));Assert.That(rules.Find("SCH",17215,1),Is.Null);
        Assert.That(rules.FindTemporary("SCH",16545,90)!.Key,Is.EqualTo("SUMMON_SERAPH"));Assert.That(rules.FindTemporary("SCH",16545,70),Is.Null);Assert.That(rules.FindTemporary("SMN",16545,90),Is.Null);Assert.That(rules.FindTemporary("SCH",167,90),Is.Null);
        using var original=typeof(CombatPersistentPetRules).Assembly.GetManifestResourceStream("Moniqi.Combat.TimedSummons.json")!;using var reader=new StreamReader(original);Assert.That(new CombatTimedSummonRules(reader.ReadToEnd()).Rules.Count,Is.EqualTo(5));Assert.That(CombatTimedSummonRules.Embedded.Rules.Count,Is.EqualTo(7));
        Assert.That(CombatTimedSummonRules.Embedded.Find("DRK", "ESTEEM_TRACKER", 6)!.PetRow, Is.EqualTo(17));
        Assert.That(CombatTimedSummonRules.Embedded.Find("DRK", "ESTEEM_TRACKER", 0), Is.Null);
    }
    [Test] public void LocalCarbuncleRegistrationDistinguishesTheFieldPawnFromTheInnPet()
    {
        var pet = new CombatPetIdentity(1073806875, 268603187, 411, 2);
        var field = new CombatPetCommandContext(pet.OwnerEntityId, pet, true, 0xE0000000, 0, 4, 5, "P3");
        Assert.That(field.LocalCarbuncleListed, Is.False);
        var innPet = pet with { EntityId = 1073883340 };
        var inn = field with { LookupPet = innPet, BuddyEntityId = innPet.EntityId, BuddyPetRow = 23 };
        Assert.That(inn.LocalCarbuncleListed, Is.True);
        Assert.That((inn with { BuddyEntityId = pet.EntityId }).LocalCarbuncleListed, Is.False);
        Assert.That((inn with { OwnerEntityId = 1 }).LocalCarbuncleListed, Is.Null);
        Assert.That((inn with { LocalPlayer = false }).LocalCarbuncleListed, Is.Null);
        Assert.That((inn with { BuddyPetRow = null }).LocalCarbuncleListed, Is.Null);
        Assert.That((inn with { LookupPet = pet with { ModelCharaId = 1930 } }).LocalCarbuncleListed, Is.Null);
    }
    [Test]public void PersistentPetCommandContextUsesTheActualTypedBuddyLayout()
    {
        Assert.That(System.Runtime.InteropServices.Marshal.OffsetOf<FFXIVClientStructs.FFXIV.Client.Game.UI.Buddy>("PetInfo").ToInt32(),Is.EqualTo(0x23C0));
        Assert.That(System.Runtime.InteropServices.Marshal.OffsetOf<FFXIVClientStructs.FFXIV.Client.Game.UI.PetInfo>("Order").ToInt32(),Is.EqualTo(8));
        Assert.That(System.Runtime.InteropServices.Marshal.OffsetOf<FFXIVClientStructs.FFXIV.Client.Game.UI.PetInfo>("Stance").ToInt32(),Is.EqualTo(9));
        Assert.That(System.Runtime.InteropServices.Marshal.OffsetOf<FFXIVClientStructs.FFXIV.Client.Game.UI.Buddy.BuddyMember>("DataId").ToInt32(),Is.EqualTo(12));
    }
    [TestCase("SCH","SUMMON_EOS")][TestCase("SMN","SUMMON_CARBUNCLE")]
    public void StandaloneModeRetainsItsOriginalAbstractPetWithoutEnablingNewInput(string job,string key)
    {
        engine.Dispatch(new{op="create",id="standalone",job,level=90});var a=engine.Dispatch(new{op="press",id="standalone",action=key,sequence="no"});Assert.That(a.GetProperty("accepted").GetBoolean(),Is.False);engine.Dispatch(new{op="dispose",id="standalone"});
    }
}

