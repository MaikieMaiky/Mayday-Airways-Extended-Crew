# Extended Crew 0.1.0 · 8 人联机测试版

适用 Windows x64 Steam 正式版 Mayday Airways 1.0.4，Build 27206478。基于 MorePlayer 1.0.10。默认上限 8 人，包括房主，范围 1～8 人。保留原版难度、座位、道具数量和存档格式。

## 安装与卸载

退出游戏。把发布包解压到独立目录，保留 payload 文件夹，在解压目录打开 PowerShell。可在 Steam 的「管理 → 浏览本地文件」里确认游戏路径。

```powershell
.\Setup.ps1 -GameDir 'E:\Steam\steamapps\common\Mayday Airways'
```

安装脚本检查游戏程序集哈希和常见加载器冲突。已经安装 MorePlayer、Mayday Unlock、BepInEx 或 MelonLoader 时，请先确认原有安装方式，避免直接覆盖。只使用一个扩员插件。安装器拒绝覆盖现有文件。若 Windows 禁止运行脚本，可以在确认版本一致、无加载器且没有同名文件的干净目录中，把 payload 内的五个文件按原目录层级复制到游戏根目录。遇到替换提示请取消。

从 Steam 正常启动。房主建房后，按 Esc 找到「房间人数上限」或 Player Limit。调低上限会限制新连接，保留已经连接的玩家。游戏关闭时也能在游戏目录的 ExtendedCrew.cfg 中设置 maxPlayers=8。

卸载请退出游戏，用同一发布包运行以下命令。

```powershell
.\Setup.ps1 -GameDir 'E:\Steam\steamapps\common\Mayday Airways' -Uninstall
```

卸载会核对文件内容，将插件和无人共用的加载器移入游戏目录的 ExtendedCrew-disabled-随机编号 文件夹，保留日志和用户配置。如果还有其他 MaydayMods 插件，只移动 ExtendedCrew.dll。若文件缺失或被改动，请先查明原因。

## 联机和界面

- 房主安装后，插件同步 Mirror 管理器、服务端、FizzySteamworks 和 Steam 大厅容量。建议先建好友房测试，待日志出现 Steam lobby seats confirmed 再邀请第 5 人。
- 同游戏版本的原版客户端是兼容目标。客户端安装同一包后获得扩展界面。无插件的客户端保留原版 Tab 折叠和结算最多 6 人的限制。
- 超过 4 人时，房主对检测到出生重叠的玩家尝试使用原版传送。只检查新加入和机舱重置，避开已占位置、障碍和缺少地面的候选点，找不到合适位置则保留原位。可能有短暂重叠。已就座、拴绳、死亡和观战状态不参与纠正。
- 使用游戏原生头像、语音状态和结算组件。若结算数据不完整，保留原版显示。没有改写网络消息或游戏资源文件。
- 检查游戏根目录的 MaydayModLoader.log 和 ExtendedCrew.log。READY 0.1.0 表示加载完成。人数选择值仅为目标，实际 Steam 大厅容量需看确认日志。游戏更新后若版本不符插件会停用，建议卸载并等待适配。

## 验证范围

已在独立副本启动正式版，使用模拟成员测试 Mirror 空位判定、平面碰撞场景选点、暂停菜单控件、8 → 5 → 4 人平板以及 8 人结算组件。没有用真实多人进行满员测试，也没有逐像素核验所有分辨率。

建议按顺序进行真人测试。

1. 建立私密房间，先让 4 人加入，再测试第 5 和第 8 人，观察未装插件的客户端是否能加入，检查满员后第 9 人被拒。
2. 分别检查出生、重连、复活、附近语音、驾驶座互斥、安全绳、维修、死亡和观战。
3. 在 8 人房间调低上限，确认已有玩家不掉线。再恢复 8 人，测试有人离开后可补位。
4. 完成航班和整局结算，核对姓名和死亡数。重开房间，核对人数设置持久化。

## 源码构建

在源码根目录使用 PowerShell 7、.NET SDK 和 .NET Framework 4.8 开发包运行 `./Build.ps1`，可传 `-GameDir`。构建脚本从上游获取固定版本的 Doorstop 并校验 SHA256，输出到 dist。打包仅包含加载器、插件、安装脚本、说明、许可证及 Doorstop 源码，不含游戏文件。tests 中的 SmokeProbe 仅供独立副本测试，禁止放进正常游玩的游戏目录。详见 NOTICE.md。
