# Comen 血液细胞分析仪 LIS 接口 — GitHub 上传规则

## 一、适用范围

本规则在《GitHub 上传通用规则》基础上，约束本仓库的提交、推送与 Release。

| 约定项 | 本仓库取值 |
|--------|------------|
| 远端仓库 | `https://github.com/spellyaohui/Comen_Blood-Cell-Analyzer-Communication-Protocol-LIS-Interface.git` |
| 默认分支 | `main` |
| 可见性 | **公开仓库**（任何人可克隆） |
| 版本说明路径 | `Docs/版本更新说明_YYYY-MM-DD.md` |
| Release 脚本 | `pwsh .\scripts\create-github-release.ps1` |
| 协议 PDF（仅 Release） | `pwsh .\scripts\upload-protocol-pdf-to-release.ps1 -Tag <标签>` |
| 主文档 | 根目录 `README.md`、`ComenBloodAnalyzerDemo/README.md` |
| 构建验证 | `dotnet build ComenBloodAnalyzerDemo/ComenBloodAnalyzerDemo.sln -c Release` |

## 二、本仓库上传范围（白名单思路）

**应入库：**

- `ComenBloodAnalyzerDemo/` 下源码（`src/`、`tools/`、`.sln`、`.csproj`、`README.md`、`LIS.ico`）
- `Docs/` 项目文档（版本说明、本上传规则）
- `scripts/create-github-release.ps1`
- 根目录 `README.md`、`.gitignore`

**不得入库（由 `.gitignore` 强制排除，提交前再人工核对）：**

| 类别 | 说明 |
|------|------|
| 构建目录 | `bin/`、`obj/`、`publish/` |
| 本地配置 | `%LocalAppData%\ComenBloodAnalyzerDemo\settings.json` 及仓库内任何 `settings.json` 副本 |
| 日志 | `%LocalAppData%\ComenBloodAnalyzerDemo\logs\` 或项目内 `logs/`、`*.log` |
| 真实连接串 | 含真实服务器 IP、账号、密码、医院内网地址的截图或配置文件 |
| 厂商协议 PDF | `Comen_血液细胞分析仪通信协议-*.pdf` **禁止 `git add`**；可经 Release 附件分发（见下文「八」） |
| 密钥与证书 | `.env`、`*.pfx`、`*.pem`、SSH 私钥等 |

代码中的连接串仅为**占位模板**（如 `Password=你的密码`、`127.0.0.1`），可保留；勿提交真实密码或生产库地址。

## 三、公开仓库安全边界

1. **患者与业务数据**：禁止提交 HL7 真机抓包、含姓名/身份证号/就诊号的日志样例。
2. **ZKLIS 结构**：可描述表名与字段逻辑（见 README），勿附带医院定制 SQL、真实 `SectionNo`/仪器编号截图。
3. **DPAPI 加密串**：`settings.json` 中的 `ConnectionString` 密文仅对当前 Windows 用户有效，仍可能泄露环境信息，**一律不入库**。
4. **发布前自检**（建议执行）：

```powershell
git status
git diff --cached
Select-String -Path (git ls-files) -Pattern "Password=[^;你的]" -SimpleMatch:$false
```

若命中非占位密码，先撤销暂存并清理后再提交。

## 四、标准上传顺序

1. `git status` 确认改动范围。
2. 新建或更新 `Docs/版本更新说明_YYYY-MM-DD.md`。
3. 若影响安装、配置或协议说明，同步更新根 `README.md` 或 `ComenBloodAnalyzerDemo/README.md`。
4. 执行 Release 构建验证：

```powershell
dotnet build ComenBloodAnalyzerDemo\ComenBloodAnalyzerDemo.sln -c Release
```

5. **按路径白名单** `git add`（禁止 `git add .` / `git add -A`）。
6. 中文提交信息，`git commit`。
7. `git push origin main`。
8. 需要发版时：

```powershell
pwsh .\scripts\create-github-release.ps1
```

9. **可选**：将厂商协议 PDF 挂到同一 Release（不进 Git）：

```powershell
pwsh .\scripts\upload-protocol-pdf-to-release.ps1 -Tag v2026.07.26-update
```

## 五、推荐 git add 示例（首次/增量）

```powershell
git add .gitignore README.md
git add Docs/GitHub上传规则.md Docs/版本更新说明_2026-07-26.md
git add scripts/create-github-release.ps1
git add ComenBloodAnalyzerDemo/ComenBloodAnalyzerDemo.sln
git add ComenBloodAnalyzerDemo/README.md
git add ComenBloodAnalyzerDemo/src ComenBloodAnalyzerDemo/tools
```

添加后执行 `git status`，确认未出现 `bin/`、`obj/`、`*.pdf`、`settings.json`。

## 六、禁止事项

- 跳过版本说明直接推送
- 将厂商 PDF、真机日志、本地 `settings.json` 推送到公开仓
- 在提交信息或 Release 中写入真实数据库密码、内网 IP
- 未通过 `dotnet build` 即标记 Release

## 七、发布后记录

- Commit hash
- `https://github.com/spellyaohui/Comen_Blood-Cell-Analyzer-Communication-Protocol-LIS-Interface/releases` 链接（若执行了 Release）
- 若上传了协议 PDF，记录 Release 资产文件名（默认 `Comen_Blood-Cell-Analyzer_Communication-Protocol_20240816.pdf`）
- 再次 `git status` 确认工作区干净，且 `git ls-files` 中无 `*.pdf`

## 八、厂商协议 PDF（仅 Release 附件）

**原则：** PDF **永不进入 Git 树与提交历史**；仅作为 GitHub Release 的下载资产，便于与接口源码对照。

**版权：** 文档版权归科曼（Comen）及/或其授权方所有。附件为方便开发者联调而随 Release 提供；商业使用或再分发请以厂商正式授权与渠道为准。

**维护者操作：**

1. 将 PDF 放在仓库**根目录**（已被 `.gitignore` 忽略），或使用 `-PdfPath` 指向任意本地路径。
2. 先创建/更新 Release（`create-github-release.ps1`），再执行：

```powershell
pwsh .\scripts\upload-protocol-pdf-to-release.ps1 -Tag vYYYY.MM.DD-update
# 或指定文件：
pwsh .\scripts\upload-protocol-pdf-to-release.ps1 -Tag v2026.07.26-update -PdfPath "D:\path\to\protocol.pdf"
```

3. 上传后打开 Release 页，确认资产可下载且仓库 `main` 分支文件列表中仍无 PDF。

**使用者：** 在 [Releases](https://github.com/spellyaohui/Comen_Blood-Cell-Analyzer-Communication-Protocol-LIS-Interface/releases) 页面下载 `Comen_Blood-Cell-Analyzer_Communication-Protocol_20240816.pdf`（若该版本已附带）。
