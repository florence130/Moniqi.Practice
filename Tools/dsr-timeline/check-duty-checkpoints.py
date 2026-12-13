"""Check original DSR90 run receipts and compare checkpoints from the same entry and seed."""
import argparse
from collections import Counter, defaultdict
import hashlib
import json
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[2]
CONTINUOUS = 'DragonsongP1KnightsScenario'
ROLES = {'MainTank', 'OffTank', 'RegenHealer', 'ShieldHealer', 'MeleeDpsA', 'MeleeDpsB', 'PhysRangedDps', 'CasterDps'}
PHASE = re.compile(r'\[PartyPlanClock\] phase=(\S+)')
LB_HIT = re.compile(r'\[RangedLimitBreak\] exec=(\S+) seq=(\d+) source=([\dA-F]+) target=([\dA-F]+) hp=(\d+)->0 applied=(\d+)')


PHASE_CHECKS = {
    'P1': ('P1 opening eight crit shields', 'P1 confirmed precast pull', 'P1 reached Pure of Heart'),
    'P1.5': ('P1.5 reached Thordan',),
    'P2': ('P2 confirmed precast pull', 'P2 eight medicines', 'P2 interlude eight crit shields', 'P2 reached P3'),
    'P3': ('P3 survived Final Chorus', 'P3 defeated Nidhogg'),
    'P4': ('P4 reached Haurchefant',),
    'P4.5': ('P4.5 saved Haurchefant under tank LB3',),
    'P5': ('P5 four Doom cleanses', 'P5 one physical ranged LB2 killed three meteors', 'P5 reached P6'),
    'P6': ('P6 survived four eight-person stacks and all four pools', 'P6 survived second Akh Afah in two groups of four',
           'P6 reached Touchdown after both final dives', 'P6 reached P7'),
    'P7': ('P7 survived opening Exaflares and Trinity', 'P7 survived the first six Gigaflares',
           'P7 reached third towers after both Gigaflare sets', 'P7 duty complete'),
}
SCH_WROTH = 'P6 Scholar summoned Seraph and delivered two Consolations'
SMN_P3 = 'P3 Summoner demi dealt damage to Nidhogg'


def read(path):
    return json.loads(path.read_bytes().decode('utf-8-sig'))


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def require(condition, message):
    if not condition:
        raise ValueError(message)


SEAT_NUMBERS = {role: i for i, role in enumerate(('MainTank', 'OffTank', 'RegenHealer', 'ShieldHealer',
                                                   'MeleeDpsA', 'MeleeDpsB', 'PhysRangedDps', 'CasterDps'))}


class SwordSacrifices:
    def __init__(self):
        self.wave = 0
        self.roles = set()
        self.valid = True

    def observe(self, phase, line):
        if phase != 'P7':
            return False
        marker = re.search(r'\[MornAfah\] wave=(\d+) occupants=(\d+/\d+/\d+)', line)
        if marker:
            self.valid &= (int(marker[1]) == self.wave + 1 and marker[2] == '1/1/1' and
                           len(self.roles) == 3 * self.wave and self.wave < 2)
            self.wave += 1
        death = re.search(r"\[Game\] Kill: (\w+) died .* \(soaked Morn Afah's Edge\)\s*$", line)
        if (self.valid and 0 < self.wave <= 2 and death and death[1] in SEAT_NUMBERS and
                death[1] not in self.roles and len(self.roles) < 3 * self.wave):
            self.roles.add(death[1])
            return True
        return False

    def matches(self, actors, party):
        return (self.valid and len(self.roles) == 3 * self.wave and
                all_original_seats_alive(actors, party, {SEAT_NUMBERS[role] for role in self.roles}))


def all_original_seats_alive(actors, party, sacrificed=frozenset()):
    members = [actor for actor in actors if actor['kind'] in ('player', 'bot')]
    return (len(members) == len(party) == 8 and {actor['role'] for actor in members} == set(range(8))
            and {int(actor['id'].split(':')[1], 16) for actor in members} == party.keys()
            and all((not actor['alive']) if actor['role'] in sacrificed else actor['alive'] and actor['hp'] > 0 for actor in members))


