"""Recover missing hostile aim points in the 6MaK1w4hXbt3cZvQ fight 6 input export.

Usage: py restore-fru-hostile-targets.py report.json.gz party-meta.json
The recording supplies an aim point only. The runtime computes every secondary hit.
"""
from bisect import bisect_right
from collections import Counter, defaultdict
import gzip
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
SEATS = [6, 5, 3, 10, 12, 9, 11, 8]
BOSSES = {17819, 17823, 17827, 17828, 17829, 17831, 17833, 17835, 17839}


def main():
    report = json.loads(gzip.decompress(Path(sys.argv[1]).read_bytes()))
    meta = json.loads(Path(sys.argv[2]).read_bytes())["fights"][0]
    if report["fight"]["id"] != 6 or report["fight"]["startTime"] != 4121889:
        raise ValueError("Unexpected reference pull")
    actors = {actor["id"]: actor["gameID"] for actor in report["actors"]}
    catalog = json.loads((ROOT / "Sources/Combat/Rules/cn-2026.10.06/job-native-bridge.json").read_bytes())
    actions = {action["Id"]: action for action in catalog["actions"]}
    events = report["rows"]
    boundary = next((i for i in range(1, len(events)) if events[i]["timestamp"] < events[i-1]["timestamp"]), None)
    if boundary is not None:
        if events[:boundary] != events[boundary:]:
            raise ValueError("Unexpected order or overlap in reference events")
        events = events[:boundary]
    starts = [phase["startTime"] for phase in meta["phaseTransitions"]]
    starts.insert(2, next(e["timestamp"] for e in events if e["type"] == "cast" and e.get("abilityGameID") == 40333))
    impacts = defaultdict(list)
    # Baneful Impaction has no direct hit. Its status applications share the cast packet.
    for e in events:
        if e["type"] == "applydebuff" and e.get("abilityGameID") == 1003883 and e.get("packetID") is not None:
            impacts[e["packetID"], e.get("sourceID"), 37012].append(e)
        if e["type"] == "calculateddamage" and e.get("packetID") is not None:
            impacts[e["packetID"], e.get("sourceID"), e.get("abilityGameID")].append(e)
    begins, replacements = {}, {}
    for e in events:
        actor, action = e.get("sourceID"), e.get("abilityGameID")
        if actor not in SEATS or action not in actions:
            continue
        when = e["timestamp"]
        if e["type"] == "begincast":
            begins[actor, action] = when
        if e["type"] != "cast":
            continue
        duration = when - begins.pop((actor, action), when)
        when -= duration if 0 < duration < 15000 else 0
        row = actions[action]
        if actors.get(e.get("targetID")) != 0 or row["CanTargetSelf"] or not row["CanTargetHostile"]:
            continue
        targets = impacts[e.get("packetID"), actor, action]
        if targets and actors.get(targets[0].get("targetID")) in BOSSES:
            phase = bisect_right(starts, when) - 1
            replacements[phase, when-starts[phase], SEATS.index(actor), action] = actors[targets[0]["targetID"]]
    path = ROOT / "Sources/Encounters/Fru/party-inputs-100-v1.json.gz"
    commands = json.loads(gzip.decompress(path.read_bytes()))
    found = Counter()
    matched = set()
    for command in commands:
        key = tuple(command[:4])
        if key in replacements:
            if command[4] not in (0, replacements[key]) or key in matched:
                raise ValueError(f"Conflicting target for {key}")
            command[4] = replacements[key]
            matched.add(key)
            found[key[0]] += 1
    if matched != replacements.keys():
        raise ValueError("Cannot join source hit packets to this version of the recorded inputs")
    print(f"Matched {len(matched)} aim points by phase: {sorted(found.items())}")
    path.write_bytes(gzip.compress(json.dumps(commands, separators=(",", ":")).encode(), mtime=0))


if __name__ == "__main__":
    main()
