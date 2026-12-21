# 系统设计文档 · 骑砍 2 分块模组管理器

> 本文档描述 1.0 版本的整体架构、模块划分、关键服务接口与数据模型，便于二次开发与代码审阅。
> 面向用户的操作说明见 [`USAGE.md`](USAGE.md)；功能清单见根目录 [`README.md`](../README.md)。

## 1. 项目概述

面向《骑马与砍杀 2：霸主》的第三方本地 Mod 管理器。核心抽象是在「单个 Mod」与「整套预设」之间增加一层 **模组块（Group / Bundle）**：

- 把四前置、大型整合主体 + 配套、常用修改器分别打包成块；
- 块作为不可分割整体参与启停、插入、排序；块内成员可单独启停与块内排序；
- 右侧加载顺序由「块 + 独立项（Standalone）」混合组成，最终写回官方 `LauncherData.xml`。

工具纯本地离线运行，不联网、不上传数据。

## 2. 技术栈与运行环境

| 项 | 说明 |
|---|---|
| 框架 | .NET 9.0（`net9.0-windows`），WPF |
| 语言特性 | 可空引用类型 `Nullable enable`、隐式 `ImplicitUsings` |
| MVVM | 自研最小实现（`ObservableObject` / `RelayCommand`），未引入 ReactiveUI 等 MVVM 框架 |
| 第三方依赖 | 仅 `SharpCompress 0.50.4`（压缩包解压） |
| 目标系统 | 64 位 Windows（骑砍 2 本身仅支持 Win64） |
| 打包 | 可发布为 `win-x64` 自包含单文件，目标机器无需安装 .NET 运行时 |

## 3. 分层架构

依赖方向自上而下：`Views → ViewModels → Services → Models`；`Converters` 与 `Resources` 服务于绑定与界面。

```
┌─────────────────────────────────────────────────────────┐
│ Views/        MainWindow、NoteDialog（XAML + 后台代码）   │  界面层：只做绑定、布局、交互事件
├─────────────────────────────────────────────────────────┤
│ ViewModels/   MainViewModel、各条目 VM、命令与快照栈       │  视图状态层：持有集合、命令、编排逻辑
├─────────────────────────────────────────────────────────┤
│ Services/     扫描、依赖校验、拓扑排序、仓储、本地化、     │  业务服务层：无界面依赖，可独立测试
│               安装卸载、游戏定位、配置写回、崩溃日志        │
├─────────────────────────────────────────────────────────┤
│ Models/       纯数据模型与值对象，不依赖界面与服务         │  数据层：序列化与内存状态
├─────────────────────────────────────────────────────────┤
│ Converters/   绑定转换器；Resources/  多语言字典 + 图标    │  绑定与资源层
└─────────────────────────────────────────────────────────┘
```

- **Models 不引用 ViewModels / Services / Views**，保证模型可被仓储与序列化器直接复用。
- **Services 不直接操作控件**；界面所需的展示态由 ViewModel 从 Service 结果转换得到。
- 启动入口 `App.OnStartup`：先恢复语言布局 → 初始化 `MainViewModel` → 挂载到 `MainWindow` 显示。

## 4. 模块划分与职责

### 4.1 Views（界面层）

| 文件 | 职责 |
|---|---|
| `Views/MainWindow.xaml(.cs)` | 主窗口：左侧模组列表、右侧加载顺序、预设/模板栏、底部问题区；承载拖拽、右键菜单、滚动等交互 |
| `Views/NoteDialog.xaml(.cs)` | 模组备注多行编辑弹窗；标题/按钮/提示走多语言资源 |

### 4.2 ViewModels（视图状态层）

| 文件 | 职责 |
|---|---|
| `ObservableObject.cs` | `INotifyPropertyChanged` 基类，提供 `SetProperty` |
| `RelayCommand.cs` | 通用 `ICommand` 实现，含带泛型参数版本 `RelayCommand<T>` |
| `MainViewModel.cs` | 核心视图模型：持有 `AllMods / FilteredMods / Groups / Order / OrderView / Issues / PresetNames / GroupPresetNames`；暴露全部命令；编排扫描、加入、移除、排序、撤销、预设读写、安装卸载、启动游戏 |
| `ModItemVm.cs` | 左侧模组条目视图模型（勾选态、展示名、类型/大小/版本/适配版本、三态框） |
| `OrderEntryVm.cs` | 右侧顺序条目视图模型（块/独立项展示态、计数、折叠态） |
| `MemberVm.cs` | 块内成员条目视图模型 |
| `IssueItemVm.cs` | 校验问题条目（ModId + 提示文本，供点击定位） |

