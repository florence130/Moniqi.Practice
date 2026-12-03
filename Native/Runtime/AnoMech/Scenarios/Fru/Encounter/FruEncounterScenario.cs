using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

// A single local ScenarioSession owns the roster, random streams, world and HP for the pull.
internal sealed class FruEncounterScenario : IScenario, IFruPartyCombatEncounter, IFruPandoraWingEnmity
{
    private sealed class DefaultMovement : IScenarioAi { public string Name => "Recorded party"; }
    private static readonly IPhase Opening = new Phase(FruZone.Instance, "", null, 0);
    private FruEncounterNumbers? numbers;
    private bool gaugeStarted;
    private IDutyNumbers? previousNumbers;
    private SimWorld world = null!;
    private FruEncounterRules rules = null!;
    private FruMechanicActors? stageActors;
    private EventScheduler.Scope? transition;
    private IWorldEventListener? sequence;
    private FruDamageReceipts? receipts;
    private SimCharacter? tank;
    private SimEnemy? defeatedPandora;
    public SimEnemy? CountdownTarget { get; private set; }
    private float pullAt;

    public bool CanPrecast(SimCharacter source, SimEnemy target, uint action, float castSeconds) =>
        PartyPreparation && CombatPhase == EdenPhase.Fatebreaker && ReferenceEquals(target, CountdownTarget) &&
        castSeconds > 0 && world.Events.Elapsed < pullAt && world.Events.Elapsed + castSeconds >= pullAt &&
        source.IsAlive() && target.IsAlive() && world.Party.AllMembers().Contains(source) &&
        (source.Proxy?.ClassJob, action) is (24, 25859) or (28, 25865) or (35, 25856);
    private readonly HashSet<Guid> acceptedProvokes = [];
    private readonly HashSet<uint> acceptedProvokePackets = [];
    private int? selectedAi;
    private bool changing, terminal;
    private float entered;
    private float junctionAt;

    internal FruEncounterScenario() : this(EdenPhase.Fatebreaker) { }
    private FruEncounterScenario(EdenPhase startingPhase) => StartingPhase = CombatPhase = startingPhase;

    // The defeated joint originals leave several actionable seconds before 40232 applies 2408.
    internal bool JointVictoryBeforeStun => CombatPhase == EdenPhase.Both && !changing && rules.BothDefeated &&
        rules.DarkCrystalsDestroyed == 0 && rules.Health(new(EdenActor.Fragment)) > 0;
    internal float? TimeUntilPandoraRelease => (sequence as FruPandoraSequence)?.TimeUntilFinalRelease;
    internal bool PreparingJunction => CombatPhase == EdenPhase.Ice && PreparingEntry(EdenPhase.Oracle) &&
        junctionAt - world.Events.Elapsed is > 0 and <= 5;
    internal bool PreparingEntry(EdenPhase next) => changing && rules.Phase == next;
    internal EdenPhase StartingPhase { get; }
    internal static FruEncounterScenario FromStage(EdenPhase stage) => stage switch
    {
        EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora => new(stage),
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Select a development entry from P2 to P5.")
    };

    public string Name => StartingPhase == EdenPhase.Fatebreaker ? "Futures Rewritten (Ultimate)" : $"Futures Rewritten ({StartingPhase} practice)";
    public IPhase Phase => Opening;
    public bool FreezeOnPartyDeath => false;
    public bool PartyPreparation { get; private set; }
    public bool CanComplete => terminal && defeatedPandora == null && CombatPhase == EdenPhase.Clear;
    public IReadOnlyList<IScenarioAi> AiStrats { get; } = [new DefaultMovement()];
    public EdenPhase CombatPhase { get; private set; }
    internal event Action<EdenPhase>? PhaseEntered;
    public IReadOnlyList<SimEnemy> DamageTargets => receipts?.DamageTargets ?? [];
    public bool CanApplyPartyDamage(SimWorld currentWorld, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext acceptedContext)
        => receipts?.CanApplyPartyDamage(currentWorld, source, target, actionId, acceptedContext) == true;

    internal RunScenarioParams CreateRun(int seed) => new(this, FruRecordedParty.Create(), 0, 0, seed);

