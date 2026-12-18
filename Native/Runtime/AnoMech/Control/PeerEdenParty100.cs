using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Control;


// The peer's encounter adapter for the existing FruPartyCombat schedule. The host remains the
// phase authority (RoomPhase) and the source of mirrored enemies; this adapter only maps the
// already-received room clock/targets into the FruPartyCombat/AI contract.
internal sealed class PeerFruPartyEncounter(SimWorld world) : IFruPartyCombatEncounter
{
    public bool LocalSeatOnly => true;
    private EdenPhase StartingPhase => Plugin.Game.ActiveScenario is FruEncounterScenario scenario
        ? scenario.StartingPhase : EdenPhase.Fatebreaker;

    public EdenPhase CombatPhase => Enum.TryParse<EdenPhase>(Plugin.Multiplayer?.Session.RoomPhase, out var phase)
        ? phase : StartingPhase;

    public bool PartyPreparation => Plugin.Multiplayer is { InSession: true } &&
        Plugin.Game.LastRun is { Ended: false, Mode: SessionMode.Peer, OpeningCountdownDue: float due } &&
        world.Events.Elapsed < due;

    public IReadOnlyList<SimEnemy> DamageTargets => world.Children.OfType<SimEnemy>()
        .Where(CombatAttackTarget.Available).ToArray();

    public bool CanApplyPartyDamage(SimWorld currentWorld, SimCharacter source, SimEnemy target,
        uint actionId, DamageEventContext acceptedContext) =>
        ReferenceEquals(currentWorld, world) && world.Children.Contains(target) && CombatAttackTarget.Available(target);
}
