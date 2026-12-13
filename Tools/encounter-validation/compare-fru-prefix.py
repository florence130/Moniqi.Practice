"""Check whether a full Eden candidate replay preserves the prefix of a frozen pull."""
import argparse
import csv
import hashlib
import json
from itertools import zip_longest
from pathlib import Path
import xml.etree.ElementTree as ET


GATES = {"P4": ("17833", "layout=0xA55C01"), "P5": ("17839", "layout=0xA55C06")}


def load_capture(manifest, seed, gate):
    info = json.loads(manifest.read_text(encoding="utf-8-sig"))
    hashes = {Path(name): sha.lower() for name, sha in info["artifacts"].items()}
    label = f"{info['build']}-seed{seed}-Full"
    settings = [p for p in hashes if p.name == label + ".runsettings"]
    if len(settings) != 1:
        raise ValueError(f"Expected one frozen countdown export for {label}")
    settings = settings[0]
    trace = settings.with_suffix(".csv")
    health = trace.with_suffix(".health.csv")
    settlements = trace.with_suffix(".settlements.csv")
    trx = manifest.parent / (label + ".trx")
    for path in (settings, trace, health, settlements, trx):
        if hashlib.sha256(path.read_bytes()).hexdigest() != hashes.get(path):
            raise ValueError(f"Frozen identity mismatch for {path}")
    args = {p.get("name"): p.get("value") for p in ET.parse(settings).iterfind(".//Parameter")}
    if args.get("Stage") != "Full" or args.get("Seed") != str(seed) or Path(args["Out"]) != trace:
        raise ValueError(f"Wrong seed, entry or output for {label}")
    tests = ET.parse(trx).findall(".//{*}UnitTestResult")
    if (len(tests) != 1 or tests[0].get("testName") != "ExportRecordedPartyPull"
            or tests[0].get("outcome") not in ("Passed", "Failed")):
        raise ValueError(f"Missing finished countdown export for {label}")
    actor_id, layout = GATES[gate]
    with trace.open(encoding="utf-8-sig", newline="") as stream:
        starts = [row["t"] for row in csv.DictReader(stream) if row["kind"] == "spawn"
                  and row["id"] == actor_id and layout in row["detail"].split()]
    if len(starts) != 1:
        raise ValueError(f"Expected one original {gate} spawn in {label}, found {len(starts)}")
    return float(starts[0]), health, settlements


def prefix(path, boundary):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            if float(row["time"]) < boundary:
                yield row


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("seed", type=int)
    parser.add_argument("gate", choices=GATES, help="Compare all health, shield and settlement rows before this stage")
    args = parser.parse_args()
    baseline = load_capture(args.baseline, args.seed, args.gate)
    candidate = load_capture(args.candidate, args.seed, args.gate)
    if baseline[0] != candidate[0]:
        raise SystemExit(f"{args.gate} original spawn changed from {baseline[0]} to {candidate[0]} seconds")
    for kind, a, b in zip(("health/shield", "settlement"), baseline[1:], candidate[1:]):
        count = 0
        for count, (before, after) in enumerate(zip_longest(prefix(a, baseline[0]), prefix(b, candidate[0])), 1):
            if before != after:
                raise SystemExit(f"First {kind} difference at row {count}\nbaseline  {before}\ncandidate {after}")
        if not count:
            raise SystemExit(f"Empty {kind} prefix")
        print(f"{kind} rows matched: {count}")
    print(f"Seed {args.seed}, countdown through {args.gate} entry at {baseline[0]:.3f}s")


if __name__ == "__main__":
    main()
