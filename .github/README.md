# Moniqi Practice

Moniqi maintains the Windows practice console and the CN practice plugin. The native simulator is a source fork of Anomek's AnoMech at commit `5d5dce2309efafae0338099e17f0fd5007eddf04`. The plugin is built from the source under `Native/Runtime`. Its upstream license and attributions are retained in the repository and plugin package. Changes from the upstream project can be reviewed and integrated independently of CN compatibility releases.

## Windows player download

The player distribution is `Moniqi-Practice-Windows.zip` under Releases. Extract the complete archive and open `MoniqiConsole.exe`. Select the game executable under 安装与设置. The console checks the selected game against the publisher's per-build manifest, checks the practice plugin, framework and selected appearance components, and offers 一键检查并更新. The dedicated practice login uses the installed profile. The control badge 练习控制已连接 requires a reply from the in-game plugin.

The 0.8.2.0 diagnostic baseline could identify a practice startup failure on the November 25 CN build. It has no verified arena entry on that build. Check the release notes for the client version and field status of each download.

The 0.8.3.0 source candidate targets CN framework 15.0.4.2. The native build records the executable identity of the verified heartbeat profile independently of the target game version. A different executable requires compatibility verification. If this profile is missing, the desktop reports that practice is unavailable. The November 25 candidate has passed isolated installation and still needs a verified profile and in-game entry and return.

## Building a version

Use PowerShell on Windows with Git, the .NET 10 SDK, and the CN framework files matching `Native/Runtime/AnoMech/Cn/cn-client-build.json`. Pass the local framework directory to `Tools/build-practice-console.ps1`. The builder verifies framework file hashes and generates the plugin package, the portable Windows distribution, and a release manifest for the specified game build.

For a GitHub-bound release pass `-GitHubRepository OWNER/REPOSITORY`. This embeds the project's homepage, a per-game feed on the repository's `updates` branch, and the version-tagged plugin download. Publish the Windows ZIP and `Moniqi.Practice.zip` as release assets under the tag `v<four-part assembly version>`. Upload the matching `practice-updates/<game-build>.json` to the root of the `updates` branch after the asset is accessible. Preserve older client manifests. The public feed and assets must be readable by a fresh player installation. Keep diagnostic builds labeled with their actual field status. Record the source commit, binary identities, and field entry/exit result with the release.

The version in `Tools/AnoMechReuse/integration/SinglePath.targets` identifies the plugin. The framework is pinned by the CN client contract. `Tools/PracticeConsole/appearance-packages.json` sets the versions and archive hashes for the two supported appearance plugins. The packed job engine is included in the source baseline so normal plugin builds do not require regenerating the job data.
