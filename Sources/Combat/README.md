# Combat reference index

For current progress, read [current status](CURRENT-IMPLEMENTATION-STATUS.md) and [the development handoff](../DEVELOPMENT-HANDOFF.md). This directory also contains technical contracts and bounded historical observations. Their dates and validation scopes matter.

## Active scope

- [MNK action/effect inventory](MNK-ACTION-INVENTORY-20261027.md)
- [All21 mechanism backlog](ALL21-MECHANISM-MATRIX-20261027.md), with the matching JSON as its data source
- [MNK100 numeric evidence](MNK100-NUMERIC-RESEARCH-20261027.md)
- [Delivery requirements](../ACTIVE-DEVELOPMENT-PLAN.md)

## Shared architecture and contracts

| Area | Reference |
|---|---|
| Source engine, version adapters and native ownership | [SHARED-JOB-MODEL-BRIDGE.md](SHARED-JOB-MODEL-BRIDGE.md), [MECHANISM-ADDITIONS.md](MECHANISM-ADDITIONS.md), [engine build](../../Tools/JobEngineBuild/README.md) |
| Formula inputs and equipment | [FORMULAS.md](FORMULAS.md), [NativeStats-source.md](NativeStats-source.md), [EQUIPMENT-SYNC.md](EQUIPMENT-SYNC.md) |
| Direct/incoming settlement and response identity | [Resolution-service.md](Resolution-service.md), [Incoming-resolution.md](Incoming-resolution.md), [CONFIRMED-DAMAGE-EVENTS.md](CONFIRMED-DAMAGE-EVENTS.md) |
| Original-state restoration and native weapon context | [PRACTICE-JOB-NATIVE.md](PRACTICE-JOB-NATIVE.md), [NATIVE-PRACTICE-WEAPON-CONTEXT-20261026.md](NATIVE-PRACTICE-WEAPON-CONTEXT-20261026.md) |
| Exact shields and native presentation | [EXACT-SHIELD-LEDGER.md](EXACT-SHIELD-LEDGER.md), [SOURCE-CONFIRMED-BARRIERS.md](SOURCE-CONFIRMED-BARRIERS.md), [NATIVE-SHIELD-PRESENTATION.md](NATIVE-SHIELD-PRESENTATION.md) |
| Periodic effects and recovery | [PERIODIC-REFERENCE.md](PERIODIC-REFERENCE.md), [CONFIRMED-HIT-RECOVERY-20261026.md](CONFIRMED-HIT-RECOVERY-20261026.md), [HEALING-MAGIC-SNAPSHOTS-20261027.md](HEALING-MAGIC-SNAPSHOTS-20261027.md) |
| Party effects, mitigation and reactions | [SOURCE-PARTY-EFFECTS.md](SOURCE-PARTY-EFFECTS.md), [PARTY-MITIGATION-BRIDGE-20261026.md](PARTY-MITIGATION-BRIDGE-20261026.md), [SOURCE-PARTY-RESOURCES-20261026.md](SOURCE-PARTY-RESOURCES-20261026.md) |
| Ground fields, pets and summons | [GROUND-HEALING-FIELDS-20261027.md](GROUND-HEALING-FIELDS-20261027.md), [PET-COMMANDS-BRIDGE-20261026.md](PET-COMMANDS-BRIDGE-20261026.md), [PERSISTENT-PETS-BRIDGE-20261027.md](PERSISTENT-PETS-BRIDGE-20261027.md) |
| Death, resurrection and vital-state ownership | [RESURRECTION-BRIDGE.md](RESURRECTION-BRIDGE.md), [SOURCE-VITAL-STATES-20261027.md](SOURCE-VITAL-STATES-20261027.md) |
| DSR HP/incoming observations | [FFLogs/README.md](FFLogs/README.md), [DSR handoff](../Encounters/DSR/README.md) |
| Mechanic avoidance, rotation scheduling and party AI research | [Fixed-commit automation source review](Research/automation-references/README.md) and its hashed source index; research only, no runtime acceptance |

Other job-specific notes remain available for their unique rules and evidence. Old NPC-policy notes describe existing partial behavior, not permission to start new rotation work.

See the [current numerical research pack](Research/numerical-20261031/README.md) for four fixed GitHub archives, recent guide/BiS receipts, primary formula references and the retained FFLogs cohort. The [zq summary](../../Builds/AllJobCombat20261031zq/numerical-summary.md) binds the latest offline all-job differential and CN correction work.

## Data authority

Installed CN build: `2026.10.06.0000.0000`. Pinned XIV in the Shell commit: `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`.

Keep `Rules/cn-2026.10.06/`, the CN action/status exports and raw source snapshots. They are implementation/provenance inputs, not disposable documentation. Preserve source100 and versioned owned profiles separately.
