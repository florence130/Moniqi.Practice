using System;
using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Motion;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.SimObjects;

public sealed class SimPartyNpc : SimNpc, ISimPartyMember
{
    public PartyRole Role { get; set; }
    public byte ClassJob { get; }
    public string DisplayName { get; }
    public bool AiEnabled { get; set; } = true;
    internal bool NavigationEnabled => AiEnabled || SimulatedWalk?.AssignToOwner == true;
    // Yield only automatic actions. Movement and assigned mechanics continue during a manual weave.
    internal float ManualActionUntil { get; set; } = float.NegativeInfinity;

    internal SimPartyNpc(IBattleCharaProxy proxy, Coordinates coordinates, PartyRole role, byte classJob, string name, ObstacleField obstacles)
        : base(proxy, coordinates,
            self => new SimulatedMotion(() => self.Proxy, coordinates, self.ActorControl, obstacles, turnSpeed: null, npc: false))
    {
        Role = role;
        ClassJob = classJob;
        DisplayName = name;
    }

    public void UseSprint(float duration)
    {
        // Disabling an offline rotation does not revoke an explicit action.
        // A player-controlled room seat must wait for its owner's release.
        // Navigation also waits out a foreign Transcendent without claiming or removing it.
        if (ActionsLocked || HasStatusFromAnySource(418) || !AiEnabled && Plugin.Multiplayer?.IsPlayerRoomSeat(this) == true) return;
        SprintHandler.Apply(this, duration);
    }

    internal bool EnterCombatOnSpawn { get; set; }

    protected override void OnPacketSpawned(IBattleCharaProxy chara)
    {
        ActorControl.ZoneIn();
        if (!EnterCombatOnSpawn) return;
        EnterCombatOnSpawn = false;
        if (!Dead) ActorControl.SetInCombat(true);
    }

    internal override void ClearRunState()
    {
        EnterCombatOnSpawn = false;
        base.ClearRunState();
    }

    public void OnKilled(bool byEnvironment)
    {
        GoDown(byEnvironment);
    }
}
