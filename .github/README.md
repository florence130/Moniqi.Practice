# 塔塔露帮手 1.0

**[下载 Windows 完整包](https://github.com/florence130/Moniqi.Practice/releases/latest/download/Moniqi-Practice-Windows.zip)**  ·  [更新说明](https://github.com/florence130/Moniqi.Practice/releases/latest)  ·  [首次使用](../Tools/PracticeConsole/首次使用.txt)  ·  [Build and verification](../README.md)

塔塔露帮手是一个FF14国服的模拟器工具，工具由Anomech等开源的卫月框架插件集成，可在旅馆环境下练习原生模拟的副本。

## 注意事项

1. 这是非官方的第三方工具，模拟结果可能与正式副本有差异，且随游戏版本更新使用旧版工具可能会造成游戏触发卫月框架的崩溃；
2. 本工具使用了卫月框架，使用前请了解游戏规则和风险，避免公然使用工具进行直播/截图并公开在社区等操作；
3. 需要确认工具和游戏版本，及时更新至最新版本，并通过控制台的”练习登录“进行登录，该登录模块走的是卫月框架登录的入口，不会收集您的数据，可以放心使用；
4. 请不要在不合适的地方传播本工具，以免出现不必要的麻烦。


## 塔塔露帮手的好处

1. 塔塔露帮手允许您单人或组队练习当前已经支持的副本，副本会自动同步到对应等级，其他位置将会由内置的AI机器人替代；
2. 塔塔露帮手内置了战斗系统框架和循环，并做了数值适配，但不保证手感或表现与原版一致；
3. 可以随时重开或指定阶段，支持act的cactbot和dps悬浮窗。


## 第一次使用

1. 下载并完整解压 `Moniqi-Practice-Windows.zip`。打开 **MoniqiConsole.exe**，保留旁边的 `tataruhelper.zip`。
2. 在 **环境设置** 确认国服 `game\ffxiv_dx11.exe`，点 **一键检查更新**。默认更新源留空。
3. 点 **练习登录**，自行登录并进入旅馆房间。等控制台连接后，从 **副本练习** 选择副本、入口和阶段，点 **进入场地**。
4. 准备好职业、站位和小队后，选择开场。输入 `/tataruhelper` 打开游戏内面板，点 **开始倒计时**。15 秒后开战。团灭会回到所选开场，等待再次倒计时。木人直接开始。

插件显示名称为 **塔塔露帮手**，卫月加载标识为 `tataruhelper`。保留 `/moniqi` 兼容命令。旧控制台如已自更新，请在重启后再点一次 **一键检查更新**。首次更名后请重新启动练习客户端。若旧版无法更新，可直接下载 Windows 完整包。无需再装一份插件。

## 联机、复盘和悬浮窗

- **联机房间**　全员使用相同版本。房主填写队友可直连的 IPv4 地址和端口，创建房间并私发完整邀请码。队员加入后确定职业、锁定位置。房主选择副本与阶段并开始入场，全员就位后由房主倒计时。
- **战绩历史**　查看八席输出、本局事件和过往练习。使用固定种子复现点名，换一组点名时可点 **换点名**。
- **Cactbot**　开启本机 ACT 的 OverlayPlugin WebSocket 服务与 raidboss 页面。在 **环境设置** 核对地址，默认 `ws://127.0.0.1:10501/ws`。选择语音和时间轴，重载 cactbot，并在 raidboss 启用音频与语音。
- **ACT 练习 DPS**　勾选 **同步练习 DPS**，先选本地 `bars`。点 **复制地址**，粘贴到 ACT 的 MiniParse 悬浮窗 URL，重载后点 **预览测试**。在线样式可能读到练习名和伤害数据。

## Source and distribution

2026-12-18 JST · The desktop provisions a dedicated practice profile for the supported CN client. A changed executable needs its own compatibility verification. The [plugin index](https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/dalamud-repo.json) contains the single `tataruhelper` identity. [DEPRECATED] The old `Moniqi.Practice` loader name is accepted only for migration. Existing URLs, the desktop executable name and local IPC contracts remain stable.

The native simulator is a source fork of [Anomek's AnoMech](https://github.com/anomek/AnoMech) at `5d5dce2309efafae0338099e17f0fd5007eddf04`. The modified source is in [Native/Runtime](../Native/Runtime) under [AGPL-3.0-or-later](../Native/Runtime/LICENSE.md). The plugin includes the upstream license and attribution. See [third-party notices](../Tools/PracticeConsole/THIRD-PARTY-NOTICES.txt) and the [verification ledger](../Sources/DEVELOPMENT-HANDOFF.md).