    public void Run(SimWorld worldParam, int? ai)
    {
        world = worldParam;
        selectedAi = ai;
        rules = new(StartingPhase);
        tank = null;
        defeatedPandora = null;
        terminal = changing = gaugeStarted = false;
        previousNumbers = world.Numbers;
        world.Numbers = numbers = new(world);
        transition = world.Events.CreateScope();
        receipts = null;
        CombatPhase = StartingPhase;
        PartyPreparation = StartingPhase is EdenPhase.Fatebreaker or EdenPhase.Oracle;
        if (StartingPhase == EdenPhase.Oracle)
        {
            world.SetDamageContext("Eden Oracle practice preparation");
            AnnouncePull("Oracle practice: prepare during the transition.");
            At(FruPartyProfile.OraclePracticeLeadMs / 1000f, BeginOracleTransition);
            return;
        }
        if (!PartyPreparation)
        {
            Begin(StartingPhase);
            return;
        }
        world.SetDamageContext(EdenPhase.Fatebreaker.ToString());
        pullAt = world.Events.Elapsed + 15;
        stageActors = new(world);
        At(10f, () => CountdownTarget = Boss(EdenActor.Fatebreaker, 9707));
        AnnouncePull("Pull in 15 seconds.");
        foreach (int remaining in new[] { 10, 5, 4, 3, 2, 1 })
            At(15 - remaining, () => world.Announce(remaining == 1 ? "Pull in 1 second." : $"Pull in {remaining} seconds."));
        At(15f, () =>
        {
            PartyPreparation = false;
            Begin(EdenPhase.Fatebreaker);
            CountdownTarget = null;
            AnnouncePull("Engage!");
        });
    }

    private void AnnouncePull(string message)
    {
        world.Announce(message);
        Plugin.ToastGui.ShowNormal(message);
    }

    SimCharacter? IFruPandoraWingEnmity.CurrentEnmityTarget => Aggro();

    private SimCharacter? Aggro() => tank is { } current && current.IsAlive() ? current :
        world.Party.Get(PartyRole.MainTank) is { } mt && mt.IsAlive() ? mt :
        world.Party.Get(PartyRole.OffTank) is { } st && st.IsAlive() ? st : world.Party.ActiveMembers().FirstOrDefault();

    public void OnPlayerAction(PlayerAction action)
    {
        if (action.Step == PlayerActionStep.Resolved && action.ActionId == 7533 &&
            DamageTargets.FirstOrDefault(e => e.GameObjectId.Id == action.TargetId) is { } target &&
            world.Party.Player is { } player && player.IsAlive()) Provoke(target, player);
    }

    // Called by the recorded driver after its original 7533 response receives a global sequence.
    internal bool OnNpcProvokeReleased(ActionActorSnapshot? source, ActionActorSnapshot? target, DamageEventContext context,
        Guid execution, uint global)
    {
        if (global == 0 || execution == Guid.Empty || source is not { IsCurrent: true, Actor: SimPartyNpc npc } ||
            target is not { IsCurrent: true, Actor: SimEnemy boss } || !npc.Role.IsTank() ||
            !CanApplyPartyDamage(world, npc, boss, 7533, context) ||
            acceptedProvokes.Contains(execution) || acceptedProvokePackets.Contains(global)) return false;
        acceptedProvokes.Add(execution);
        acceptedProvokePackets.Add(global);
        Provoke(boss, npc);
        return true;
    }

    private void Provoke(SimEnemy target, SimCharacter source)
    {
        if (sequence is FruJointSequence joint) joint.Provoke(target, source);
        else
        {
            tank = source;
            target.SetTarget(source, follow: false);
        }
    }

    public void OnActionResolved(ActionResolved e) { sequence?.OnActionResolved(e); }
    public void OnActionReleased(ActionReleased e)
    {
        sequence?.OnActionReleased(e);
        ObserveResult();
    }
    public void OnDamageApplied(DamageApplied e) { sequence?.OnDamageApplied(e); ObserveResult(); }
    public void OnStatusAdded(StatusAdded e) => sequence?.OnStatusAdded(e);
    public void OnStatusLost(StatusLost e) => sequence?.OnStatusLost(e);
    public void OnTetherEnded(TetherEnded e) => sequence?.OnTetherEnded(e);

