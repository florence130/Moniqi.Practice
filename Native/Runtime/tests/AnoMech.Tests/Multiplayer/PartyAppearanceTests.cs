using System.Buffers.Binary;
using System.Text.Json;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game.Network;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;

namespace AnoMech.Tests;

public sealed class PartyAppearanceTests
{
    internal static PartyAppearance Look(byte job, byte height)
    {
        byte[] face = [1, 1, 1, height, 1, 1, 1, 0, 1, 1, 1, 1, 0, 1, 1, 1, 1, 1, 1, 1, 1, 50, 1, 50, 0, 1];
        return new(job, Convert.ToBase64String(face), Convert.ToBase64String(new byte[50]), 0x0102000100010001, 0);
    }

    [Test]
    public void LobbyCarriesOnlyVerifiedSeatedLooksAndNeverRetainsOldOnes()
    {
        var host = Guid.NewGuid();
        var observer = Guid.NewGuid();
        var lobby = new MultiplayerSession { HostId = host };
        lobby.ClaimedBy[PartyRole.MainTank] = host;
        lobby.Builds[host] = lobby.Builds[observer] = PluginBuildInfo.Local;
        lobby.Appearances[host] = Look(19, 30);
        lobby.Appearances[observer] = Look(21, 50);
        var wire = JsonSerializer.Serialize<MpMessage>(lobby.ToMessage());
        var copy = (LobbyStateMessage)JsonSerializer.Deserialize<MpMessage>(wire)!;
        Assert.That(copy.Appearances!.Keys, Is.EquivalentTo(new[] { host }));
        var peer = new MultiplayerSession();
        peer.ApplyLobbyState(copy);
        Assert.That(peer.Appearances[host], Is.EqualTo(lobby.Appearances[host]));
        peer.ApplyLobbyState(copy with { Appearances = null });
        Assert.That(peer.Appearances, Is.Empty);
        peer.ApplyLobbyState(copy with { Builds = new() });
        Assert.That(peer.Appearances, Is.Empty);
        foreach (var bad in new[] { Look(19, 101), Look(19, 20) with { Customize = new string('?', 36) },
            Look(19, 20) with { Equipment = "AA==" }, Look(19, 20) with { Customize = Convert.ToBase64String(new byte[26]) } })
        {
            peer.ApplyLobbyState(copy with { Appearances = new() { [host] = bad } });
            Assert.That(peer.Appearances, Is.Empty);
            var fallback = new NetworkSeat("旅人", 31) { Appearance = bad }.Dress(PartyPresets.Standard[0]);
            Assert.That(fallback.Appearance, Is.Null);
            Assert.That(fallback.MainHand, Is.EqualTo(35252));
        }
    }

    [Test]
    public void OnlyAiSeatsHaveTheirLocalVoiceSuppressedAndRestored()
    {
        var preset = PartyPresets.Standard[1];
        Assert.That(PartyCreator.IsBot(new BotSlot(preset)), Is.True);
        Assert.That(PartyCreator.IsBot(new PuppetSlot(preset, MirrorsBot: true)), Is.True);
        Assert.That(PartyCreator.IsBot(new BotSlot(preset, PreserveAppearance: true)), Is.False);
        Assert.That(PartyCreator.IsBot(new PuppetSlot(preset)), Is.False);
        Assert.That(PartyCreator.IsBot(new PlayerSlot()), Is.False);
        ushort voice = 34;
        ushort? saved = null;
        BattleCharas.ApplyDoppelVoice(ref voice, true, ref saved);
        BattleCharas.ApplyDoppelVoice(ref voice, true, ref saved);
        Assert.That(voice, Is.Zero);
        BattleCharas.ApplyDoppelVoice(ref voice, false, ref saved);
        Assert.That(voice, Is.EqualTo(34));
        BattleCharas.ApplyDoppelVoice(ref voice, true, ref saved);
        voice = 55;
        BattleCharas.ApplyDoppelVoice(ref voice, false, ref saved);
        Assert.That(voice, Is.EqualTo(55));
        Assert.That(saved, Is.Null);
    }

    [Test, Category("InstalledClientIntegration")]
    public void InstalledCnSheetsResolveEachJobAndRejectUnknownOrCrossJobWeapons()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for appearance validation.");
        using var data = new Lumina.GameData(path!, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        var items = data.GetExcelSheet<Item>()!;
        var catalog = new PartyModelCatalog(items, data.GetExcelSheet<ClassJobCategory>()!,
            data.GetExcelSheet<CharaMakeType>()!, data.GetExcelSheet<Stain>()!);
        var face = new byte[PartyAppearance.FaceBytes];
        var gear = new byte[PartyAppearance.EquipmentBytes];
        Assert.That(Look(19, 40).TryRead(face, gear), Is.True);
        Assert.That(catalog.AllowsFace(face), Is.True);
        foreach (var record in AllJobPartyPresets.All)
        {
            var job = record.Member.ClassJob;
            var preset = new NetworkSeat("旅人", job).Dress(PartyPresets.Standard[0]);
            var weapon = items.GetRow(preset.MainHand);
            var off = preset.OffHand > 0 ? items.GetRow(preset.OffHand).ModelMain : weapon.ModelSub;
            var look = Look(job, 40) with { MainHand = weapon.ModelMain, OffHand = off };
            var packet = new CommonSpawnData();
            catalog.ApplyWeapons(ref packet, job, look);
            Assert.That(packet.MainhandWeaponModel.Value, Is.EqualTo(weapon.ModelMain), record.Id);
            Assert.That(packet.OffhandWeaponModel.Value, Is.EqualTo(off), record.Id);
            var armor = items.GetRow(preset.Body);
            BinaryPrimitives.WriteUInt32LittleEndian(gear.AsSpan(5), (uint)armor.ModelMain);
            gear[8] = 1;
            gear[9] = 2;
            catalog.ApplyGear(ref packet, gear);
            Assert.That(packet.EquipmentModelIds[1].Id, Is.EqualTo((ushort)armor.ModelMain), record.Id);
            Assert.That(packet.EquipmentModelIds[1].Stain, Is.EqualTo(1));
            Assert.That(packet.ModelStain2Ids[1], Is.EqualTo(2));
            packet.MainhandWeaponModel.Value = 88;
            catalog.ApplyWeapons(ref packet, job, look with { MainHand = ulong.MaxValue });
            Assert.That(packet.MainhandWeaponModel.Value, Is.EqualTo(88));
            catalog.ApplyWeapons(ref packet, job == 19 ? (byte)21 : (byte)19, look);
            Assert.That(packet.MainhandWeaponModel.Value, Is.EqualTo(88));
            catalog.ApplyWeapons(ref packet, job, look with { MainHand = items.GetRow(job == 19 ? 35247u : 35245u).ModelMain });
            Assert.That(packet.MainhandWeaponModel.Value, Is.EqualTo(88));
        }
    }
}
