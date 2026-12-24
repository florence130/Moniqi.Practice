using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P6;

internal sealed partial class TopP6
{
    internal const float LastRangedStart = 192.65f;
    private readonly HashSet<SimCharacter> pendingRefunds = [];
    private readonly List<(float At, uint Action, SimCharacter User)> breaks = [];
    internal IReadOnlyList<(float At, uint Action, SimCharacter User)> Breaks => breaks;

    internal bool FirstRebirthPending()
    {
        if (MagicNumbersResolved != 1 || Elapsed > FirstNumber + 15 ||
            world.Party.Get(ShieldHealer) is not { } healer || !healer.IsAlive()) return false;
        if (world.Party.IsUsingLimitBreak(healer)) return true;
        return world.Party.LimitBreak is { FilledBars: 3, BotUsageDisabled: false } &&
            world.Party.IsBotDriven(healer) && Assignment(healer, ShieldHealer) != null;
    }

    internal LimitBreakAim? Assignment(SimCharacter actor, PartyRole role)
    {
        var t = Elapsed;
        if (!Opened || Cleared || Expired || pendingRefunds.Count != 0 ||
            world.Party.AllMembers().Any(world.Party.IsUsingLimitBreak)) return null;
        if (t is >= 7.45f and <= 9.95f && role == MainTank && breaks.Count == 0) return new LimitBreakAim();
        if (t is >= 237 and <= 252 && role == MeleeDpsA && !breaks.Any(b => b.At >= RunAt))
            return new(boss);
        if (!actor.HasStatus(StatusId.BrilliantDynamis)) return null;
        if (t is >= 153.4f and <= 159.4f && role == MeleeDpsB ||
            t is >= 163 and <= 168.6f && role == MeleeDpsA) return new(boss);
        if (t is >= 178.55f and <= 181.85f && role == CasterDps) return new(Ground: Vector3.Zero);
        if (t is >= 187.55f and <= LastRangedStart && role == PhysRangedDps &&
            meteors.FirstOrDefault(m => m.BNpcBaseId == BNpcBaseId.CosmoMeteor && m.Position.Z > 0 && m.IsAlive()) is { } south)
            return new(south);
        if (t is >= FirstNumber + .4f and <= FirstNumber + 3 && role == MainTank ||
            t is >= SecondNumber + .4f and <= SecondNumber + 3 && role == OffTank)
            return new LimitBreakAim();
        if (t is >= FirstNumber + 7.1f and <= FirstNumber + 10.5f && role == ShieldHealer ||
            t is >= SecondNumber + 7.1f and <= SecondNumber + 10.5f && role == RegenHealer)
            return new LimitBreakAim();
        return null;
    }

    internal void Released(ActionReleased release)
    {
        var actor = release.Caster;
        var id = release.Action.ActionId;
        if (!Opened || Cleared || Expired || ActionActorSnapshot.Capture(actor) is not { } original) return;
        breaks.Add((Elapsed, id, actor));
        var healer = LimitBreakHandler.IsHealerLimitBreak(id, out _);
        if (healer)
            foreach (var member in world.Party.ActiveMembers())
                if (Vector3.Distance(member.Position, actor.Position) <= 50 + member.HitboxRadius)
                    member.RemoveStatus(StatusId.MagicNumber, boss.GameObjectId);
        // The opening tank cast precedes conversion and the final melee has
        // already spent their buff. Neither can borrow a subsequent status.
        if (actor.FindStatus(StatusId.BrilliantDynamis) is not { } granted || !pendingRefunds.Add(actor)) return;
        var context = world.DamageContext;
        var revision = world.Party.LimitBreak.CastRevision;
        var delay = healer ? 6 : LimitBreakHandler.IsDamageLimitBreak(id) ? 5.03f : 3.83f;
        world.Events.Add(delay, () =>
        {
            pendingRefunds.Remove(actor);
            if (!original.IsCurrent || context != world.DamageContext || Cleared || Expired ||
                !ReferenceEquals(actor.FindStatus(StatusId.BrilliantDynamis), granted)) return;
            actor.RemoveStatus(StatusId.BrilliantDynamis);
            actor.AddStatus(StatusId.SparkOfDynamis);
            if (world.Party.LimitBreak.CastRevision == revision)
                world.Party.LimitBreak.CreditEncounterGain(30_000);
        });
    }
}
