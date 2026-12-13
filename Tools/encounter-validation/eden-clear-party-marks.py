"""Resolve the fixed party camera marks on the CN Eden clear route."""
import argparse
import hashlib
import json
import math
from pathlib import Path
import struct


def party_marks(data):
    def read(fmt, offset):
        return struct.unpack_from('<' + fmt, data, offset)

    def uint(offset):
        return read('I', offset)[0]

    def ids(entry, field):
        displacement, count = read('iI', entry + field)
        return read('h' * count, entry + 8 + displacement)

    participants = {}
    timelines = []
    for directory in range(12, 12 + 16 * uint(8), 16):
        tag = data[directory:directory+4]
        start = directory + 8 + uint(directory + 8)
        if tag == b'CTTL':
            timelines.append(start)
        elif tag == b'CTAL':
            table = start + uint(start + 8)
            for i in range(uint(start + 12)):
                record = table + uint(table + 4*i)
                participants[uint(record+4)] = (uint(record+52), read('9f', record+12))

    def commands(timeline):
        entry = timeline + 12
        actors, tracks, items, roots = {}, {}, {}, set()
        for _ in range(uint(timeline+8)):
            tag = data[entry:entry+4]
            key = read('h', entry+8)[0]
            if tag == b'TMAL': roots.update(ids(entry, 8))
            elif tag == b'TMAC': actors[key] = (uint(entry+16), ids(entry,20))
            elif tag == b'TMTR': tracks[key] = ids(entry,12)
            elif tag.startswith(b'C'): items[key] = entry
            entry += uint(entry+4)
        for actor in roots:
            who, owned = actors[actor]
            for track in owned:
                for command in tracks[track]:
                    yield who, items[command]

    links = {}
    for who, pos in commands(timelines[0]):
        if data[pos:pos+4] != b'C156' or uint(pos+4) != 116 or uint(pos+100) != 0x200:
            continue
        if (read('6I',pos+24)[0:2] != (1,71) or read('3I',pos+36)!=(71,0xffffffff,71)):
            raise ValueError('Unrecognized party root binding')
        links[who] = (read('h',pos+10)[0],uint(pos+32),read('6f',pos+52))

    result = []
    for actor,(frame,marker,local) in sorted(links.items()):
        if participants[actor][0] not in (2,3): continue
        marker_frame, root, marker_local = links[marker]
        if any(local) or marker_frame != frame or participants[marker][0] or participants[root][0]:
            raise ValueError('Expected coincident party member and fixed marker')
        parent = participants[root][1]
        x,y,z = marker_local[:3]
        for axis,angle in enumerate(parent[3:6]):
            c,s=math.cos(angle),math.sin(angle)
            if axis==0: y,z=c*y-s*z,s*y+c*z
            if axis==1: x,z=c*x+s*z,-s*x+c*z
            if axis==2: x,y=c*x-s*y,s*x+c*y
        resolved = tuple(p+v for p,v in zip(parent[:3],(x,y,z)))
        if math.dist(resolved, participants[marker][1][:3])>.005:
            raise ValueError('Absolute and attached party markers disagree')
        for index in (0,2,1):
            for owner,pos in commands(timelines[index]):
                if owner in (marker,root) and data[pos:pos+4] in (b'C018',b'C156') and (index or read('h',pos+10)[0]>frame):
                    raise ValueError('Moving marks need time-dependent placement')
        result.append(dict(frame=frame,participant=actor,marker=marker))
    if len(result)!=8 or len({r['marker'] for r in result})!=8:
        raise ValueError('Expected eight distinct party marks')
    return result


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    for field in ('cutscene','catalog','stage','output'): parser.add_argument(field,type=Path)
    args=parser.parse_args()
    data=args.cutscene.read_bytes()
    catalog=json.loads(args.catalog.read_bytes())
    scene=next(s for d in catalog['duties'] if d['duty']==1006 for s in d['scenes'] if s['row']==3560)
    if hashlib.sha256(data).hexdigest()!=scene['sha256'].lower(): raise ValueError('Ending and cue catalog disagree')
    stage=json.loads(args.stage.read_bytes()); stage['partyMarks']=party_marks(data)
    args.output.write_text(json.dumps(stage,indent=2)+'\n',encoding='utf8')
