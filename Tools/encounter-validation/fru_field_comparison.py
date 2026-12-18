"""Compare an Eden field pull with the pinned CN cohort at actual, living-party samples."""
import gzip
import hashlib
import json
import re
from collections import Counter, defaultdict, deque
from datetime import datetime, timedelta
from pathlib import Path
from statistics import median

REFERENCE = Path(__file__).with_name('reference') / 'fru-v1'
JOBS = {20: 'Monk', 21: 'Warrior', 33: 'Astrologian', 37: 'Gunbreaker', 40: 'Sage', 41: 'Viper',
        19: 'Paladin', 22: 'Dragoon', 24: 'WhiteMage', 28: 'Scholar', 30: 'Ninja',
        23: 'Bard', 25: 'BlackMage', 27: 'Summoner', 31: 'Machinist', 42: 'Pictomancer',
        32: 'DarkKnight', 34: 'Samurai', 35: 'RedMage', 38: 'Dancer', 39: 'Reaper'}
ROLES = ('MainTank', 'OffTank', 'RegenHealer', 'ShieldHealer', 'MeleeDpsA', 'MeleeDpsB', 'PhysRangedDps', 'CasterDps')
# These layouts identify the two joint originals and the final boss in the field log.
LATE_BOSSES = {(17833, 'A55C01'): 'Both', (17835, 'A55C02'): 'Both', (17839, 'A55C06'): 'Pandora'}
SPAWN = re.compile(r' BNpcBase (\d+) .*?LayoutId=0x([0-9A-F]+) .*?entity 0x([0-9A-Fa-f]+)')
LATE_PHASES = {'Both': (11943869, 2, 90000), 'Pandora': (48541857, 1, 180000)}
CAST = re.compile(r'\[EnemyAction\] Cast: .*? \((\d+)\) by (\w+) from')
PRESS = re.compile(r'Action pressed: (\d+) \(Action\).*?\(job=(\d+)\)')


RESOLVE = re.compile(r'\[EnemyAction\] Resolve: (.+?) at .*? -- (\d+) target\(s\):\s*(.*)$')
DEATH = re.compile(r'\[Game\] Kill: (\w+) died at .*? -- (.+?)(?: \(.*)?$')


PLAYER_INPUT_CHECK = re.compile(r'\[EdenPlayerInput\] action=(\d+) target=[0-9a-fA-F]+ status=(\d+) allowed=(True|False) range=(\d+)')


PARTY_HIT = re.compile(r'\[PartyHit\] seat=(\d+) job=(\d+) action=(\d+) target=([0-9A-F]+) damage=(\d+)')


def archive_lines(log):
    for path in log if isinstance(log, (list, tuple)) else [log]:
        with gzip.open(path, 'rt', encoding='utf-8-sig') as stream:
            yield from stream


