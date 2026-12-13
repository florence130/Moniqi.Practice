"""Review the equipped main and the P4/P5 recipients in an ordinary Eden export."""
import argparse
import csv
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict
from pathlib import Path


STRIPS = {'40307', '40118', '40308', '40309'}
ECHOES = {'40119', '40120'}


def read_csv(path):
    with path.open(encoding='utf-8-sig', newline='') as stream:
        return list(csv.DictReader(stream))


def recipients(row):
    hit = re.fullmatch(r'hits=(\d+)(?: \[(.*?)\])?', row['detail'])
    if hit:
        names = (hit[2] or '').split()
        if len(names) == int(hit[1]) == len(set(names)):
            return names
    raise ValueError(f"Invalid recipients at {row['t']} for {row['id']}: {row['detail']}")


def paired_groups(rounds, roster):
    return all(len(pair) == 2 and all(len(names) == 4 for names in pair.values())
               and set().union(*pair.values()) == roster for pair in rounds.values())


def review_pull(directory):
    review = json.loads((directory / 'caster-ranged-review.json').read_bytes())
    trx, timeline, health = (directory / name for name in ('offline.trx', 'offline-full.csv', 'offline-full.health.csv'))
    hashes = {path.name: hashlib.sha256(path.read_bytes()).hexdigest() for path in (trx, timeline, health)}
    if any(review['hashes'].get(name) != digest for name, digest in hashes.items()):
        raise ValueError(f'Capture differs from its frozen review: {directory}')

    stdout = ET.parse(trx).findtext('.//{*}UnitTestResult/{*}Output/{*}StdOut', default='')
    actual = re.search(r'^Level 100 job (\d+), seat (\w+), seed (\d+)', stdout, re.M)
    if not actual:
        raise ValueError('Equipped job and seat missing from the Full export')
    role = actual[2]
    vitals = [r for r in read_csv(health) if r['seat'] == role]
    rows = read_csv(timeline)
    original = {r['actor'] for r in rows if r['kind'] == 'spawn' and r['id'] == '17833'
                and 'layout=0xA55C01' in r['detail'].split()}
    roster = {r['actor_name'] for r in rows if r['kind'] == 'spawn_doppel' and float(r['t']) == 0} | {'Player'}
    if not vitals or len(roster) != 8 or len(original) != int('Both' in review['windows']):
        raise ValueError('Missing equipped vitals, fixed-party identity or joint original')

    avoids = Counter()
    hit_strips, hit_echoes, wings, stacks, stack_casts = [], [], [], [], []
    assigned, groups = defaultdict(dict), defaultdict(dict)
    for row in rows:
        if row['kind'] != 'ability':
            continue
        action, at = row['id'], float(row['t'])
        if action in STRIPS or action in ECHOES:
            avoids[action] += 1
            if hits := recipients(row):
                (hit_strips if action in STRIPS else hit_echoes).append(dict(time=at, action=action, hits=hits))
        elif action in {'40317', '40318', '40311', '40312'}:
            pair = (assigned if action in {'40317', '40318'} else groups)[at]
            if action in pair:
                raise ValueError(f'Duplicate half of a light-party pair: {at}, {action}')
            pair[action] = recipients(row)
        elif action == '40310':
            stack_casts.append(at)
        elif action in {'40250', '40332'}:
            before = next(x for x in reversed(vitals) if float(x['time']) < at)
            if action == '40332':
                impact = next((float(x['t']) for x in rows if x['kind'] == 'impact' and x['actor'] == row['actor']
                               and x['id'] == action and float(x['t']) >= at), None)
                samples = [x for x in vitals if impact is not None and at <= float(x['time']) <= impact + .045]
                # The shield debit can precede the HP impact. Healing in between can mask net HP loss.
                debited = any(int(x['shield']) < int(y['shield']) or int(x['health']) < int(y['health'])
                              for y, x in zip([before, *samples], samples))
                wings.append(dict(release=at, impact=impact, recipients=recipients(row), mainBefore=before,
                                  mainThroughImpact=samples, mainHpOrShieldDebited=debited))
            else:
                source, = original
                status = next((x for x in reversed(rows) if x['kind'] in {'status_gain', 'status_lose'}
                               and x['id'] == '1203' and x['actor'] == source and float(x['t']) <= at), None)
                active = bool(status and status['kind'] == 'status_gain' and
                              float(status['t']) + float(status['detail'].split('dur=')[1].split()[0]) > at)
                decisions = [(x['t'], x['target']) for x in rows if x['kind'] == 'ability' and x['id'] == '7560'
                             and at - 12 < float(x['t']) <= at]
                samples = [x for x in vitals if at <= float(x['time']) < at + .75]
                stacks.append(dict(release=at, targets=row['detail'].split()[0], original=source,
                                   addleActiveOnOriginal=active, addleTargets=decisions,
                                   mainBefore=before, mainAtImpact=samples))

    wing_sequence = sum(r['kind'] == 'ability' and r['id'] == '40229' for r in rows)
    checks = dict(wings=len(wings) == 2 * wing_sequence and all(set(w['recipients']) == roster and
                  w['mainHpOrShieldDebited'] for w in wings), blade=not hit_strips, echoes=not hit_echoes,
                  assignedLines=paired_groups(assigned, roster), akhMorn=paired_groups(groups, roster) and
                  len(groups) == len(stack_casts) and all(0 <= pair - cast < .12 for pair, cast in zip(groups, stack_casts)))
    output = dict(result=review['result'], job=int(actual[1]), equippedSeat=role, seed=int(actual[3]),
                  firstDeath=review['firstDeaths'][:1], stacks=stacks, wings=wings,
                  paths=dict(releases={k: v for k, v in avoids.items() if k in STRIPS}, hitStrips=hit_strips),
                  akhMorn=groups, polarizing=dict(assigned=assigned, echoCount={k: v for k, v in avoids.items() if k in ECHOES},
                  hitEchoes=hit_echoes), checks=checks, sourceHashes=hashes)
    (directory / 'afah-source-review.json').write_text(json.dumps(output, indent=2), encoding='utf-8')
    print(directory.name, role, checks, flush=True)
    if review['end'] and not all(checks.values()):
        raise ValueError(f'{directory.name} cleared with a P4/P5 mechanic discrepancy')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('pull', type=Path, nargs='+', help='Directory with the Full export and caster-ranged-review.json')
    for directory in parser.parse_args().pull:
        review_pull(directory)
