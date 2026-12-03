using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class SourceRecastMirrorTests
{
    private EmbeddedJobEngine engine=null!;
    [SetUp]public void Start()=>engine=new();
    [TearDown]public void End()=>engine.Dispose();
    private JsonElement Create(string job)=>engine.Dispatch(new{op="create",id="recast",job,level=90});
    private JsonElement Press(string action,string sequence)=>engine.Dispatch(new{op="press",id="recast",action,sequence});
    private JsonElement Step(double seconds)=>engine.Dispatch(new{op="advance",id="recast",seconds});
    private static RecastDetail[] Original()=>Enumerable.Range(0,80).Select(i=>new RecastDetail{ActionId=(uint)(10000+i),IsActive=i%2==0,Elapsed=i,Total=100+i}).ToArray();
    private static CombatJobModelAction Action(string key,uint id,string primary,string? secondary=null)=>
        new(key,id,false,0,1,0,default,CooldownKey:primary,SecondaryCooldownKey:secondary);
    [Test] public void DelayedMeleePullDoesNotClearTheNativeGlobalCooldown()
    {
        Create("DRG");Step(30);Step(28.162836);
        Assert.That(Press("TRUE_THRUST","first").GetProperty("accepted").GetBoolean(),Is.True);
        var state=Step(.498415);
        var (bindings,warnings)=SourceRecastMirror.Bind([Action("TRUE_THRUST",75,"cd_GCD")],_=>new(57,-1,1,1));
        var plan=SourceRecastMirror.Project(22,state,bindings,Original(),warnings);
        Assert.That(plan.After[57].IsActive,Is.True);
        Assert.That(plan.After[57].Elapsed,Is.EqualTo(.498415).Within(.00001));
        Assert.That(plan.After[57].Total,Is.GreaterThan(2));
        Assert.That(Press("TRUE_THRUST","early").GetProperty("accepted").GetBoolean(),Is.False);
    }
    [Test]public void IndependentDrillCooldownAndGcdUseOppositeSourceNativeOrderWithoutTouchingOtherGroups()
    {
        Create("MCH");Assert.That(Press("DRILL","drill").GetProperty("accepted").GetBoolean(),Is.True);
        var state=Step(1);var original=Original();original[79]=new(){IsActive=false,Total=123,Elapsed=0,ActionId=400};
        var (bindings,warnings)=SourceRecastMirror.Bind([Action("DRILL",16498,"cd_GCD","cd_DRILL")],_=>new(4,57,1,2));
        var plan=SourceRecastMirror.Project(31,state,bindings,original,warnings);
        Assert.That(plan.Mapped,Is.EquivalentTo(new[]{4,57}));
        var drill=state.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_DRILL");
        Assert.That(plan.After[4].Total,Is.EqualTo(drill.GetProperty("currentStackCd").GetDouble()*2).Within(.0001));
        Assert.That(plan.After[4].Elapsed,Is.EqualTo(1).Within(.0001));
        var destination=original.ToArray();SourceRecastMirror.ApplyFixture(destination,plan);
        Assert.That(destination[79],Is.EqualTo(original[79]),"Inactive historical total must not be reactivated by a packet");
        foreach(var group in Enumerable.Range(0,80).Except(plan.Mapped))Assert.That(destination[group],Is.EqualTo(original[group]),"Unmapped group"+group);
    }
    [Test]public void TwoChargeSourceSoulSliceProjectsOneRemainingChargeAndRecoveryProgress()
    {
        Create("RPR");Assert.That(Press("SOUL_SLICE","slice").GetProperty("accepted").GetBoolean(),Is.True);var state=Step(5);
        var (bindings,warnings)=SourceRecastMirror.Bind([Action("SOUL_SLICE",24380,"cd_GCD","cd_SOUL_SLICE")],_=>new(8,57,2,2));
        var plan=SourceRecastMirror.Project(39,state,bindings,Original(),warnings);
        Assert.That(plan.After[8].Total,Is.EqualTo(60));Assert.That(plan.After[8].Elapsed,Is.EqualTo(35));Assert.That(plan.After[8].IsActive,Is.True);
        state=Step(25);plan=SourceRecastMirror.Project(39,state,bindings,Original(),warnings);
        Assert.That(plan.After[8].IsActive,Is.False);Assert.That(plan.After[8].Total,Is.Zero);Assert.That(plan.After[8].Elapsed,Is.Zero);
    }
    [Test]public void ConfirmedCoatBreakSourceCallbackMovesNativeElapsedBySixtyWithoutNewCooldownRules()
    {
        var state=Create("PCT");Assert.That(Press("TEMPERA_COAT","coat").GetProperty("accepted").GetBoolean(),Is.True);state=Step(1);
        var (bindings,warnings)=SourceRecastMirror.Bind([Action("TEMPERA_COAT",34685,"cd_TEMPERA_COAT")],_=>new(21,-1,1,1));
        var first=SourceRecastMirror.Project(42,state,bindings,Original(),warnings);
        engine.Dispatch(new{op="registerConfirmedShield",id="recast",instance="native-coat",origin="coat",target="self",statusId=3686,self=true,amount=1000,duration=9});
        var response=engine.Dispatch(new{op="confirmedShieldBreak",id="recast",receipt="break",execution="incoming",instance="native-coat",target="self",statusId=3686,absorbed=1000});
        Assert.That(response.GetProperty("triggered").GetBoolean(),Is.True);
        var after=SourceRecastMirror.Project(42,response.GetProperty("state"),bindings,Original(),warnings);
        Assert.That(after.After[21].Total,Is.EqualTo(first.After[21].Total));Assert.That(after.After[21].Elapsed-first.After[21].Elapsed,Is.EqualTo(60));
    }
    [Test]public void ConflictingSourceKeysPreserveNativeGroupAndExposeUnsupportedReason()
    {
        var state=Create("DNC");var original=Original();
        var plan=SourceRecastMirror.Project(38,state,[new(16006,"cd_CLOSED_POSITION",7,1,1),new(18073,"cd_ENDING",7,1,1)],original);
        Assert.That(plan.Mapped,Is.Empty);Assert.That(plan.Unsupported.Single(),Does.Contain("conflicting"));Assert.That(plan.After[7],Is.EqualTo(original[7]));
        var (bindings,warnings)=SourceRecastMirror.Bind([Action("CLOSED_POSITION",16006,"cd_CLOSED_POSITION","cd_ENDING")],_=>new(7,-1,1,1));
        Assert.That(bindings,Is.Empty);Assert.That(warnings.Single(),Does.Contain("cannot map uniquely"));
    }
    [Test]public void NativeLevelChargeMismatchCannotBecomeAGuessedDisplay()
    {
        var state=Create("RPR");var original=Original();
        var plan=SourceRecastMirror.Project(39,state,[new(24380,"cd_SOUL_SLICE",8,1,2)],original);
        Assert.That(plan.Mapped,Is.Empty);Assert.That(plan.Unsupported.Single(),Does.Contain("charges differ"));Assert.That(plan.After[8],Is.EqualTo(original[8]));
    }
    [Test]public void ReadyZeroDurationPlaceholderDoesNotDisableOtherHotbarGroups()
    {
        var state=JsonSerializer.SerializeToElement(new{job="PCT",level=90,ruleProfile="cn-2026.10.06-shell7.5-additions-v1",cooldowns=new[]{
            new{key="dummy",currentStackCd=0d,maxStacks=0,stacks=0,value=0,nextStack=0d},
            new{key="cd_GCD",currentStackCd=2.5,maxStacks=1,stacks=0,value=0,nextStack=1d}}});
        var original=Original();var plan=SourceRecastMirror.Project(42,state,[new(1,"dummy",1,1,1),new(2,"cd_GCD",57,1,1)],original);
        Assert.That(plan.Mapped,Is.EqualTo(new[]{57}));Assert.That(plan.After[1],Is.EqualTo(original[1]));Assert.That(plan.Unsupported.Single(),Does.Contain("zero-duration"));
    }
    [Test]public void InvalidLateGroupCannotPartiallyModifyDestination()
    {
        var state=Create("PCT");var original=Original();var destination=original.ToArray();
        Assert.Throws<InvalidOperationException>(()=>SourceRecastMirror.Project(42,state,
            [new(34685,"cd_TEMPERA_COAT",21,1,1),new(99,"missing-source-key",22,1,1)],original));
        Assert.That(destination,Is.EqualTo(original));
        var plan=SourceRecastMirror.Project(42,state,[new(34685,"cd_TEMPERA_COAT",21,1,1)],original);
        destination[79].Total++;Assert.Throws<InvalidOperationException>(()=>SourceRecastMirror.ApplyFixture(destination,plan));
        Assert.That(destination[21],Is.EqualTo(original[21]));
    }
    [TestCase(false)][TestCase(true)]public void WriteFailureOrReadbackMismatchDisablesSubsequentWrites(bool mismatch)
    {
        var state=Create("PCT");var destination=Original();var plan=SourceRecastMirror.Project(42,state,[new(34685,"cd_TEMPERA_COAT",21,1,1)],destination);
        var mirror=new SourceRecastMirror();var writes=0;
        void Write(int group,RecastDetail value){writes++;if(!mismatch)throw new InvalidOperationException("Injected native write failure");destination[group]=value;destination[group].Total++;}
        Assert.That(mirror.Commit(plan,i=>destination[i],Write,out var reason),Is.False);Assert.That(reason,Does.Contain("disabled"));
        Assert.That(writes,Is.EqualTo(1));Assert.That(mirror.Commit(plan,i=>destination[i],Write,out _),Is.False);Assert.That(writes,Is.EqualTo(1));
        foreach(var group in Enumerable.Range(0,80).Where(g=>g!=21))Assert.That(destination[group],Is.EqualTo(plan.Before[group]));
        mirror.Reset();Assert.That(mirror.Commit(plan,i=>plan.Before[i],(_,_)=>{},out _),Is.False,"Readback still detects the deliberately unwritten values after reset");
    }
    [Test]public void NativeGroupZeroIsValidButSheetZeroBecomesAbsentAndPost90NeverResolves()
    {
        var calls=0;
        var (bindings,_)=SourceRecastMirror.Bind([Action("coat",34685,"cd_TEMPERA_COAT"),
            Action("future",999,"cd_TEMPERA_COAT") with{UnlockLevel=100}],id=>{calls++;return new(0,-1,1,1);});
        Assert.That(calls,Is.EqualTo(1));Assert.That(bindings.Single().Group,Is.Zero);
        Assert.That(SourceRecastMirror.Bind([Action("none",7,"cd_TEMPERA_COAT")],_=>new(-1,-1,1,1)).Bindings,Is.Empty);
    }
    [Test]public void StaticLevelUpgradesAreFilteredWhileConditionalVariantsRemainAvailable()
    {
        var calls=new List<uint>();
        var (bindings,_)=SourceRecastMirror.Bind([
            Action("SPIRITS_WITHIN",29,"cd_SPIRITS_WITHIN") with{LevelResolvedKey="EXPIACION"},
            Action("EXPIACION",25747,"cd_EXPIACION") with{LevelResolvedKey="EXPIACION"},
            Action("CONTINUATION",16155,"cd_CONTINUATION") with{LevelResolvedKey="CONTINUATION"},
            Action("JUGULAR_RIP",16156,"cd_JUGULAR_RIP") with{LevelResolvedKey="JUGULAR_RIP"}],
            id=>{calls.Add(id);return new(id==25747?7:0,-1,1,1);});
        Assert.That(calls,Is.EquivalentTo(new uint[]{25747,16155,16156}));
        Assert.That(bindings.Select(b=>b.Key),Is.EquivalentTo(new[]{"cd_EXPIACION","cd_CONTINUATION","cd_JUGULAR_RIP"}));
    }
    [Test]public void All21CompleteActionCatalogsBindThroughInstalledCnGroupsWithUnknownChargesExplicitlyRetained()
    {
        var root=new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while(root!=null&&!File.Exists(Path.Combine(root.FullName,"Sources/Combat/cn-recast-metadata-20261026.json")))root=root.Parent;
        Assert.That(root,Is.Not.Null);
        using var document=JsonDocument.Parse(File.ReadAllText(Path.Combine(root!.FullName,"Sources/Combat/cn-recast-metadata-20261026.json")));
        Assert.That(document.RootElement.GetProperty("GameVersion").GetString(),Is.EqualTo("2026.10.06.0000.0000"));
        var rows=document.RootElement.GetProperty("Actions").EnumerateArray().ToDictionary(r=>r.GetProperty("Id").GetUInt32());
        var results=new List<object>();
        foreach(var job in CombatJobCatalog.Jobs)
        {
            var id=job.Key;var state=engine.Dispatch(new{op="create",id,job=id,level=90});
            var actions=engine.Dispatch(new{op="actions",id}).GetProperty("actions").EnumerateArray().Where(a=>a.GetProperty("id").ValueKind==JsonValueKind.Number)
                .Select(a=>new CombatJobModelAction(a.GetProperty("key").GetString()!,a.GetProperty("id").GetUInt32(),false,0,1,0,default,
                    Kind:a.GetProperty("kind").GetString()!,CooldownKey:a.GetProperty("cdName").GetString(),SecondaryCooldownKey:a.GetProperty("secondaryCdName").GetString(),
                    UnlockLevel:a.GetProperty("unlockLevel").GetInt32(),LevelResolvedKey:a.GetProperty("levelResolvedAction").GetString())).ToArray();
            var missing=new List<uint>();var unknownCharges=new HashSet<uint>();
            NativeRecastGroups? Resolve(uint action)
            {
                if(!rows.TryGetValue(action,out var row)){missing.Add(action);return null;}
                if(row.GetProperty("IsPvP").GetBoolean())return null;
                var fields=row.GetProperty("Fields");var max=fields.GetProperty("MaxCharges").GetInt32();
                if(max>0)unknownCharges.Add(action);
                return new(fields.GetProperty("CooldownGroup").GetInt32()-1,fields.GetProperty("AdditionalCooldownGroup").GetInt32()-1,
                    max==0?1:0,max==0?1:0);
            }
            var (bindings,warnings)=SourceRecastMirror.Bind(actions,Resolve);
            SourceRecastProjection? plan=null;Assert.DoesNotThrow(()=>plan=SourceRecastMirror.Project(job.JobId,state,bindings,Original(),warnings),id);
            Assert.That(plan!.Mapped,Does.Contain(57),id);
            Assert.That(plan.Unsupported.Any(w=>w.Contains("charges differ")),Is.EqualTo(unknownCharges.Count>0),id);
            results.Add(new{job=id,actions=actions.Length,post90=actions.Count(a=>a.UnlockLevel>90),levelReplaced=actions.Where(a=>a.LevelResolvedKey!=a.Key).Select(a=>new{a.Key,a.ActionId,a.LevelResolvedKey}).ToArray(),mapped=plan.Mapped,
                unsupported=plan.Unsupported,unknownChargeActions=unknownCharges.Order().ToArray(),missing=missing.Distinct().ToArray(),
                conflicts=bindings.GroupBy(b=>b.Group).Where(g=>g.Select(b=>b.Key).Distinct().Count()>1||g.Select(b=>(b.LevelCharges,b.CapCharges)).Distinct().Count()>1)
                    .Select(g=>new{group=g.Key,bindings=g.Select(b=>new{b.ActionId,b.Key,b.LevelCharges,b.CapCharges}).ToArray()}).ToArray(),
                scope="Installed CN sheet group minus one; positive base-charge rows are deliberately unknown, native level/cap functions require live confirmation."});
            engine.Dispatch(new{op="dispose",id});
        }
        File.WriteAllText(Path.Combine(TestContext.CurrentContext.TestDirectory,"all21-recast-binding-audit.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
    [TestCase(36u)][TestCase(28u)]public void UnsupportedJobOrForeignSnapshotCannotProject(uint job)
    {var state=Create("PCT");Assert.Throws<InvalidOperationException>(()=>SourceRecastMirror.Project(job,state,[],Original()));}
    [Test]public void TypedSourceSnapshotsForAllJobsMapTheirActualGcdWithoutBorrowingStaticRecastTimes()
    {
        var catalog=engine.Dispatch(new{op="catalog"}).GetProperty("jobs").EnumerateArray().ToArray();
        foreach(var identity in CombatJobCatalog.Jobs)
        {
            var id=identity.Key;engine.Dispatch(new{op="create",id,job=id,level=90});
            var input=catalog.Single(j=>j.GetProperty("job").GetString()==id).GetProperty("probeAction").GetString();
            engine.Dispatch(new{op="press",id,action=input,sequence="gcd"});var state=engine.Dispatch(new{op="advance",id,seconds=.25});
            var plan=SourceRecastMirror.Project(identity.JobId,state,[new(1,"cd_GCD",57,1,1)],Original());
            var gcd=state.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_GCD");
            Assert.That(plan.Mapped,Is.EqualTo(new[]{57}),id);
            if(gcd.GetProperty("nextStack").GetDouble()>0)
            {Assert.That(plan.After[57].Total,Is.EqualTo(gcd.GetProperty("currentStackCd").GetDouble()).Within(.0001),id);Assert.That(plan.After[57].Elapsed,Is.EqualTo(.25).Within(.0001),id);}
            else Assert.That(plan.After[57].IsActive,Is.False,id);
            engine.Dispatch(new{op="dispose",id});
        }
    }
}
