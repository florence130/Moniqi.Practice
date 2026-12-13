"""CN7.5 level90 effect scopes. Fixed inputs come from retained CN descriptions.

Conditional action potency and guaranteed-hit conversions remain explicit states;
they are never treated as ordinary universal percentage damage buffs.
"""
import json
from fractions import Fraction as F
from run_known_rules import SOURCE_BUFFS, NEUTRAL_SOURCE, NEUTRAL_TARGET
from buff_context import VARIABLE_IDS

ABBR=dict(zip(['Paladin','Warrior','DarkKnight','Gunbreaker','WhiteMage','Scholar','Astrologian','Sage',
               'Monk','Dragoon','Ninja','Samurai','Reaper','Viper','Bard','Machinist','Dancer','BlackMage','Summoner','RedMage','Pictomancer'],
              ['PLD','WAR','DRK','GNB','WHM','SCH','AST','SGE','MNK','DRG','NIN','SAM','RPR','VPR','BRD','MCH','DNC','BLM','SMN','RDM','PCT']))
TANKS={'Paladin','Warrior','DarkKnight','Gunbreaker'}
MELEE={'Monk','Dragoon','Ninja','Samurai','Reaper','Viper'}
HEALERS={'WhiteMage','Scholar','Astrologian','Sage'}
CASTERS={'BlackMage','Summoner','RedMage','Pictomancer'}
RANGED={'Bard','Machinist','Dancer'}

FIXED_DAMAGE={**SOURCE_BUFFS,1000076:(25,20,'Paladin'),1002677:(10,45,'Warrior'),
              1001831:(20,16138,'Gunbreaker'),1001298:(13,7478,'Samurai'),1001181:(15,7395,'Monk'),
              1000125:(15,101,'Bard'),1003668:(10,34608,'Viper')}
FIXED_DAMAGE[1003685]=(5,34675,'Pictomancer')
TARGET_DAMAGE={1003849:(5,36957,'Ninja'),1002586:(10,24378,'Reaper'),1003254:(10,2258,'Ninja')}
PERSONAL_TARGET={1002586,1003254}
CARDS={1003887:37023,1003889:37026}

