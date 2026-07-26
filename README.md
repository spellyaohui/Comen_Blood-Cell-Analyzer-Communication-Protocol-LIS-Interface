# Comen 血液细胞分析仪 LIS 接口

科曼（Comen）血液细胞分析仪与检验信息系统（LIS）之间的 **HL7 v2.3.1 / TCP / MLLP** 双向接口实现（.NET 8 WPF），支持 ORU 结果回写 ZKLIS 与 ORM 工单查询。

**远端仓库：** [Comen_Blood-Cell-Analyzer-Communication-Protocol-LIS-Interface](https://github.com/spellyaohui/Comen_Blood-Cell-Analyzer-Communication-Protocol-LIS-Interface)

## 快速开始

```powershell
cd ComenBloodAnalyzerDemo
dotnet restore
dotnet build -c Release
dotnet run --project src\ComenDemo.App\ComenDemo.App.csproj
```

详细架构、ZKLIS 连接串模板、回写流程与联机步骤见 **[ComenBloodAnalyzerDemo/README.md](ComenBloodAnalyzerDemo/README.md)**。

## 仓库结构

```
├── ComenBloodAnalyzerDemo/   # 解决方案与源码
├── Docs/                     # 版本说明、GitHub 上传规则
└── scripts/                  # GitHub Release 脚本
```

## 协议文档（不进 Git，见 Release 附件）

厂商通信协议 PDF **不会出现在 Git 源码树中**（`.gitignore` 已排除）。维护者可通过 Release 附带下载资产，文件名一般为：

`Comen_Blood-Cell-Analyzer_Communication-Protocol_20240816.pdf`

请在 [Releases](https://github.com/spellyaohui/Comen_Blood-Cell-Analyzer-Communication-Protocol-LIS-Interface/releases) 页面打开对应版本，在 **Assets** 中下载。版权归科曼（Comen）及/或其授权方所有；亦可向厂商正式渠道索取。实现细节以代码与 `ComenDemo.Protocol` 为准。

## 安全提示

本仓库为**公开**项目。请勿在 Issue/PR 中粘贴真实数据库密码、患者信息或内网地址。本地配置保存在 `%LocalAppData%\ComenBloodAnalyzerDemo\settings.json`，已被 `.gitignore` 排除。

## 贡献与发版

维护者上传 GitHub 时请遵循 [Docs/GitHub上传规则.md](Docs/GitHub上传规则.md)。
