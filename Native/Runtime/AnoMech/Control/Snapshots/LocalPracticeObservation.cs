#nullable enable
using System.Linq;
using System.Text.Json;
using AnoMech.Cn;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Implementations.Interop;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.Native.Interfaces;
using Lumina.Excel.Sheets;

namespace AnoMech.Control;

// The file inbox predates the pipe protocol. Its diagnostic JSON has a separate wire shape.
internal static class LocalPracticeObservation
{
    private static Game Game => Plugin.Game;

    internal static string Serialize(RunController runs, ClientCombatRuntime? combatRuntime)
    {
        var retirement = NativePetRetirementState.Capture();
        return JsonSerializer.Serialize(new
        {
            Build = typeof(Plugin).Assembly.GetName().Version!.ToString(), GameVersion = CnClientRelease.Current.GameVersion,
            Status = Game.Zone != null && !Game.ZoneReady ? "Entering" :
                Game.Zone == null && !retirement.Clear ? "Stopping" : Game.Status.ToString(), Zone = Game.Zone?.Name,
            Scenario = Game.ActiveScenario?.Name, Game.Paused,
            Dsr = CaptureDragonsong(),
            WaitingOn = runs.StartWaitingOn,
            ClientTerritory = Plugin.ClientState.TerritoryType,
            NativeTerritory = ZoneControl.Current?.ObservedNativeTerritory,
            SceneLoad = SceneLoadObservation.Capture(),
            Player = CapturePlayer(),
            CombatStats = CaptureCombatStats(),
            LimitBreak = new { SimulatedUnits = Game.World.Party.LimitBreak.CurrentUnits,
                NativeClientDisplay = Natives.LimitBreak.Read(), Scope = "Local client gauge display, not a server generation observation." },
            CombatSettlement = combatRuntime?.Snapshot,
            PracticeJob = PracticeJobOverride.Current?.CaptureSnapshot(),
            PetRetirement = retirement,
            PetCommandContext = (Natives.BattleCharas as Core.Native.Interfaces.ICombatPetCommandContext)?.ReadPetCommandContext(Natives.BattleCharas.LocalPlayer.EntityId),
            BgmPlayback = (Natives.Bgm as Bgm)?.CapturePlaybackState(),
            OwnedActors = CaptureNativeOwnedActors(),
            OwnedEventObjects = Core.Native.Implementations.Interop.EventObjectReadback.Capture(
                Game.World.Children.OfType<Core.SimObjects.SimEventObject>()
                    .Where(actor => actor.IsActive && actor.EntityId != 0)
                    .ToDictionary(actor => actor.EntityId, actor => actor.EObjRowId)),
            NativeCamera = NativeCameraReadback.Capture(),
            PracticeCamera = ZoneControl.Current?.CameraSnapshot,
            IntendedUse = Plugin.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(Plugin.ClientState.TerritoryType)?.TerritoryIntendedUse.RowId,
            IsContained = ZoneControl.Current?.IsContained ?? false,
            KeepaliveReady = ZoneControl.Current?.KeepaliveReady ?? false,
            KeepaliveRevoked = ZoneControl.Current?.KeepaliveRevoked ?? false,
            StartBlockedReason = Natives.Zone.StartBlockedReason(out _),
        });
    }

    private static object CapturePlayer()
    {
        var localPlayer = Plugin.ObjectTable.LocalPlayer;
        var actor = Natives.BattleCharas.LocalPlayer;
        return new
        {
            actor.EntityId,
            X = actor.Position.X,
            Y = actor.Position.Y,
            Z = actor.Position.Z,
            actor.Rotation,
            actor.Health,
            actor.MaxHealth,
            Cast = localPlayer == null ? null : new
            {
                localPlayer.IsCasting, localPlayer.CastActionId,
                localPlayer.CurrentCastTime, localPlayer.TotalCastTime,
                Conditions = ZoneControl.ObserveCastConditions(),
            },
            ShieldPercent = (actor as ICombatShieldReadback)?.ReadCombatShieldPercent(),
        };
    }