# Access, mobility, MP, healing/defensive effects: no change to direct damage amount.
NEUTRAL=set(NEUTRAL_SOURCE)|set('''Thin Air|Presence of Mind|Lucid Dreaming|Elusive Jump Target|Circle of Sacrifice|Freecure|Liturgy of the Bell|Divine Benison|Improvisation|Swiftcast|Surecast|Rationing|Regen|Meditative Brotherhood|Mantra|Preferred World Bonus|Iron Will|Atonement Ready|Confiteor Ready|Goring Blade Ready|Sepulchre Ready|Sentinel|Rampart|Knight's Benediction|Slashing Resistance Down|Supplication Ready|Bulwark|Holy Sheltron|Knight's Resolve|Nascent Glint|Improvised Finish|Intersection|The Bole|The Ewer|The Spire|Oblation|The Arrow|Stem the Flow|Stem the Tide|Krasis|Excogitation|Aspected Benefic|Haima|Haimatinon|Taurochole|Blackest Night|Synastry|Rekindle|Undying Flame|Kardia|Soteria|Eukrasia|Dark Force|Defiance|Primal Rend Ready|Inner Strength|Bloodwhetting|Equilibrium|Thrill of Battle|Vengeance|Nascent Flash|Intervention|Fey Union|Gunmetal Soul|Hawk's Eye|Blast Arrow Ready|Army's Muse|Army's Ethos|Mudra|Shadow Walker|Phantom Kamaitachi Ready|Raiju Ready|Shade Shift|Doton|Dualcast|Verstone Ready|Manafication|Magicked Swordplay|Verfire Ready|Dance Partner|Soulsow|Threshold|Enhanced Harpe|Soul Reaver|Enshrouded|Bloodsown Circle|Crest of Time Borrowed|Ideal Host|Earthly Dominance|Lightspeed|Giant Dominance|Grit|Shadow Wall|Blood Weapon|Delirium|Salted Earth|Living Dead|Dark Mind|Squadron Enlistment Manual|Meikyo Shisui|Ogi Namikiri Ready|Fuka|Tsubame-Gaeshi|Tengentsu's Foresight|Tengentsu|Technical Step|Threefold Fan Dance|Closed Position|Fourfold Fan Dance|Flourishing Symmetry|Flourishing Flow|Flourishing Starfall|Silken Symmetry|Silken Flow|Flourishing Finish|Standard Step|Ready to Rip|Ready to Tear|Ready to Gouge|Ready to Blast|Royal Guard|Camouflage|Nebula|Ready to Break|Bloodfest|Further Ruin|Ifrit's Favor|Garuda's Favor|Titan's Favor|Crimson Strike Ready|Slipstream|Radiant Aegis|Thunderhead|Firestarter|Triplecast|Ley Lines|Circle of Power|Manaward|Aetherflow|Recitation|Emergency Tactics|Swiftscaled|Ready to Reawaken|Reawakened|Aetherhues|Aetherhues II|Subtractive Palette|Subtractive Spectrum|Monochrome Tones|Smudge|Tempera Coat|Hammer Time|Hyperphantasia|Inspiration|Riddle of Wind|Riddle of Earth|Earth's Rumination|Earth's Resolve|Meditate|Prey|Doom|Magic Vulnerability Up|Ice Resistance Down II|Lightning Resistance Down II|Thunderstruck|Down for the Count|Burning Chains|Arm's Length|Flamethrower|Wildfire'''.split('|'))
# These states are retained only on the affected action(s). A None action set means
# retain for all direct damage actions until a narrower contract is available.
STATE_RULES={
 'Requiescat':{7384,16458,16459,25748,25749,25750}, 'Divine Might':{7384,16458},
 'Barrage':{97,16495,36974,16494,106}, 'Kassatsu':{2265,2266,2267,2268,2269,2270,2271,16491,16492},
 'Bunshin':None,'Ten Chi Jin':{18873,18874,18875,18876,18877,18878,18879,18880,18881},'Meisui':{7402},
 'Acceleration':{16526},'Enhanced Gibbet':{24382},'Enhanced Gallows':{24383},
 'Enhanced Void Reaping':{24395},'Enhanced Cross Reaping':{24396},'Immortal Sacrifice':{24385},
 'Enhanced Enpi':{7486},'Enhanced Piercing Talon':{90},
 'Honed Steel':{34606},'Honed Reavers':{34607},'Flankstung Venom':{34610},'Flanksbane Venom':{34611},
 'Hindstung Venom':{34612},'Hindsbane Venom':{34613},"Hunter's Venom":{34636},"Swiftskin's Venom":{34637},
 "Grimhunter's Venom":{34638},"Grimskin's Venom":{34639},
 'Overheated':None,'Hypercharged':None, 'Opo-Opo Form':None,'Raptor Form':None,'Coeurl Form':None,
 'Perfect Balance':None,'Formless Fist':None,'Six-Sided Star':None,
 'Inner Release':{3549,3550},'Nascent Chaos':{16463,16465},'Reassembled':None,'Life Surge':None,
}
RATE_NAMES={'Battle Litany','Chain Stratagem','Devilment','Battle Voice',"The Wanderer's Minuet","Army's Paeon"}
FORCE_NAMES={'Inner Release','Reassembled','Life Surge','Recitation'}
HEAL_SOURCE={1001872:(20,'spell',16536,'WhiteMage'),1000791:(20,'spell',3587,'Scholar'),
             1000317:(10,'spell',16538,'Scholar'),1001875:(10,'spell',16538,'Scholar'),
             1001921:(20,'spell',16559,'Astrologian'),1002611:(50,'spell',24300,'Sage')}
HEAL_TARGET={1001912:(10,'all',3569,'WhiteMage'),1000102:(10,'all',65,'Monk'),
             1001202:(15,'all',7408,'Bard'),1002622:(20,'all',24317,'Sage'),1002621:(10,'all',24302,'Sage'),
             1002710:(10,'all',25867,'Scholar'),1003888:(10,'all',37024,'Astrologian'),
             1000087:(20,'all',40,'Warrior'),1002707:(5,'all',25857,'RedMage')}
FIXED_HEAL_IDS={120,124,131,133,135,3570,3571,16531,16534,185,186,189,190,3583,
                3594,3595,3600,3601,3610,16553,16556,7445,24284,24286,24291,24292,
                24296,24299,24303,24310,27524}
HEAL_SPELLS={120,124,131,133,135,16531,16534,185,186,190,3594,3595,3600,3601,3610,
             24284,24286,24291,24292,27524}


