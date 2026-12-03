#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal static CombatJobModelAction? SelectAutomaticFriendlyLinkAction(IEnumerable<CombatJobModelAction> actions) =>
        actions.FirstOrDefault(action => action.FriendlyLink && action.Ready && !action.ExplicitFriendlyLink);

    internal static SimCharacter? SelectFriendlyLinkSupportRecipient(SimCharacter source,
        IEnumerable<SimCharacter> party, CombatJobActionMetadata metadata)
    {
        if (!source.IsActive || source.Dead || source.Health == 0 || source.Proxy is not { Exists: true } ||
            !metadata.HasTargetPermissions || !metadata.CanTargetParty || !float.IsFinite(metadata.Range) || metadata.Range < 0)
            return null;
        return party.FirstOrDefault(member => member is ISimPartyMember && member != source && member.IsActive && !member.Dead &&
            member.Health > 0 && member.Proxy is { Exists: true } proxy && CombatJobCatalog.Find(proxy.ClassJob)?.Role == "tank" &&
            Vector3.Distance(source.Position, member.Position) <= metadata.EffectiveRange + source.HitboxRadius + member.HitboxRadius);
    }
}
