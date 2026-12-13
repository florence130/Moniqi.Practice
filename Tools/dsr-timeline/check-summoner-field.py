"""Check a DSR90 SMN field pull against its native input, owned demi and boss HP receipts."""
import argparse
from collections import Counter
from datetime import datetime, timedelta
import hashlib
import json
from pathlib import Path
import re
from uuid import UUID


RULES = {10: (1930, 7427, {7428, 7449}), 14: (2620, 25831, {16519, 16518})}


PRIMALS = {30: (3122, 25838, {25852}), 31: (3124, 25839, {25853}), 32: (3123, 25840, {25854})}
PRIMAL_RESOURCES = {30: 'SUMMON_IFRIT_II', 31: 'SUMMON_TITAN_II', 32: 'SUMMON_GARUDA_II'}
PRIMAL_HELPERS = {25838: 25852, 25839: 25853, 25840: 25854}
PLAYER_ROTATION = {25820: 'astralImpulse', 16514: 'fountainOfFire', 25835: 'crimsonCyclone',
                   25885: 'crimsonStrike', 25836: 'mountainBuster', 25837: 'slipstream'}
ENKINDLES = {7429: (7427, 7449), 16516: (25831, 16518)}
SUMMON_PRESS = re.compile(r'\[LocalPlayerInputHooks\] Action pressed: (\d+) \(Action\).*\(job=27\)')


def registered_helpers(sample, player):
    model = sample['CombatSettlement']['JobModels']['Player']
    if model['playerModelJob'] != 27 or sample['Player']['EntityId'] != player:
        return set()
    inputs = {(row['Sequence'], row['Action']) for row in model['Inputs']}
    owned = sample['PetCommandContext']
    lookup = owned['LookupPet'] or {}
    found = set()
    for summon in model['Summons']:
        row = summon['PetRow']
        rule = RULES.get(row) or PRIMALS.get(row)
        if not rule or summon['State'] != 'ready' or summon['Resource'] != PRIMAL_RESOURCES.get(row, 'ACTIVE_DEMI'):
            continue
        model_id, action, helpers = rule
        pawn = (summon['Pawn'] or {}).get('EntityId')
        if not pawn or pawn == player or summon['ModelCharaId'] != model_id or (summon['Sequence'], action) not in inputs:
            continue
        if not owned['LocalPlayer'] or owned['OwnerEntityId'] != player:
            continue
        expected = dict(OwnerEntityId=player, EntityId=pawn, ModelCharaId=model_id, SubKind=2)
        listed = (lookup == expected)
        if not listed and lookup.get('ModelCharaId') == 411 and lookup.get('OwnerEntityId') == player and lookup.get('SubKind') == 2 and owned.get('BuddyPetRow') == 23 and owned.get('BuddyEntityId') == lookup.get('EntityId') and lookup.get('EntityId') not in (None, 0, 0xe0000000, pawn):
            listed = any(a.get('EntityId') == pawn and a.get('ModelReady') and a.get('NativePetIdentity') == expected
                         for a in (sample.get('OwnedActors') or {}).get('Actors', []))
        if listed:
            found.update((pawn, action, helper) for helper in helpers)
    return found


def demi_button_observations(sample, registered):
    settlement = sample['CombatSettlement']
    probe = settlement.get('PlayerInputProbe') or {}
    actions = {a['ActionId']: a for a in probe.get('SummonerActions') or []}
    rows = {spell: pet for pet, (_, spell, _) in RULES.items()}
    pet_context = sample['PetCommandContext']
    lookup = pet_context.get('LookupPet') or {}
    for pawn, spell in sorted({(pawn, spell) for pawn, spell, _ in registered if spell in rows}):
        # Only compare the observed native buttons for the actual active, owner-verified demi.
        row = rows[spell]
        for action in ((25820, 7429) if row == 10 else (16514, 16516)):
            if action in actions:
                a = actions[action]
                yield (row, action, a.get('Ready'), a.get('Status'), a.get('Range'), a.get('CanTarget'),
                       actions.get(3579, {}).get('Adjusted'), pet_context.get('BuddyPetRow'),
                       lookup.get('EntityId') == pawn if lookup.get('EntityId') is not None else None)


