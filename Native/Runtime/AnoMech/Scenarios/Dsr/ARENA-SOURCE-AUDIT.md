# Arena source audit

Read-only inspection of retained extracted client data on 2026-10-25 found a concrete entrance binding in `Assets/LocalGameAssets/DSR/Arena/r1fz/json/planmap.json`:

| Field | Extracted value |
| --- | --- |
| Layer | LVD_zone_01 |
| EObj BaseId | 2007457 |
| EObj placement InstanceId | 8870882 |
| EObj BoundInstanceId / wall InstanceId | 8870880 |
| Wall asset | bgcommon/world/lvd/shared/for_vfx/sgvf_w_lvd_b0095.sgb |
| Both translations | X=100, Y=2.384186E-07, Z=118 |
| Both rotations | X=0, Y=-0, Z=0 |

This is a client layout binding, not a live capture of the server's initial EObj packet. DsrZone now uses this extracted binding. Enter capability has a separate explicitly supplied guard; full-duty phase starts remain unavailable by default. This change does not calibrate initial MapEffects or phase environments.

The retained `Sources/DSR/arena-obset-evidence.json` derives visibility flags from OBSB ENVS parameter 29, with 11 groups and 18 unresolved director-controlled renderers. Its explicit limitation is that no phase-to-weather mapping or native lighting simulation is established. `Tools/dsr-arena-states.py` corroborates that scope; it does not recover server MapEffect state. Neither `planevent.json` nor `planlive.json` contains objects (both are empty arrays).

The layout also contains map ranges for map 758 at Y=-91.33105 and map 765 at Y=-300. These are trigger-volume translations, not proven phase floor elevations. Do not use them to teleport players or set boss height. The observer arena center (100,100) is horizontal only.

Missing evidence: initial MapEffect snapshot, phase-specific layout/environment changes, live phase floor positions, and entry/reset packet state. No EObj ids or MapEffect values were invented, and no client or deployment was modified during this audit.

One mechanic-specific MapEffect is observed by `Sources/DSR/DSW2/DragonsGaze.cs`: state `0x00020001`, observed indices 2 (east), 5 (southwest), and 6 (west). The other compass indices are explicitly inferred by the observer. This supplies activation evidence only; no matching disappearance/reset state is documented there. The native adapter does not send this state until its cleanup and baseline restoration can be established.

