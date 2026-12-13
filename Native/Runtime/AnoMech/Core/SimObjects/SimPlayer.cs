using System;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Motion;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.SimObjects;

public sealed class SimPlayer : SimCharacter, ISimPartyMember
{
    private readonly PlayerMotion motion;

    public SimPlayer(Coordinates coordinates, ObstacleField obstacles)
        : base(coordinates, self => new PlayerMotion(coordinates, self.ActorControl, obstacles))
        => motion = (PlayerMotion)Motion;

    internal MechanicTeaching? Teaching { get; set; }
    public PartyRole Role { get; set; }
    internal bool PlanSteeredArrival { get; set; }

    // For stillness/movement mechanics: IsMoving = movement input, a jump, any action, or an
    // in-flight debug-bot MoveTo; IsActing also counts auto-attacks. Forced false while KO'd.
    public bool IsMoving { get; private set; }
    private float aiFacingRemaining;
    private float aiTurnDuration;
    private float aiRotation;
    internal bool HoldingAiFacing => aiFacingRemaining > 0 && DebugBotControl.Enabled;

    internal void PrepareAiFacing(float rotation, float leadSeconds, float turnSeconds)
    {
        if (!DebugBotControl.Enabled || !this.IsAlive() || MovementLocked || IsForcedMoving) return;
        aiRotation = rotation;
        aiTurnDuration = turnSeconds;
        aiFacingRemaining = leadSeconds + turnSeconds;
    }

    internal void ClearAiFacing() => aiFacingRemaining = 0;

    private void UpdateAiFacing(float deltaSeconds)
    {
        if (aiFacingRemaining <= 0) return;
        aiFacingRemaining = MathF.Max(0, aiFacingRemaining - deltaSeconds);
        if (!DebugBotControl.Enabled || !this.IsAlive() || MovementLocked || IsForcedMoving || ActorControl.Confused)
        {
            ClearAiFacing();
            return;
        }
        if (aiFacingRemaining > 0 && aiFacingRemaining <= aiTurnDuration && !motion.IsMoving &&
            MathF.Abs(MathF.IEEERemainder(Rotation - aiRotation, MathF.Tau)) > .01f)
            TurnTo(aiRotation);
    }

    public bool IsActing { get; private set; }

    internal override IBattleCharaProxy Proxy => Natives.BattleCharas.LocalPlayer;

    public void UseSprint(float duration)
    {
        if (DebugBotControl.Enabled && !Dead && !ActionsLocked) SprintHandler.Apply(this, duration);
    }

    public override void Tick(float deltaSeconds)
    {
        base.Tick(deltaSeconds);
        UpdateAiFacing(deltaSeconds);
        SyncStatusAffliction();
        SampleActivity();
    }

    // Compared against the client every tick, so a PlayerStateFlags from the real server that
    // clears it is undone on the next one.
    private void SyncStatusAffliction()
    {
        var status = !PracticeProtected && AnyActiveStatusRow(row => row.LockMovement || row.LockActions);
        var control = !PracticeProtected && AnyActiveStatusRow(row => row.LockControl);
        var conditions = Natives.PlayerConditions;
        if (conditions.StatusAffliction != status || conditions.ControlAffliction != control)
            conditions.SetAfflictions(status, control);
    }

    private void SampleActivity()
    {
        var hooks = Natives.PlayerInput;
        // Drained every frame, even while dead, so a stale press can't carry over.
        var actedThisFrame = hooks.PollActionUsed();
        if (Dead)
        {
            IsMoving = false;
            IsActing = false;
            return;
        }
        IsMoving = hooks.MovementInputActive || actedThisFrame || hooks.IsJumping || motion.IsMoving || motion.IsHeld;
        // The press is one frame, but the whole cast bar counts: an Acceleration Bomb landing
        // mid-cast catches the player acting, exactly as it would in the fight.
        IsActing = IsMoving || hooks.IsAutoAttacking || Proxy.IsCasting;
    }

    public void OnKilled(bool byEnvironment)
    {
        ClearAiFacing();
        GoDown(byEnvironment);
    }

    internal override void ClearRunState()
    {
        ClearAiFacing();
        base.ClearRunState();
    }

    public override void Despawn()
    {
        ClearAiFacing();
        base.Despawn();
        Revive();
        if (Natives.PlayerConditions is { StatusAffliction: true } or { ControlAffliction: true })
            Natives.PlayerConditions.SetAfflictions(false, false);
    }
}
