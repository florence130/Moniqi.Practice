"""Resolve directly addressed C085 stops on the visible Eden movie routes for the local renderer."""
import argparse
import json
import struct
from pathlib import Path


def effect_stops(data):
    def i32(at): return struct.unpack_from('<i', data, at)[0]
    def u32(at): return struct.unpack_from('<I', data, at)[0]
    def i16(at): return struct.unpack_from('<h', data, at)[0]

    if data[:4] != b'CUTB' or u32(4) != len(data):
        raise ValueError('Invalid CUTB header')
    timelines = []
    for directory in range(12, 12 + 16*u32(8), 16):
        if data[directory:directory+4] != b'CTTL':
            continue
        start = directory + 8 + u32(directory+8)
        limit = start + u32(directory+12)
        if limit > len(data) or data[start:start+4] != b'TMLB' or start + u32(start+4) != limit:
            raise ValueError('Invalid timeline bounds')
        actors, tracks, effects, stops, roots = {}, {}, {}, [], set()
        entry = start + 12
        for _ in range(u32(start+8)):
            tag = data[entry:entry+4]
            length = u32(entry+4)
            if length < 8 or entry+length > limit:
                raise ValueError('Invalid timeline record')
            if tag in (b'TMAL', b'TMAC', b'TMTR'):
                field = entry + {b'TMAL':8,b'TMAC':20,b'TMTR':12}[tag]
                pointer, count = entry+8+i32(field), u32(field+4)
                if count and not start <= pointer <= limit-2*count:
                    raise ValueError('Invalid membership array')
                children = struct.unpack_from('<'+'h'*count, data, pointer) if count else ()
                if tag == b'TMAL': roots.update(children)
                elif tag == b'TMAC': actors[i16(entry+8)] = children
                else: tracks[i16(entry+8)] = children
            elif tag == b'C049':
                effects[u32(entry+16)] = (i16(entry+8), i16(entry+10))
            elif tag == b'C085':
                pointer, count = entry+8+i32(entry+20), u32(entry+24)
                if count and not start <= pointer <= limit-4*count:
                    raise ValueError('Invalid stop target array')
                for k in range(count):
                    stops.append((i16(entry+8), i16(entry+10), u32(pointer+4*k), u32(entry+28)))
            entry += length
        reachable = {cmd for actor in roots for track in actors[actor] for cmd in tracks[track]}
        resolved = {}
        for stop, frame, target, mode in stops:
            if stop not in reachable or target not in effects or mode != 1:
                continue
            command, begin = effects[target]
            if command in reachable and begin <= frame:
                key = str(command)
                resolved[key] = min(frame, resolved.get(key,frame))
        timelines.append(resolved)
    return timelines


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('cutscene', type=Path)
    parser.add_argument('stage', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    manifest = json.loads(args.stage.read_bytes())
    manifest['effectStops'] = effect_stops(args.cutscene.read_bytes())
    args.output.write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf8')
