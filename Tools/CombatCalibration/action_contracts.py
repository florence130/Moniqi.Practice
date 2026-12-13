"""Resolve only explicit local job/level tooltip branches. Never guesses unknown macros."""
import re

JOB_IDS=dict(zip(['Paladin','Warrior','DarkKnight','Gunbreaker','WhiteMage','Scholar','Astrologian','Sage',
                 'Monk','Dragoon','Ninja','Samurai','Reaper','Viper','Bard','Machinist','Dancer',
                 'BlackMage','Summoner','RedMage','Pictomancer'],
                [19,21,32,37,24,28,33,40,20,22,30,34,39,41,23,31,38,25,27,35,42]))


def split_arguments(text):
    depth=0;start=0;parts=[]
    for i,char in enumerate(text):
        if char=='(':depth+=1
        elif char==')':depth-=1
        elif char==',' and depth==0:parts.append(text[start:i]);start=i+1
    parts.append(text[start:]);return parts


def resolve_macro(text,job,level=90):
    unresolved=[]
    while '<if(' in text:
        start=text.index('<if(');depth=1;end=start+4
        while end<len(text) and depth:
            if text[end]=='(':depth+=1
            elif text[end]==')':depth-=1
            end+=1
        if depth or end>=len(text) or text[end]!='>':return text,['malformed_if']
        args=split_arguments(text[start+4:end-1])
        if len(args)!=3:return text,['unsupported_argument_count']
        condition=re.fullmatch(r'\[gnum(68|72)(==|!=|>=|<=|>|<)(\d+)\]',args[0])
        if not condition:
            unresolved.append(args[0]);branch='[UNRESOLVED]'
        else:
            field,operator,value=condition.groups();lhs=job if field=='68' else level;rhs=int(value)
            truth={'==':lhs==rhs,'!=':lhs!=rhs,'>=':lhs>=rhs,'<=':lhs<=rhs,'>':lhs>rhs,'<':lhs<rhs}[operator]
            branch=args[1] if truth else args[2]
            branch,missing=resolve_macro(branch,job,level);unresolved.extend(missing)
        text=text[:start]+branch+text[end+1:]
    text=text.replace('<br>','\n')
    return re.sub(r'<[^>]*>','',text),unresolved


def extract_contract(row,job,level=90):
    description,missing=resolve_macro(row.get('DescriptionMacro',''),JOB_IDS[job],level)
    labels=re.findall(r'([^\n。]{0,30}(?:威力|治疗力|恢复力))：\s*(\d+)',description)
    return {'job':job,'action_id':row['Id'],'name':row['Name'],'level':level,
            'unlock_level':row['Fields'].get('ClassJobLevel'),'resolved_description':description,
            'unresolved_conditions':missing,'potency_clauses':[{'label':k.strip(),'value':int(v)} for k,v in labels] if not missing else [],
            'guaranteed_critical_text':bool(re.search(r'必[定然](?:打出)?暴击',description)),
            'guaranteed_direct_text':bool(re.search(r'必[定然](?:打出)?(?:直击|暴击(?:并且|和|与)直击)',description)),
            'conditional_guarantee_text':bool(re.search(r'中追加效果[^\n]*必[定然]',description)),
            'scope':'Current installed CN tooltip at explicit level, not proof of historical patch potency or event-state mapping.'}
