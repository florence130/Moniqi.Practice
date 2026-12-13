"""Freeze and run the selected level90 raid rotation preflight without a game client."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import os
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
IGNORED = {"bin", "obj", ".git", ".vs", "node_modules", "TestResults", "__pycache__"}


def identities(folder):
    return {p.relative_to(folder).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in sorted(folder.rglob("*")) if p.is_file() and not IGNORED.intersection(p.relative_to(folder).parts)}


def save(path, value):
    path.write_text(json.dumps(value, indent=2), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="New evidence directory; existing directories are refused")
    parser.add_argument("--sqpack", default="D:/WeGameApps/rail_apps/ffxiv(2000340)/game/sqpack")
    parser.add_argument("--filter", default="FullyQualifiedName~SelectedRaidRotationDummy")
    parser.add_argument("--source-override", action="append", default=[], metavar="RELATIVE=WORKSPACE_FILE",
                        help="Use a verified workspace file in the isolated freeze without editing the working copy")
    args = parser.parse_args()
    batch = args.output.resolve()
    batch.mkdir(parents=True, exist_ok=False)
    source = batch / "source"
    paths = ["Native/Runtime", "Native/JobEngine", "Native/BossModAdapter", "Native/Shared/ControlProtocol",
             "Sources/Combat/Rules", "Tools/JobEngineBuild/vendor/seedrandom",
             "Tools/AnoMechReuse/integration/SinglePath.targets"]
    paths += [p.relative_to(ROOT).as_posix() for p in (ROOT / "Sources/Combat").glob("*.json")]
    for relative in paths:
        src, dst = ROOT / relative, source / relative
        if src.is_dir():
            shutil.copytree(src, dst, ignore=shutil.ignore_patterns(*IGNORED))
        else:
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
    overrides = []
    for override in args.source_override:
        relative, replacement = override.split("=", 1)
        target, original = (source / relative).resolve(), (ROOT / replacement).resolve()
        if source not in target.parents or ROOT not in original.parents or not target.is_file() or not original.is_file():
            raise ValueError("A source override must replace an existing frozen file with a workspace file")
        if any(row["path"] == relative for row in overrides):
            raise ValueError("Duplicate source override")
        overrides.append(dict(path=relative, replacement=original.relative_to(ROOT).as_posix(),
                              workingSha256=hashlib.sha256(target.read_bytes()).hexdigest(),
                              frozenSha256=hashlib.sha256(original.read_bytes()).hexdigest()))
        shutil.copy2(original, target)
    save(batch / "source-overrides.json", overrides)
    frozen = identities(source)
    save(batch / "source-copied.json", frozen)
    artifacts = batch / "artifacts"
    common = ["-c", "Release", "--artifacts-path", str(artifacts),
              "-p:DalamudLibPath=" + str(ROOT / "Tools/NativeHostCN/Dalamud") + "/",
              "-p:CustomBeforeMicrosoftCommonTargets=" + str(source / "Tools/AnoMechReuse/integration/SinglePath.targets"),
              "-p:DataminingDir=" + str(ROOT / "Builds/CombatComponentsValidation/native-artifacts/obj/AnoMech.Tests/datamining/d9582a624eaec69d45649366dee801c2f3a6e9b3") + "/",
              "-p:Use_DalamudPackager=false"]
    sdk = ROOT / "Tools/vendor/dotnet-sdk10/dotnet.exe"
    project = source / "Native/Runtime/tests/AnoMech.Tests/AnoMech.Tests.csproj"
    env = dict(os.environ, MONIQI_INSTALLED_CN_SQPACK=args.sqpack, MONIQI_ROTATION_REPORT_DIR=str(batch / "reports"))
    env["TEMP"] = env["TMP"] = str(batch / "temp")
    Path(env["TEMP"]).mkdir()
    build = [str(sdk), "build", str(project), *common]
    save(batch / "selection.json", {"filter": args.filter, "sqpack": args.sqpack, "build": build})
    print("Freezing", len(frozen), "source files; building", flush=True)
    with (batch / "build.log").open("w", encoding="utf-8") as log:
        built = subprocess.run(build, cwd=source, env=env, stdout=log, stderr=subprocess.STDOUT)
    if built.returncode:
        print("Build failed:", batch / "build.log", flush=True)
        return built.returncode
    copied = frozen
    frozen = identities(source)
    save(batch / "source-start.json", frozen)
    save(batch / "build-source-changes.json", [p for p in set(copied) | set(frozen) if copied.get(p) != frozen.get(p)])
    binaries = identities(artifacts / "bin")
    save(batch / "binary-start.json", binaries)
    command = [str(sdk), "test", str(project), *common, "--no-build", "--no-restore",
               "--filter", args.filter, "--logger", "trx;LogFileName=rotation.trx",
               "--results-directory", str(batch / "results")]
    print("Running", args.filter, flush=True)
    with (batch / "test.log").open("w", encoding="utf-8") as log:
        tested = subprocess.run(command, cwd=batch, env=env, stdout=log, stderr=subprocess.STDOUT)
    source_end, binary_end = identities(source), identities(artifacts / "bin")
    save(batch / "source-end.json", source_end)
    save(batch / "binary-end.json", binary_end)
    trx = batch / "results/rotation.trx"
    results = []
    if trx.exists():
        results = [dict(row.attrib) for row in ET.parse(trx).iter()
                   if row.tag.rsplit("}", 1)[-1] == "UnitTestResult"]
    summary = {"exitCode": tested.returncode, "sourceCount": len(frozen), "binaryCount": len(binaries),
               "sourceUnchanged": frozen == source_end, "binaryUnchanged": binaries == binary_end,
               "pluginSha256": binaries.get("AnoMech/release/Moniqi.Practice.dll"),
               "testSha256": binaries.get("AnoMech.Tests/release/AnoMech.Tests.dll"),
               "results": results, "dummyReports": [str(p) for p in (batch / "reports").glob("*.json")]}
    save(batch / "verification.json", summary)
    print(json.dumps({k: v for k, v in summary.items() if k not in ("results", "dummyReports")}), flush=True)
    if frozen != source_end or binaries != binary_end:
        return 2
    return tested.returncode or (1 if not results or any(r["outcome"] != "Passed" for r in results) else 0)


if __name__ == "__main__":
    raise SystemExit(main())
