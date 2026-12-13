"""Record one already-running native dummy; this tool issues read-only status queries."""
import argparse
from collections import Counter
import json
import hashlib
from pathlib import Path
import subprocess
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]
SDK = ROOT / "Tools/vendor/dotnet-sdk10/dotnet.exe"
CLI = ROOT / "Builds/DsrUserRegression20261112/cli-artifacts/bin/ControlBridgeCli/release/ControlBridgeCli.dll"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--runtime", required=True, type=uuid.UUID)
    parser.add_argument("--until", type=float, default=365)
    args = parser.parse_args()
    if not 5 <= args.until <= 365:
        parser.error("A single dummy observation must stop between 5 and365 elapsed seconds")
    args.output.mkdir(parents=True, exist_ok=False)
    evidence_inputs = {str(p.relative_to(ROOT)): hashlib.sha256(p.read_bytes()).hexdigest() for p in
                       [Path(__file__).resolve(), CLI, ROOT / "Builds/NativePractice/Moniqi.Practice.dll"]}
    started = time.monotonic()
    events = {}
    last = {}
    failure = None
    complete = False
    next_report = 0
    with (args.output / "frames.jsonl").open("w", encoding="utf-8") as frames:
        try:
            while time.monotonic() - started < args.until + 45:
                if (args.output / "stop-requested").exists():
                    raise RuntimeError("The owner stopped this read-only observation")
                response = subprocess.run([str(SDK), str(CLI), "status", "--expect-runtime", str(args.runtime)],
                                          stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=20)
                if response.returncode:
                    (args.output / "query-error.log").write_bytes(response.stderr)
                    raise RuntimeError("Read-only native status failed; no mutation was sent")
                rows = [json.loads(line) for line in response.stdout.decode("utf-8-sig").splitlines()]
                last = rows[-1]["snapshot"]
                frames.write(json.dumps(last, ensure_ascii=False) + "\n")
                frames.flush()
                if last["runtimeId"] != str(args.runtime) or last["state"] != "running" or last["dutyId"] != "training":
                    raise RuntimeError("The expected running native training owner changed")
                combat = last["combat"]
                if any(m["faulted"] for m in combat.get("jobModels", [])):
                    raise RuntimeError("The original source model faulted")
                for event in combat.get("events", []):
                    events[(event["executionId"], event["sourceEntityId"], event["targetEntityId"], event["actionId"])] = event
                if last["elapsed"] >= next_report:
                    print(json.dumps(dict(elapsed=last["elapsed"], events=len(events),
                        settled=combat.get("settledDirectHits"), status=last["playerAiStatus"]), ensure_ascii=False), flush=True)
                    next_report = last["elapsed"] + 30
                if last["elapsed"] >= args.until:
                    complete = True
                    break
                time.sleep(1)
            if not complete:
                raise RuntimeError("Native elapsed time did not reach the bounded observation target")
        except Exception as error:
            failure = str(error)
    captured = sorted(events.values(), key=lambda e: (e.get("sourceTime", 0), e["executionId"]))
    inputs_unchanged = all(hashlib.sha256((ROOT / p).read_bytes()).hexdigest() == digest
                           for p, digest in evidence_inputs.items())
    summary = dict(runtime=str(args.runtime), observationComplete=complete, failure=failure,
                   inputs=evidence_inputs, inputsUnchanged=inputs_unchanged,
                   elapsed=last.get("elapsed"), counts=dict(Counter(e["actionId"] for e in captured)),
                   events=captured, lastSnapshot=last,
                   scope="Native status/HP/response observation only; no commands, protection, forced damage or progression")
    (args.output / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    return 0 if complete and inputs_unchanged else 1


if __name__ == "__main__":
    raise SystemExit(main())
