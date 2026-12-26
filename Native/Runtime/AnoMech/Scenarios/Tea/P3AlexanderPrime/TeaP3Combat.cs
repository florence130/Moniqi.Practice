using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Tea.I2TemporalStasis;
using static AnoMech.Scenarios.Tea.TeaConstants;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Tea.P3AlexanderPrime;

public partial class TeaP3AlexanderPrimeScenario : IEncounterLimitBreak
{
    internal string OpeningId { get; init; } = TeaControlDuty.P3Na;
    internal const uint Provoke = 7533;
    // The role request is resolved against the actor's actual job, including swapped seats.
    internal const uint Resistance = 7548;
    private readonly bool numerical;
    private readonly bool beginWithStasis;
    private readonly TeaI2TemporalStasisScenario stasis = new();
    private readonly Dictionary<SimCharacter, (uint Action, float Until)> pending = [];
    private readonly Dictionary<(SimCharacter, uint), float> released = [];
    private readonly HashSet<(SimCharacter, uint)> provokes = [];
    private IDutyNumbers? previousNumbers;
    private TeaEncounterNumbers? numbers;
    private EventScheduler.Scope? waveScope, enrageScope;
    private float origin;
    private bool primeDown, chaserDown, justiceDown, moveParty, failed;
    private float? judgmentAt;
    private bool IncludeStasis => beginWithStasis && Practiced.Practice == P3Practice.WholePhase;
    internal float Elapsed => world.Events.Elapsed - origin;
    internal TeaI2TemporalStasisState? StasisState => stasis.LastState;
    internal bool AddsDefeated => chaserDown && justiceDown;
    internal float? JudgmentAt => judgmentAt;
    internal SimEnemy? Justice => bruteJustice;
    internal SimEnemy? Prime => alexanderPrime;

    // The common native LB handler verifies the owner's job, cast, range, gauge
    // revision and delayed impact. Only the two route scripts assign a tank LB.
    bool IEncounterLimitBreak.OwnsLimitBreak => numerical && numbers != null;
    LimitBreakAim? IEncounterLimitBreak.AssignedLimitBreak(SimCharacter actor) => null;
    IReadOnlyList<SimEnemy> IEncounterLimitBreak.LimitBreakTargets(SimCharacter actor) =>
        ((ICombatEncounter90)this).TargetsFor(actor);
    uint IEncounterLimitBreak.LimitBreakDamage(uint action, SimEnemy target) =>
        LimitBreakHandler.DamageAtMeleeReference(action, LimitBreakHandler.MeleeThreeDamage);
    void IEncounterLimitBreak.LimitBreakReleased(ActionReleased release, int level) { }

    // The standalone catalog retains AnoMech's isolated practice clocks and scripted downs.
    public TeaP3AlexanderPrimeScenario() : this(false, false) { }
    internal TeaP3AlexanderPrimeScenario(bool numerical, bool beginWithStasis = true)
    {
        this.numerical = numerical;
        this.beginWithStasis = beginWithStasis;
    }

    public bool CanComplete => !numerical || combatComplete && !failed;
    CombatJobSync ICombatEncounter90.Sync => numerical ? CombatJobSync.Level80Item475V1 : CombatJobSync.Standalone;
    bool ICombatEncounter90.CombatComplete => combatComplete || failed;
    bool ICombatEncounter90.HoldsOffense(SimCharacter source) => numerical && world != null &&
        world.Party.IsBotDriven(source) && world.Party.AutoStop.Holding(world);
    CombatEquipment90 ICombatEncounter90.Equipment(uint job, IReadOnlyList<uint> roster) => CombatGear475.For(job, roster);

    private void StartRun(int? selectedAi)
    {
        if (numerical && Practiced.Practice != P3Practice.WholePhase)
            throw new InvalidOperationException("A synchronized TEA opening must use the full P3 timeline.");
        state = null!;
        LastState = null;
        primeDown = chaserDown = justiceDown = failed = combatComplete = false;
        moveParty = selectedAi is 0 or 1;
        judgmentAt = null;
        pending.Clear();
        released.Clear();
        provokes.Clear();
        origin = world.Events.Elapsed + (IncludeStasis ? 24.8f : 0f);
        if (numerical)
        {
            previousNumbers = world.Numbers;
            world.Numbers = numbers = new(world, this);
            waveScope = world.Events.CreateScope();
            enrageScope = world.Events.CreateScope();
        }
        if (IncludeStasis) stasis.RunOpening(world, selectedAi, () => StartPrime(selectedAi));
        else StartPrime(selectedAi);
    }

