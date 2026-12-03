using System.Numerics;
using System.Reflection;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class NpcLimitBreakAllyTests
{
    private sealed record TankParty(byte Job) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var roster = new LocalPartyProvider().Roster(playerJob).ToArray();
            roster[0] = new BotSlot(PartyPresets.Standard[0] with { ClassJob = Job });
            return roster;
        }
    }

    private sealed record MeleeParty(byte Job) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var roster = new LocalPartyProvider { RoleOverride = PartyRole.CasterDps }.Roster(playerJob).ToArray();
            roster[4] = new BotSlot(PartyPresets.Standard[4] with { ClassJob = Job });
            return roster;
        }
    }

    [TestCase(20, false, "complete")] [TestCase(22, false, "complete")] [TestCase(30, false, "complete")]
    [TestCase(34, false, "complete")] [TestCase(39, false, "complete")] [TestCase(41, false, "complete")]
    [TestCase(20, true, "complete")] [TestCase(22, true, "complete")] [TestCase(30, true, "complete")]
    [TestCase(34, true, "complete")] [TestCase(39, true, "complete")] [TestCase(41, true, "complete")]
    [TestCase(22, false, "cancel")] [TestCase(22, true, "cancel")] [TestCase(22, false, "rejected")] [TestCase(22, true, "rejected")]
    [TestCase(22, false, "complete", true)]
    public void MeleeThreeHitsOnlyTheOriginalBossAfterRelease(int jobId, bool local, string result, bool crossSeat = false)
    {
        var job = checked((byte)jobId);
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = local ? job : (byte)35;
        void Frame() => fake.Frame(1f / 60, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        IPartyProvider roster = crossSeat ? new LocalPartyProvider { FixedDpsParty = true, RoleOverride = PartyRole.MeleeDpsA } : local ? new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA } : new MeleeParty(job);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), roster, null, 0, 7)); Frame();
        var party = game.World.Party;
        foreach (var npc in party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var seat = crossSeat ? PartyRole.CasterDps : PartyRole.MeleeDpsA;
        var member = party.Get(seat)!;
        if (member is SimPartyNpc bot) bot.AiEnabled = true;
        var king = game.World.SpawnEnemy(new EnemySpawnConfig(0x3660, Targetable: true, MaxHealth: 500000, Placement: new(member.Position, 0)))!;
        var other = game.World.SpawnEnemy(new EnemySpawnConfig(0x3660, Targetable: true, MaxHealth: 700000, Placement: new(member.Position, 0)))!;
        Frame(); king.SetTargetable(true); other.SetTargetable(true); member.StopMoving();
        var fight = new AnoMech.Scenarios.Dragonsong.DragonsongFight("P7",new(),new()) { SourceOwnsActions = true };
        typeof(AnoMech.Scenarios.Dragonsong.DragonsongFight).GetField("finalRaidWindows", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(fight, Array.Empty<float>());
        game.World.Numbers = fight;
        party.LimitBreak.Set(3);
        var action = AnoMech.Core.UserActions.LimitBreakHandler.ActionId(job, 3);
        ((FakeBattleChara)member.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == action && result == "rejected" ? 0u : null;
        if (local)
        {
            var handler = new AnoMech.Core.UserActions.LimitBreakHandler();
            const FFXIVClientStructs.FFXIV.Client.Game.ActionType type = FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action;
            handler.OnCastStart(type,action);
            if (result == "cancel") handler.OnCastInterrupted(type,action);
            handler.OnAction(new PlayerAction(PlayerActionStep.Resolved, type, action, king.GameObjectId.Id, SourceSequence: 37));
        }
        else
        {
            Assert.That(party.UseMeleeLimitBreak(seat, king), Is.True);
            Assert.That(party.UseMeleeLimitBreak(seat, king), Is.False);
            if (result == "cancel") party.CancelAction((SimPartyNpc)member, CastCancelReason.Interrupted);
        }
        Assert.That(king.Health, Is.EqualTo(500000));
        for (int i=0;i<500;i++) Frame();
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(result == "complete" ? 0 : 3));
        Assert.That(king.Health, Is.EqualTo(result == "complete" ? 120000 : 500000));
        Assert.That(other.Health, Is.EqualTo(700000));
        if (result == "complete") Assert.That(fake.BattleCharas.ActionEffects.Count(p => p.Source == member.EntityId && p.Effect.ActionId == action), Is.EqualTo(1));
    }

    [TestCase(1, "hit")] [TestCase(2, "hit")] [TestCase(3, "hit")]
    [TestCase(1, "passive-tick")] [TestCase(1, "gauge-replaced")]
    [TestCase(1, "cancel")] [TestCase(1, "zero-receipt")] [TestCase(1, "retire")]
    [TestCase(3, "hit", true)]
    public void RangedLimitBreakHitsOnlyTheReleasedLine(int level, string operation, bool crossSeat = false)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = crossSeat ? (byte)25 : (byte)24;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var roster = new LocalPartyProvider { FixedDpsParty = crossSeat, RoleOverride = crossSeat ? PartyRole.PhysRangedDps : null };
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), roster, null, 0, 7)); Frame();
        var party = game.World.Party;
        foreach (var npc in party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var bard = (SimPartyNpc)party.Get(crossSeat ? PartyRole.CasterDps : PartyRole.PhysRangedDps)!;
        bard.AiEnabled = true;
        bard.SetPosition(new Placement(new Vector3(-12, 0, -11), 0));
        SimEnemy Meteor(float x, float z) => game.World.SpawnEnemy(new EnemySpawnConfig(0x3660,
            Targetable: true, MaxHealth: 116948, Placement: new(bard.Position + new Vector3(x, 0, z), 0)))!;
        var hits = new[] { Meteor(0, 5), Meteor(0, 14), Meteor(0, 24) };
        var miss = Meteor(9, 14);
        Frame();
        bard.StopMoving();
        bard.SetPosition(new Placement(new Vector3(-12, 0, -11), 0));
        foreach (var e in hits.Append(miss)) e.SetTargetable(true);
        var action = AnoMech.Core.UserActions.LimitBreakHandler.ActionId(bard.ClassJob, level);
        var expected = AnoMech.Core.UserActions.LimitBreakHandler.RangedDamage(action).Damage;
        var callbacks = 0;
        Assert.That(party.UseRangedLimitBreak(hits[2], () => callbacks++), Is.False);
        if (operation == "passive-tick")
            party.LimitBreak.ConfigureReferencePassive(new uint[] { 21, 19, 24, 28, 22, 20, 23, 25 }
                .Select((job, index) => new LimitBreakPartyMember(job, (PartyRole)index)));
        party.LimitBreak.Set((byte)level);
        ((FakeBattleChara)bard.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == action && operation == "zero-receipt" ? 0u : null;
        Assert.That(party.UseRangedLimitBreak(hits[2], () => callbacks++), Is.True,
            $"action={action} bars={party.LimitBreak.FilledBars} row={Natives.Data.Action(action)} bot={bard.Position}/{bard.IsAlive()}/{bard.Casting.IsBusy}/{bard.ActionsLocked} job={bard.ClassJob}/{bard.Proxy?.ClassJob} aim={hits[2].Position}/{hits[2].IsAlive()}/{hits[2].Targetable}/{hits[2].SpawnConfig.IsHostile}");
        if (operation == "passive-tick") party.LimitBreak.AdvanceReferencePassive(3, true);
        if (operation == "gauge-replaced") { party.LimitBreak.Set(0); party.LimitBreak.Set(level); }
        if (operation == "cancel") party.CancelAction(bard, CastCancelReason.Interrupted);
        for (int i = 0; i < 600; ++i)
        {
            Frame();
            if (operation == "retire" && callbacks > 0 && hits[0].IsActive) hits[0].Despawn();
        }
        var emitted = operation is "hit" or "retire" or "passive-tick";
        Assert.That(callbacks, Is.EqualTo(emitted ? 1 : 0));
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(emitted ? 0 : level));
        Assert.That(miss.Health, Is.EqualTo(116948));
        foreach (var hit in hits.Where(h => h.IsActive))
            Assert.That(hit.Health, Is.EqualTo(emitted ? 116948 - Math.Min(116948u, expected) : 116948));
        var packets = fake.BattleCharas.ActionEffects.Where(p => p.Source == bard.EntityId && p.Effect.ActionId == action).ToArray();
        Assert.That(packets.Length, Is.EqualTo(emitted ? 1 : 0));
        if (emitted)
        {
            var ids = packets[0].Effect.Targets!.Select(t => t.Id).ToArray();
            foreach (var hit in hits.Where(h => h.IsActive)) Assert.That(ids, Does.Contain(hit.GameObjectId));
            Assert.That(ids, Does.Not.Contain(miss.GameObjectId));
        }
    }

    [TestCase(23, 2, "complete")] [TestCase(31, 2, "complete")] [TestCase(38, 2, "complete")]
    [TestCase(31, 1, "complete")] [TestCase(31, 3, "complete")] [TestCase(31, 2, "interrupted")]
    [TestCase(31, 2, "refilled")] [TestCase(31, 2, "zero-receipt")] [TestCase(31, 2, "retired")]
    [TestCase(23, 3, "complete", true)]
    public void PlayerRangedLimitBreakUsesTheReleasedLine(int jobId, int level, string operation, bool crossSeat = false)
    {
        var job = checked((byte)jobId);
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = job;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider { FixedDpsParty = crossSeat, RoleOverride = crossSeat ? PartyRole.MeleeDpsA : PartyRole.PhysRangedDps }, null, 0, 7)); Frame();
        var party = game.World.Party;
        foreach (var npc in party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var player = party.Player!;
        SimEnemy Meteor(float x, float z) => game.World.SpawnEnemy(new EnemySpawnConfig(0x3660,
            Targetable: true, MaxHealth: 116948, Placement: new(player.Position + new Vector3(x, 0, z), 0)))!;
        var hits = new[] { Meteor(0, 5), Meteor(0, 14), Meteor(0, 24) };
        var miss = Meteor(9, 14);
        Frame();
        foreach (var meteor in hits.Append(miss)) meteor.SetTargetable(true);
        party.LimitBreak.Set(level);
        var action = AnoMech.Core.UserActions.LimitBreakHandler.ActionId(job, level);
        var spec = AnoMech.Core.UserActions.LimitBreakHandler.RangedDamage(action);
        Assert.That(spec.Damage, Is.Positive);
        var handler = new AnoMech.Core.UserActions.LimitBreakHandler();
        const FFXIVClientStructs.FFXIV.Client.Game.ActionType type = FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action;
        handler.OnCastStart(type, action);
        if (operation == "interrupted") handler.OnCastInterrupted(type, action);
        if (operation == "refilled") { party.LimitBreak.Set(0); party.LimitBreak.Set(level); }
        ((FakeBattleChara)player.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == action && operation == "zero-receipt" ? 0u : null;
        var resolved = new PlayerAction(PlayerActionStep.Resolved, type, action, hits[2].GameObjectId.Id, SourceSequence: 37);
        handler.OnAction(resolved);
        handler.OnAction(resolved);
        var fired = operation is "complete" or "retired";
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(fired ? 0 : level));
        Assert.That(hits.All(h => h.Health == 116948), Is.True);
        if (operation == "retired") hits[0].Despawn();
        for (int i = 0; i < 240; i++) Frame();
        Assert.That(miss.Health, Is.EqualTo(116948));
        foreach (var hit in hits.Where(h => h.IsActive))
            Assert.That(hit.Health, Is.EqualTo(116948u - (fired ? Math.Min(116948u, spec.Damage) : 0u)));
        if (!fired) return;
        var packet = fake.BattleCharas.ActionEffects.Single(e => e.Source == player.EntityId && e.Effect.ActionId == action);
        Assert.That(packet.Effect.SourceSequence, Is.EqualTo(37));
        Assert.That(packet.Effect.Targets!.Count, Is.EqualTo(3));
    }

    [TestCase("complete", 21)] [TestCase("complete", 19)] [TestCase("complete", 32)] [TestCase("complete", 37)]
    [TestCase("zero-receipt", 21)] [TestCase("cancel", 21)]
    [TestCase("retired", 21)] [TestCase("new-life", 21)] [TestCase("untargetable", 21)]
    [TestCase("out-of-range", 21)] [TestCase("source-died", 21)] [TestCase("new-context", 21)]
    [TestCase("not-yet-targetable", 21)]
    public void OriginalAllyReceivesDelayedTankProtectionOnlyAfterItsNativeRelease(string operation, int job)
    {
        uint action = job switch { 19 => 199, 21 => 4240, 32 => 4241, 37 => 17105, _ => 0 };
        ushort status = job switch { 19 => 196, 21 => 863, 32 => 864, 37 => 1931, _ => 0 };
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        void Advance(int frames) { for (var i = 0; i < frames; i++) Frame(); }
        bool Protected(SimCharacter actor) => actor.ActiveStatuses.Any(s => s.StatusId == status);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new TankParty((byte)job), null, 0, 7)); Frame();
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var party = game.World.Party;
        var tank = (SimPartyNpc)party.Get(PartyRole.MainTank)!;
        tank.AiEnabled = true;
        var data = DispatchProxy.Create<IGameData, NpcLimitBreakLifecycleTests.CastData>();
        ((NpcLimitBreakLifecycleTests.CastData)data).Inner = Natives.Data; Natives.Data = data;
        SimEnemy Ally(Vector3? position = null) => game.World.SpawnEnemy(new EnemySpawnConfig(13117, Targetable: true,
            IsHostile: false, MaxHealth: 103800, Placement: new(position ?? tank.Position, 0)))!;
        var ally = Ally(operation == "out-of-range" ? tank.Position + new Vector3(100, 0, 0) : null);
        var other = Ally(); Frame();
        if (operation == "not-yet-targetable") ally.SetTargetable(false);
        ((FakeBattleChara)tank.Proxy!).ActionEffectReceiptOverride = effect =>
            effect.ActionId == action && operation == "zero-receipt" ? 0u : null;
        var released = 0;
        party.LimitBreak.Set(3);
        if (operation == "out-of-range")
        {
            Assert.That(party.UseLimitBreak(PartyRole.MainTank, () => released++, ally), Is.False);
            Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(3));
            Assert.That(party.IsUsingLimitBreak(tank), Is.False);
            Assert.That(Protected(ally), Is.False);
            return;
        }
        Assert.That(party.UseLimitBreak(PartyRole.MainTank, () => released++, ally), Is.True);
        Advance(105);
        Assert.That(released, Is.Zero);
        Assert.That(Protected(ally), Is.False);
        if (operation == "cancel") party.CancelAction(tank, CastCancelReason.Interrupted);
        Advance(30);
        var emitted = operation is not ("zero-receipt" or "cancel");
        Assert.That(released, Is.EqualTo(emitted ? 1 : 0));
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(emitted ? 0 : 3));
        Assert.That(Protected(ally), Is.False, "Protection lands after the LB animation, not on cast release.");
        Assert.That(Protected(tank), Is.False);
        if (emitted) Assert.That(tank.Casting.IsBusy, Is.True);
        if (operation == "retired") ally.Despawn();
        if (operation == "new-life") { ally.Defeat(); ally.ClearRunState(); }
        if (operation == "untargetable") ally.SetTargetable(false);
        if (operation == "source-died") { game.GodMode = false; tank.ApplyDamage(tank.Health, 26971); game.GodMode = true; }
        if (operation == "new-context") game.World.SetDamageContext("replacement");
        Advance(100);
        Assert.That(party.IsUsingLimitBreak(tank), Is.False);
        Assert.That(Protected(ally), Is.EqualTo(operation is "complete" or "untargetable" or "not-yet-targetable"),
            $"clock={game.World.Events.Elapsed} map={game.World.Map.IsInInstance} source={tank.IsAlive()} "
            + string.Join("\n", log.Lines.Where(line => line.Contains("EnemyAction") || line.Contains("863") || line.Contains("WARN")).TakeLast(25)));
        Assert.That(Protected(other), Is.False, "A matching NPC type is not the authorized recipient.");
        Assert.That(Protected(tank), Is.EqualTo(emitted && operation is not ("source-died" or "new-context")));
        var packets = fake.BattleCharas.ActionEffects.Where(p => p.Source == tank.EntityId && p.Effect.ActionId == action).ToArray();
        Assert.That(packets.Length, Is.EqualTo(emitted ? 1 : 0));
        if (emitted)
            Assert.That(packets[0].Effect.Targets!.Any(t => t.Id == other.GameObjectId), Is.False);
        if (operation == "complete")
        {
            var native = ((ICombatStatusReadback)ally.Proxy!).ReadCombatStatuses()!;
            Assert.That(native.Count(s => s.StatusId == status && s.SourceEntityId == tank.EntityId), Is.EqualTo(1));
            Advance(500);
            Assert.That(Protected(ally), Is.False);
        }
    }
}
