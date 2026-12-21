using System;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace AnoMech.Core.Native.Implementations;

// Borrow only the local UI timer in a contained practice zone. The client's normal
// agent update owns text, numeral animation and sound. Do not send a chat command,
// press the countdown dialog, or manually invoke Update a second time.
internal sealed unsafe class NativePullCountdown : IPullCountdownDisplay
{
    private object? pull;
    private nint address;
    private uint initiator;
    private TimerState saved;
    private float lastTime;
    private bool fallback, unavailable;
    private bool announced;
    private uint ownedAddon;

    internal readonly record struct TimerState(float Time, float Previous, uint Initiator)
    {
        internal static bool TryStart(ref AgentCountDownSettingDialog agent, uint player, float seconds, out TimerState previous)
        {
            previous = default;
            if (agent.Active || agent.ShowingCountdown || agent.ConfirmAddonId != 0 || agent.CountdownAddonId != 0 ||
                agent.AddonId != 0 || agent.TimeRemaining > 0 || player is 0 or 0xE0000000 ||
                !float.IsFinite(seconds) || seconds is <= 0 or > PullCountdown.Maximum) return false;
            previous = new(agent.TimeRemaining, agent.PrevTimeRemaining, agent.InitiatorId);
            agent.InitiatorId = player;
            agent.PrevTimeRemaining = MathF.Ceiling(seconds);
            agent.TimeRemaining = seconds;
            agent.Active = true;
            return true;
        }

        internal void Restore(ref AgentCountDownSettingDialog agent, uint owner)
        {
            if (agent.InitiatorId != owner) return;
            agent.Active = false;
            agent.TimeRemaining = Time;
            agent.PrevTimeRemaining = Previous;
            agent.InitiatorId = Initiator;
        }
    }

    public void Tick(object? owner, float? remaining, int cue)
    {
        if (!ReferenceEquals(owner, pull)) Stop();
        if (owner == null || remaining is not { } seconds || !float.IsFinite(seconds) ||
            seconds is > PullCountdown.Maximum or < -1.5f || ZoneControl.Current?.IsContained != true)
        {
            Stop();
            return;
        }
        if (pull == null)
        {
            if (seconds <= 0) return;
            pull = owner;
            var agent = AgentCountDownSettingDialog.Instance();
            initiator = Plugin.ObjectTable.LocalPlayer?.EntityId ?? 0;
            if (agent == null) fallback = true;
            else if (TimerState.TryStart(ref *agent, initiator, seconds, out saved))
            {
                address = (nint)agent;
                lastTime = seconds;
            }
            // Another countdown or the user's setting dialog takes precedence.
            else unavailable = true;
        }
        else if (address != 0)
        {
            var agent = AgentCountDownSettingDialog.Instance();
            if ((nint)agent != address || agent->InitiatorId != initiator || agent->ConfirmAddonId != 0 ||
                agent->TimeRemaining > lastTime + .25f || ownedAddon != 0 && agent->CountdownAddonId != 0 && agent->CountdownAddonId != ownedAddon)
            {
                address = 0;
                unavailable = true;
                return;
            }
            if (!agent->Active)
            {
                // Native completion has already emitted its final cue.
                Release(agent);
                unavailable = true;
                return;
            }
            ownedAddon = agent->CountdownAddonId;
            var drift = agent->TimeRemaining - seconds;
            // A UI module which never ticks the timer must not leave an invisible
            // countdown running. Use client notices for the remaining boundaries.
            if (agent->TimeRemaining == lastTime && drift > .6f && !agent->ShowingCountdown && ownedAddon == 0)
            {
                Release(agent);
                fallback = true;
                DiagnosticLog.Warn("[Countdown] Client timer did not advance. Using local UI notices for this pull.");
            }
            else
            {
                // Keep normal frame interpolation. Correct stalls and practice speed
                // without resetting PrevTimeRemaining or replaying elapsed cues.
                if (seconds > 0 && agent->TimeRemaining != lastTime && MathF.Abs(drift) > .2f) agent->TimeRemaining = seconds;
                else if (seconds <= 0 && agent->TimeRemaining > .05f) agent->TimeRemaining = .001f;
                lastTime = agent->TimeRemaining;
            }
        }
        // Borrowing the running timer skips the client's start notification.
        // Leave all later numerals and sounds to the timer unless it stalls.
        if (!announced && seconds > 0) cue = PullCountdown.DisplaySeconds(seconds);
        if (!unavailable && (fallback || !announced) && cue >= 0)
        {
            var text = cue == 0 ? "战斗开始！" : announced && cue <= 5 ? cue.ToString() : $"距离战斗开始还有 {cue} 秒！";
            var ui = UIModule.Instance();
            if (ui != null)
            {
                announced = true;
                ui->ShowText(0, text, playSound: true);
            }
        }
    }

    private void Release(AgentCountDownSettingDialog* agent)
    {
        address = 0;
        if (agent->InitiatorId != initiator) return;
        if (agent->CountdownAddonId == ownedAddon && ownedAddon is > 0 and <= ushort.MaxValue)
        {
            var units = RaptureAtkUnitManager.Instance();
            var addon = units == null ? null : units->GetAddonById((ushort)ownedAddon);
            if (addon != null) addon->Close(false);
            agent->CountdownAddonId = 0;
            agent->ShowingCountdown = false;
        }
        saved.Restore(ref *agent, initiator);
    }

    public void Stop()
    {
        if (address != 0)
        {
            var agent = AgentCountDownSettingDialog.Instance();
            if ((nint)agent == address && agent->InitiatorId == initiator && agent->ConfirmAddonId == 0 &&
                agent->TimeRemaining <= lastTime + .25f) Release(agent);
        }
        pull = null;
        address = 0;
        initiator = ownedAddon = 0;
        announced = fallback = unavailable = false;
    }
}
