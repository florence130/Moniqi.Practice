"""Collect a bounded, patch-stratified CN DSR public-log cohort, preserving raw pages."""
import json
from datetime import datetime, timezone
from pathlib import Path
import fetch_public_dsr as api

OUT = api.ROOT / 'Sources/Combat/FFLogs/PublicExports/cn-dsr-20241030-20261030'
START = datetime(2024, 10, 29, 15, tzinfo=timezone.utc).timestamp() * 1000
END = datetime(2026, 10, 30, 15, tzinfo=timezone.utc).timestamp() * 1000
PARTITIONS = {39:'7.5',33:'7.4',27:'7.3',21:'7.2',15:'7.1',9:'7.05',3:'7.0'}


def collect_selection(client):
    chosen = []
    for partition, patch in PARTITIONS.items():
        candidates = {}
        jobs = api.JOBS if partition == 39 else ['Paladin','Monk','Bard','Summoner','WhiteMage','Viper']
        for job in jobs:
            query = '{worldData{encounter(id:1076){id name characterRankings(specName:' + json.dumps(job) + ',serverRegion:"CN",partition:' + str(partition) + ',includeOtherPlayers:true,page:1)}}}'
            path = OUT / 'discovery' / f'{partition}-{job}.json'
            if path.exists():
                response = json.loads(path.read_text(encoding='utf-8'))['response']
            else:
                response = client.query(query)
                api.save(path, {'query':query, 'response':response})
            ranks = response['data']['worldData']['encounter']['characterRankings']['rankings']
            for rank,row in enumerate(ranks):
                report = row['report']
                if row.get('hidden') or report['code'].startswith('a:') or row.get('server',{}).get('region') != 'CN' or not START <= row['startTime'] < END:
                    continue
                chars = row.get('allCharacters', [])
                if len(chars) != 8 or any(a['spec'] not in api.JOBS for a in chars):
                    continue
                key = f"{report['code']}-{report['fightID']}"
                candidates.setdefault(key, {'code':report['code'], 'fight_id':report['fightID'],
                    'ranking_patch_bracket':row['bracketData'], 'partition_id':partition, 'partition_patch_label':patch,
                    'ranking_region':'CN', 'ranking_start':row['startTime'], 'characters':chars,
                    'discovery_job':job, 'rank_on_page':rank+1})
        seen = {job:set() for job in api.JOBS}
        target = 30 if partition == 39 else 3
        selected = []
        for _ in range(target):
            used = {x['code'] for x in chosen + selected}
            available = [c for c in candidates.values() if c['code'] not in used]
            if not available:
                break
            def score(c):
                # CN rankings have no Lodestone ID; names are only selection proxies.
                return (sum(1/(1+len(seen[a['spec']])) for a in c['characters'] if a['name'] not in seen[a['spec']]), c['rank_on_page'])
            best = max(available,key=score)
            selected.append(best)
            for actor in best['characters']:
                seen[actor['spec']].add(actor['name'])
        chosen += selected
        print('CN partition',partition,patch,'selected',len(selected),'from',len(candidates),'candidate fights',flush=True)
    api.save(OUT / 'selection.json', {'window_start_inclusive_utc':datetime.fromtimestamp(START/1000,timezone.utc).isoformat(),
        'window_end_exclusive_utc':datetime.fromtimestamp(END/1000,timezone.utc).isoformat(),
        'policy':'Public CN ranked kills within two-year window; 30 latest-bracket and up to3 each historical bracket; one fight per report; greedy job/name diversity. Ranking convenience sample, not random population.',
        'identity_limit':'Ranking name is only a selection proxy. Analysis uses name/server when available; actor IDs remain report-local.',
        'partitions':PARTITIONS,'selected':chosen})
    return chosen


if __name__ == '__main__':
    client = api.PublicClient()
    api.OUT = OUT
    selected = collect_selection(client)
    for item in selected:
        api.fetch_fight(client,item)
