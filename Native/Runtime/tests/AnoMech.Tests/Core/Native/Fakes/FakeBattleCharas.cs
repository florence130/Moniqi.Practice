using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

// CharacterManager's slots and the local player, with BattleCharas' spawn recipes reduced to the
// fields the sim reads back.
internal sealed class FakeBattleCharas : IBattleCharas, ICombatPetRegistry, ICombatPetRetirement, ICombatPetCommandContext, IRoomEmotes
{
    private const int SlotCount = 100;
    private const uint DoppelEntityIdBase = 0x10FFFE00u;
    private const uint PacketSpawnEntityIdBase = 0x4000FE00u;
    private const uint EnemyMaxHealth = 1_000_000;
    private const float DoppelHitboxRadius = 0.5f;
    private const uint DemihumanSkeletonIdBase = 10000;
    private const byte IsTargetable = 0x02;

    private readonly FakeCharacter?[] slots = new FakeCharacter?[SlotCount];
    private readonly Dictionary<uint, (uint Caster, uint ActionId)> effects = new();
    private readonly HashSet<int> reserved = [];
    internal List<(uint Source, uint Target, uint Action, uint Amount, byte Flags)> DirectDamageText { get; } = [];
    internal List<(uint Source,ActionEffectData Effect)> ActionEffects {get;}=[];
    internal PartyAppearance? Look { get; set; }
    internal RoomEmoteSample Emotes { get; set; }
    internal bool BlockEmotes { get; set; }
    internal Dictionary<uint, RoomEmotes> ActiveEmotes { get; } = [];
    internal List<(uint Actor, RoomEmotes Previous, RoomEmotes State, ulong Target)> ShownEmotes { get; } = [];
    public bool TryReadLocalEmotes(out RoomEmoteSample sample) { sample = Emotes; return true; }
    public bool SupportsEmotes(RoomEmotes state) => state.Loop is 0 or 52 or 101 &&
        state.Expression is 0 or 69 && state.Gesture is 0 or 5 or 7 && state.Pose is 0 or 91 or 97;
    public bool TryShowEmotes(int slot, uint entity, RoomEmotes previous, RoomEmotes state, ulong target)
    {
        if (BlockEmotes || (uint)slot >= SlotCount || entity != DoppelEntityIdBase + (uint)slot ||
            ActorAt(slot)?.EntityId != entity || !SupportsEmotes(state)) return false;
        if (state.Gesture == 0 && ActiveEmotes.GetValueOrDefault(entity) == state) return true;
        ActiveEmotes[entity] = state.Held;
        ShownEmotes.Add((entity, previous, state, target));
        return true;
    }
    internal Dictionary<uint, PartyMemberPreset> Outfits { get; } = [];
    internal int FailDoppels { get; set; }
    internal HashSet<uint> Muted { get; } = [];
    public PartyAppearance? ReadPartyAppearance() => Look;
    public void UpdateDoppelVoice(int slot, uint entityId, bool mute, ref ushort? original)
    {
        if (mute) { original ??= 1; Muted.Add(entityId); }
        else { original = null; Muted.Remove(entityId); }
    }
    private readonly List<(int Slot, FakeCharacter Actor, int Frames)> arriving = [];
    private readonly Random arrivals = new(17);

    // Where this client hands out slots from, so two clients' actors get different entity ids,
    // as two real clients' do.
    public int SlotOffset { get; set; }

    // How many frames a spawn packet's actor takes to arrive, as the engine's handler takes; none
    // by default.
    public (int Min, int Max) PacketSpawnFrames { get; set; }
    internal int FailNextPacketSpawns { get; set; }
    // A preloaded actor can be drawn on its first frame. Other models stay under test control.
    internal HashSet<uint> PreloadedActors { get; } = [GroundPresentation.Star.Base];

    public FakeCharacter Player { get; } = new(0x10000001u, "Player") { MaxHealth = 100_000, Health = 100_000, HitboxRadius = 0.5f, HasDrawObject = true, IsDrawObjectVisible = true };

    public IBattleCharaProxy LocalPlayer { get; }

    public SimTimeline Timeline { get; }

    public FakeBattleCharas(SimTimeline? timeline = null)
    {
        Timeline = timeline ?? new SimTimeline();
        LocalPlayer = new FakeBattleChara(this, -1);
    }

    internal FakeCharacter? Find(uint entityId)
        => Player.EntityId == entityId ? Player : slots.FirstOrDefault(a => a?.EntityId == entityId);

    // An ActionEffect's global sequence, until the first party EffectResult names it (its impact).
    internal void RecordEffect(uint sequence, uint caster, uint actionId) => effects[sequence] = (caster, actionId);

    internal (uint Caster, uint ActionId)? TakeEffect(uint sequence)
        => effects.Remove(sequence, out var effect) ? effect : null;

    internal bool PlayerUnavailable { get; set; }
    internal FakeCharacter? ActorAt(int slot) => slot < 0 ? (PlayerUnavailable ? null : Player) : slots[slot];

    // Every character in the table but the local player: doppels and NPCs.
    internal int Live => slots.Count(s => s != null);

