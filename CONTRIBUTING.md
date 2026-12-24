# 开发与发布

## Git 约定

- `main` 保存可构建的源码。功能分支使用 `feat/…`，修复分支使用 `fix/…`，合入前检查差异并运行本地包测试。
- `upstream` 用于读取原项目。初始基线为 MorePlayer `33d6667`。同步时先比较差异，尤其留意网络容量与原生 UI 的变化。
- `origin` 留给本项目自己的 GitHub 仓库。首次公开时只推送 `main` 和指定的本项目标签。不要批量推送上游标签或镜像整个仓库。
- 使用 `v主版本.次版本.修订号` 附注标签。已公开的标签和安装包保持不变，修复用新版本号。预览版与稳定版使用不同的版本号，测试包的 `ReleaseChannel` 为 `preview`。

## 本地构建

在仓库根目录运行 PowerShell 7，输入包含游戏 EXE 的目录。

```powershell
$game = Read-Host 'Steam 游戏目录'
.\Build.ps1 -GameDir $game
.\tests\Test-Release.ps1 -Local
dotnet build tests -c Release "-p:GameDir=$game"
git diff --check
```

`Release.props` 管理版本、通道、Steam Build 和游戏程序集 SHA-256。游戏更新后须重新检查运行时版本判断、反射字段、联机入口与 UI 布局。构建会验证游戏程序集并下载、校验固定版本的 Doorstop。共享加载器目录内的旧打包脚本仅供上游参考。

### 测试层次

1. 包检查核对所有文件、版本和校验值，禁止把游戏 DLL、测试探针、存档、私钥或本机配置放进发布包。
2. 只在隔离副本中用 `SmokeProbe`。它需要游戏目录的 `ExtendedCrew.test-only` 标记，使用空的离线菜单模拟成员，结束时退出游戏。不要在正常联机目录或测试用户的安装包中加入这个插件。不要开 batchmode，游戏在该模式下不会创建菜单 UI。副本仍可能共享 Windows 用户设置。
3. 真人测试依次验证 4、5、8 人和第 9 人拒绝，至少包括一名原版客机。检查邀请、重连、返舱、座位、语音、安全绳、死亡、观战和整局结算。分别记录房主和客机的结果。
4. 用干净的测试目录验证安装、重复安装冲突、卸载和共享加载器保留。

## 发布检查

更新 `Release.props`、`CHANGELOG.md` 和 README，完成测试后提交并创建对应附注标签。以下命令只在本地运行，不会创建 GitHub Release。

```powershell
$version = ([xml](Get-Content .\Release.props -Raw)).Project.PropertyGroup.Version
git tag -a "v$version" -m "Extended Crew $version"
.\Build.ps1 -GameDir $game -Release
.\tests\Test-Release.ps1
```

标签已经存在时直接检出对应提交再构建。发布构建要求工作区干净，且当前提交与指定标签一致。发布前检查 `dist/` 中这一版的三个文件。仅把它们附加到同一个 GitHub Release，不上传整个 dist。预览版标成 Pre-release。

| 文件 | 用途 |
| --- | --- |
| `ExtendedCrew-<版本>-win-x64.zip` | 玩家解压安装，内含说明、许可、第三方源码和加载文件 |
| `ExtendedCrew-<版本>-win-x64.zip.sha256` | 手动核对传输完整性 |
| `update.json` | 供后续下载页和更新器读取的版本清单 |

## 下载页和更新器的约定

页面和客户端从项目自己的 GitHub Releases 读取同一份 `update.json`。清单只包含本次发布的文件名，不包含可任意指定的下载地址。仓库公开并确定地址后，再在两端绑定该仓库。当前尚无在线更新服务。

- 仅识别本项目的产品标识和支持的清单格式。核对标签、版本、通道、系统、游戏版本及程序集哈希。默认只向稳定版玩家推荐兼容的稳定版，预览版由用户选择。
- 页面显示安装包版本、支持的游戏 Build、大小、更新记录和校验值。找不到兼容版本时明确提示，不提供失效按钮。
- 游戏内先展示更新说明并征得确认。通过固定来源获取文件，验证版本、完整性以及发布者签名后，退出游戏再替换。安装器保留用户配置和其他 Mod，失败时回退。离线或检查失败时仍可正常游戏。
- 当前 SHA-256 用于校验文件完整性。发布者签名、签名验证、回退及更新 UI 仍待开发，完成前继续手动更新。