def critical_deployment(shields, party):
    group = [s for s in shields if s['StatusId'] == 297]
    donor = [s for s in shields if s['StatusId'] == 1918]
    return (len(group) == 8 and {s['TargetEntityId'] for s in group} == party.keys() and
               len({(s['OriginalBarrierExecution'], s['SourceEntityId'], s['RemainingHp'], s['Expiry']) for s in group}) == 1 and
               group[0]['RemainingHp'] > 0 and party.get(group[0]['SourceEntityId']) == 28 and len(donor) == 1 and
               donor[0]['TargetEntityId'] == donor[0]['SourceEntityId'] == group[0]['SourceEntityId'] and
               donor[0]['OriginalBarrierExecution'] == group[0]['OriginalBarrierExecution'])


def p3_kill_margin(defeated, resolved_alive, cast_seconds, saw_cast, last_pre_cast, first_zero):
    if not defeated or resolved_alive or first_zero is None or last_pre_cast is None or first_zero < last_pre_cast:
        return None
    if cast_seconds is None:
        # A kill before the original cast starts leaves its entire 10.70 s cast available.
        return None if saw_cast else 10.70
    if not saw_cast:
        return None
    # The two native frames bracket cast start and kill conservatively on the simulation clock.
    return cast_seconds - (first_zero - last_pre_cast)


class LatePhaseSurvival:
    def __init__(self):
        self.stacks = 0
        self.past_fourth_pool = False
        self.afah_casts = 0
        self.second_afah_groups = []
        self.past_second_afah = False
        self.dives = set()
        self.past_final_dives = False
        self.gigaflares = 0
        self.past_first_gigaflares = False
        self.past_second_gigaflares = False
        self.reached_third_towers = False

    def observe(self, phase, line):
        if phase not in ('P6', 'P7') or '[EnemyAction]' not in line:
            return
        if phase == 'P6' and self.afah_casts == 2 and '[EnemyAction] Resolve: 无尽轮回 ' in line:
            group = line.partition('-- 4 target(s): ')[2].strip().split(', ')
            self.second_afah_groups.append(set(group) if len(group) == 4 else set())
        action, _, targets = line.partition('-- 8 target(s): ')
        if targets and set(targets.strip().split(', ')) == ROLES:
            if phase == 'P6' and '[EnemyAction] Resolve: 死亡轮回 ' in action:
                self.stacks += 1
            if phase == 'P7' and '[EnemyAction] Resolve: 十亿核爆剑 ' in action:
                self.gigaflares += 1
        if '[EnemyAction] Cast:' not in action:
            return
        if phase == 'P6':
            if '(27969) by ' in action:
                self.afah_casts += 1
                self.past_fourth_pool |= self.stacks == 4 and self.afah_casts == 2
            if (self.past_fourth_pool and len(self.second_afah_groups) == 2 and
                    any(f'({wings}) by ' in action for wings in (27939, 27940, 27942, 27943))):
                first, second = self.second_afah_groups
                self.past_second_afah |= len(first) == len(second) == 4 and first | second == ROLES
            if self.past_fourth_pool:
                for action_id in (27966, 27967):
                    if f'({action_id}) by ' in action:
                        self.dives.add(action_id)
                if len(self.dives) == 2 and '(27968) by ' in action:
                    self.past_final_dives = True
        elif '(28062) by ' in action:
            self.past_first_gigaflares |= self.gigaflares >= 3
            self.past_second_gigaflares |= self.gigaflares >= 6
        elif self.past_second_gigaflares and '(28051) by ' in action:
            self.reached_third_towers = True


def meteor_kill_receipt(line, party, released, planned):
    match = LB_HIT.search(line)
    if not match:
        return None
    execution, sequence, caster, target, before, applied = match.groups()
    if (caster in released and party.get(int(caster, 16)) in (23, 31, 38) and target in planned
            and int(before) == int(applied) > 0):
        return (execution, sequence, caster), target
    return None


def demi_damage_on_nidhogg(hit, party, nidhogg):
    owner = hit['SourceEntityId']
    emitter = hit.get('NativeEmitterEntityId')
    if (hit['ActionId'] in (7428, 7449, 16519, 16518) and party.get(owner) == 27 and
            emitter and emitter not in party and hit['State'] == 'applied' and hit['TargetEntityId'] in nidhogg):
        return max(0, hit['HealthBefore'] - hit['HealthAfter'])
    return 0


