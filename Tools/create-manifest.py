"""Record the provenance of the local, read-only client extraction and current build."""
from pathlib import Path
import hashlib,json,datetime
root=Path(__file__).resolve().parent.parent
assets=root/'Assets/LocalGameAssets'
def fingerprint(p):
    return {'path':p.relative_to(root).as_posix(),'bytes':p.stat().st_size,'sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
raw=[]
for p in sorted((assets/'Raw').rglob('*')):
    if p.is_file() and p.suffix!='.meta':
        r=fingerprint(p);r['client_path']=p.relative_to(assets/'Raw').as_posix();raw.append(r)
derived=[fingerprint(p) for p in sorted(assets.rglob('*')) if p.is_file() and p.suffix in ('.fbx','.png','.json','.wav')]
build=[fingerprint(p) for p in sorted((root/'Legacy/Unity/Builds/FRU-P1-0.5').rglob('*')) if p.is_file() and p.suffix not in ('.png','.json')]
manifest={'version':'practice-0.5-av2','recorded_utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'client_root':'D:/ffxivsd/ff14_sd/game','resolved_client_root':'D:/WeGameApps/rail_apps/ffxiv(2000340)/game','client_version':'2026.09.15.0000.0000','extraction':'Read-only SqPack extraction; no client writes','arena_client_path':'ex3/01_nvt_n4/goe/n4gw/level/n4gw','arena_runtime_filter':'Direct bg children in n4gb_bos_03_1/2 and n4gb_dst_03_1..4; excludes dmg boundary and all SGB phase states; see Evidence/arena-selection.tsv','boss_client_model':'chara/monster/m0683/obj/body/b0001/model/m0683b0001.mdl','boss_model_scale':3.6,'player_identity':'Tataru ENpcBase 1003785; original c1201 face/hair/base skeleton and shared c1101 equipment; IMC material and visibility variants applied','tools':{'ZoneFbx':'https://github.com/OTCompa/ZoneFbx/releases/tag/v1.0.21','XAT':'https://github.com/Etheirys/XAT/releases/tag/v2026.2.10.210','vgmstream':'https://github.com/vgmstream/vgmstream'},'raw':raw,'derived':derived,'build':build,'limitations':['Original material shader semantics and NPC face customization are approximations.','AVFX runtime supports a subset of original particle, binder and shader semantics; some shapes remain approximated.','Original instance BGM and three P1 battle-talk lines in chs/ja are included, plus decoded action/effect SCD. Voice event times are provisional. Common bank and complete phase audio remain unverified.','Raw extraction manifest excludes ZoneFbx arena internal dependencies; derived FBX and textures are fingerprinted.','Whole-phase frame/audio comparison against gameplay video remains unverified.']}
(root/'Evidence/asset-manifest.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2),encoding='utf-8')
print(f'Raw: {len(raw)}; derived: {len(derived)}; build files: {len(build)}; build bytes: {sum(p["bytes"] for p in build)}')
