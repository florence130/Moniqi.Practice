"""Read-only FF Logs public API client; secrets stay in memory and out of evidence."""
import base64
import json
import re
import urllib.request
import urllib.error
import gzip
import hashlib
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


class PublicClient:
    def __init__(self):
        lines = [s.strip() for s in (ROOT / 'Tools/fflogs-credentials.txt').read_text(encoding='utf-8-sig').splitlines() if s.strip()]
        if len(lines) != 2:
            raise RuntimeError('Expected two configured credential lines; values not displayed')
        values = [re.sub(r'^(?:client[_ -]?(?:id|secret)|FFLOGS_CLIENT_(?:ID|SECRET))\s*[:=：]\s*', '', s, flags=re.I) for s in lines]
        auth = base64.b64encode((':'.join(values)).encode()).decode()
        request = urllib.request.Request('https://www.fflogs.com/oauth/token', data=b'grant_type=client_credentials',
            headers={'Authorization': 'Basic ' + auth, 'Content-Type': 'application/x-www-form-urlencoded', 'User-Agent': 'MoniqiOfflineCalibration/1.0'})
        try:
            with urllib.request.urlopen(request, timeout=30) as response:
                self.token = json.load(response)['access_token']
        except urllib.error.HTTPError as error:
            raise RuntimeError(f'Public API authentication returned HTTP {error.code}; credentials not displayed') from None

    def query(self, query, variables=None):
        request = urllib.request.Request('https://www.fflogs.com/api/v2/client',
            data=json.dumps({'query': query, 'variables': variables or {}}).encode(),
            headers={'Authorization': 'Bearer ' + self.token, 'Content-Type': 'application/json', 'User-Agent': 'MoniqiOfflineCalibration/1.0'})
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                value = json.load(response)
        except urllib.error.HTTPError as error:
            raise RuntimeError(f'Public GraphQL returned HTTP {error.code}') from None
        if value.get('errors'):
            raise RuntimeError(json.dumps(value['errors']))
        return value


JOBS = ['Paladin','Warrior','DarkKnight','Gunbreaker','WhiteMage','Scholar','Astrologian','Sage',
        'Monk','Dragoon','Ninja','Samurai','Reaper','Viper','Bard','Machinist','Dancer',
        'BlackMage','Summoner','RedMage','Pictomancer']
OUT = ROOT / 'Sources/Combat/FFLogs/PublicExports/dsr-multijob-20261030'


def save(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=False, separators=(',', ':')), encoding='utf-8')


def discover(client, minimum=5):
    candidates = {}
    for job in JOBS:
        path = OUT / 'discovery' / (job + '.json')
        query = '{worldData{encounter(id:1076){id name characterRankings(specName:' + json.dumps(job) + ',includeOtherPlayers:true,page:1)}}}'
        if path.exists():
            result = json.loads(path.read_text(encoding='utf-8'))['response']
        else:
            result = client.query(query)
            save(path, {'query': query, 'response': result})
        ranks = result['data']['worldData']['encounter']['characterRankings']['rankings']
        # Prefer the middle/lower part of this returned page, not only rank-one parses.
        for rank, row in enumerate(ranks):
            report = row['report']
            if row.get('hidden') or report['code'].startswith('a:') or row.get('bracketData') != 7.5:
                continue
            chars = row.get('allCharacters', [])
            if len(chars) != 8 or any(not a.get('lodestoneID') for a in chars):
                continue
            key = f"{report['code']}-{report['fightID']}"
            if key not in candidates:
                candidates[key] = {'code': report['code'], 'fight_id': report['fightID'],
                    'ranking_patch_bracket': row['bracketData'], 'ranking_region': row.get('server', {}).get('region'),
                    'characters': chars, 'discovery_job': job, 'rank_on_page': rank + 1}
    seen = {job: set() for job in JOBS}
    selected = []
    while min(map(len, seen.values())) < minimum:
        def score(item):
            return (sum(1 / max(1, len(seen[a['spec']])) for a in item['characters']
                        if a['spec'] in seen and len(seen[a['spec']]) < minimum and a['lodestoneID'] not in seen[a['spec']]),
                    item['rank_on_page'])
        eligible = [c for c in candidates.values() if c not in selected]
        best = max(eligible, key=score)
        if score(best)[0] == 0:
            break
        selected.append(best)
        for actor in best['characters']:
            if actor['spec'] in seen:
                seen[actor['spec']].add(actor['lodestoneID'])
    save(OUT / 'selection.json', {'policy': 'Greedy distinct-player coverage from public first-page rankings, bracket7.5 only; ranking-selected convenience sample, not population-random.',
         'target_unique_players_per_job': minimum, 'coverage': {j: len(v) for j,v in seen.items()}, 'selected': selected})
    print('Selected', len(selected), 'fights; distinct characters by job:', {j:len(v) for j,v in seen.items()}, flush=True)
    return selected