撤销机制：`MainViewModel` 内部维护快照命令栈，结构改动前深拷贝底层块与顺序组合；批量操作整批只压一次快照；`Ctrl+Z` 一步整体回退。加载/导入预设后清空撤销栈。

### 4.3 Services（业务服务层）

| 服务 | 职责 |
|---|---|
| `ModuleScanner` | 扫描 `Modules` 与创意工坊目录，解析 `SubModule.xml`；推断类型、体量档位、适配版本、依赖与后置声明；单目录隔离容错 |
| `DependencyChecker` | 校验缺失硬依赖、依赖顺序冲突、成员要求版本不符；产出 `ModIssue` 列表 |
| `DependencyTopoSorter` | 两层拓扑排序：块内成员先按依赖理顺（不跨块移动），再把块作为整体与独立项一起按跨块依赖排先后；成环按原顺序兜底 |
| `GameLocator` | 自动探测游戏目录（Steam 注册表主库 → `libraryfolders.vdf` 其他库 → 盘符常见目录）；候选须含 `Modules\Native\SubModule.xml` 才有效 |
| `ModInstaller` | 解压 `.zip / .7z / .rar` 临时目录，递归定位含 `SubModule.xml` 的模组根，按 Id/目录名去重后拷入 `Modules`；返回已安装/重复/警告/错误 |
| `PresetRepository` | 整体预设 JSON 存取（`%AppData%\…\presets\`）：列出、保存、加载、删除 |
| `GroupPresetRepository` | 块模板 JSON 存取（`%AppData%\…\group-presets\`） |
| `SessionRepository` | 会话状态存取（最后预设名、游戏目录、BLSE 开关） |
| `UiStateRepository` | 界面布局存取（窗口尺寸/位置/最大化/列宽/语言） |
| `ModOverrideRepository` | 模组类型覆盖与备注存取（按 ModId 持久化） |
| `PersistentJson` | 持久化共享辅助：容错读取、临时文件原子写、文件名清洗 |
| `LauncherDataWriter` | 写回官方真实 `LauncherData.xml`：保留多人条目与 DLL 校验数据，未纳入顺序的模组以未启用状态垫底；先备份 `.bak` |
| `LocalizationService` | 多语言单例：取词 `Get` / 格式化 `Format`、切换合并字典、`LanguageChanged` 事件 |
| `CrashLogger` | 全局异常/崩溃日志落盘（追加、带时间戳与堆栈、加锁串行写） |
| `AppPaths` | 集中定义持久化数据目录与各状态文件路径（`%AppData%\BannerlordGroupLauncher`） |

### 4.4 Models（数据层）

| 模型 | 说明 |
|---|---|
| `ModInfo` | 扫描得到的模组：Id、名称、版本、描述、基础版本、依赖版本、体量字节、类型分类、目录、是否工坊、ModuleType、依赖/后置列表 |
| `ModGroup` | 模组块：Key、名称、描述、标签、块内顺序锁定、成员集合、折叠态、总/启用计数与状态文案 |
| `GroupMember` | 块内成员引用：ModId、要求版本（可空、支持通配）、启用态 |
| `LoadOrderEntry` | 加载顺序条目：种类（Group/Standalone）、引用 Key、启用态 |
| `ModPreset` | 整体预设：名称、块集合、混合顺序条目 |
| `GroupPreset` | 可复用块模板：名称、标签、成员列表 |
| `ModOverride` | 单模组类型覆盖与备注 |
| `SessionState` | 会话状态：最后预设名、游戏目录、BLSE 开关 |
| `UiState` | 窗口布局与语言 |
| `ModVersion` | 四段版本（Major/Minor/Revision/ChangeSet）解析、比较、等值与通配匹配 |
| `TextSegment` | 名称分段模型（文本 + 是否命中搜索关键字） |

### 4.5 Converters / Resources

| 组件 | 职责 |
|---|---|
| `InverseBoolConverter` | 布尔取反绑定 |
| `InverseBooleanToVisibilityConverter` | 布尔取反后映射可见性 |
| `HighlightSegmentsConverter` | 名称按搜索关键字忽略大小写分段，供高亮渲染 |
| `Resources/Strings.zh-CN.xaml` | 简体中文文案字典 |
| `Resources/Strings.en-US.xaml` | 英文文案字典（与中文同键） |
| `Resources/app.ico` / `app.png` | 应用图标 |

## 5. 核心数据流

### 5.1 扫描与列表加载

1. 启动时 `SessionRepository` 读取上次游戏目录；失效则 `GameLocator.FindGameDirectory()` 探测。
2. `ModuleScanner.Scan(Modules)` 扫描本地模组；勾选工坊开关时 `ScanWorkshop(...)` 合并工坊结果并按 Id 去重。
3. 扫描结果映射为 `ModItemVm` 进入 `AllMods`，再经搜索/类型/大小/来源过滤得到 `FilteredMods`。

### 5.2 编排加载顺序

1. 左侧勾选模组 →「打包为块」/「加入为独立项」，或拖拽按落点插入。
2. 右侧 `Groups`（块集合）与 `Order`（混合顺序条目）同步维护；`OrderView` 生成绑定展示态。
3. 块内成员可单独启停、块内排序；成员与独立项可拖拽互转、跨块移动。
4. `AutoSortCommand` 调 `DependencyTopoSorter` 按依赖重排；`IsSortLocked` 锁定后禁止手动结构改动。
5. 结构改动前压撤销快照；`Issues` 由 `DependencyChecker` 校验生成，点击条目可定位到左侧模组。

### 5.3 预设与持久化

- 整体预设 / 块模板 / 会话 / 布局 / 类型覆盖均经对应 Repository 写入 `%AppData%` 下 JSON。
- 导入预设或模板时先核对本地已安装 Id：缺失成员/独立项自动跳过，整块全缺则剔除，缺失项汇总进问题区。

### 5.4 启动游戏

1. `LaunchGameCommand` 展开当前启用顺序与条目。
2. `LauncherDataWriter.WriteReal(...)` 备份并写回官方 `LauncherData.xml`（保留多人与 DLL 数据，未纳入模组垫底未启用）。
3. 命令行直接拉起游戏本体（`Bannerlord.exe`，失败回退 `Bannerlord.Native.exe`）；勾选 BLSE 则改用 `Bannerlord.BLSE.Standalone.exe`。参数逐项经 `ArgumentList` 传入并按需加引号转义。

## 6. 关键服务接口（签名摘要）

### 6.1 扫描与校验

```csharp
// ModuleScanner
List<ModInfo> Scan(string modulesDirectory);
List<ModInfo> ScanWorkshop(string workshopDirectory);
static string ResolveWorkshopDirectory(string gameDirectory);