def field_events(log, start, end, player_input_checks=None, initial_phase=None, party_hits=None):
    # Log lines have only local time of day. Pulls are shorter than one day.
    events, death, origins, entities, failures = [], None, {}, {}, []
    before_entry = {}
    completions = []
    recent_hits = deque()
    death_hits = []
    if log:
        from contextlib import closing
        with closing(archive_lines(log)) as stream:
            for line in stream:
                if not re.match(r'^\d\d:\d\d:\d\d\.\d{3} ', line):
                    continue
                stamp = datetime.combine(start.date(), datetime.strptime(line[:12], '%H:%M:%S.%f').time(), start.tzinfo)
                if stamp < start - timedelta(hours=12):
                    stamp += timedelta(days=1)
                elif stamp > start + timedelta(hours=12):
                    stamp -= timedelta(days=1)
                if stamp < start:
                    # A direct checkpoint spawns the original before announcing the run. Its first
                    # console sample can arrive several seconds later. Admit identifiers only.
                    if initial_phase in LATE_PHASES and start - stamp <= timedelta(seconds=5):
                        spawn = SPAWN.search(line) if ' BNpcBase ' in line else None
                        if spawn and LATE_BOSSES.get((int(spawn[1]), spawn[2])) == initial_phase:
                            before_entry[int(spawn[1])] = 'ACTOR:' + spawn[3].upper()
                        if line[13:].startswith('Starting '):
                            entities.clear()
                            if (line[13:].startswith('Starting Futures Rewritten ') and
                                    line.rstrip().endswith(f'({initial_phase} practice) (Local)')):
                                entities[initial_phase] = before_entry.copy()
                            before_entry.clear()
                    continue
                if stamp > end:
                    continue
                if party_hits is not None and '[PartyHit]' in line and (hit := PARTY_HIT.search(line)):
                    party_hits.append((stamp, int(hit[1]), int(hit[2]), int(hit[3]), 'ACTOR:' + hit[4], int(hit[5])))
                if line[13:].strip() in ('阶段练习完成。', '光暗未来绝境战通关！'):
                    completions.append(dict(time=stamp.isoformat(), message=line[13:].strip()))
                if death is None:
                    while recent_hits and (stamp - recent_hits[0][0]).total_seconds() > 2:
                        recent_hits.popleft()
                    if (release := RESOLVE.search(line.rstrip())) and int(release[2]) > 0:
                        recipients = [name.strip() for name in release[3].split(',')]
                        recent_hits.append((stamp, release[1], recipients, line.strip()))
                    if (kill := DEATH.search(line.rstrip())):
                        death = (stamp, line.strip())
                        death_hits = [dict(time=when.isoformat(), ability=name, recipients=recipients,
                                           includesFirstDeathSeat=kill[1] in recipients, logLine=text)
                                      for when, name, recipients, text in recent_hits if name == kill[2]]
                phase = None
                if ' BNpcBase 17823 ' in line and 'LayoutId=0xA55BF8 ' in line:
                    phase = 'Usurper'
                    origins.setdefault(phase, stamp)
                elif ' BNpcBase 17819 ' in line and 'LayoutId=0x0 ' in line:
                    phase = 'Fatebreaker'
                if phase and (entity := re.search(r'entity 0x([0-9A-Fa-f]+)', line)):
                    entities.setdefault(phase, {}).setdefault(0, 'ACTOR:' + entity[1].upper())
                spawned = SPAWN.search(line) if ' BNpcBase ' in line else None
                if spawned and (late := LATE_BOSSES.get((int(spawned[1]), spawned[2]))):
                    entities.setdefault(late, {}).setdefault(int(spawned[1]), 'ACTOR:' + spawned[3].upper())
                if '[ScenarioSession] Mechanic failed at ' in line:
                    failures.append(line.strip())
                if player_input_checks is not None and (check := PLAYER_INPUT_CHECK.search(line)):
                    player_input_checks.append((stamp, int(check[1]), int(check[2]), check[3] == 'True', int(check[4])))
                match = CAST.search(line)
                if match and match[2] in ROLES:
                    events.append((stamp, ROLES.index(match[2]), None, int(match[1])))
                elif (match := PRESS.search(line)):
                    events.append((stamp, None, int(match[2]), int(match[1])))
    return events, death, origins, entities, failures, death_hits, completions


def full_window_reference_median(windows):
    totals = None
    for window in windows:
        damage = {(row['report'], row['fight'], row['source']): row['damage'] for row in window}
        if totals is None:
            totals = damage
        else:
            totals = {key: total + damage[key] for key, total in totals.items() if key in damage}
    return median(totals.values()) if totals else None


