"""Reconstruct two reference fights at the logged snapshot, retaining source and recipient identities."""
import collections
import gzip
import hashlib
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[2]
EXPORTS = ROOT / 'Sources/DSR/FFLogs'
OUT = ROOT / 'Builds/DsrFullDuty20261117'
PHASES = ['P2', 'P3', 'P4', 'P4.5', 'P5', 'P6', 'P7']

def load(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))

def read_reference(folder, opening):
    report = load(folder / 'fight.json')['data']['reportData']['report']['fights'][0]
    meta = load(folder / 'masterdata.json')['data']['reportData']['report']['masterData']
    events = [json.loads(line) for line in (folder / 'events.jsonl').open(encoding='utf-8-sig')]
    players = {e['sourceID'] for e in events if e['type'] == 'combatantinfo'}
    by_id = {a['id']: a for a in meta['actors']}
    if opening:
        knights = {a['id'] for a in meta['actors'] if a.get('gameID') in (12601, 12602)}
        last_off = max(e['timestamp'] for e in events if e['type'] == 'targetabilityupdate' and e['sourceID'] in knights and not e['targetable'] and e['timestamp'] < report['startTime'] + 105000)
        boundaries = [('P1', report['startTime']), ('P1.5', last_off)]
        end = report['phaseTransitions'][1]['startTime']
    else:
        boundaries = [(p, t['startTime']) for p, t in zip(PHASES, report['phaseTransitions'][1:], strict=True)]
        end = report['endTime'] + 1
    phase_data = {p: {'casts': [], 'incoming': [], 'threeGroupHeals': {124: 0, 133: 0, 186: 0}} for p, _ in boundaries}
    statuses = collections.defaultdict(dict)
    # Prefer the FFLogs calculated damage packet. Unpaired damage is labelled separately.
    packets = {(e.get('packetID'),e.get('targetID'),e.get('abilityGameID')) for e in events if e['type']=='calculateddamage' and 'packetID' in e}
    for e in events:
        ts = e['timestamp']
        if not boundaries[0][1] <= ts < end: continue
        phase, origin = next(b for b in reversed(boundaries) if ts >= b[1]); data = phase_data[phase]
        src, dst, action, kind = e.get('sourceID'), e.get('targetID'), e.get('abilityGameID'), e['type']
        now = round((ts-origin)/1000, 3)
        if kind == 'combatantinfo':
            for aura in e.get('auras', []): statuses[src][(aura.get('source'),aura['ability'])] = None
        if kind in ('applybuff','refreshbuff','applydebuff','refreshdebuff'):
            statuses[dst][(src,action)] = ts + e['duration'] if e.get('duration') else None
        if kind in ('removebuff','removedebuff'): statuses[dst].pop((src,action),None)
        if kind == 'cast' and src in players:
            data['casts'].append([now,src,action,dst]);
            if (src,action) in ((7,124),(7,133),(97,186)): data['threeGroupHeals'][action] += 1
        if dst not in players or src in players or by_id.get(src,{}).get('type') != 'NPC': continue
        key = (e.get('packetID'),dst,action)
        if kind != 'calculateddamage' and not(kind=='damage' and key not in packets): continue
        def active(actor):
            return [list(k) for k,expires in statuses[actor].items() if expires is None or expires>ts]
        data['incoming'].append([now,kind,src,dst,action,e.get('unmitigatedAmount'),e.get('amount'),e.get('absorbed',0),active(dst),active(src)])
    return {'fight':report['id'],'rawSha256':hashlib.sha256((folder/'events.jsonl').read_bytes()).hexdigest(),'boundaries':boundaries,'phases':phase_data}

if __name__ == '__main__':
    doc={'castColumns':['phaseSeconds','source','action','target'],'incomingColumns':['phaseSeconds','eventType','source','target','action','unmitigated','amount','absorbed','targetStatuses','sourceStatuses'],'scope':'Observed status IDs and their appliers at the FFLogs event; auxiliary boss entities are kept separate. A status does not prove a causal mitigation modifier. The two fights are separate pulls.','reports':[read_reference(EXPORTS/'p1-pulls/TH9p6FDMGnZ3Q87h-12',True),read_reference(EXPORTS/'TH9p6FDMGnZ3Q87h-10',False)]}
    with gzip.open(OUT/'healing-axis-TH9-full.json.gz','wt',encoding='utf8') as out: json.dump(doc,out,separators=(',',':'))
    for sample in doc['reports']:
        for phase,d in sample['phases'].items(): print(phase,d['threeGroupHeals'],len(d['incoming']))
