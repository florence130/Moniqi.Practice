using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat.ActionCombat;

// A replacement belongs to a button, not to a key or a second hotbar. The
// candidate is resolved again when buffered input starts, then frozen until impact.
internal sealed class PvpRotation(ActionLoadout loadout)
{
    private readonly record struct Replacement(uint Action, float Until, int Uses);
    private readonly Dictionary<uint, Replacement> changes = [];
    private int combo, heat, feathers, paint, warHits, viper, reaper;
    private uint bloodAction = 41434;
    private float comboUntil, dragonDive, heavens, mudra, wrath, soul, soulStar, dance, enshroud, awakened, swift, subtract, haste;
    private bool ice, lady, portrait, dawn;
    private uint lastNinjutsu;
    private int souls;
    internal bool Airborne => dragonDive > 0;
    internal float Landing => dragonDive;
    internal int Chain(float now) => now < comboUntil ? combo : 0;
    internal float ChainRemaining(float now) => Math.Max(0, comboUntil - now);
    private float march, fantasia;
    internal float TimeScale(uint category, float now) => (category == 3 && (now < march || now < fantasia) ? .85f : 1f) *
        (now < haste ? .85f : 1f);
    internal bool Active(uint root, float now) => changes.TryGetValue(root, out var change) && now < change.Until;
    internal void ReadyFollowup(uint root, uint action, float until, int uses = 1) => changes[root] = new(action, until, uses);
    internal bool Allowed(uint action, float now) => (!Airborne || action == 29499) && action switch
    {
        // Only a party member is a legal target for Cover or Closed Position.
        29066 or 29431 or 29106 or 39183 or 39209 or 41475 or 29245 => false,
        39782 or 39783 => portrait,
        29546 => now >= enshroud,
        29510 or 29506 or 29504 or 29508 or 29512 or 29514 => action != lastNinjutsu,
        29663 => Active(29649, now) || Active(29653, now),
        _ => true
    };

    internal uint Current(uint root, float now)
    {
        if (root == 29497 && Airborne) return 29499;
        if (root == 29486 && now < heavens) return 29489;
        if (root == 29074 && now < wrath) return 29078;
        if (root == 29500 && now < mudra) return 29510;
        if (now < mudra && root is 29505 or 41451 or 29507 or 29511 or 29513)
            return root switch { 29505 => 29506, 41451 => 29504, 29507 => 29508, 29511 => 29512, _ => 29514 };
        if (root == 29523 && now < swift) return 29526u + (uint)Chain(now);
        if (root == 29416 && now < dance) return 29418u + (uint)Chain(now);
        if (root == 29538 && now < enshroud) return reaper % 2 == 0 ? 29543u : 29544u;
        if (root == 29547 && now < enshroud) return 29548;
        if (root == 39157 && now < awakened && viper < 4) return 39169u + (uint)viper;
        if (root == 39166 && now < awakened) return 39173;
        if (root == 29649 && now < soul) return 29651;
        if (root == 29653 && now < soul) return 29655;
        if (root == 29662 && now < soulStar) return ice ? 41481u : 41480u;
        if (root == 39191 && now < subtract) return 39194u + (uint)(Chain(now) % 3);
        if (root == 39198 && now < subtract) return 39199;
        if (root == 39213 && now < subtract) return 39214;
        if (root == 39204) return 39200u + (uint)paint;
        if (changes.TryGetValue(root, out var changed) && now < changed.Until) return changed.Action;
        return root == loadout.Combo[0] ? loadout.Combo[Chain(now) % loadout.Combo.Length] : root;
    }

    // CN PvP limit accumulation is in ActionTransient, not Recast100ms.
    internal static int LimitSeconds(uint action) => action switch
    {
        29130 or 29230 or 29553 or 29662 => 60,
        29485 => 75,
        29083 or 29415 or 29432 or 29497 or 29515 or 29673 or 29678 or 39190 or 41498 or 41502 => 90,
        29097 or 29255 or 39215 => 105,
        29266 or 29401 or 29537 => 120,
        29069 => 135,
        _ => 0
    };
    internal static bool Limit(uint action) => LimitSeconds(action) > 0;
    internal bool CanPaint(float now) => !Active(39209, now);
    internal bool Armed(uint id, float now) => Allowed(id, now) && (id is < 39200 or > 39203 || CanPaint(now));

