#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules
{
    public enum Phase { P1Knights, P1PureHeart, P2Thordan, P3Nidhogg, P4Eyes, P4Rescue, P5Thordan, P6Dragons, P7DragonKing }
    public enum Shape { Circle, Donut, Cone, Rect, Cross, Tower, Stack, Spread, Gaze, Knockback, Proximity }
    public static class WyrmsbreathRules
    {
        public const float PracticeTetherDistance=20;
        public static bool Stretched(Vec2 holder,Vec2 dragon)=>Vec2.Distance(holder,dragon)>=PracticeTetherDistance;
    }
    public static class BurningChainRules
    {
        public const float PracticeBreakDistance=32;
    }
    public static class SoulRules
    {
        public const float MarkAt=12.36f,GrantAt=17.49f,Radius=5,Duration=89.96f;
        public static readonly Vec2 AlphinaudPosition=new Vec2(0,10);
    }
    public static class EyeOrbRules
    {
        public const float SpawnAt = 33.7f;
        public static float ReadyAge(bool gilded) => gilded ? 5.8f : 11.8f;
        public static float BurstAge(bool gilded) => gilded ? 9.39f : 15.36f;
        public static float ContactRadius(bool gilded, float age) => Radius(gilded, age) + 1;
        public static float Radius(bool gilded, float age)
        {
            ReadOnlySpan<float> times = gilded ? [2.7f, 4.7f, 5.8f, 7.2f] : [5.8f, 7.9f, 11.8f, 13.2f];
            return age >= times[3] ? 2 : age >= times[2] ? 1.525f : age >= times[1] ? 1.5f : age >= times[0] ? 1.025f : .5f;
        }
    }
    public struct Vec2
    {
        public float X, Y;
        public Vec2(float x, float y) { X=x; Y=y; }
        public float Length { get { return (float)Math.Sqrt(X*X+Y*Y); } }
        public Vec2 Normalized { get { return Length>0.0001f ? this/Length : new Vec2(0,1); } }
        public static Vec2 operator +(Vec2 a,Vec2 b) { return new Vec2(a.X+b.X,a.Y+b.Y); }
        public static Vec2 operator -(Vec2 a,Vec2 b) { return new Vec2(a.X-b.X,a.Y-b.Y); }
        public static Vec2 operator *(Vec2 a,float b) { return new Vec2(a.X*b,a.Y*b); }
        public static Vec2 operator /(Vec2 a,float b) { return new Vec2(a.X/b,a.Y/b); }
        public static float Distance(Vec2 a,Vec2 b) { return (a-b).Length; }
        public static float Dot(Vec2 a,Vec2 b) { return a.X*b.X+a.Y*b.Y; }
        public static Vec2 Direction(float angle) { return new Vec2((float)Math.Sin(angle),(float)Math.Cos(angle)); }
        public static float Angle(Vec2 v) { return (float)Math.Atan2(v.X,v.Y); }
        public override string ToString() { return X.ToString("0.0")+","+Y.ToString("0.0"); }
    }
    public sealed class PartyMember
    {
        public int Slot; public string Role,Status=""; public Vec2 Position,Goal; public float Facing,HP=100; public bool Alive=true;
        public int JumpOrder,JumpDirection,Pair=-1,ChainBearing=-1,FirstBreathElement; public bool Doom,HeavenlyHeelVulnerable,ObservedDamageReduction; public string EyeColor="",Element="";
        public readonly Dictionary<int,int> StatusStacks=new Dictionary<int,int>();
        public readonly Dictionary<int,float> StatusExpires=new Dictionary<int,float>();
        public float MeteorUntil; public float MitigationUntil,InvulnerableUntil,KnockbackImmuneUntil,PyreticUntil,AtonementUntil,SwapLockedUntil;

        internal void RebaseTimers(float elapsed)
        {
            foreach (var status in StatusExpires.Keys)
                StatusExpires[status] = Remaining(StatusExpires[status]);
            MeteorUntil = Remaining(MeteorUntil);
            MitigationUntil = Remaining(MitigationUntil);
            InvulnerableUntil = Remaining(InvulnerableUntil);
            KnockbackImmuneUntil = Remaining(KnockbackImmuneUntil);
            PyreticUntil = Remaining(PyreticUntil);
            AtonementUntil = Remaining(AtonementUntil);
            SwapLockedUntil = Remaining(SwapLockedUntil);

            float Remaining(float until) => Math.Max(0, until - elapsed);
        }
    }
    public sealed class Actor
    {
        public string Key; public uint OID; public Vec2 Position; public float Facing,HP=100; public bool Targetable=true; public int TargetSlot;
    }
    public sealed class Hazard
    {
        public uint FollowStrengthSource;
        public Shape Shape; public Vec2 Origin; public float Radius,InnerRadius,Length,HalfWidth,HalfAngle,Facing,Start,Resolve;
        public int ActionId,TargetSlot=-1,RequiredCount=1,MaxCount=8,AllowedMask=255,ExemptMask,NearestRank,NearestAllowedMask=255,BaitedSlot=-1; public string Label="",ActorKey="",FollowActorTarget="",FollowNearestActor="",RequiredEyeColor="",Evidence="observer-derived geometry; nominal scenario placement";
        public bool Resolved,FollowTarget,FollowFacing,NearestFarthest,IsWildCharge,ContactOrb,GildedOrb,NativeCastAlreadyPresented,Consumed,AllowOppositeBreath; public float KnockbackDistance=16,PersistentFrom,PersistentUntil,ReadyAt; public bool TankOnly; public int[] ResolvedHitSlots;
        public bool Contains(Vec2 p)
        {
            Vec2 d=p-Origin; float r=d.Length;
            if(Shape==Shape.Donut)return r>=InnerRadius&&r<=Radius;
            if(Shape==Shape.Rect||Shape==Shape.Cross) { Vec2 f=Vec2.Direction(Facing); float z=Vec2.Dot(d,f),x=Vec2.Dot(d,new Vec2(f.Y,-f.X)); return (Shape==Shape.Cross?Math.Abs(z)<=Length:z>=0&&z<=Length)&&Math.Abs(x)<=HalfWidth||Shape==Shape.Cross&&Math.Abs(z)<=HalfWidth&&Math.Abs(x)<=Length; }
            if(Shape==Shape.Cone)return r<=Radius&&Vec2.Dot(d.Normalized,Vec2.Direction(Facing))>=(float)Math.Cos(HalfAngle);
            return r<=Radius;
        }
    }
    public sealed class Cue
    {
        public WrathStatusGain[] WrathStatuses;
        public float At,Facing,Duration,ReleaseAt; public int CastInstanceId; public int ActionId,Sequence,TargetSlot=-1; public string ActorKey,TargetKey,Kind,Label; public Vec2 Position; public bool OriginalTimingVerified,HasFacing,NativeCastAlreadyPresented;
        // Preserve the original source even while its human appearance is absent.
        // This must never redirect a human facial clip to an eye or dragon boss.
        public uint SourceActorOID; public ushort TimelineId,ActorStatusId,ActorStatusParam; public bool MissingSourceActor; public int[] ResolvedHitSlots; public string[] ResolvedActorKeys; public Hazard AssociatedHazard;
    }
    public sealed class CastState
    {
        public string ActorKey,Name; public int ActionId,TargetSlot=-1; public float StartedAt,EndsAt; public bool Interruptible,OriginalTimingVerified;
        internal string Group;
        public float Duration { get { return Math.Max(0,EndsAt-StartedAt); } }
        public float Remaining(float now) { return Math.Max(0,EndsAt-now); }
        public float Progress(float now) { return Duration>0?Math.Max(0,Math.Min(1,(now-StartedAt)/Duration)):1; }
    }
    public sealed class MechanicEvent
    {
        public float At,Duration; public int ActionId; public string ActorKey,Name,Kind,Group,Component,Alternatives;
        internal bool Prepared,Done,WarningPrepared; internal int ChosenAction,WarningAction;
    }
    public sealed class Failure
    {
        public float At; public int Slot; public string Reason; public override string ToString() { return At.ToString("0.0")+"s "+(Slot>=0 ? "P"+(Slot+1)+" " : "")+Reason; }
    }
    // This is a deterministic training scenario, not recovered server encounter code.
    // State durations are nominal BossMod observations; branch selection/placements remain scenario assumptions.
    public sealed partial class DsrEncounter
    {
        public readonly PartyMember[] Party=new PartyMember[8];
        public readonly List<Actor> Actors=new List<Actor>();
        public readonly List<Hazard> Hazards=new List<Hazard>();
        public readonly List<Cue> Cues=new List<Cue>();
        public readonly List<CastState> Casts=new List<CastState>();
        public readonly List<MechanicEvent> Timeline=new List<MechanicEvent>();
        public readonly List<Failure> Failures=new List<Failure>();
        public readonly List<string> CoverageGaps=new List<string>();
        public Phase Phase { get; private set; }
        public float Time { get; private set; }
        public bool Paused { get; private set; }=true;
        public bool Failed { get; private set; }
        public bool Cleared { get; private set; }
        public string FailureReason { get; private set; }="";
        public Func<int,bool> ConfirmedKnockbackImmunity;
        public Func<int,bool> JobProtection;
        public bool TrainingAssist=true;
        private bool protectedPractice;
        public bool ProtectedPractice { get => protectedPractice; set { protectedPractice=value; if(value&&Failed){Failed=false;FailureReason="";Paused=false;} } }
        // Only the action identities and their original resources are recovered.
        // Server attack cadence is absent from these client tables/observer states.
        public bool EnableNominalAutoAttacks=true;
        public bool EnableNominalRescueDamage=true;
        public bool EnableContactEyeOrbs;
        public float NominalAutoAttackInterval=3;
        public int Seed { get; private set; }
        public int ControlledSlot { get; private set; }
        public float HaurchefantHP { get; private set; }=100;
        public float TotalPhaseDuration { get { return Timeline.Count==0?0:Timeline[Timeline.Count-1].At; } }
        public string PhaseName { get { return PhaseNames[(int)Phase]; } }
        public static readonly string[] PhaseNames={"P1 教皇厅","P1 纯洁之心","P2 骑神托尔丹","P3 尼德霍格","P4 龙眼","P4 时间回溯·救援","P5 假神托尔丹","P6 双龙","P7 龙神托尔丹"};
        public bool IsSquare { get { return Phase==Phase.P1Knights||Phase==Phase.P1PureHeart||Phase==Phase.P3Nidhogg||Phase==Phase.P4Eyes||Phase==Phase.P6Dragons||Phase==Phase.P7DragonKing; } }
        public bool Surrendered { get; private set; }
        public bool RescueSucceeded { get; private set; }
        public int SoulMarkedSlot { get; private set; }=-1;
        public int MortalVowHolder { get; private set; }=-1;
        public int MortalVowPasses { get; private set; }
        public bool LimitBreakUsed { get; private set; }
        public int[] ObservedSanctityTowerIndices;
        private int gazeEyeIndex=4;
        public int GazeEyeIndex { get => gazeEyeIndex; set { if(value<0||value>7)throw new ArgumentOutOfRangeException(nameof(value));gazeEyeIndex=value; } }
        public Vec2 GazeEyePosition => Vec2.Direction((float)Math.PI-GazeEyeIndex*(float)Math.PI/4)*40;
        public bool UseObservedElementStatuses;
        public float ArenaRadius=21,MoveSpeed=6;
        private Rng random; private int sequence,gnashCount; private float lbUntil,interruptUntil; private bool stageEnded,pureHeartPassed,resolvingMortalVow;
        private readonly List<ActionAt> deferred=new List<ActionAt>();
        private readonly Dictionary<string,float> nextAutoAttack=new Dictionary<string,float>();
        private sealed record ActionAt(float At, Action Call);

        public DsrEncounter(int seed = 1, int controlledSlot = 0,
            SanctityRouteProfile sanctityProfile = SanctityRouteProfile.LegacyPractice,
            WrathProfile wrathProfile = WrathProfile.LegacyPractice,
            SoulTetherProfile soulProfile = SoulTetherProfile.LegacyPractice,
            WrothFlameProfile wrothProfile = WrothFlameProfile.LegacyPractice,
            bool sourcePureHeart = false)
        {
            SourcePureHeart = sourcePureHeart;
            WrothProfile = ValidateProfile(wrothProfile, nameof(wrothProfile));
            SoulProfile = ValidateProfile(soulProfile, nameof(soulProfile));
            WrathProfile = ValidateProfile(wrathProfile, nameof(wrathProfile));
            SanctityProfile = ValidateProfile(sanctityProfile, nameof(sanctityProfile));
            Seed = seed;
            ControlledSlot = Math.Clamp(controlledSlot, 0, Party.Length - 1);
            SelectPhase(Phase.P1Knights);
        }

        private static T ValidateProfile<T>(T value, string name) where T : struct, Enum
            => Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(name);

        public void SetPaused(bool value) => Paused = value;
        public void Retry() => SelectPhase(Phase);

        public void SetControlledSlot(int slot)
        {
            if (slot >= 0 && slot < Party.Length)
                ControlledSlot = slot;
        }

        public void SelectPhase(Phase phase)
        {
            ResetMechanics();
            ResetPhaseState(phase);
            BuildParty();
            BuildActors();
            Timeline.AddRange(DsrTimeline.Create(phase));
            InitializePureHeartSpear();
            InitializePrison();
            RecordCoverageGaps();
            Emit(0, "Phase", "", PhaseName, default, -1);
        }

        private void ResetMechanics()
        {
            ClearSourceThordanPresentation();
            ClearSourceGrinnauxPresentation();
            ClearSourceHyperdimensional();
            sourceBroadSwings.Clear();
            sourceSkyblind.Clear();
            ClearPureHeartSpear();
            ClearSourceWroth();
            ClearCounterGeirskoguls();
            ClearSoulTethers();
            ClearWrathFirstTrio();
            ClearSanctityRoutes();
            ClearStrengthBladedance();
            jumpTowerPositions.Clear();
            preparedDiveTowerWaves.Clear();
            preparedJumpWaves.Clear();
            recentMirageTargets.Clear();
            MortalVowHolder = -1;
            MortalVowPasses = 0;
            LimitBreakUsed = false;
            SoulMarkedSlot = -1;
            HaurchefantHP = 100;
            lbUntil = interruptUntil = 0;
            gnashCount = 0;
            pureHeartPassed = false;
        }

        private void ResetPhaseState(Phase phase)
        {
            Phase = phase;
            ArenaRadius = phase is Phase.P1Knights or Phase.P1PureHeart ? 22 : 21;
            Time = 0;
            Paused = true;
            Failed = false;
            Cleared = false;
            FailureReason = "";
            stageEnded = false;
            Surrendered = false;
            RescueSucceeded = false;
            sequence = 0;
            random = new Rng(unchecked(Seed * 397 + (int)phase));
            Actors.Clear();
            Hazards.Clear();
            Cues.Clear();
            Casts.Clear();
            nextAutoAttack.Clear();
            Timeline.Clear();
            Failures.Clear();
            deferred.Clear();
            CoverageGaps.Clear();
        }

        private void BuildParty()
        {
            ReadOnlySpan<string> roles = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];
            for (var i = 0; i < Party.Length; i++)
            {
                var position = Vec2.Direction(i * MathF.PI / 4) * 8;
                Party[i] = new PartyMember
                {
                    Slot = i, Role = roles[i], Position = position, Goal = position, Facing = Vec2.Angle(new Vec2() - position)
                };
            }
        }

        private void RecordCoverageGaps()
        {
            CoverageGaps.Add("名义状态钟：来自 BossMod 观察器，非原版服务器时序；事件实际触发/随机选靶和部分坐标未有战斗日志校准。");
            CoverageGaps.Add("普攻、精确伤害/仇恨、救援治疗阈值、P5投降与P6血量阈值是显式训练规则，未冒充客户端规则。");
            CoverageGaps.Add("普攻呈现使用原始AID与TMB/PAP资源，默认3秒间隔为可配置练习时钟；未恢复服务器攻击间隔、普攻伤害或仇恨。P1武器C042动态音效路由待恢复。");
            CoverageGaps.Add("无自动正确队友：伙伴仅接受显式目标移动，流程演示记录失败后继续，严格模式遇错停止。");
            if(Phase==Phase.P1PureHeart&&SourcePureHeart)CoverageGaps.Add("开发集合增加原2E22七次25315冲击波；13.56出生、15.37起1.07秒间隔是作者相对Pure4.1的练习重基，非逐发视频/服务器时钟。原生圆形范围来自当前Action表，伤害基础值/音画尚未验收。");
            if(Phase==Phase.P1PureHeart&&SourcePureHeart)CoverageGaps.Add("开发集合天之盲目：原光翼实际命中后独立应用2661/5秒，exact状态自然到期后按作者+.48秒取实际位置，再原2.5秒地面读条与命中；42.77地图指令重基等待末圈，旧41.6退场事件保留。状态与入伤非原子，严格派生治疗上下文未接，未声称原生AE消费或音画同步。");
            if(Phase==Phase.P1PureHeart&&SourcePureHeart)CoverageGaps.Add("开发集合牢狱：实际313A禁锢/控制与1EB681启闭、3130原9.7秒条和非队伍333D目标；9m空间约束为作者未验证训练值，25314矩形22×10来自CN表。P1牺牲不接P4救援/HP阈值，25366原作者source为null仍缺完整body演出；来源重基时钟/数值/音画未校准。");
            if(Phase==Phase.P2Thordan&&SourcePureHeart)CoverageGaps.Add("开发集合宽剑：冻结原读条朝向，按观察器3秒条后+.8/+1.8/+2.8秒及左右±60/背后180度三扇区；40m/120度沿CN/原观察器。保留既有源位置和随机分支，无新增瞄准抽签；原片读条/挥剑可见节点仅界限检查，逐发AE、声音与7.x/同场FFLogs尚未验收。");
            if(Phase==Phase.P2Thordan)CoverageGaps.Add("冰霜风暴为4名DPS或4名坦克/治疗的7m两人分摊；哪组被点名及预告快照时刻使用练习预设，未恢复服务器分布。");
            if(Phase==Phase.P3Nidhogg&&SoulProfile==SoulTetherProfile.PinnedSoulTether)CoverageGaps.Add("灵魂接线独立配置含三根人头塔后武神枪：沿用12m练习塔位，4.2秒读条与91.24秒原动作一次释放；原作者锚点相对重基，3.6秒地面预告仍未验证，精确原版数值/录像节奏/音画未验收。Legacy默认不变。");
            if(Phase==Phase.P4Eyes){CoverageGaps.Add("龙眼换线/球成熟参数仅有观察器，不完整实现服务器血量回馈。");CoverageGaps.Add("魂之友谊/奉献按5m真实受益者呈现；直接攻击、普攻与地面攻击按实际攻击者右眼2748/左眼2749增益许可经共享预发门禁结算。周期攻击权限的快照或每跳判定尚未校准，不以漏增益即死替代。17.49s与89.96s为固定参考练习时钟，随机点名分布未校准。");}
            if(Phase==Phase.P5Thordan)CoverageGaps.Add("连线断距32m为上游TODO值，罪罚选靶/净化错误规则仍需原版实测；液态天狱残留区启闭沿用固定参考，周期伤害量与原版服务端tick尚未校准。");
            if(Phase==Phase.P5Thordan)CoverageGaps.Add(WrathProfile==WrathProfile.LegacyPractice?
                "Legacy首轮雷目标沿用60.4秒准备至68.6秒爆发的8.2秒窗口；尚未据视频/原生日志校正，不称已恢复原版预告。":
                "PinnedFirstTrio为独立来源配置：50秒首轮信号、53.7秒雷状态至68.6秒爆发；固定作者位置/状态窗重基到练习钟，真实HP伤害量、视频动画/音效/VFX同步和完整通关节奏尚未验收。");
            if(Phase==Phase.P6Dragons)CoverageGaps.Add("双龙5%血差、传毒免疫时间及光暗吐息分配为训练预设，待原版日志核对。");
            if(Phase==Phase.P6Dragons&&WrothProfile==WrothFlameProfile.PinnedWrothFlames)CoverageGaps.Add("邪念之炎来源配置允许两名无标记者交换搭档，拒绝散开者承接与双白圈交叠；保留练习两人上限、原时点与导航分配。原作者只明确至少两人；精确伤害、火抗降低、击退数值、同场FFLogs与音画节奏尚未闭环。");
            if(Phase==Phase.P7DragonKing)CoverageGaps.Add("炎/冰剑2056参数12A/12B按原观察器提前6.2秒预告；无原生持续期依据，仅作为owned模型状态保留到下一参数替换或实体清理，不宣称原版永久时长。");
        }
        private Actor AddActor(string key,uint oid,Vec2 p,bool targetable=true) { var a=new Actor{Key=key,OID=oid,Position=p,Targetable=targetable};Actors.Add(a);return a; }
        private void BuildActors()
        {
            switch(Phase) {
            case Phase.P1Knights:AddActor("SerAdelphel",0x3139,new Vec2(-5,0));AddActor("SerGrinnaux",0x313A,new Vec2(5,0));AddActor("SerCharibert",0x313B,new Vec2(0,19),false);break;
            case Phase.P1PureHeart:AddActor("SerCharibert",0x313B,new Vec2(-11,0));break;
            case Phase.P2Thordan:AddActor("BossP2",0x313C,new Vec2());break;
            case Phase.P3Nidhogg:AddActor("BossP3",0x313D,new Vec2(),false);break;
            case Phase.P4Eyes:AddActor("LeftEyeP4",0x3141,new Vec2(10,0),false);AddActor("RightEyeP4",0x3142,new Vec2(-10,0),false);break;
            case Phase.P4Rescue:AddActor("SerCharibert",0x313B,new Vec2(-11,0),false);AddActor("Spear",0x2E22,new Vec2(2,0),false);AddActor("Haurchefant",0x333D,new Vec2(-2,0),false);break;
            case Phase.P5Thordan:AddActor("BossP5",0x3143,new Vec2(),false);break;
            case Phase.P6Dragons:AddActor("NidhoggP6",0x3144,new Vec2(-21,0),false);AddActor("HraesvelgrP6",0x3145,new Vec2(21,0),false);break;
            case Phase.P7DragonKing:AddActor("BossP7",0x3148,new Vec2(),false);break;
            }
        }
        public Actor FindActor(string key) { if(key=="Boss")return Actors.FirstOrDefault(a=>a.Key!="Haurchefant");return Actors.FirstOrDefault(a=>a.Key==key); }
        private string ActorKey(string key) { return FindActor(key)?.Key??key; }
        public CastState CurrentCast(string actorKey) { string key=ActorKey(actorKey);return Casts.LastOrDefault(c=>c.ActorKey==key&&c.StartedAt<=Time&&Time<c.EndsAt); }
        public void MovePlayer(int slot,Vec2 delta) { if(slot<0||slot>7||Paused||Failed||Cleared)return; var p=Party[slot];if(!p.Alive||!ProtectedPractice&&(p.StatusStacks.ContainsKey(3480)||p.StatusStacks.ContainsKey(3165)))return;if(p.PyreticUntil>Time&&delta.Length>0.001f)Fail(slot,"热病期间移动");p.Position+=delta;CheckBoundary(p); }
        public void SetPlayerPosition(int slot,Vec2 position) { if(slot>=0&&slot<8){Party[slot].Position=position;Party[slot].Goal=position;} }
        public void ObservePlayerPosition(int slot,Vec2 position,Vec2? previous=null)
        {
            if(slot<0||slot>7||float.IsNaN(position.X)||float.IsNaN(position.Y)||float.IsInfinity(position.X)||float.IsInfinity(position.Y))return;
            var p=Party[slot];p.Position=position;
            if(Paused||Failed||Cleared||!p.Alive)return;
            if(previous.HasValue&&p.PyreticUntil>Time&&Vec2.Distance(previous.Value,position)>0.001f)Fail(slot,"热病期间移动");
            CheckBoundary(p);
        }
        public void SetFacing(int slot,float radians) { if(slot>=0&&slot<8)Party[slot].Facing=radians; }
        public void MoveTowardsGoals(float dt,int exceptSlot=-1) { for(int i=0;i<8;i++)if(i!=exceptSlot){Vec2 d=Party[i].Goal-Party[i].Position;MovePlayer(i,d.Normalized*Math.Min(d.Length,Math.Max(0,dt)*MoveSpeed));} }
        private void CheckBoundary(PartyMember p) { if(IsSquare ? Math.Abs(p.Position.X)>ArenaRadius||Math.Abs(p.Position.Y)>ArenaRadius : p.Position.Length>ArenaRadius)Fail(p.Slot,"离开场地边界"); }
        public void Mitigate(int slot,float duration=10) { if(slot>=0&&slot<8&&Party[slot].Alive)Party[slot].MitigationUntil=Time+duration; }
        public bool Provoke(int slot,string actorKey)
        {var a=FindActor(actorKey);if(slot<0||slot>1||a==null||!a.Targetable||!Party[slot].Alive||Paused)return false;a.TargetSlot=slot;Emit(0,"Provoke",actorKey,"挑衅："+Party[slot].Role,a.Position,slot);return true;}
        public void TankLimitBreak(int slot) { if(slot<0||slot>1||Paused||Failed||!Party[slot].Alive)return;LimitBreakUsed=true;lbUntil=Time+8;Emit(0,"TankLB",Party[slot].Role,"坦克极限技（训练8秒窗）",Party[slot].Position,slot); }
        public void HealHaurchefant(float amount) { if(Phase==Phase.P4Rescue&&amount>0&&HaurchefantHP>0)HaurchefantHP=Math.Min(100,HaurchefantHP+amount); }
        public void Interrupt(int slot) { if(slot<0||slot>7||Paused)return;var cast=CurrentCast("SerAdelphel");if(cast!=null&&cast.Interruptible){interruptUntil=Time+4;Casts.Remove(cast);Emit(cast.ActionId,"CastCancel",cast.ActorKey,"打断至圣",FindActor(cast.ActorKey)?.Position??new Vec2(),slot);Emit(0,"Interrupt",Party[slot].Role,"打断至圣",Party[slot].Position,slot);} }
        public void ObserveBossHealth(string key,uint health,uint maximum)
        {
            if(maximum==0||health>maximum)return;
            if(key=="Haurchefant"){HaurchefantHP=100f*health/maximum;return;}
            var actor=FindActor(key);if(actor==null)return;
            float current=100f*health/maximum;
            if(current<actor.HP)DamageBoss(key,actor.HP-current);
        }
        public void DamageBoss(string key, float amount)
        {
            if (Paused || Failed || Cleared || amount <= 0 || !float.IsFinite(amount))
                return;
            if (FindActor(key) is not { Targetable: true } actor)
                return;
            var surrender = Phase == Phase.P5Thordan && key == "BossP5";
            if (surrender && Surrendered)
            {
                Fail(-1, "托尔丹投降后继续攻击：停手条件失败");
                return;
            }

            actor.HP = Math.Max(0, actor.HP - amount);
            if (surrender && actor.HP <= 3)
            {
                ResolveSurrender(actor);
                return;
            }
            if (actor.HP > 0)
                return;

            actor.Targetable = false;
            Casts.RemoveAll(c => c.ActorKey == actor.Key);
            Emit(0, "CastCancel", actor.Key, "施法者离场", actor.Position, -1);
            if (key.StartsWith("Meteor"))
            {
                if (Phase == Phase.P5Thordan && Actors.Where(x => x.Key.StartsWith("Meteor")).All(x => x.HP <= 0))
                    FinishP5Meteors(false);
                return;
            }
            switch (Phase)
            {
                case Phase.P4Rescue when key == "Spear":
                    ResolveRescue();
                    break;
                case Phase.P7DragonKing:
                    Cleared = true;
                    Paused = true;
                    Emit(0, "Clear", actor.Key, "龙诗绝境战训练击破", actor.Position, -1);
                    break;
                case Phase.P1Knights:
                    if (KnightsDefeated())
                        CompletePhase();
                    else
                        Schedule(Time + 3, CheckKnightEnrage);
                    break;
                case Phase.P4Eyes or Phase.P6Dragons:
                    if (Actors.All(x => x.HP <= 0))
                        CompletePhase();
                    break;
                case Phase.P1PureHeart or Phase.P4Rescue:
                    break;
                default:
                    CompletePhase();
                    break;
            }
        }

        private void ResolveSurrender(Actor actor)
        {
            if (actor.HP <= 0)
            {
                Fail(-1, "托尔丹被击杀而未保留投降（练习条件）");
                return;
            }
            Surrendered = true;
            Emit(26215, "Surrender", actor.Key, "投降：立即停手", actor.Position, -1);
            Schedule(Time + 6, CompletePhase);
        }

        private void ResolveRescue()
        {
            if (!LimitBreakUsed || HaurchefantHP <= 0 || !pureHeartPassed)
            {
                Fail(-1, "救援检查：奥尔什方未存活、未使用坦克LB或未通过未校准纯洁之心阈值");
                if (!ProtectedPractice || HaurchefantHP <= 0)
                    return;
            }
            RescueSucceeded = true;
            Emit(25367, "Rescue", "Haurchefant", "救援完成", new Vec2(-2, 0), -1);
            CompletePhase();
        }

        private bool KnightsDefeated() => Actors.Where(x => x.Key != "SerCharibert").All(x => x.HP <= 0);

        private void CheckKnightEnrage()
        {
            if (Phase == Phase.P1Knights && !KnightsDefeated())
                Fail(-1, "双骑士击破间隔超过3秒");
        }

        private void CompletePhase()
        {
            if (stageEnded || Failed || Cleared)
                return;
            stageEnded = true;
            Emit(0, "PhaseComplete", "", PhaseName + "：阶段条件完成，请选择下一阶段", default, -1);
            Paused = true;
        }

        public bool PhaseComplete => stageEnded;

        public bool NextPhase()
        {
            if (!stageEnded || Phase >= Phase.P7DragonKing)
                return false;
            SelectPhase(Phase + 1);
            return true;
        }

        public bool ContinuePhasePreservingParty()
        {
            if (!stageEnded || Phase >= Phase.P7DragonKing)
                return false;
            var members = Party.ToArray();
            var elapsed = Time;
            SelectPhase(Phase + 1);
            for (var i = 0; i < members.Length; i++)
            {
                var member = members[i];
                Party[i] = member;
                member.RebaseTimers(elapsed);
            }
            Paused = false;
            return true;
        }

        public void Advance(float dt)
        {
            if(Paused||Failed||Cleared||dt<=0||float.IsNaN(dt)||float.IsInfinity(dt))return;
            float end=Time+Math.Min(dt,10);
            while(Time<end&&!Paused&&!Failed&&!Cleared) { Time=Math.Min(end,Time+0.025f);Tick(); }
        }
        private void Tick()
        {
            TickSourceThordanPresentation();
            TickSourceGrinnauxPresentation();
            PrepareSourceHyperdimensional();
            PrepareSoulPlan();
            PreparePinnedSanctityChoice();
            ExpirePartyStatuses();
            TickTimeline();
            if (Phase == Phase.P4Eyes)
                TickEyeTethers();
            Casts.RemoveAll(cast => Time >= cast.EndsAt || FindActor(cast.ActorKey)?.HP <= 0);
            TickSoulTethers();
            TickCounterGeirskoguls();
            TickAutoAttacks();
            RunDeferredActions();
            TickPureHeartSpear();
            TickSourceSkyblind();
            TickPrison();
            SnapshotSourceWroth();
            SnapshotSourceMercy();
            TickHazards();
            BreakStretchedChains();
            Hazards.RemoveAll(h => h.Resolved && Time > Math.Max(h.Resolve + .5f, h.PersistentUntil));
            if (Phase == Phase.P5Thordan)
                TryCleanseDooms();
        }

        private void ExpirePartyStatuses()
        {
            // Expiration can grant another status. Snapshot only entries that are due.
            List<int> expired = null;
            foreach (var member in Party)
            {
                foreach (var (status, until) in member.StatusExpires)
                    if (until <= Time)
                        (expired ??= []).Add(status);
                if (expired == null)
                    continue;
                foreach (var status in expired)
                    ExpireStatus(member, status);
                expired.Clear();
            }
        }

        private void TickTimeline()
        {
            // A frame prepares all simultaneous warnings and hazards before any release.
            foreach (var e in Timeline)
                if (e.Component == "P7FlamesIceOfAscalon" && !e.WarningPrepared && Time >= Math.Max(0, e.At - 6.2f))
                    PrepareSwordWarning(e);

            foreach (var e in Timeline)
            {
                if (e.Prepared || Time < Math.Max(0, e.At - PreparationLead(e)))
                    continue;
                e.Prepared = true;
                Prepare(e);
            }
            foreach (var e in Timeline)
            {
                if (e.Done || Time < e.At)
                    continue;
                e.Done = true;
                Dispatch(e);
            }
        }

        private void TickEyeTethers()
        {
            for (var first = 0; first < Party.Length; first++)
            {
                if (!Party[first].Alive || Party[first].EyeColor == "")
                    continue;
                for (var second = first + 1; second < Party.Length; second++)
                    if (Party[second].Alive && Party[second].EyeColor != "")
                        SwapEyeTether(first, second);
            }
        }

        private void RunDeferredActions()
        {
            // A callback can queue another action for this same tick.
            for (var i = 0; i < deferred.Count;)
            {
                var action = deferred[i];
                if (Time < action.At)
                {
                    i++;
                    continue;
                }
                deferred.RemoveAt(i);
                action.Call();
            }
        }

        private void Schedule(float at,Action action) { deferred.Add(new ActionAt(at, action)); }
        private static float PreparationLead(MechanicEvent e)
            => e.Component switch
            {
                "P6WrothFlames" when e.Name.StartsWith("Cross ") => 5,
                "P6WrothFlames" when e.Name=="Line" => 5.96f,
                "P3Drachenlance" => 3.5f,
                "P6HotWingTail" => 6.5f,
                "P6HallowedWings" => 7.03f,
                "P6SpreadingEntangledFlames" => 23.09f,
                "P6Wyrmsbreath" => e.Name.EndsWith("2")?7.18f:7.19f,
                "P6SwirlingBlizzard" => 7,
                "P7ExaflaresEdge" when e.Name=="Exaflares 1" => 6.9f,
                "P7AkhMornsEdge" when e.Name=="Towers 1" => 6.7f,
                "P7GigaflaresEdge" => e.Name.EndsWith("1")?9:e.Name.EndsWith("2")?13:17,
                "P7MornAfahsEdge" when e.Name.EndsWith("1") => 10.7f,
                _ => 3,
            };
        private float CastDuration(MechanicEvent start)
        {
            if(start.Duration>0)return start.Duration;
            foreach(var e in Timeline.Where(e=>e.At>start.At&&ActorKey(e.ActorKey)==ActorKey(start.ActorKey)).OrderBy(e=>e.At))
            {
                if(e.Kind=="CastStart")break;
                if(e.Group==start.Group&&(e.Kind=="CastEnd"||start.ActionId==25296&&e.Name=="Heal"))return e.At-start.At;
            }
            return 0;
        }
        private MechanicEvent MatchingCastStart(MechanicEvent end)
        {
            var previous=Timeline.Where(e=>e.At<end.At&&ActorKey(e.ActorKey)==ActorKey(end.ActorKey)&&(e.Kind=="CastStart"||e.Kind=="CastEnd")).OrderByDescending(e=>e.At).FirstOrDefault();
            return previous!=null&&previous.Kind=="CastStart"&&previous.Group==end.Group?previous:null;
        }
        private int SelectCastAction(MechanicEvent cast)
        {
            if(cast.ChosenAction!=0)return cast.ChosenAction;
            if(cast.ActionId==27954||cast.ActionId==27956)
            {
                var dark=Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.Group==cast.Group&&e.ActionId==27954);
                var light=Timeline.FirstOrDefault(e=>e.Kind=="CastStart"&&e.Group==cast.Group&&e.ActionId==27956);
                if(dark!=null&&light!=null)
                {
                    if(dark.ChosenAction==0&&light.ChosenAction==0)
                    {
                        int branch=random.Next(3);
                        dark.ChosenAction=branch==2?27954:27955;light.ChosenAction=branch==1?27956:27957;
                    }
                    else if(dark.ChosenAction==0)dark.ChosenAction=light.ChosenAction==27956?27955:random.Next(2)==0?27954:27955;
                    else if(light.ChosenAction==0)light.ChosenAction=dark.ChosenAction==27954?27957:random.Next(2)==0?27956:27957;
                    return cast.ChosenAction;
                }
            }
            if(cast.Alternatives.Contains(",")){int[] choices=cast.Alternatives.Split(',').Select(int.Parse).ToArray();return cast.ChosenAction=choices[random.Next(choices.Length)];}
            return cast.ActionId;
        }
        private int MechanicCastAction(float resolvesAt,string actorKey,params int[] choices)
        {
            var cast=Timeline.Where(e=>e.Kind=="CastStart"&&e.At<resolvesAt&&ActorKey(e.ActorKey)==actorKey&&choices.Contains(e.ActionId)).OrderByDescending(e=>e.At).FirstOrDefault();
            return cast==null?0:SelectCastAction(cast);
        }
        private int AutoAttackAction(Actor actor)
        {
            switch(actor.Key){case "SerAdelphel":return Phase==Phase.P1Knights?28531:0;case "SerGrinnaux":return Phase==Phase.P1Knights?28532:0;case "BossP2":return 25531;case "BossP3":return 26416;case "LeftEyeP4":case "RightEyeP4":return 26811;case "NidhoggP6":return 27946;case "HraesvelgrP6":return 27938;default:return 0;}
        }
        private void TickAutoAttacks()
        {
            if(!EnableNominalAutoAttacks||NominalAutoAttackInterval<=0||float.IsNaN(NominalAutoAttackInterval)||float.IsInfinity(NominalAutoAttackInterval))return;
            float interval=Math.Max(.25f,NominalAutoAttackInterval);
            foreach(var actor in Actors)
            {
                int aid=AutoAttackAction(actor);if(aid==0)continue;
                if(!actor.Targetable||actor.HP<=0||Surrendered||CurrentCast(actor.Key)!=null){nextAutoAttack[actor.Key]=Time+interval;continue;}
                if(!nextAutoAttack.TryGetValue(actor.Key,out float next)){nextAutoAttack[actor.Key]=Time+interval;continue;}
                if(Time<next)continue;
                // No accumulated attack debt after downtime, pause, or casting.
                nextAutoAttack[actor.Key]=Time+interval;
                int target=actor.TargetSlot;if(target<0||target>=Party.Length||!Party[target].Alive)continue;
                actor.Facing=Vec2.Angle(Party[target].Position-actor.Position);
                var cue=Emit(aid,"AutoAttack",actor.Key,"普攻（练习间隔）",actor.Position,target);cue.Facing=actor.Facing;cue.HasFacing=true;
            }
        }
        private Cue Emit(int aid,string kind,string actor,string label,Vec2 position,int target) { var source=FindActor(actor);uint sourceOID=aid==26810?13119u:aid==26821?0x333Du:aid==26822?0x333Eu:source?.OID??0;var cue=new Cue{At=Time,ActionId=aid,Kind=kind,ActorKey=actor,Label=label,Position=position,TargetSlot=target,TargetKey=target>=0?Party[target].Role:"",Sequence=sequence++,OriginalTimingVerified=false,SourceActorOID=sourceOID,MissingSourceActor=sourceOID!=0&&source==null};Cues.Add(cue);return cue; }
        private void Fail(int slot,string reason)
        {
            if (slot >= 0 && JobProtection?.Invoke(slot) == true) return;
            if(Failures.Any(f=>f.Slot==slot&&f.Reason==reason&&Time-f.At<0.5f))return;
            Failures.Add(new Failure{At=Time,Slot=slot,Reason=reason});Emit(0,"Failure","",reason,slot>=0?Party[slot].Position:new Vec2(),slot);
            if(!TrainingAssist&&!ProtectedPractice){Failed=true;FailureReason=reason;Paused=true;if(slot>=0){Party[slot].HP=0;Party[slot].Alive=false;}}
        }
        private Hazard H(Shape shape,int aid,string name,Vec2 origin,float at,float radius=0,float inner=0,float facing=0,float length=0,float width=0,float angle=0,int target=-1,int required=1)
        {var h=new Hazard{Shape=shape,ActionId=aid,Label=name,Origin=origin,Start=Time,Resolve=at,Radius=radius,InnerRadius=inner,Facing=facing,Length=length,HalfWidth=width,HalfAngle=angle,TargetSlot=target,RequiredCount=required,ActorKey=SourceActorKey(aid)};Hazards.Add(h);return h;}
        private string SourceActorKey(int aid)
        {
            switch(aid)
            {
                case 25306:case 25307:case 25308:case 25302:case 25365:return "SerGrinnaux";
                case 25297:case 25294:case 25301:case 25300:case 25296:return "SerAdelphel";
                case 25309:case 25310:case 25316:return "SerCharibert";
                case 25304:case 25305:return "AetherialTear";
                case 25295:return "Brightsphere";
                case 25541:case 25543:case 25542:return Phase==Phase.P5Thordan?"BossP5":"BossP2";
                case 25556:return "SerIgnasse";
                case 25565:return "SerPaulecrain";
                case 25570:return "SerAdelphel";
                case 25571:return "SerZephirin";
                case 25577:return "HolyComet";
                case 26378:case 26382:case 26383:case 26384:case 26385:case 26391:case 26392:case 26393:case 26394:return "NidhoggDrake";
                case 26388:case 26389:case 26390:return "BossP3";
                case 26396:return "BossP3";
                case 26815:case 26816:return "AzurePrice";
                case 26817:case 26818:return "GildedPrice";
                case 26820:return "NidhoggDrake";
                case 29346:return "SerPaulecrain";
                case 27530:return "SerVellguine";
                case 27531:case 27537:return "Vedrfolnir";
                case 27533:return "Darkscale";
                case 27534:return "Vidofnir";
                case 27539:return "SerZephirin";
                case 27966:case 27972:case 27974:case 27975:return "NidhoggP6";
                case 27967:case 27970:return "HraesvelgrP6";
                case 26409:return "ScarletPrice";
                default:return "Helper";
            }
        }
        private Vec2 Ring(float a,float radius=15) { return Vec2.Direction(a)*radius; }
        private int[] Shuffle(IEnumerable<int> slots) { return slots.OrderBy(x=>random.Next(int.MaxValue)).ToArray(); }

        private void Spread(int action, string name, float at, float radius, IEnumerable<int> slots = null)
        {
            foreach (var slot in slots ?? Enumerable.Range(0, Party.Length))
                FollowingHazard(Shape.Spread, action, name, at, radius, slot);
        }

        private Hazard Stack(int action, string name, float at, float radius, int target, int count)
            => FollowingHazard(Shape.Stack, action, name, at, radius, target, count);

        private Hazard TankBuster(int action, string name, float at, int target, float radius)
            => FollowingHazard(Shape.Circle, action, name, at, radius, target);

        private Hazard FollowingHazard(Shape shape, int action, string name, float at, float radius, int target, int required = 1)
        {
            var hazard = H(shape, action, name, Party[target].Position, at, radius, target: target, required: required);
            hazard.FollowTarget = true;
            return hazard;
        }

        private Hazard Cone(int action, string name, float at, Vec2 origin, int target, float radius, float degrees)
        {
            var hazard = H(Shape.Cone, action, name, origin, at, radius, facing: Vec2.Angle(Party[target].Position - origin),
                angle: degrees * MathF.PI / 180, target: target);
            hazard.FollowFacing = true;
            return hazard;
        }

        private void Raidwide(int aid,string name,string sourceKey="Boss",bool alreadyPresented=false) {var actor=FindActor(sourceKey);var cue=Emit(aid,"Raidwide",actor?.Key??sourceKey,name,actor?.Position??new Vec2(),-1);if(sourceKey=="Helper")cue.SourceActorOID=0x233C;cue.NativeCastAlreadyPresented=alreadyPresented;if(cue.MissingSourceActor){const string gap="原始AID26810怨念来源为Estinien(OID13119/c0501)；人族外观及面部动画尚未恢复，保留来源事件，不以龙眼或龙神代演。";if(!CoverageGaps.Contains(gap))CoverageGaps.Add(gap);}}

        private void PrepareSwordWarning(MechanicEvent e)
        {
            if(e.WarningPrepared)return;
            e.WarningPrepared=true;e.WarningAction=random.Next(2)==0?28049:28050;
            var boss=FindActor("BossP7");
            if(boss is not {HP:>0})return;
            var cue=Emit(0,"ActorStatus",boss.Key,e.WarningAction==28049?"火剑预告":"冰剑预告",boss.Position,-1);
            cue.ActorStatusId=2056;cue.ActorStatusParam=(ushort)(e.WarningAction==28049?0x12A:0x12B);
            cue.ReleaseAt=e.At;
        }
        internal static Vec2[] WrothCrossOrigins(string name)
            =>Enumerable.Range(0,3).Select(i=>new Vec2((i-1)*12,name=="Cross 2"?12:-12)).ToArray();
        private void AssignChains()
        {
            int[] order=Shuffle(Enumerable.Range(0,8));for(int i=0;i<4;i++){Party[order[i*2]].Pair=order[i*2+1];Party[order[i*2+1]].Pair=order[i*2];Party[order[i*2]].Status=Party[order[i*2+1]].Status="天火连线 "+(i+1);}
            int bearing=0;foreach(var p in Party.Where(p=>p.Pair>p.Slot)){p.ChainBearing=Party[p.Pair].ChainBearing=bearing++;}
        }
        private void BreakStretchedChains()
        {
            if(Phase is not (Phase.P1Knights or Phase.P5Thordan))return;
            foreach(var p in Party)
                if(p.Alive&&p.Pair>p.Slot&&p.Pair<Party.Length&&Party[p.Pair].Alive&&Vec2.Distance(p.Position,Party[p.Pair].Position)>=BurningChainRules.PracticeBreakDistance)
                {
                    var partner=Party[p.Pair];
                    p.Pair=partner.Pair=-1;
                    p.Status=partner.Status="天火连线已拉断";
                }
        }
        private void CheckChains()
        {
            BreakStretchedChains();
            var unbroken=Party.Where(p=>p.Pair>=0&&p.Slot<p.Pair&&Vec2.Distance(p.Position,Party[p.Pair].Position)<BurningChainRules.PracticeBreakDistance).ToArray();
            if(Phase==Phase.P5Thordan)
                foreach(var member in unbroken.SelectMany(p=>new[]{p,Party[p.Pair]}).Where(p=>p.Alive))
                {
                    var cue=Emit(25312,"HolyChainFailure","Helper","圣锁：未断锁链原生失败效果",member.Position,member.Slot);
                    cue.SourceActorOID=0x233C;cue.ResolvedHitSlots=new[]{member.Slot};
                }
            foreach(var p in unbroken)Fail(p.Slot,"天火连线未拉断（32m上游待验证值）");
            foreach(var p in Party)p.Pair=-1;
        }
        private void PrepareRings(MechanicEvent e)
        {
            int ring=0;
            if(e.Name.Contains("Ring 1"))ring=1;
            for(int i=2;i<=5;i++)if(e.Name=="Ring "+i)ring=i;
            if(e.Component.StartsWith("P5")) {if(Math.Abs(e.At-119.9f)<0.2f)ring=1;if(Math.Abs(e.At-127.5f)<0.2f)ring=5;}
            if(ring==0)return;
            Vec2 origin=new Vec2(0,16);
            H(ring==1?Shape.Circle:Shape.Donut,25557+ring,"重冲击 "+ring,origin,e.At,ring*6,(ring-1)*6);
            if(ring==1&&e.Component.StartsWith("P2"))
            {for(int i=0;i<3;i++){float angle=i*2.0944f;Vec2 start=Ring(angle,24);H(Shape.Rect,25556,"螺旋刺",start,e.At,facing:angle+(float)Math.PI,length:52,width:8);}Spread(25549,"雷暴",e.At+0.2f,5);}
        }
        private void FinishP5Meteors(bool expiredPractice)
        {
            var deadline=Timeline.FirstOrDefault(e=>e.Name=="Meteors enrage");
            if(deadline==null)return;
            var deadlineAt=deadline.At;
            var remaining=Math.Max(0,deadlineAt-Time);
            if(expiredPractice)
            {
                const string gap="保护训练：流星狂暴后退出目标并清理模型，恢复Boss；原版失败退场事件未源证，不视为击杀。";
                if(!CoverageGaps.Contains(gap))CoverageGaps.Add(gap);
                foreach(var meteor in Actors.Where(x=>x.Key.StartsWith("Meteor")).ToArray())
                {
                    Emit(0,"RetirePracticeActor",meteor.Key,"过期流星训练清理（非击杀）",meteor.Position,-1);
                    Actors.Remove(meteor);
                }
            }
            var boss=FindActor("BossP5");
            if(boss!=null&&boss.HP>0)boss.Targetable=true;
            if(remaining>0)
                foreach(var future in Timeline.Where(e=>!e.Done&&e.At>=deadlineAt))future.At-=remaining;
            deadline.Done=true;
        }

        private void PrepareMeteors(float at)
        {
            int[] slots=Shuffle(Enumerable.Range(0,8)).Take(2).ToArray();
            foreach(int slot in slots)
            {
                Party[slot].Status="陨石点名";Party[slot].MeteorUntil=at+9.1f;Vec2? previous=null;
                for(int j=0;j<8;j++){float drop=at+0.5f+j*1.2f;Schedule(drop,()=>{Vec2 current=Party[slot].Position;if(previous.HasValue&&Vec2.Distance(previous.Value,current)<5)Fail(slot,"陨石落点间距不足5m（上游近似值）");previous=current;var h=H(Shape.Spread,25577,"陨石落点",current,Time+0.1f,20,target:slot);});}
            }
        }
        private void AssignJumps()
        {
            int[] slots=Shuffle(Enumerable.Range(0,8));int[] order={1,1,1,2,2,3,3,3};
            for(int i=0;i<8;i++){var p=Party[slots[i]];p.JumpOrder=order[i];p.JumpDirection=0;}
            foreach(int wave in new[]{1,3})
            {var group=Party.Where(p=>p.JumpOrder==wave).ToArray();if(random.Next(2)==0){group[0].JumpDirection=-1;group[1].JumpDirection=1;}}
            foreach(var p in Party)p.Status="第"+p.JumpOrder+"跳 "+(p.JumpDirection<0?"后跳":p.JumpDirection>0?"前跳":"原地");
        }
        private readonly Dictionary<int,List<Vec2>> jumpTowerPositions=new Dictionary<int,List<Vec2>>();
        private readonly HashSet<int> preparedDiveTowerWaves=new HashSet<int>();
        private readonly HashSet<int> preparedJumpWaves=new HashSet<int>();
        private void PrepareJump(int wave,float at)
        {
            if(!preparedJumpWaves.Add(wave))return;
            int[] slots=Party.Where(p=>p.JumpOrder==wave).Select(p=>p.Slot).ToArray();
            var jumps=new Dictionary<int,Hazard>();
            foreach(int slot in slots)
            {
                var p=Party[slot];int aid=p.JumpDirection<0?26384:p.JumpDirection>0?26383:26382;
                var jump=H(Shape.Spread,aid,"龙眼跳跃 "+wave,p.Position,at,5,target:slot);
                jump.FollowTarget=true;jump.NativeCastAlreadyPresented=true;jumps.Add(slot,jump);
            }
            var stack = Stack(26388,"暴君之眼分摊",at,6,Party.First(p=>p.JumpOrder!=wave).Slot,8-slots.Length);
            stack.AllowedMask=Party.Where(p=>p.JumpOrder!=wave).Aggregate(0,(mask,p)=>mask|(1<<p.Slot));
            Schedule(at,()=>{var points=new List<Vec2>();foreach(int slot in slots){var p=Party[slot];Vec2 point=p.Position+Vec2.Direction(p.Facing)*(p.JumpDirection*14);points.Add(point);var jump=jumps[slot];jump.Origin=p.Position;jump.ActionId=p.JumpDirection<0?26384:p.JumpDirection>0?26383:26382;var cue=Emit(jump.ActionId,"Resolve","NidhoggDrake","第"+wave+"跳",jump.Origin,slot);cue.AssociatedHazard=jump;cue.Facing=p.Facing+(p.JumpDirection<0?(float)Math.PI:0);cue.HasFacing=true;}jumpTowerPositions[wave]=points;var tower=Timeline.FirstOrDefault(e=>e.Group=="P3Dives"&&e.Name.StartsWith("Towers "+wave));if(tower!=null)PrepareDiveTowers(wave,tower.At);});
        }
        private void PrepareDiveTowers(int wave,float at)
        {
            if(!preparedDiveTowerWaves.Add(wave))return;
            if(wave<3){var next=Timeline.FirstOrDefault(e=>e.Component=="P3DiveFromGrace"&&e.Name.Contains("Jump "+(wave+1)));if(next!=null)Schedule(at+.01f,()=>PrepareJump(wave+1,next.At));}
            List<Vec2> points;
            if(!jumpTowerPositions.TryGetValue(wave,out points))points=Party.Where(p=>p.JumpOrder==wave).Select(p=>p.Position+Vec2.Direction(p.Facing)*(p.JumpDirection*14)).ToList();
            foreach(var point in points){int order=wave==1?3:wave==2?1:point.Y>Math.Abs(point.X)?1:2;int allowed=0;foreach(var member in Party)if(member.JumpOrder==order)allowed|=1<<member.Slot;var h=H(Shape.Tower,26385,"第"+wave+"轮龙塔",point,at,5);h.MaxCount=1;h.AllowedMask=allowed;}
        }
        private void PrepareEyeOrbs(float at,bool yellow)
        {
            if(EnableContactEyeOrbs)return;
            for(int i=0;i<(yellow?2:4);i++)
            {Vec2 p=Ring(i*(yellow?(float)Math.PI:(float)Math.PI/2)+0.7854f,12);var h=H(Shape.Tower,yellow?26817:26815,yellow?"金球接触（红线）":"蓝球接触（红线）",p,at,6,required:yellow?2:1);h.MaxCount=yellow?2:1;h.RequiredEyeColor="Red";}
        }
        private void PrepareContactEyeOrbs()
        {
            if(Hazards.Any(h=>h.ContactOrb))return;
            foreach(bool gilded in new[]{true,false})
            {
                var positions=gilded?new[]{new Vec2(-17,0),new Vec2(17,0)}:new[]{new Vec2(-10,-7),new Vec2(10,-7),new Vec2(-10,7),new Vec2(10,7)};
                foreach(var position in positions)
                {
                    var h=H(Shape.Tower,gilded?26817:26815,gilded?"成熟金球接触（红线）":"成熟蓝球接触（红线）",position,EyeOrbRules.SpawnAt+EyeOrbRules.BurstAge(gilded),6,required:gilded?2:1);
                    h.ContactOrb=true;h.GildedOrb=gilded;h.Start=EyeOrbRules.SpawnAt;h.ReadyAt=h.Start+EyeOrbRules.ReadyAge(gilded);h.MaxCount=h.RequiredCount;h.RequiredEyeColor="Red";
                    h.Evidence="Reference growth/contact profile; initial radius0.5 and touch margin1 are explicitly unverified; no original incoming HP amount is asserted.";
                }
            }
        }
        private void TickEyeOrb(Hazard h)
        {
            var touchRadius=EyeOrbRules.ContactRadius(h.GildedOrb,Time-h.Start);
            var touchers=Party.Where(p=>p.Alive&&Vec2.Distance(p.Position,h.Origin)<=touchRadius).ToArray();
            if(touchers.Length==0&&Time<h.Resolve)return;
            h.Resolved=true;
            if(touchers.Length==0)
            {
                h.ActionId=h.GildedOrb?26818:26816;h.Shape=Shape.Circle;h.Radius=65;
                Fail(-1,(h.GildedOrb?"金球":"蓝球")+"超时未承接");
            }
            else if(Time<h.ReadyAt)foreach(var p in touchers)Fail(p.Slot,"龙眼球未成熟即接触");
            h.Resolve=Time;
            ResolveHazard(h);
        }
        public bool SwapEyeTether(int slot,int partner)
        {
            if(Phase!=Phase.P4Eyes||slot<0||slot>7||partner<0||partner>7||slot==partner)return false;
            var a=Party[slot];var b=Party[partner];if(a.EyeColor==b.EyeColor||a.SwapLockedUntil>Time||b.SwapLockedUntil>Time||Vec2.Distance(a.Position,b.Position)>3)return false;
            string color=a.EyeColor;a.EyeColor=b.EyeColor;b.EyeColor=color;a.SwapLockedUntil=b.SwapLockedUntil=Time+3;a.Status=a.EyeColor+" 龙眼连线";b.Status=b.EyeColor+" 龙眼连线";return true;
        }
        private void PrepareWrathBaits(float at)
        {
            int target=random.Next(8);Vec2 source=new Vec2(0,-28);Vec2 point=Party[target].Position;
            if(PrepareSourceWrathBaits(at,target)){Shuffle(Enumerable.Range(0,8));return;}
            H(Shape.Rect,27533,"龙炎俯冲诱导",source,at+6,facing:Vec2.Angle(point-source),length:48,width:10,target:target);
            H(Shape.Rect,27534,"龙炎俯冲固定",new Vec2(-28,10),at+6,facing:(float)Math.PI/2,length:48,width:10);
            var legacyLightning=Shuffle(Enumerable.Range(0,8)).Take(2).ToArray();
            Spread(27536,"连环闪电",at+5.2f,5,WrathProfile==WrathProfile.PinnedFirstTrio?wrathLightningApplied.Where(slot=>Party[slot].Alive):legacyLightning);
            for(int i=0;i<5;i++) {float time=at+i*1.1f;Schedule(time,()=>{var h=H(Shape.Circle,27537,"液态天狱",Party[target].Position,Time+1.1f,6);h.PersistentFrom=h.Resolve+1.5f;h.PersistentUntil=h.Resolve+10.8f;h.Evidence="Fixed-reference puddle enable/disable window; original periodic HP amount and server tick phase remain uncalibrated.";});}
            for(int i=0;i<4;i++){int slot=i*2;float time=at+i;Schedule(time,()=>H(Shape.Circle,25573,"祭坛火焰",Party[slot].Position,Time+4,8));}
        }
        private void PrepareWyrmsbreath(float at,bool second)
        {
            bool darkGlows=MechanicCastAction(at,"NidhoggP6",27954)==27955;
            bool lightGlows=MechanicCastAction(at,"HraesvelgrP6",27956)==27957;
            int branch=darkGlows&&lightGlows?0:darkGlows?1:2;
            int[] slots=Shuffle(Enumerable.Range(2,6));
            var breaths=new List<Hazard>();
            for(int j=0;j<6;j++)
            {
                int slot=slots[j];Vec2 origin=new Vec2(j<3?-21:21,0);var h=H(Shape.Cone,j<3?27958:27959,"龙息诱导",origin,at,100,facing:Vec2.Angle(Party[slot].Position-origin),angle:10*(float)Math.PI/180,target:slot);h.FollowFacing=true;
                h.AllowOppositeBreath=!second;
                breaths.Add(h);
                Party[slot].Status=j<3?"炎息连线":"冰息连线";
                Schedule(at,()=>{if(!WyrmsbreathRules.Stretched(Party[slot].Position,origin))Fail(slot,"龙息连线未拉长（20m训练值）");});
            }
            Schedule(at+.025f,()=>ApplyBreathElements(breaths,second));
            if(branch==0)for(int tank=0;tank<2;tank++){var h=H(Shape.Stack,27961+tank,"双发光·坦克分摊",Party[tank].Position,at,6,target:tank,required:2);h.TankOnly=true;h.MaxCount=2;h.FollowTarget=true;}
            else {int solo=branch==1?1:0;TankBuster(27965,"龙息坦克死刑",at,solo,15);int other=1-solo;H(Shape.Cone,other==0?27963:27964,"发光龙息固定扇形",new Vec2(other==0?-21:21,0),at,50,facing:other==0?(float)Math.PI/2:-(float)Math.PI/2,angle:(float)Math.PI/12);}
        }
        private void CheckDragonHP()
        {var n=FindActor("NidhoggP6");var h=FindActor("HraesvelgrP6");if(n!=null&&h!=null&&Math.Abs(n.HP-h.HP)>5)Fail(-1,"双龙血量差超过5%（训练阈值）");}
        private void PrepareWings(float at,bool second)
        {
            int action=MechanicCastAction(at,"HraesvelgrP6",27939,27940,27942,27943);
            bool left=action==27939||action==27940,far=action==27940||action==27943;
            H(Shape.Rect,left?27941:27944,left?"圣翼·左":"圣翼·右",new Vec2(22,left?11:-11),at,facing:-(float)Math.PI/2,length:50,width:11);
            for(int rank=0;rank<2;rank++)
            {
                var plume=H(Shape.Circle,27945,far?"圣羽最远坦克":"圣羽最近坦克",new Vec2(),at,10);
                plume.FollowNearestActor="HraesvelgrP6";plume.NearestRank=rank;plume.NearestFarthest=far;plume.FollowTarget=true;
            }
            if(second)PrepareHotWing(at);
            else
            {
                var dive=H(Shape.Rect,27966,"邪龙俯冲",new Vec2(random.Next(2)==0?-11:11,-34),at,length:80,width:11);
                PlaceActor(FindActor("NidhoggP6"),dive.Origin,dive.Facing,"邪龙俯冲入口");
            }
        }
        private void PlaceActor(Actor actor,Vec2 position,float facing,string label)
        {
            actor.Position=position;actor.Facing=facing;
            var placement=Emit(0,"ActorPlacement",actor.Key,label,position,-1);placement.Facing=facing;placement.HasFacing=true;
        }
        private void PrepareHotWing(float at)
        {
            bool wing=MechanicCastAction(at,"NidhoggP6",27947,27949)==27947;
            if(wing){H(Shape.Rect,27948,"燃烧之翼·左",new Vec2(-20,-25),at,length:50,width:10.5f);H(Shape.Rect,27948,"燃烧之翼·右",new Vec2(20,-25),at,length:50,width:10.5f);}
            else H(Shape.Rect,27950,"燃烧之尾",new Vec2(0,-25),at,length:50,width:8);
        }
        public bool CanPassMortalVow(int recipient)
        {
            if(MortalVowHolder<0||recipient<0||recipient>7||recipient==MortalVowHolder)return false;
            var source=Party[MortalVowHolder];var target=Party[recipient];
            if(target.AtonementUntil>Time||!target.Alive||Vec2.Distance(source.Position,target.Position)>5)return false;
            int[] nearby=Party.Where(p=>p.Alive&&Vec2.Distance(p.Position,source.Position)<=5).Select(p=>p.Slot).ToArray();
            return nearby.Length==2;
        }
        public bool PassMortalVow(int recipient)
        {
            // The original mechanic transfers on expiration. A manual call is not a button to bypass four deadlines.
            if(!resolvingMortalVow||!CanPassMortalVow(recipient))return false;
            var source=Party[MortalVowHolder];var target=Party[recipient];
            source.AtonementUntil=Time+60;source.Status="誓言赎罪";MortalVowHolder=recipient;target.Status="致死誓言";MortalVowPasses++;return true;
        }
        private void ResolveMortalVow()
        {
            if(MortalVowHolder<0){Fail(-1,"致死誓言不存在");return;}
            var source=Party[MortalVowHolder];int[] targets=Party.Where(p=>p.Slot!=MortalVowHolder&&p.Alive&&Vec2.Distance(p.Position,source.Position)<=5).Select(p=>p.Slot).ToArray();
            Emit(27953,"Resolve","Helper","致死誓言传递",source.Position,targets.Length==1?targets[0]:-1).ResolvedHitSlots=targets;
            resolvingMortalVow=true;
            if(targets.Length!=1||!PassMortalVow(targets[0]))Fail(MortalVowHolder,"致死誓言：需唯一且无赎罪状态的接毒者");
            resolvingMortalVow=false;
        }
        private void PrepareExaflares(float at)
        {
            float rotation=random.Next(8)*(float)Math.PI/4;
            for(int i=0;i<3;i++)
            {
                Vec2 start=Ring(rotation+i*2.0944f,10);float forward=rotation+i*2.0944f+(float)Math.PI;
                // First explosion is shared by the three rays. Remaining five explosions advance 7m every 1.9s.
                H(Shape.Circle,28060,"百京核爆·起点",start,at,6,facing:forward);
                foreach(float offset in new[]{0f,(float)Math.PI/2,-(float)Math.PI/2})for(int j=1;j<6;j++)H(Shape.Circle,28061,"百京核爆·行进",start+Vec2.Direction(forward+offset)*(7*j),at+1.9f*j,6);
            }
        }
        private void PrepareAkhMornTowers(float at)
        {
            int count=at<100?5:at<200?6:7;
            for(int hit=0;hit<count;hit++)for(int i=0;i<3;i++)
            {
                float time=at+(hit==0?0:2.2f+(hit-1)*1.1f);var h=H(Shape.Tower,hit==0?29452+i:i==2?28055:28054,"死亡轮回塔 "+(hit+1)+"/"+count,Ring(i*2.0944f,10),time,4,required:i==2?2:3);h.MaxCount=h.RequiredCount;h.TankOnly=i==2;h.AllowedMask=i==2?3:252;
            }
        }
        private void PrepareShiningBlade(float at)
        {
            float angle=random.Next(4)*(float)Math.PI/2;Vec2 a=Ring(angle,22),b=Ring(angle+(random.Next(2)==0?1:-1)*(float)Math.PI/2,22);
            Vec2[] points={a,(a+b)/2,b,b*(7.5f/22),b*(-7.5f/22),b*-1,(b*-1-a)/2,a*-1,a*(-7.5f/22),a*(7.5f/22),a};
            for(int i=0;i<points.Length;i++)H(Shape.Circle,25295,"光球爆炸 "+(i+1),points[i],at+.5f+i*.8f,9);
            Vec2[] charge={a,b,b*-1,a*-1,a};for(int i=0;i<4;i++){Vec2 d=charge[i+1]-charge[i];H(Shape.Rect,25294,"光刃冲锋 "+(i+1),charge[i],at+i*2.1f,facing:Vec2.Angle(d),length:d.Length,width:3);}
        }
        private void PrepareSanctityCharges(float at)
        {
            if(SanctityProfile==SanctityRouteProfile.PinnedAsuRoutes)PreparePinnedSanctityHazards(at);
            else
            {
            bool clockwise=random.Next(2)==0;float step=(clockwise?-1:1)*112.5f*(float)Math.PI/180;
            for(int side=0;side<2;side++)
            {
                Vec2 p0=new Vec2(side==0?-5:5,0);float angle=(side==0?0:(float)Math.PI)+(clockwise?0:(float)Math.PI);
                Vec2 p1=Ring(angle,21),p2=Ring(angle+step,21),p3=Ring(angle+step*2,21);
                Vec2[] route={p0,p1,p2,p3};for(int i=0;i<3;i++){Vec2 d=route[i+1]-route[i];H(Shape.Rect,25570,"圣杖光刃冲锋",route[i],at+i*2.1f,facing:Vec2.Angle(d),length:d.Length,width:3);}
                Vec2[] orbs={p0,(p0+p1)/2,p1,p1+(p2-p1)/3,p1+(p2-p1)*(2f/3),p2,p2+(p3-p2)/3,p2+(p3-p2)*(2f/3),p3};
                for(int i=0;i<orbs.Length;i++)H(Shape.Circle,25295,"圣杖光球",orbs[i],at+.8f+i*.8f,9);
            }
            }
            int[] targets=Shuffle(Enumerable.Range(0,8)).Take(2).ToArray();
            for(int hit=0;hit<4;hit++) {int slot=targets[hit%2];Stack(25571,"神圣斩破 "+(hit%2+1),at+.3f+hit*1.8f,6,slot,4);Party[slot].Status="神圣斩破点名 "+(hit%2+1);}
        }
        // Observer source only supplies incoming active tower coordinates, not the server RNG distribution.
        // Exact eight-index observations can be injected; the default is an explicitly seeded exercise on the real sixteen-position lattice.
        public static Vec2 SanctityTowerPosition(int index)
        {if(index<0||index>15)throw new ArgumentOutOfRangeException("index");return index<12?Vec2.Direction((7-index)*(float)Math.PI/6)*18:Vec2.Direction((3-2*(index-12))*(float)Math.PI/4)*6;}
        private void PrepareSanctityTowers(float at)
        {
            int[] active=ObservedSanctityTowerIndices;
            if(active==null)
            {
                var selected=new List<int>();for(int q=0;q<4;q++)selected.Add(q*3+random.Next(3));
                // One real outer candidate per quadrant; remaining four are a seeded exercise, not a claimed legal server pattern distribution.
                selected.AddRange(Shuffle(Enumerable.Range(0,16).Where(i=>!selected.Contains(i))).Take(4));active=selected.ToArray();
            }
            if(active.Length!=8||active.Distinct().Count()!=8||active.Any(i=>i<0||i>15)){Fail(-1,"观测圣杖塔阵数据无效：应为0..15中8个互异索引");return;}
            foreach(int index in active){var h=H(Shape.Tower,29564,"陨石一塔 #"+index,SanctityTowerPosition(index),at,3);h.MaxCount=1;h.Evidence=ObservedSanctityTowerIndices==null?"source-derived candidate lattice; seeded practice subset, server distribution unknown":"injected observed active tower index; source-derived candidate geometry";}
        }
        private readonly Queue<int> recentMirageTargets=new Queue<int>();
        public IReadOnlyCollection<int> RecentMirageTargets => recentMirageTargets.ToArray();
        public bool RecordMirageHit(int slot)
        {
            if(slot<0||slot>7)return false;bool valid=!recentMirageTargets.Contains(slot);
            if(!valid)Fail(slot,"幻象冲重复承伤：最近4次目标仍在禁止列表，需要换线");
            recentMirageTargets.Enqueue(slot);while(recentMirageTargets.Count>4)recentMirageTargets.Dequeue();return valid;
        }
        public void ObserveStatus(int slot,int statusId,int stacks,float duration)
        {
            if(slot<0||slot>7)return;var p=Party[slot];
            if(stacks<=0)
            {
                p.StatusStacks.Remove(statusId);p.StatusExpires.Remove(statusId);
                if(p.FirstBreathElement==statusId)p.FirstBreathElement=0;
                if(statusId is 2898 or 2899 or 960 or 3480)RefreshElement(p);
                if(statusId==960)p.PyreticUntil=0;if(statusId==2976)p.Doom=false;if(statusId==2775||statusId==2776)p.EyeColor="";return;
            }
            p.StatusStacks[statusId]=stacks;p.StatusExpires[statusId]=Time+Math.Max(0,duration);
            if(statusId is 2898 or 2899 or 960 or 3480)RefreshElement(p);
            if(statusId==960)p.PyreticUntil=Time+duration;
            if(statusId==2775)p.EyeColor="Red";if(statusId==2776)p.EyeColor="Blue";
            if(statusId==2976)p.Doom=true;
        }
        private void RefreshElement(PartyMember p)
        {
            p.Element=p.StatusStacks.ContainsKey(960)?"Pyretic":p.StatusStacks.ContainsKey(3480)?"DeepFreeze":p.StatusStacks.ContainsKey(2898)?"Boiling":p.StatusStacks.ContainsKey(2899)?"Freezing":"";
            var status=p.Element switch {"Pyretic"=>"热病：禁止暗龙侧","DeepFreeze"=>"深度冻结：禁止圣龙侧","Boiling"=>"沸腾：禁止暗龙侧","Freezing"=>"冻结：禁止圣龙侧",_=>""};
            if(status!=""||p.Status is "热病：禁止暗龙侧" or "深度冻结：禁止圣龙侧" or "沸腾：禁止暗龙侧" or "冻结：禁止圣龙侧")p.Status=status;
        }
        private void ExpireStatus(PartyMember p,int statusId)
        {
            bool unbalanced=p.FirstBreathElement==statusId&&statusId is 2898 or 2899;
            ObserveStatus(p.Slot,statusId,0,0);
            if(!unbalanced)return;
            ObserveStatus(p.Slot,statusId==2898?960:3480,1,30);
            Fail(p.Slot,"首轮龙息元素失衡到期："+(statusId==2898?"沸腾转为热病":"冻结转为深度冻结"));
        }
        private void ApplyBreathElements(List<Hazard> breaths,bool second)
        {
            if(UseObservedElementStatuses)return;
            foreach(var p in Party.Where(p=>p.Alive))
            {
                int fire=breaths.Count(h=>h.ActionId==27958&&h.ResolvedHitSlots?.Contains(p.Slot)==true);
                int ice=breaths.Count(h=>h.ActionId==27959&&h.ResolvedHitSlots?.Contains(p.Slot)==true);
                if(fire>1||ice>1||fire==ice)continue;
                int status=fire>ice?2898:2899;
                ObserveStatus(p.Slot,status,1,11);
                if(!second)p.FirstBreathElement=status;
            }
        }
        private void TransformDragonElements()
        {
            foreach(var p in Party.Where(p=>p.Alive))
            {
                if(p.StatusStacks.ContainsKey(2898)){ObserveStatus(p.Slot,2898,0,0);ObserveStatus(p.Slot,960,1,30);}
                if(p.StatusStacks.ContainsKey(2899)){ObserveStatus(p.Slot,2899,0,0);ObserveStatus(p.Slot,3480,1,30);}
            }
        }
        private void PrepareWildCharges(float at)
        {
            if(Hazards.Any(h=>h.IsWildCharge&&Math.Abs(h.Resolve-at)<.01f))return;
            bool nLeft=random.Next(2)==0;
            var n=FindActor("NidhoggP6");var h=FindActor("HraesvelgrP6");
            PlaceActor(n,new Vec2(nLeft?-11:11,-34),0,"暗龙挡线俯冲入口");
            PlaceActor(h,new Vec2(nLeft?11:-11,-34),0,"圣龙挡线俯冲入口");
            var dark=H(Shape.Rect,27966,"暗龙挡线俯冲",n.Position,at,length:80,width:11);dark.IsWildCharge=true;dark.ActorKey=n.Key;
            var light=H(Shape.Rect,27967,"圣龙挡线俯冲",h.Position,at,length:80,width:11);light.IsWildCharge=true;light.ActorKey=h.Key;
        }
        private void ResolveWildCharge(Hazard h,PartyMember[] inside)
        {
            if(inside.Length==0){Fail(-1,h.Label+"：无坦克挡线");return;}
            var nearest=inside.OrderBy(p=>Vec2.Dot(p.Position-h.Origin,Vec2.Direction(h.Facing))).First();
            if(nearest.Slot>1)Fail(nearest.Slot,h.Label+"：最靠近龙的玩家必须为坦克");
            foreach(var p in inside)
            {
                if(p.Slot<2&&p.Slot!=nearest.Slot)Fail(p.Slot,h.Label+"：坦克未处于本侧最前方");
                if(h.ActionId==27966&&p.Element is "Boiling" or "Pyretic"||h.ActionId==27967&&p.Element is "Freezing" or "DeepFreeze"){Fail(p.Slot,h.Label+"：元素抗性错误侧");continue;}
                if(h.ActionId==27967){ObserveStatus(p.Slot,960,0,0);ObserveStatus(p.Slot,2898,0,0);}
                else {ObserveStatus(p.Slot,3480,0,0);ObserveStatus(p.Slot,2899,0,0);}
            }
        }
    }
}
