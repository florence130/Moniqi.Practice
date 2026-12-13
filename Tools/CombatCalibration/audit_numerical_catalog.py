"""Match installed CN potency clauses to initial source-state action metadata."""
import argparse
from collections import Counter
import hashlib
import json
import re
from pathlib import Path
from action_contracts import extract_contract, JOB_IDS

ABBR = ['PLD','WAR','DRK','GNB','WHM','SCH','AST','SGE','MNK','DRG','NIN','SAM','RPR','VPR','BRD','MCH','DNC','BLM','SMN','RDM','PCT']
NAMES = dict(zip(ABBR, JOB_IDS))


def audit(catalog, linked):
    source = {row['Id']: row for row in linked['Rows']}
    rows = []
    for profile in catalog['profiles']:
        for action in profile['actions']:
            if action['unlockLevel'] > profile['level'] or action['key'] != action['levelResolvedAction']:
                continue
            result = dict(job=profile['job'], level=profile['level'], actionId=action['id'], key=action['key'],
                          sourceDamagePotency=action['damagePotency'], sourceHealingPotency=action['healingPotency'])
            row = source.get(action['id'])
            if row is None:
                result['status'] = 'missing-cn-row'
            else:
                c = extract_contract({**row, 'Fields': {'ClassJobLevel': row['Level']}}, NAMES[profile['job']], profile['level'])
                result.update(contract=c)
                damage = [p['value'] for p in c['potency_clauses'] if p['label'].split()[-1] == '威力']
                healing = [p['value'] for p in c['potency_clauses'] if p['label'].split()[-1] in ('治疗力','恢复力')]
                clauses = c['potency_clauses']
                if c['unresolved_conditions']:
                    result['status'] = 'unresolved-cn-macro'
                elif not clauses:
                    result['status'] = 'no-potency-clause'
                elif action['key'] in ('BRAVER','BLADEDANCE','FINAL_HEAVEN','DRAGONSONG_DIVE','CHIMATSURI','DOOM_OF_THE_LIVING','THE_END','WORLD_SWALLOWER','BIG_SHOT','DESPERADO','SATELLITE_BEAM','CRIMSON_LOTUS','SKYSHARD','STARSTORM','METEOR','TERAFLARE','VERMILLION_SCOURGE','CHROMATIC_FANTASY'):
                    result['status'] = 'limit-break-separate-party-weapon-formula'
                elif re.search(r'连续\d+次',c['resolved_description']):
                    result['status'] = 'multiple-independent-hits-require-separate-contract'
                elif not action['damagePotency'] and not action['healingPotency']:
                    result['status'] = 'requires-trigger-periodic-or-pet-event'
                elif len(damage) == 1 and len(clauses) == 1 and not any(x in c['resolved_description'] for x in ('持续伤害','威力随','威力会','威力根据','分身','命令','攻击威力')):
                    result['status'] = 'matched-direct-base' if action['damagePotency'] == damage[0] else 'review-direct-base'
                    result['cnBasePotency'] = damage[0]
                elif len(healing) == 1 and len(clauses) == 1 and not any(x in c['resolved_description'] for x in ('持续恢复','持续治疗','逐渐恢复','命令','妖精','持续伤害')):
                    result['status'] = 'matched-healing-base' if action['healingPotency'] == healing[0] else 'review-healing-base'
                    result['cnBasePotency'] = healing[0]
                else:
                    result['status'] = 'requires-conditional-or-periodic-state'
            rows.append(result)
    return dict(scope='CN2026.10.06 at explicit90/100 versus initial source state. Matches certify a base clause only; state-dependent branches remain explicit.',
                counts=dict(Counter(row['status'] for row in rows)), jobs=[dict(job=job, counts=dict(Counter(row['status'] for row in rows if row['job']==job))) for job in ABBR], rows=rows)


if __name__ == '__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--catalog',type=Path,required=True)
    p.add_argument('--linked',type=Path,required=True)
    p.add_argument('--output',type=Path,required=True)
    args=p.parse_args()
    result=audit(json.loads(args.catalog.read_text(encoding='utf-8')),json.loads(args.linked.read_text(encoding='utf-8-sig')))
    result['inputs']=[dict(path=str(path),sha256=hashlib.sha256(path.read_bytes()).hexdigest()) for path in (args.catalog,args.linked)]
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(result['counts']))
