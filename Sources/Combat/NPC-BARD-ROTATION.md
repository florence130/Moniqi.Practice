# Level-90 NPC Bard direct-action baseline

Primary evidence is the local CN client's Action/ActionTransient and Trait/TraitTransient sheets, exported read-only using the existing ScholarProfileReader project with an isolated source override. No game process or native call was used. The original reader was not modified.

Evidence: Sources/Combat/cn-bard-basic-actions.json
SHA256: CBA97E796442261AFA1862BE65B848A58115BE598395909AE79A36943B0385D2
Game build: 2026.10.06.0000.0000

| Row | Relevant fields / branch |
|---|---|
| Action97 Heavy Shot | Physical damage potency160; instant; 2500ms recast; group58; no MP cost |
| Trait285, level76 | Upgrades Heavy Shot to Burst Shot |
| Action16495 Burst Shot | BRD level76; at level90 potency200; instant; 2500ms base GCD; group58; primary cost type/value0 |
| Trait668, level94 | Burst Shot potency220; explicitly excluded from the level90 profile |
| Action110 Bloodletter | Potency130; instant; 15000ms recast; group10; primary cost type/value0 |
| Trait445, level84 | Bloodletter/Rain of Death charge capacity becomes3; NOT implemented by this conservative baseline |

Both implemented actions target a hostile unit, require line of sight and facing, and have Range=-1 in the Action table. That is a dynamic range sentinel, not evidence for a hard-coded 25y range. The shared resolver must supply its existing native range evidence and check targeting/gates. The helper does not move characters or emit abilities.

NpcBardRotation exposes independent GCD and off-GCD clocks. Prepare prefers ready Burst Shot, otherwise ready Bloodletter. MarkStarted advances only the selected clock on actual action start. Commit increments success only for the exact pending ticket. Cancel does not refund its clock. A pending action prevents another ticket from overwriting it. Reset invalidates prepared/in-flight tickets. GCD timing uses the existing level90 Skill Speed calculator; Bloodletter's 15s interval is not speed-scaled.

TryGetSpec provides only the explicit direct-damage component, with client-description provenance and dynamic Range=-1. The source description includes a Burst Shot proc; the helper intentionally does not generate or consume that proc. Refulgent Arrow, songs, DoTs, full charge storage and resets are unsupported. Bloodletter's single-use 15s lane is a conservative subset, not a claim of complete BRD rotation. Existing numeric profile/trait multipliers remain external; this helper does not apply them twice.

The helper supports job23 at level90 only. The lower-level Heavy Shot row is retained as upgrade evidence, not silently used for unsupported levels. Root owns integration with unified NPC scheduling and frozen numeric plans; no Presets, NpcOrdinaryState, DsrNpcCombat or ClientCombatRuntime files were changed by this task.