    public void Tick(float delta, float elapsed)
    {
        if (terminal)
        {
            // The original owns its normal death animation, fade and despawn. No retail cue delay is known.
            if (defeatedPandora is { IsActive: false })
            {
                defeatedPandora = null;
                RetireStage();
                if (!Plugin.Config.SuppressBgm) world.PlayBgm(18); // InstanceContent 30143.WinBGM
                world.Announce(CombatPhase == EdenPhase.Clear ? "Futures Rewritten (Ultimate) complete." : "Stage practice complete.");
            }
            return;
        }
        if (gaugeStarted) world.Party.LimitBreak.AdvanceReferencePassive(world.Events.Elapsed, !changing && !PartyPreparation);
        if (!world.Party.ActiveMembers().Any()) { rules.Wipe(0); Finish(); return; }
        switch (sequence)
        {
            case FruUsurperSequence p2: p2.Tick(delta); break;
            case FruOracleSequence p3:
                p3.AfterDamageDispatch();
                ObserveResult();
                break;
            case FruJointSequence p4: p4.Tick(delta); break;
            case FruPandoraSequence p5: p5.Tick(delta, world.Events.Elapsed - entered); break;
        }
    }

    private void ObserveResult()
    {
        if (changing || terminal || rules.Phase == CombatPhase) return;
        changing = true;
        receipts = null;
        if (rules.Phase == EdenPhase.Clear) { Finish(); return; }
        if (rules.Phase == EdenPhase.Wipe)
        {
            // Keep the successful ActionEffect's impact alive before stopping the failed run.
            float delay = rules.FailureAction == 40259 ? 4.3f : 1.4f;
            At(delay, Finish);
            return;
        }
        var next = rules.Phase;
        switch (next)
        {
            case EdenPhase.Usurper:
                RetireStage();
                At(4.2f, () => Begin(next));
                break;
            case EdenPhase.Ice:
                // Start its relative clock on the successful raidwide release. Its impact is due before Frost.
                float zeroRelease = world.Events.Elapsed;
                At(.24f, () => Begin(next, world.Events.Elapsed - zeroRelease));
                break;
            case EdenPhase.Oracle:
                RetireStage();
                BeginOracleTransition();
                break;
            case EdenPhase.Both when sequence is FruOracleSequence oracle:
                At(oracle.JointEntryAt - world.Events.Elapsed, () => Begin(next));
                break;
            case EdenPhase.Pandora:
                At(2.9f, () => { foreach (var member in world.Party.ActiveMembers()) member.SetPosition(new Vector3(0, 0, 14)); });
                At(67.44f, () => Begin(next));
                break;
        }
    }

    private void BeginOracleTransition()
    {
        junctionAt = world.Events.Elapsed + 13.34f;
        stageActors = new(world);
        var helper = stageActors.Helper(new(Vector3.Zero, 0), BNpcNameId.Usurper);
        At(13.34f, () => helper.Cast(new EnemyAction(40226) { Effects = [EnemyActionEffects.Damage()] }));
        At(FruPartyProfile.OracleTransitionMs / 1000f, () =>
        {
            bool practiceOpening = PartyPreparation;
            PartyPreparation = false;
            Begin(EdenPhase.Oracle);
            if (practiceOpening) AnnouncePull("Engage!");
        });
    }

    private void At(float delay, Action callback) => transition?.Run(() => world.Events.Add(delay, callback));