    public void OnRunEnd(SimWorld ending)
    {
        if (!ReferenceEquals(ending, world)) return;
        waveScope?.Dispose();
        enrageScope?.Dispose();
        if (numbers != null && ReferenceEquals(world.Numbers, numbers)) world.Numbers = previousNumbers;
        numbers = null;
        previousNumbers = null;
        foreach (var member in party.AllMembers()) member.UnregisterKnockbackImmunity(this);
        pending.Clear();
        released.Clear();
        provokes.Clear();
    }

    private SimCharacter? EncounterMember(SimCharacter source)
    {
        if (world == null || !numerical) return null;
        if (source is ISimPartyMember seat && ReferenceEquals(party.Get(seat.Role), source)) return source;
        if (source is SimEnemy { IsActive: true, SpawnConfig: { IsHostile: false, PetOwnership: { } pet } } summon &&
            world.Children.Contains(summon)) return party.AllMembers().FirstOrDefault(m => m.EntityId == pet.OwnerEntityId);
        return null;
    }

    private bool PrimeOpen => !primeDown && alexanderPrime is { Targetable: true } boss &&
        !boss.HasStatus(StatusId.Invincibility) && (Elapsed < 196.76f || AddsDefeated);

    IReadOnlyList<SimEnemy> ICombatEncounter90.TargetsFor(SimCharacter source)
    {
        if (state == null || failed || combatComplete || EncounterMember(source) == null) return [];
        if (PrimeOpen && CombatAttackTarget.Available(alexanderPrime!)) return [alexanderPrime!];
        if (Elapsed < 197.92f) return [];
        var targets = new List<SimEnemy>(2);
        if (!chaserDown && cruiseChaser != null && CombatAttackTarget.Available(cruiseChaser)) targets.Add(cruiseChaser);
        if (!justiceDown && bruteJustice != null && CombatAttackTarget.Available(bruteJustice)) targets.Add(bruteJustice);
        return targets;
    }

    float ICombatEncounter90.TargetWindowRemaining(SimEnemy target)
    {
        if (!numerical || failed || !CombatAttackTarget.Available(target)) return 0;
        var clock = Elapsed;
        if (target == alexanderPrime && PrimeOpen)
            return clock switch
            {
                >= 2 and < 31.85f => 31.85f - clock,
                >= 91.45f and < 123.27f => 123.27f - clock,
                >= 165.19f and < 196.76f => 196.76f - clock,
                _ => AddsDefeated ? MathF.Max(0, DivineJudgmentEnds - clock) : 0,
            };
        if (target == cruiseChaser && !chaserDown) return MathF.Max(0, 223.01f - clock);
        return target == bruteJustice && !justiceDown ? MathF.Max(0, DivineJudgmentEnds - clock) : 0;
    }

