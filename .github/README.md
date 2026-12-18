# 塔塔露帮手 1.0

**[下载 Windows 完整包](https://github.com/florence130/Moniqi.Practice/releases/latest/download/Moniqi-Practice-Windows.zip)**　·　[更新说明](https://github.com/florence130/Moniqi.Practice/releases/latest)　·　[使用手册](../Tools/PracticeConsole/首次使用.txt)　·　[反馈问题](https://github.com/florence130/Moniqi.Practice/issues)

塔塔露帮手是一款基于卫月框架和 [AnoMech](https://github.com/anomek/AnoMech) 开发的 FF14 国服副本练习工具。进了旅馆房间，就能用熟悉的游戏界面和技能栏练习**绝龙诗、绝伊甸**，也可以去**木人练习场**打循环。

比如今晚开荒龙诗 P3，想提前熟悉自己的站位，直接选 **P3 尼德霍格** 就能开练。一个人可以练，喊上两三个队友也行，剩下的位置由塔塔露 AI 补齐。

## 使用前请留意

- 这是非官方第三方工具。使用前请了解游戏规则和账号风险。副本机制、技能手感和伤害数值可能与正式副本有差异。
- 游戏更新后，请先检查帮手是否已适配。版本不匹配时继续使用旧插件，可能导致卫月或游戏崩溃。
- **练习登录** 会打开配套的 XIVLauncherCN 启动器。请在启动器里登录自己的游戏账号，无需把密码交给帮手。进入游戏可能消耗游戏时长。
- 请避免公开直播练习过程，也请遵守各社区对第三方工具的规定。发截图反馈问题时，请遮住角色名、房间邀请码和个人配置。

## 第一次使用

1. 点页面顶部的 **下载 Windows 完整包**，将 `Moniqi-Practice-Windows.zip` 全部解压到一个新文件夹。打开 `MoniqiConsole.exe`，旁边的 `tataruhelper.zip` 保持原样，插件已经包含在内。
2. 在控制台左侧点 **环境设置**，确认游戏路径指向国服安装目录下的 `game\ffxiv_dx11.exe`。更新源留空，点 **一键检查更新**，等组件安装完成。
3. 点 **练习登录**，登录角色并进入旅馆房间。等控制台右上角显示 **已连接**。
4. 在 **副本练习** 里选择副本，将 **入口分组** 设为 **阶段开场**，选好 **起始阶段** 后点 **进入场地**。使用塔塔露 AI 时，小队阵容建议选 **推荐**。
5. 点 **开始练习**。在游戏聊天框输入 `/tataruhelper` 打开面板，准备好了再点 **开始倒计时**。副本倒数 15 秒开战，木人练习直接开始。

## 练机制、打循环、看战绩

团灭后会自动回到你选的开场，等你重新倒计时。还没打完就想重来，可以在游戏面板里点 **返回所选开场**。

- **再跑一次相同的点名**　回到桌面控制台，在 **副本练习** 里点 **锁定本轮**。跑熟了，点 **换点名** 试试另一组。
- **练自己的职业**　绝龙诗同步到 90 级，绝伊甸同步到 100 级。帮手按副本等级模拟技能和伤害，支持手动操作 21 个标准战斗职业。AI 可选职业以控制台为准。
- **复盘刚才那一把**　在 **战绩历史** 里选中一局，查看八人的输出。点 **战斗记录** 可以按时间查看本局事件。

## 和队友一起练

先把帮手更新到相同版本，各自进入旅馆。打开 **联机房间**，填一个队友认得出的联机角色名。

1. **房主** 填入队友能直连的 IPv4 地址和端口，点 **创建房间**，把完整邀请码私发给队友。
2. **队员** 把邀请码粘到右侧的 **房间邀请码** 一栏，点 **加入房间**。
3. 大家确认职业和站位，分别点 **锁定位置**。房主选好副本和阶段，点 **开始**。等全员进场后，由房主在游戏里开倒计时。

## 更新和常用设置

<details>
<summary><strong>已经装过旧版，怎么更新？</strong></summary>

在 **环境设置** 里点 **一键检查更新**。从 0.x 升级时，如果控制台自动重启，请在新窗口里再点一次。旧版无法自动更新时，可以重新下载顶部的完整包，解压到新文件夹。

首次升级到 1.0 后，请重启练习客户端。原有设置和龙诗进度会一并迁移。插件显示名为 **塔塔露帮手**，卫月加载名为 `tataruhelper`。旧命令 `/moniqi` 仍可使用。

</details>

<details>
<summary><strong>怎么让 Cactbot 报点、显示时间轴？</strong></summary>

1. 在本机 ACT 的 OverlayPlugin 中开启 WebSocket 服务，准备好 Cactbot 的 `raidboss` 悬浮窗。
2. 回到帮手的 **环境设置**，核对 **ACT WebSocket 地址**。默认是 `ws://127.0.0.1:10501/ws`，端口以 ACT 实际显示为准。
3. 勾选 **Cactbot 语音播报** 和 **同步时间轴**，点 **重载 cactbot**。在 `raidboss` 里开启音频和语音，进一局练习确认时间轴和声音。

</details>

<details>
<summary><strong>怎么在 ACT 悬浮窗里看练习 DPS？</strong></summary>

1. 在帮手的 **环境设置** 里勾选 **同步练习 DPS**，样式先选 `bars`，点 **复制地址**。
2. 在 ACT 的 OverlayPlugin 里新建 `MiniParse` 悬浮窗，把地址粘到 URL 栏并重载。
3. 回到帮手点 **预览测试**。看到 25 秒的示例数据，就可以进场试了。

练习数据不会写入 ACT 主表。`bars` 和 `compact` 在本机显示，在线样式可能读取练习名和伤害数据。

</details>

## 开源与致谢

副本模拟部分基于 Anomek 的 [AnoMech](https://github.com/anomek/AnoMech) 修改，原始提交为 `5d5dce2309efafae0338099e17f0fd5007eddf04`。[修改后的源码](../Native/Runtime) 以 [AGPL-3.0-or-later](../Native/Runtime/LICENSE.md) 许可发布，插件包内保留了上游许可和署名。

[第三方组件声明](../Tools/PracticeConsole/THIRD-PARTY-NOTICES.txt)　·　[构建与开发文档](../README.md)　·　[验证记录](../Sources/DEVELOPMENT-HANDOFF.md)　·　[插件索引](https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/dalamud-repo.json)