def inspect_run(build, folder, expected_seed=2026, reliability=False):
    summary = read(folder / 'summary.json')
    last = summary['last']
    runtime = last['runtimeId']
    restore = ROOT / 'Builds/DpsOptimization20261117' / ('native-final-restored-' + folder.name) / 'final.json'
    final = read(restore)
    faults = [f"{m['job']}: {m['failure']}" for m in last['combat']['jobModels'] if m['faulted']]
    observed_fault = summary.get('error') == 'Job model fault' and bool(faults) and last['state'] == 'running'
    require(summary['plugin'] == build['plugin'] and summary['unchanged'] and (not summary.get('error') or observed_fault) and
            not summary.get('uncertain') and summary['cleanup']['state'] == final['state'] == 'offline' and
            runtime == summary['cleanup']['runtimeId'] == final['runtimeId'] and
            not final['busy'] and not final['practiceJob']['restorationPending'], f'{folder.name}: runtime or restoration mismatch')
    starts = []
    for path in sorted(folder.glob('*-request.json')):
        req = read(path)
        if req['args'][:1] == ['--start']:
            require(req['code'] == 0, 'Start command failed')
            starts.append(req['args'])
    require(len(starts) == 1 and starts[0][2:] == ['--duty', 'dragonsong', '--seed', str(expected_seed)], f'{folder.name}: expected one seed-{expected_seed} duty start')
    entry = starts[0][1]
    running = 0
    party = {}
    roster = {}
    nidhogg = set()
    last_pre_cast_frame = first_zero_frame = None
    saw_enrage_frame = False
    spear_defeated_with_ally = False
    progressed_after_chorus = False
    for line in (folder / 'frames.jsonl').open(encoding='utf8'):
        frame = json.loads(line)
        if frame['state'] != 'running':
            continue
        require(frame['runtimeId'] == runtime and frame['phaseId'] == entry and frame['speed'] == 1 and
                frame['playerAiEnabled'] and not frame['invincible'], 'Incompatible native control settings')
        running += 1
        actors = frame['actors']
        for actor in actors:
            entity = int(actor['id'].split(':')[1], 16)
            if actor['kind'] in ('bot', 'player'):
                seat = str(actor['role'])
                identity = (actor['kind'], actor['classJob'])
                require(roster.setdefault(seat, identity) == identity, 'Party job or player seat changed during the run')
                party[entity] = actor['classJob']
            if actor['name'] == '尼德霍格' and actor['maxHp'] == 6449440:
                nidhogg.add(entity)
                if actor['hp'] > 0 and actor.get('castActionId') == 29750:
                    saw_enrage_frame = True
                elif actor['hp'] > 0 and not saw_enrage_frame and 'castActionId' in actor:
                    last_pre_cast_frame = frame['elapsed']
                elif actor['hp'] == 0 and first_zero_frame is None and not frame['issues']:
                    first_zero_frame = frame['elapsed']
                if 0 < actor['hp'] < actor['maxHp'] * .90 and not frame['issues']:
                    progressed_after_chorus = True
        if not frame['issues'] and any(a['name'] == '战女神之枪' and a['hp'] == 0 for a in actors):
            spear_defeated_with_ally |= any(a['name'] == '奥尔什方' and a['alive'] and a['hp'] > 0 for a in actors)
    require(running > 0 and len(roster) == len(party) == 8, 'Incomplete native party evidence')
    phases = []
    phase = None
    precast = set()
    opening_spread = False
    donor_statuses = set()
    triple_at_chorus = False
    spread = False
    chorus = False
    ally_lb = False
    cleansed = set()
    planned = set()
    released = set()
    meteor_hits = defaultdict(set)
    medicine = set()
    hp = None
    enrage_cast_seconds = None
    enrage_resolved_alive = False
    fire_starts = fire_hits = smn_demi_damage = 0
    first_failure = None
    reached_akh_morn_stack = False
    reached_final_towers = False
    swords = SwordSacrifices()
    survival = LatePhaseSurvival()
    seraph = False
    consolations = 0
    pet_heals = defaultdict(set)
    log = folder / 'full-native.log'
    if reliability:
        with log.open(encoding='utf-8-sig') as stream:
            header = re.match(r'^# AnoMech build=([0-9a-fA-F]{16,64}) started=', stream.readline())
        require(header and build['plugin'].startswith(header[1].lower()), f'{folder.name}: loaded log build differs from scheduled build')
    for line in log.open(encoding='utf-8-sig'):
        death = re.search(r'\[Game\] Kill: (\w+) died', line)
        sacrifice = swords.observe(phase, line)
        if '[ScenarioSession] Mechanic failed' in line or (death and not sacrifice and death[1] in ROLES | {'Player', 'You'}):
            first_failure = line.strip()
            break
        if match := PHASE.search(line):
            phase = match[1]
            if not phases or phases[-1] != phase:
                phases.append(phase)
        survival.observe(phase, line)
        if phase == 'P6' and survival.afah_casts == 1:
            if '[EnemyAction] Cast:' in line and '(16545) by ShieldHealer ' in line:
                seraph = True
            if seraph and '[EnemyAction] Cast:' in line and '(16546) by ShieldHealer ' in line:
                consolations += 1
            if consolations and '[Combat] {' in line and '"ActionId":16547,' in line:
                effect = json.loads(line.split('[Combat] ')[1])
                if (effect['State'] == 'applied' and party.get(effect['SourceEntityId']) == 28 and
                        effect['TargetEntityId'] in party and effect['NominalAmount'] > 0):
                    pet_heals[effect['GlobalSequence']].add(effect['TargetEntityId'])
        if entry == CONTINUOUS and phase is None and '[OpeningDeployment] ' in line:
            opening_spread |= critical_deployment(json.loads(line.split('[OpeningDeployment] ')[1]), party)
        if match := re.search(r'\[OpeningPrecast\] (P[12]) pull at .*?caster confirmed=True', line):
            precast.add(match[1])
        if phase in ('P2', 'P3') and not chorus:
            if match := re.search(r'\[SimCharacter\] (?:AddStatus|RemoveStatus): ShieldHealer (gets|loses) status (297|1918|1457)\b', line):
                if match[1] == 'gets':
                    donor_statuses.add(match[2])
                else:
                    donor_statuses.discard(match[2])
        if phase == 'P2':
            if match := re.search(r'\[DsrMedicine\] (\w+) .*?phase=P2\b', line):
                medicine.add(match[1])
            if '[ThordanInterludeShield] ' in line:
                shields = json.loads(line.split('[ThordanInterludeShield] ')[1])
                spread |= critical_deployment(shields, party)
        elif phase == 'P3':
            if match := re.search(r'\[EnemyAction\] Cast: .*? \(29750\) by 尼德霍格 .*?castSeconds=(\d+(?:\.\d+)?)[.]', line):
                enrage_cast_seconds = float(match[1])
            if '[EnemyAction] Resolve: 绝命怒嚎 ' in line and hp != 0:
                enrage_resolved_alive = True
            if 'Resolve: 灭绝之诗 ' in line and '-- 8 target(s)' in line:
                chorus = True
                triple_at_chorus |= spread and donor_statuses == {'297','1918','1457'}
            fire_starts += '(3577) by CasterDps ' in line and '[EnemyAction] Cast:' in line
            if '[Combat] {' in line:
                hit = json.loads(line.split('[Combat] ')[1])
                if hit['State'] == 'applied' and hit['TargetEntityId'] in nidhogg and hit['HealthBefore'] > hit['HealthAfter']:
                    hp = hit['HealthAfter']
                    smn_demi_damage += demi_damage_on_nidhogg(hit, party, nidhogg)
                    fire_hits += hit['ActionId'] == 3577 and party.get(hit['SourceEntityId']) == 25
        elif phase == 'P4.5':
            # Rescue applies 2977 on the spear snapshot only when its registered ally has an active tank LB3.
            ally_lb |= 'SimEnemy gets status 2977 ' in line
        elif phase == 'P7' and '[EnemyAction] Cast:' in line and '(28051) by ' in line:
            reached_final_towers = True
        elif phase == 'P6' and '[EnemyAction] Resolve: 死亡轮回 ' in line and '-- 8 target(s)' in line:
            reached_akh_morn_stack = True
        elif phase == 'P5':
            if match := re.search(r'\[DragonsongMeteor\] Doom cleansed (\w+)', line):
                cleansed.add(match[1])
            if match := re.search(r'\[DragonsongMeteor\] 4239 .*?targets ([\dA-F,]+) damage=', line):
                planned.update(match[1].split(','))
            if match := re.search(r'\[DragonsongMeteor\] LB 4239 released by ([\dA-F]+)', line):
                released.add(match[1])
            receipt = meteor_kill_receipt(line, party, released, planned)
            if receipt:
                key, target = receipt
                meteor_hits[key].add(target)
    checks = {}
    margin = None
    if 'P1' in phases:
        checks['P1 opening eight crit shields'] = opening_spread
        checks['P1 confirmed precast pull'] = 'P1' in precast
        checks['P1 reached Pure of Heart'] = 'P1.5' in phases
    if 'P1.5' in phases:
        checks['P1.5 reached Thordan'] = 'P2' in phases
    if 'P2' in phases:
        checks['P2 confirmed precast pull'] = 'P2' in precast
        checks['P2 reached P3'] = 'P3' in phases
        checks['P2 eight medicines'] = len(medicine) == 8
    if 'P3' in phases:
        if 'P2' in phases:
            checks['P2 interlude eight crit shields'] = spread
        checks['P3 survived Final Chorus'] = chorus and (progressed_after_chorus or 'P4' in phases)
        if 'P2' in phases:
            checks['P3 survived Final Chorus with all three shields'] = triple_at_chorus and checks['P3 survived Final Chorus']
        if 27 in party.values():
            checks[SMN_P3] = smn_demi_damage > 0
        checks['P3 defeated Nidhogg'] = hp == 0 and 'P4' in phases
        margin = p3_kill_margin(checks['P3 defeated Nidhogg'], enrage_resolved_alive, enrage_cast_seconds,
                                saw_enrage_frame, last_pre_cast_frame, first_zero_frame)
        checks['P3 defeated Nidhogg with five seconds in reserve'] = margin is not None and margin >= 5
        checks['P3 reached enrage or defeated Nidhogg'] = checks['P3 defeated Nidhogg'] or (
            first_failure is not None and phase == 'P3' and 'Revenge of the Horde:' in first_failure)
    if 'P4' in phases:
        checks['P4 reached Haurchefant'] = 'P4.5' in phases
    if 'P4.5' in phases:
        checks['P4.5 saved Haurchefant under tank LB3'] = ally_lb and spear_defeated_with_ally and 'P5' in phases
    if 'P5' in phases:
        checks['P5 four Doom cleanses'] = len(cleansed & ROLES) == 4
        checks['P5 one physical ranged LB2 killed three meteors'] = any(len(targets) == 3 for targets in meteor_hits.values())
        if 23 in party.values():
            # Keep the original named check available to archived BRD controls and explicit CLI gates.
            checks['P5 one Bard LB2 killed three meteors'] = any(
                len(targets) == 3 and party.get(int(caster, 16)) == 23 for (_, _, caster), targets in meteor_hits.items())
        checks['P5 reached P6'] = 'P6' in phases
    if 'P6' in phases:
        checks['P6 reached first eight-person Akh Morn stack'] = reached_akh_morn_stack
        checks['P6 reached P7'] = 'P7' in phases
    if 'P7' in phases:
        checks['P7 survived opening Exaflares and Trinity'] = reached_final_towers
        checks['P7 duty complete'] = last['dutyComplete'] and not last['issues'] and first_failure is None
    if reliability and 'P7' in phases:
        checks['P7 duty complete'] &= swords.matches(last['actors'], party)
    if 'P6' in phases:
        checks['P6 survived second Akh Afah in two groups of four'] = survival.past_second_afah
        if roster['3'][1] == 28:
            checks[SCH_WROTH] = seraph and consolations >= 2 and len(pet_heals) >= 2
        checks['P6 survived four eight-person stacks and all four pools'] = survival.past_fourth_pool
        checks['P6 reached Touchdown after both final dives'] = survival.past_final_dives
    if 'P7' in phases:
        checks['P7 survived the first three Gigaflares'] = survival.past_first_gigaflares
        checks['P7 survived the first six Gigaflares'] = survival.past_second_gigaflares
        checks['P7 reached third towers after both Gigaflare sets'] = survival.reached_third_towers
    if entry == CONTINUOUS:
        checks['continuous clear'] = (phases == ['P1','P1.5','P2','P3','P4','P4.5','P5','P6','P7'] and
                                      checks.get('P7 duty complete', False) and not faults)
    return dict(run=folder.name, entry=entry, roster={key: list(value) for key, value in sorted(roster.items())},
                phases=phases, checks=checks, firstFailure=first_failure,
                firstIssue=next(iter(last['issues']), ', '.join(faults) or None), modelFaults=faults, p3PreFailureHP=hp, p3KillMarginLowerBoundSeconds=margin, fireIVStarts=fire_starts, fireIVHits=fire_hits, smnDemiDamage=smn_demi_damage,
                logSha256=digest(log), summarySha256=digest(folder / 'summary.json'),
                restorationSha256=digest(restore), runtime=runtime)


