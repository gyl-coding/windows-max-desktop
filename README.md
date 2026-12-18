# MaxDesktop

一个 Windows 托盘小工具。窗口最大化时自动新建虚拟桌面（用软件名命名）并把窗口移过去，取消最大化后移回原桌面并删掉刚才建的桌面，尽量贴近 macOS 全屏独立空间的体验。

## 下载

直接到 [GitHub Releases](https://github.com/gyl-coding/windows-max-desktop/releases) 或 [Gitee Releases（国内镜像）](https://gitee.com/gyl_coding/windows-max-desktop/releases) 下载 `MaxDesktop.exe` 双击运行就行，单文件约 87 KB，依赖系统自带的 .NET Framework 4.8，不需要装额外运行环境。

首次运行会弹窗让你选择安装目录（默认 `%LOCALAPPDATA%\Programs\MaxDesktop`，装过旧版会默认选旧版所在目录），exe 会被移动过去，配置文件、日志也都放在这个目录，同时把目录记入配置文件的 `InstallDir`。以后更新可以直接等自动更新，也可以下载新版直接运行——新版会自动关闭正在运行的旧版本并覆盖安装到原目录，不再弹窗（若安装目录里已是更新的版本则不会降级）。从 v0.5.0 升级到 v0.6.0 建议直接在托盘点「自动更新 → 立即检查更新」（v0.5.0 尚不支持被新版自动关闭）。旧版 `%APPDATA%\MaxDesktop` 下的配置会自动迁移，开机自启也会自动指向新位置。

支持 Windows 11 23H2 (22631.3085+) / 24H2 / 25H2 及更新版本（已在 26H2 build 26300 上实测通过）。

> 个人项目没有买代码签名，首次运行如果弹出 SmartScreen「Windows 已保护你的电脑」，点「更多信息 → 仍要运行」即可。不放心可以直接拉代码自己编译。

## 行为说明

- 最大化窗口：新建桌面并用软件名命名，把窗口移过去并切换。
- 取消最大化：窗口回到**主桌面**（最大化前所在的普通桌面，通常就是默认桌面），切回去，删掉临时桌面。即使是在别的临时桌面上打开再最大化的软件，也会回到主桌面，而不是另一个软件的临时桌面。
- 关闭软件（或隐藏到托盘）：如果当前正在看它的桌面，会回到**上一个访问的桌面**，然后删掉临时桌面。

  > 例：依次最大化 A、B、C，得到 A、B、C 三个桌面。从 B 切到 C 后：关闭 C → 回到 B；取消 C 的最大化 → C 回到默认桌面并切过去。
- 最小化：同样回到主桌面并删掉临时桌面，最小化的窗口留在主桌面的任务栏上；从任务栏点开恢复成最大化时会自动重新建桌面并切过去。
- 软件用新窗口替换旧窗口（如部分 Electron 应用）时，新窗口直接沿用原桌面，不会多一次切换。
- 后台软件自己还原/最小化/退出时只清理桌面，不会把你从当前桌面拉走。
- 工具启动前就已经最大化的窗口不会动它，先还原再最大化一次即可。
- 资源管理器重启后会自动重连。
- 右键托盘图标可以暂停/启用、开关开机自启、设置自动更新、打开配置文件或日志；退出时会把所有托管窗口放回原桌面。

启动后工作集约 2~3 MB，长时间运行稳定在 10 MB 以内（实测连续运行 2 天约 8 MB）；纯事件监听无轮询，实测 2 天累计 CPU 73 秒（平均约 0.04%）。

## 自动更新

- 在托盘菜单「自动更新」中可选择检查频率：**每小时 / 每天（默认）/ 每周 / 关闭**，也可点「立即检查更新」。
- 优先从 Gitee 获取新版本，失败自动改用 GitHub；下载后校验程序名和版本号，通过后自动替换并重启，重启后托盘会提示新版本号。
- 定时检查到新版本时，如果当前还有最大化的临时桌面，会等它们都关闭后再安装，不打断正在用的窗口；点「立即检查更新」则会马上安装重启。
- 从 v0.4.x 升级到 v0.5.0 需手动安装一次，之后的版本都会自动更新。

## 安全检测

无加壳；只在检查更新时访问 `gitee.com`（失败时 `github.com`）下载 Release，不上传任何数据，可在托盘「自动更新 → 关闭」。

- VirusTotal 检测：0 / 68，[查看报告](https://www.virustotal.com/gui/file/25346ac135822cb8bbedc45c3e2fc149c325af334a202a38527576900e5dc6a2)
- 已向 Microsoft Security Intelligence 提交样本备案（Submission ID: `ca007058-6f89-4d03-9691-77c5a98cd2d5`）

![VirusTotal](docs/virustotal.png)

## 配置

首次运行会在安装目录（exe 所在目录）生成默认配置 `config.ini`，改完后在托盘菜单点「重新加载配置」生效。日志在同目录的 `log.txt`，默认只记录警告和错误。

| 配置项 | 说明 | 默认值 |
|---|---|---|
| `Enabled` | 总开关 | `true` |
| `Mode` | `Blacklist` 排除模式 / `Whitelist` 白名单模式 | `Blacklist` |
| `ExcludedProcesses` | 排除的进程名（不含 `.exe`，逗号分隔） | 系统常见 Shell 进程 |
| `IncludedProcesses` | 白名单模式生效的进程名 | 空 |
| `HandleWindowsOpenedMaximized` | 启动时就是最大化的窗口是否也处理 | `true` |
| `ReturnHomeOnMinimize` | 最小化时是否回到主桌面并删掉临时桌面 | `true` |
| `SettleDelayMs` | 状态稳定延迟（毫秒），避开动画 | `150` |
| `RestoreOnExit` | 退出时是否还原所有窗口并删掉临时桌面 | `true` |
| `UpdateInterval` | 自动检查更新频率：`Hour` / `Day` / `Week` / `Off` | `Day` |
| `VerboseLog` | 是否记录日常操作日志（最大化/还原等），排查问题时打开 | `false` |
| `InstallDir` | 安装目录（自动记录，更新时覆盖到此目录） | 安装时写入 |
| `DesktopNameFormat` | 桌面命名模板：`{name}` 软件名、`{title}` 标题、`{process}` 进程名 | `{name}` |

## 已知问题

- 多屏环境下虚拟桌面是全局切换的，副屏最大化也会跟着切。
- F11 全屏（非最大化状态）不会触发。
- 管理员权限运行的软件，如果本工具没用管理员启动，可能收不到它的窗口事件。
- 切换桌面时的系统过渡动画去不掉。
- 虚拟桌面操作用到了 Windows 未公开的 COM 接口，系统大版本更新后如果失效，需要更新 [src/Interop/VirtualDesktopCom.cs](src/Interop/VirtualDesktopCom.cs) 里的 GUID 和接口定义。

## 自行构建

装有 .NET SDK 即可直接编译（目标框架 `net48`）：

```powershell
dotnet build src -c Release
# 输出：src/bin/Release/net48/MaxDesktop.exe
```

单元测试（核心逻辑通过接口隔离了系统调用，用内存模拟的虚拟桌面跑，不会动你真实的桌面）：

```powershell
dotnet test tests
```

可以跑一下自检确认当前系统接口是否可用（新建并删除一个测试桌面，不切换，退出码 0 表示正常）：

```powershell
MaxDesktop.exe --selftest
```

验证自动更新源是否可用（分别从 Gitee 和 GitHub 检查并下载到临时目录后删除，退出码 0 表示两个源都正常）：

```powershell
MaxDesktop.exe --selftest-update
```

修改图标见 [tools/make-icon.ps1](tools/make-icon.ps1)，执行后会重新生成 `src/app.ico`：

```powershell
powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
```

发版自查流程：编译后先传 [VirusTotal](https://www.virustotal.com) 扫一遍，若遇 Defender / SmartScreen 误报可到 [Microsoft WDSI](https://www.microsoft.com/en-us/wdsi/filesubmission) 提交样本。

## License

MIT
