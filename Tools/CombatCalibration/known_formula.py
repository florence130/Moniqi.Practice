"""Independent integer arithmetic for explicit 90/i605 or unsynced100 profiles.

Known equations are inputs, never regression targets. This module does not infer
equipment and does not implement native settlement or DoT snapshots.
"""
from dataclasses import dataclass, replace
from fractions import Fraction
from math import prod

FORMULA_SOURCE = 'https://github.com/xiv-gear-planner/gear-planner/blob/f771f2bceedde6c73b851563266dba6eb65db6bf/packages/xivmath/src/xivmath.ts'
LEVEL100_FORMULA_SOURCE = 'https://github.com/xiv-gear-planner/gear-planner/blob/3391e719f3cf68d1479c060d1f6bc6135445102d/packages/xivmath/src/xivmath.ts'
LEVELS = {90: (390, 400, 1900, 156, 195), 100: (440, 420, 2780, 190, 237)}
HEALING100_SOURCE = 'https://jp.finalfantasyxiv.com/lodestone/character/34801907/blog/5678232/'


@dataclass(frozen=True)
class Profile:
    main: int
    det: int
    crit: int
    dh: int
    wd: int
    job_mod: int
    role: str = 'Melee'
    ten: int = 400
    level: int = 90
    ilvl_sync: int | None = 605

    @property
    def constants(self):
        if self.level not in LEVELS:
            raise ValueError('An independent level90 or level100 contract is required')
        return LEVELS[self.level]

    def check(self):
        main, sub, _, _, _ = self.constants
        if (self.level == 90 and self.ilvl_sync != 605) or (self.level == 100 and self.ilvl_sync is not None):
            raise ValueError('This reference contract requires level90/i605 or explicitly unsynced100')
        if self.main < main or self.det < main or min(self.crit, self.dh, self.ten) < sub or not 0 < self.wd <= (120 if self.level == 90 else 1000):
            raise ValueError('Invalid synchronized combat profile')
        if self.role not in ('Melee', 'Ranged', 'Tank', 'Caster', 'Healer'):
            raise ValueError('Unknown role')

    def with_party_and_medicine(self, party_percent=0, medicine_percent=0, medicine_cap=0):
        self.check()
        if not 0 <= party_percent <= 5 or not 0 <= medicine_percent <= 100 or medicine_cap < 0:
            raise ValueError('Invalid attribute bonus')
        # Caller supplies a food-included, party-free, medicine-free profile.
        main = self.main * (100 + party_percent) // 100
        main += min(main * medicine_percent // 100, medicine_cap)
        return replace(self, main=main)


def factors(p):
    p.check()
    main, sub, div, tank, other = p.constants
    c = 200 * (p.crit - sub) // div
    return {'ap100': 100 + (tank if p.role == 'Tank' else other) * (p.main - main) // main,
            'det1000': 1000 + 140 * (p.det - main) // div,
            'wd100': main * p.job_mod // 1000 + p.wd,
            'ten1000': 1000 + 112 * (p.ten - sub) // div if p.role == 'Tank' else 1000,
            'crit1000': 1400 + c, 'crit_rate1000': 50 + c,
            'dh_rate1000': 550 * (p.dh - sub) // div,
            'forced_dh_det_bonus1000': 140 * (p.dh - sub) // div}


def direct_base(p, potency, trait=Fraction(1), forced_dh=False):
    return _damage_base(p, potency, trait, forced_dh, Fraction(1))


def periodic_base(p, potency, speed_stat, trait=Fraction(1), forced_dh=False):
    _, sub, div, _, _ = p.constants
    if not sub <= speed_stat <= 100000:
        raise ValueError('Explicit level-matched periodic speed attribute required')
    speed = Fraction(1000 + 130 * (speed_stat - sub) // div, 1000)
    return _damage_base(p, potency, trait, forced_dh, speed)


def healing_base(p, potency, trait=Fraction(1), speed_stat=None):
    """Non-pet healing reference; it does not choose the tick variance policy."""
    f = factors(p)
    if potency <= 0 or trait <= 0:
        raise ValueError('Positive healing potency and explicit trait required')
    main, sub, div, _, _ = p.constants
    numerator, denominator = (569, 1522) if p.level == 90 else (207, 508)
    healing = 100 + numerator * (p.main - main) // denominator
    speed = 1000
    if speed_stat is not None:
        if not sub <= speed_stat <= 100000:
            raise ValueError('Explicit level-matched healing speed required')
        speed += 130 * (speed_stat - sub) // div
    value = potency * healing * f['det1000'] // 100000
    value = value * f['ten1000'] // 1000
    value = value * speed // 1000
    value = value * f['wd100'] // 100
    return int(value * trait)


def pet_base(p, potency, pet_kind):
    if pet_kind not in (1, 2, 3) or potency <= 0 or p.job_mod != 100 or pet_kind == 3 and potency != 160:
        raise ValueError('Explicit Queen/Shadow/Bunshin potency and pet weapon modifier required')
    p.check()
    main, sub, div, _, other = p.constants
    ap = 100 + other * (p.main - main) // main
    det = 1000 + 140 * (p.det - main) // div
    ten = 1000 + 112 * (p.ten - sub) // div if pet_kind == 2 else 1000
    value = potency * ap // 100
    value = value * det // 1000
    value = value * ten // 1000
    value = value * (main // 10 + p.wd) // 100
    return max(1, int(value * (Fraction(6, 5) if pet_kind == 1 else 1)))


def auto_base(p, potency, speed_stat, delay_ms, forced_dh=False):
    # Caster auto strength can be below the level's base main stat.
    main, sub, div, tank, other = p.constants
    replace(p, main=max(main, p.main)).check()
    if not 0 < p.main <= 100000 or not sub <= speed_stat <= 100000 or not 1000 <= delay_ms <= 10000 or potency not in (80, 90):
        raise ValueError('Explicit auto strength/dexterity, speed, potency and intrinsic weapon delay required')
    ap = max(0, 100 + int(Fraction((tank if p.role == 'Tank' else other) * (p.main - main), main)))
    det = 1000 + 140 * (p.det - main) // div + (140 * (p.dh - sub) // div if forced_dh else 0)
    ten = 1000 + 112 * (p.ten - sub) // div if p.role == 'Tank' else 1000
    weapon = (main * p.job_mod // 1000 + p.wd) * delay_ms // 3000
    value = potency * ap // 100
    value = value * det // 1000
    value = value * ten // 1000
    value = value * weapon // 100
    value = value * (1000 + 130 * (speed_stat - sub) // div) // 1000
    return max(1, int(value) + 1)


def _damage_base(p, potency, trait, forced_dh, speed):
    if potency <= 0 or trait <= 0:
        raise ValueError('Positive potency and explicit trait required')
    f = factors(p)
    det = f['det1000'] + (f['forced_dh_det_bonus1000'] if forced_dh else 0)
    if p.role in ('Caster', 'Healer'):
        apdet100 = f['ap100'] * det // 1000
        value = (potency * f['wd100'] // 100) * apdet100 // 100
        value = value * f['ten1000'] // 1000
    else:
        value = potency * f['ap100'] // 100
        value = value * det // 1000
        value = value * f['ten1000'] // 1000
        value = value * f['wd100'] // 100
    return max(1, int(int(value * speed) * trait) + (1 if potency < 100 else 0))


def conditional_amounts(p, potency, buffs=(), trait=Fraction(1)):
    """Nominal centers/continuous-roll envelopes, not a claim of packet-exact floor order."""
    base = direct_base(p, potency, trait)
    crit = Fraction(factors(p)['crit1000'], 1000)
    buff = prod(buffs, start=Fraction(1))
    result = {}
    for name, factor in [('N', 1), ('ND', Fraction(5, 4)), ('C', crit), ('CD', crit * Fraction(5, 4))]:
        center = Fraction(base) * factor * buff
        result[name] = {'nominal': int(center), 'low': int(center * Fraction(95, 100)),
                        'high': int(center * Fraction(105, 100))}
    return result


def strip_known_damage_buffs(amount, hit_class, buff_factors):
    if amount <= 0 or hit_class not in ('N', 'ND'):
        raise ValueError('Only ordinary or natural direct hits; critical stats are not guessed')
    factor = prod(buff_factors, start=Fraction(1)) * (Fraction(5, 4) if hit_class == 'ND' else 1)
    return float(Fraction(amount) / factor)
