"""Export frozen dummy input timelines and compare matching deterministic runs."""
import argparse
import csv
import json
from collections import Counter
from pathlib import Path


def reports(batch):
    directory = batch / "reports"
    if not directory.exists():
        directory = batch / "artifacts/bin/AnoMech.Tests/release"
    return {(r["Job"], r["ProcMode"]): r for p in directory.glob("dummy-*.json")
            for r in [json.loads(p.read_text(encoding="utf-8"))]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("batch", type=Path)
    parser.add_argument("--baseline", type=Path)
    args = parser.parse_args()
    current = reports(args.batch)
    baseline = reports(args.baseline) if args.baseline else {}
    rows = []
    for (job, mode), report in sorted(current.items()):
        old = baseline.get((job, mode))
        row = {"job": job, "mode": mode, "duration": report["Duration"], "damage": report["Damage"],
               "dps": round(report["Dps"], 3), "gcds": sum(i["Kind"] != "ability" for i in report["Inputs"]),
               "maxGcdDelay": round(report["MaxGcdDelay"], 6), "stalls": len(report["Stalls"])}
        if old and old["Duration"] == report["Duration"] and old["Frame"] == report["Frame"] and old["Schema"] == report["Schema"]:
            row.update(baselineDamage=old["Damage"], damageChange=report["Damage"] - old["Damage"],
                       baselineMaxGcdDelay=old["MaxGcdDelay"])
        rows.append(row)
        with (args.batch / f"timeline-{job}-{mode}.csv").open("w", encoding="utf-8-sig", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(["At", "Key", "Action", "Kind", "Cast", "GcdRemaining", "GcdDelay", "Sequence", "Resources"])
            for i in report["Inputs"]:
                writer.writerow([i[k] for k in ["At", "Key", "Action", "Kind", "Cast", "GcdRemaining", "GcdDelay", "Sequence"]]
                                + [json.dumps(i["Resources"], sort_keys=True)])
    for path in sorted((args.batch / "reports").glob("bossmod-blm-*.json")):
        report = json.loads(path.read_text(encoding="utf-8"))
        if "Inputs" not in report:
            continue
        inputs = report["Inputs"]
        mode = "BossMod-movement" if report["Movement"] else "BossMod-stationary"
        counts = Counter(i["Key"] for i in inputs)
        rows.append(dict(job="BLM", mode=mode, profile=report["Profile"], damage=report["Damage"],
                         maxReadyIdle=report["LongestReadyIdle"], leftField=report["LeftField"],
                         returnedField=report["ReturnedField"], firstFireIII=next(i["At"] for i in inputs if i["Key"] == "FIRE_III"),
                         firstThunderIII=next(i["At"] for i in inputs if i["Key"] == "THUNDER_III"),
                         firstLeyLines=next(i["At"] for i in inputs if i["Key"] == "LEY_LINES"),
                         counts=dict(counts), faulted=report["Faulted"], failure=report["Failure"]))
        keys = ["At", "Key", "Action", "Cast", "Recast", "Mana", "Fire", "Ice", "Hearts", "Polyglot", "Paradox", "Position"]
        with (args.batch / f"timeline-BLM-{mode}.csv").open("w", encoding="utf-8-sig", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(keys)
            writer.writerows([json.dumps(i[k]) if isinstance(i[k], dict) else i[k] for k in keys] for i in inputs)
    output = {"scope": "Offline single-target policy traces; damage is internal evidence, not retail DPS or full-duty acceptance.",
              "rows": rows}
    (args.batch / "rotation-summary.json").write_text(json.dumps(output, indent=2), encoding="utf-8")
    print(json.dumps(output, indent=2))
    return 0 if rows else 1


if __name__ == "__main__":
    raise SystemExit(main())