    internal void Free(int slot)
    {
        if (slots[slot] is { } actor) ActiveEmotes.Remove(actor.EntityId);
        slots[slot] = null;
        reserved.Remove(slot);
        arriving.RemoveAll(a => a.Slot == slot);
    }

    // In its slot now, or once its frames have passed; until then the slot is held.
    private void Place(int slot, FakeCharacter actor)
    {
        var frames = PacketSpawnFrames.Max > 0 ? arrivals.Next(PacketSpawnFrames.Min, PacketSpawnFrames.Max + 1) : 0;
        if (frames == 0)
        {
            slots[slot] = actor;
            return;
        }
        reserved.Add(slot);
        arriving.Add((slot, actor, frames));
    }

    public IBattleCharaProxy? SpawnBattleNpcFromPacket(EnemySpawnConfig config, Placement placement, out uint entityId)
    {
        entityId = 0;
        if (FailNextPacketSpawns > 0) { --FailNextPacketSpawns; return null; }
        if (!config.HasValidHealth) return null;
        if (Natives.Data.BNpcBase(config.BNpcBaseId) is not { } bnpc) return null;
        if (Natives.Data.ModelChara(config.ModelCharaId != 0 ? config.ModelCharaId : bnpc.ModelChara) is not { } modelChara) return null;
        var slot = FindFreeSlot();
        if (slot < 0) return null;
        entityId = PacketSpawnEntityIdBase + (uint)slot;
        var name = Natives.Data.BNpcName(config.NameId) ?? $"BNpc {config.BNpcBaseId:X}";
        var actor = new FakeCharacter(entityId, name)
        {
            Position = placement.Position,
            Rotation = placement.Rotation,
            HitboxRadius = NativeHitboxRadius(modelChara, bnpc.Scale),
            PetOwnerEntityId=config.PetOwnership?.OwnerEntityId??0xE0000000,
            PetModelCharaId=config.ModelCharaId!=0?config.ModelCharaId:bnpc.ModelChara,
            PetSubKind=(byte)(config.PetOwnership==null?5:2),
            IsModelReady=config.PetOwnership!=null || PreloadedActors.Contains(config.BNpcBaseId),
            MaxHealth = config.MaxHealth ?? EnemyMaxHealth,
            Health = config.InitialHealth ?? config.MaxHealth ?? EnemyMaxHealth,
            HasDrawObject = true,
            IsDrawObjectVisible = config.Visibility == SpawnVisibility.Visible,
        };
        Place(slot, actor);
        Timeline.Add("spawn", entityId, name, config.BNpcBaseId.ToString(), "BNpcBase", position: placement.Position,
            rotation: placement.Rotation,
            detail: $"bnpcname={config.NameId} visibility={config.Visibility} display_flags=0x{config.DisplayFlags ?? (uint)config.Visibility:X} layout=0x{config.LayoutId:X} model={config.ModelCharaId} sheet_model={bnpc.ModelChara} "
                    + $"level={config.Level} battalion={config.BattalionOverride ?? (config.IsHostile ? 4 : 0)} targetable={(config.Targetable ? 1 : 0)} enemy_list={config.EnemyList}"
                    + (config.InitialModeAttributeFlags is { } flags ? $" mode_attr=0x{flags:X}" : "")
                    + (config.ModelState != 0 ? $" model_state=0x{config.ModelState:X}" : "")
                    + (config.ModelScale != 0 ? $" model_scale={config.ModelScale}" : "")
                    + (AppearanceText(config.Appearance) is { Length: > 0 } appearance ? $" appearance={appearance}" : ""));
        foreach (var status in config.Statuses ?? [])
        {
            actor.Statuses[(status.StatusId, FakeCharacter.StatusSource(0xE0000000))] = new StatusSlot(status.StatusId, status.Param, 0f, 0xE0000000);
            Timeline.Add("status_gain", entityId, name, status.StatusId.ToString(), "", detail: $"dur=0.0 param={status.Param} on_spawn");
        }
        return new FakeBattleChara(this, slot);
    }

    internal CombatPetCommandContext? PetContext { get; set; }
    public CombatPetCommandContext ReadPetCommandContext(uint ownerEntityId) => PetContext ??
        new(ownerEntityId, null, ownerEntityId == Player.EntityId, null, null, null, null, "No registered pet.");
    public IReadOnlyList<CombatPetIdentity>? ReadOwnedPets(uint ownerEntityId)=>slots.Where(a=>a!=null&&a.PetOwnerEntityId==ownerEntityId&&a.PetSubKind==2)
        .Select(a=>new CombatPetIdentity(a!.EntityId,a.PetOwnerEntityId,a.PetModelCharaId,a.PetSubKind)).ToArray();