def compare_pull(rows, observed, log):
    packed = (REFERENCE / 'cn-original-windows.json.gz').read_bytes()
    cohort = json.loads(gzip.decompress(packed))
    alternate_packed = (REFERENCE / 'alternate-cn-original-windows.json.gz').read_bytes()
    alternate = json.loads(gzip.decompress(alternate_packed))['phases']
    selection = (REFERENCE / cohort['source']).read_bytes()
    if hashlib.sha256(selection).hexdigest() != cohort['selectionSha256']:
        raise ValueError('CN cohort and job selection differ')
    jobs = json.loads(selection)['jobs']
    report = dict(cohortSha256=hashlib.sha256(packed).hexdigest(),
                  alternateCohortSha256=hashlib.sha256(alternate_packed).hexdigest(), phases={},
                  basis='Original HP loss and seat meter, through the last matched living-party sample. '
                        'Reference damage includes pets. Full-fight rDPS selects the cohort. '
                        'P2 offensive counts compare NPC starts or player presses with reference casts.')
    if not rows or not all(row.get('time') for row in rows):
        return dict(**report, unavailable='Missing field clock')
    clocks = [datetime.fromisoformat(r['time']) for r in rows]
    # The client rate-limits these samples. Count observed refusals and successful
    # presses separately so a rejected spender cannot be mistaken for a used one.
    input_checks, party_hits = [], []
    events, death, origins, entities, failures, death_hits, completions = field_events(
        log, clocks[0], clocks[-1], input_checks, (rows[0].get('meter') or {}).get('phase'), party_hits)
    rejected = {}
    for stamp, action, status, allowed, distance in input_checks:
        if not status and allowed and not distance:
            continue
        key = (action, status, allowed, distance)
        if key not in rejected:
            rejected[key] = dict(action=action, status=status, targetAllowed=allowed, rangeResult=distance,
                                 observations=0, first=stamp.isoformat(), last=stamp.isoformat())
        rejected[key]['observations'] += 1
        rejected[key]['last'] = stamp.isoformat()
    presses = Counter(action for _, role, job, action in events if role is None and job is not None)
    report['playerInputReview'] = dict(logAvailable=bool(log), rejected=[dict(row, observedPresses=presses[row['action']])
                                       for row in rejected.values()])
    report['completionAnnouncements'] = completions
    report['mechanicFailures'] = failures
    report['firstLoggedDeath'] = death[1] if death else None
    report['sameNamedHitListsWithinTwoSecondsBeforeFirstDeath'] = death_hits
    first_loss = next((wall for wall, row in zip(clocks, rows)
                       if any(a.get('alive') is False for a in [row.get('player') or {}, *(row.get('party') or [])])
                       or any('倒下了。' in msg for msg in row.get('issues') or [] if isinstance(msg, str))), None)
    if death and (first_loss is None or death[0] < first_loss):
        first_loss = death[0]
    for phase in observed:
        ref = cohort['phases'].get(phase)
        result = report['phases'][phase] = {}
        if not ref and phase in LATE_PHASES and alternate.get(phase):
            maximum, count, through = LATE_PHASES[phase]
            ref = dict(maxHp=maximum, count=count, throughMs=through, splitSeconds=[150] if phase == 'Pandora' else [], jobs={})
        if not ref:
            result['unavailable'] = 'No pinned same-phase purple cohort'
            continue
        samples = []
        origin = origins.get(phase)
        for wall, row in zip(clocks, rows):
            meter = row.get('meter') or {}
            if meter.get('phase') != phase:
                continue
            # Bound log counts at phase entry, including the first attack before the first meter sample.
            if origin is None:
                origin = wall - timedelta(seconds=meter.get('seconds', 0))
            actors = [row.get('player') or {}, *(row.get('party') or [])]
            originals = set(entities.get(phase, {}).values())
            count = ref.get('count', 1)
            if phase in LATE_PHASES and len(originals) != count:
                continue
            bosses = [b for b in (row.get('boss') or []) if b.get('maxHp') == ref['maxHp']
                      and (not originals or b.get('id', '').upper() in originals)]
            ledger = meter.get('rows') or []
            if len(bosses) != count or len({b.get('id') for b in bosses}) != count or not ledger:
                continue
            if any(type(b.get('hp')) is not int or not 0 <= b['hp'] <= ref['maxHp'] for b in bosses):
                continue
            hp = sum(b['hp'] for b in bosses)
            result['lastOriginalSample'] = dict(seconds=meter['seconds'], hp=hp)
            if count == 1:
                result['lastOriginalSample']['entity'] = bosses[0].get('id')
            else:
                result['lastOriginalSample']['targets'] = {b['id']: b['hp'] for b in bosses}
            if phase == 'Usurper':
                ceiling = (ref['maxHp'] - 1) // 5
                result['lastOriginalSample'].update(hpCeiling=ceiling, damageStillNeeded=max(0, hp-ceiling))
            if first_loss is not None and wall >= first_loss:
                continue
            if len(actors) != 8 or any(a.get('alive') is not True for a in actors):
                continue
            if any(type(s.get('damage')) is not int or s['damage'] < 0 for s in ledger):
                continue
            seats = [s for s in ledger if s.get('role') != 8]
            limit_break = [s for s in ledger if s.get('role') == 8]
            if limit_break and (phase != 'Pandora' or len(limit_break) != 1 or limit_break[0].get('job') != 0):
                continue
            if len(seats) != 8 or {s['role'] for s in seats} != set(range(8)):
                continue
            if sum(s['damage'] for s in ledger) != count * ref['maxHp'] - hp:
                continue
            # Outstanding hits can settle after a lethal release. Keep the last reconciled
            # eight-alive sample even when the reference window ended earlier.
            result['lastLivingOriginalSample'] = result['lastOriginalSample']
            if hp == 0 and 'firstZeroHpWithEightAlive' not in result:
                result['firstZeroHpWithEightAlive'] = dict(result['lastOriginalSample'], time=wall.isoformat())
            if 0 < meter['seconds'] < (ref['throughMs'] + 1) / 1000:
                samples.append((wall, meter['seconds'], {s['role']: s for s in seats}))
        if not samples:
            result['unavailable'] = 'No eight-seat original-HP-reconciled sample within reference coverage'
            continue
        cuts = []
        for split in ref['splitSeconds']:
            if samples[-1][1] > split:
                before = [s for s in samples if s[1] <= split]
                if before and (not cuts or before[-1] != cuts[-1]):
                    cuts.append(before[-1])
        cuts.append(samples[-1])
        result['windows'] = []
        prev_wall, prev_seconds, prev_seats = origin, 0, {}
        for wall, seconds, seats in cuts:
            counts = defaultdict(Counter)
            for stamp, role, player_job, action in events:
                if (stamp < prev_wall if not prev_seats else stamp <= prev_wall) or stamp > wall:
                    continue
                if role is None:
                    role = next((r for r,s in seats.items() if s['player'] and s['job'] == player_job), None)
                elif seats[role]['player']:
                    continue
                if role is not None:
                    counts[role][action] += 1
            window = dict(start=prev_seconds, end=seconds, seats=[])
            lower_ms = prev_seconds * 1000 if prev_seats else -1
            upper_ms = seconds * 1000
            result['windows'].append(window)
            for role, seat in sorted(seats.items()):
                job = JOBS.get(seat['job'])
                value = seat['damage'] - prev_seats.get(role, {}).get('damage', 0)
                record = dict(role=role, job=seat['job'], damage=value)
                window['seats'].append(record)
                hits = [(action, damage) for stamp, slot, hit_job, action, entity, damage in party_hits
                        if slot == role and hit_job == seat['job'] and entity in entities.get(phase, {}).values()
                        and (prev_wall < stamp or not prev_seats and stamp == prev_wall) and stamp <= wall]
                if hits:
                    hit_counts, by_action = Counter(), Counter()
                    for action, damage in hits:
                        hit_counts[action] += 1
                        by_action[action] += damage
                    record['confirmedHits'] = dict(hit_counts)
                    record['confirmedDamageByAction'] = dict(by_action)
                    record['unattributedMeterDamage'] = value - sum(by_action.values())
                actors = ref['jobs'].get(job) or alternate.get(phase, {}).get(job, [])
                if not actors:
                    record['unavailable'] = 'No qualified same-job reference'
                    continue
                references = []
                for actor in actors:
                    if 'throughMs' in actor and upper_ms > actor['throughMs']:
                        continue
                    item = dict(report=actor['code'], fight=actor['fight'], source=actor['sourceID'],
                                damage=sum(v for ms,v in actor['hits'] if lower_ms < ms <= upper_ms))
                    if 'sourceIDs' in actor:
                        item.update(sources=actor['sourceIDs'], percentile=actor['rankPercentReport'])
                        if 'targetIDs' in actor:
                            item['targets'] = actor['targetIDs']
                        else:
                            item['target'] = actor['targetID']
                    if 'gcd' in actor:
                        item['offensiveCasts'] = sum(lower_ms < ms <= upper_ms for ms in actor['gcd'])
                    references.append(item)
                if not references:
                    record['unavailable'] = 'Same-job reference ends before this living-party window'
                    continue
                expected = median(a['damage'] for a in references)
                record.update(reference=references, referenceMedian=expected, damageShortfall=expected-value)
                if phase in origins and job in jobs:
                    record['offensiveStarts'] = sum(counts[role][i] for i in jobs[job]['offensiveIDs'])
                    record['actionStarts'] = dict(counts[role])
            differences = [s for s in window['seats'] if 'damageShortfall' in s]
            if differences:
                worst = max(differences, key=lambda s: s['damageShortfall'])
                if worst['damageShortfall'] > 0:
                    window['largestMeasuredDeficit'] = dict(role=worst['role'], job=worst['job'], damage=worst['damageShortfall'])
            prev_wall, prev_seconds, prev_seats = wall, seconds, seats
        # Take each reference actor's total before the median. Per-window medians may come from different actors.
        summary = result['matchedTotal'] = dict(throughSeconds=prev_seconds, seats=[])
        for role, seat in sorted(prev_seats.items()):
            actor_windows = [w['seats'][role] for w in result['windows']]
            item = dict(role=role, job=seat['job'], damage=seat['damage'])
            summary['seats'].append(item)
            incomplete = next((part for part in actor_windows if 'reference' not in part), None)
            if incomplete is not None:
                item['unavailable'] = incomplete['unavailable']
                continue
            expected = full_window_reference_median(w['reference'] for w in actor_windows)
            if expected is None:
                item['unavailable'] = 'No single same-job reference covers all living-party windows'
                continue
            item.update(referenceMedian=expected, damageShortfall=expected-seat['damage'])
        if all('referenceMedian' in item for item in summary['seats']):
            expected = sum(item['referenceMedian'] for item in summary['seats'])
            total = sum(item['damage'] for item in summary['seats'])
            summary.update(partyDamage=total, sumOfJobMedians=expected,
                           fractionOfJobMedians=total/expected if expected else None)
    return report
