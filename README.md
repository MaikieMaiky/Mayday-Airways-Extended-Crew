# Extended Crew · Mayday Airways 8 人联机

把《Mayday Airways》的机组扩展到 **最多 8 人，含房主**。房主可以在暂停菜单里调整人数，游戏沿用原版任务、难度和存档格式。

**0.3.1 预览版**　·　Windows x64　·　Steam 正式版 1.0.4　·　Build 27206478

> 已在独立游戏副本中用一名本地房主和 7 条模拟连接验证玩家生成、返舱、补位及座位和物品归属。真人 8 人联机、未安装 Mod 的好友加入、语音和整趟航班仍待实测。建议先在好友房试用。

[更新记录](CHANGELOG.md) · [安装](#安装) · [常见问题](#常见问题) · [更新与卸载](#更新与卸载) · [项目来源](#项目来源)

## 谁需要安装

| 你的角色 | 如何使用 |
| --- | --- |
| 房主 | 安装一次，从 Steam 启动。建房后按 **Esc → 房间人数上限**，选择 1～8 人，默认 8 人。 |
| 想直接加入的好友 | 使用和房主相同的游戏版本，先尝试通过 Steam 邀请加入。原版界面只展开 4 个平板头像，结算最多显示 6 人。 |
| 想看完整名单的好友 | 安装与房主相同的包，可使用扩展的暂停名单、平板头像和结算卡。人数仍由房主控制。 |

超过 4 人后，插件会在玩家加入或返回机舱时检查出生点。如果两人位置重叠，房主会尝试将新到的玩家移到附近有地面、无障碍的空位。通道受阻时最多重试 1.25 秒，仍找不到空位就保留原位。玩家离开出生点后停止重试。已就座、拴绳、被拖拽、死亡和观战的玩家会跳过这一步。

## 安装

1. 完全退出游戏。从[下载页](https://mayday-extended-crew.humaneplum512.chatgpt.site/)获取 `ExtendedCrew-0.3.1-win-x64.zip`。也可以从 [GitHub Releases](https://github.com/MaikieMaiky/Mayday-Airways-Extended-Crew/releases) 获取同名附件。GitHub 的 **Source code** 压缩包仅用于开发。
2. 将 ZIP 解压到游戏目录以外的独立文件夹。安装成功并关闭安装器后，可以删除下载的 ZIP 和解压文件夹。
3. 双击 **ExtendedCrew.Setup.exe**，核对自动找到的游戏目录。也可在 Steam 库右键游戏，选择 **管理 → 浏览本地文件**，然后用安装器的「浏览」选择包含 `MaydayAirways.exe` 的文件夹。
4. 点击「安装模组」并确认。完成后从 Steam 启动游戏，在好友房按 Esc 确认人数选择器已出现。英文界面显示 **Player Limit**。

习惯 PowerShell 的玩家也可在解压目录运行下面的命令，按提示粘贴游戏路径。

```powershell
.\Setup.ps1
```

安装脚本会核对游戏版本，遇到已有的加载器、插件或同名文件时停止。**遇到冲突请勿直接覆盖文件。** 当前安装包面向未安装其他 Mod 的游戏目录，不适用于 Demo。

<details>
<summary>PowerShell 无法运行脚本时，如何手动安装？</summary>

先确认是上面列出的游戏版本，目录里没有 MorePlayer、Mayday Unlock、BepInEx、MelonLoader 或其他 Doorstop 加载器。将解压包中 `payload` 里面的内容按下面的层级复制过去。手动复制会跳过安装器检查，遇到任何覆盖提示请取消。

```text
Mayday Airways/
├── MaydayAirways.exe              原有游戏程序
├── MaydayMods/
│   └── ExtendedCrew.dll
├── ExtendedCrew.Updater.exe
├── ExtendedCrew.Uninstall.exe    安装后可直接用于卸载
├── MaydayModLoader.dll
├── winhttp.dll
├── .doorstop_version
└── doorstop_config.ini
```

手动复制或从 0.2.0 更新后，首次启动时会补齐卸载程序和当前 Windows 用户的应用记录。无需修改 `MaydayAirways_Data`，也无需额外安装 BepInEx。

</details>

## 常见问题

| 现象 | 先检查这里 |
| --- | --- |
| Esc 菜单没有人数设置 | 确认自己是房主并已建房。检查游戏目录的 `ExtendedCrew.log` 是否有 `READY 0.3.1`，以及 `MaydayModLoader.log` 是否有加载错误。 |
| 选择了 8 人，第 5 人仍然进不来 | 在房主的 `ExtendedCrew.log` 中查找 `Steam lobby seats confirmed: 8`。如果没有，记录前后的警告。该日志仅确认大厅容量，实际连接还要经过游戏服务端。 |
| 把上限调低后，已有玩家仍在房间 | 已加入的人会留下。人数降到上限以下后才会开放新名额。 |
| 结算名单仍然只有 6 人 | 确认本机也安装了插件。结算数据不完整或成员身份不匹配时，会保留原版显示。 |
| Steam 更新后无法加载 | 核对游戏版本和 Build。请等待适配版本，避免用旧版文件覆盖新版游戏。 |

反馈问题时请附上游戏 Build、Mod 版本、房主或客机、实际人数、复现步骤和相关日志片段。公开提交前请遮盖 Steam ID、房间口令、好友昵称和本机路径。

## 更新与卸载

**从 0.1.0 手动升级**时，请先退出游戏，用 0.1.0 原安装包执行下面的卸载命令，再安装 0.3.1。0.2.0 用户可通过预览通道更新。若曾安装过编号错误的早期测试包，请先用对应的旧安装器卸载。

从 0.2.0 起，房主和客机均可打开 **Esc → 模组更新**。英文界面显示 **Mod updates**。

1. 默认启动时检查稳定版。点击「通道」可包含预览版，点击「启动检查」可关闭自动检查。也可以随时按「检查更新」。
2. 有兼容新版时，先看版本号和更新说明。只有点击「下载并在退出后安装」才会开始下载。关闭面板不会取消已确认的下载。
3. 看到「已就绪」后可继续玩，在 12 小时内正常退出即可。请等待更新助手结束再启动游戏。下次打开更新面板可查看结果。

检查通过 GitHub 公开接口完成，无需提供个人令牌。更新助手只请求版本和发布文件，不上传 Steam 身份、日志或存档。网络不可用或限流时可以继续玩。若要首次启动前禁用检查，在游戏根目录新建 `ExtendedCrew.update.cfg`，写入一行 `autoCheck=false`。第二行可选 `channel=preview`。

更新器根据本项目 GitHub 发布页提供的文件大小和 SHA-256 校验清单与安装包。自动更新同步替换插件、更新助手与卸载程序，并刷新 Windows 版本信息。游戏程序集或共享加载器不匹配时请手动安装兼容包。发生异常时先看游戏根目录的 `ExtendedCrew.log`。若提示手动恢复，请完全退出游戏，在 `ExtendedCrew-Update` 最近一次备份中将 `ExtendedCrew.dll.previous` 恢复到 `MaydayMods/ExtendedCrew.dll`，将 `ExtendedCrew.Updater.exe.previous` 恢复到根目录的 `ExtendedCrew.Updater.exe`。如果有 `ExtendedCrew.Uninstall.exe.previous`，将其恢复到根目录的 `ExtendedCrew.Uninstall.exe`。仅恢复实际存在的备份，先保留当前文件。恢复完成后移走该目录下的 `status.txt`。

上次没有发现新版时，6 小时内重复启动会跳过同一通道的检查，仍可手动检查。若 GitHub 限流，面板会显示可以重试的本地时间。在此之前手动检查也不会重复联网。

### 卸载模组

**安装成功后可以删除 ZIP 和解压文件夹。** 任选一个入口即可卸载。

- 打开 Windows **设置 → 应用 → 已安装的应用**，搜索 **Extended Crew**，选择「卸载」。
- 打开游戏目录，双击 `ExtendedCrew.Uninstall.exe`。
- 游戏内按 **Esc → 模组更新 → 退出后卸载**。在弹出的 Windows 窗口确认，若未看到窗口请按 Alt + Tab。保留窗口并正常退出游戏，等待时可以取消。请在 12 小时内退出。

默认保留人数和更新设置。取消勾选时，两份设置会移入备份，重新安装后使用默认值。更新进行中请先等待更新结束。只有卸载程序缺失时才需要重新获取同版本安装器。手头有解压文件夹的用户也可以用下面的命令，追加 `-ResetSettings` 可将设置移入备份。

```powershell
.\Setup.ps1 -Uninstall
```

卸载会检查文件是否被改动，将匹配的文件移入游戏目录下的 `ExtendedCrew-disabled-…` 备份文件夹，保留日志，并移除当前用户的 Windows 卸载项。如果还有其他插件使用共享加载器，加载器留在原位。

## 开发与计划

- **本版**　支持在房间内调节人数，扩展机组界面，保留原版通信协议。
- **下一步**　验证真人混合联机，并验证两次公开发布之间的更新流程。

本地构建需要 Windows、PowerShell 7、.NET SDK、.NET Framework 4.8 开发包和对应版本的 Steam 游戏。克隆仓库后在项目根目录运行以下命令，按提示输入游戏目录。

```powershell
.\Build.ps1
.\tests\Test-Release.ps1 -Local
.\Build-Site.ps1
```

构建产物位于 `dist/local/`。游戏程序集仅在本地编译时引用。仓库中的 `CONTRIBUTING.md` 记录了分支、打包和测试流程。测试插件 `SmokeProbe.dll` 仅用于独立游戏副本。

## 项目来源

这是独立社区项目，与游戏开发商及原 Mod 作者没有隶属关系。

- 基于 [benzikod / MorePlayer 1.0.10](https://github.com/benzikod/Mayday-Airway-MorePlayerMod/tree/33d6667c99db19d5b87a6ca7a4a2ac95512d2f2d) 二次开发，沿用 [Apache License 2.0](LICENSE)。改动说明见 [NOTICE](NOTICE.md)。
- 加载器使用 [Unity Doorstop 4.5.0](https://github.com/NeighTools/UnityDoorstop/releases/tag/v4.5.0)。发布包附带其独立许可证和对应源码。
- 玩家需自行拥有 [Steam 正式版游戏](https://store.steampowered.com/app/5460910/Mayday_Airways/)。发布包不包含游戏程序、游戏程序集或美术资源。
