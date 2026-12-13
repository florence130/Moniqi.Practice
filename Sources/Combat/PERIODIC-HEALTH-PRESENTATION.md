# Periodic health floating-text reference

`ActorControl.PeriodicHealthTick(amount, healing)` is a presentation-only adapter. It does not calculate damage, write HP, confirm a server result, attach a status, or replay an action animation. The caller must separately establish authoritative simulated settlement and target ownership.

The source is Sapphire commit `aab9cb2347eb0ec42e85ee3e117a0c177b9b3070`, inspected 2026-10-25:

- [CommonActorControl.h](https://github.com/SapphireServer/Sapphire/blob/aab9cb2347eb0ec42e85ee3e117a0c177b9b3070/src/common/Network/CommonActorControl.h): `HPFloatingText = 0x17`.
- [Chara.cpp](https://github.com/SapphireServer/Sapphire/blob/aab9cb2347eb0ec42e85ee3e117a0c177b9b3070/src/world/Actor/Chara.cpp): status tick damage/healing is aggregated and passed to `takeDamage` / `heal`. These send category 0x17 on the affected actor, with parameters `(0, resultType, amount)` and independently update the HUD.
- [CommonGen.h](https://github.com/SapphireServer/Sapphire/blob/aab9cb2347eb0ec42e85ee3e117a0c177b9b3070/src/common/CommonGen.h): `TypeDamageHp = 3`, `TypeRecoverHp = 4`.

This is a legacy server implementation reference, not evidence that the current CN client protocol has been calibrated. No source actor, status ID, critical flag, action ID, packet opcode, or memory offset is inferred. Per-effect simulation ticks may differ from the source's aggregate floating text. The method forwards the supplied amount unchanged; it does not decide whether the display should use unclamped or effective HP delta.

Fake tests assert exact category/arguments, unchanged HP, no ability packet, and no emission for a missing proxy. They validate the adapter, not native display behavior.

## Read-only native status evidence

`ICombatStatusReadback.ReadCombatStatuses()` is an optional native boundary. `BattleCharaProxy` reads the bound FFXIVClientStructs `BattleChara.StatusManager.Status` fixed typed collection, copying nonzero rows into an immutable collection of status ID, parameter, remaining time and source entity ID. The same typed fields are already used by the native status-list/max-health path. No offsets or native writes are introduced.

Reading requires the Framework thread and a valid actor entity. Pointer and entity identity are checked again after copying. A missing/changing actor or nonfinite duration returns null (unknown), distinct from an empty status list. Wrappers that do not expose this optional interface remain unknown.

This is diagnostic evidence only. Simulated status application can be flushed to native memory on the following frame, so this readback must not be used as a same-frame application-success requirement. Compilation validates the pinned client-struct field contract; live observation remains a separate verification step.