    float ICombatEncounter90.UntargetableDurationAfterWindow(SimEnemy target) =>
        target != alexanderPrime || !PrimeOpen ? 0 : Elapsed switch
        {
            < 31.85f => 91.45f - 31.85f,
            < 123.27f => 165.19f - 123.27f,
            < 196.76f => 197.92f - 196.76f,
            _ => 0
        };
    bool ICombatEncounter90.HasSuccessor(SimEnemy target) => numerical && !failed && !primeDown &&
        (target == cruiseChaser || target == bruteJustice || target == alexanderPrime && Elapsed < 196.76f);
    float? ICombatEncounter90.TargetReturnsIn => world == null || failed || primeDown ? null : Elapsed switch
    {
        < 2 => 2f - Elapsed,
        >= 31.85f and < 91.45f => 91.45f - Elapsed,
        >= 123.27f and < 165.19f => 165.19f - Elapsed,
        >= 196.76f and < 197.92f => 197.92f - Elapsed,
        _ => null
    };
    float? ICombatEncounter90.SecondTargetIn(SimCharacter source) => state != null &&
        Elapsed >= 196.76f && !justiceDown && !chaserDown ? MathF.Max(0, 198.92f - Elapsed) : null;
    bool ICombatEncounter90.HoldsPosition(SimCharacter source) => moveParty && party.IsBotDriven(source) &&
        (state == null || Elapsed is < 23 or >= 31 and < 91.6f or >= 94 and < 113 or >= 122 and < 166.3f);
    bool ICombatEncounter90.HoldsFacing(SimCharacter source, float releaseIn) => moveParty && state != null &&
        source is ISimPartyMember seat && state.NumberOf(seat.Role) % 2 == 1 && Elapsed + releaseIn is >= 138 and <= 155;
    float ICombatEncounter90.NextImmediateMoveIn(SimCharacter source)
    {
        if (!moveParty || !party.IsBotDriven(source)) return float.MaxValue;
        var clock = Elapsed;
        foreach (var at in Departures) if (at > clock) return at - clock;
        return float.MaxValue;
    }
    private static readonly float[] Departures = [-24.5f, -16.7f, 1f, 22.4f, 32f, 36.8f, 49.25f, 51f, 56f,
        60.5f, 62.7f, 64.8f, 73f, 80.35f, 88.5f, 91.6f, 112.3f, 123.5f, 125.8f, 132.95f, 139.8f, 142.1f,
        146.25f, 146.6f, 147.7f, 150.85f, 152f, 152.3f, 155.1f, 156.25f, 161.2f, 166.3f, 194.8f];

    SimCharacter? IPartyEnmitySource.EnmityHolder(SimEnemy enemy) => numerical && enemy == alexanderPrime && PrimeOpen
        ? LivingOrNext(alexanderPrimeTank) : null;

    internal void Request(PartyRole role, uint action, SimCharacter? target = null)
    {
        if (party.Get(role) is not { } member || !member.IsAlive() || !party.IsBotDriven(member) || member.ActionsLocked) return;
        if (action == Provoke && (target != alexanderPrime || target is not SimEnemy { Targetable: true } || !role.IsTank())) return;
        if (numerical)
        {
            if (action == Resistance)
            {
                if (member.Proxy is not { } actor || CombatJobCatalog.Find(actor.ClassJob) is not { } job ||
                    CombatRoleResistance.For(job.Key, Level) is not { } rule) return;
                action = rule.ActionId;
            }
            pending[member] = (action, Elapsed + (action == Provoke ? 3.2f : 2.4f));
            return;
        }
        // Isolated movement drills have no job runtime. Never create a grant in an owned run.
        if (action == Provoke) TurnOnProvoke(member);
        else if (action == Resistance)
        {
            var until = world.Events.Elapsed + (float)CombatRoleResistance.Duration;
            var life = member.LifeRevision;
            member.RegisterKnockbackImmunity(this, () => world.Events.Elapsed < until && member.LifeRevision == life &&
                party.IsBotDriven(member) && member is not SimPartyNpc { NavigationEnabled: false });
        }
    }

    uint? ICombatEncounter90.AssignedAbility(SimCharacter source, SimEnemy target)
    {
        if (!moveParty || target != alexanderPrime || !PrimeOpen || !party.IsBotDriven(source)) return null;
        if (pending.TryGetValue(source, out var request) && request.Action == Provoke && request.Until > Elapsed) return Provoke;
        if (Elapsed is >= 171 and < 174 && source.Proxy is { } native)
            return CombatJobCatalog.Find(native.ClassJob)?.Role switch
            {
                "caster" when !target.HasStatusFromAnySource(1203) => 7560,
                "melee" when !target.HasStatusFromAnySource(1195) => 7549,
                _ => null
            };
        return null;
    }

    void ICombatEncounter90.ConfirmAbility(SimCharacter source, SimEnemy target, uint action, uint global)
    {
        if (!numerical || action != Provoke || global == 0 || target != alexanderPrime || !PrimeOpen ||
            source is not ISimPartyMember seat || !seat.Role.IsTank() || EncounterMember(source) != source ||
            !provokes.Add((source, global))) return;
        pending.Remove(source);
        TurnOnProvoke(source);
    }

    void ICombatEncounter90.ConfirmSupport(SimCharacter source, uint action)
    {
        if (pending.TryGetValue(source, out var request) && request.Action == action) pending.Remove(source);
        released[(source, action)] = Elapsed;
    }