    private void Begin(EdenPhase phase, float sinceZeroRelease = 0f)
    {
        if (CountdownTarget == null) RetireStage();
        acceptedProvokes.Clear();
        acceptedProvokePackets.Clear();
        CombatPhase = phase;
        changing = false;
        if (CountdownTarget == null) world.SetDamageContext(phase.ToString());
        entered = world.Events.Elapsed;
        stageActors ??= new(world);
        if (!gaugeStarted)
        {
            var gauge = world.Party.LimitBreak;
            gauge.ConfigureEncounterPassive(world.Party.FilledSlots().Select(slot => new LimitBreakPartyMember(
                slot.member.Proxy?.ClassJob ?? 0, slot.role)), 3, 220, entered);
            // Last original gauge update before each direct entry, 6MaK/6. The full
            // entry earns its gauge from zero and carries it through every phase.
            gauge.Set(phase switch { EdenPhase.Usurper => 1.256f, EdenPhase.Oracle => 3f,
                EdenPhase.Both => .566f, EdenPhase.Pandora => 2.51f, _ => 0f });
            gaugeStarted = true;
        }
        switch (phase)
        {
            case EdenPhase.Fatebreaker:
                // The recorded Scholar pulls with Broil. Subsequent swings follow released Provokes.
                tank = world.Party.Get(PartyRole.ShieldHealer);
                var openingBoss = CountdownTarget ?? Boss(EdenActor.Fatebreaker, 9707);
                openingBoss.SetTarget(tank, follow: false);
                numbers!.BindFatebreaker(openingBoss);
                var breaker = new FruFatebreakerSequence(world, openingBoss, rules, Aggro, selectedAi != null);
                sequence = breaker; receipts = breaker.Receipts;
                break;
            case EdenPhase.Usurper:
                ApplyEnvironment(FruZone.P2);
                var usurper = new FruUsurperSequence(world, Boss(EdenActor.Usurper, BNpcNameId.Usurper, LayoutId.UsurperP2), rules, Aggro, selectedAi);
                sequence = usurper; receipts = usurper.Receipts;
                break;
            case EdenPhase.Ice:
                var ice = new FruIceSequence(world, rules, selectedAi != null, sinceZeroRelease, freshUsurper: StartingPhase == EdenPhase.Usurper);
                sequence = ice; receipts = ice.Receipts;
                break;
            case EdenPhase.Oracle:
                ApplyEnvironment(FruZone.P3);
                var oracle = new FruOracleSequence(world, Boss(EdenActor.Oracle, BNpcNameId.Oracle, LayoutId.OracleP3, Appearance.Oracle), rules, Aggro, selectedAi);
                sequence = oracle; receipts = oracle.Receipts;
                break;
            case EdenPhase.Both:
                ApplyEnvironment(FruZone.P4);
                var both = new FruJointSequence(world, rules, selectedAi);
                sequence = both; receipts = both.Receipts;
                break;
            case EdenPhase.Pandora:
                ApplyEnvironment(FruZone.P5);
                var pandora = new FruPandoraSequence(world, Boss(EdenActor.Pandora, BNpcNameId.Pandora, LayoutId.PandoraP5), rules, selectedAi);
                sequence = pandora; receipts = pandora.Receipts;
                if (StartingPhase != EdenPhase.Pandora && selectedAi.HasValue) new FruPositioning(world).EngagePandora();
                break;
        }
        PhaseEntered?.Invoke(phase);
    }

    private SimEnemy Boss(EdenActor actor, uint name, uint layout = 0, NpcAppearance? appearance = null)
    {
        var boss = stageActors!.Spawn(new((uint)actor, NameId: name, Level: 100, Targetable: true, LayoutId: layout, Appearance: appearance,
            MaxHealth: FruEncounterRules.Maximum(actor), Placement: new(Vector3.Zero, 0)));
        boss.SetTarget(Aggro(), follow: false);
        return boss;
    }

    private void ApplyEnvironment(IPhase phase)
    {
        if (phase.Weather is { } weather) world.Map.SetWeather(weather, 0f);
        foreach (var (slot, state) in phase.ArenaMapEffectOverrides) world.Map.AddEffect(state, slot);
        if (!Plugin.Config.SuppressBgm) world.PlayBgm(phase.Bgm);
    }

    private void Finish()
    {
        if (terminal) return;
        terminal = true;
        PartyPreparation = false;
        CombatPhase = rules.Phase == EdenPhase.Clear && StartingPhase != EdenPhase.Fatebreaker
            ? EdenPhase.StagePracticeComplete : rules.Phase;
        transition?.Dispose();
        if (sequence is FruPandoraSequence { DefeatedBoss: { } original } && rules.Phase == EdenPhase.Clear)
        {
            defeatedPandora = original;
            transition = world.Events.CreateScope();
            At(SimEnemy.DefaultCorpseFadeDelay, () =>
            {
                if (ReferenceEquals(defeatedPandora, original) && original.IsActive && !Plugin.Config.SuppressBgm)
                    world.FadeOutBgm(SimEnemy.CorpseFadeDuration);
            });
            receipts = null;
            world.SetDamageContext(CombatPhase.ToString(), EdenPhase.Pandora.ToString());
            world.SimEvents.Meter.Finish();
            return;
        }
        RetireStage();
        world.SetDamageContext(CombatPhase.ToString());
        if (CombatPhase == EdenPhase.Wipe) world.Fail(rules.FailureAction == 0 ? "The party was defeated." : $"Eden enrage ({rules.FailureAction}).", freeze: true);
    }

    private void RetireStage()
    {
        receipts = null;
        (sequence as IDisposable)?.Dispose();
        sequence = null;
        stageActors?.Dispose();
        stageActors = null;
        CountdownTarget = null;
    }

    public void OnRunEnd(SimWorld owner)
    {
        defeatedPandora = null;
        terminal = false;
        PartyPreparation = false;
        transition?.Dispose();
        RetireStage();
        if (ReferenceEquals(owner.Numbers, numbers)) owner.Numbers = previousNumbers;
    }
}
