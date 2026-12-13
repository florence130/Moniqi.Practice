"""Reduce a retained CN sheet export into the independent attribute contract."""
import hashlib
import json
from pathlib import Path
import sys

source, destination = map(Path, sys.argv[1:])
data = json.loads(source.read_text(encoding='utf-8-sig'))
assert data['GameVersion'] == '2026.10.06.0000.0000'
stats = {1:'Strength',2:'Dexterity',3:'Vitality',4:'Intelligence',5:'Mind'}
racial = {1:'STR',2:'DEX',3:'VIT',4:'INT',5:'MND'}
combat = set(stats) | {6,19,22,27,44,45,46}
food_rows = {row['Id']:row for row in data['FoodRows']}
consumables = []
excluded = []
for item in data['ConsumableCandidates']:
    if item['Action'] not in (844,845,846):
        continue
    assert item['Data'] == item['DataHQ']
    status, row_id, duration = item['Data'][:3]
    assert status == (49 if item['Action']==846 else 48)
    parameters = []
    for p in food_rows[row_id]['Params']:
        stat, f = p['References']['BaseParam'], p['Fields']
        if stat:
            parameters.append(dict(Stat=stat, Relative=f['IsRelative'], Value=f['Value'], Max=f['Max'],
                                   ValueHQ=f['ValueHQ'], MaxHQ=f['MaxHQ']))
    if not parameters or any(p['Stat'] not in combat or min(p['Value'],p['Max'],p['ValueHQ'],p['MaxHQ'])<0 for p in parameters):
        excluded.append(item['Id'])
        continue
    consumables.append(dict(ItemId=item['Id'], Name=item['Name'], HighQualityAllowed=item['CanBeHq'],
                            Kind='food' if status==48 else 'medicine', StatusId=status, ItemFoodId=row_id,
                            DurationSeconds=duration, Parameters=parameters))
duty = next(d for d in data['Duties'] if d['Id']==788)
assert (duty['Fields']['ClassJobLevelSync'], duty['Fields']['ItemLevelSync']) == (90,605)
out = dict(
    Revision='cn-2026.10.06-attributes-v1', GameVersion=data['GameVersion'],
    SourceSha256=hashlib.sha256(source.read_bytes()).hexdigest(), ExecutableSha256=data['ExecutableSha256'],
    FormulaSource='https://github.com/xiv-gear-planner/gear-planner/blob/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/xivmath/src/xivstats.ts',
    Scope='Independent 90/i605 and unsynced100 numerical composition; no action ownership, client writes or live calibration.',
    Duty=dict(ContentFinderCondition=788,Level=90,ItemLevel=605,PhysicalWeaponCap=data['ItemLevel605']['PhysicalDamage'],MagicalWeaponCap=data['ItemLevel605']['MagicalDamage']),
    Jobs=[dict(JobId=j['Id'],PrimaryStat=j['Fields']['PrimaryStat'],Tank=j['Fields']['Role']==1,HpModifier=j['Fields']['ModifierHitPoints'],
               MainModifiers={i:j['Fields']['Modifier'+name] for i,name in stats.items()}) for j in data['Jobs']],
    Tribes=[dict(TribeId=t['Id'],MainBonuses={i:t['Fields'][name] for i,name in racial.items()}) for t in data['Tribes']],
    Consumables=consumables, ExcludedNonCombatOrUnresolvedItems=excluded)
destination.write_text(json.dumps(out,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
print(json.dumps(dict(jobs=len(out['Jobs']),tribes=len(out['Tribes']),consumables=len(consumables),excluded=len(excluded))))
