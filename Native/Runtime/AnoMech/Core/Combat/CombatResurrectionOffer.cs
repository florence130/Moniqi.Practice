#nullable enable
using System;
using System.Threading;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

// One offer per death, even if several spell engines can address the same party member.
internal sealed class CombatResurrectionOffer : IDisposable
{
    private readonly SimCharacter target;
    private readonly long death;
    private readonly Func<float> clock;
    private readonly Action finish;
    private readonly float expires;
    private readonly IDisposable? prompt;
    private float? riseAt;
    private int decision;

    internal CombatResurrectionOffer(SimCharacter target, Guid id, Func<float> clock, string caster, string spell, Action finish)
    {
        this.target = target;
        this.clock = clock;
        this.finish = finish;
        death = target.LifeRevision;
        var rules = CombatResurrectionRules.Embedded.Data;
        expires = clock() + rules.OfferSeconds;
        target.RegisterLifeCleanup(this, Dispose);
        target.ResurrectionOffer = this;
        if (target is SimPlayer)
            prompt = new ResurrectionPrompt(caster, spell, () => expires - clock(), accept => Decide(accept));
        else if (target is SimNetworkPuppet || Plugin.Multiplayer?.RemoteCombatSeat(target) == true)
        {
            prompt = Plugin.Multiplayer?.OfferResurrection(target, id, caster, spell, () => expires - clock(), accept => Decide(accept));
            if (prompt == null) Dispose();
        }
        else riseAt = clock() + rules.RiseSeconds;
        if (target.ResurrectionOffer == this)
            Plugin.Log?.Information($"[Resurrection] Offered {spell} to {target.GetType().Name} death={death} at={clock():F3} automatic={riseAt.HasValue}");
    }

    internal bool Decide(bool accept) => target.ResurrectionOffer == this &&
        riseAt == null && clock() < expires && Interlocked.CompareExchange(ref decision, accept ? 1 : -1, 0) == 0;

    internal void Tick()
    {
        if (!target.Dead || target.LifeRevision != death || !target.IsActive) { Dispose(); return; }
        var now = clock();
        if (riseAt == null)
        {
            var choice = Volatile.Read(ref decision);
            if (choice < 0 || (choice == 0 && now >= expires))
            {
                target.DeclinedAutoRaiseLife = death;
                Plugin.Log?.Information($"[Resurrection] {(choice < 0 ? "Declined" : "Expired")} death={death} at={now:F3}");
                Dispose();
                return;
            }
            if (choice == 0) return;
            prompt?.Dispose();
            riseAt = now + CombatResurrectionRules.Embedded.Data.RiseSeconds;
            if (target is SimPlayer player) ResurrectionPresentation.BeginFade(player, clock, riseAt.Value);
            Plugin.Log?.Information($"[Resurrection] Accepted death={death} at={now:F3} riseAt={riseAt:F3}");
        }
        if (now < riseAt.Value) return;
        Dispose();
        try { finish(); }
        catch (Exception error) { DiagnosticLog.Warn($"[Resurrection] Failed to confirm revival, no replay: {error.Message}"); }
    }

    public void Dispose()
    {
        if (target.ResurrectionOffer != this) return;
        target.ResurrectionOffer = null;
        target.UnregisterLifeCleanup(this);
        prompt?.Dispose();
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    public CombatConfirmedResurrection? SubmitResurrection(CombatResurrectionPlan plan, uint globalSequence)
    {
        if (globalSequence == 0 || !resurrectionPlans.Remove(plan.ExecutionId, out var stored) ||
            !ReferenceEquals(plan, stored) || !CorpseCurrent(plan))
            throw new InvalidOperationException("Resurrection lost its original party member before delivery");
        if (ForwardRoomResurrection is { } publish)
        {
            publish(plan);
            return null;
        }
        var caster = Get(plan.Source);
        var position = caster.Actor.Position;
        var job = caster.Proxy.ClassJob switch
        {
            24 => "白魔法师", 28 => "学者", 27 => "召唤师", 33 => "占星术士", 40 => "贤者", 35 => "赤魔法师", _ => "队友"
        };
        var spell = Natives.Data.Action(plan.ActionId)?.Name ?? "复活法术";
        _ = new CombatResurrectionOffer(Get(plan.Target).Actor, plan.ExecutionId, () => world.Events.Elapsed, job, spell, () =>
        {
            if (CorpseCurrent(plan, delivered: true))
            {
                var receipt = FinishResurrection(plan, globalSequence, position);
                var actor = Get(plan.Target).Actor;
                Plugin.Log?.Information($"[Resurrection] Revived at={receipt.WorldTime:F3} hp={receipt.Health}/{receipt.MaxHealth} mp={receipt.Mana}/{receipt.MaxMana} penalty={receipt.WeaknessStatusId} protected={actor.ResurrectionActionLocked} movementLocked={actor.MovementLocked}");
            }
            else DiagnosticLog.Warn("[Resurrection] Dropped a stale offer before changing position or life state.");
        });
        return null;
    }
}
