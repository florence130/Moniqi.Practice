using AnoMech.Core.SimObjects;
using System;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;

namespace AnoMech.Core.Game.Party;

// Spawns one party seat's doppel. Party members spawn only in an inn-launched zone (see
// Game.ZoneIn), where doppels get CharacterManager registration.
internal static class PartyCreator
{
    private const float RingRadius = 2.5f;
    private const float RadiusJitter = 0.6f;
    private const float AngleJitter = 0.4f;

    // The seat's spot on the ring around the scenario origin, facing the centre. Only a bot's is
    // jittered, so `ring` is drawn from for bots alone, in seat order: a seed reproduces the ring.
    public static Placement RingPlacement(PartyRole role, PartySlot? slot, Rng ring)
    {
        var angle = (int)role / 8f * MathF.Tau;
        var distance = RingRadius;
        if (slot is BotSlot)
        {
            angle += ((float)ring.NextDouble() - 0.5f) * AngleJitter;
            distance += ((float)ring.NextDouble() - 0.5f) * RadiusJitter;
        }
        var local = new Vector3(MathF.Sin(angle) * distance, 0f, MathF.Cos(angle) * distance);
        return new Placement(local, MathF.Atan2(-local.X, -local.Z));
    }

    // The level cap, for a territory the duty sync doesn't cover.
    private const byte UnsyncedLevel = 100;

    internal static bool IsBot(PartySlot? slot) =>
        slot is BotSlot { PreserveAppearance: false } or PuppetSlot { MirrorsBot: true };

    internal static PartyMemberPreset DressBot(PartyMemberPreset preset, byte level)
    {
        var dressed = TataruPartyAppearance.Dress(preset, level);
        int model = Plugin.Config?.AiModel ?? 0;
        if (model == 0) return dressed;
        return dressed with
        {
            UseTataruAppearance = false, BotModel = model,
            Appearance = model == 2 ? Natives.BattleCharas.ReadPartyAppearance() : null,
        };
    }

    internal static PartyMemberPreset? Outfit(PartySlot slot, byte level) => slot switch
    {
        BotSlot bot => bot.PreserveAppearance ? bot.Preset : DressBot(bot.Preset, level),
        PuppetSlot puppet => puppet.MirrorsBot ? DressBot(puppet.Preset, level) : puppet.Preset,
        _ => null,
    };

    public static ISimPartyMember? Spawn(PartySlot slot, SimWorld world, PartyRole role, Placement placement)
    {
        var level = world.Party.ActionLevelCap ?? Natives.Data.DutyLevel(world.Map.TerritoryId) ?? UnsyncedLevel;
        if (Outfit(slot, level) is not { } preset) return null;
        return slot switch
        {
            BotSlot => SpawnBot(preset, level, world, role, placement),
            PuppetSlot => SpawnPuppet(preset, level, world, role, placement),
            _ => null,
        };
    }

    private static SimPartyNpc? SpawnBot(PartyMemberPreset preset, byte level, SimWorld world, PartyRole role, Placement placement)
    {
        if (Natives.BattleCharas.SpawnDoppel(preset, level, world.Coordinates.ToGlobal(placement), out var entityId) is not { } chara) return null;

        Plugin.Log.Info($"PartyCreator: spawned {preset.Name} ({role}, job {preset.ClassJob}) at index {chara.Slot}");
        // Bots steer around the scenario's geometry; bosses walk straight lines.
        var member = new SimPartyNpc(chara, world.Coordinates, role, preset.ClassJob, preset.Name, world.Obstacles)
            { RoomOutfit = preset };
        member.BeginPacketSpawn(entityId, placement);
        return member;
    }

    // Same visuals as a bot; the owner's own client moves it.
    private static SimNetworkPuppet? SpawnPuppet(PartyMemberPreset preset, byte level, SimWorld world, PartyRole role, Placement placement)
    {
        if (Natives.BattleCharas.SpawnDoppel(preset, level, world.Coordinates.ToGlobal(placement), out var entityId) is not { } chara) return null;

        Plugin.Log.Info($"PartyCreator: spawned network puppet {preset.Name} ({role}, job {preset.ClassJob}) at index {chara.Slot}");
        var puppet = new SimNetworkPuppet(chara, world.Coordinates, role, preset.ClassJob, preset.Name) { RoomOutfit = preset };
        puppet.BeginPacketSpawn(entityId, placement);
        return puppet;
    }
}
