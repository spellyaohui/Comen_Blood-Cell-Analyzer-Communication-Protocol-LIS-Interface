# 科曼血液细胞分析仪 LIS 接口

基于《Comen_血液细胞分析仪通信协议-20240816》实现的 HL7/TCP 双向接口程序：接收仪器 ORU 结果并回写 ZKLIS，响应 ORM 工单查询，常驻托盘运行。

## 系统说明

### 通信架构

```
┌─────────────────────┐         TCP/IP (MLLP)         ┌─────────────────────┐
│  科曼血液细胞分析仪   │  ──────── 客户端主动连接 ──────▶│   本程序 (LIS 服务端)  │
│  (IPU 仪器端)        │◀────── ACK / ORR 响应 ────────│   查 ZKLIS / 回写结果  │
└─────────────────────┘                               └─────────────────────┘
```

### 协议要点

| 项目 | 说明 |
|------|------|
| 传输层 | TCP/IP |
| 消息格式 | HL7 v2.3.1 |
| 帧封装 | MLLP：`<0x1B>` + HL7消息 + `<0x1C>` + `<0x0D>` |
| 字符编码 | UTF-8 |
| 连接角色 | **仪器为 TCP 客户端**，本程序为 TCP 服务端 |

> 注意：科曼协议使用 `0x1B` 作为 MLLP 起始符（部分厂商使用 `0x0B`）。

### 支持的消息类型

| 消息 | 方向 | 用途 |
|------|------|------|
| `ORU^R01` | 仪器 → LIS | 推送检验结果（含质控数据） |
| `ACK^R01` | LIS → 仪器 | 确认收到结果 |
| `ORM^O01` | 仪器 → LIS | 查询样本工单信息（双向模式下响应） |
| `ORR^O02` | LIS → 仪器 | 返回工单查询结果 |

## ZKLIS 连接串模板（重要）

「接口设置」里的 **ZKLIS 连接串** 框是密码掩码显示（输入后显示为 `●●●●`），属正常现象。下面给出模板，**把对应参数改成你的实际值后，整行复制粘贴到连接串框即可**，然后点「测试连接」验证。

### 标准模板（SQL 账号认证，最常用）

```
Server=127.0.0.1;Database=ZKLIS;User Id=sa;Password=你的密码;TrustServerCertificate=True;Encrypt=False;
```

只需改 3 处：

| 占位 | 改成 | 示例 |
|------|------|------|
| `127.0.0.1` | 数据库服务器 IP | `192.168.1.100` |
| `sa` | SQL 登录账号 | `lis_reader` |
| `你的密码` | 该账号密码 | `Abc@123456` |

### 常见场景示例（直接改参数后粘贴）

**① 本机默认实例（数据库就在这台电脑）**
```
Server=127.0.0.1;Database=ZKLIS;User Id=sa;Password=你的密码;TrustServerCertificate=True;Encrypt=False;
```

**② 远程服务器 + 指定端口（IP 后逗号接端口）**
```
Server=192.168.1.100,1433;Database=ZKLIS;User Id=sa;Password=你的密码;TrustServerCertificate=True;Encrypt=False;
```

**③ 命名实例（IP 后反斜杠接实例名）**
```
Server=192.168.1.100\SQLEXPRESS;Database=ZKLIS;User Id=sa;Password=你的密码;TrustServerCertificate=True;Encrypt=False;
```

**④ Windows 集成认证（用当前登录 Windows 的账号连库，无需 SQL 账号密码）**
```
Server=127.0.0.1;Database=ZKLIS;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;
```

### 参数说明

| 参数 | 说明 |
|------|------|
| `Server` | 数据库地址。可加端口（`,` 分隔）或命名实例（`\` 分隔） |
| `Database` | 固定 `ZKLIS`，不要改 |
| `User Id` | SQL Server 登录账号 |
| `Password` | 上述账号的密码 |
| `Integrated Security=True` | 用 Windows 认证（与 User Id/Password 二选一） |
| `TrustServerCertificate=True` | 信任服务器证书，避免证书校验失败 |
| `Encrypt=False` | 不强制加密传输，便于内网联调 |

> 连接串落盘时会用 **DPAPI（当前用户）加密** 存储，不会明文保存密码；内存中保持明文供运行使用。
> 旧版明文连接串首次加载后会自动改写为加密存储。

## 项目结构

```
ComenBloodAnalyzerDemo/
├── ComenBloodAnalyzerDemo.sln
└── src/
    ├── ComenDemo.Protocol/     # MLLP 帧处理、HL7 解析/构建（协议层，勿改）
    └── ComenDemo.App/          # WPF 常驻：设置 / LIS 服务 / 回写 / 托盘 / 文件日志
        ├── Models/             # InterfaceSettings / LisEntities / LogEntry
        └── Services/           # LisTcpServer / LisDbReader / LisDbWriter
                               # ChannelMappingCache / FileLogSink / SettingsStore