// DependencyChecker
List<ModIssue> Check(IReadOnlyList<ModInfo> allMods,
                     IEnumerable<ModGroup> groups,
                     IEnumerable<LoadOrderEntry> order);

// ModIssue：记录问题所属模组、类型、缺失依赖 Id、提示文本
sealed record ModIssue(string ModId, IssueType Type, string? DependsOnId, string Message);
```

`IssueType`：`MissingDependency`（缺失硬依赖）、`OrderConflict`（顺序冲突）、`VersionMismatch`（版本不符）。

### 6.2 拓扑排序

```csharp
// DependencyTopoSorter
SortedPlan Sort(IReadOnlyList<ModInfo> allMods,
                IReadOnlyList<ModGroup> groups,
                IReadOnlyList<LoadOrderEntry> order);

sealed record PlanEntry(EntryKind Kind, string RefKey);
sealed record SortedBlock(string Key, List<string> MemberIds);
sealed record SortedPlan(List<SortedBlock> Blocks, List<PlanEntry> Order);
```

### 6.3 仓储（各 Repository 形态一致）

```csharp
// PresetRepository / GroupPresetRepository / SessionRepository /
// UiStateRepository / ModOverrideRepository
List<string> ListNames();
void Save(T preset);
T? Load(string name);
void Delete(string name);
```

### 6.4 安装与写回

```csharp
// ModInstaller
InstallResult Install(string archivePath, string modulesDirectory, ISet<string> installedIds);