def role(job):
    return 'Tank' if job in TANKS else 'Healer' if job in HEALERS else 'Caster' if job in CASTERS else 'Ranged' if job in RANGED else 'Melee'


def card_percent(sid, job):
    melee=job in TANKS|MELEE
    return 6 if (sid==1003887 and melee) or (sid==1003889 and not melee) else 3


def normalize(row, names, context, contract):
    """Returns known-buff-adjusted amount with explicit remaining potency/rate state."""
    job=row['job']; aid=int(row['action_id']); healing=row['kind']=='healing'; owner=int(row['source_id'])
    source=json.loads(row['source_auras']); target=json.loads(row['target_auras'])
    states=[];used=[];unknown=[];factor=F(1);seen=set();has_force=contract.get('guaranteed_critical_text') or contract.get('guaranteed_direct_text')
    has_force=has_force or any(names.get(str(sid)) in FORCE_NAMES for sid,_,_ in source)
    if not healing and job in ('BlackMage','DarkKnight'):
        states.append('gauge_not_in_aura_export')
    if not healing and len({x['value'] for x in contract.get('potency_clauses',[]) if '威力' in x['label']})>1:
        states.append('potency_branch_not_resolved_from_tooltip_alone')
    for side,auras in [('source',source),('target',target)]:
        for sid,src,stack in auras:
            name=names.get(str(sid),str(sid));percent=None;evidence=None
            if healing:
                book=HEAL_SOURCE if side=='source' else HEAL_TARGET
                if sid in book:
                    p,scope,_,_=book[sid]
                    percent=p if scope=='all' or aid in HEAL_SPELLS else 0
                elif name in NEUTRAL|set(STATE_RULES)|RATE_NAMES|NEUTRAL_TARGET or sid in FIXED_DAMAGE or sid in TARGET_DAMAGE or sid in VARIABLE_IDS or sid in CARDS or sid in HEAL_SOURCE or sid in HEAL_TARGET or sid==1001239:
                    continue
                else:unknown.append(f'{side}:{sid}:{name}');continue
            elif side=='source':
                if sid in FIXED_DAMAGE:percent=FIXED_DAMAGE[sid][0]
                elif sid in CARDS:percent=card_percent(sid,job)
                elif sid in VARIABLE_IDS:
                    # BRD2722 tracks the source's coda/finish state;2964 is the actual party damage effect.
                    if sid==1002722 and any(a==1002964 and s==src for a,s,n in source):continue
                    resolved=context.resolve(row,side,sid,src)
                    if not resolved or resolved[1] is None:unknown.append(f'unknown_buff_strength:{sid}');continue
                    percent=resolved[1];evidence=resolved[2:]
                elif sid==1001239:
                    text=contract.get('resolved_description','')
                    if job!='RedMage':unknown.append('unexpected_self_embolden_recipient');continue
                    if '魔法攻击' in text:percent=10
                    elif '物理攻击' in text:percent=0
                    else:unknown.append('embolden_damage_type_unresolved');continue
                elif name in STATE_RULES:
                    if STATE_RULES[name] is None or aid in STATE_RULES[name]:states.append(f'{sid}:{stack}')
                    continue
                elif name in RATE_NAMES:
                    if has_force:states.append(f'rate:{sid}:{stack}')
                    continue
                elif name in NEUTRAL or sid in HEAL_SOURCE or sid in HEAL_TARGET:continue
                else:unknown.append(f'{side}:{sid}:{name}');continue
            else:
                if sid in TARGET_DAMAGE:
                    if sid in PERSONAL_TARGET:
                        if src is None or src<0:unknown.append('personal_debuff_source_unknown');continue
                        if src!=owner:continue
                    percent=TARGET_DAMAGE[sid][0]
                elif name in RATE_NAMES:
                    if has_force:states.append(f'rate:{sid}:{stack}')
                    continue
                elif name in NEUTRAL_TARGET:continue
                else:unknown.append(f'{side}:{sid}:{name}');continue
            if percent:
                if sid in seen or stack!=1:unknown.append(f'ambiguous_stacking:{sid}');continue
                seen.add(sid);factor*=F(100+percent,100)
                used.append({'side':side,'status_id':sid,'percent':percent,'context_ref':evidence})
    if unknown:return None,sorted(set(unknown))
    return {'amount':float(F(int(row['amount']))/factor),'known_buff_factor':float(factor),
            'potency_state':sorted(set(states)),'rules':used,'forced_hit_context':bool(has_force)},[]
