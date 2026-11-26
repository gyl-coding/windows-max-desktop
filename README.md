# MaxDesktop

Windows 托盘工具：**窗口最大化时自动移到一个新的虚拟桌面（以软件名命名），取消最大化时窗口回到原桌面并删除该桌面。**

## 下载使用

直接前往 [Releases 发行版页面](https://gitee.com/gyl_coding/windows-max-desktop/releases) 下载最新的 `MaxDesktop.exe`，双击即可运行（免安装，无需额外运行环境）。

## 功能

- 最大化 → 新建虚拟桌面 → 用软件名称（文件描述，如 "Google Chrome"）命名 → 窗口移过去并切换
- 还原（取消最大化）→ 窗口移回原桌面 → 切回 → 删除该桌面
- 最小化不会触发还原；托管窗口关闭/隐藏到托盘时自动删除对应桌面
- 启动前已最大化的窗口不受影响（需先还原再最大化一次）
- explorer 重启后自动重连
- 托盘菜单：启用/暂停、开机自启、编辑配置、重新加载配置、查看日志、退出（退出时自动恢复所有窗口）

## 性能与资源占用

- **体积极小**：单文件 exe 约 **95 KB**，零第三方依赖，直接复用 Windows 自带的 .NET Framework 4.8。
- **极低占用**：实测常驻内存约 **2 ~ 3 MB**，空闲时 CPU **0%**、磁盘 **0 MB/s**、网络 **0 Mbps**。
- **零唤醒设计**：通过系统事件钩子（`SetWinEventHook`）被动响应窗口变化，防抖定时器仅在有待处理窗口时按需启动，处理完毕立即停止，空闲时不产生定时唤醒；启动初始化完成后自动裁剪工作集内存。

## 系统要求

- Windows 11 23H2（22631.3085+）/ 24H2 / 25H2 及更新版本
- .NET Framework 4.8（Win10 1903+ / Win11 系统自带，**无需安装任何运行时**）

> 虚拟桌面的新建/重命名/删除/移动其它进程窗口依赖 Windows **未公开**的 COM 接口，系统大版本更新后可能失效，需要更新 [VirtualDesktopCom.cs](src/Interop/VirtualDesktopCom.cs) 中的 GUID 与方法顺序。

## 构建

```powershell
dotnet build src -c Release
# 产物：src/bin/Release/net48/MaxDesktop.exe（约 95 KB，单文件即可运行）
```

## 图标

`src/app.ico` 由脚本绘制生成（16~256 多尺寸，小尺寸单独简化保证托盘清晰），修改设计后重新生成：

```powershell
powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
```

## 自检

```powershell
MaxDesktop.exe --selftest   # 新建并删除一个测试桌面（不切换），结果写入日志，退出码 0 = 成功
```

已验证：Windows 11 26H2（build 26300）使用 24H2+ 接口自检通过。

## 配置

`%APPDATA%\MaxDesktop\config.ini`（首次运行自动生成，INI 格式，列表用逗号分隔），修改后在托盘菜单点"重新加载配置"。

| 字段 | 说明 | 默认 |
|---|---|---|
| `Enabled` | 总开关 | `true` |
| `Mode` | `Blacklist`（排除列表外都生效）/ `Whitelist`（仅包含列表生效） | `Blacklist` |
| `ExcludedProcesses` | 排除的进程名（不含 .exe） | 系统 Shell 进程 |
| `IncludedProcesses` | 白名单模式下生效的进程名 | `[]` |
| `HandleWindowsOpenedMaximized` | 软件启动时就最大化，是否也移到新桌面 | `true` |
| `SettleDelayMs` | 窗口状态稳定多久后再处理（毫秒） | `150` |
| `RestoreOnExit` | 退出时恢复所有窗口、删除自动创建的桌面 | `true` |
| `DesktopNameFormat` | 桌面名称格式：`{name}` 软件名、`{title}` 窗口标题、`{process}` 进程名 | `{name}` |

日志：`%APPDATA%\MaxDesktop\log.txt`

## 已知限制

- 多显示器：虚拟桌面是全局的，副屏最大化也会切换所有屏幕
- F11 全屏（非最大化）的程序不会触发
- 以管理员身份运行的程序，若本工具未以管理员运行，可能无法收到其事件
- 切换桌面有系统动画，无法完全去除

## 代码结构

```
src/
├── Program.cs                 入口、单实例
├── TrayApp.cs                 托盘菜单
├── DesktopController.cs       核心：监听最大化/还原，调度桌面操作
├── VirtualDesktopService.cs   虚拟桌面操作封装（自动适配 23H2 / 24H2+）
├── WindowInfo.cs              窗口过滤、桌面名称生成
├── AppConfig.cs               配置
├── Log.cs                     日志
└── Interop/
    ├── Native.cs              user32 / kernel32 P/Invoke
    └── VirtualDesktopCom.cs   未公开虚拟桌面 COM 接口定义
```

