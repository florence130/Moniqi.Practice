"""Compare enemy casts in phase-local time. Input rows use phase, actor, ability, type and t (pull seconds)."""
import argparse
from bisect import bisect_right
import csv
from collections import Counter, defaultdict
from dataclasses import dataclass
from difflib import SequenceMatcher
import gzip
import json
import math
from pathlib import Path


@dataclass(frozen=True)
class Cast:
    time: float
    ability: int


def simulation_casts(path, phase_starts):
    # A headless SimTimeline uses encounter-local entity IDs. Only a recorded BNpcBase
    # spawn establishes a template identity. Players and simulated party members are excluded.
    if not phase_starts or phase_starts[0][0] != 0:
        raise ValueError('A CSV capture requires its observed phase at time zero')
    starts = [t for t, _ in phase_starts]
    phases = [p for _, p in phase_starts]
    if starts != sorted(set(starts)) or any(not math.isfinite(t) for t in starts):
        raise ValueError('Phase starts must be finite and strictly increasing')
    templates = {}
    with path.open(encoding='utf-8-sig', newline='') as stream:
        for row in csv.DictReader(stream):
            kind, entity = row['kind'], row['actor']
            if kind == 'spawn' and row['name'] == 'BNpcBase':
                templates[entity] = int(row['id'])
            elif kind == 'spawn_doppel':
                templates.pop(entity, None)
            elif kind in ('cast', 'ability') and entity in templates:
                t = float(row['t'])
                yield dict(t=t, phase=phases[bisect_right(starts, t) - 1], actor=templates[entity],
                           type='begincast' if kind == 'cast' else 'cast', ability=int(row['id']))


def read_tracks(path, actors=None, phase_starts=None, phases=None):
    if path.suffix.lower() == '.csv':
        rows = simulation_casts(path, phase_starts)
    else:
        raw = path.read_bytes()
        rows = json.loads(gzip.decompress(raw) if path.suffix == '.gz' else raw)
    tracks = defaultdict(list)
    for row in rows:
        if actors is not None and int(row['actor']) not in actors:
            continue
        if phases is not None and int(row['phase']) not in phases:
            continue
        kind = row['type']
        if kind not in ('cast', 'begincast'):
            continue
        stamp = float(row['t'])
        if not math.isfinite(stamp) or stamp < 0:
            raise ValueError(f'Invalid encounter time in {path}')
        tracks[int(row['phase']), int(row['actor']), kind].append(Cast(stamp, int(row['ability'])))
    for casts in tracks.values():
        casts.sort(key=lambda cast: cast.time)
    return tracks


def compare(reference, candidate, tolerance):
    result = []
    for (phase, actor, kind) in sorted(reference.keys() | candidate.keys()):
        key = phase, actor, kind
        left, right = reference.get(key, []), candidate.get(key, [])
        align = SequenceMatcher(None, [x.ability for x in left], [x.ability for x in right], autojunk=False)
        missed, extra, shifted = [], [], []
        anchor = None
        for tag, a, b, c, d in align.get_opcodes():
            if tag != 'equal':
                missed.extend(x.ability for x in left[a:b])
                extra.extend(x.ability for x in right[c:d])
                continue
            for expected, observed in zip(left[a:b], right[c:d]):
                offset = observed.time - expected.time
                if anchor is None:
                    anchor = offset
                delta = offset - anchor
                if abs(delta) > tolerance:
                    shifted.append(dict(ability=expected.ability, reference=expected.time, candidate=observed.time,
                                        deltaFromFirstMatch=round(delta, 3)))
        result.append(dict(phase=phase, actor=actor, type=kind, referenceEvents=len(left), candidateEvents=len(right),
                           matched=len(left)-len(missed), firstMatchOffset=None if anchor is None else round(anchor, 3),
                           missing=dict(Counter(missed)), additional=dict(Counter(extra)), timingDifferences=shifted))
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('reference', type=Path)
    parser.add_argument('candidate', type=Path)
    parser.add_argument('--seconds', type=float, default=1.0, help='Local drift to list after aligning the first match per track')
    parser.add_argument('--actor', type=int, action='append', help='Match a stable enemy template ID. Repeat for multiple templates.')
    parser.add_argument('--output', type=Path)
    parser.add_argument('--phase-start', action='append', default=[], metavar='PHASE=SECONDS',
                        help='Observed candidate SimTimeline phase start in its own clock, e.g. 5=0 for an isolated P5 scenario')
    parser.add_argument('--phase', type=int, action='append', help='Restrict both inputs to the listed phase(s)')
    args = parser.parse_args()
    if not math.isfinite(args.seconds) or args.seconds < 0:
        parser.error('seconds must be finite and nonnegative')
    actors = set(args.actor) if args.actor else None
    try:
        starts = [(float(t), int(p)) for p, t in (item.split('=') for item in args.phase_start)]
        reference = read_tracks(args.reference, actors, phases=args.phase)
        candidate = read_tracks(args.candidate, actors, starts, args.phase)
        if not reference:
            raise ValueError('No reference casts match the selection')
        tracks = compare(reference, candidate, args.seconds)
    except (ValueError, KeyError) as error:
        parser.error(str(error))
    text = json.dumps(dict(toleranceSeconds=args.seconds, actors=args.actor, tracks=tracks), indent=2)
    if args.output:
        args.output.write_text(text + '\n', encoding='utf8')
    else:
        print(text)


if __name__ == '__main__':
    main()