def fetch_fight(client, selected):
    code, fight_id = selected['code'], selected['fight_id']
    folder = OUT / f'{code}-{fight_id}'
    if (folder / 'manifest.json').exists():
        print(folder.name, 'already complete', flush=True)
        return
    query = '''query($code:String!,$ids:[Int]) {reportData {report(code:$code,allowUnlisted:false) {
        code startTime visibility region {name slug} zone {id name}
        fights(fightIDs:$ids) {id encounterID name kill startTime endTime phaseTransitions {id startTime} friendlyPlayers}
        masterData {actors {id name server type subType gameID petOwner} abilities {gameID name type}}
        playerDetails(fightIDs:$ids,includeCombatantInfo:true)
    }}}'''
    variables = {'code': code, 'ids': [fight_id]}
    metadata_path = folder / 'metadata.json'
    if metadata_path.exists():
        result = json.loads(metadata_path.read_text(encoding='utf-8'))['response']
    else:
        result = client.query(query, variables)
        save(metadata_path, {'query': query, 'variables': variables, 'response': result})
    report = result['data']['reportData']['report']
    fight = report['fights'][0]
    if report['visibility'] != 'public' or not fight['kill'] or fight['encounterID'] not in (1065,1076):
        raise RuntimeError('Unexpected visibility/fight identity: ' + folder.name)
    event_query = '''query($code:String!,$ids:[Int],$start:Float!,$end:Float!) {
      reportData {report(code:$code,allowUnlisted:false) {
        events(fightIDs:$ids,startTime:$start,endTime:$end,limit:10000,includeResources:true,
               dataType:All,hostilityType:Friendlies,useAbilityIDs:true) {data nextPageTimestamp}
      }} rateLimitData {limitPerHour pointsSpentThisHour pointsResetIn}
    }'''
    cursor, end = fight['startTime'], fight['endTime']
    pages = []
    while cursor is not None:
        variables = {'code': code, 'ids': [fight_id], 'start': cursor, 'end': end}
        path = folder / f'page-{len(pages)+1:03d}.json.gz'
        if path.exists():
            with gzip.open(path, 'rt', encoding='utf-8') as file:
                envelope = json.load(file)
            if envelope['variables'] != variables or envelope['query'] != event_query:
                raise RuntimeError('Cached page request mismatch')
            response = envelope['response']
        else:
            response = client.query(event_query, variables)
            with gzip.open(path, 'wt', encoding='utf-8', compresslevel=6) as file:
                json.dump({'query': event_query, 'variables': variables, 'response': response}, file, ensure_ascii=False, separators=(',', ':'))
        events = response['data']['reportData']['report']['events']
        next_cursor = events['nextPageTimestamp']
        pages.append({'file': path.name, 'request_start': cursor, 'request_end': end,
                      'count': len(events['data']), 'next_cursor': next_cursor,
                      'sha256': hashlib.sha256(path.read_bytes()).hexdigest()})
        if next_cursor is not None and (next_cursor <= cursor or next_cursor > end):
            raise RuntimeError('Unexpected nonadvancing/out-of-range cursor')
        cursor = next_cursor
        if response['data']['rateLimitData']['pointsSpentThisHour'] > 850:
            raise RuntimeError('Bounded public-API budget reached; complete pages retained for resume')
    save(folder / 'manifest.json', {'selection': selected, 'fetched_utc': datetime.now(timezone.utc).isoformat(),
         'metadata_sha256': hashlib.sha256(metadata_path.read_bytes()).hexdigest(), 'pages': pages,
         'pagination_complete_for_query': True, 'scope': 'All event types, Friendlies hostility; not proof of all-hostility or full-duty coverage.',
         'full_duty_verified': False, 'source_url': f'https://www.fflogs.com/reports/{code}#fight={fight_id}'})
    print(folder.name, sum(p['count'] for p in pages), 'events,',len(pages),'pages', flush=True)


if __name__ == '__main__':
    client = PublicClient()
    for selected in discover(client):
        fetch_fight(client, selected)
