# 骑砍 2 分块模组管理器

![封面](docs/images/cover.png)

面向《骑马与砍杀 2：霸主》（Mount & Blade II: Bannerlord）的第三方本地 Mod 管理器。核心思路是在「单个 Mod」和「整套预设」之间增加一层 **模组块（Group / Bundle）**：把四前置、大型整合主体 + 配套、常用修改器分别打包成块，整体启用 / 禁用 / 插入 / 排序。

纯本地离线运行，不联网、不上传数据。

## 界面截图

| 左右分栏 · 模组编排 | 分块展开 · 依赖校验 | 类型筛选 · 组合过滤 |
| --- | --- | --- |
| ![总览](docs/images/screenshot-overview.jpg) | ![分块](docs/images/screenshot-group.jpg) | ![筛选](docs/images/screenshot-filter.jpg) |

## 演示视频

[在 B 站观看介绍片](https://www.bilibili.com/video/BV1dfUjz2EWa)：模块化分组、依赖自动排序、预设复用与日常管理演示。

## 功能亮点

- **分块管理**：勾选多个模组打包为块；块作为整体参与启停、插入、排序；块内成员可单独启停与块内排序，成员与独立项可拖拽互转、跨块移动。
- **模组列表**：扫描 `Modules` 与创意工坊模组；按名称 / Id 搜索，按类型 / 大小 / 来源组合筛选；表头排序、列宽拖拽、三态勾选框、多选拖拽加入。
- **类型与体量识别**：依据 SubModule.xml 节点、DLL、场景目录与体量推断细分类型；官方本体 / 可选 DLC 红色加粗，工坊模组蓝色加粗并受保护。
- **预设与块模板**：整体预设保存 / 加载 / 导入 / 导出；块可另存为可复用模板并独立导入导出；导入缺项容错（本地不存在的模组自动跳过并汇总提示）。
- **依赖自动排序**：按硬依赖与后置声明做两层拓扑排序，块内成员不跨块移动；支持锁定排序；结构改动可 `Ctrl+Z` 一步整体回退。
- **安装 / 卸载**：支持 `.zip / .7z / .rar` 压缩包安装到 `Modules`（按 Id / 目录名去重）；第三方模组卸载移入 Windows 回收站可还原；官方 / DLC / 工坊受保护，卸载前检测游戏进程占用。
- **启动游戏**：写回官方 `LauncherData.xml`（备份 `.bak`，保留多人与 DLL 数据）后命令行直接拉起本体，绕过官方启动器 UI；支持 BLSE 启动。
- **多语言界面**：简体中文 / English 框架文案可切换，选择随布局持久化、重启恢复。
- **健壮性**：JSON 容错读取与临时文件原子写；三类全局异常兜底 + 崩溃日志；扫描 / 解析单目录隔离；导入导出路径边界校验。

> 完整功能清单见 [`docs/FEATURES.md`](docs/FEATURES.md)；操作说明见 [`docs/USAGE.md`](docs/USAGE.md)。

## 技术栈

- .NET 9.0（`net9.0-windows`）+ WPF
- 自研最小 MVVM（`ObservableObject` / `RelayCommand`），无 MVVM 框架依赖
- 第三方依赖仅 `SharpCompress 0.50.4`（压缩包解压）

## 快速开始

### 环境要求

- 64 位 Windows（骑砍 2 本身仅支持 Win64）
- 开发构建需安装 [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

### 构建 / 调试运行

```bash
dotnet build
dotnet run
```

调试产物位于 `bin\Debug\net9.0-windows\BannerlordModManager.exe`。
首次运行在顶部填写游戏根目录（`Modules` 的上级），或由工具自动探测 Steam 库目录。

### 打包为自包含单文件

发布为 `win-x64` 自包含单文件，目标机器无需安装 .NET 运行时，解压即用：

```bash
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebuggerSupport=false
```

## 目录结构

```
BannerlordGroupLauncher/
├─ Models/          纯数据模型（ModInfo / ModGroup / GroupMember / 预设 / 状态 / 版本…）
├─ Services/        业务服务（扫描 / 校验 / 拓扑排序 / 仓储 / 本地化 / 安装卸载 / 写回 / 日志）
├─ ViewModels/      视图绑定与命令、撤销快照栈
├─ Views/            主窗口与备注弹窗（XAML + 后台代码）
├─ Converters/      绑定转换器
├─ Resources/       多语言字符串字典 + 应用图标
├─ examples/         示例块模板
└─ docs/             设计文档、功能清单、使用说明、宣传图
```

## 文档

- [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)：系统设计文档（架构分层、模块划分、服务接口、数据模型、持久化与容错）
- [`docs/USAGE.md`](docs/USAGE.md)：面向用户的操作手册与 FAQ
- [`docs/FEATURES.md`](docs/FEATURES.md)：完整功能清单与实现细节

## 许可

本项目基于 [MIT License](LICENSE) 开源，允许自由使用、修改与再发布，只需保留版权与许可声明。

## 免责声明

本项目为非官方第三方工具，与 TaleWorlds Entertainment 无官方关联。游戏名称、商标与素材版权归各自权利人所有。使用前请自行备份模组与游戏配置；因使用本工具造成的存档或配置损失，由使用者自行承担。