```

## 接口设置（薄配置）

业务系统负责建档与通道绑定；本接口只配置「连谁、服务哪个小组/仪器」：

| 配置项 | 说明 | 数据来源 |
|------|------|----------|
| 检验小组 `SectionNo` | 必填，隔离工单/结果 | `ZKLIS.PGroup` |
| 仪器 `EquipNo` | 必填 | `ZKLIS.Equipment` |
| 通道绑定 | 只读缓存，不本地维护 | `ZKLIS.EquipItem` |
| 样本查询键 | SampleNo / TubeBarCode / SerialNo | 本地设置 |
| 双向 | 勾选则响应 ORM 工单查询 | 本地设置 |
| 启用结果写库 | 勾选则收到 ORU 后回写 `RequestItem`，否则仅预览 | 本地设置 |
| 启动后自动监听 | 勾选则程序启动后自动开启 TCP 服务 | 本地设置 |
| TCP 端口 / 连接串 | 通讯与查库 | 本地 `settings.json` |

设置文件路径：`%LocalAppData%\ComenBloodAnalyzerDemo\settings.json`（默认实例）；具名实例在 `%LocalAppData%\ComenBloodAnalyzerDemo\instances\<实例名>\settings.json`，详见下方「多实例（多开）与端口隔离」。

查询始终带 `SectionNo`（及样本键），禁止无小组条件的大表扫描。

## 结果回写流程

勾选「启用结果写库」后，收到 ORU^R01 按如下流程回写 ZKLIS：

```
ORU 到达 → 通道映射（OBX 通道码 → EquipItem.ItemNo）
  → 查工单（SectionNo + 样本键 → RequestForm.SampleNo/ReceiveDate）
  → 逐项 UPDATE RequestItem
       SET ReportValue/ReportDesc/RefRange/HisValue/EquipNo/OriginalValue
       WHERE SectionNo + SampleNo + ItemNo + ReceiveDate + TestTypeNo=1
  → 事务提交，回 ACK
```

- 回写隔离靠 `WHERE SectionNo + SampleNo + ItemNo + ReceiveDate + TestTypeNo`，不同小组相同样本号互不冲突
- 质控样本（TestMode 含 QC/质控）跳过回写（QCData 表暂未实现）
- 未映射到 ItemNo 的通道跳过，不影响其他项
- UPDATE 使用 `OUTPUT INTO` 表变量统计影响行数，兼容 ZKLIS `UpDate_RequestItem` 触发器
- 回写 SQL 与执行结果（含影响行数、0行/多行命中）写入文件日志，便于核对

## 多实例（多开）与端口隔离

同一台电脑可同时运行多个实例，每个实例服务一台仪器 / 一个监听端口，配置文件、日志与端口互不影响。

### 启动方式

| 方式 | 行为 |
|------|------|
| 双击 EXE（无参数） | 启动**默认实例**（沿用原有配置） |
| 默认实例已在运行时再双击 | 弹出「选择实例」窗口：输入新实例名即新建，或从下拉选择已有实例重新打开 |
| 快捷方式带参数 | `ComenBloodAnalyzerDemo.exe --instance 血球2` 直接启动指定实例（也支持 `-i 名称`） |

- 每个实例名对应一个互斥体：**同名实例不能重复运行**，不同名可并行。
- 新实例首次创建时**继承默认实例的配置**（连接串/小组/仪器等），并**自动分配空闲监听端口**（从 5000 起，避开已被实例配置占用的端口）。
- 保存设置与启动服务时都会检测端口占用：端口已被其他实例或程序使用时，保存会被拒绝、启动会给出明确提示。
- 窗口标题、页头与托盘图标均显示实例名（如 `[血球2]`），避免多开时混淆。

### 数据目录

```
%LocalAppData%\ComenBloodAnalyzerDemo\
├── settings.json              # 默认实例
├── logs\
└── instances\
    └── 血球2\
        ├── settings.json      # 具名实例（连接串同样 DPAPI 加密）
        └── logs\
```

> 具名实例的连接串同样用 DPAPI（当前用户）加密落盘；拷贝配置到其他 Windows 用户或电脑后需重新填写连接串。

## 环境要求

- .NET 8 SDK
- Windows（WPF）
- 可访问 `ZKLIS` 的账号（设置页填写连接串；回写需该账号对 `RequestItem` 有 UPDATE 权限）

## 编译运行

```powershell
cd ComenBloodAnalyzerDemo
dotnet restore
dotnet build
dotnet run --project src\ComenDemo.App\ComenDemo.App.csproj
```

或在 Visual Studio 2022 中打开 `ComenBloodAnalyzerDemo.sln`，将 `ComenDemo.App` 设为启动项目后 F5 运行。

## 使用步骤

1. **接口设置**：按上面「ZKLIS 连接串模板」填好连接串 → 点「测试连接」→ 刷新小组/仪器 → 选择小组与仪器 → 刷新通道绑定 → 保存设置
2. **LIS 服务端**：点「启动服务」（端口与设置一致）；勾选「启动后自动监听」可省略此步
3. **关闭主窗口**会**最小化到托盘**，服务继续跑；托盘右键「退出」才真正关闭
4. **真实仪器**：将科曼仪器 IPU 配置为 TCP 客户端，连接本机局域网 IP 与监听端口
5. **多开**：再次双击 EXE，在弹窗中为新仪器命名新实例（或选择已有实例）；也可用带 `--instance 名称` 的快捷方式直接启动
6. **消息日志** / 文件日志目录：默认实例 `%LocalAppData%\ComenBloodAnalyzerDemo\logs\`，具名实例 `%LocalAppData%\ComenBloodAnalyzerDemo\instances\<实例名>\logs\`；查看 HL7 原文、通道映射与回写 SQL

## 业务侧联真机前仍需完成

1. 在 LIS 确认/新建科曼所属检验小组（`PGroup`）
2. 新建科曼仪器档案并挂 `SectionNo`（`Equipment`）
3. 完成科曼通道码绑定（`EquipItem`）—— 回写依赖通道码 → ItemNo 映射

## 对接真实仪器

在科曼仪器 IPU 设置中配置：

- **服务器 IP**：运行本程序的电脑 IP
- **服务器端口**：与服务端监听端口一致
- **通信模式**：双向或单向（与设置页「双向」勾选一致）

## 参考文档

- 科曼血液细胞分析仪通信协议 PDF：在 GitHub [Releases](https://github.com/spellyaohui/Comen_Blood-Cell-Analyzer-Communication-Protocol-LIS-Interface/releases) 的 **Assets** 中下载（不进 Git；详见仓库根目录 README）
