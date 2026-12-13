"""Compare the fixed Eden party's original-target damage in equal combat windows."""
import argparse
import csv
import gzip
import hashlib
import json
import re
from collections import Counter
from pathlib import Path
import xml.etree.ElementTree as ET


STAGES = {
    "P2": (2, "Usurper", (17823,)),
    "P3": (3, "Oracle", (17831,)),
    "P4": (4, "Both", (17833, 17835)),
    "P5": (5, "Pandora", (17839,)),
}
LAYOUTS = {17823: "0xA55BF8", 17831: "0xA55BFF", 17833: "0xA55C01",
           17835: "0xA55C02", 17839: "0xA55C06"}
JOBS = {32: "DarkKnight", 19: "Paladin", 24: "WhiteMage", 28: "Scholar", 30: "Ninja",
        39: "Reaper", 38: "Dancer", 35: "RedMage", 23: "Bard", 31: "Machinist",
        25: "BlackMage", 42: "Pictomancer", 34: "Samurai", 41: "Viper"}
FIXED_PARTY = {32, 19, 24, 28, 30, 39, 38, 35}


def frozen_files(manifest, capture):
    report = json.loads(manifest.read_text(encoding="utf-8-sig"))
    if "artifacts" in report:
        artifacts = {Path(k).resolve(): v.lower() for k, v in report["artifacts"].items()}
        trx = manifest.parent / (capture.stem + ".trx")
    else:
        artifacts = {(manifest.parent / k).resolve(): v.lower() for k, v in report["hashes"].items()}
        trx = manifest.parent / "offline.trx"
    paths = [capture, capture.with_suffix(".settlements.csv"), trx]
    for path in paths:
        if hashlib.sha256(path.read_bytes()).hexdigest() != artifacts.get(path.resolve()):
            raise ValueError(f"{path} does not match the frozen verification manifest")
    tests = ET.parse(paths[-1]).findall(".//{*}UnitTestResult")
    if len(tests) != 1 or tests[0].get("testName") != "ExportRecordedPartyPull" or tests[0].get("outcome") not in ("Passed", "Failed"):
        raise ValueError("Expected one completed fixed-party export")
    stdout = tests[0].findtext("./{*}Output/{*}StdOut", default="")
    player = re.search(r"^Level 100 job (\d+), seat \w+, seed \d+", stdout, re.MULTILINE)
    # Legacy exports only supported the original Red Mage seat. Validate its full roster below.
    player_job = int(player[1]) if player else 35
    if player_job not in JOBS:
        raise ValueError(f"Unknown player job {player_job} in the verified export")
    return paths[1], tests[0].get("outcome"), player_job


# These report effects have a distinct ID from the button that owns their settlement.
PERIODIC_REPORT_IDS = {16532: 1001871, 16540: 1001895, 37012: 1003883,
                       36986: 1003871, 36987: 1003872}


class ActionBreakdown:
    def __init__(self, job):
        self.job = job
        self.hits = Counter()
        self.damage = Counter()

    def add(self, job, action, amount):
        if job == self.job and amount > 0:
            self.hits[action] += 1
            self.damage[action] += amount


def simulated(capture, settlements, phase, originals, seconds, actions=None, player_job=35, ranged_partner=None):
    origins = {}
    awaiting_combat = set()
    combat_starts = []
    # The eighth local seat of FruPartyCombatTests uses FakeBattleCharas.Player.
    party = {"10000001": JOBS[player_job]}
    with capture.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            if row["kind"] == "spawn_doppel" and int(row["id"]) in JOBS:
                party[row["actor"]] = JOBS[int(row["id"])]
            if row["kind"] in ("spawn", "despawn"):
                awaiting_combat.discard(row["actor"])
            if row["kind"] == "spawn" and int(row["id"]) in originals:
                template = int(row["id"])
                if f"layout={LAYOUTS[template]}" in row["detail"].split():
                    if template in origins:
                        raise ValueError(f"Duplicate original layout for {template}")
                    origins[template] = row["actor"]
                    awaiting_combat.add(row["actor"])
            # An original can appear during the preceding transition while players cannot attack it.
            if row["actor"] in awaiting_combat and row["kind"] == "ac" and row["id"] == "0x4" and row["p"] == "0x1":
                combat_starts.append(float(row["t"]))
                awaiting_combat.remove(row["actor"])
    if ranged_partner is not None and (ranged_partner not in (23, 31, 38) or player_job in (23, 31, 38)):
        raise ValueError("Select a D3 partner only for a non-ranged player")
    ranged_job = player_job if player_job in (23, 31, 38) else ranged_partner or 38
    expected = (FIXED_PARTY - {38}) | {ranged_job}
    # Alternate mains occupy their family seat in FruRecordedParty.Roster.
    if player_job in (25, 42):
        expected = (expected - {35}) | {player_job}
    elif player_job in (34, 41):
        expected = (expected - {39}) | {player_job}
    if origins.keys() != set(originals) or len(party) != 8 or set(party.values()) != {JOBS[j] for j in expected}:
        raise ValueError(f"Missing original or fixed party for {phase}")
    if len(combat_starts) != len(originals):
        raise ValueError(f"Missing original combat entry for {phase}")
    start = min(combat_starts)
    targets = set(origins.values())
    total = Counter(dict.fromkeys(party.values(), 0))
    last_hit = 0.0
    with settlements.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            if row["phase"] != phase or row["target"] not in targets or row["state"] != "applied" or int(row["applied"]) <= 0:
                continue
            elapsed = float(row["time"]) - start
            last_hit = max(last_hit, elapsed)
            # Settlement.source is the owner for native party pet hits. Melee LB is a separate encounter effect.
            if 0 <= elapsed < seconds and row["source"] in party:
                job, amount = party[row["source"]], int(row["applied"])
                total[job] += amount
                if actions is not None:
                    action = int(row["action"])
                    if row["formula"] == "cn-periodic-damage-reference-v1":
                        action = PERIODIC_REPORT_IDS.get(action, action)
                    elif job == "Ninja" and action == 25774:
                        action = 25775  # Phantom Kamaitachi's hit is attributed to its summon in the report.
                    actions.add(job, action, amount)
    if last_hit < seconds:
        raise ValueError(f"Window exceeds last verified original hit at {last_hit:.3f}s")
    return total


