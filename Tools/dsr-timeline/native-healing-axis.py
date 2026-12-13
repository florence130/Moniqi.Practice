"""Compare confirmed NPC spell resolutions in observed portions of individual phase windows."""
import collections
import gzip
import hashlib
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
OBS = ROOT/'Builds/DsrFullDuty20261117'
ACTIONS = {166,7433,7434,7561,124,133,186,185,16534,188,16546,16545,16537,16538,3583,25868,16536,3569,25862,3571,7531,7535,7549,7560,7405,16889,16012,7541,7542,43,30,16152,3638}

# Non-consumable recipient buffs with matching native and FFLogs status IDs. Shield absorption needs its own ledger.
RECIPIENT_STATUSES = {1191, 1873, 299, 317, 2711, 1912, 77, 1934, 1951, 1826}
PARTY = {'MainTank','OffTank','RegenHealer','ShieldHealer','MeleeDpsA','MeleeDpsB','PhysRangedDps','CasterDps'}

RANGED_PARTY_BUFFS = {1826,1934,1951}

# Same eight actors in TH9 fights 10 and 12. Map unlike jobs by seat, preserving the retail actor ID.
REFERENCE_SEATS = {94:'MainTank',96:'OffTank',7:'RegenHealer',97:'ShieldHealer',95:'MeleeDpsA',91:'MeleeDpsB',90:'PhysRangedDps',93:'CasterDps'}

def observed_coverage(lines, first, stop, zero, reference):
    active = collections.defaultdict(dict)
    enemies = {}; hits = []; ref_hits = collections.defaultdict(list)
    for t,kind,src,target,action,raw,amount,absorbed,statuses,enemy in reference['incoming']:
        # The chosen reference uses the same WHM/SCH for both fights. Preserve exact individuals in the raw report.
        if target not in REFERENCE_SEATS:continue
        role = REFERENCE_SEATS[target]
        ref_hits[action,role].append((t,sorted({status-1000000 for _,status in statuses if status-1000000 in RECIPIENT_STATUSES})))
    for i,line in enumerate(lines[:stop]):
        m = re.search(r'AddStatus: (\w+) gets status (\d+) \(duration=([\d.-]+).*source=(0x[\da-fA-F]+)',line)
        if m and m[1] in PARTY and int(m[2]) in RECIPIENT_STATUSES:active[m[1]][int(m[2]),m[4]]=clock(line)+float(m[3]);continue
        m = re.search(r'RemoveStatus: (\w+) loses status (\d+)',line)
        if m:
            for key in list(active[m[1]]):
                if key[0]==int(m[2]):del active[m[1]][key]
            continue
        m = re.search(r'Cast: (.+?) \((\d+)\) by (.+?) from',line)
        if m and m[3] not in PARTY:enemies[m[1]]=int(m[2])
        if i<first:continue
        m=re.search(r'\[EnemyAction\] Resolve: (.+?) at .* -- \d+ target\(s\): (.*)$',line)
        if not m:continue
        action=enemies.get(m[1],int(m[1]) if m[1].isdigit() else None)
        now=clock(line);targets=set(m[2].split(', '))
        if action is None:continue
        for role in sorted(targets & PARTY):
            candidates=ref_hits[action,role];
            if not candidates:continue
            # Pair by time instead of ordinal when practice starts midway or a helper packet is absent.
            target_time=now-zero; closest=min(candidates,key=lambda r:abs(r[0]-target_time));
            if abs(closest[0]-target_time)>1.5:continue
            candidates.remove(closest)
            native=sorted({k[0] for k,expires in active[role].items() if expires>now});hits.append(dict(action=action,role=role,at=round(target_time,3),referenceAt=closest[0],referenceStatuses=closest[1],nativeStatusReceipts=native,referenceRangedParty=bool(set(closest[1]) & RANGED_PARTY_BUFFS),nativeRangedParty=bool(set(native) & RANGED_PARTY_BUFFS),referenceActor=next(actor for actor,seat in REFERENCE_SEATS.items() if seat==role)))
    return hits

def clock(line):
    return sum(float(v)*m for v,m in zip(line.split()[0].split(':'),(3600,60,1)))

