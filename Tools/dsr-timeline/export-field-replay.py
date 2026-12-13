"""Extract P3 seat tracks and attributed boss HP losses from a completed native recording."""
import argparse
import hashlib
import json
import re
from datetime import datetime
from pathlib import Path


def wall(line):
    stamp = datetime.strptime(line[:12], '%H:%M:%S.%f')
    return stamp.hour * 3600 + stamp.minute * 60 + stamp.second + stamp.microsecond / 1e6


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def extract(directory):
    frames, log = directory / 'frames.jsonl', directory / 'full-native.log'
    stages = {'P3': 6449440, 'P6': 4535368, 'P7': 12178508}
    ids = {phase: set() for phase in stages}
    tracks = []
    roster = {}
    last_alive = first_dead = None
    with frames.open(encoding='utf-8-sig') as stream:
        for line in stream:
            frame = json.loads(line)
            if frame['invincible'] or frame['speed'] != 1:
                raise ValueError('Expected normal speed and mortality throughout the recording')
            party = {a['role']: a for a in frame['actors'] if a['role'] >= 0}
            for enemy in (a for a in frame['actors'] if a['role'] < 0):
                for phase, hp in stages.items():
                    if enemy['maxHp'] != hp:
                        continue
                    # The P7 actor in the earlier transition is a different incarnation.
                    ids[phase].add(int(enemy['id'].split(':')[1], 16))
                    if phase != 'P3':
                        continue
                    if len(party) != 8:
                        raise ValueError('Missing seat during the P3 track')
                    roster = {int(a['id'].split(':')[1], 16): a['classJob'] for a in party.values()}
                    t = frame['elapsed']
                    if enemy['hp'] > 0:
                        last_alive = t
                    elif first_dead is None:
                        first_dead = t
                    tracks.append([t, enemy['x'], enemy['z'], *[v for seat in range(4, 8) for v in (party[seat]['x'], party[seat]['z'])]])
    if not frame['dutyComplete'] or first_dead is None or last_alive is None or not 0 < first_dead-last_alive < 2:
        raise ValueError('Missing terminal duty or bounded P3 kill snapshot')
    clock = {}
    losses = {phase: {} for phase in stages}
    kills = {phase: {} for phase in stages}
    prior_hp = {}
    pending_lb = None
    legacy_lb = 0
    seen = set()
    phase = None
    with log.open(encoding='utf-8-sig') as stream:
        for line in stream:
            if m := re.search(r'\[PartyPlanClock\] phase=(\S+) log=([-\d.]+)', line):
                phase = m[1]
                clock.setdefault(phase, wall(line) - float(m[2]))
            if phase not in stages:
                continue
            if phase == 'P7' and (hit := re.search(r'\[LimitBreak\].+ hit (.+) for (\d+)\.', line)):
                pending_lb = int(hit[2])
                continue
            if '[Combat] {' in line:
                event = json.loads(line.split('[Combat] ', 1)[1]); target = event['TargetEntityId']
                if event['State'] != 'applied' or target not in ids[phase]:
                    continue
                before, after = event['HealthBefore'], event['HealthAfter']
                key = (phase, event['ExecutionId'], target, event['GlobalSequence'])
                if before <= after or key in seen:
                    continue
                seen.add(key)
                job = roster.get(event['SourceEntityId'], 0)
            elif m := re.search(r'\[FinalLimitBreak\].* source=([\dA-Fa-f]+) target=([\dA-Fa-f]+) before=(\d+) after=(\d+) damage=(\d+)', line):
                target = int(m[2], 16)
                if target not in ids[phase]:
                    continue
                before, after = int(m[3]), int(m[4]); job = roster.get(int(m[1], 16), 0)
                if before - after != int(m[5]):
                    raise ValueError('Inconsistent final LB')
            else:
                continue
            # Older clients logged only the LB amount. Independently match it to the gap
            # between two adjacent applied HP transactions on this exact boss.
            if pending_lb is not None:
                if prior_hp.get((phase, target), before) - before != pending_lb:
                    raise ValueError('Unconfirmed or overlapping legacy LB')
                legacy_lb += pending_lb
                pending_lb = None
            prior_hp[phase, target] = after
            losses[phase][job] = losses[phase].get(job, 0) + before-after
            if after == 0:
                kills[phase][target] = (wall(line) - clock[phase]) % 86400
    metrics = {}
    for phase, hp in stages.items():
        count = 2 if phase == 'P6' else 1
        if len(kills[phase]) != count:
            raise ValueError(f'{phase}: incomplete kill attribution {kills[phase]}')
        total, duration = sum(losses[phase].values()), max(kills[phase].values())
        lb = legacy_lb if phase == 'P7' else 0
        total += lb
        if total != count * hp:
            raise ValueError(f'{phase}: recorded {total} boss HP loss, expected {count * hp}')
        metrics[phase] = dict(damage=total, legacyLimitBreak=lb, seconds=round(duration, 3), dps=round(total/duration, 1), byJob=losses[phase])
    origin = (first_dead+last_alive)/2 - metrics['P3']['seconds']
    return dict(recording=directory.name, framesSha256=digest(frames), logSha256=digest(log), phases=list(clock),
                completeAt=frame['elapsed'], metrics=metrics, trackClockUncertainty=(first_dead-last_alive)/2,
                columns=['phaseSeconds','bossX','bossZ','d1X','d1Z','d2X','d2Z','d3X','d3Z','d4X','d4Z'],
                track=[[round(row[0]-origin, 4), *row[1:]] for row in tracks if row[0] <= first_dead])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('recording', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    result = extract(args.recording)
    args.output.write_text(json.dumps(result, separators=(',', ':')), encoding='utf-8')
    print(result['metrics'], len(result['track']), result['trackClockUncertainty'])
