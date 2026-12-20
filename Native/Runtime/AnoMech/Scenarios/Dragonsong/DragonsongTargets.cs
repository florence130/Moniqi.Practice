using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongTargets
{
    internal static DragonsongTargetPlan? For(SimWorld world) => (world.SimEvents.Listener as DragonsongRun)?.Targets;

    internal static PartyRole[] Roles(this DragonsongTargetPlan plan, string id, string choice = "yes") =>
        plan.Seats(id, choice).Select(s => (PartyRole)s).ToArray();

    internal static PartyRole One(this DragonsongTargetPlan plan, string id, string choice = "yes") =>
        (PartyRole)plan.Seats(id, choice).Single();

    internal static IReadOnlyDictionary<PartyRole, T> Shapes<T>(this DragonsongTargetPlan plan, string id) where T : struct, Enum =>
        Enum.GetValues<PartyRole>().ToDictionary(r => r, r => Enum.Parse<T>(plan.Choice(id, (int)r), ignoreCase: true));

    internal static IReadOnlyList<(PartyRole, PartyRole)>? BaitPairs(this DragonsongTargetPlan? plan, string id) =>
        plan?.Has(id) == true ? Enumerable.Range(1, 4).Select(i =>
        {
            var pair = plan.Roles(id, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return (pair[0], pair[1]);
        }).ToArray() : null;
}