    int ICombatEncounter90.ReservedHealingCharges(SimCharacter source) =>
        source.Proxy?.ClassJob == 28 && Elapsed >= 195 && !released.ContainsKey((source, 188)) ? 1 : 0;

    IEnumerable<EncounterSupport90> ICombatEncounter90.SupportFor(SimCharacter source)
    {
        if (!moveParty || !numerical || failed || combatComplete || source is not ISimPartyMember seat ||
            source.Proxy is not { } actor || !party.IsBotDriven(source) || EncounterMember(source) != source) yield break;
        if (pending.TryGetValue(source, out var request) && request.Action != Provoke && request.Until > Elapsed)
            yield return new(request.Action);
        if (judgmentAt is { } start && Elapsed - start is >= 4 and < 11)
        {
            if (actor.ClassJob == 28) yield return new(188, Ground: System.Numerics.Vector3.Zero);
            if (actor.ClassJob == 24 && party.ActiveMembers().Any(member => member.Health < member.MaxHealth))
                yield return new(124);
        }
        if (Elapsed is >= 20.36f and < 22.7f or >= 91.5f and < 103.5f or >= 111.83f and < 114.6f &&
            party.Get(alexanderPrimeTank) is { } victim && victim.Health < victim.MaxHealth * (Elapsed < 103.5f && Elapsed > 90 ? .80f : .45f))
        {
            if (actor.ClassJob == 24) yield return new(140, Recipient: victim);
            if (actor.ClassJob == 28) yield return new(189, Recipient: victim);
            if (actor.ClassJob == 33) yield return new(3614, Recipient: victim);
            if (actor.ClassJob == 40) yield return new(24296, Recipient: victim);
            if (source == victim && actor.ClassJob == 21) yield return new(3552);
        }
        foreach (var id in Defenses(seat.Role, actor.ClassJob))
            if (id != 0 && (!released.TryGetValue((source, id), out var last) || Elapsed - last > 4)) yield return new(id);
    }

    private IEnumerable<uint> Defenses(PartyRole role, uint job)
    {
        var time = Elapsed;
        // The second Heat is followed by two autos before the spears. Mitigate the
        // cast itself and save the ten-second invulnerability for all three spears.
        if (role.IsTank() && role == alexanderPrimeTank && time is >= 10.75f and < 12.9f or >= 102.65f and < 106.6f)
            yield return job switch { 19 => 30, 21 => 43, 32 => 3638, 37 => 16152, _ => 0u };
        if (role.IsTank() && role == alexanderPrimeTank && time is >= 96.5f and < 101)
            yield return job switch { 19 => 17, 21 => 44, 32 => 3636, 37 => 16148, _ => 0u };
        if (role.IsTank() && role == alexanderPrimeTank && time is >= 8f and < 10f or >= 98 and < 100) yield return 7531;
        if (role == MainTank && time is >= 171 and < 173.3f || role == OffTank && chaserDown && !justiceDown) yield return 7535;
        var final = judgmentAt is { } at && time - at is >= 9 and < 13;
        if (time is >= 52.5f and < 54 or >= 169 and < 172 or >= 195 and < 199 || final)
        {
            if ((time < 54 || final) && job is 23 or 31 or 38) yield return job switch { 23 => 7405u, 31 => 16889u, _ => 16012u };
            if (job == 40) yield return 24298;
            // Let the final wave's Galvanize expire before the last Succor. A weaker
            // barrier cannot be assumed to replace one already held by the recipient.
            if (job == 28 && (!final || time - judgmentAt!.Value >= 11f)) yield return 186;
            if (job == 33) yield return 3600;
            if (job == 24 && time < 54) yield return 16536;
        }
        if (time is >= 166.6f and < 169.5f or >= 194 and < 197)
        {
            if (job == 24) yield return 133;
            if (job == 28) yield return 16537;
        }
        if (time is >= 175 and < 178)
        {
            if (job == 24) yield return 16534;
            if (job == 28) yield return 3583;
            if (job == 40) yield return 24299;
            if (job == 33) yield return 3600;
        }
        if (time >= 202f && !justiceDown)
        {
            var stacks = bruteJustice?.FindStatus(StatusId.DamageUpStacking)?.Stacks ?? 0;
            if (stacks >= 4 && job == 24) yield return 16536;
            // The ranged party mitigation used during Inception is reserved for
            // Judgment. Spending it on the waves leaves it on cooldown after LB3.
            if (stacks >= 5 && job == 32) yield return 16471;
            if (stacks >= 5 && job == 37) yield return 16160;
            if (stacks >= 3 && job == 28) yield return 3583;
            if (stacks >= 3 && job == 40) yield return 24299;
            if (stacks >= 2 && job == 24) yield return 133;
        }
        if (time is >= 170 and < 173 or >= 177.5f and < 181 || time >= 202f && !justiceDown)
        {
            if (job == 28) yield return 186;
            if (job == 24) yield return 16534;
            if (job == 40) yield return 24286;
            if (job == 33) yield return 3600;
        }
    }

