using System.IO;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrProgressionAuditTests
{
    private sealed class Bots : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob) => PartyPresets.Standard.Select(p => (PartySlot?)new BotSlot(p)).ToArray();
    }

    private sealed class Resolver : IDsrNpcCombatResolver
    {
        readonly CombatActionCatalog catalog;
        readonly OwnedWorldCombatTransport transport;
        readonly Dictionary<uint, NpcOrdinaryState> states = new();
        readonly Dictionary<string, CombatResolutionService> services = new();
        readonly Dictionary<SimPartyNpc,NpcOrdinaryPlan> activePlans = new();
        readonly CombatPeriodicResolutionService periodic;
        readonly double periodicPhase;
        public readonly NpcManaRecoveryController ManaRecovery;
        public readonly Dictionary<string,long> PeriodicCounters = new();
        private readonly HashSet<NpcManaRecoveryResult> seenMana = new();
        public readonly Dictionary<string,long> ManaCounters = new();
        public void Tick(SimWorld world)
        {
            periodic.Tick(world.Events.Elapsed); ManaRecovery.Tick();
            foreach(var result in ManaRecovery.Results)
            {
                if(!seenMana.Add(result))continue;
                var key=$"entity{result.EntityId}/{result.State}";
                ManaCounters[key]=ManaCounters.GetValueOrDefault(key)+1;
                ManaCounters[key+"/expected"]=ManaCounters.GetValueOrDefault(key+"/expected")+result.Expected;
                ManaCounters[key+"/applied"]=ManaCounters.GetValueOrDefault(key+"/applied")+result.Applied;
            }
        }
        public int Applied;
        public float LastAppliedAt;
        public uint LastAppliedAction;
        public uint LastAppliedTarget;
        public readonly Dictionary<string, int> Rejections = new();
        public readonly Dictionary<string, long> JobCounters = new();
        public void Count(SimWorld world, SimPartyNpc source, string metric, long value = 1)
        {
            var key = $"{world.DamageContext.Phase}/job{source.ClassJob}/{metric}";
            JobCounters[key] = JobCounters.GetValueOrDefault(key) + value;
        }
        public Resolver(SimWorld world)
        {
            using var reader = new StreamReader(typeof(DsrScenario).Assembly.GetManifestResourceStream("Moniqi.Combat.Actions.json")!);
            catalog = CombatActionCatalog.FromJson(reader.ReadToEnd());
            transport = new(world, Guid.NewGuid(), () => 1, () => true, () => true);
            periodic = new(transport, result => {
                var key=$"{world.DamageContext.Phase}/entity{result.SourceEntityId}/{result.State}";
                PeriodicCounters[key]=PeriodicCounters.GetValueOrDefault(key)+1;
                if(result.State=="tick-applied") PeriodicCounters[key+"/hpDamage"]=PeriodicCounters.GetValueOrDefault(key+"/hpDamage")+result.AppliedDelta;
            });
            periodicPhase=world.Rng.NextDouble()*3;
            ManaRecovery=new(world,bot=>!activePlans.ContainsKey(bot));
        }
        NpcOrdinaryState State(SimPartyNpc source)
        {
            if (!states.TryGetValue(source.EntityId, out var state)) states[source.EntityId] = state = new();
            return state;
        }
        bool Spec(NpcOrdinaryPlan numeric, out CombatActionSpec? spec)
        {
            if (numeric.ActionOverride != null) return NpcOrdinaryState.TryGetFallbackSpec(numeric, out spec, out _);
            if (catalog.TryGet(numeric.ActionId, out spec) && spec?.Effects.Length == 1) return true;
            return NpcOrdinaryState.TryGetFallbackSpec(numeric, out spec, out _);
        }
        NpcOrdinaryPlan Numeric(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, CombatPeriodicDefinition? periodicAction = null)
        {
            var offset = source.Position - target.Position; offset.Y = 0;
            var dot = offset.Length() > .001f ? (offset.X * MathF.Sin(target.Rotation) + offset.Z * MathF.Cos(target.Rotation)) / offset.Length() : 1;
            return State(source).Prepare(preset, checked((int)(source.Proxy?.MaxMana ?? 0)), world.Events.Elapsed, MathF.Abs(dot) < .7071068f, periodicAction);
        }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        {
            plan = null;
            if(ManaRecovery.IsBusy(source)||activePlans.ContainsKey(source)||!transport.TryBind(source,out var sourceToken)||!transport.TryBind(target,out var targetToken))return false;
            CombatPeriodicDefinition? dot=null;
            var dotAction=preset.JobId switch {24=>16532u,28=>16540u,_=>0u};
            if(CombatPeriodicDefinitions.TryGet(dotAction,preset.JobId,90,out var candidate,out _) && periodic.NeedsRefresh(sourceToken!,targetToken!,candidate!.StatusId,world.Events.Elapsed))dot=candidate;
            var numeric = Numeric(world, source, target, preset, dot);
            CombatActionSpec? spec=null;
            Count(world,source,"prepareCalls");
            if (!numeric.Supported || (dot == null && (!Spec(numeric, out spec) || spec == null))) { Count(world,source,"prepareUnsupported"); Count(world,source,"prepareUnsupportedReason:" + (numeric.Supported ? "Missing supported action definition" : numeric.Reason)); return false; }
            Count(world, source, (dot?.Range ?? spec!.Range) < 0 ? "rangeDynamicRestrictedToContact" : "rangeStatic:" + (dot?.Range ?? spec!.Range));
            plan = new(numeric.CastMilliseconds / 1000f, numeric.RecastMilliseconds / 1000f, (uint)numeric.ManaCost, Math.Max(0, dot?.Range ?? spec!.Range), numeric.ActionId, numeric);
            if(System.Numerics.Vector3.Distance(source.Position,target.Position)>plan.Range+source.HitboxRadius+target.HitboxRadius) Count(world,source,"prepareOutOfRange");
            if(plan.CastSeconds>0 && source.MoveDestination is {} destination && System.Numerics.Vector3.DistanceSquared(source.Position,destination)>.01f) Count(world,source,"prepareMoving");
            if(source.Proxy?.Mana<plan.ManaCost)Count(world,source,"prepareInsufficientMana");
            return true;
        }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        {
            var started = !activePlans.ContainsKey(source) && !ManaRecovery.IsBusy(source) && plan.NumericPlan != null && State(source).MarkStarted(plan.NumericPlan);
            if(started)activePlans[source]=plan.NumericPlan!;
            Count(world, source, started ? "started" : "startRejected");
            return started;
        }
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan)
        {
            if (plan.NumericPlan != null) State(source).CancelStarted(plan.NumericPlan);
            if(activePlans.TryGetValue(source,out var current)&&ReferenceEquals(current,plan.NumericPlan))activePlans.Remove(source);
        }
        public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        {
            try { return plan.NumericPlan != null && ResolveNumeric(world,source,target,preset,executionId,plan.NumericPlan); }
            finally { if(activePlans.TryGetValue(source,out var current)&&ReferenceEquals(current,plan.NumericPlan))activePlans.Remove(source); }
        }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
            => ResolveNumeric(world, source, target, preset, executionId, Numeric(world, source, target, preset));
        private bool ResolveNumeric(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, NpcOrdinaryPlan numeric)
        {
            Count(world,source,"resolveCalls");
            var state = State(source);
            if(numeric.PeriodicAction != null)
            {
                if(!transport.TryBind(source,out var dotSource)||!transport.TryBind(target,out var dotTarget))return false;
                var request=new CombatPeriodicRequest(executionId,dotSource!,dotTarget!,numeric.PeriodicAction,numeric.Profile,preset.SpellSpeed,preset.JobId,
                    new(DsrCombatModifiers.OrdinaryOutgoingContextKnown(source.ActiveStatuses.Select(s=>s.StatusId))&&DsrCombatModifiers.OrdinaryTargetContextKnown(target.ActiveStatuses.Select(s=>s.StatusId)),"Reviewed neutral statuses; headless periodic reference"),
                    new((ushort)numeric.ActionId,0,0,0,5,"Headless periodic application"),periodicPhase);
                var prepared=periodic.Prepare(request,out var periodicResult);
                if(prepared!=null)periodicResult=periodic.Apply(prepared,world.Events.Elapsed);
                if(periodicResult.State!="applied")return false;
                Count(world,source,"periodicApplication");
                return state.Commit(numeric,world.Events.Elapsed);
            }
            if (!numeric.Supported || !Spec(numeric, out var spec) || spec == null ||
                !transport.TryBind(source, out var from) || !transport.TryBind(target, out var to)) return false;
            var specKey = System.Text.Json.JsonSerializer.Serialize(spec);
            if (!services.TryGetValue(specKey, out var service)) services[specKey] = service = new(new([spec]), transport);
            var result = service.Resolve(new(executionId, from!, to!, spec.ActionId, numeric.Profile,
                new Dictionary<uint, int> { [68] = (int)preset.JobId, [72] = 90 },
                preset.Action.Formula == DirectFormula.PhysicalDamage ? CombatResolutionFormula.PhysicalDamage : CombatResolutionFormula.CasterDamage,
                new(DsrCombatModifiers.OrdinaryOutgoingContextKnown(source.ActiveStatuses.Select(s => s.StatusId)) && DsrCombatModifiers.OrdinaryTargetContextKnown(target.ActiveStatuses.Select(s => s.StatusId)),
                    "NPC ordinary baseline; CN2775/2776 modify incoming damage transfer,2777 restricts swap; all other statuses unsupported",
                    ExtraDamageMultiplier: numeric.DamageMultiplier, ExtraDamageMultiplierSource: NpcOrdinaryState.SourceRevision),
                new((ushort)spec.ActionId, 0, 0, 0, preset.Action.Formula == DirectFormula.PhysicalDamage ? (byte)1 : (byte)5,
                    "headless DamageKinds reference delivery; weapon attack subtype not calibrated", numeric.ActiveComboActionId != 0 ? CombatComboMarker.Continuation : CombatComboMarker.Starter),
                new(false, Math.Max(0, spec.Range), "Static catalog range; dynamic range conservatively restricted to hitbox contact"),
                ExclusiveResponseOwnership: true, ActiveComboActionId: numeric.ActiveComboActionId, NpcActionDefinition: spec));
            if (result.State == "applied")
            {
                Applied++;
                Count(world,source,"applied");Count(world,source,"hpDamage",result.AppliedDelta);
                Count(world,source,$"action{spec.ActionId}");
                LastAppliedAt = world.Events.Elapsed;
                LastAppliedAction = spec.ActionId;
                LastAppliedTarget = target.EntityId;
                var committed = state.Commit(numeric, world.Events.Elapsed);
                if (committed && numeric.ManaOnApplication > 0) source.RestoreMana((uint)numeric.ManaOnApplication);
                return committed;
            }
            Rejections[result.Reason] = Rejections.GetValueOrDefault(result.Reason) + 1;
            Count(world,source,"rejected:"+result.Reason);
            return false;
        }
    }

    [TestCase(false, TestName = "ProtectedReferenceFlow_EightBots_NumericalBaseline")]
    [TestCase(true, TestName = "ProtectedReferenceFlow_SevenBots_StaticScholar_MeteorRegression")]
    public void AuditNaturalProgressionUsingRealSettlementAndOrdinaryNpcActions(bool stationaryScholar)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { EnableTankMitigation = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = true;
        fake.BattleCharas.Player.ClassJob = 28;
        void Frame() => fake.Frame(1f / 30f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { }); Frame();
        var resolver = new Resolver(game.World);
        var scenario = new DsrScenario(DsrStart.P1Knights, () => game.GodMode, resolver);
        IPartyProvider roster = stationaryScholar ? new LocalPartyProvider { RoleOverride = PartyRole.ShieldHealer } : new Bots();
        game.StartScenario(new(scenario, roster, 0, 0, 7), _ => { }); Frame();
        Assert.That(game.World.Party.AllMembers().OfType<SimPartyNpc>().Count(), Is.EqualTo(stationaryScholar ? 7 : 8));
        var playerOrigin = game.World.Party.Player?.Position;
        if (stationaryScholar)
        {
            Assert.That(game.World.Party.PlayerRole, Is.EqualTo(PartyRole.ShieldHealer));
            Assert.That(game.World.Party.Player, Is.Not.Null);
        }
        var initialClock = game.Events.Elapsed;
        var meteorImpactCount = 0;
        var killedMeteors = new HashSet<string>();
        var meteorSpawned = false;
        uint? p7InitialHealth = null;
        var p7Samples = new Queue<(float Clock, uint Health, int Applied)>();
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            var actor = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
            actor.MaxMana = actor.Mana = 10000;
            if (NpcCombatPresets.TryGet(bot.ClassJob, out var preset)) actor.Health = actor.MaxHealth = preset!.MaxHealth;
        }
        var phases = new HashSet<string> { scenario.CurrentPhaseId };
        var phaseEnteredAt = new Dictionary<string, float> { [scenario.CurrentPhaseId] = 0 };
        var phaseAppliedAtEntry = new Dictionary<string, int> { [scenario.CurrentPhaseId] = 0 };
        var actorJobs = new Dictionary<string,uint>();
        var phaseFrames = new Dictionary<string,int>();
        for (var frame = 0; frame < 30 * 1800 && !scenario.Encounter.Cleared; frame++)
        {
            Frame(); resolver.Tick(game.World); phases.Add(scenario.CurrentPhaseId);
            phaseFrames[scenario.CurrentPhaseId]=phaseFrames.GetValueOrDefault(scenario.CurrentPhaseId)+1;
            foreach(var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
            {
                actorJobs[bot.EntityId.ToString("X8")]=bot.ClassJob;
                resolver.Count(game.World,bot,"frames");
                if(bot.Casting.IsCasting)resolver.Count(game.World,bot,"castingFrames");
                if(bot.MoveDestination is {} goal && System.Numerics.Vector3.DistanceSquared(bot.Position,goal)>.01f)resolver.Count(game.World,bot,"movementGoalFrames");
                if(DsrNpcCombat.SelectTarget(scenario.Encounter,Enumerable.Range(0,8).First(slot=>ReferenceEquals(game.World.Party.Get(slot),bot)))==null)resolver.Count(game.World,bot,"noRuleTargetFrames");
                if(bot.ActionsLocked)resolver.Count(game.World,bot,"lockedFrames");
            }
            if (!phaseEnteredAt.ContainsKey(scenario.CurrentPhaseId))
            {
                phaseEnteredAt[scenario.CurrentPhaseId] = game.Events.Elapsed - initialClock;
                phaseAppliedAtEntry[scenario.CurrentPhaseId] = resolver.Applied;
            }
            if (stationaryScholar) Assert.That(game.World.Party.Player!.Position, Is.EqualTo(playerOrigin), "The player must remain stationary without AI/input actions.");
            if (scenario.CurrentPhaseId == "P5Thordan")
            {
                var meteors = scenario.Encounter.Actors.Where(a => a.Key.StartsWith("Meteor")).ToArray();
                meteorSpawned |= meteors.Length > 0;
                foreach (var meteor in meteors.Where(m => m.HP <= 0)) killedMeteors.Add(meteor.Key);
                meteorImpactCount = Math.Max(meteorImpactCount, scenario.Encounter.Cues.Count(c => c.ActionId == 27544));
            }
            if (scenario.CurrentPhaseId == "P7DragonKing" && game.World.Children.OfType<SimEnemy>().FirstOrDefault(a => a.BNpcBaseId == 0x3148) is { } finalBoss)
            {
                p7InitialHealth ??= finalBoss.Health;
                if (frame % 30 == 0)
                {
                    p7Samples.Enqueue((game.Events.Elapsed - initialClock, finalBoss.Health, resolver.Applied));
                    if (p7Samples.Count > 10) p7Samples.Dequeue();
                }
            }
            if (frame % 90 == 89)
                foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
                    if (NpcCombatPresets.TryGet(bot.ClassJob, out var preset))
                        bot.RestoreMana((uint)NpcOrdinaryState.ManaPerCombatTick(preset!));
        }
        var auditJson=System.Text.Json.JsonSerializer.Serialize(new
        {
            P7InitialNativeHealth = p7InitialHealth,
            LastAppliedClock = resolver.LastAppliedAt - initialClock, resolver.LastAppliedAction, resolver.LastAppliedTarget,
            LastP7NativeHealthSamples = p7Samples.Select(sample => new { sample.Clock, sample.Health, sample.Applied }),
            SimulationSeconds = game.Events.Elapsed - initialClock, meteorSpawned, meteorImpactCount, KilledMeteors = killedMeteors.Count,
            Phases = phases, PhaseEnteredAt = phaseEnteredAt, PhaseAppliedAtEntry = phaseAppliedAtEntry, scenario.CurrentPhaseId, scenario.Encounter.Time, scenario.Encounter.Cleared, resolver.Applied, resolver.Rejections,
            Actors = scenario.Encounter.Actors.Select(a => new { a.Key, a.HP, a.Targetable }),
            Failures = scenario.Encounter.Failures.Take(10).Select(f => f.Reason),
            LimitBreak = game.World.Party.LimitBreak.FilledBars,
            PhaseSecondsFromFrames=phaseFrames.ToDictionary(pair=>pair.Key,pair=>pair.Value/30d),
            resolver.JobCounters, resolver.PeriodicCounters, resolver.ManaCounters, ActorJobs=actorJobs, ManaResults=resolver.ManaRecovery.Results,
            CastTraffic=fake.BattleCharas.Timeline.Rows.Where(row=>actorJobs.ContainsKey(row["actor"]) && (row["kind"]=="cast"||row["kind"]=="ac"&&row["id"]=="0xF"))
                .GroupBy(row=>$"job{actorJobs[row["actor"]]}/{row["kind"]}/{row["id"]}").ToDictionary(group=>group.Key,group=>group.Count()),
            Scope = (stationaryScholar ? "7 NPCs + stationary SCH player in ShieldHealer seat; meteor regression; " : "8 NPCs numerical baseline; may defeat P5 before meteors; ") + "1800s protected audit; native boss HP baseline uncalibrated; no injected kills, phase completion or LB"
        });
        var auditPath=Path.Combine(TestContext.CurrentContext.WorkDirectory,$"dsr-progression-{(stationaryScholar?"seven":"eight")}-jobs.json");
        File.WriteAllText(auditPath,auditJson);TestContext.AddTestAttachment(auditPath);
        TestContext.Progress.WriteLine(auditJson);
        Assert.That(game.Events.Elapsed - initialClock, Is.LessThanOrEqualTo(1801));
        if (stationaryScholar)
        {
            Assert.That(meteorSpawned, Is.True, "This regression must traverse P5 meteors.");
            Assert.That(meteorImpactCount > 0 || killedMeteors.Count == 8, Is.True, "Meteors must actually impact or all die from ordinary combat settlement.");
        }
        Assert.That(resolver.Applied, Is.GreaterThan(0), "The audit must exercise real numerical settlement.");
        Assert.That(phases, Does.Contain("P1PureHeart"), "Native zero HP must complete the two-knight gate without float residuals.");
        Assert.That(phases, Is.EquivalentTo(DsrDuty.Starts.Select(start => start.Start.ToString()).Distinct()));
        if (!stationaryScholar)
            Assert.That(scenario.Encounter.Cleared, Is.True, "Eight-NPC protected reference flow must complete through real settlement.");
        else
        {
            Assert.That(scenario.CurrentPhaseId, Is.EqualTo("P7DragonKing"));
            Assert.That(p7Samples.Count, Is.GreaterThan(1));
            Assert.That(p7Samples.Last().Health, Is.LessThan(p7InitialHealth!.Value));
            Assert.That(p7Samples.Last().Health, Is.LessThan(p7Samples.First().Health), "Native P7 health must still fall during the final sampled window.");
            Assert.That(p7Samples.Last().Applied, Is.GreaterThan(p7Samples.First().Applied));
        }
        game.Leave(); Frame();
    }
}