// InstallResult：Installed / Duplicates / Warnings / Error
// LauncherDataWriter
void WriteReal(IList<ModOrderEntry> entries);
void Write(string path, IList<ModOrderEntry> entries);

sealed record ModOrderEntry(string Id, bool Enabled);
```

### 6.5 本地化

```csharp
// LocalizationService（单例）
static string Get(string key);
static string Format(string key, params object[] args);
void Apply(string? code);
// 语言切换经 LanguageChanged 事件通知界面重建摘要文案
```

## 7. 持久化与容错设计

### 7.1 数据目录

所有运行时数据写入 `%AppData%\BannerlordGroupLauncher\`，不随程序包携带，清理编译产物不会被删除：

| 路径 | 内容 |
|---|---|
| `presets\` | 整体预设 JSON |
| `group-presets\` | 块模板 JSON |
| `session.json` | 最后预设名、游戏目录、BLSE 开关 |
| `mod-overrides.json` | 模组类型覆盖与备注 |
| `ui-state.json` | 窗口尺寸/位置/最大化/列宽/语言 |
| `logs\app.log` | 全局异常与崩溃日志 |

### 7.2 原子写与容错读取

- 所有 JSON 仓储统一走 `PersistentJson`：
  - 读取除 JSON 解析异常外，一并捕获文件占用、权限不足、文件/目录不存在、磁盘 IO；反序列化为空集合按默认值归一化。
  - 写入先落到同目录临时文件（`.{文件名}.{guid}.tmp`），目标存在则 `File.Replace`、不存在则 `File.Move`；写失败清理残留临时文件，避免半截 JSON。
  - 文件名经清洗：空名回退「未命名」，非法路径字符替换为 `_`。
- 模型集合在反序列化为 null 时由 getter 懒初始化兜底，同时保留 setter 供序列化器填充。

## 8. 健壮性与异常兜底

- **三类全局未处理异常**：UI 线程 `DispatcherUnhandledException`、进程域 `AppDomain.UnhandledException`、未观察任务 `TaskScheduler.UnobservedTaskException`；先写 `CrashLogger`，UI 异常标记已处理并弹友好提示，进程保活不闪退。
- **扫描隔离**：枚举失败单独返回空；逐个目录/文件包 try-catch，单个坏项（XML 损坏、无权限、IO 占用）跳过而不中断整轮扫描。
- **导入边界校验**：空路径、文件不存在、误选文件夹、文件被占用/无读取权限均拦截；导出去空白、自动补 `.json` 后缀并走原子写。
- **占用检测拦截**：卸载前检测 `Bannerlord` / `Bannerlord.Native` 进程；游戏运行时 DLL 被锁定，弹窗提示先退出游戏，不进入删除流程；管理器不强制结束进程。
- **安全保护**：官方本体/可选 DLC 卸载置灰；创意工坊模组不允许在管理器内删除，提示去 Steam 取消订阅。

## 9. 参考对照（思路借鉴，未引入其依赖）

| 本模块 | 参考来源 | 借鉴点 |
|---|---|---|
| `ModuleScanner` | tstavrianos/BannerLordLauncher `Common/Xml/Module.cs` | 解析 SubModule.xml 的 Id/Name/Version/依赖 |
| `DependencyChecker` | 同仓库 `ModManager.Validate / BuildDependencies` | 依赖是否启用、是否排在被依赖项之前 |
| `LoadOrderEntry` | BUTR `Bannerlord.LauncherManager.Models` | 条目 Id/名称/启用状态/序号 |
| 分层 Models/Services/ViewModels/Views | BUTR LauncherManager 架构 | 纯模型与服务分离，界面只做绑定 |

> 参考仓库仅作思路参考；老启动器依赖 ReactiveUI、Mono.Cecil 等旧包，本项目未引入。

## 10. 扩展点与后续方向

- 多剧本 Profile 分别管理；
- 模组改名、钉住置顶；
- 块按标签分组的分类视图（与当前线性拖拽顺序模型存在冲突，待评估）；
- 状态栏瞬时反馈、分类/大小/来源数据标签的进一步国际化；
- 重做（Redo）命令栈；
- 卸载失败后的强杀进程重试 / 重启后延迟删除（`MoveFileEx` 登记）等可选增强。