def checkpoint_counts(runs):
    counts = defaultdict(Counter)
    for run in runs:
        for gate, passed in run['checks'].items():
            counts[run['entry']][gate] += int(passed)
    return counts


def protected_checkpoints(runs):
    mandatory = {gate for gates in PHASE_CHECKS.values() for gate in gates}
    mandatory.update((SCH_WROTH, 'P3 survived Final Chorus with all three shields', 'continuous clear',
                      'P6 reached first eight-person Akh Morn stack', 'P7 survived the first three Gigaflares'))
    starts = Counter(run['entry'] for run in runs)
    return {(entry, gate) for entry, gates in checkpoint_counts(runs).items() for gate, passed in gates.items()
            if gate != 'P3 defeated Nidhogg with five seconds in reserve' and
            (passed == starts[entry] or gate in mandatory and passed > 0)}


def phase_counts(runs):
    return {phase: dict(starts=len(runs), reached=sum(phase in r['phases'] for r in runs),
                        unreached=sum(phase not in r['phases'] for r in runs),
                        passed=sum(phase in r['phases'] and bool(r['checks'].get(gates[-1])) for r in runs))
            for phase, gates in PHASE_CHECKS.items()}


def reliability_schedule(path, build, folders):
    batch = read(path)
    require(batch['plugin'] == build['plugin'], 'Reliability batch belongs to another build')
    planned = batch['runs']
    require(isinstance(planned, list) and len(planned) == len(folders) and
            [row['name'] for row in planned] == [folder.name for folder in folders] and
            len({folder.name for folder in folders}) == len(folders), 'Supply every planned pull in order')
    for row in planned:
        entry = row.get('entry', row.get('phase'))
        require(isinstance(entry, str) and bool(entry) and row.get('phase', entry) == entry,
                'Missing or conflicting entry in reliability batch')
        require(type(row['seed']) is int and 0 <= row['seed'] <= 2147483647,
                'Invalid seed in reliability batch')
        row['entry'] = entry
    return planned


