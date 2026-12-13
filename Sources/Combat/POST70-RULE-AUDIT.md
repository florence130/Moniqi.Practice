# 7.0+ 职业规则核对（2026-10-25）

后续实现与范围更新见 `MECHANISM-ADDITIONS.md`：当前运行范围为21个普通职业、排除青魔；Fey Union 治疗和 Bell 受击入口已补入模型，护盾/应急转换已补入公共规则和结算账本。本文保留核对当时的历史范围与发现，不作为这些后续路径的当前实现状态。

当前引入的是 XIV in the Shell 提交 `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`，源码 `src/Controller/Common.ts` 明确声明战斗版本 **7.5**。提交日期为 2026-10-25 UTC；蝰蛇、绘灵、烈日巴哈姆特、星极魂及 7.4 血壤弹仓扩容等代码都实际存在。不能据版权年份或旧技能名称把它判成 5.0；同样不能据版本号把全部机制当作完整。

## 核对范围和版本边界

- 保存并解析了 [官方职业指南](https://na.finalfantasyxiv.com/jobguide/battle/) 中 21 个普通战斗职业的 **835 行 PvE 动作说明**，含宠物/职能行；这不是 835 个已验收技能。HTML 快照及哈希在 `OfficialJobGuides/` 和 `official-job-guide-audit.json`。
- 官方当前说明为 7.5、以 100 级特性为基准；历史改动另对照 [7.0—7.4 调整说明](https://na.finalfantasyxiv.com/jobguide/adjustments/)。既检查新增动作，也检查原有技能的新状态、替换、连段和资源规则。
- 实际国服客户端仍固定为 `2026.10.06.0000.0000`、可执行文件 SHA256 `958B78E278AD896493C484EB313FF605AB41EDEFEF74F92B0EE078E69B281BF9`。这个构建号不直接等于国际服补丁号。没有把国际服所有威力值覆盖到本机。
- 重新从本机 sqpack 提取了 **898 个相关 Action 行**，包含 **253 个 IsPlayerAction=false 行**。新证据 `cn-all-jobs-linked-actions-v2.json` 保留条件说明宏。旧的仅玩家标记导出漏掉了不少变身、连段和宠物动作；“旧导出没找到”不能解释为本机没有技能。
- 官方 92—100 级动作共 93 行：91 行能对应可执行技能键；召唤的 Luxwave 是自动宠物攻击，Exodus 通过 Enkindle Solar Bahamut 的宠物结算路径表达，并非另外两个玩家按钮。匹配只确认表达路径，不能证明所有效果和时序正确。
- 青魔另列：源码只提供 80 级测试模型；官方青魔页面介绍学习/24 个主动技能限制，没有同结构的逐技能表，本次没有把空解析算成“全部匹配”。驯兽师不在这次 21 个普通职业的导入范围内。

## 本批实际修复

所有改动保留在本项目构建适配层，上游 checkout 保持干净并固定原提交。`Tools/JobEngineBuild/source-fixes.cjs` 对源码锚点逐个检查，锚点改变即停止构建；修正清单和哈希进入生成 manifest。

| 部分 | 发现的问题 | 当前修复 |
| --- | --- | --- |
| 绘灵天星棱光 | 只有伤害、消耗和状态，没有群体治疗 | 补官方 400 治疗威力，保留伤害与状态路径 |
| 白魔再生 | 误额外生成一次直接治疗 | 保留周期治疗，去除不存在的首次直接治疗 |
| 白魔庇护所 | 生成治疗快照却没有应用 HoT | 接入实际周期事件 |
| 白魔礼仪之铃 | 时间到仅删除剩余层数，没有剩余层治疗 | 到期按剩余层产生一次治疗；保留已有手动引爆路径，防止重复结算 |
| 白魔神爱抚后续 | 后续状态存在，但没有 Divine Aura 的治疗快照和 HoT 应用 | 补齐护盾自然到期后的持续治疗；提前破盾仍需受击接口 |
| 学者医术/蛊毒法 | 源码各 300MP，本机及官方均为 400MP | 内核改为 400，原生旧结算也继续保留本机 400 依据 |
| 学者秘策 | 群盾未消耗秘策；医术等不适用法术也可能获得强制暴击 | 群盾消耗一次，强制暴击限定适用法术；下一次群盾恢复正常 MP |
| 学者意气轩昂之策回退 | 降级指向自身，直接解析可能无限递归 | 90 级回退到士气高扬之策 |
| 贤者自生 | 低等级实例直接修改全局资源定义，污染之后 100 级实例的持续时间 | 改成实例自己的计时覆盖，分别验证 90/100 级时长 |
| 治疗事件适配 | ActionNode 未指定治疗目标数，默认 0 会让输出治疗量为 0 | 默认 1，允许显式 1—8；目标数进入冻结序列，重复请求不能改目标数 |
| 解锁等级 | 16 个技能门槛与官方不一致 | 固定修正数据，含大星云 92、挖掘机 96、马蒂恩惩罚 96；90 级同步另做检查 |
| 吟游广域群射 ID | 源码仍引用已退役的 111，本机该行等级/职业分类为 0 | 改用本机现役 36974，25 级；同名旧行 111/15546 只作历史数据 |
| 召唤万亿核爆 ID | 源码引用非职业 LB 行 3009 | 改为本机 ClassJob27.LimitBreak3 实际引用的 4246 |

16 个等级修正在 `Tools/JobEngineBuild/headless/level-corrections.json`，各有官方链接。补充本机完整行后，16 项均有本机同等级依据（广域群射需同时纠正旧 ID）。治疗威力仍是模型威力；宠物换算沿用来源归一化，不把铃的源模型 425/212 简单替换成说明文字 400/200 后就声称实测一致。

## 各职业主要 7.x 路径

下表列源码实际存在的关键路径和仍需关注的边界。动态验证是选定状态路径，不是该职业全部技能的实机验收。每职业都另检查了 90 级对高等级技能的限制。

| 职业及官方说明 | 已找到的主要路径 | 本批验证或缺口 |
| --- | --- | --- |
| [骑士](https://na.finalfantasyxiv.com/jobguide/paladin/) | Imperator、Blade of Honor、Guardian | 新动作/等级存在；目标护盾、拦截和实际入伤尚需共同效果层 |
| [战士](https://na.finalfantasyxiv.com/jobguide/warrior/) | Primal Wrath、Primal Ruination、Damnation | 资源连段既有回归；反伤和受击治疗缺少真实入伤驱动 |
| [暗骑](https://na.finalfantasyxiv.com/jobguide/darkknight/) | Scarlet Delirium→Comeuppance→Torcleaver、Disesteem、Shadowed Vigil | 动态跑通新三连消耗；HP 阈值回复、破盾回报未据此验收 |
| [绝枪](https://na.finalfantasyxiv.com/jobguide/gunbreaker/) | Reign of Beasts→Noble Blood→Lion Heart、Fated Brand、7.4 血壤扩容 | 动态验证血壤赋予后续资格并消耗；大星云等级已修 |
| [白魔](https://na.finalfantasyxiv.com/jobguide/whitemage/) | Sacred Sight→Glare IV、Medica III、Divine Caress | 动态验证准备层消耗及本批 HoT/铃修复；受击触发和真实群盾仍有缺口 |
| [学者](https://na.finalfantasyxiv.com/jobguide/scholar/) | Baneful Impaction、Concitation、Seraphism→Manifestation/Accession | 动态验证炽天附体替换、治疗和秘策修复；应急转盾、逐人盾值及仙女持续治疗不完整 |
| [占星](https://na.finalfantasyxiv.com/jobguide/astrologian/) | Astral/Umbral Draw 新抽卡、Oracle、Helios Conjunction、Sun Sign | 动态验证占卜→Oracle；卡牌目标、同义状态和 HP 阈值治疗需效果层 |
| [贤者](https://na.finalfantasyxiv.com/jobguide/sage/) | Psyche、Eukrasian Dyskrasia、Eukrasian Prognosis II、Philosophia | 修正等级实例污染；源模型明确只追踪一份单盾，逐目标覆盖/破盾机制不完整 |
| [武僧](https://na.finalfantasyxiv.com/jobguide/monk/) | Fury 系统及升级三连、Fire/Wind's Reply | 动态验证红莲极意→Fire's Reply；队伍成员攻击触发仍需真实队伍事件 |
| [龙骑](https://na.finalfantasyxiv.com/jobguide/dragoon/) | 新 Life of the Dragon 入口、Rise of the Dragon、Starcross | 静态路径/等级确认；跳跃位移和实际命中窗口需原生适配 |
| [忍者](https://na.finalfantasyxiv.com/jobguide/ninja/) | Kazematoi、Higi→升级通灵、Kunai's Bane、Tenri Jindo | 资源定义、消费及替换存在；印的移动取消与输入时序需真实输入验证 |
| [武士](https://na.finalfantasyxiv.com/jobguide/samurai/) | Tendo 系列、Gyofu、Zanshin | 动态验证意气冲天→Zanshin；多目标实际命中/背侧条件仍需世界状态 |
| [钐镰](https://na.finalfantasyxiv.com/jobguide/reaper/) | Sacrificium、Executioner 两层、Perfectio | 源码有完整新状态路径；没有声称全套爆发已逐次实机验证 |
| [蝰蛇](https://na.finalfantasyxiv.com/jobguide/viper/) | Rattling Coil、Reawaken、Legacy、Ouroboros | 动态验证蛇灵气→免费再觉醒；背侧/距离使用真实目标条件尚未接管 |
| [吟游](https://na.finalfantasyxiv.com/jobguide/bard/) | Heartbreak Shot、Resonant Arrow、Radiant Encore | 动态验证纷乱箭→Resonant Arrow，修正旧 ID；Warden's Paean 未在可执行源动作中实现 |
| [机工](https://na.finalfantasyxiv.com/jobguide/machinist/) | Double Check、Checkmate、Excavator、Full Metal Field | 动态验证回转飞锯→挖掘机，修正等级；机器人缩放仍有近似值 |
| [舞者](https://na.finalfantasyxiv.com/jobguide/dancer/) | Last Dance、Finishing Move、Dance of the Dawn | 动态验证百花争艳→Finishing Move；舞伴反馈和队伍资源需实际队伍事件 |
| [黑魔](https://na.finalfantasyxiv.com/jobguide/blackmage/) | Astral Soul→Flare Star、High Thunder、Retrace、7.x 元素/回蓝规则 | 动态验证 6 次 Fire IV 累积后 Flare Star 清空；源码部分回蓝应用时点仍标 TODO |
| [召唤](https://na.finalfantasyxiv.com/jobguide/summoner/) | Solar Bahamut、Luxwave、Lux Solaris、Necrotize、Searing Flash | 动态验证召唤后自动宠物攻击与治疗准备消耗；修正职业 LB ID，宠物原生执行仍未接管 |
| [赤魔](https://na.finalfantasyxiv.com/jobguide/redmage/) | Grand Impact、Vice of Thorns、Prefulgence、7.4 魔连击调整 | 动态验证促进→Grand Impact；实际射程、目标位置和队伍增益需适配 |
| [绘灵](https://na.finalfantasyxiv.com/jobguide/pictomancer/) | 画布、Hyperphantasia、Rainbow Bright、Madeen、Star Prism | 动态验证星空赋予/星棱消耗及新增治疗；地面站位判定仍需世界坐标 |

## 仍缺少的机制，不等于再抄一份职业技能表

1. **真实友方目标和护盾所有权**：SCH/SGE 每个人的盾量、覆盖/互斥、暴击盾、应急转治疗、传盾；源模型的一个状态图标不能代替这些效果。
2. **入伤触发接口**：铃的一秒触发限制、提前破 Divine Caress、血仇类反击、坦克受击治疗/HP 阈值、破盾获得资源。需要把已结算的伤害、吸收和目标身份交给职业内核，防重复触发；不能拿任意定时器模拟受击。
3. **治疗特殊路径**：Fey Union 目前扣精灵量谱却缺治疗 tick；仙女自动选目标、应急战术完整治疗转换、Essential Dignity 按目标 HP 的倍率等仍不足。
4. **位置与队伍事件**：真实背侧、射程、地面区域、位移/打断、舞伴和队伍攻击触发；输出治疗目标“数量”还没有友方对象身份，不能直接写入八人的 HP。
5. **版本和数值**：统一适配本机条件说明/特性等级；不能把 100 级说明值用于 90 级龙诗。HoT 的治疗增益分类/快照、宠物缩放、部分应用延迟和黑魔回蓝确认时点仍需观测校准。
6. **原生接管**：本批模型在游戏进程内执行，但仍未成为全部真实角色效果的唯一写入者。已有原生治疗/MP 服务继续拥有原来的路径；不能把本批模型通过说成全职业原生战斗已完成。

后续应扩展共同的目标/入伤/护盾/队伍事件适配层，让现有职业状态机消费这些事件；无需把 21 个职业从头手写一次。

## 验证与可复查产物

- `Builds/Post70Audit/engine-tests.json`：扩展后的实际 Jint 执行检查，包含全部职业和选定 7.x 前置状态/消费/效果路径。
- `Builds/Post70Audit/results/post70-native-final.trx`：原生载荷隔离、修正数据及既有 MP/响应所有权回归。
- `Builds/Post70Audit/native-core-final-validation.json`：最终游戏进程内的 22 模型执行与 94 个 90 级技能门槛检查；该命令不写角色属性/HP。
- `Evidence/native-online/post70-rule-audit-followup-20261025.json`：本批最终部署、哈希、测试数量及状态比对。普通模式全副本、全部职业真实效果和国服数值校准仍保持未验收。