    private static object? CaptureDragonsong() =>
        Game.ActiveScenario is AnoMech.Scenarios.Dsr.DsrScenario activeDsr ? new
        {
            activeDsr.CurrentPhaseId, DamageContext = Game.World.DamageContext,
            EyeFeedback = activeDsr.EyeFeedback.ToArray(),
            EyeScene = activeDsr.EyeSceneSnapshot,
            UltimateEndScene = activeDsr.UltimateEndSceneSnapshot,
            WardScene = activeDsr.WardSceneSnapshot,
            HeavyImpactScene = activeDsr.HeavyImpactSceneSnapshot,
            StrengthFinaleScene = activeDsr.StrengthFinaleSceneSnapshot,
            SanctityIntroScene = activeDsr.SanctityIntroSceneSnapshot,
            SanctityRouteScene = activeDsr.SanctityRouteSceneSnapshot,
            SanctityGroundScene = activeDsr.SanctityGroundSceneSnapshot,
            SanctityCometScene = activeDsr.SanctityCometSceneSnapshot,
            SanctityPuddleScene = activeDsr.SanctityPuddleSceneSnapshot,
            P5OpeningScene = activeDsr.P5OpeningSceneSnapshot,
            P5WrathScene = activeDsr.P5WrathSceneSnapshot,
            P5FirstTrioScene = activeDsr.P5FirstTrioSceneSnapshot,
            P5DeathScene = activeDsr.P5DeathSceneSnapshot,
            P5FinaleScene = activeDsr.P5FinaleSceneSnapshot,
            P5SalvationScene = activeDsr.P5SalvationSceneSnapshot,
            P6WrothOrbs = activeDsr.P6WrothOrbsSnapshot,
            WrothSourceScene = activeDsr.WrothSourceSceneSnapshot,
            PureHeartSpearScene = activeDsr.PureHeartSpearSceneSnapshot,
            SkyblindScene = activeDsr.SkyblindSceneSnapshot,
            PlanarPrisonScene = activeDsr.PlanarPrisonSceneSnapshot,
            P7TransitionScene = activeDsr.P7TransitionSceneSnapshot,
            SoulTetherScene = activeDsr.SoulTetherSceneSnapshot,
            CounterGeirskogulScene = activeDsr.CounterGeirskogulSceneSnapshot,
            AkhMornTowerScene = activeDsr.AkhMornTowerSceneSnapshot,
            MornAfahTowerScene = activeDsr.MornAfahTowerSceneSnapshot,
            Chains = activeDsr.ChainSnapshot,
            RescuePresentation = activeDsr.RescuePresentation
        } : null;

    private static object CaptureCombatStats()
    {
        var reader = new CombatStatsReader();
        var supported = reader.TryRead(out var stats, out var reason);
        var equipmentSupported = new CombatEquipmentReader().TryRead(out var equipment, out var equipmentReason);
        var profileSupported = new CombatProfileReader().TryRead(out var profile, out var profileReason);
        uint? Global(int index) => reader.TryReadGlobalNumber(index, out var value, out _) ? value : null;
        return new { Supported = supported, Reason = reason, Snapshot = stats, Gnum68 = Global(68), Gnum72 = Global(72),
            Equipment = new { Supported = equipmentSupported, Reason = equipmentReason, Snapshot = equipment },
            NumericProfiles = new { Supported = profileSupported, Reason = profileReason, Snapshot = profile } };
    }

    private static object CaptureNativeOwnedActors()
    {
        var actors=Game.World.Children.OfType<Core.SimObjects.SimCharacter>()
            .Concat(Game.World.Party.AllMembers()).Where(actor=>actor.IsActive&&actor.Proxy!=null).Distinct().ToArray();
        return new { Count=actors.Length, Limit=128, Actors=actors.Take(128).Select(actor=>new
        {
            actor.EntityId, Kind=actor.GetType().Name, actor.Proxy!.ClassJob,
            actor.Health,actor.MaxHealth,TargetableStatus=actor.Proxy.TargetableStatus,ModelReady=actor.Proxy.IsModelReady,
            LocalPosition=new{actor.Position.X,actor.Position.Y,actor.Position.Z},
            WorldPosition=new{actor.Proxy.Position.X,actor.Proxy.Position.Y,actor.Proxy.Position.Z},
            NativeDraw=actor.Proxy.DescribeDrawState(),NativeTimeline=actor.Proxy.DescribeActionTimeline(),
            NativePetIdentity=actor is Core.SimObjects.SimEnemy { SpawnConfig.PetOwnership: not null } && actor.Proxy is Core.Native.Interfaces.ICombatPetReadback pet ? pet.ReadPetIdentity() : null,
            NativeTetherId=actor.Proxy.Exists?(ushort?)actor.Proxy.GetTetherId(0):null,
            NativeModelSlots=actor is Core.SimObjects.SimEnemy{BNpcBaseId:0x333D}?actor.Proxy.DescribeModelSlots():null
        }).ToArray() };
    }
}
