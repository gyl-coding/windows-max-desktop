# Agent 工作规范

## Git 远程仓库与推送规范

本仓库同时托管在 GitHub 与 Gitee，**默认以 GitHub 为主仓库**：

- **GitHub（默认 / 主仓库，`origin`）**：`https://github.com/gyl-coding/windows-max-desktop.git`
- **Gitee（同步镜像仓库，`gitee`）**：`https://gitee.com/gyl_coding/windows-max-desktop.git`

### 推送要求

每次推送代码、提交记录或标签时，**必须同时推送到两个仓库，且优先推送 GitHub**：

1. 先推送到 GitHub：
   ```bash
   git push origin <branch>
   ```
2. 再同步推送到 Gitee：
   ```bash
   git push gitee <branch>
   ```

如需同步标签（tag），同样遵循先 GitHub、后 Gitee 的顺序：

```bash
git push origin --tags
git push gitee --tags
```

## 每次修改代码后的必做事项

任何对 `src/` 的改动，在提交前都必须完成以下检查，并在提交说明或回复中列出结果：

1. **代码性能**：钩子回调（尤其是 `EVENT_OBJECT_LOCATIONCHANGE` 热路径）只做字典查询和必要的轻量系统调用，不做 COM 调用、不分配大对象、不用 LINQ；COM 操作只放在定时器中批量处理。
2. **后台资源占用**：空闲时必须零唤醒（无待处理事件时定时器停止，禁止轮询）；不新增常驻线程；新增的集合要有上限或能随窗口/桌面释放而清理；启动后工作集约 2~3 MB，长期运行保持在 10 MB 以内（自动更新定时器按设置频率唤醒，最频繁每小时一次，属允许范围）。
3. **exe 大小**：只依赖系统自带的 .NET Framework 4.8，不引入 NuGet 包到主程序；不用 record 等会生成大量额外代码的语法；资源（如图标）用压缩格式。对比改动前后 `src/bin/Release/net48/MaxDesktop.exe` 的大小，若明显变大需说明原因。
4. **单元测试**：新增或修改的逻辑必须在 `tests/` 中补充对应测试（系统调用通过 `IVirtualDesktops` / `IWindowSystem` 接口用模拟实现替换），并保证全部测试通过：
   ```powershell
   dotnet build src -c Release   # 0 警告 0 错误
   dotnet test tests             # 全部通过
   ```
5. **同步文档**：行为或配置有变化时同步更新 `README.md`。
6. **日志规范**：日常流程信息统一用 `Log.Info`（默认不写盘，仅 `VerboseLog=true` 时记录，供排查使用）；任何异常、回退或失败必须用 `Log.Warn` / `Log.Error`。
7. **本地自检注意**：编译出的 `MaxDesktop.exe` 只允许带 `--selftest` 或 `--selftest-update` 参数运行，禁止直接运行（直接运行会自动覆盖已安装的目录并退出正在运行的实例）。

## 发布规范

每次发版（升级 `src/MaxDesktop.csproj` 中的 `<Version>` 后）必须**同时发布到 GitHub 与 Gitee 两个仓库的 Releases，并上传 `MaxDesktop.exe`**，同样先 GitHub 后 Gitee。统一使用发布脚本，自动完成编译 → 单元测试 → 打 tag → 推送两个仓库 → 创建两个 Release 并上传 exe：

```powershell
$env:GITHUB_TOKEN = "<GitHub PAT，需 repo 权限>"
$env:GITEE_TOKEN  = "<Gitee 私人令牌，需 projects 权限>"
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Notes "本次更新说明"
```

- 先用 `-DryRun` 只编译和测试，确认无误再正式发布。
- 令牌只通过环境变量传入，**禁止写入仓库或日志**。
- 编译或测试失败、tag 已存在、工作区有未提交改动时脚本会中止，不得绕过。
- 自动更新依赖 tag 格式 `vX.Y.Z` 与 `csproj` 中的 `<Version>` 一致，且附件名必须为 `MaxDesktop.exe`。
- 客户端优先查 Gitee、失败回退 GitHub，因此两个仓库的 Release 都必须发布。
- 发出的版本会自动安装到所有用户机器上，发布前必须全部通过单元测试、`--selftest` 与 `--selftest-update`。
