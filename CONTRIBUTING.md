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
./tests/Test-Updater.ps1 -GameDir $game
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
.\tools\Sign-Release.ps1
```

标签已经存在时直接检出对应提交再构建。发布构建要求工作区干净，且当前提交与指定标签一致。发布前检查 `dist/` 中这一版的四个文件。仅把它们附加到同一个 GitHub Release，不上传整个 dist。预览版标成 Pre-release。

| 文件 | 用途 |
| --- | --- |
| `ExtendedCrew-<版本>-win-x64.zip` | 玩家解压安装，内含说明、许可、第三方源码和加载文件 |
| `ExtendedCrew-<版本>-win-x64.zip.sha256` | 手动核对传输完整性 |
| `update.json` | 更新器与未来下载页共用的版本清单 |
| `update.json.sig` | 对原始 JSON 字节生成的 RSA-3072 / SHA-256 签名，勿重新排版 |

## 签名与更新测试

待发布版本的维护者使用 PowerShell 7 运行 `./tools/Sign-Release.ps1`，先校验发布包再签名。公钥位于 `Updater/Publisher.xml`，随更新助手编译。签名私钥由本机 Windows 当前用户的 DPAPI 保护，存放于用户本地的 ExtendedCrewPublisher 目录。禁止提交或上传私钥。迁移机器前须单独做好密钥备份，换公钥需安排已有用户的信任迁移。通常的本地开发及测试不需要签名私钥。

更新助手只访问 [本仓库的发布列表](https://github.com/MaikieMaiky/Mayday-Airways-Extended-Crew/releases) 和对应附件。默认读取最近 30 个发布项中的稳定版本，最多检查 5 个较新的候选版本。使用三段式版本号，发布项的预览标志应和清单通道一致。未提供签名的旧包不能作为自动更新目标。

GitHub API 见 [发布列表](https://docs.github.com/en/rest/releases/releases) 与 [发布附件](https://docs.github.com/en/rest/releases/assets)。签名验证使用 [.NET RSA.VerifyData](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.rsa.verifydata?view=netframework-4.8.1)。

本地更新测试使用临时测试密钥和下一个补丁版本的模拟包，检查错误签名、篡改、版本与通道筛选、目录穿越、替换中断与回退、配置和其他插件保留。测试目录位于 dist/test-随机编号。游戏程序集仅供本机测试，不能发布。正式发布前还要用两个真实签名版本验证线上下载、正常退出、重新启动和更新结果。

本版本只支持自动替换 ExtendedCrew.dll 和 ExtendedCrew.Updater.exe。共享加载器文件必须与安装包一致，发生变化时应通过手动升级迁移。文件替换失败会尝试逆序恢复，断电或强制结束更新进程可能需要按 README 手动恢复。
