# LLMAssessment

LLMAssessment 是一个基于 `.NET 8`、`Avalonia`、`SQLite` 与 `Microsoft Semantic Kernel` 的本地化 LLM 测评应用。项目以“模板驱动测评”为核心，围绕版本化模板、题目生成、文本题评分、结构化结果生成与本地持久化构建了一条完整的单机运行链路。

该仓库当前面向以下使用场景：

- 基于 LLM 的测评产品原型验证
- 本地单机测评流程研发与 UI 交互验证
- 模板化题库、Prompt 版本管理与结果分析链路实验
- Avalonia 跨平台桌面 / Android 宿主集成示例

## 1. 项目介绍

LLMAssessment 采用分层架构组织代码，将测评领域模型、会话引擎、基础设施适配、UI 与宿主入口分离，目标是让“测评模板定义”与“LLM 运行方式”解耦。

- 版本化系统模板与用户模板目录
- 真实 LLM 模式与 MVP 本地模式双运行路径
- 会话快照、结果缓存与本地 SQLite 持久化
- Avalonia 桌面端与 Android 宿主接入
- 用于初始化模板和执行冒烟验证的 CLI


## 2. 项目可以提供什么功能

- 系统模板目录管理：应用启动后按幂等策略初始化系统模板，确保同一模板版本内容不可变。
- 用户模板创建：支持从 UI 创建用户模板，将测评定义和 Prompt 版本持久化到模板目录。
- 题目生成：按模板与上下文动态生成题目，支持真实 LLM 题源与 MVP 本地题源切换。
- 多题型作答：当前覆盖单选题、多选题、李克特量表、开放题、填空题。
- 文本题评分：支持异步批量评分，并在真实 LLM 与 MVP 本地评分器之间切换。
- 结果生成：会话结束后可生成结构化测评结果；优先走工具调用，失败后降级为文本 JSON 解析。
- 会话与结果持久化：会话快照、答案、模板目录、测评结果统一存入本地 SQLite。
- 首页与会话管理：支持系统模板列表、用户模板列表、最近会话、按模板分组会话、删除与清空操作。
- 跨端宿主：提供 Avalonia Desktop 与 Android 启动工程。
- CLI 工具：支持模板目录初始化与本地冒烟测试。

## 3. 项目架构

### 代码结构

```text
.
├── src/
│   ├── LLMAssessment.Core/           领域模型、会话引擎、Prompt 构建、插件契约
│   ├── LLMAssessment.Infrastructure/ SQLite 持久化、LLM 接入、运行时路由
│   ├── LLMAssessment.App/            Avalonia UI、ViewModel、应用服务、组合根
│   ├── LLMAssessment.Desktop/        桌面宿主入口
│   ├── LLMAssessment.Android/        Android 宿主入口
│   └── LLMAssessment.Cli/            模板初始化与冒烟测试工具
├── tests/
│   ├── LLMAssessment.Core.Tests/
│   └── LLMAssessment.Infrastructure.Tests/
└── docs/
    └── session-persistence-design.md
```

### 分层职责

- `LLMAssessment.Core`
  负责测评领域模型、题型定义、会话运行时状态、Prompt 模板解析、题目生产流程、文本评分与结果分析所需的核心服务抽象。
- `LLMAssessment.Infrastructure`
  负责 `SQLite` 持久化、`Semantic Kernel` 封装、OpenAI 兼容 LLM 连接、MVP 本地题源 / 评分器 / 结果生成器，以及运行时模式路由。
- `LLMAssessment.App`
  负责 Avalonia UI、ViewModel、应用服务、用户设置持久化、模板创建流程、会话管理与结果展示。
- `LLMAssessment.Desktop` / `LLMAssessment.Android`
  负责具体平台宿主启动，不承载业务规则。
- `LLMAssessment.Cli`
  负责无 UI 场景下的模板初始化与端到端冒烟验证。

### 关键运行链路

1. 模板目录初始化：系统模板写入 SQLite，采用 checksum 校验与幂等 seed。
2. 创建会话：基于模板版本、会话配置和用户画像构造 `SessionPlan`。
3. 题目生成：由运行时路由器决定使用真实 LLM 题源还是 MVP 本地题源。
4. 作答与评分：客观题直接记分，文本题进入异步评分队列。
5. 结果生成：基于会话快照生成结构化结果，并缓存到结果表。
6. 首页读取：从模板目录和会话快照中读取系统模板、用户模板与会话摘要。

