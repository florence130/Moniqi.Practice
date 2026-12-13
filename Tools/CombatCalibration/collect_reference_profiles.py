"""Collect published DSR gear inputs, not inferred player attributes. Public GETs only."""
import concurrent.futures
import datetime
import hashlib
import json
import re
import subprocess
import sys
import urllib.request
from html.parser import HTMLParser
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Sources/Combat/FFLogs/ReferenceProfiles'
PIN = '337c9c0a27d7095ec8c83fe69b817d0564cea893'
HEADERS = {'User-Agent': 'Moniqi-Offline-Combat-Research/1.0 (public gear references)'}


class DsrLinks(HTMLParser):
    def __init__(self):
        super().__init__(); self.heading=None; self.text=''; self.dsr=False; self.links=[]

    def handle_starttag(self, tag, attrs):
        if tag in ('h2','h3'):
            self.heading=tag; self.text=''; self.dsr=False
        if tag=='a' and self.dsr:
            url=dict(attrs).get('href','')
            if ('etro.gg/' in url or 'xivgear.app/' in url) and url not in self.links:
                self.links.append(url)

    def handle_data(self, data):
        if self.heading:self.text+=data

    def handle_endtag(self, tag):
        if tag==self.heading:
            self.dsr=bool(re.search(r'\bDSR\b|Dragonsong',self.text,re.I));self.heading=None


def calculation_signature(sheet):
    sets=[]
    for s in sheet.get('sets',[]):
        items=json.loads(json.dumps(s.get('items',{})))
        for item in items.values():
            for materia in item.get('materia',[]):
                # UI optimizer locks do not change the equipped materia's stats.
                materia.pop('locked',None)
        sets.append((s.get('name'),items,s.get('food'),s.get('medicine')))
    return {'job':sheet.get('job'),'level':sheet.get('level'),'sync':sheet.get('ilvlSync'),
            'race':sheet.get('race'),'customItems':sheet.get('customItems',[]),
            'customFoods':sheet.get('customFoods',[]),'specialStats':sheet.get('specialStats'), 'sets':sets}


def get(url):
    if sys.platform == 'win32':
        # Windows curl uses the OS trust store; do not disable TLS verification.
        return subprocess.run(['curl.exe', '--fail', '--silent', '--show-error', '--location',
                               '--max-time', '45', '--user-agent', HEADERS['User-Agent'], url],
                              check=True, capture_output=True).stdout
    with urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=45) as response:
        return response.read()


def cached(name, url):
    path = OUT / name
    receipt = path.with_suffix('.receipt.json')
    if path.exists():
        info = json.loads(receipt.read_text(encoding='utf-8'))
        if info['url'] != url or info['sha256'] != hashlib.sha256(path.read_bytes()).hexdigest():
            raise ValueError(f'Cache identity mismatch: {name}')
        return json.loads(path.read_text(encoding='utf-8'))
    data = get(url)
    parsed = json.loads(data)
    path.write_bytes(data)
    receipt.write_text(json.dumps({'url': url, 'retrieved_utc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
                                  'sha256': hashlib.sha256(data).hexdigest()}, indent=2), encoding='utf-8')
    return parsed


def run():
    OUT.mkdir(parents=True, exist_ok=True)
    tree = cached('static-bis-tree.json', f'https://api.github.com/repos/xiv-gear-planner/static-bis-sets/git/trees/{PIN}?recursive=1')
    paths = [e['path'] for e in tree['tree'] if e['path'].endswith('/ultimate/dsr.json')]
    records = []
    def collect(path):
        job = path.split('/')[0]
        base = cached(f'{job}-published.json', f'https://raw.githubusercontent.com/xiv-gear-planner/static-bis-sets/{PIN}/{path}')
        full = cached(f'{job}-computed.json', f'https://api.xivgear.app/fulldata/bis/{job}/ultimate/dsr?partyBonus=0')
        # The live API can move independently of the frozen published input.
        def signature(sheet):
            return [(s.get('name'), s.get('items'), s.get('food'), s.get('medicine')) for s in sheet.get('sets', [])]
        exact = signature(base) == signature(full)
        match = calculation_signature(base) == calculation_signature(full)
        return {'job': job.upper(), 'source': f'https://xivgear.app/?page=bis|{job}|ultimate|dsr',
                'published_pin': PIN, 'computed_input_matches_pin': match,
                'exact_set_structure_matches_pin':exact,
                'name': full.get('name'), 'level': full.get('level'), 'ilvl_sync': full.get('ilvlSync'),
                'party_bonus_percent': full.get('partyBonus'),
                'sets': [{'index': i, 'name': s['name'], 'file': f'{job}-computed.json'}
                         for i, s in enumerate(full.get('sets', [])) if not s.get('isSeparator') and s.get('items')]}
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
        for path, result in zip(paths, pool.map(collect, paths)):
            records.append(result)
            print(result['job'], len(result['sets']), 'published sets; input matches:', result['computed_input_matches_pin'], flush=True)
    # The Balance's DRG link is historical even though the parent page has a newer date.
    old = cached('drg-etro-6.45.json', 'https://etro.gg/api/gearsets/555df43d-4012-4757-96da-3f68fca985d0/')
    records.append({'job': 'DRG', 'source': 'https://etro.gg/gearset/555df43d-4012-4757-96da-3f68fca985d0',
                    'discovered_at': 'https://www.thebalanceffxiv.com/jobs/melee/dragoon/best-in-slot/',
                    'name': old['name'], 'last_update': old['lastUpdate'], 'level': old['level'],
                    'ilvl_sync': old['itemLevelSync'], 'file': 'drg-etro-6.45.json',
                    'status': 'Historical published outfit; not current BiS and not any logged player.'})
    # Record the actual DSR section links for jobs without a static DSR sheet.
    for job, category, slug in [('AST', 'healers', 'astrologian'), ('WHM', 'healers', 'white-mage'),
                                ('BRD', 'ranged', 'bard'), ('BLM', 'casters', 'black-mage')]:
        url = f'https://www.thebalanceffxiv.com/jobs/{category}/{slug}/best-in-slot/'
        try:
            html = get(url).decode('utf-8')
        except Exception as error:
            records.append({'job': job, 'source': url, 'status': 'Discovery request failed', 'error_type': type(error).__name__})
            continue
        parser=DsrLinks();parser.feed(html);links=parser.links
        records.append({'job': job, 'source': url, 'dsr_links': links,
                        'status': 'Link discovery; inspect sync and set inputs before calculation.'})
        print(job, 'DSR links:', links, flush=True)
    (OUT / 'index.json').write_text(json.dumps({'purpose': 'Published reference outfits; NEVER substituted for a log player profile.',
        'cn_patch_policy': 'A current international outfit is not automatically available on CN 7.5. Keep source version and item/food availability separate.',
        'records': records}, ensure_ascii=False, indent=2), encoding='utf-8')


if __name__ == '__main__':
    run()
