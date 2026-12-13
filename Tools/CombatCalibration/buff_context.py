"""Resolve dance/coda buff strengths from successful source casts, never damage fits."""
import bisect
import collections
import gzip
import json
from pathlib import Path
from run_known_rules import ROOT, OUT, sha, read

VARIABLE_IDS={1001821:'standard',1002105:'standard',1001822:'technical',1002964:'radiant',1002722:'radiant'}
DANCES={16191:('standard',2),16192:('standard',5),16193:('technical',1),
        16194:('technical',2),16195:('technical',3),16196:('technical',5)}
SONGS={114,116,3559}


def cast_strengths(events):
    """Unknown pre-pull codas stay unknown until a reset or all three are observed."""
    out=collections.defaultdict(list);songs=collections.defaultdict(set);known=set()
    for ref,e in sorted(events,key=lambda x:x[1]['timestamp']):
        src=e.get('sourceID');aid=e.get('abilityGameID');ts=e['timestamp']
        if e['type']=='death':
            dead=e.get('targetID');songs[dead].clear();known.discard(dead)
            continue
        if e['type']!='cast':continue
        if aid in SONGS:songs[src].add(aid)
        if aid in DANCES:
            kind,percent=DANCES[aid];out[(src,kind)].append([ts,percent,ref])
        elif aid==25785:
            percent=2*len(songs[src]) if src in known or len(songs[src])==3 else None
            if percent==0:percent=None
            out[(src,'radiant')].append([ts,percent,ref]);songs[src].clear();known.add(src)
    return out


def latest(records, timestamp):
    i=bisect.bisect_right([x[0] for x in records],timestamp)-1
    return records[i] if i>=0 else None


def build():
    root=ROOT/'Sources/Combat/FFLogs/PublicExports/cn-dsr-20241030-20261030'
    records={};receipts={};counts=collections.Counter()
    for folder in sorted(root.iterdir()):
        if not (folder/'manifest.json').exists():continue
        manifest=read(folder/'manifest.json')
        if manifest['selection'].get('partition_patch_label')!='7.5':continue
        events=[]
        for page in manifest['pages']:
            path=folder/page['file']
            if sha(path)!=page['sha256']:raise ValueError('Raw page hash mismatch')
            with gzip.open(path,'rt',encoding='utf-8') as file:
                data=json.load(file)['response']['data']['reportData']['report']['events']['data']
            for i,e in enumerate(data):
                if e['type'] in ('cast','death','applybuff','refreshbuff','removebuff'):
                    events.append((f"{folder.name}/{page['file']}#/response/data/reportData/report/events/data/{i}",e))
        casts=cast_strengths(events)
        for ref,e in events:
            sid=e.get('abilityGameID')
            if sid not in VARIABLE_IDS or e['type'] not in ('applybuff','refreshbuff','removebuff'):continue
            key='|'.join(map(str,(folder.name,e.get('targetID'),e.get('targetInstance'),sid,e.get('sourceID'))))
            hit=latest(casts.get((e.get('sourceID'),VARIABLE_IDS[sid]),[]),e['timestamp'])
            percent=hit[1] if hit and 0<=e['timestamp']-hit[0]<=3000 and e['type']!='removebuff' else None
            records.setdefault(key,[]).append([e['timestamp'],percent,ref,hit[2] if hit else None])
            counts['resolved' if percent is not None else 'unknown_or_removed']+=1
        receipts[str((folder/'manifest.json').relative_to(ROOT))]=sha(folder/'manifest.json')
    for values in records.values():values.sort(key=lambda x:x[0])
    result={'records':records,'raw_manifests':receipts,'counts':dict(counts),'tool_sha256':sha(Path(__file__)),
            'scope':'Successful source cast IDs and observed song-coda accumulation. Initial unknown codas and missing pre-pull dance casts are not inferred.'}
    (OUT/'buff-strength-context.json').write_text(json.dumps(result,separators=(',',':')),encoding='utf-8')
    print('Variable buff contexts:',dict(counts),flush=True)
    return result


class Context:
    def __init__(self, data):
        self.records=data['records']
        self.times={k:[x[0] for x in v] for k,v in self.records.items()}

    def resolve(self,row,side,sid,source):
        actor=int(row['source_id'] if side=='source' else row['target_id'])
        instance=row.get(side+'_instance') or None
        if instance is not None:instance=int(instance)
        key='|'.join(map(str,(row['report'],actor,instance,sid,source)))
        i=bisect.bisect_right(self.times.get(key,[]),int(row['timestamp']))-1
        if i<0:return None
        rec=self.records[key][i]
        # Aura membership comes from the actual event snapshot; cap age defensively.
        max_age=60000 if VARIABLE_IDS[sid]=='standard' else 20000
        return rec if int(row['timestamp'])-rec[0]<=max_age else None


if __name__=='__main__':build()
