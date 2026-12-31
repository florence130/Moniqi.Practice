#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private unsafe bool TryBindPlayerInput(SimEnemy enemy, ulong? selectedId, bool useModel, out ActionManager* manager, out BattleChara* native)
    {
        manager = null;
        native = null;
        if (useModel) return true;
        if (ActionManager.Addresses.GetActionStatus.Value == 0 || ActionManager.Addresses.GetActionInRangeOrLoS.Value == 0 ||
            ActionManager.Addresses.CanUseActionOnTarget.Value == 0)
        {
            playerAiGate = "target unbound";
            return false;
        }

        manager = ActionManager.Instance();
        native = DrawnPlayerTarget(enemy);
        if (manager == null || native == null)
        {
            playerAiGate = $"target {enemy.EntityId:X} native missing or undrawn";
            return false;
        }

        if (Plugin.TargetManager.Target?.GameObjectId == enemy.GameObjectId.Id) return true;
        if (selectedId.HasValue && game.World.Children.OfType<SimEnemy>().Any(other =>
            other.GameObjectId.Id == selectedId && CombatAttackTarget.Available(other))) return true;
        if (Plugin.ObjectTable.SearchById(enemy.GameObjectId.Id) is { } candidate && candidate.Address == (nint)native)
            Plugin.TargetManager.Target = candidate;
        return true;
    }

    private static unsafe BattleChara* DrawnPlayerTarget(SimCharacter actor)
    {
        var native = actor.Proxy == null ? null : BattleCharaProxy.PtrAt(actor.Proxy.Slot);
        return native != null && native->EntityId == actor.EntityId && native->GetGameObjectId().Id == actor.GameObjectId.Id &&
            native->DrawObject != null ? native : null;
    }

    private static unsafe void FacePlayerTarget(ActionManager* manager, BattleChara* native)
    {
        if (ActionManager.Addresses.AutoFaceTargetPosition.Value == 0) return;
        var position = new System.Numerics.Vector3(native->Position.X, native->Position.Y, native->Position.Z);
        manager->AutoFaceTargetPosition(&position);
    }

    // A future GCD can be on cooldown now. It still needs a valid proxy, range and line of sight.
    private static unsafe bool AdmitsNativeAction(ActionManager* manager, SimCharacter recipient, uint requestId, bool futureGcd)
    {
        var native = DrawnPlayerTarget(recipient);
        if (native == null || !ActionManager.CanUseActionOnTarget(requestId, (GameObject*)native)) return false;
        if (!futureGcd && manager->GetActionStatus(ActionType.Action, requestId, recipient.GameObjectId.Id) != 0) return false;
        var local = Plugin.ObjectTable.LocalPlayer;
        return local != null && ActionManager.GetActionInRangeOrLoS(requestId, (GameObject*)local.Address, (GameObject*)native) == 0;
    }
}
