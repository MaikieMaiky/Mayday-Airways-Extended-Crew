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
./tests/Test-Setup.ps1 -GameDir $game
./tests/Test-Installer.ps1 -GameDir $game
powershell.exe -NoProfile -File ./tests/Test-Removal.ps1 -GameDir $game
./tests/Test-Game.ps1 -GameDir $game
./Build-Site.ps1
git diff --check
```

`Release.props` 管理版本、通道、Steam Build 和游戏程序集 SHA-256。游戏更新后须重新检查运行时版本判断、反射字段、联机入口与 UI 布局。构建会验证游戏程序集并下载、校验固定版本的 Doorstop。共享加载器目录内的旧打包脚本仅供上游参考。

共享加载器 1.0.0 固定使用 0.2.0 归档中的 DLL，位于 `MaydayModLoader/release-1.0.0/`，源码对应提交 `de5f5d7`。重新编译会因 Source Link 记录的提交或路径改变而影响文件摘要，旧版更新器会拒绝自动迁移。安装器与 ZIP 使用同一份 DLL。修改加载器时需要同时评估手动迁移方案，并更新构建与打包测试中的基准摘要。

### 测试层次

1. 包检查核对所有文件、版本和校验值，禁止把游戏 DLL、测试探针、存档、凭据或本机配置放进发布包。
2. 关闭游戏，保持 Steam 可用。执行 `Test-Game.ps1` 会在 `dist/game-随机编号` 创建独立副本，启动三次游戏并自动退出。探针仅在有 `ExtendedCrew.test-only` 标记的副本中运行。单人房主模式关闭网络监听，通过 Mirror 在进程内加入 7 条模拟连接，验证生成、补位、状态保护、物品和座位互斥、结算序列化。模拟连接只接收服务器发送的数据，不运行远端客户端。Steam 传输测试只核对两种服务器实现的容量字段。测试将单人存档重定向到副本，关闭成就和提示记录写入，并对比每次启动前后的本机 Full 目录文件摘要。
3. 真人测试依次验证 4、5、8 人和第 9 人拒绝，至少包括一名原版客机。检查邀请、重连、返舱、座位、语音、安全绳、死亡、观战和整局结算。分别记录房主和客机的结果。
   使用 `tests/Multiplayer-Test-Plan.md` 记录每轮结果，并用 `tests/Collect-MultiplayerReport.ps1` 生成脱敏日志摘要。
   `tests/Test-Diagnostics.ps1` 可在没有真人联机时验证日志脱敏和关键信息保留。
4. `Test-Setup.ps1` 在临时目录中验证安装、重复安装冲突、游戏版本不匹配、文件占用、卸载回退和共享加载器保留。
5. `Test-Installer.ps1` 直接加载 ZIP 中的图形安装器，验证多库查找、安装文件与脚本版逐字节一致、拒绝冲突、异常回退和保留设置。使用独立 PowerShell 进程运行每轮测试。
6. 有 0.2.0 本地归档时，运行 `powershell.exe -NoProfile -File ./tests/Test-Migration.ps1 -GameDir $game`。脚本调用旧版助手的包检查和替换逻辑，跳过网络发现阶段。

## 下载网站

运行 `Build-Site.ps1` 生成 `dist/local/site-版本/index.html` 及完整站点 ZIP。网页的下载地址是相对路径，可以在本机、子目录和静态主机使用。只部署该站点目录，禁止上传整个 dist。仓库中的 site 目录存放模板与配图。

官网使用 Cloudflare Pages 的免费静态托管。首次部署先在目标账户创建 Pages 项目，通过 `wrangler pages project list --json` 确认实际生产域名，将完整主机名写入 `Release.props` 的 PagesHost 并同步 README 下载链接，再提交和打标签。测试用的 .invalid 域名禁止发布。已发布的客户端信任该域名，请长期保留项目和账户控制权。不要把凭据放入站点或仓库。

执行 `./Build-Site.ps1 -Release` 生成 `dist/site-版本/`。使用 Wrangler 的 `pages dev` 在本地预览，用 `./tests/Test-Pages.ps1 -BaseUri http://127.0.0.1:19738/ -Release` 检查网页、下载、缓存和 404。仅上传该目录。先部署预览分支并验证，再用 `wrangler pages deploy dist/site-版本 --project-name 项目名 --branch main` 发布到生产环境。对正式 HTTPS 根地址重复 Test-Pages，核对 GitHub 和网站附件一致。当前仅有预览版，稳定通道返回空列表。未来有稳定版后，发布预览版时须同时保留最近稳定清单及对应 ZIP。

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
| `ExtendedCrew-Setup-v<版本>.exe` | 面向普通用户的单文件安装器 |
| `ExtendedCrew-<版本>-win-x64.zip` | 游戏内更新器使用的发布载荷，保留给维护和兼容迁移 |
| `update.json` | 更新器使用的版本清单，包含安装器和更新包信息 |

构建生成的 `.zip.sha256` 仅供本地验证。部署前对比正式站点目录和 dist 根目录中的安装器，部署后从网页和 GitHub 分别下载并与正式文件逐字节比对。检查网页在手机和桌面宽度下的四张截图、角色切换和下载按钮。用旧版更新器在独立目录验证预览通道升级。

## 更新测试

更新助手先读取官网 `/updates/stable.json` 或 `/updates/preview.json`。两份索引的 releases 是清单数组，预览通道可包含稳定版。更新包地址按版本与文件名拼接，禁止官网重定向。网络失败可回退到 [GitHub Releases](https://github.com/MaikieMaiky/Mayday-Airways-Extended-Crew/releases)，最多检查最近 30 项中的 5 个较新候选版本。两个来源各自遵守重试时间，确认下载后再次检查摘要。通道、文件大小、SHA-256 或游戏版本不匹配均不得安装。清单与文件同源，哈希只能检测内容不一致，不能代替发布者签名。使用 `Test-Game.ps1 -SimulateZipFailure` 验证下载阶段回退，省略此参数时验证正常路径没有 GitHub 请求。

GitHub API 见 [发布列表](https://docs.github.com/en/rest/releases/releases) 与 [发布附件](https://docs.github.com/en/rest/releases/assets)。

本地更新测试使用模拟的 GitHub 附件信息和下一个补丁版本的测试包，检查附件完整性、版本与通道筛选、目录穿越、替换中断与回退、配置和其他插件保留。测试目录位于 dist/test-随机编号。游戏程序集仅供本机测试，不能发布。正式发布前还要用两个真实发布版本验证线上下载、正常退出、重新启动和更新结果。

更新包保留六个 payload 文件以兼容 0.2.0。更新助手内嵌对应插件，用于卸载时逐字节核对。安装器将同一个助手另存为 ExtendedCrew.Uninstall.exe，已安装的卸载程序会与插件和更新助手一起更新。0.2.0 迁移后首次启动时自动补齐卸载程序和当前用户的 Windows 记录。Test-Removal.ps1 在隔离目录启动临时游戏进程，确认等待、取消和退出后卸载。共享加载器文件必须与安装包一致，发生变化时应通过手动升级迁移。文件替换失败会尝试逆序恢复，断电或强制结束更新进程可能需要按 README 手动恢复。

`Test-Game.ps1` 还会在副本里用 `tests/OfflineFeed` 编译更新助手的测试版本，模拟 GitHub 返回的发布列表、附件、限流和重定向。脚本通过游戏界面回调确认更新，检查退出后的两个文件和重启时的版本号、面板状态。测试助手、模拟新版、探针、游戏副本和日志均不得发布。