    internal void Complete(ActionMove move, float now, bool connected)
    {
        uint root = move.Root, id = move.SheetId;
        void Swap(uint key, uint next, float seconds = 10, int uses = 1) => ReadyFollowup(key, next, now + seconds, uses);
        void Next(uint next, float seconds = 10, int uses = 1) => Swap(root, next, seconds, uses);
        void Clear(uint key) => changes.Remove(key);
        // A miss cannot consume a ready follow-up while its status remains on the player.
        bool missed = !connected && move.Potency > 0 && !move.SelfCentered && id != 29097;
        if (!missed && changes.TryGetValue(root, out var current) && current.Action == id)
        {
            if (current.Uses > 1) changes[root] = current with { Uses = current.Uses - 1 };
            else Clear(root);
        }
        if (root == loadout.Combo[0] && (Array.IndexOf(loadout.Combo, id) >= 0 || id is 29418 or 29419 or >= 29526 and <= 29528))
        {
            combo = connected ? (Chain(now) + 1) % loadout.Combo.Length : 0;
            comboUntil = now + ActionKit.ChainSeconds;
        }
        if (missed) return;
        if (now < wrath && connected && ++warHits == 3) Swap(29083, 41433);
        switch (id)
        {
            case 29491: Next(29492); Swap(29486, 41450); break;
            case 29492: Clear(29486); break;
            case 29493: heavens = now + 10; break;
            case 29489: heavens = 0; break;
            case 29494: Next(29495); break;
            case 29497: dragonDive = now + 4; break;
            case 29499: dragonDive = 0; break;
            case 41431: Swap(29058, 29061, 15); Next(42194, 15); break;
            case 29061: Next(41428, 15); break;
            case 41428: Next(41429, 15); break;
            case 29069: Next(29071, 15); break;
            case 29071: Next(29072); break;
            case 29072: Next(29073); break;
            case 29084: Next(41432, 15); break;
            case 29081: Next(29077, 15); break;
            case 29082: Next(29736, 15); break;
            case 29083: wrath = now + 15; warHits = 0; break;
            case 29094: Next(29095); break;
            case 29091: case 29097:
                Swap(29085, bloodAction);
                if (id == 29097) Next(41437, 15);
                break;
            case 41434: bloodAction = 41435; break;
            case 41435: bloodAction = 41436; break;
            case 41436: bloodAction = 41434; break;
            case 29101: Swap(29106, 29107); break;
            case 29102: Next(29103); Swap(29106, 29108); break;
            case 29103: Next(29104); Swap(29106, 29109); break;
            case 29104: Swap(29106, 29110); break;
            case 41511: Swap(29106, 41442); break;
            case 29130: Next(29469, 5); break;
            case 29482: Next(29483); break;
            case 41451: Swap(29500, 41452); break;
            case 29513: Swap(29500, 29503, 4); break;
            case 29507: mudra = now + 10; break;
            case 29510: case 29506: case 29504: case 29508: case 29512: case 29514:
                lastNinjutsu = id; mudra = 0;
                if (id == 29510) Swap(29500, 29707, 5);
                break;
            case 29532: swift = now + 10; break;
            case 29526: case 29527: case 29528: swift = 0; break;
            case 29530: Next(29531); break;
            case 29533: Next(41577); break;
            case 29536: Next(41454); break;
            case 41454: Next(41455); break;
            case 29547: Swap(29538, 41456); break;
            case 29549: Next(41457, 8); break;
            case 29550: Next(29551); break;
            case 29553: Next(29554, 20); enshroud = now + 20; reaper = 0; break;
            case 29543: case 29544: if (++reaper >= 5) enshroud = 0; break;
            case 29554: Next(41458); enshroud = 0; break;
            case 39161: case 39163: Swap(39183, 39174); break;
            case 39166: Next(39167); Swap(39183, 39175); break;
            case 39167: Swap(39183, 39176); break;
            case 39168: Swap(39183, 39177); break;
            case 39177: Next(39178); break;
            case 39185: Next(39186, 4); break;
            case 39190: awakened = now + 20; viper = 0; break;
            case >= 39169 and <= 39172: Swap(39183, id + 10); viper++; break;
            case 39173: awakened = 0; break;
            case 29393: Next(29394, 20); march = now + 30; break;
            case 29395: case 29399: Swap(29391, 29392); break;
            case 29401: Next(41467, 30); fantasia = now + 30; break;
            case 29402: if (++heat >= 5) { heat = 0; Next(41468, 10, 5); } break;
            case 41469: Swap(29402, 41468, 10, 5); heat = 0; break;
            case >= 29405 and <= 29407: Next(id + 1, float.PositiveInfinity); break;
            case 29409: Next(41470, 8); break;
            case 29430: dance = now + 10; break;
            case 29418: case 29419:
                dance = 0;
                if (++feathers >= 2) { feathers = 0; Next(dawn ? 41472u : 29420u); dawn = false; }
                break;
            case 29422: Next(29423, 5); break;
            case 29432: dawn = true; break;
            case 29649: case 30896: case 29650: case 41473: case 29651:
            case 29653: case 30897: case 29654: case 41474: case 29655:
                ice = root == 29653;
                Clear(ice ? 29649u : 29653u);
                Swap(41475, ice ? 41478u : 41476u, 15);
                Next(id switch { 30896 => 29650, 29650 => 41473, 30897 => 29654, 29654 => 41474, _ => ice ? 30897u : 30896u }, 15);
                if (id is 29651 or 29655 && --souls <= 0) soul = 0;
                break;
            case 29663: Swap(ice ? 29653u : 29649u, ice ? 41474u : 41473u); break;
            case 29662: soul = now + 30; soulStar = now + 60; souls = 6; break;
            case 41480: case 41481: soulStar = 0; break;
            case 41483: Swap(29664, 41482); break;
            case 29667: Next(29668); break;
            case 29673: case 29678:
                Swap(29664, id == 29673 ? 29665u : 29666u, 20, int.MaxValue);
                Next(id == 29673 ? 41484u : 41485u, 20); break;
            case 41486: Next(41487); break;
            case >= 41488 and <= 41490: Next(id + 1); break;
            case 41494: Next(41495); break;
            case 41496: Next(41493); break;
            case 39191: Next(39192); break;
            case 39192: Next(39193); break;
            case >= 39194 and <= 39196:
                combo = (int)(id - 39193) % 3; comboUntil = now + 12; break;
            case >= 39200 and <= 39203: Swap(39209, id + 5, float.PositiveInfinity); break;
            case >= 39205 and <= 39208:
                paint = (paint + 1) % 4;
                if (id is 39206 or 39208) { portrait = true; if (id == 39208) Swap(39782, 39783, float.PositiveInfinity); }
                if (id == 39206) haste = now + 8;
                break;
            case 39782: case 39783: portrait = false; break;
            case 39211: Next(39212); break;
            case 39213: subtract = float.PositiveInfinity; break;
            case 39214: subtract = 0; combo = 0; break;
            case 39215: Next(39216, 15); break;
            case 29229: Swap(29223, 41499, 15, 3); Swap(29224, 29225, 15); break;
            case 41502: Swap(29231, 41500, 15, int.MaxValue); Next(41501, 15); break;
            case 29242: case 29243: case 29244: Swap(29245, id + 4, 15); break;
            case 41503: lady = !lady; Next(lady ? 41504u : 41505u, 20); break;
            case 29253: Next(29254, 10); break;
            case 41506: Next(41507, 10); break;
            case 29255: Next(41508, 15); break;
            case 29258: Swap(29256, 29257); break;
            case 29257: Swap(29262, 29263, 15); break;
            case 29260: Next(41658); break;
            case 29266: Next(29267, 15); break;
            case 43249: haste = now + 12; break;
        }
    }
}