def numeric_demi_damage(hit):
    delta = hit['HealthBefore'] - hit['HealthAfter']
    steps = hit.get('CalculationSteps') or {}
    if (hit['State'] == 'applied' and hit.get('FormulaRevision') == 'cn-smn-pet-caster-reference-v1'
            and steps.get('smnCasterReference') == 1 and delta > 0 and delta == hit.get('AppliedDelta')):
        return delta
    return 0


def primal_hit_damage(action, inputs, hit, player, emitters):
    if ((action, hit['TargetEntityId']) in inputs and PRIMAL_HELPERS.get(action) == hit['ActionId']
            and hit['SourceEntityId'] == player and (hit['NativeEmitterEntityId'], action, hit['ActionId']) in emitters):
        return numeric_demi_damage(hit)
    return 0


def personal_hit_damage(hit, player, targets, inputs):
    delta = hit['HealthBefore'] - hit['HealthAfter']
    if (hit['ActionId'] in PLAYER_ROTATION and (hit['ActionId'], hit['TargetEntityId']) in inputs
            and hit['TargetEntityId'] in targets and hit['SourceEntityId'] == hit['NativeEmitterEntityId'] == player
            and hit['State'] == 'applied' and delta > 0 and hit['AppliedDelta'] == delta):
        return delta
    return 0