def audit(run, ref):
    d=OBS/run; lines=(d/'full-native.log').read_text(encoding='utf-8-sig').splitlines(); sample=json.loads((d/'summary.json').read_text(encoding='utf-8-sig'))
    starts=[i for i,l in enumerate(lines) if '[PartyPlanClock] phase=' in l]
    collected=[]
    for pos,first in enumerate(starts):
        phase,offset=re.search(r'phase=([\w.]+) log=([-\d.]+)',lines[first]).groups(); offset=float(offset); zero=clock(lines[first])-offset
        if phase not in ref:continue
        stop=starts[pos+1] if pos+1<len(starts) else len(lines)
        stop=next((i for i in range(first,stop) if "[Game] Kill:" in lines[i] and any("Kill: "+role+" died" in lines[i] for role in PARTY)),stop)
        pending=collections.defaultdict(collections.deque); actual=collections.defaultdict(list); last=offset
        for l in lines[first:stop]:
            m=re.search(r'\[EnemyAction\] Cast: (.+?) \((\d+)\) by (RegenHealer|ShieldHealer|MainTank|OffTank|MeleeDpsA|PhysRangedDps|CasterDps) from',l)
            if m:pending[m[1]].append((int(m[2]),m[3]));
            m=re.search(r'\[EnemyAction\] Resolve: (.+?) at .* -- (\d+) target\(s\): (.*)$',l)
            if m:
                last=max(last,clock(l)-zero)
                if pending[m[1]]:
                    a,role=pending[m[1]].popleft()
                    if a in ACTIONS: actual[a].append([round(clock(l)-zero,3),role,int(m[2])]);
        # A lethal resolution is often the last party action. Censor at the recorded death,
        # otherwise the half-open interval silently excludes its own last damage snapshot.
        if stop < len(lines) and '[Game] Kill:' in lines[stop]:
            last = max(last, clock(lines[stop]) - zero)
        # For the still-targetable knights stop at the corresponding retail defeat, even for late enrage runs.
        until=min(103.369,last) if phase=='P1' else last
        # Adjacent blocks of the same phase have authoritative game-clock offsets. Under load
        # the earlier wall-clock projection can pass the next block's start and double-count retail events.
        if pos+1 < len(starts):
            next_phase,next_offset = re.search(r'phase=([\w.]+) log=([-\d.]+)',lines[starts[pos+1]]).groups()
            if next_phase == phase and float(next_offset) > offset:
                until = min(until,float(next_offset))
        used={a:[r for r in rows if offset<=r[0]<until] for a,rows in actual.items()}
        expected=collections.defaultdict(list)
        for at,src,a,target in ref[phase]['casts']:
            if a in ACTIONS and offset<=at<until:expected[a].append([at,src,target])
        coverage=[hit for hit in observed_coverage(lines,first,stop,zero,ref[phase]) if offset <= hit["at"] < until]
        collected.append(dict(phase=phase,start=offset,end=round(until,3),reference=expected,nativeResolved=used,partyHitCoverage=coverage,healerHitCoverage=[hit for hit in coverage if hit["role"] in {"RegenHealer","ShieldHealer"}]))
    observed = {w['phase'] for w in collected}
    phase_inventory = {phase: {'observed': phase in observed,
                               'referenceGroupCastCount': {str(a): sum(1 for _,src,action,_ in data['casts'] if action == a and src in (7,97)) for a in (186,124,133)}}
                       for phase,data in ref.items()}
    return dict(run=run,phaseInventory=phase_inventory,plugin=sample['plugin'],logSha256=hashlib.sha256((d/'full-native.log').read_bytes()).hexdigest(),issues=sample['last']['issues'],windows=collected,coverageScope="Non-consumable recipient status application/expiry receipts for one-to-one time-matched hits on all eight seats, censored at the first party death. Unlike jobs are matched by seat. Native durations are rounded to 0.1s. This is not a barrier absorption or enemy-debuff ledger.")

if __name__=='__main__':
    reference=json.load(gzip.open(OBS/'healing-axis-TH9-full.json.gz','rt',encoding='utf8'));phases={k:v for fight in reference['reports'] for k,v in fight['phases'].items()}; rows=[audit(r,phases) for r in sys.argv[1:]]
    for row in rows:
        (OBS/row['run']/'reference-support-comparison.json').write_text(json.dumps(row,indent=2),encoding='utf8')
        for w in row['windows']:
            print(row['run'],w['phase'],w['start'],w['end'],[(a,len(w['nativeResolved'].get(a,[])),len(w['reference'].get(a,[]))) for a in (186,124,133)])
