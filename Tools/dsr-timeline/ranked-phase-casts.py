"""Count confirmed spell/weaponskill casts by phase for the selected ranked DSR party jobs."""
import argparse
from bisect import bisect_right
from collections import Counter
import csv
import gzip
import hashlib
import json
from pathlib import Path

JOBS = {'Warrior', 'Paladin', 'WhiteMage', 'Scholar', 'Samurai', 'Dragoon', 'Bard', 'BlackMage'}
PHASES = {2: 'P2', 3: 'P3', 4: 'P4', 5: 'P4.5', 6: 'P5', 7: 'P6', 8: 'P7'}


def read(path):
    return json.loads(path.read_bytes())


def checked(path, digest):
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != digest:
        raise ValueError(f'Hash mismatch for {path}')
    return data


def count_fight(directory, ranked, rank_hash, spells):
    manifest = read(directory / 'manifest.json')
    if not manifest['pagination_complete_for_query']:
        raise ValueError(f'Incomplete events in {directory}')
    report = json.loads(checked(directory / 'metadata.json', manifest['metadata_sha256']))['response']['data']['reportData']['report']
    fight = report['fights'][0]
    if not fight['kill']:
        raise ValueError(directory)
    actors = [a for role in report['playerDetails']['data']['playerDetails'].values() for a in role]
    party = {}
    for c in ranked:
        actor, = [a for a in actors if (a['type'], a['name'], a.get('server')) == (c['class'], c['name'], c['server']['name'])]
        party[actor['id']] = c
    stages = sorted((t['startTime'], PHASES[t['id']]) for t in fight['phaseTransitions'] if t['id'] in PHASES)
    starts = [t for t, _ in stages]
    windows = {}
    for index, (start, phase) in enumerate(stages):
        end = starts[index + 1] if index + 1 < len(starts) else fight['endTime']
        for actor, c in party.items():
            windows[phase, actor] = dict(report=directory.name, actor=actor, job=c['class'], phase=phase,
                fullFightRank=c['rankPercent'], rankingSha256=rank_hash, startMs=start, endMs=end,
                deaths=0, casts=Counter(), first40Casts=Counter(), first40Gcd=0, fullGcd=0)
    for page in manifest['pages']:
        data = json.loads(gzip.decompress(checked(directory / page['file'], page['sha256'])))
        for event in data['response']['data']['reportData']['report']['events']['data']:
            kind = event['type']
            if kind not in ('cast', 'death'): continue
            actor = event.get('targetID' if kind == 'death' else 'sourceID')
            if actor not in party: continue
            t = event['timestamp']
            i = bisect_right(starts, t) - 1
            if i < 0 or t >= fight['endTime']: continue
            row = windows[stages[i][1], actor]
            if kind == 'death':
                row['deaths'] += 1
                continue
            action = event['abilityGameID']
            row['casts'][action] += 1
            row['fullGcd'] += action in spells
            if t - row['startMs'] < 40_000:
                row['first40Casts'][action] += 1
                row['first40Gcd'] += action in spells
    return list(windows.values())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('exports', 'rankings', 'action_csv', 'output'):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    with args.action_csv.open(encoding='utf-8-sig', newline='') as f:
        spells = {int(r['#']) for r in csv.DictReader(f) if r['ActionCategory'] in ('2', '3')}
    rows = []
    for receipt in read(args.rankings / 'ranking-source-manifest.json'):
        data = json.loads(checked(args.rankings / receipt['file'], receipt['sha256']))
        rank = data['response']['data']['reportData']['report']['rankings']['data'][0]
        if rank['partition'] != 39 or float(rank['bracketData']) != 7.5: continue
        characters = [c for role in rank['roles'].values() for c in role['characters'] if 'id_2' not in c
                      and c['class'] in JOBS and (c.get('rankPercent') or 0) >= 75]
        if characters:
            rows += count_fight(args.exports / f"{receipt['report']}-{receipt['fight']}", characters, receipt['sha256'], spells)
    args.output.write_text(json.dumps(dict(scope='CN 7.5 ranked full-fight rDPS appearances. Friendly events, successful casts, ActionCategory 2/3. First 40s include downtime. P1 and P1.5 require separate door-boss pulls. Full-phase counts depend on kill time.', rows=rows), indent=2), encoding='utf8')
    print(f'{len(rows)} actor-phase records')


if __name__ == '__main__':
    main()