## 4. 快速开始

### 环境要求

- `.NET SDK 8.0`
- 桌面运行环境：Windows / macOS / Linux 任一支持 `.NET 8` 与 Avalonia 的环境
- Android 构建环境：仅在需要构建 Android 宿主时安装对应 workload 与 Android SDK
- 真实 LLM 模式：准备一个 OpenAI 兼容服务的 API Key

### 获取源码

```bash
git clone "git@github.com:leontismaro/LLMAssessment.git"
cd "LLMAssessment"
```

### 恢复与构建

```bash
dotnet restore "LLMAssessment.sln"
dotnet build "LLMAssessment.sln" -c Release
```

### 运行桌面应用

```bash
dotnet run --project "src/LLMAssessment.Desktop/LLMAssessment.Desktop.csproj"
```

首次进入桌面应用后：

- 如需真实 LLM 模式，在应用顶部设置中填写 `Provider`、`ModelId`、`ApiKey` 与可选 `Endpoint`。
- 如只验证本地流程，可在应用内开启 `MVP` 本地模式，避免真实 LLM 调用。

桌面应用会将用户设置写入本地：

- `user-settings.json`：`{LocalApplicationData}/LLMAssessment/config/user-settings.json`
- `SQLite 数据库`：`{LocalApplicationData}/LLMAssessment/state-store/llm-assessment.db`

### 可选：预初始化模板目录

桌面应用首次访问模板目录时会自动完成系统模板初始化。若需要在无 UI 场景下预初始化，可执行：

```bash
dotnet run --project "src/LLMAssessment.Cli/LLMAssessment.Cli.csproj" -- --init-templates
```

### 可选：执行 CLI 冒烟测试

CLI 冒烟测试面向真实 LLM 模式，使用环境变量注入运行时参数：

```bash
export LLM_API_KEY="your_api_key"
export LLM_PROVIDER="openai"
export LLM_MODEL_ID="gpt-4o"
export LLM_ENDPOINT="https://api.openai.com/v1"

dotnet run --project "src/LLMAssessment.Cli/LLMAssessment.Cli.csproj" -- --smoke
```

可选环境变量：

- `SMOKE_USE_PLUGIN`：是否启用工具调用模式，默认 `true`
- `SMOKE_DEBUG_LOG`：是否输出调试日志，默认 `false`
- `LLM_HTTP_LOG_FORMAT`：HTTP 日志格式，支持 `pretty`

## 5. 项目依赖

### 运行时与框架

| 依赖 | 版本 | 用途 |
| --- | --- | --- |
| .NET SDK / Target Framework | 8.0 / `net8.0` / `net8.0-android` | 运行时基础 |
| Avalonia | 11.3.11 | 跨平台 UI 框架 |
| Avalonia.Desktop | 11.3.11 | 桌面宿主 |
| Avalonia.Android | 11.3.11 | Android 宿主 |
| Avalonia.Themes.Fluent | 11.3.11 | Fluent 主题 |
| Avalonia.Fonts.Inter | 11.3.11 | UI 字体资源 |
| ReactiveUI.Avalonia | 11.3.8 | MVVM 与响应式命令 |

### 基础设施与 LLM

| 依赖 | 版本 | 用途 |
| --- | --- | --- |
| Microsoft.Data.Sqlite | 10.0.2 | 本地 SQLite 持久化 |
| Microsoft.Extensions.DependencyInjection | 10.0.2 | DI 容器 |
| Microsoft.Extensions.Logging | 10.0.2 | 日志抽象 |
| Microsoft.Extensions.Logging.Console | 10.0.2 | 控制台日志输出 |
| Microsoft.Extensions.Options | 10.0.2 | 选项配置模型 |
| Microsoft.SemanticKernel | 1.68.0 | LLM 调用与插件执行 |
| Xamarin.AndroidX.Core.SplashScreen | 1.0.1.15 | Android 启动页支持 |

### 测试

| 依赖 | 版本 | 用途 |
| --- | --- | --- |
| xUnit | 2.5.3 | 单元测试框架 |
| Microsoft.NET.Test.Sdk | 17.8.0 | 测试运行基础设施 |
| coverlet.collector | 6.0.0 | 覆盖率采集 |

## 许可证

本项目基于 `MIT` 许可证发布，详见根目录 [LICENSE](./LICENSE)。
