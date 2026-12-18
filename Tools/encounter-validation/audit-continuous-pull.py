"""Evaluate one ordinary client pull. Exit 1 when evidence is missing or a check fails."""
import argparse
import gzip
import hashlib
import json
import math
import re
from pathlib import Path
from datetime import datetime

DUTIES = Path(__file__).with_name('continuous-duties.json')
PHASE_CHECKS = ('job_output', 'incoming_healing_mitigation', 'mechanics', 'arena_and_boss', 'music_and_sound', 'transition', 'frame_timing')
ENDING_CHECKS = ('original_boss_defeat', 'ending_playback')


def continuous_archives(logs, installed):
    if len(logs) == 1:
        return True
    previous = None
    for index, path in enumerate(logs):
        name = re.fullmatch(r'AnoMech-Debug-(\d{8}-\d{6})-([0-9A-Fa-f]{6})\.log\.gz', path.name)
        if not name or name[2].lower() != installed[:6]:
            return False
        with gzip.open(path, 'rb') as source:
            header = source.readline().decode('utf-8-sig').strip()
            match = re.fullmatch(r'# AnoMech build=([0-9a-fA-F]{16,64}) started=(.+)', header)
            if not match or not installed.startswith(match[1].lower()):
                return False
            try:
                start = datetime.strptime(match[2], '%Y-%m-%d %H:%M:%S')
                end = datetime.strptime(name[1], '%Y%m%d-%H%M%S')
            except ValueError:
                return False
            if end < start or previous and not 0 <= (start - previous).total_seconds() <= 1:
                return False
            # DiagnosticLog rotates at 10 MiB or on leave. A short intermediate file
            # means multiple sessions, even when both sessions used the same DLL.
            if index + 1 < len(logs) and source.seek(0, 2) < 10 * 1024 * 1024:
                return False
            previous = end
    return bool(logs)


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def load(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def audit(directory, duty, spec, review_path=None):
    def snapshot(name):
        path = directory / name
        if not path.exists():
            return {}
        result = load(path)
        return result.get('snapshot', result)

    ready = snapshot('ready.json')
    entry = snapshot('entry.json') or snapshot('../reloaded.json')
    returned = snapshot('return.json')
    before_exit = snapshot('before-runner-exit.json')
    installed = snapshot('../installed.json').get('sha256', '').lower()
    run = directory / 'run.jsonl'
    pull_digest = digest(run)
    rows = [json.loads(line) for line in run.read_text(encoding='utf-8-sig').splitlines() if line.strip()]
    observed = []
    seats_ok = True
    radius = spec.get('arenaRadius')
    boundary_issues = []
    health = {}
    previous = {}
    for row in rows:
        phase = (row.get('meter') or {}).get('phase')
        if phase not in spec['phases']:
            previous.clear()
            continue
        if not observed or observed[-1] != phase:
            observed.append(phase)
            previous.clear()
        player = row.get('player') or {}
        seats = [player, *(row.get('party') or [])]
        seats_ok &= (player.get('kind') == 'player' and len(seats) == 8 and
                     {s.get('role') for s in seats} == set(range(8)) and
                     all(s.get('alive') is True and s.get('hp', 0) > 0 for s in seats))
        for seat in seats:
            role, hp, maximum = seat.get('role'), seat.get('hp'), seat.get('maxHp')
            if type(role) is not int or type(hp) is not int or type(maximum) is not int or not 0 < hp <= maximum or seat.get('alive') is not True:
                previous.pop(role, None)
                continue
            if radius is not None:
                x, z = seat.get('x'), seat.get('z')
                valid = all(type(v) in (float, int) and math.isfinite(v) for v in (x, z))
                if not valid or math.hypot(x, z) >= radius:
                    boundary_issues.append(dict(phase=phase, elapsed=row.get('elapsed'), role=role, x=x, z=z))
            stats = health.setdefault(phase, {}).setdefault(role, dict(samples=0, belowMaximum=0, drops=0, rises=0))
            stats['samples'] += 1
            stats['belowMaximum'] += hp < maximum
            last = previous.get(role)
            if last and last[1] == maximum:
                stats['drops'] += hp < last[0]
                stats['rises'] += hp > last[0]
            previous[role] = hp, maximum
    balances = [seat for phase in health.values() for seat in phase.values()]
    active = [r for r in rows if r.get('state') in ('running', 'paused')]
    clock = [r.get('elapsed') for r in active]
    selection = snapshot('selection.json')
    snapshots = (entry, ready, before_exit, returned)
    runtime = entry.get('runtimeId')
    logs = sorted(directory.glob('*.log.gz'))
    matches = []
    for path in logs:
        with gzip.open(path, 'rt', encoding='utf-8-sig') as stream:
            header = re.fullmatch(r'# AnoMech build=([0-9a-fA-F]{16,64}) started=.+', stream.readline().strip())
            if header and installed.startswith(header[1].lower()):
                matches.append(path)
    deaths = {message for row in rows for message in (row.get('issues') or [])
              if isinstance(message, str) and '倒下了。' in message}
    faults = []
    for path in matches:
        with gzip.open(path, 'rt', encoding='utf-8-sig') as stream:
            for line in stream:
                if '[Game] Kill:' in line and ' died at ' in line:
                    deaths.add(line.strip())
                if ('Game.Tick threw:' in line or any(tag in line for tag in ('[EncounterShield]', '[PartyShield]', '[EdenVeil]')) or
                        '[FruParty]' in line and 'shield' in line.lower()):
                    faults.append(line.strip())
    settings = ('invincible', 'playerAiEnabled', 'speed')
    checks = {
        'installed_build_in_log': bool(re.fullmatch(r'[0-9a-f]{64}', installed) and len(matches) == len(logs) and continuous_archives(logs, installed)),
        'same_client': bool(runtime and all(s.get('runtimeId') == runtime for s in snapshots)),
        'ordinary_entry': bool(selection.get('duty') == duty and selection.get('start') == spec['entry'] and
                               selection.get('runtimeId') == runtime and ready.get('dutyId') == duty and
                               ready.get('state') == 'ready' and active and active[0].get('phase') == spec['entry']),
        'continuous_run': bool(active and all(r.get('runtimeId') == runtime and r.get('duty') == duty for r in active) and
                               all(type(t) in (float, int) and math.isfinite(t) and t >= 0 for t in clock) and
                               all(a <= b for a, b in zip(clock, clock[1:])) and
                               all(r.get('state') == 'running' for r in rows[:-1])),
        'unprotected_autoplay': bool(active and any(r.get('state') == 'running' for r in active) and
                                     all(r.get('invincible') is False and r.get('playerAiEnabled') is True and
                                         r.get('speed') == 1 for r in active)),
        'equipped_job_and_level': bool(selection.get('job') is not None and selection.get('level') == spec['level'] and
                                       ready.get('practiceJob', {}).get('effectiveLevel') == spec['level'] and
                                       ready.get('practiceJob', {}).get('effectiveJob') == selection['job']),
        'eight_alive_through_observed_phases': bool(observed and seats_ok and not deaths),
        'party_hp_moves': any(s['drops'] for s in balances) and any(s['rises'] for s in balances),
        'continuous_phases': observed == spec['phases'],
        'duty_completed': bool(active and rows[-1].get('complete') is True and
                               rows[-1].get('runtimeId') == runtime and rows[-1].get('duty') == duty),
        'natural_return': before_exit.get('state') == 'offline' and before_exit.get('dutyId') == '' and before_exit.get('loggedIn') is True,
        'entry_settings_restored': bool(entry.get('state') == returned.get('state') == 'offline' and
                                        returned.get('dutyId') == '' and returned.get('loggedIn') is True and
                                        all(k in entry and k in returned and entry[k] == returned[k] for k in settings) and
                                        all(entry.get('practiceJob', {}).get(k) is not None and
                                            entry['practiceJob'][k] == returned.get('practiceJob', {}).get(k) for k in ('effectiveJob', 'effectiveLevel')) and
                                        returned.get('practiceJob', {}).get('restorationPending') is False),
        'no_recorded_settlement_or_tick_faults': bool(matches and not faults),
    }
    if radius is not None:
        checks['living_seats_inside_arena'] = bool(health) and not boundary_issues
    review = load(review_path) if review_path else {}
    bound = bool(installed and review.get('pluginSha256') == installed and review.get('runSha256') == pull_digest and review.get('duty') == duty)
    evidence = review.get('evidence', {}) if bound else {}
    verified = set()
    if bound:
        for key, artifact in evidence.items():
            path = review_path.parent / artifact['path']
            if path.is_file() and path.stat().st_size and digest(path) == artifact['sha256']:
                verified.add(key)
    def reviewed(item):
        return (isinstance(item, dict) and item.get('outcome') == 'pass' and bool(str(item.get('observation') or '').strip()) and
                bool(item.get('reference')) and item.get('reference') in verified and
                bool(item.get('capture')) and item.get('capture') in verified and
                evidence[item['reference']]['sha256'] != evidence[item['capture']]['sha256'])
    missing = {}
    for phase, requirements in [(p, PHASE_CHECKS) for p in spec['phases']] + [('ending', ENDING_CHECKS)]:
        items = review.get('checks', {}).get(phase, {}) if bound else {}
        gaps = [name for name in requirements if not reviewed(items.get(name))]
        if gaps:
            missing[phase] = gaps
    comparison = {}
    if duty == "fru":
        from fru_field_comparison import compare_pull
        comparison["purpleComparison"] = compare_pull(rows, observed, matches if checks["installed_build_in_log"] else None)
    return dict(**comparison, logSha256={p.name: digest(p) for p in logs}, duty=duty, pluginSha256=installed, runSha256=pull_digest, observedPhases=observed,
                checks=checks, sampledHpByPhase=health, boundaryIssues=boundary_issues, reportedDeaths=sorted(deaths), faults=faults, missingReview=missing, accepted=all(checks.values()) and not missing)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=Path)
    parser.add_argument('--duty', required=True)
    parser.add_argument('--review', type=Path)
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    try:
        result = audit(args.directory, args.duty, load(DUTIES)[args.duty], args.review)
    except (OSError, EOFError, AttributeError, ValueError, KeyError, TypeError) as error:
        parser.exit(2, f'Invalid field evidence: {error}\n')
    text = json.dumps(result, ensure_ascii=False, indent=2)
    if args.output:
        args.output.write_text(text + '\n', encoding='utf-8')
    else:
        print(text)
    raise SystemExit(0 if result['accepted'] else 1)