    public nint PetManagerIdentity{get;set;}=1;
    private CombatPetRetirementQueue? petRetirements;
    private CombatPetRetirementQueue PetRetirements=>petRetirements??=new(slot=>slots[slot] is{} a?new(a.EntityId,a.PetOwnerEntityId,a.PetModelCharaId,a.PetSubKind):null,
        slot=>{slots[slot]=null;arriving.RemoveAll(a=>a.Slot==slot);Timeline.Add("retire_pet",0,"",slot.ToString(),"");},
        slot=>reserved.Remove(slot),()=>PetManagerIdentity);
    public int PendingPetRetirements=>petRetirements?.Pending??0;
    internal bool IsSlotReserved(int slot)=>reserved.Contains(slot);
    public string? PetRetirementFailure=>petRetirements?.Failure;
    public bool HasPendingPetOwner(uint ownerEntityId)=>petRetirements?.HasOwner(ownerEntityId)??false;
    public void RetirePendingPet(CombatPetRetirementRequest request){PetRetirements.Schedule(request);reserved.Add(request.Slot);}
    public void TickPetRetirements()=>petRetirements?.Tick();

    // The form replay_timeline.py's npc_appearance_text writes, so spawn rows compare as text.
    private static string AppearanceText(NpcAppearance? appearance)
    {
        if (appearance is null) return "";
        var parts = new List<string>();
        if (appearance.MainHand != 0) parts.Add($"mh:0x{appearance.MainHand:X}");
        if (appearance.OffHand != 0) parts.Add($"oh:0x{appearance.OffHand:X}");
        var equipment = appearance.Equipment ?? [];
        for (var i = 0; i < Math.Min(equipment.Length, 10); i++)
            if (equipment[i] != 0) parts.Add($"eq{i}:0x{equipment[i]:X}");
        var customize = new byte[26];
        (appearance.Customize ?? []).AsSpan(0, Math.Min(appearance.Customize?.Length ?? 0, 26)).CopyTo(customize);
        if (customize.Any(c => c != 0)) parts.Add($"cust:{Convert.ToHexString(customize)}");
        return string.Join("/", parts);
    }

    public IBattleCharaProxy? SpawnDoppel(PartyMemberPreset preset, byte level, Placement placement, out uint entityId)
    {
        entityId = 0;
        if (FailDoppels > 0) { --FailDoppels; return null; }
        var restore = preset.Restore;
        var slot = restore is { } prior && (uint)prior.Slot < slots.Length &&
            slots[prior.Slot] == null && !reserved.Contains(prior.Slot)
            ? prior.Slot : restore is { RequireSlot: true } ? -1 : FindFreeSlot();
        if (slot < 0) return null;
        entityId = DoppelEntityIdBase + (uint)slot;
        Outfits[entityId] = preset;
        Muted.Remove(entityId);
        Timeline.Add("spawn_doppel", entityId, preset.Name, preset.ClassJob.ToString(), "ClassJob", position: placement.Position,
            rotation: placement.Rotation);
        Place(slot, new FakeCharacter(entityId, preset.Name)
        {
            ClassJob = preset.ClassJob,
            Level = level,
            Position = placement.Position,
            Rotation = placement.Rotation,
            HitboxRadius = DoppelHitboxRadius,
            MaxHealth = restore?.Maximum ?? preset.EncounterMaximumHealth ?? PartyMemberPreset.DefaultMaximumHealth,
            Health = restore?.Health ?? preset.EncounterMaximumHealth ?? PartyMemberPreset.DefaultMaximumHealth,
            MaxMana = 10000,
            Mana = restore?.Mana ?? 10000,
            CharacterMode = restore is { Dead: true }
                ? FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.Dead
                : FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.Normal,
            TargetableStatus = IsTargetable,
        });
        return new FakeBattleChara(this, slot);
    }

    public bool IsInCharacterManager(uint entityId)
        => Player.EntityId == entityId || slots.Any(a => a?.EntityId == entityId);

    public void ReleaseSlot(int slot) => reserved.Remove(slot);

    internal void Tick(float deltaSeconds)
    {
        for (var i = arriving.Count - 1; i >= 0; i--)
        {
            var (slot, actor, frames) = arriving[i];
            if (frames > 1)
            {
                arriving[i] = (slot, actor, frames - 1);
                continue;
            }
            arriving.RemoveAt(i);
            slots[slot] = actor;
        }
        Player.Tick(deltaSeconds);
        foreach (var actor in slots) actor?.Tick(deltaSeconds);
    }

    // UNVERIFIED: assumes the engine's packet handler sizes the actor the way
    // ModelContainer.UpdateHitboxRadius does.
    // ModelContainer.UpdateHitboxRadius: Scale × CalculateUnscaledRadius, which prefers the
    // ModelChara row's radius over its skeleton's. Type 2 and the skeleton-less types are UNVERIFIED.
    private static float NativeHitboxRadius(ModelCharaRow modelChara, float scale)
    {
        if (modelChara.Radius > 0f) return modelChara.Radius * scale;
        var skeletonId = modelChara.Type switch
        {
            2 => modelChara.Model + DemihumanSkeletonIdBase,
            3 => modelChara.Model,
            _ => 0u,
        };
        return (Natives.Data.ModelSkeleton(skeletonId)?.Radius ?? 0f) * scale;
    }

    private int FindFreeSlot()
    {
        for (var k = 0; k < slots.Length; k++)
        {
            var i = (SlotOffset + k) % slots.Length;
            if (slots[i] == null && !reserved.Contains(i)) return i;
        }
        return -1;
    }
}