    uint ICombatEncounter90.ForecastRaidwide(uint cast) => cast is ActionId.MegaHoly or ActionId.IncineratingHeat ? cast : 0;

    public void OnDamageApplied(DamageApplied damage)
    {
        if (!numerical || failed || primeDown || damage.Context != world.DamageContext || damage.ActualDelta == 0 ||
            damage.Target.Actor is not SimEnemy { IsActive: true, Health: 1, HealthFloor: 1, Targetable: true } enemy ||
            damage.HealthAfter != 1 || damage.Target.EntityId != enemy.EntityId || damage.Target.GameObjectId != enemy.GameObjectId.Id ||
            damage.Source is not { } source || source.Actor.EntityId != source.EntityId || source.Actor.GameObjectId.Id != source.GameObjectId ||
            EncounterMember(source.Actor) == null) return;
        if (enemy == cruiseChaser && !chaserDown)
        {
            chaserDown = true;
            CruiseChaserGoesDown();
        }
        else if (enemy == bruteJustice && !justiceDown)
        {
            justiceDown = true;
            waveScope?.Dispose();
            RobotLeaves(bruteJustice, 0);
        }
        else if (enemy == alexanderPrime && AddsDefeated && PrimeOpen && Elapsed < DivineJudgmentEnds)
        {
            FinishPrime();
            return;
        }
        else return;
        if (!AddsDefeated || alexanderPrime == null) return;
        alexanderPrime.RemoveStatus(StatusId.Invincibility);
        alexanderPrime.HealthFloor = 1;
    }

    internal void AttemptTankLimitBreak()
    {
        if (!moveParty || failed || party.Get(MainTank) is not { } mt || party.Get(OffTank) is not { } ot ||
            !party.IsBotDriven(mt) || !party.IsBotDriven(ot)) return;
        var role = OpeningId == TeaControlDuty.P3Cn && ot is SimPartyNpc ? OffTank :
            mt is SimPartyNpc ? MainTank : OffTank;
        if (numerical)
        {
            if (!primeDown || judgmentAt is not { } at || Elapsed > at + 10.2f) return;
            if (!party.TryAssignedLimitBreak(party.Get(role)!, default) && party.LimitBreak.FilledBars == 3)
                world.Events.Add(.15f, AttemptTankLimitBreak);
        }
        else party.UseLimitBreak(role);
    }

    private void FinishPrime()
    {
        primeDown = true;
        enrageScope?.Dispose();
        AlexanderPrimeGoesDown();
        judgmentAt = Elapsed + SuccessAfterDown;
        world.Events.Add(SuccessAfterDown, () => alexanderPrime?.Cast(TeaActions.DivineJudgmentSuccess));
        world.Events.Add(SuccessAfterDown + EndAfterSuccess, AlexanderPrimeVanishes);
        world.Events.Add(SuccessAfterDown + .75f, () => countdown?.Cast(TeaActions.DivineJudgmentCountdown, System.Numerics.Vector3.Zero));
        foreach (var (after, line, ms) in CountdownLines)
            world.Events.Add(SuccessAfterDown + after, () => world.Talk(line, BNpcNameId.AlexanderCountdown, false, ms / 1000f, 0));
        world.Events.Add(SuccessAfterDown + RaidwideAfterSuccess, () => alexander?.Cast(TeaActions.DivineJudgmentRaidwide));
    }
}
