"""Compare published SMN pet formula conventions without fitting game coefficients.

The output is a research comparison, not an accepted numerical profile. The
published level100 samples do not identify the player race or rounding order.
"""
from fractions import Fraction
from math import floor,sqrt
from pathlib import Path
import argparse,hashlib,json,statistics

LEVELS={90:(390,1900,195),100:(440,2780,237)}
SCALAR=Fraction(22,25)
SAMPLE_HASHES={150:'35fd7083c143c2199c2933c54741f1032722c459933621cd2636104515f5a5b1',
               160:'52b777c78e1079c9f3cd124b2675824375a5dd14d8c0038fb47bada05bceb617'}


def read_samples(research,potency):
    path=research/'observed'/f'smn_pet_{potency}p.csv'
    data=path.read_bytes()
    if hashlib.sha256(data).hexdigest()!=SAMPLE_HASHES[potency]:
        raise ValueError('Published sample identity mismatch')
    values=[int(x) for x in data.decode('utf-8').splitlines() if x.strip()]
    if len(values)!=40 or min(values)<=0:raise ValueError('Unexpected published sample shape')
    return values


def compatible_candidates(observations):
    sets=[{(c['raceHypothesis'],c['convention']) for c in o['candidates']
           if c['samplesOutsideSupport']==0} for o in observations]
    return [dict(raceHypothesis=race,convention=convention)
            for race,convention in sorted(set.intersection(*sets))] if sets else []


def inherited_main(level,base_and_gear,owner_race,medicine=0):
    if level not in LEVELS or not all(type(x) is int for x in (base_and_gear,owner_race,medicine)) or not -3<=owner_race<=3 or medicine<0:
        raise ValueError('Explicit supported level, racial bonus and original potion delta required')
    main=LEVELS[level][0]
    owner_base=main*115//100+owner_race
    gear=base_and_gear-owner_base
    if gear<0:raise ValueError('The supplied party-free attributes are below their owner base')
    return dict(ownerBase=owner_base,petBase=main,gear=gear,medicine=medicine,unscaled=main+gear+medicine)


def base_damage(level,unscaled,det,wd,potency,convention):
    if level not in LEVELS or any(type(x) is not int for x in (unscaled,det,wd,potency)) or min(unscaled,wd,potency)<=0:
        raise ValueError('Explicit integral reference attributes required')
    main,div,coefficient=LEVELS[level]
    if det<main or convention not in ('ama-pet','ffxiv-stats-pet','physical-floor-main','magical-floor-main'):
        raise ValueError('Unknown reference convention or determination')
    effective=unscaled*SCALAR
    if convention!='ama-pet':effective=floor(effective)
    attack=100+floor(coefficient*(effective-main)/main)
    determination=1000+140*(det-main)//div
    weapon=main*100//1000+wd
    if convention=='ffxiv-stats-pet':
        value=potency*attack*determination//100000
        value=value*weapon//100
    elif convention=='magical-floor-main':
        value=potency*weapon//100
        value=value*(attack*determination//1000)//100
    else:
        value=potency*attack//100
        value=value*determination//1000
        value=value*weapon//100
    value=value*13//10
    return dict(mainNumerator=effective.numerator if isinstance(effective,Fraction) else effective,
                mainDenominator=effective.denominator if isinstance(effective,Fraction) else 1,
                attack100=attack,determination1000=determination,weapon100=weapon,base=value)


def run(research,output):
    observations=[]
    for potency in (150,160):
        values=read_samples(research,potency)
        mean=statistics.mean(values);se=statistics.stdev(values)/sqrt(len(values))
        candidates=[]
        for race in range(-3,4):
            inherited=inherited_main(100,4135,race)
            for convention in ('ama-pet','ffxiv-stats-pet','physical-floor-main','magical-floor-main'):
                calc=base_damage(100,inherited['unscaled'],2400,137,potency,convention)
                # Conditional envelope: unbuffed ordinary hits, variance applied
                # after the computed base. The files have no per-event context.
                low=calc['base']*95//100;high=calc['base']*105//100
                candidates.append(dict(raceHypothesis=race,convention=convention,**calc,
                    relativeMeanDifference=calc['base']/mean-1,
                    randomSupport=[low,high],samplesOutsideSupport=sum(not low<=x<=high for x in values)))
        observations.append(dict(potency=potency,count=len(values),mean=mean,min=min(values),max=max(values),
            standardError=se,approximateMean95Interval=[mean-1.96*se,mean+1.96*se],candidates=candidates,
            scope='Published Dawntrail level100 research sample; not CN DSR, not a native simulator sample. Race hypotheses are not recovered player race.'))
    offsets=[]
    for level in LEVELS:
        expected=[inherited_main(level,3000,r)['petBase']-inherited_main(level,3000,r)['ownerBase'] for r in range(-3,4)]
        retained=-48 if level==90 else -64
        offsets.append(dict(level=level,balanceDerivedOffsetRange=[min(expected),max(expected)],
            ffxivStatsDefaultOffset=retained,defaultWithinRaceRange=min(expected)<=retained<=max(expected)))
    result=dict(scope=__doc__,constants=dict(jobModifier=100,mainScalar='22/25',trait='13/10',petRacialBonus=0),
        offsetComparison=offsets,observations=observations,
        jointlyCompatibleCandidates=compatible_candidates(observations),
        comparisonAssumptions=['Published attributes are party-free and medicine-free.',
            'Both samples share one race and attribute context; all hits are ordinary and unbuffed.',
            'Variance is applied after the computed base with inclusive 0.95 to 1.05 bounds.',
            'The magical convention is a comparison hypothesis using the existing caster integer formula, not a quoted ffxiv_stats pet implementation.'],
        conclusions=['The0.8 owner-relative output approximation is different from the published0.88 pet main-stat scalar.',
                     'The retained ffxiv_stats level90 default offset does not match the job-base difference for any published race bonus; do not import it as a CN DSR constant.',
                     'Under the explicit comparison assumptions, only the magical-floor-main convention at race hypotheses +1/+2/+3 admits both complete samples. This does not recover the actual race or certify the hypothesis for CN90.',
                     'These observations do not supply missing equipment or actual stats for the retained CN logs. No coefficient was fitted and no runtime path is selected.'])
    output.write_text(json.dumps(result,indent=2),encoding='utf-8')
    print(json.dumps(dict(offsets=offsets,samples=[dict(potency=o['potency'],count=o['count'],mean=o['mean'],
        mean95=o['approximateMean95Interval'],zeroOutsideCandidates=sum(c['samplesOutsideSupport']==0 for c in o['candidates'])) for o in observations])))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--research',type=Path,required=True);parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args();run(args.research,args.output)
