"""Verify pinned BossMod inputs and reproduce the verbatim job-enum extraction."""
from pathlib import Path
import hashlib
import json
import re

ROOT = Path(__file__).resolve().parents[1] / "Native/BossModAdapter"
COMMIT = "6e410ef8bb912fc70e3c1f97eedfb77a7dc4dfc0"
FILES = {
    "KageBLM.cs": ("BossMod.Autorotation/Standard/kage/BLM.cs", "91ea54f907f396d326c305ed35ebfae096b611d97c8802d53b09e3582dd45e07"),
    "KageShared.cs": ("BossMod.Autorotation/Standard/kage/KageShared.cs", "e56aed2c42ff2761113194a7b1464ca96ea8406fefd2c658fcab156baeca9b8b"),
    "ActionQueue.cs": ("BossMod/ActionQueue/ActionQueue.cs", "30bb4463c2b06647615ab606ec681bd6d02a46afb1730eece4bff5a97d131d84"),
    "BLMDefinitions.cs": ("BossMod/ActionQueue/Casters/BLM.cs", "a2f413451eeb25b4253be391473bf0941b11b5afe7722377351b4b9e6120968c"),
    "LICENSE": ("LICENSE", "cb9df1ad2c50662e8cec471dff7eeaf956429089620e5066e6713962702267a1"),
}
records = []
for name, (relative, expected) in FILES.items():
    data = (ROOT / "Upstream" / name).read_bytes()
    digest = hashlib.sha256(data).hexdigest()
    if digest != expected:
        raise SystemExit(f"Pinned upstream changed: {name}: {digest}")
    records.append(dict(file=name, upstream=relative, sha256=digest,
                        url=f"https://raw.githubusercontent.com/awgil/ffxiv_bossmod/{COMMIT}/{relative}"))
text = (ROOT / "Upstream/BLMDefinitions.cs").read_text(encoding="utf-8-sig")
parts = re.findall(r"public enum (?:AID|TraitID|SID) : uint\s*\{[^}]*\}", text)
if len(parts) != 3:
    raise SystemExit("Expected three unchanged upstream enum bodies")
(ROOT / "Generated").mkdir(exist_ok=True)
generated = "namespace BossMod.BLM;\n\n" + "\n\n".join(parts) + "\n"
(ROOT / "Generated/BLMEnums.cs").write_text(generated, encoding="utf-8", newline="\n")
(ROOT / "Upstream/provenance.json").write_text(json.dumps(dict(commit=COMMIT, license="BSD-3-Clause",
    files=records, extraction="Generated/BLMEnums.cs contains the three verbatim enum bodies; Definitions registration uses simulator metadata instead."), indent=2), encoding="utf-8")
print(f"Verified {len(records)} pinned files; extracted 3 unchanged enums")