def assess_reliability(runs, schedule):
    require(len(runs) == len(schedule) and all((run['run'], run['entry']) == (row['name'], row['entry'])
            for run, row in zip(runs, schedule)), 'Observed pulls differ from the scheduled runs')
    continuous = [(run, row['seed']) for run, row in zip(runs, schedule) if run['entry'] == CONTINUOUS]
    failures = [f"{run['run']}: {run['firstFailure'] or run['firstIssue'] or 'incomplete continuous duty'}"
                for run, _ in continuous if not run['checks']['continuous clear']]
    seeds = sorted({seed for _, seed in continuous})
    if len(seeds) < 2:
        failures.append('Continuous clears must be exercised on at least two distinct seeds')
    if len(continuous) == len(seeds):
        failures.append('Repeat a continuous pull with the same seed on the same frozen build')
    for run in runs:
        full = run['entry'] == CONTINUOUS
        cleared = run['checks'].get('P7 duty complete')
        if cleared:
            phases = PHASE_CHECKS if full else run['phases']
            gates = [gate for phase in phases for gate in PHASE_CHECKS[phase]]
            if 'P2' in phases:
                gates.append('P3 survived Final Chorus with all three shields')
            if 'P3' in phases and any(job == 27 for _, job in run.get('roster', {}).values()):
                gates.append(SMN_P3)
            if 'P6' in phases and run.get('roster', {}).get('3', [None, None])[1] == 28:
                gates.append(SCH_WROTH)
            failures.extend(f"{run['run']}: {gate}" for gate in gates if not run['checks'].get(gate))
        if not full:
            issue = run['firstFailure'] or run['firstIssue'] or run['modelFaults']
            if issue or not cleared:
                failures.append(f"{run['run']}: {issue or 'phase-entry run ended before duty completion'}")
    return dict(continuousStarts=len(continuous), continuousClears=sum(bool(run['checks']['continuous clear']) for run, _ in continuous),
                seeds=seeds, p3MarginsSeconds={run['run']: run['p3KillMarginLowerBoundSeconds'] for run, _ in continuous},
                failures=failures)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('candidate', type=Path)
    parser.add_argument('runs', nargs='+', type=Path)
    parser.add_argument('--baseline', type=Path)
    parser.add_argument('--require-check', action='append', default=[], metavar='ENTRY/CHECK',
                        help='Require every supplied run from this entry to pass this checkpoint.')
    parser.add_argument('--require-check-once', action='append', default=[], metavar='ENTRY/CHECK',
                        help='Require this checkpoint in at least one observation from this entry, including future baseline comparisons.')
    parser.add_argument('--require-runs', action='append', default=[], metavar='ENTRY/COUNT',
                        help='Require a minimum number of distinct restored observations from this entry.')
    parser.add_argument('--p3-enrage-max-hp', type=int, metavar='HP',
                        help='Require every continuous run to kill Nidhogg or leave at most HP at the original enrage.')
    parser.add_argument('--reliability-batch', type=Path, metavar='JSON',
                        help='Verify the frozen build and every scheduled entry and seed, requiring all continuous pulls to clear.')
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--seed', type=int, default=2026, help='Seed for diagnostic runs without a reliability schedule.')
    args = parser.parse_args()
    build = read(args.candidate / 'delivery-verification.json')
    for key in ('changes', 'tests'):
        counts = build[key]
        require(0 < int(counts['passed']) == int(counts['total']) and int(counts['failed']) == 0, 'Incomplete frozen regression')
    records = build['records']
    required_records = {'source-start.json', 'binary-start.json', 'changes-command.json', 'test-command.json',
                        'installed-regression/results/changes.trx', 'installed-regression/results/test.trx',
                        'installed-regression/assembly-start.json', 'installed-regression/assembly-end.json'}
    require(required_records <= records.keys(), 'Missing frozen regression receipts')
    require(build['plugin'] == build['files']['Moniqi.Practice.dll'] and build['relay'] == build['files']['AnoMech.Relay.dll'],
            'Frozen runtime identities disagree with delivered files')
    require(records['installed-regression/assembly-start.json'] == records['installed-regression/assembly-end.json'],
            'Regression assemblies changed during testing')
    for filename, sha in records.items():
        require(digest(args.candidate / filename) == sha, 'Changed frozen evidence: ' + filename)
    for filename, sha in build['files'].items():
        require(digest(args.candidate / 'delivery' / filename) == sha, 'Changed frozen delivery: ' + filename)
    schedule = reliability_schedule(args.reliability_batch, build, args.runs) if args.reliability_batch else None
    runs = [inspect_run(build, path, schedule[i]['seed'] if schedule else args.seed, reliability=bool(schedule)) for i, path in enumerate(args.runs)]
    require(len({r['logSha256'] for r in runs}) == len(runs), 'Duplicate native observation')
    trx = ET.parse(args.candidate / 'installed-regression/results/test.trx')
    classes = {test.attrib['id']: test.find('{*}TestMethod').attrib['className'] for test in trx.findall('.//{*}UnitTest')}
    cases = sorted(classes[test.attrib['testId']] + '.' + test.attrib['testName'] for test in trx.findall('.//{*}UnitTestResult')
                   if test.attrib['outcome'] == 'Passed')
    require(len(cases) == len(set(cases)) == int(build['tests']['passed']), 'Incomplete or duplicate selected test cases')
    regressions, missing, unmet = [], [], []
    entry_counts = Counter(r['entry'] for r in runs)
    required_counts = Counter()
    for request in args.require_runs:
        entry, separator, count = request.partition('/')
        require(entry and separator and count.isascii() and count.isdecimal() and int(count) > 0, 'Expected ENTRY/positive COUNT')
        required_counts[entry] = max(required_counts[entry], int(count))
    for request in args.require_check:
        entry, separator, gate = request.partition('/')
        require(separator and entry and gate, 'Expected ENTRY/CHECK')
        if entry not in entry_counts or not all(r['checks'].get(gate) for r in runs if r['entry'] == entry):
            unmet.append(request)
    required_once = set(args.require_check_once)
    hp_limit = args.p3_enrage_max_hp
    require(hp_limit is None or hp_limit >= 0, 'Maximum remaining HP must be nonnegative')
    if args.baseline:
        baseline = read(args.baseline)
        require(args.output.resolve() != args.baseline.resolve(), 'Output must differ from the comparison baseline')
        require(baseline['schema'] == 1, 'Incompatible baseline')
        require(not any(baseline[key] for key in ('regressed', 'missingCoverage', 'unmetRequirements')),
                'Cannot use a failed or incomplete comparison as baseline')
        required_once.update(baseline.get('requiredOnce', []))
        if baseline.get('p3EnrageMaxHP') is not None:
            hp_limit = baseline['p3EnrageMaxHP'] if hp_limit is None else min(hp_limit, baseline['p3EnrageMaxHP'])
        missing.extend(['test', case] for case in sorted(set(baseline['testCases']) - set(cases)))
        prior_counts = Counter(r['entry'] for r in baseline['runs'])
        required_counts |= prior_counts
        for run in runs:
            for prior in baseline['runs']:
                if run['entry'] == prior['entry']:
                    require(run['roster'] == prior['roster'], 'Different party composition or player seat for ' + run['entry'])
        protected = protected_checkpoints(baseline['runs'])
        for entry, gate in sorted(protected):
            matching = [r for r in runs if r['entry'] == entry]
            if not matching:
                continue
            for r in matching:
                if gate not in r['checks']:
                    missing.append([r['run'], gate])
                elif not r['checks'][gate]:
                    regressions.append([r['run'], gate])
    for request in sorted(required_once):
        entry, separator, gate = request.partition('/')
        require(separator and entry and gate, 'Expected ENTRY/CHECK')
        if not any(run['entry'] == entry and run['checks'].get(gate) for run in runs):
            unmet.append(f'{request}: no passing observation')
    for entry, required_count in sorted(required_counts.items()):
        if entry_counts[entry] < required_count:
            missing.append(['entry', entry, entry_counts[entry], required_count])
    if hp_limit is not None:
        if CONTINUOUS not in entry_counts:
            unmet.append(f'P3 remaining HP <= {hp_limit} requires a continuous P1 observation')
        for run in (item for item in runs if item['entry'] == CONTINUOUS):
            checks = run['checks']
            if checks.get('P3 defeated Nidhogg'):
                continue
            hp = run['p3PreFailureHP']
            if not checks.get('P3 reached enrage or defeated Nidhogg') or hp is None or hp > hp_limit:
                unmet.append(f"{run['run']}: require P3 kill or HP <= {hp_limit} at enrage (last observed HP={hp})")
    intermittent = [[entry, gate, passed, entry_counts[entry]]
                    for entry, gates in sorted(checkpoint_counts(runs).items())
                    for gate, passed in sorted(gates.items()) if 0 < passed < entry_counts[entry]]
    result = dict(schema=1, evaluationPolicy='stable-clear', checkerSha256=digest(Path(__file__)),
                  plugin=build['plugin'], relay=build['relay'], source=build['records']['source-start.json'],
                  selected=len(cases), testCases=cases, p3EnrageMaxHP=hp_limit, requiredOnce=sorted(required_once), baselineSha256=digest(args.baseline) if args.baseline else None,
                  phaseCountsByEntry={entry: phase_counts([r for r in runs if r['entry'] == entry]) for entry in entry_counts},
                  runs=runs, regressed=regressions, missingCoverage=missing, unmetRequirements=unmet, intermittentChecks=intermittent)
    if schedule:
        require(args.output.resolve() != args.reliability_batch.resolve(), 'Output must differ from the run schedule')
        result['reliability'] = assess_reliability(runs, schedule)
        result['reliability']['scheduleSha256'] = digest(args.reliability_batch)
        unmet.extend(result['reliability']['failures'])
        for folder in args.runs:
            # The observer writes its initial status receipt before entering the duty.
            initial_receipt = sorted(folder.glob('*-request.json'))[0]
            require(read(initial_receipt)['args'] == ['status'], 'Missing pre-entry status receipt')
            if args.reliability_batch.stat().st_mtime_ns >= initial_receipt.stat().st_mtime_ns:
                unmet.append(f'{folder.name}: schedule must precede the native run')
    result['verificationMode'] = 'reliability' if schedule else 'diagnostic'
    result['releaseAccepted'] = bool(schedule) and not (regressions or missing or unmet)
    args.output.write_text(json.dumps(result, indent=2, ensure_ascii=False) + '\n', encoding='utf8')
    print(json.dumps(dict(verificationMode=result['verificationMode'], releaseAccepted=result['releaseAccepted'], runs=[r['run'] for r in runs], regressed=regressions, missingCoverage=missing, unmetRequirements=unmet), ensure_ascii=False))
    return 1 if regressions or missing or unmet else 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (OSError, ValueError, KeyError) as error:
        sys.exit(f'Invalid checkpoint evidence: {error}')