def recorded(source, metadata, index, originals, seconds, actions=None):
    with gzip.open(source, "rt", encoding="utf-8") as stream:
        report = json.load(stream)
    meta = json.loads(metadata.read_bytes())
    if report["fight"]["id"] != 6 or report["fight"]["startTime"] != 4121889 or not report["fight"]["kill"]:
        raise ValueError("Expected the fixed party's primary clear 6MaK1w4hXbt3cZvQ/6")
    fight, = meta["fights"]
    transitions = {p["id"]: p["startTime"] for p in fight["phaseTransitions"]}
    start = transitions[index]
    end = start + seconds * 1000
    if fight["encounterID"] != 1079 or transitions[1] != report["fight"]["startTime"] or end > transitions.get(index + 1, report["fight"]["endTime"]):
        raise ValueError("Reference metadata or comparison window does not match the selected stage")
    actors = {a["id"]: a for a in meta["masterData"]["actors"]}
    targets = {a["id"] for a in report["actors"] if a.get("gameID") in originals}
    total = Counter()
    events = report["rows"]
    for i in range(1, len(events)):
        if events[i]["timestamp"] < events[i - 1]["timestamp"]:
            if events[i:] != events[:i]:
                raise ValueError("Unrecognized reference overlap")
            events = events[:i]
            break
    for event in events:
        if not start <= event["timestamp"] < end or event["type"] != "damage" or event.get("targetID") not in targets or event["abilityGameID"] == 500000:
            continue
        actor = actors.get(event.get("sourceID"), {})
        owner = actors.get(actor.get("petOwner"), actor)
        if owner.get("subType") in JOBS.values():
            total[owner["subType"]] += event["amount"]
            if actions is not None:
                actions.add(owner["subType"], event["abilityGameID"], event["amount"])
    return total


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("capture", type=Path, help="FruPartyCombatTests SimTimeline CSV")
    parser.add_argument("reference", type=Path, help="primary fight events, JSON gzip")
    parser.add_argument("metadata", type=Path, help="primary fight metadata with pet owners and phase transitions")
    parser.add_argument("stage", choices=STAGES)
    parser.add_argument("seconds", type=float, help="time from the start of the selected phase")
    parser.add_argument("--actions", choices=JOBS.values(), help="show damaging hits and effective damage per action for one job")
    parser.add_argument("--ranged-partner", type=int, choices=(23, 31, 38), help="Configured D3 NPC job for a non-ranged player")
    args = parser.parse_args()
    if not 0 < args.seconds < 1400:
        parser.error("seconds must be positive and finite")
    index, phase, originals = STAGES[args.stage]
    settlements, outcome, player_job = frozen_files(args.manifest, args.capture)
    sim_actions = ActionBreakdown(args.actions) if args.actions else None
    ref_actions = ActionBreakdown(args.actions) if args.actions else None
    actual = simulated(args.capture, settlements, phase, originals, args.seconds, sim_actions, player_job, args.ranged_partner)
    reference = recorded(args.reference, args.metadata, index, originals, args.seconds, ref_actions)
    print(f"{args.capture.stem} | {args.stage} | first {args.seconds:g} s | run assertion {outcome}")
    print("Original-target effective party damage including owned pets. Limit break excluded on both sides.")
    print(f"{'Job':12} {'Reference':>12} {'Simulated':>12} {'Difference':>12} {'Ref DPS':>10} {'Sim DPS':>10}")
    for job in [*(j for j in JOBS.values() if j in actual or j in reference), 'Party']:
        r, a = (sum(reference.values()), sum(actual.values())) if job == 'Party' else (reference[job], actual[job])
        paired = job == 'Party' or job in actual and job in reference
        ref_value = f"{r:,}" if job in reference or paired else "—"
        sim_value = f"{a:,}" if job in actual or paired else "—"
        difference = f"{a-r:+,}" if paired else "—"
        ref_dps = f"{r/args.seconds:,.1f}" if job in reference or paired else "—"
        sim_dps = f"{a/args.seconds:,.1f}" if job in actual or paired else "—"
        print(f"{job:12} {ref_value:>12} {sim_value:>12} {difference:>12} {ref_dps:>10} {sim_dps:>10}")

    if args.actions and (args.actions not in actual or args.actions not in reference):
        print(f"{args.actions} has no paired job in these two pulls. Its action delta is unavailable.")
    elif args.actions:
        print(f"{args.actions} | positive damage hits on original targets, including periodic and owned pet hits")
        print(f"{'Action ID':>10} {'Ref hits':>9} {'Sim hits':>9} {'Ref damage':>12} {'Sim damage':>12} {'Difference':>12}")
        for action in sorted(ref_actions.damage.keys() | sim_actions.damage.keys()):
            r, a = ref_actions.damage[action], sim_actions.damage[action]
            print(f"{action:10d} {ref_actions.hits[action]:9d} {sim_actions.hits[action]:9d} {r:12,d} {a:12,d} {a-r:+12,d}")


if __name__ == "__main__":
    main()
