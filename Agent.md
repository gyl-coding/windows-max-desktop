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
