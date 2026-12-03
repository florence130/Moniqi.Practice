using System.Reflection;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class NpcLimitBreakLifecycleTests
{
    public class CastData : DispatchProxy
    {
        public IGameData Inner = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var value = method!.Invoke(Inner, args);
            return method.Name == "Action" && value is ActionRow { ActionCategory: 9 } row ? row with { CastSeconds = 2 } : value;
        }
    }
    [TestCase("complete")] [TestCase("cancel")] [TestCase("move")]
    [TestCase("release-gap")] [TestCase("disabled")] [TestCase("leave")]
    [TestCase("death")] [TestCase("replace")]
    [TestCase("zero-receipt")] [TestCase("gauge-refilled")] [TestCase("job-changed")]
    [TestCase("revived")]
    public void OnlySuccessfulReleaseSpendsGaugeAndAppliesEffects(string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { }); Frame();
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7), _ => { }); Frame();
        var data = DispatchProxy.Create<IGameData, CastData>(); ((CastData)data).Inner = Natives.Data; Natives.Data = data;
        var party = game.World.Party;
        for (var slot = 0; slot < 8; slot++) if (party.Get(slot) is SimPartyNpc npc) npc.AiEnabled = false;
        var tank = (SimPartyNpc)party.Get(0)!; tank.AiEnabled = true;
        var applied = 0;
        var receiptAttempts = 0;
        var unspentAtNativeDelivery = false;
        var releasedAtCallback = false;
        ((FakeBattleChara)tank.Proxy!).ActionEffectReceiptOverride = effect =>
        {
            if (effect.ActionId != 4240) return null;
            receiptAttempts++;
            unspentAtNativeDelivery = party.LimitBreak.FilledBars == 3 && !tank.HasStatus(863) && applied == 0;
            return operation == "zero-receipt" ? 0u : null;
        };
        Assert.That(party.UseLimitBreak(PartyRole.MainTank), Is.False);
        party.LimitBreak.Set(3);
        var player = party.Player!;
        var playerLb = AnoMech.Core.UserActions.LimitBreakHandler.ActionId(player.Proxy?.ClassJob ?? 0, 3);
        Assert.That(AnoMech.Core.UserActions.LimitBreakHandler.CanUse(party, player, playerLb), Is.True);
        Assert.That(AnoMech.Core.UserActions.LimitBreakHandler.CanUse(party, player, 4240), Is.False);
        Assert.That(party.UseLimitBreak(PartyRole.MainTank, () =>
        {
            applied++;
            releasedAtCallback = fake.BattleCharas.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == "4240");
        }), Is.True);
        Assert.That(party.UseLimitBreak(PartyRole.OffTank), Is.False);
        Assert.That(AnoMech.Core.UserActions.LimitBreakHandler.CanUse(party, player, playerLb), Is.False);
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(3));
        Assert.That(applied, Is.Zero);
        Assert.That(tank.ActiveStatuses.Any(s => s.StatusId == 863), Is.False);
        if (operation == "release-gap") for(var i=0;i<105;i++) Frame();
        if (operation is "cancel" or "release-gap") party.CancelAction(tank, CastCancelReason.Interrupted);
        if (operation == "move") tank.MoveTo(tank.Position + new System.Numerics.Vector3(5, 0, 0));
        if (operation == "disabled") tank.AiEnabled = false;
        if (operation == "leave") game.Leave();
        if (operation == "death") { game.GodMode = false; tank.ApplyDamage(tank.Health, 26971); game.GodMode = true; }
        if (operation == "revived")
        {
            game.GodMode = false; tank.ApplyDamage(tank.Health, 26971); game.GodMode = true;
            tank.AcceptOwnedNpcResurrection(tank.LifeRevision, tank.MaxHealth, tank.Proxy!.MaxMana);
        }
        if (operation == "gauge-refilled") { party.LimitBreak.Set(0); party.LimitBreak.Set(3); }
        if (operation == "job-changed") fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.ClassJob = 32;
        if (operation == "replace") party.Act(tank, new AnoMech.Core.EnemyActions.EnemyAction(31));
        for(var i=0;i<190;i++) Frame();
        Assert.That(applied, Is.EqualTo(operation == "complete" ? 1 : 0));
        Assert.That(receiptAttempts, Is.EqualTo(operation is "complete" or "zero-receipt" ? 1 : 0));
        Assert.That(unspentAtNativeDelivery, Is.EqualTo(operation is "complete" or "zero-receipt"));
        Assert.That(releasedAtCallback, Is.EqualTo(operation == "complete"));
        if(operation != "leave") Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(operation == "complete" ? 0 : 3));
        Assert.That(party.IsUsingLimitBreak(tank), Is.False);
        Assert.That(tank.ActiveStatuses.Any(s => s.StatusId == 863), Is.EqualTo(operation == "complete"));
        Assert.That(fake.BattleCharas.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "4240"), Is.EqualTo(operation == "complete" ? 1 : 0));
    }
}

