# Moniqi Practice

Moniqi maintains the Windows practice console and the CN practice plugin. The native simulator is a source fork of Anomek's AnoMech at commit `5d5dce2309efafae0338099e17f0fd5007eddf04`. The plugin is built from the source under `Native/Runtime`. Its upstream license and attributions are retained in the repository and plugin package. Changes from the upstream project can be reviewed and integrated independently of CN compatibility releases.

## Windows player download

The [Moniqi Dalamud plugin repository](https://raw.githubusercontent.com/florence130/Moniqi.Practice/updates/dalamud-repo.json) lists the public plugin release. The Windows console registers this index for the dedicated practice login and records it as the plugin source. One-click repair also updates existing installations that stored the ZIP download URL as their source.

For a local source build, run `Tools/build-practice-console.ps1`, then open `启动模拟器.cmd`. The root aliases `启动机制工作台.cmd` and `启动龙诗模拟器.cmd` launch the same Windows executable in `Builds/PracticeConsole/`.

The player distribution is `Moniqi-Practice-Windows.zip` under Releases (and mirrored under `packages/<sha256>/` on the `updates` branch). Extract the complete archive on any drive (including single-drive `C:\` systems) and open `MoniqiConsole.exe` (`塔塔露帮手`). Select or confirm the auto-detected game executable under 环境设置 and click 一键检查更新. The console checks the selected game against the publisher's per-build manifest, provisions the matching Dalamud framework, portable x64 `.NET 10` runtime, launcher configuration (`GamePath` + `InGameAddonEnabled`), `Moniqi.Practice` plugin (`0.8.7.0`), and in-place console self-updates with HTTPS mirror fallbacks and full SHA-256 verification. Both 练习登录 and 免登录启动 inject the verified sandboxed Dalamud framework automatically. The control badge 练习控制已连接 requires a reply from the in-game plugin.

The 0.8.2.0 diagnostic baseline could identify a practice startup failure on the November 25 CN build. It has no verified arena entry on that build. Check the release notes for the client version and field status of each download.

The 0.8.5.0 source candidate was built for CN build `2026.11.25.0000.0000` and framework `15.0.4.2`. Once Dalamud loads the plugin, a failed game, framework or heartbeat check leaves the console connected for diagnostics. The badge reads 插件已连接 · 练习待适配. Detailed initialization errors are in the practice log. Practice actions become available after compatibility checks and runtime initialization succeed. The new client still needs heartbeat qualification and an in-game entry and return.

## Checking a client update

Run `Tools/check-practice-compatibility.ps1 -GameExecutable <full-path-to-ffxiv_dx11.exe> -FrameworkDirectory <framework-directory>` in PowerShell. It reads the installed game, the selected framework and Moniqi's checked-in compatibility data. Each row shows the expected and observed values. The plugin manifest accepts any game date. When a patch changes only the date and the executable still matches, the new console can install or reuse the same plugin and framework even without a feed entry for the new date. Native startup checks the game and framework binaries once during preflight. Packages made for a specific date retain their original scope. A changed executable requires verification against the new build. The report can be run before compiling the simulator. It does not launch the game.

The desktop checks the installed components individually. A new feed revision or a change to an appearance dependency can reuse the installed practice plugin if its published files match. A changed plugin manifest or damaged file triggers a verified package update that preserves the launcher's plugin identity. The package builder checks the framework before compiling native code.

## Building a version

Use PowerShell on Windows with Git, the .NET 10 SDK, and the CN framework files matching `Native/Runtime/AnoMech/Cn/cn-client-build.json`. Pass the local framework directory to `Tools/build-practice-console.ps1`. The builder verifies framework file hashes and generates the plugin package, the portable Windows distribution, and a release manifest for the specified game build.

The default build uses `florence130/Moniqi.Practice` for the plugin homepage, per-game manifests on `updates`, and downloads from GitHub Releases. Moniqi provides its own installed plugin manifest. The package includes the upstream license and attribution in `LICENSE.AnoMech.md` and `NOTICE.txt`. Publish the Windows ZIP and `Moniqi.Practice.zip` as release assets under the tag `v<four-part assembly version>`. Upload the matching `practice-updates/<game-build>.json` to the root of the `updates` branch after the asset is accessible. Preserve older client manifests. The public feed and assets must be readable by a fresh player installation. Keep diagnostic builds labeled with their actual field status. Record the source commit, binary identities, and field entry/exit result with the release.

The version in `Tools/AnoMechReuse/integration/SinglePath.targets` identifies the plugin. The framework is pinned by the CN client contract. `Tools/PracticeConsole/appearance-packages.json` sets the versions and archive hashes for the two supported appearance plugins. The packed job engine is included in the source baseline so normal plugin builds do not require regenerating the job data.
