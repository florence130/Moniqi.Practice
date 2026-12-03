# Pinned BossMod BLM90 actor adapter

This assembly compiles the unmodified BossMod KageBLM, KageShared and ActionQueue at
`6e410ef8bb912fc70e3c1f97eedfb77a7dc4dfc0`. The BLM action/status/trait enum bodies are
extracted verbatim. Build-time SHA256 checks reject changed upstream inputs; the BSD-3-Clause
license and upstream provenance are retained and embedded with the runtime payload.
`Tools/verify-bossmod-source.py` verifies the originals and reproduces the enum extraction.

The independent contract is `cn-2026.10.06-bossmod-kage-blm90-v1`. It accepts only a selected
numerical90 BLM with `cn-2026.10.06-dsr-blm-ley-lines90-v1` ground ownership. Each simulator
source has its own isolated assembly context, module instance, actor resources, cooldowns,
statuses and original action metadata. Upstream action-queue selection remains subject to
the simulator's source readiness, geometry, held-action and native confirmation lifecycle.
It cannot change account unlocks or learn actions. Potions and Aetherial Manipulation are
disabled by the explicit strategy. Unselected legacy70/80/90 and unowned100 paths retain
their original job engine rules.

The boundary normalizes the source's captured hardcast before upstream reapplies its speed
and elemental adjustment, preserving this version's original cast rounding. Untimed positive
source statuses remain untimed; this matters for Thunderhead. The movement strategy selects
upstream's Force Triplecast track when a forecast departure inside Ley Lines cannot fit the
next hardcast and no Polyglot, Firestarter or Thunderhead instant is available. Upstream still
owns the candidate, weave check and final action-queue decision. This explicit strategy choice
does not edit the imported rotation source.

The compatibility namespace is an actor boundary, not a retail Dalamud/BossMod installation.
The initial supported view is one BLM and one hostile target, with an explicit cast budget,
countdown and downtime estimate. Navigation bounds and positional navigation fail closed.
Movement is still executed by the simulator; passing a cast budget does not integrate
BossMod pathfinding or prove a mechanic assignment. Party raid-buff forecasts and incoming
damage forecasts require separate encounter integration. No party-wide or live-game
acceptance is implied by the source import.

`DragonsongBossModBlmTests.cs` exercises original module/queue decisions, original model
inputs and HP/status settlement against the installed CN action metadata. Its long dummy
traces include pre-pull Fire III, Ley Lines, repeated cycles, movement and target downtime.
The frozen runner records exact selectors, source/binary hashes and JSON action traces.
These tests use fake native receipts and do not certify actual client input or cast bars.

The native training entry reuses the existing owned BLM90 practice profile (benchmark or
actual equipment). Enable player AI while the local training world is ready, then start a
dummy run. This explicitly selects numerical90 and the BossMod ground contract for that run.
Unselected training profiles retain the original path. The first5s are a countdown. Native
GetActionStatus, account gates, accepted request sequences and ordinary input settlement
remain authoritative. Disabling AI stops submissions; normal Leave restores the original
profile. Combat diagnostics expose the selected upstream candidates and final action.