def verify(run, payloads):
    def read(name):
        return json.loads((run / name).read_bytes())
    roster, identity, result = read('requested-roster.json'), read('identity.json'), read('assessment.json')
    if (roster['playerJob'] != 27 or roster['plugin'] != identity['installedPlugin'] or result['plugin'] != roster['plugin']
            or roster['runtime'] != identity['runtime'] or not identity['playerAi'] or identity['speed'] != 1 or identity['invincible']):
        raise ValueError('Expected a matching normal-speed SMN player field recording')
    phase = result.get('p3') or result.get('atFirstPhaseIssue', {}).get('P3')
    if not phase:
        raise ValueError('Missing P3 settlement')
    targets = {int(value, 16) for value in phase['targets']}
    players, times = set(), []
    with (run / 'frames.jsonl').open(encoding='utf8') as frames:
        for line in frames:
            frame = json.loads(line)
            if frame['damageMeter']['phase'] == 'P3':
                players.update(int(actor['id'].split(':')[-1], 16) for actor in frame['actors'] if actor['kind'] == 'player' and actor['classJob'] == 27)
                times.append(datetime.fromisoformat(frame['time']))
    player, = players
    observed = set()
    button_states = Counter()
    seen_observations = set()
    player_inputs = set()
    for line in (run / 'observe-nonces.jsonl').read_text(encoding='utf8').splitlines():
        observation = json.loads(line)
        if not times[0] <= datetime.fromisoformat(observation['utc']) <= times[-1]:
            continue
        nonce = UUID(observation['nonce']).hex
        if nonce in seen_observations:
            continue
        seen_observations.add(nonce)
        payload, = payloads.glob(nonce + '-*.utf8')
        raw = payload.read_bytes()
        if hashlib.sha256(raw).hexdigest() != payload.stem.split('-')[-1].lower():
            raise ValueError('Observation digest mismatch')
        sample = json.loads(raw)
        registered = registered_helpers(sample, player)
        observed.update(registered)
        button_states.update(demi_button_observations(sample, registered))
        model = sample['CombatSettlement']['JobModels']['Player']
        if sample['Player']['EntityId'] == player and model['playerModelJob'] == 27:
            player_inputs.update((row['Action'], row['Target']) for row in model['Inputs'])
    log = run / ('full-native.log' if (run / 'full-native.log').is_file() else 'native.log')
    with log.open('rb') as stream:
        if hashlib.file_digest(stream, 'sha256').hexdigest() != result['logSha256']:
            raise ValueError('Native log digest mismatch')
    helpers_after_press = {action: helpers for _, action, helpers in RULES.values()}
    presses, damage = Counter(), Counter()
    last_summon = None
    last_primal = None
    enkindle = None
    player_hits, player_damage, command_damage = Counter(), Counter(), Counter()
    primal_damage = Counter()
    entries = [json.loads(l) for l in (run / 'commands.jsonl').read_bytes().splitlines()]
    entered = next(datetime.fromisoformat(c['time']).astimezone().replace(tzinfo=None) for c in entries if c['args'][0] == '--enter' and c['ok'])
    with log.open(encoding='utf-8-sig') as lines:
        header = re.search(r'build=([0-9A-Fa-f]+) started=([\d-]+) ', next(lines))
        if not header or not identity['installedPlugin'].startswith(header[1].lower()):
            raise ValueError('Unexpected native log header')
        day = datetime.fromisoformat(header[2]).date()
        previous = None
        current = None
        for line in lines:
            if not re.match(r'^\d\d:\d\d:\d\d\.\d{3} ', line):
                continue
            now = datetime.strptime(line[:12], '%H:%M:%S.%f').time()
            if previous and previous.hour > 18 and now.hour < 6:
                day += timedelta(days=1)
            previous = now
            if datetime.combine(day, now) < entered:
                continue
            if match := re.search(r'\[PartyPlanClock\] phase=(P[\d.]+)', line):
                if current == 'P3' and match[1] != current:
                    break
                current = match[1]
            if current != 'P3':
                continue
            if '[ScenarioSession] Mechanic failed' in line:
                break
            if match := SUMMON_PRESS.search(line):
                action = int(match[1])
                if action in ENKINDLES and last_summon == ENKINDLES[action][0]:
                    enkindle = action
                    presses[action] += 1
                if action in PLAYER_ROTATION:
                    presses[action] += 1
                if action in PRIMAL_HELPERS:
                    enkindle = None
                    last_primal = action
                    presses[action] += 1
                elif action in helpers_after_press:
                    enkindle = None
                    last_summon = action
                    last_primal = None
                    presses[action] += 1
            if '[Combat] {' in line:
                hit = json.loads(line.partition('[Combat] ')[2])
                key = hit['ActionId']
                if presses[key] and (amount := personal_hit_damage(hit, player, targets, player_inputs)):
                    player_hits[key] += 1
                    player_damage[key] += amount
                if (enkindle and key == ENKINDLES[enkindle][1] and hit['TargetEntityId'] in targets
                        and hit['SourceEntityId'] == player and (enkindle, hit['TargetEntityId']) in player_inputs
                        and (hit['NativeEmitterEntityId'], last_summon, key) in observed):
                    command_damage[enkindle] += numeric_demi_damage(hit)
                if last_primal and hit['TargetEntityId'] in targets:
                    primal_damage[last_primal] += primal_hit_damage(last_primal, player_inputs, hit, player, observed)
                if (last_summon and hit['ActionId'] in helpers_after_press[last_summon] and hit['State'] == 'applied'
                        and hit['SourceEntityId'] == player and hit['TargetEntityId'] in targets):
                    damage[hit.get('NativeEmitterEntityId'), hit['ActionId']] += numeric_demi_damage(hit)
    totals = Counter({action: 0 for _, action, _ in RULES.values()})
    for pawn, action, helper in observed:
        if action in helpers_after_press and presses[action]:
            totals[action] += damage[pawn, helper]
    checks = {'bahamutDamagedNidhogg': totals[7427] > 0, 'phoenixDamagedNidhogg': totals[25831] > 0,
              'allThreePrimalsDamagedNidhogg': all(primal_damage[action] > 0 for action in PRIMAL_HELPERS),
              'p3Killed': phase['remainingHp'] == 0 and 'P4' in result['phases']}
    checks.update({name: player_hits[action] > 0 for action, name in PLAYER_ROTATION.items()})
    checks.update(bahamutEnkindle=command_damage[7429] > 0, phoenixEnkindle=command_damage[16516] > 0)
    columns = ('petRow', 'action', 'modelReady', 'nativeStatus', 'rangeResult', 'canTarget', 'ruinIIIAdjusted',
               'buddyPetRow', 'lookupMatchesDemi')
    return dict(nativeDemiButtonSamples=[dict(zip(columns, state), samples=count) for state, count in button_states.items()],
                confirmedPlayerHits=dict(player_hits), confirmedPlayerDamage=dict(player_damage), enkindleDamage=dict(command_damage),
                plugin=roster['plugin'], runtime=roster['runtime'], logSha256=result['logSha256'], phase=phase, presses=dict(presses),
                confirmedDemiDamage=dict(totals), confirmedPrimalDamage={k: primal_damage[k] for k in PRIMAL_HELPERS},
                checks=checks, passed=all(checks.values()))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run', type=Path)
    parser.add_argument('payloads', type=Path)
    args = parser.parse_args()
    report = verify(args.run, args.payloads)
    print(json.dumps(report, indent=2, ensure_ascii=False))
    raise SystemExit(0 if report['passed'] else 1)
