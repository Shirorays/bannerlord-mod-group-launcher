using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using BannerlordGroupLauncher.Models;
using BannerlordGroupLauncher.Services;

namespace BannerlordGroupLauncher.ViewModels;

/// <summary>主界面视图模型：串联扫描、模组块、加载顺序、预设与依赖校验。</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly ModuleScanner _scanner = new();
    private readonly DependencyChecker _checker = new();
    private readonly DependencyTopoSorter _topoSorter = new();
    private readonly PresetRepository _presetRepo = new();
    private readonly GroupPresetRepository _groupPresetRepo = new();
    private readonly SessionRepository _sessionRepo = new();
    private readonly LauncherDataWriter _writer = new();
    private readonly ModOverrideRepository _overrideRepo = new();
    private readonly ModInstaller _installer = new();
    private ModOverrideSet _overrideSet = new();

    private string _gameDirectory = string.Empty;
    private string _selectedPreset = string.Empty;
    private string _presetName = string.Empty;
    private string _currentPresetName = string.Empty;
    private string _selectedGroupPreset = string.Empty;
    private string _statusText = LocalizationService.Get("StatusIdle");
    private bool _isDirty;
    private bool _isBlseLaunch;

    /// <summary>当前组合（块 / 顺序 / 启用状态）是否有未保存到预设的改动。</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set => SetField(ref _isDirty, value);
    }

    /// <summary>标记当前组合已改动、尚未保存。</summary>
    private void MarkDirty()
    {
        if (!_isDirty) IsDirty = true;
    }

    /// <summary>清除未保存标记（保存 / 加载 / 导入预设后调用）。</summary>
    private void ClearDirty()
    {
        if (_isDirty) IsDirty = false;
    }

    public MainViewModel()
    {
        ScanCommand = new RelayCommand(_ => Scan());
        MakeGroupCommand = new RelayCommand(_ => MakeGroupFromSelection(), _ => AllMods.Any(m => m.IsSelected));
        AddStandaloneCommand = new RelayCommand(_ => AddSelectedAsStandalone(), _ => AllMods.Any(m => m.IsSelected));
        MoveUpCommand = new RelayCommand<OrderEntryVm>(MoveEntryUp);
        MoveDownCommand = new RelayCommand<OrderEntryVm>(MoveEntryDown);
        RemoveEntryCommand = new RelayCommand<OrderEntryVm>(RemoveEntry);
        ToggleGroupCommand = new RelayCommand<OrderEntryVm>(ToggleGroup);
        LoadPresetCommand = new RelayCommand(_ => LoadPreset(), _ => !string.IsNullOrWhiteSpace(SelectedPreset));
        DeletePresetCommand = new RelayCommand(_ => DeletePreset(), _ => !string.IsNullOrWhiteSpace(SelectedPreset));
        AddGroupPresetCommand = new RelayCommand(_ => AddGroupPresetToOrder(), _ => !string.IsNullOrWhiteSpace(SelectedGroupPreset) || GroupPresetNames.Count > 0);
        DeleteGroupPresetCommand = new RelayCommand(_ => DeleteGroupPreset(), _ => !string.IsNullOrWhiteSpace(SelectedGroupPreset) || GroupPresetNames.Count > 0);
        ExportCommand = new RelayCommand(_ => Export());
        LaunchGameCommand = new RelayCommand(_ => LaunchGame());
        AutoSortCommand = new RelayCommand(_ => AutoSortOrder(), _ => !IsSortLocked);
        SelectAllCommand = new RelayCommand(_ => SelectAllFiltered());
        InvertCommand = new RelayCommand(_ => InvertFiltered());

        RefreshPresetNames();
        RefreshGroupPresetNames();

        _overrideSet = _overrideRepo.Load();
        var session = _sessionRepo.Load();
        _isBlseLaunch = session.LaunchWithBlse;

        // 优先沿用上次记住的游戏目录；目录已失效则自动探测 Steam 库与盘符兜底。
        _gameDirectory = GameLocator.IsValidGameDirectory(session.GameDirectory)
            ? session.GameDirectory
            : GameLocator.FindGameDirectory();

        // 探测 / 沿用命中后把目录写回会话状态，下次启动直接沿用。
        if (!string.IsNullOrWhiteSpace(_gameDirectory))
            PersistGameDirectory();

        // 启动时自动扫描一次，并恢复上次关闭时的顺序预设。
        Scan();
        AutoLoadLastPreset();

        // 未能自动识别游戏目录时，状态栏提示手动浏览。
        if (string.IsNullOrWhiteSpace(_gameDirectory))
            StatusText = LocalizationService.Get("GameDirectoryNotFoundMessage");

        // 语言切换后重建顺序视图，刷新块计数 / 启停等本地化摘要文本。
        LocalizationService.Instance.LanguageChanged += (_, _) => RebuildOrderView();
    }

    /// <summary>游戏根目录（Modules 的上级）。</summary>
    public string GameDirectory
    {
        get => _gameDirectory;
        set => SetField(ref _gameDirectory, value);
    }

    /// <summary>把当前游戏目录写入会话状态持久化（浏览选择后调用）。</summary>
    public void PersistGameDirectory()
    {
        var state = _sessionRepo.Load();
        state.GameDirectory = _gameDirectory ?? string.Empty;
        _sessionRepo.Save(state);
    }

    public string ModulesDirectory => Path.Combine(GameDirectory, "Modules");

    /// <summary>BLSE 启动器是否已部署到游戏 bin 目录（Standalone.exe 存在）。</summary>
    public bool IsBlseAvailable
    {
        get
        {
            var shippingDir = Path.Combine(GameDirectory, "bin", "Win64_Shipping_Client");
            return File.Exists(Path.Combine(shippingDir, "Bannerlord.BLSE.Standalone.exe"));
        }
    }

    /// <summary>是否通过 BLSE 启动游戏；BLSE 未部署时强制回退普通启动。</summary>
    public bool IsBlseLaunch
    {
        get => _isBlseLaunch && IsBlseAvailable;
        set
        {
            if (value && !IsBlseAvailable)
            {
                SetField(ref _isBlseLaunch, false);
                PersistBlsePreference(false);
                return;
            }
            SetField(ref _isBlseLaunch, value);
            PersistBlsePreference(value);
            RaisePropertyChanged(nameof(IsBlseAvailable));
        }
    }

    /// <summary>左侧全部已安装模组（全量源，勾选 / 查找均以此为准）。</summary>
    public ObservableCollection<ModItemVm> AllMods { get; } = new();

    /// <summary>按名称搜索过滤后的左侧列表视图。</summary>
    public ObservableCollection<ModItemVm> FilteredMods { get; } = new();

    /// <summary>类型筛选项（含“全部”）。</summary>
    public ObservableCollection<string> CategoryOptions { get; } = new()
    {
        "全部", "官方本体", "官方可选", "大型剧本", "小剧本/事件", "角色/美化",
        "武器/装备", "物品/护甲", "功能/代码", "场景/环境", "其他/未分类"
    };

    /// <summary>体量档位筛选项（含“全部”）。</summary>
    public ObservableCollection<string> SizeOptions { get; } = new()
    {
        "全部", "<10M", "10–100M", "100M–1G", "1–10G", ">10G"
    };

    /// <summary>模组来源筛选项（含“全部”）。</summary>
    public ObservableCollection<string> SourceOptions { get; } = new()
    {
        "全部", "官方", "工坊", "第三方"
    };

    private string _searchText = string.Empty;
    private string _selectedCategory = "全部";
    private string _selectedSize = "全部";
    private string _selectedSource = "全部";
    private string _sortKey = "Name";
    private bool _sortDesc;
    private bool _loadWorkshopMods;
    private bool _sortLocked;

    /// <summary>按 mod 名称 / Id 模糊搜索的关键字。</summary>
    public string SearchText
    {
        get => _searchText;
        set { SetField(ref _searchText, value); ApplyFilter(); }
    }

    /// <summary>按类型筛选；“全部”不过滤。</summary>
    public string SelectedCategory
    {
        get => _selectedCategory;
        set { SetField(ref _selectedCategory, value); ApplyFilter(); }
    }

    /// <summary>按体量档位筛选；“全部”不过滤。</summary>
    public string SelectedSize
    {
        get => _selectedSize;
        set { SetField(ref _selectedSize, value); ApplyFilter(); }
    }

    /// <summary>按模组来源筛选：全部 / 官方 / 工坊 / 第三方；“全部”不过滤。</summary>
    public string SelectedSource
    {
        get => _selectedSource;
        set { SetField(ref _selectedSource, value); ApplyFilter(); }
    }

    /// <summary>是否扫描并加入 Steam 创意工坊模组；默认关闭，勾选后重新扫描合并。</summary>
    public bool LoadWorkshopMods
    {
        get => _loadWorkshopMods;
        set { SetField(ref _loadWorkshopMods, value); Scan(); }
    }

    /// <summary>是否锁定加载顺序：锁定后禁止手动拖拽 / 上下移 / 块内排序 / 自动排序，仍可启用停用与移除。</summary>
    public bool IsSortLocked
    {
        get => _sortLocked;
        set { SetField(ref _sortLocked, value); RaisePropertyChanged(); AutoSortCommand.RaiseCanExecuteChanged(); }
    }

    /// <summary>当前排序键：Index / Name / Category / Size。</summary>
    public string SortKey
    {
        get => _sortKey;
        private set { SetField(ref _sortKey, value); RaiseArrow(); }
    }

    /// <summary>是否降序（默认升序）。</summary>
    public bool SortDesc
    {
        get => _sortDesc;
        private set { SetField(ref _sortDesc, value); RaiseArrow(); }
    }

    private void RaiseArrow()
    {
        RaisePropertyChanged(nameof(ArrowIndex));
        RaisePropertyChanged(nameof(ArrowName));
        RaisePropertyChanged(nameof(ArrowCategory));
        RaisePropertyChanged(nameof(ArrowSize));
    }

    /// <summary>点击表头排序：同键切换正反序，不同键切到该键升序。</summary>
    public void SortBy(string key)
    {
        if (_sortKey == key) SortDesc = !_sortDesc;
        else { SortKey = key; SortDesc = false; }
        ApplyFilter();
    }

    /// <summary>各排序键当前方向箭头（▲ 升序 / ▼ 降序 / 空）。</summary>
    public string ArrowIndex => SortArrow("Index");
    public string ArrowName => SortArrow("Name");
    public string ArrowCategory => SortArrow("Category");
    public string ArrowSize => SortArrow("Size");

    private string SortArrow(string key) =>
        SortKey != key ? string.Empty : (SortDesc ? "▼" : "▲");

    /// <summary>当前预设中的模组块。</summary>
    public ObservableCollection<ModGroup> Groups { get; } = new();

    /// <summary>当前加载顺序（块 + 独立模组）。</summary>
    public ObservableCollection<LoadOrderEntry> Order { get; } = new();

    /// <summary>加载顺序的展示包装。</summary>
    public ObservableCollection<OrderEntryVm> OrderView { get; } = new();

    // ---- 撤销（Ctrl+Z）：快照式，深拷贝底层 Groups 与 Order，OrderView 由两者重建 ----

    private sealed class OrderSnapshot
    {
        public List<GroupSnapshot> Groups { get; } = new();
        public List<EntrySnapshot> Order { get; } = new();
    }

    private sealed class GroupSnapshot
    {
        public string Key { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;
        public bool LockInnerOrder { get; set; }
        public bool IsExpanded { get; set; } = true;
        public List<MemberSnapshot> Members { get; } = new();
    }

    private sealed class MemberSnapshot
    {
        public string ModId { get; set; } = string.Empty;
        public string? RequiredVersion { get; set; }
        public bool Enabled { get; set; }
    }

    private sealed class EntrySnapshot
    {
        public EntryKind Kind { get; set; }
        public string RefKey { get; set; } = string.Empty;
        public bool Enabled { get; set; }
    }

    private readonly Stack<OrderSnapshot> _undoStack = new();

    /// <summary>是否存在可撤销的操作。</summary>
    public bool CanUndo => _undoStack.Count > 0;

    private OrderSnapshot CaptureSnapshot()
    {
        var snap = new OrderSnapshot();
        foreach (var g in Groups)
        {
            var gs = new GroupSnapshot
            {
                Key = g.Key,
                Name = g.Name,
                Description = g.Description,
                Tag = g.Tag,
                LockInnerOrder = g.LockInnerOrder,
                IsExpanded = g.IsExpanded,
            };
            foreach (var m in g.Members)
                gs.Members.Add(new MemberSnapshot { ModId = m.ModId, RequiredVersion = m.RequiredVersion, Enabled = m.Enabled });
            snap.Groups.Add(gs);
        }
        foreach (var e in Order)
            snap.Order.Add(new EntrySnapshot { Kind = e.Kind, RefKey = e.RefKey, Enabled = e.Enabled });
        return snap;
    }

    /// <summary>改动前压入一份当前快照，供后续 Ctrl+Z 恢复。</summary>
    private void PushUndo() => _undoStack.Push(CaptureSnapshot());

    private void RestoreSnapshot(OrderSnapshot snap)
    {
        Groups.Clear();
        Order.Clear();
        foreach (var gs in snap.Groups)
        {
            var g = new ModGroup
            {
                Key = gs.Key,
                Name = gs.Name,
                Description = gs.Description,
                Tag = gs.Tag,
                LockInnerOrder = gs.LockInnerOrder,
                IsExpanded = gs.IsExpanded,
            };
            foreach (var ms in gs.Members)
                g.Members.Add(new GroupMember { ModId = ms.ModId, RequiredVersion = ms.RequiredVersion, Enabled = ms.Enabled });
            Groups.Add(g);
        }
        foreach (var es in snap.Order)
            Order.Add(new LoadOrderEntry { Kind = es.Kind, RefKey = es.RefKey, Enabled = es.Enabled });

        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>撤销上一步顺序 / 块改动。</summary>
    public void Undo()
    {
        if (_undoStack.Count == 0)
        {
            StatusText = LocalizationService.Get("UndoNone");
            return;
        }

        var snap = _undoStack.Pop();
        RestoreSnapshot(snap);
        MarkDirty();
        RaisePropertyChanged(nameof(CanUndo));
        StatusText = LocalizationService.Get("UndoDone");
    }

    /// <summary>校验问题列表（携带模组 Id，支持点击定位）。</summary>
    public ObservableCollection<IssueItemVm> Issues { get; } = new();

    public ObservableCollection<string> PresetNames { get; } = new();

    /// <summary>可复用块模板名称列表。</summary>
    public ObservableCollection<string> GroupPresetNames { get; } = new();

    public string SelectedGroupPreset
    {
        get => _selectedGroupPreset;
        set { SetField(ref _selectedGroupPreset, value); RaiseCanExecute(); }
    }

    public string SelectedPreset
    {
        get => _selectedPreset;
        set { SetField(ref _selectedPreset, value); RaiseCanExecute(); }
    }

    /// <summary>当前加载 / 编辑的预设名称（界面可直接修改）。</summary>
    public string CurrentPresetName
    {
        get => _currentPresetName;
        set { SetField(ref _currentPresetName, value); RaiseCanExecute(); }
    }

    public string PresetName
    {
        get => _presetName;
        set { SetField(ref _presetName, value); RaiseCanExecute(); }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public RelayCommand ScanCommand { get; }
    public RelayCommand MakeGroupCommand { get; }
    public RelayCommand AddStandaloneCommand { get; }
    public RelayCommand<OrderEntryVm> MoveUpCommand { get; }
    public RelayCommand<OrderEntryVm> MoveDownCommand { get; }
    public RelayCommand<OrderEntryVm> RemoveEntryCommand { get; }
    public RelayCommand<OrderEntryVm> ToggleGroupCommand { get; }
    public RelayCommand LoadPresetCommand { get; }
    public RelayCommand DeletePresetCommand { get; }
    public RelayCommand AddGroupPresetCommand { get; }
    public RelayCommand DeleteGroupPresetCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand LaunchGameCommand { get; }
    public RelayCommand AutoSortCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand InvertCommand { get; }

    /// <summary>扫描 Modules 目录。</summary>
    public void Scan()
    {
        AllMods.Clear();
        if (!Directory.Exists(ModulesDirectory))
        {
            StatusText = $"找不到目录：{ModulesDirectory}";
            return;
        }

        var local = _scanner.Scan(ModulesDirectory);
        var localIds = new HashSet<string>(local.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var mod in local)
        {
            var item = new ModItemVm(mod);
            ApplyOverride(item);
            item.PropertyChanged += OnModPropertyChanged;
            AllMods.Add(item);
        }

        // 仅在勾选“加载创意工坊模组”时，合并 Steam 工坊目录中尚未出现在 Modules 里的模组，按 Id 去重。
        var workshopCount = 0;
        if (LoadWorkshopMods)
        {
            var workshopDir = ModuleScanner.ResolveWorkshopDirectory(GameDirectory);
            foreach (var mod in _scanner.ScanWorkshop(workshopDir))
            {
                if (localIds.Contains(mod.Id)) continue;
                localIds.Add(mod.Id);
                var item = new ModItemVm(mod);
                ApplyOverride(item);
                item.PropertyChanged += OnModPropertyChanged;
                AllMods.Add(item);
                workshopCount++;
            }
        }

        for (var i = 0; i < AllMods.Count; i++) AllMods[i].Index = i + 1;
        ApplyFilter();

        StatusText = workshopCount > 0
            ? $"扫描完成，共 {AllMods.Count} 个模组（含工坊 {workshopCount} 个）。"
            : $"扫描完成，共 {AllMods.Count} 个模组。";
        RaisePropertyChanged(nameof(IsBlseAvailable));
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>右键菜单可选类型（首项“自动”表示沿用扫描推断）。</summary>
    public static readonly string[] CategoryChoices =
    {
        "自动（推断）", "官方本体", "官方可选", "大型剧本", "小剧本/事件", "角色/美化",
        "武器/装备", "物品/护甲", "功能/代码", "场景/环境", "其他/未分类"
    };

    /// <summary>解析某模组最终显示类型：优先用户覆盖，否则沿用扫描推断。</summary>
    private string ResolveCategory(ModInfo? mod)
    {
        if (mod is null) return "—";
        if (_overrideSet.Overrides.TryGetValue(mod.Id, out var ov) && !string.IsNullOrWhiteSpace(ov.Category))
            return ov.Category;
        return string.IsNullOrWhiteSpace(mod.Category) ? "—" : mod.Category;
    }

    /// <summary>把持久化的类型覆盖 / 备注套用到刚扫描出的模组包装。</summary>
    private void ApplyOverride(ModItemVm item)
    {
        if (_overrideSet.Overrides.TryGetValue(item.Id, out var ov))
        {
            item.CustomCategory = ov.Category ?? string.Empty;
            item.Note = ov.Note ?? string.Empty;
        }
    }

    /// <summary>设置模组类型（“自动（推断）”表示清除覆盖、沿用推断），并持久化。</summary>
    public void SetCategory(ModItemVm? item, string category)
    {
        if (item is null) return;
        item.CustomCategory = category == "自动（推断）" ? string.Empty : category;
        SaveOverride(item);
        StatusText = $"已将“{item.DisplayName}”类型设为 {item.Category}。";
        ApplyFilter();
    }

    /// <summary>设置模组备注并持久化；传空即清除备注。</summary>
    public void SetNote(ModItemVm? item, string note)
    {
        if (item is null) return;
        item.Note = (note ?? string.Empty).Trim();
        SaveOverride(item);
        StatusText = string.IsNullOrWhiteSpace(item.Note)
            ? $"已清除“{item.DisplayName}”的备注。"
            : $"已保存“{item.DisplayName}”的备注。";
    }

    /// <summary>把单个模组的类型覆盖 / 备注写回本地定制文件。</summary>
    private void SaveOverride(ModItemVm item)
    {
        if (!_overrideSet.Overrides.TryGetValue(item.Id, out var ov))
        {
            ov = new ModOverride();
            _overrideSet.Overrides[item.Id] = ov;
        }
        ov.Category = item.CustomCategory;
        ov.Note = item.Note;
        _overrideRepo.Save(_overrideSet);
    }

    /// <summary>当前本地已安装模组 Id 集合（忽略大小写），供导入时校验缺失项。</summary>
    private HashSet<string> LocalModIds() =>
        new(AllMods.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);

    /// <summary>在资源管理器中打开该模组的本地目录（本地与工坊均用真实磁盘路径）。</summary>
    public void OpenModFolder(ModItemVm? item)
    {
        if (item is null) return;
        var dir = item.Mod.FullDirectory;
        if (!Directory.Exists(dir))
        {
            StatusText = $"找不到模组目录：{dir}";
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        StatusText = $"已打开模组目录：{item.DisplayName}";
    }

    /// <summary>
    /// 从压缩包安装模组到 Modules 目录。只落地文件并刷新左侧列表，右侧块 / 顺序保持不变；
    /// 重复 Id 或同名目录跳过，不覆盖已有模组。
    /// </summary>
    public void InstallArchive(string archivePath)
    {
        if (IsGameRunning())
        {
            StatusText = LocalizationService.Get("GameRunningMessage");
            return;
        }
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
        {
            StatusText = "未选择有效的压缩包。";
            return;
        }

        var installedIds = LocalModIds();
        var result = _installer.Install(archivePath, ModulesDirectory, installedIds);

        if (!string.IsNullOrEmpty(result.Error))
        {
            StatusText = result.Error;
            return;
        }

        // 安装后只重新扫描左侧，右侧块 / 独立项与顺序保持不变。
        Scan();

        var parts = new List<string>();
        if (result.Installed.Count > 0)
            parts.Add($"已安装 {result.Installed.Count} 个模组：{string.Join("、", result.Installed)}");
        if (result.Duplicates.Count > 0)
            parts.Add($"重复跳过 {result.Duplicates.Count} 个：{string.Join("、", result.Duplicates)}");
        if (result.Warnings.Count > 0)
            parts.Add($"未识别 {result.Warnings.Count} 个目录");
        StatusText = parts.Count > 0 ? string.Join("；", parts) : "未安装新模组。";
    }

    /// <summary>骑砍 2 进程是否正在运行；运行时 Modules 下 DLL 被进程加载锁定，无法卸载 / 覆盖。</summary>
    public static bool IsGameRunning()
    {
        foreach (var name in new[] { "Bannerlord", "Bannerlord.Native" })
        {
            if (Process.GetProcessesByName(name).Length > 0) return true;
        }
        return false;
    }

    public void UninstallMod(ModItemVm? item)
    {
        if (item is null) return;
        if (item.IsWorkshop)
        {
            StatusText = $"“{item.DisplayName}”来自 Steam 创意工坊，请在 Steam 创意工坊页面取消订阅后自动移除，本管理器不删除工坊文件。";
            return;
        }
        if (item.Protected)
        {
            StatusText = $"“{item.DisplayName}”为游戏官方本体 / DLC，不可在本管理器内卸载。";
            return;
        }

        if (IsGameRunning())
        {
            StatusText = LocalizationService.Get("GameRunningMessage");
            return;
        }

        var dir = item.Mod.FullDirectory;
        if (!Directory.Exists(dir))
        {
            StatusText = $"模组目录已不存在：{dir}";
            return;
        }

        try
        {
            DeleteToRecycleBin(dir);
        }
        catch (Exception ex)
        {
            StatusText = $"卸载失败，目录可能被占用：{ex.Message}";
            return;
        }

        PurgeModFromOrder(item.Id);
        Scan();
        StatusText = $"已卸载到回收站：{item.DisplayName}。可从回收站还原。";
    }

    /// <summary>把目录 / 文件移入回收站（可还原），而不是永久删除。</summary>
    private static void DeleteToRecycleBin(string path)
    {
        if (Directory.Exists(path))
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        else if (File.Exists(path))
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }

    /// <summary>从当前块与独立项中移除指定 Id 的引用；块清空时整块一并移除。</summary>
    private void PurgeModFromOrder(string modId)
    {
        foreach (var group in Groups.ToList())
        {
            foreach (var member in group.Members.ToList())
            {
                if (string.Equals(member.ModId, modId, StringComparison.OrdinalIgnoreCase))
                    group.Members.Remove(member);
            }
            if (group.Members.Count == 0)
            {
                Groups.Remove(group);
                var entry = Order.FirstOrDefault(e => e.Kind == EntryKind.Group && e.RefKey == group.Key);
                if (entry is not null) Order.Remove(entry);
            }
        }

        foreach (var entry in Order.ToList())
        {
            if (entry.Kind == EntryKind.Standalone &&
                string.Equals(entry.RefKey, modId, StringComparison.OrdinalIgnoreCase))
            {
                Order.Remove(entry);
            }
        }
    }

    /// <summary>把左侧勾选的模组打包成一个新块，追加到加载顺序末尾。</summary>
    public void MakeGroupFromSelection() =>
        AddItemsToOrder(AllMods.Where(m => m.IsSelected).ToList(), asGroup: true);

    /// <summary>把左侧勾选的模组作为块外独立模组加入加载顺序末尾。</summary>
    public void AddSelectedAsStandalone() =>
        AddItemsToOrder(AllMods.Where(m => m.IsSelected).ToList(), asGroup: false);

    /// <summary>
    /// 把指定模组列表加入当前顺序；asGroup=true 打包成一个新块，否则作为独立项。
    /// targetIndex 指定落点插入位置（null 追加末尾）；供顶部勾选按钮与左侧拖拽加入共用。
    /// </summary>
    public void AddItemsToOrder(List<ModItemVm> selected, bool asGroup, int? targetIndex = null)
    {
        if (selected.Count == 0)
        {
            StatusText = "请先勾选要加入的模组。";
            return;
        }

        var occupied = CurrentOrderModIds();
        var duplicates = selected.Where(m => occupied.Contains(m.Id)).Select(m => m.Id).ToList();
        if (duplicates.Count > 0)
        {
            StatusText = asGroup
                ? $"以下模组已在加载顺序中，未打包：{FormatDuplicates(duplicates)}。请先移除原有条目再打包。"
                : $"以下模组已在加载顺序中，未加入：{FormatDuplicates(duplicates)}。请先移除原有条目。";
            return;
        }

        PushUndo();
        var index = Math.Clamp(targetIndex ?? Order.Count, 0, Order.Count);

        if (asGroup)
        {
            var group = new ModGroup
            {
                Key = $"group-{Guid.NewGuid():N}",
                Name = $"新块 {Groups.Count + 1}",
                Tag = "未分类",
                LockInnerOrder = true,
            };

            foreach (var item in selected)
            {
                group.Members.Add(new GroupMember { ModId = item.Id, Enabled = true });
                item.IsSelected = false;
            }

            Groups.Add(group);
            Order.Insert(index, new LoadOrderEntry { Kind = EntryKind.Group, RefKey = group.Key, Enabled = true });
            StatusText = $"已打包块“{group.Name}”，含 {group.Members.Count} 个模组。";
        }
        else
        {
            foreach (var item in selected)
            {
                Order.Insert(index++, new LoadOrderEntry { Kind = EntryKind.Standalone, RefKey = item.Id, Enabled = true });
                item.IsSelected = false;
            }
            StatusText = $"已加入 {selected.Count} 个独立模组。";
        }

        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>整块启用/禁用，并同步块内成员状态。</summary>
    public void ToggleGroup(OrderEntryVm? entry)
    {
        var group = entry?.Group;
        if (group is null) return;
        PushUndo();
        var newState = group.Members.Any(m => !m.Enabled);
        foreach (var member in group.Members) member.Enabled = newState;
        entry!.Enabled = newState;

        StatusText = $"块“{group.Name}”已{(newState ? "启用" : "禁用")}。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>展开全部块（独立项不受影响）。</summary>
    public void ExpandAllGroups()
    {
        foreach (var g in Groups) g.IsExpanded = true;
        RebuildOrderView();
    }

    /// <summary>折叠全部块（独立项不受影响）。</summary>
    public void CollapseAllGroups()
    {
        foreach (var g in Groups) g.IsExpanded = false;
        RebuildOrderView();
    }

    /// <summary>从组合中移除整块或独立模组（不卸载模组本体）。</summary>
    public void RemoveEntry(OrderEntryVm? entry)
    {
        if (entry?.Entry is null) return;
        PushUndo();
        if (entry.IsGroup && entry.Group is not null) Groups.Remove(entry.Group);
        Order.Remove(entry.Entry);

        StatusText = $"已移除“{entry.DisplayName}”。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    public void MoveEntryUp(OrderEntryVm? entry) => MoveEntry(entry, -1);

    public void MoveEntryDown(OrderEntryVm? entry) => MoveEntry(entry, +1);

    /// <summary>拖拽/上下移：把条目从当前位置移动到相对位置。</summary>
    public void MoveEntry(OrderEntryVm? entry, int delta)
    {
        if (entry is null) return;
        if (IsSortLocked) { StatusText = LocalizationService.Get("SortLockedMessage"); return; }
        var index = Order.IndexOf(entry.Entry);
        var target = index + delta;
        if (index < 0) return;
        if (target < 0) { StatusText = "已在最顶部，无法上移。"; return; }
        if (target >= Order.Count) { StatusText = "已在最底部，无法下移。"; return; }
        PushUndo();
        Order.Move(index, target);
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>拖拽排序：直接移动到目标索引。</summary>
    public void MoveEntry(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= Order.Count || toIndex < 0 || toIndex >= Order.Count) return;
        if (IsSortLocked) { StatusText = LocalizationService.Get("SortLockedMessage"); return; }
        PushUndo();
        Order.Move(fromIndex, toIndex);
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>多选独立项整体移动到目标索引（保持原有相对顺序）。</summary>
    public void MoveStandalonesToIndex(List<OrderEntryVm> selected, int targetIndex)
    {
        if (selected.Count == 0) return;
        if (IsSortLocked) { StatusText = LocalizationService.Get("SortLockedMessage"); return; }
        var entries = Order.Where(e => selected.Any(v => v.Entry == e)).ToList();
        if (entries.Count == 0) return;

        PushUndo();
        foreach (var e in entries) Order.Remove(e);
        var index = Math.Clamp(targetIndex, 0, Order.Count);
        foreach (var e in entries) Order.Insert(index++, e);

        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>按依赖关系对当前加载顺序做自动拓扑排序（块内 + 块级），一次快照，可撤销。</summary>
    public void AutoSortOrder()
    {
        if (IsSortLocked) { StatusText = LocalizationService.Get("SortLockedMessage"); return; }
        if (Order.Count == 0) { StatusText = "当前加载顺序为空，无需排序。"; return; }

        var allMods = AllMods.Select(m => m.Mod).ToList();
        var plan = _topoSorter.Sort(allMods, Groups, Order);

        PushUndo();

        // 块内：按块内拓扑结果重排成员，成员对象不跨块移动。
        foreach (var sb in plan.Blocks)
        {
            var group = Groups.FirstOrDefault(g => string.Equals(g.Key, sb.Key, StringComparison.OrdinalIgnoreCase));
            if (group is null) continue;
            var members = group.Members.ToList();
            group.Members.Clear();
            foreach (var id in sb.MemberIds)
            {
                var m = members.FirstOrDefault(x => string.Equals(x.ModId, id, StringComparison.OrdinalIgnoreCase));
                if (m is not null) group.Members.Add(m);
            }
        }

        // 块级：保留各条目启用状态，按块级拓扑结果重建顺序。
        var groupEnabled = Order.Where(e => e.Kind == EntryKind.Group)
            .ToDictionary(e => e.RefKey, e => e.Enabled, StringComparer.OrdinalIgnoreCase);
        var standaloneEnabled = Order.Where(e => e.Kind == EntryKind.Standalone)
            .ToDictionary(e => e.RefKey, e => e.Enabled, StringComparer.OrdinalIgnoreCase);
        Order.Clear();
        foreach (var entry in plan.Order)
        {
            var enabled = entry.Kind == EntryKind.Group
                ? groupEnabled.GetValueOrDefault(entry.RefKey, true)
                : standaloneEnabled.GetValueOrDefault(entry.RefKey, true);
            Order.Add(new LoadOrderEntry { Kind = entry.Kind, RefKey = entry.RefKey, Enabled = enabled });
        }

        StatusText = "已按依赖关系自动排序；不满意可 Ctrl+Z 撤销。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    // ---- 批量操作：整批只压一次撤销快照，Ctrl+Z 一步整体回退 ----

    /// <summary>批量移除多条目（整块 / 独立项），一次快照。</summary>
    public void RemoveEntries(IList<OrderEntryVm> entries)
    {
        var list = entries.Where(e => e?.Entry is not null).ToList();
        if (list.Count == 0) return;

        PushUndo();
        foreach (var entry in list)
        {
            if (entry.IsGroup && entry.Group is not null) Groups.Remove(entry.Group);
            Order.Remove(entry.Entry);
        }

        StatusText = $"已移除 {list.Count} 个条目。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>批量把成员从块内移除（不成为独立项），一次快照。</summary>
    public void RemoveMembersFromOrder(IList<MemberVm> members)
    {
        var list = members.Where(m => m is not null).ToList();
        if (list.Count == 0) return;

        PushUndo();
        foreach (var member in list)
        {
            var group = FindGroupOfMember(member);
            if (group is null) continue;
            group.Members.Remove(member.Member);
            RemoveEmptyGroup(group);
        }

        StatusText = $"已从块内移除 {list.Count} 个成员。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>批量把独立项并入目标展开块，一次快照。</summary>
    public void PromoteStandalonesToGroup(IList<OrderEntryVm> standalones, OrderEntryVm targetGroupEntry)
    {
        var target = targetGroupEntry.Group;
        if (target is null) return;
        var list = standalones.Where(s => s is not null && !s.IsGroup).ToList();
        if (list.Count == 0) return;

        PushUndo();
        foreach (var standalone in list)
        {
            var modId = standalone.Entry.RefKey;
            if (target.Members.Any(m => string.Equals(m.ModId, modId, StringComparison.OrdinalIgnoreCase))) continue;
            target.Members.Add(new GroupMember { ModId = modId, Enabled = standalone.Enabled });
            Order.Remove(standalone.Entry);
        }

        StatusText = $"已把 {list.Count} 个独立模组并入块“{target.Name}”。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>批量把成员拖出块外成为独立项，插入落点索引，一次快照。</summary>
    public void DetachMembersToStandalone(IList<MemberVm> members, int? orderIndex)
    {
        var list = members.Where(m => m is not null).ToList();
        if (list.Count == 0) return;

        PushUndo();
        var index = orderIndex ?? Order.Count;
        foreach (var member in list)
        {
            var group = FindGroupOfMember(member);
            if (group is null) continue;
            var enabled = member.Member.Enabled;
            group.Members.Remove(member.Member);
            RemoveEmptyGroup(group);

            index = Math.Clamp(index, 0, Order.Count);
            Order.Insert(index++, new LoadOrderEntry { Kind = EntryKind.Standalone, RefKey = member.ModId, Enabled = enabled });
        }

        StatusText = $"已将 {list.Count} 个成员移出，成为独立模组。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>批量把成员移入目标块（异块），一次快照。</summary>
    public void MoveMembersToGroup(IList<MemberVm> members, OrderEntryVm targetGroupEntry)
    {
        var target = targetGroupEntry.Group;
        if (target is null) return;
        var list = members.Where(m => m is not null).ToList();
        if (list.Count == 0) return;

        PushUndo();
        foreach (var member in list)
        {
            var source = FindGroupOfMember(member);
            if (source is null || source.Key == target.Key) continue;
            if (target.Members.Any(m => string.Equals(m.ModId, member.ModId, StringComparison.OrdinalIgnoreCase))) continue;
            source.Members.Remove(member.Member);
            target.Members.Add(member.Member);
            RemoveEmptyGroup(source);
        }

        StatusText = $"已把 {list.Count} 个成员移入块“{target.Name}”。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>条目在底层顺序中的索引。</summary>
    public int IndexOf(OrderEntryVm entry) => Order.IndexOf(entry.Entry);

    /// <summary>当前顺序条目数。</summary>
    public int OrderCount => Order.Count;

    /// <summary>块内成员上移/下移。</summary>
    public void MoveMember(ModGroup group, GroupMember member, int delta)
    {
        if (IsSortLocked) { StatusText = LocalizationService.Get("SortLockedMessage"); return; }
        var index = group.Members.IndexOf(member);
        var target = index + delta;
        if (index < 0) return;
        if (target < 0) { StatusText = "该成员已在块内最顶部。"; return; }
        if (target >= group.Members.Count) { StatusText = "该成员已在块内最底部。"; return; }
        PushUndo();
        group.Members.Move(index, target);
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>按成员展示包装上移/下移（供界面事件调用）。</summary>
    public void MoveMemberByVm(MemberVm memberVm, int delta)
    {
        var group = Groups.FirstOrDefault(g => g.Members.Contains(memberVm.Member));
        if (group is null) return;
        MoveMember(group, memberVm.Member, delta);
    }

    /// <summary>从块内移除指定成员；块清空时整块一并移除。</summary>
    public void RemoveMember(MemberVm memberVm)
    {
        var group = Groups.FirstOrDefault(g => g.Members.Contains(memberVm.Member));
        if (group is null) return;
        PushUndo();

        var display = memberVm.DisplayName;
        group.Members.Remove(memberVm.Member);

        if (group.Members.Count == 0)
        {
            Groups.Remove(group);
            var entry = Order.FirstOrDefault(e => e.Kind == EntryKind.Group && e.RefKey == group.Key);
            if (entry is not null) Order.Remove(entry);
            StatusText = $"已移除成员“{display}”，块“{group.Name}”已清空并整块移除。";
        }
        else
        {
            StatusText = $"已从块“{group.Name}”移除成员“{display}”。";
        }

        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    private ModGroup? FindGroupOfMember(MemberVm memberVm) =>
        Groups.FirstOrDefault(g => g.Members.Contains(memberVm.Member));

    private void RemoveEmptyGroup(ModGroup group)
    {
        if (group.Members.Count > 0) return;
        Groups.Remove(group);
        var entry = Order.FirstOrDefault(e => e.Kind == EntryKind.Group && e.RefKey == group.Key);
        if (entry is not null) Order.Remove(entry);
    }

    /// <summary>成员在所属块内的索引（未找到返回 -1）。</summary>
    public int MemberIndexOf(ModGroup group, MemberVm memberVm) => group.Members.IndexOf(memberVm.Member);

    /// <summary>块内成员拖拽排序：移动到目标成员位置；目标为 null 时追加块末尾。</summary>
    public void MoveMemberToIndex(ModGroup group, GroupMember member, int? targetIndex)
    {
        var index = group.Members.IndexOf(member);
        if (index < 0) return;
        PushUndo();
        var target = targetIndex ?? group.Members.Count - 1;
        target = Math.Clamp(target, 0, group.Members.Count - 1);
        group.Members.Move(index, target);
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>成员拖到块外：从块内移除并成为独立项，插到指定顺序位置（null 追加末尾）。</summary>
    public void DetachMemberToStandalone(MemberVm memberVm, int? orderIndex)
    {
        var group = FindGroupOfMember(memberVm);
        if (group is null) return;
        PushUndo();

        var member = memberVm.Member;
        var enabled = member.Enabled;
        group.Members.Remove(member);

        var entry = new LoadOrderEntry { Kind = EntryKind.Standalone, RefKey = member.ModId, Enabled = enabled };
        var index = orderIndex ?? Order.Count;
        index = Math.Clamp(index, 0, Order.Count);
        Order.Insert(index, entry);

        RemoveEmptyGroup(group);
        StatusText = $"已将“{memberVm.DisplayName}”从块内移出，成为独立模组。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>成员拖到左侧：直接从块内移除，不成为独立项。</summary>
    public void RemoveMemberFromOrder(MemberVm memberVm)
    {
        var group = FindGroupOfMember(memberVm);
        if (group is null) return;
        PushUndo();

        var display = memberVm.DisplayName;
        group.Members.Remove(memberVm.Member);
        RemoveEmptyGroup(group);

        StatusText = $"已从块内移除“{display}”。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>成员拖入另一块：从原块移除并加入目标块；同块交由块内排序处理。</summary>
    public void MoveMemberToGroup(MemberVm memberVm, OrderEntryVm targetGroupEntry)
    {
        var target = targetGroupEntry.Group;
        if (target is null)
        {
            StatusText = "目标不是模组块。";
            return;
        }

        var source = FindGroupOfMember(memberVm);
        if (source is null || source.Key == target.Key) return;

        var member = memberVm.Member;
        if (target.Members.Any(m => string.Equals(m.ModId, member.ModId, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = $"“{memberVm.DisplayName}”已在目标块内。";
            return;
        }

        PushUndo();
        source.Members.Remove(member);
        target.Members.Add(member);
        RemoveEmptyGroup(source);

        StatusText = $"已把“{memberVm.DisplayName}”移入块“{target.Name}”。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>独立项拖入块内：从顺序移除并加入目标块，保留原启用状态。</summary>
    public void PromoteStandaloneToGroup(OrderEntryVm standalone, OrderEntryVm targetGroupEntry)
    {
        var target = targetGroupEntry.Group;
        if (target is null || standalone.IsGroup) return;
        // 已折叠的块不接收独立项并入，整体按条目排序处理。
        if (!target.IsExpanded)
        {
            StatusText = $"块“{target.Name}”已折叠，独立项不并入其中；可先展开块再拖入。";
            return;
        }

        var modId = standalone.Entry.RefKey;
        if (target.Members.Any(m => string.Equals(m.ModId, modId, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = "该模组已在目标块内。";
            return;
        }

        PushUndo();
        target.Members.Add(new GroupMember { ModId = modId, Enabled = standalone.Enabled });
        Order.Remove(standalone.Entry);

        StatusText = $"已把独立模组“{standalone.DisplayName}”并入块“{target.Name}”。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>
    /// 成员落点统一处理：同块内排序；异块移入目标块；块外（含独立项区 / 空白）出块变独立项。
    /// </summary>
    public void DropMember(MemberVm member, OrderEntryVm? targetEntry, MemberVm? targetMember)
    {
        var source = FindGroupOfMember(member);
        if (source is null) return;

        // 仅展开的块才接收成员并入；已折叠块按独立项整体对待，落点不触发入块。
        if (targetEntry is { IsGroup: true, IsExpanded: true } && targetEntry.Group is not null)
        {
            if (source.Key == targetEntry.Group.Key)
            {
                var index = targetMember is null ? (int?)null : MemberIndexOf(source, targetMember);
                MoveMemberToIndex(source, member.Member, index);
            }
            else
            {
                MoveMemberToGroup(member, targetEntry);
            }
            return;
        }

        var orderIndex = targetEntry is null ? (int?)null : IndexOf(targetEntry);
        DetachMemberToStandalone(member, orderIndex);
    }

    /// <summary>把左侧勾选的模组追加进指定块；已在顺序中的（含块内重复）阻拦并列出。</summary>
    public void AddSelectedToGroup(OrderEntryVm? entry) =>
        AddItemsToGroup(entry, AllMods.Where(m => m.IsSelected).ToList());

    /// <summary>把指定模组列表追加进指定块；供「＋成员」按钮与左侧拖入块内共用。</summary>
    public void AddItemsToGroup(OrderEntryVm? entry, List<ModItemVm> selected)
    {
        var group = entry?.Group;
        if (group is null)
        {
            StatusText = "请先选中一个块，再追加成员。";
            return;
        }

        if (selected.Count == 0)
        {
            StatusText = "请先勾选要加入块的模组。";
            return;
        }

        var occupied = CurrentOrderModIds();
        var duplicates = selected.Where(m => occupied.Contains(m.Id)).Select(m => m.Id).ToList();
        if (duplicates.Count > 0)
        {
            StatusText = $"以下模组已在加载顺序中，未加入块：{FormatDuplicates(duplicates)}。请先移除原有条目。";
            return;
        }

        PushUndo();
        foreach (var item in selected)
        {
            group.Members.Add(new GroupMember { ModId = item.Id, Enabled = true });
            item.IsSelected = false;
        }

        StatusText = $"已向块“{group.Name}”追加 {selected.Count} 个模组。";
        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
    }

    /// <summary>保存当前组合为预设。</summary>
    public void SavePreset()
    {
        var name = string.IsNullOrWhiteSpace(CurrentPresetName) ? SelectedPreset : CurrentPresetName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusText = "请填写预设名称。";
            return;
        }

        var preset = new ModPreset { Name = name };
        preset.Groups.AddRange(Groups);
        preset.OrderEntries.AddRange(Order);
        _presetRepo.Save(preset);

        RefreshPresetNames();
        SelectedPreset = name;
        CurrentPresetName = name;
        RememberPreset(name);
        StatusText = $"预设“{name}”已保存。";
        ClearDirty();
    }

    /// <summary>加载选定预设，替换当前组合；本地不存在的模组自动跳过并汇总。</summary>
    public void LoadPreset()
    {
        var preset = _presetRepo.Load(SelectedPreset);
        if (preset is null)
        {
            StatusText = "预设不存在或已损坏。";
            return;
        }

        var missing = ApplyPreset(preset);

        SelectedPreset = preset.Name;
        CurrentPresetName = preset.Name;
        RememberPreset(preset.Name);
        RebuildOrderView();
        RefreshIssues();
        ReportMissing(missing);
        if (missing.Count == 0) StatusText = $"已载入预设“{preset.Name}”。";
        ClearDirty();
    }

    /// <summary>
    /// 用预设内容替换当前组与顺序；本地未安装的模组（块成员 / 独立项）跳过，
    /// 整块成员全部缺失则整块剔除。返回被跳过的缺失模组 Id 列表。
    /// </summary>
    private List<string> ApplyPreset(ModPreset preset)
    {
        var local = LocalModIds();
        var missing = new List<string>();

        var keptGroups = new List<ModGroup>();
        foreach (var group in preset.Groups)
        {
            var alive = group.Members.Where(m => local.Contains(m.ModId)).ToList();
            missing.AddRange(group.Members.Where(m => !local.Contains(m.ModId)).Select(m => m.ModId));
            if (alive.Count == 0) continue;
            group.Members.Clear();
            foreach (var member in alive) group.Members.Add(member);
            keptGroups.Add(group);
        }

        var keptEntries = new List<LoadOrderEntry>();
        foreach (var entry in preset.OrderEntries)
        {
            if (entry.Kind == EntryKind.Standalone)
            {
                if (!local.Contains(entry.RefKey))
                {
                    missing.Add(entry.RefKey);
                    continue;
                }
                keptEntries.Add(entry);
            }
            else if (keptGroups.Any(g => string.Equals(g.Key, entry.RefKey, StringComparison.OrdinalIgnoreCase)))
            {
                keptEntries.Add(entry);
            }
        }

        Groups.Clear();
        Order.Clear();
        _undoStack.Clear();
        foreach (var g in keptGroups)
        {
            g.IsExpanded = false;
            Groups.Add(g);
        }
        foreach (var e in keptEntries) Order.Add(e);

        return missing;
    }

    /// <summary>把导入 / 加载时缺失的模组追加到校验列表并写状态提示。</summary>
    private void ReportMissing(List<string> missing)
    {
        var distinct = missing.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (distinct.Count == 0) return;

        foreach (var id in distinct)
            Issues.Add(new IssueItemVm(id, $"[缺失模组] {FindMod(id)?.DisplayName ?? id}：当前本地未安装，已跳过。"));
        StatusText = $"注意：{distinct.Count} 个模组当前本地未安装，已跳过：{FormatDuplicates(distinct)}。";
    }

    /// <summary>启动时自动恢复上次记录的整体预设。</summary>
    private void AutoLoadLastPreset()
    {
        var last = _sessionRepo.Load().LastPresetName;
        if (string.IsNullOrWhiteSpace(last)) return;
        if (!PresetNames.Contains(last)) return;
        SelectedPreset = last;
        LoadPreset();
    }

    private void RememberPreset(string name)
    {
        var state = _sessionRepo.Load();
        state.LastPresetName = name;
        _sessionRepo.Save(state);
    }

    private void PersistBlsePreference(bool launchWithBlse)
    {
        var state = _sessionRepo.Load();
        state.LaunchWithBlse = launchWithBlse;
        _sessionRepo.Save(state);
    }

    /// <summary>删除当前选中的整体排序预设（删除确认弹窗由界面完成）。</summary>
    public void DeletePreset()
    {
        var name = SelectedPreset;
        if (string.IsNullOrWhiteSpace(name) && PresetNames.Count > 0)
            name = PresetNames[0];
        if (string.IsNullOrWhiteSpace(name)) return;

        _presetRepo.Delete(name);
        if (string.Equals(_sessionRepo.Load().LastPresetName, name, StringComparison.OrdinalIgnoreCase))
        {
            var state = _sessionRepo.Load();
            state.LastPresetName = string.Empty;
            _sessionRepo.Save(state);
        }
        StatusText = $"预设“{name}”已删除。";
        SelectedPreset = string.Empty;
        CurrentPresetName = string.Empty;
        RefreshPresetNames();
    }

    /// <summary>是否已存在同名块模板（忽略大小写）。</summary>
    public bool GroupPresetExists(string name) => _groupPresetRepo.Exists(name);

    /// <summary>解析要另存为模板的块与模板名；找不到块或名称为空返回 false。</summary>
    public bool TryResolveGroupForSave(OrderEntryVm? entry, out ModGroup group, out string name)
    {
        group = null!;
        name = string.Empty;
        entry ??= OrderView.FirstOrDefault(v => v.IsGroup);
        if (entry?.Group is null) return false;

        group = entry.Group;
        name = string.IsNullOrWhiteSpace(PresetName) ? group.Name : PresetName.Trim();
        return !string.IsNullOrWhiteSpace(name);
    }

    /// <summary>把当前选中的块保存为可复用块模板。未选中时默认取第一个块。</summary>
    public void SaveGroupPreset(OrderEntryVm? entry)
    {
        entry ??= OrderView.FirstOrDefault(v => v.IsGroup);
        if (entry?.Group is null)
        {
            StatusText = "请先在右侧打包或选中一个块。";
            return;
        }

        var group = entry.Group;
        var name = string.IsNullOrWhiteSpace(PresetName) ? group.Name : PresetName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusText = "请填写模板名称。";
            return;
        }

        var preset = new GroupPreset { Name = name, Tag = group.Tag };
        foreach (var m in group.Members)
            preset.Members.Add(new GroupMember { ModId = m.ModId, RequiredVersion = m.RequiredVersion, Enabled = m.Enabled });
        _groupPresetRepo.Save(preset);

        PresetName = string.Empty;
        RefreshGroupPresetNames();
        SelectedGroupPreset = name;
        StatusText = $"块模板“{name}”已保存。";
    }

    /// <summary>把选中的块模板整组加入当前顺序末尾。</summary>
    public void AddGroupPresetToOrder()
    {
        var name = SelectedGroupPreset;
        if (string.IsNullOrWhiteSpace(name) && GroupPresetNames.Count > 0)
            name = GroupPresetNames[0];

        var preset = _groupPresetRepo.Load(name);
        if (preset is null)
        {
            StatusText = "块模板不存在或已损坏。";
            return;
        }

        var local = LocalModIds();
        var alive = preset.Members.Where(m => local.Contains(m.ModId)).ToList();
        var missing = preset.Members.Where(m => !local.Contains(m.ModId)).Select(m => m.ModId).ToList();
        if (alive.Count == 0)
        {
            StatusText = $"模板“{preset.Name}”中的模组当前本地均未安装，未加入。";
            return;
        }

        var occupied = CurrentOrderModIds();
        var duplicates = alive.Where(m => occupied.Contains(m.ModId)).Select(m => m.ModId).ToList();
        if (duplicates.Count > 0)
        {
            StatusText = $"模板“{preset.Name}”中以下模组已在顺序中，未加入：{FormatDuplicates(duplicates)}。请先移除原有条目。";
            return;
        }

        var group = new ModGroup
        {
            Key = $"group-{Guid.NewGuid():N}",
            Name = preset.Name,
            Tag = string.IsNullOrWhiteSpace(preset.Tag) ? "未分类" : preset.Tag,
            LockInnerOrder = true,
        };
        foreach (var m in alive)
            group.Members.Add(new GroupMember { ModId = m.ModId, RequiredVersion = m.RequiredVersion, Enabled = m.Enabled });

        Groups.Add(group);
        Order.Add(new LoadOrderEntry { Kind = EntryKind.Group, RefKey = group.Key, Enabled = true });

        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
        ReportMissing(missing);
        if (missing.Count == 0) StatusText = $"已加入块模板“{preset.Name}”，含 {group.Members.Count} 个模组。";
    }

    /// <summary>删除选中的块模板。</summary>
    public void DeleteGroupPreset()
    {
        var name = SelectedGroupPreset;
        if (string.IsNullOrWhiteSpace(name) && GroupPresetNames.Count > 0)
            name = GroupPresetNames[0];
        if (string.IsNullOrWhiteSpace(name)) return;

        _groupPresetRepo.Delete(name);
        StatusText = $"块模板“{name}”已删除。";
        SelectedGroupPreset = string.Empty;
        RefreshGroupPresetNames();
    }

    private void RefreshGroupPresetNames()
    {
        GroupPresetNames.Clear();
        foreach (var name in _groupPresetRepo.ListNames()) GroupPresetNames.Add(name);
        RaiseCanExecute();
    }

    /// <summary>
    /// 先把当前顺序与勾选写回官方配置，再直接启动游戏本体（带模块命令行参数），
    /// 跳过官方启动器 UI；模块加载顺序由命令行中的 _MODULES_ 列表决定。
    /// </summary>
    public void LaunchGame()
    {
        var entries = ExpandOrderEntries();
        try
        {
            _writer.WriteReal(entries);
        }
        catch (Exception ex)
        {
            StatusText = $"写入启动器配置失败：{ex.Message}";
            return;
        }

        var shippingDir = Path.Combine(GameDirectory, "bin", "Win64_Shipping_Client");
        var enabledIds = entries.Where(e => e.Enabled).Select(e => e.Id).ToList();

        // _MODULES_*模块Id1*模块Id2*...*_MODULES_：首尾包裹、星号分隔，顺序即加载顺序。
        var modulesArg = "_MODULES_*" + string.Join("*", enabledIds) + "*_MODULES_";

        // BLSE 模式优先 Standalone 启动器；否则优先本体 Bannerlord.exe，Steam API 初始化异常时回退 Native.exe。
        var candidates = new List<string>();
        if (IsBlseLaunch)
            candidates.Add(Path.Combine(shippingDir, "Bannerlord.BLSE.Standalone.exe"));
        candidates.Add(Path.Combine(shippingDir, "Bannerlord.exe"));
        candidates.Add(Path.Combine(shippingDir, "Bannerlord.Native.exe"));

        foreach (var exe in candidates)
        {
            if (!File.Exists(exe)) continue;
            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    WorkingDirectory = shippingDir,
                    UseShellExecute = false,
                };
                // ArgumentList 逐项入参，自动为含空格 / 特殊字符的模块 Id 加引号转义。
                psi.ArgumentList.Add("/singleplayer");
                psi.ArgumentList.Add(modulesArg);
                psi.ArgumentList.Add("/anticheat");

                Process.Start(psi);
                var viaBlse = IsBlseLaunch && Path.GetFileName(exe).Equals("Bannerlord.BLSE.Standalone.exe", StringComparison.OrdinalIgnoreCase);
                StatusText = viaBlse
                    ? $"已通过 BLSE 启动游戏（{enabledIds.Count} 个模组），未经过官方启动器。"
                    : $"已直接启动游戏（{enabledIds.Count} 个模组），未经过官方启动器。";
                return;
            }
            catch (Exception ex)
            {
                StatusText = $"启动 {Path.GetFileName(exe)} 失败：{ex.Message}";
            }
        }

        StatusText = $"找不到游戏可执行文件：{shippingDir}";
    }

    /// <summary>把当前模组顺序导出为 XML 文件（先输出到程序目录，便于核对，不直接覆盖游戏配置）。</summary>
    public void Export()
    {
        var entries = ExpandOrderEntries();
        var path = Path.Combine(AppContext.BaseDirectory, "exported-launcherdata.xml");
        try
        {
            _writer.Write(path, entries);
            StatusText = $"已导出 {entries.Count} 个模组到：{path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            CrashLogger.Log(ex, $"导出 XML 失败：{path}");
            StatusText = $"导出 XML 失败：{ex.Message}";
        }
    }

    /// <summary>块分享文件的 JSON 序列化选项。</summary>
    private static readonly JsonSerializerOptions ShareJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>把选中的块导出为独立分享文件（JSON），脱离整体预设单独分发。</summary>
    public void ExportGroupToFile(OrderEntryVm? entry, string path)
    {
        entry ??= OrderView.FirstOrDefault(v => v.IsGroup);
        if (entry?.Group is null)
        {
            StatusText = "请先在右侧选中一个块，再导出分享文件。";
            return;
        }

        var g = entry.Group;
        var preset = new GroupPreset { Name = g.Name, Tag = g.Tag };
        foreach (var m in g.Members)
            preset.Members.Add(new GroupMember { ModId = m.ModId, RequiredVersion = m.RequiredVersion, Enabled = m.Enabled });
        path = NormalizeJsonPath(path);
        if (string.IsNullOrWhiteSpace(path))
        {
            StatusText = "未选择导出文件。";
            return;
        }

        PersistentJson.Write(path, preset);
        StatusText = $"块“{g.Name}”已导出到：{path}";
    }

    /// <summary>从分享文件导入一个块，作为新块追加到加载顺序末尾。</summary>
    public void ImportGroupFromFile(string path)
    {
        if (!TryReadJsonFile(path, out var json)) return;

        GroupPreset? preset;
        try
        {
            preset = JsonSerializer.Deserialize<GroupPreset>(json, ShareJsonOptions);
        }
        catch (JsonException ex)
        {
            CrashLogger.Log(ex, "分享文件解析失败");
            StatusText = "分享文件已损坏，无法导入。";
            return;
        }

        if (preset is null || preset.Members.Count == 0)
        {
            StatusText = "分享文件中没有可导入的块成员。";
            return;
        }

        var local = LocalModIds();
        var alive = preset.Members.Where(m => local.Contains(m.ModId)).ToList();
        var missing = preset.Members.Where(m => !local.Contains(m.ModId)).Select(m => m.ModId).ToList();
        if (alive.Count == 0)
        {
            StatusText = "分享文件中的模组当前本地均未安装，未导入。";
            return;
        }

        var occupied = CurrentOrderModIds();
        var duplicates = alive.Where(m => occupied.Contains(m.ModId)).Select(m => m.ModId).ToList();
        if (duplicates.Count > 0)
        {
            StatusText = $"以下模组已在加载顺序中，未导入：{FormatDuplicates(duplicates)}。请先移除原有条目。";
            return;
        }

        PushUndo();
        var group = new ModGroup
        {
            Key = $"group-{Guid.NewGuid():N}",
            Name = string.IsNullOrWhiteSpace(preset.Name) ? "导入块" : preset.Name,
            Tag = string.IsNullOrWhiteSpace(preset.Tag) ? "未分类" : preset.Tag,
            LockInnerOrder = true,
        };
        foreach (var m in alive)
            group.Members.Add(new GroupMember { ModId = m.ModId, RequiredVersion = m.RequiredVersion, Enabled = m.Enabled });

        Groups.Add(group);
        Order.Add(new LoadOrderEntry { Kind = EntryKind.Group, RefKey = group.Key, Enabled = true });

        MarkDirty();
        RebuildOrderView();
        RefreshIssues();
        ReportMissing(missing);
        if (missing.Count == 0) StatusText = $"已从文件导入块“{group.Name}”，含 {group.Members.Count} 个模组。";
    }

    /// <summary>把当前整体预设导出为独立分享 JSON 文件，脱离本机预设目录单独分发。</summary>
    public void ExportPresetToFile(string path)
    {
        var name = string.IsNullOrWhiteSpace(CurrentPresetName) ? SelectedPreset : CurrentPresetName.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "未命名预设";

        var preset = new ModPreset { Name = name };
        preset.Groups.AddRange(Groups);
        preset.OrderEntries.AddRange(Order);
        path = NormalizeJsonPath(path);
        if (string.IsNullOrWhiteSpace(path))
        {
            StatusText = "未选择导出文件。";
            return;
        }

        PersistentJson.Write(path, preset);
        StatusText = $"预设“{preset.Name}”已导出到：{path}";
    }

    /// <summary>从分享 JSON 文件导入一套整体预设，替换当前块与顺序组合。</summary>
    public void ImportPresetFromFile(string path)
    {
        if (!TryReadJsonFile(path, out var json)) return;

        ModPreset? preset;
        try
        {
            preset = JsonSerializer.Deserialize<ModPreset>(json, ShareJsonOptions);
        }
        catch (JsonException ex)
        {
            CrashLogger.Log(ex, "预设文件解析失败");
            StatusText = "预设文件已损坏，无法导入。";
            return;
        }

        if (preset is null)
        {
            StatusText = "预设文件中没有可导入的内容。";
            return;
        }

        var missing = ApplyPreset(preset);

        SelectedPreset = preset.Name;
        CurrentPresetName = preset.Name;
        RememberPreset(preset.Name);
        RebuildOrderView();
        RefreshIssues();
        ReportMissing(missing);
        if (missing.Count == 0) StatusText = $"已从文件导入预设“{preset.Name}”。";
        ClearDirty();
    }

    /// <summary>展开当前顺序，得到有序启用模组 Id 列表。</summary>
    public List<string> ExpandEnabledIds()
    {
        var ids = new List<string>();
        foreach (var entry in Order)
        {
            if (!entry.Enabled) continue;
            if (entry.Kind == EntryKind.Group)
            {
                var group = Groups.FirstOrDefault(g => g.Key == entry.RefKey);
                if (group is null) continue;
                ids.AddRange(group.Members.Where(m => m.Enabled).Select(m => m.ModId));
            }
            else
            {
                ids.Add(entry.RefKey);
            }
        }

        return ids;
    }

    /// <summary>
    /// 展开为有序的 (Id, Enabled) 列表，用于写回 LauncherData.xml。
    /// 块内成员按块内顺序；块整体禁用时，其成员一并记为未启用。
    /// </summary>
    public List<ModOrderEntry> ExpandOrderEntries()
    {
        var list = new List<ModOrderEntry>();
        foreach (var entry in Order)
        {
            if (entry.Kind == EntryKind.Group)
            {
                var group = Groups.FirstOrDefault(g => g.Key == entry.RefKey);
                if (group is null) continue;
                foreach (var m in group.Members)
                    list.Add(new ModOrderEntry(m.ModId, m.Enabled && entry.Enabled));
            }
            else
            {
                list.Add(new ModOrderEntry(entry.RefKey, entry.Enabled));
            }
        }

        return list;
    }

    /// <summary>在左侧列表定位指定模组；若被当前搜索 / 筛选隐藏则先重置筛选条件，返回是否找到。</summary>
    public ModItemVm? LocateMod(string id)
    {
        var item = AllMods.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        if (item is null) return null;

        if (!FilteredMods.Contains(item))
        {
            SearchText = string.Empty;
            SelectedCategory = "全部";
            SelectedSize = "全部";
            SelectedSource = "全部";
            ApplyFilter();
        }
        return item;
    }

    /// <summary>全选当前筛选结果中尚未加入顺序的模组。</summary>
    public void SelectAllFiltered()
    {
        foreach (var item in FilteredMods)
            if (!item.IsInOrder) item.IsSelected = true;
    }

    /// <summary>反选当前筛选结果中尚未加入顺序的模组。</summary>
    public void InvertFiltered()
    {
        foreach (var item in FilteredMods)
            if (!item.IsInOrder) item.IsSelected = !item.IsSelected;
    }

    /// <summary>按名称 / Id 关键字、类型、体量筛选并排序左侧列表，序号沿用全量位置。</summary>
    private void ApplyFilter()
    {
        FilteredMods.Clear();
        var key = (SearchText ?? string.Empty).Trim();
        var category = string.IsNullOrWhiteSpace(SelectedCategory) ? "全部" : SelectedCategory;
        var size = string.IsNullOrWhiteSpace(SelectedSize) ? "全部" : SelectedSize;
        var source = string.IsNullOrWhiteSpace(SelectedSource) ? "全部" : SelectedSource;

        var matched = AllMods.Where(item =>
        {
            var matchText = string.IsNullOrWhiteSpace(key) ||
                            item.DisplayName.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                            item.Id.Contains(key, StringComparison.OrdinalIgnoreCase);
            var matchCategory = category == "全部" || item.Category == category;
            var matchSize = size == "全部" || item.SizeLabel == size;
            var matchSource = source switch
            {
                "官方" => item.Official,
                "工坊" => item.IsWorkshop,
                "第三方" => !item.Official && !item.IsWorkshop,
                _ => true,
            };
            return matchText && matchCategory && matchSize && matchSource;
        }).ToList();

        matched.Sort(CompareMods);

        foreach (var item in matched) FilteredMods.Add(item);
    }

    /// <summary>按当前排序键比较；同名/同档位再按名称兜底。</summary>
    private int CompareMods(ModItemVm a, ModItemVm b)
    {
        int cmp = SortKey switch
        {
            "Index" => a.Index.CompareTo(b.Index),
            "Category" => a.CategoryOrder != b.CategoryOrder
                ? a.CategoryOrder.CompareTo(b.CategoryOrder)
                : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase),
            "Size" => a.SizeTier != b.SizeTier
                ? a.SizeTier.CompareTo(b.SizeTier)
                : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase),
            _ => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase),
        };
        return SortDesc ? -cmp : cmp;
    }

    private ModInfo? FindMod(string id) =>
        AllMods.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase))?.Mod;

    /// <summary>按 Id 查询本地模组信息（供界面查看依赖等使用；未安装返回 null）。</summary>
    public ModInfo? GetMod(string id) => FindMod(id);

    /// <summary>当前加载顺序中已占用的模组 Id（忽略大小写），含块内成员与独立项。</summary>
    private HashSet<string> CurrentOrderModIds()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Order)
        {
            if (entry.Kind == EntryKind.Standalone)
            {
                set.Add(entry.RefKey);
            }
            else
            {
                var group = Groups.FirstOrDefault(g => g.Key == entry.RefKey);
                if (group is not null)
                    foreach (var m in group.Members) set.Add(m.ModId);
            }
        }
        return set;
    }

    /// <summary>把重复模组 Id 格式化为可读清单（优先显示名）。</summary>
    private string FormatDuplicates(IEnumerable<string> ids) =>
        string.Join("、", ids.Select(id => FindMod(id)?.DisplayName ?? id).Distinct());

    /// <summary>校验并读取 JSON 文件；路径为空 / 不存在 / 是文件夹 / 被占用时提示并返回 false。</summary>
    private bool TryReadJsonFile(string? path, out string json)
    {
        json = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            StatusText = "未选择导入文件。";
            return false;
        }

        try
        {
            if (!File.Exists(path))
            {
                StatusText = $"文件不存在：{path}";
                return false;
            }

            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.Directory))
            {
                StatusText = "所选路径是文件夹，请选择 JSON 文件。";
                return false;
            }

            json = File.ReadAllText(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException or FileNotFoundException)
        {
            CrashLogger.Log(ex, $"读取导入文件失败：{path}");
            StatusText = $"无法读取文件：{ex.Message}";
            return false;
        }
    }

    /// <summary>规整导出路径：去首尾空白，缺少 .json 后缀时补上。</summary>
    private static string NormalizeJsonPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        path = path.Trim();
        return path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? path : path + ".json";
    }

    private void RebuildOrderView()
    {
        OrderView.Clear();
        foreach (var entry in Order)
        {
            ModGroup? group = entry.Kind == EntryKind.Group
                ? Groups.FirstOrDefault(g => g.Key == entry.RefKey)
                : null;
            ModInfo? mod = entry.Kind == EntryKind.Standalone ? FindMod(entry.RefKey) : null;

            var vm = new OrderEntryVm(entry, group, mod, ResolveCategory(mod));

            vm.UpCommand = new RelayCommand<OrderEntryVm>(x => { if (x is not null) MoveEntry(x, -1); });
            vm.DownCommand = new RelayCommand<OrderEntryVm>(x => { if (x is not null) MoveEntry(x, +1); });
            vm.RemoveCommand = new RelayCommand<OrderEntryVm>(x => { if (x is not null) RemoveEntry(x); });
            vm.ToggleCommand = new RelayCommand<OrderEntryVm>(x => { if (x is not null) ToggleGroup(x); });
            vm.OnChanged = MarkDirty;

            if (group is not null)
            {
                foreach (var member in group.Members)
                {
                    var memberMod = FindMod(member.ModId);
                    var mvm = new MemberVm(member, memberMod, ResolveCategory(memberMod)) { Owner = vm };
                    mvm.UpCommand = new RelayCommand<MemberVm>(x => { if (x is not null) MoveMember(group, x.Member, -1); });
                    mvm.DownCommand = new RelayCommand<MemberVm>(x => { if (x is not null) MoveMember(group, x.Member, +1); });
                    mvm.RemoveCommand = new RelayCommand<MemberVm>(x => { if (x is not null) RemoveMember(x); });
                    vm.MembersView.Add(mvm);
                }
            }

            OrderView.Add(vm);
        }

        RefreshOrderMarkers();
    }

    /// <summary>同步左侧“已加入右侧”黑色标记；已加入项不再保留勾选，从右侧移除后自动恢复可勾选。</summary>
    private void RefreshOrderMarkers()
    {
        var occupied = CurrentOrderModIds();
        foreach (var item in AllMods)
        {
            var inOrder = occupied.Contains(item.Id);
            if (inOrder && item.IsSelected) item.IsSelected = false;
            item.IsInOrder = inOrder;
        }
    }

    private void RefreshIssues()
    {
        Issues.Clear();
        var all = AllMods.Select(m => m.Mod).ToList();
        foreach (var issue in _checker.Check(all, Groups, Order))
            Issues.Add(new IssueItemVm(issue.ModId, $"[{issue.Type}] {issue.ModId}：{issue.Message}"));
    }

    private void RefreshPresetNames()
    {
        PresetNames.Clear();
        foreach (var name in _presetRepo.ListNames()) PresetNames.Add(name);
    }

    /// <summary>指定名称的整体预设是否已存在（忽略大小写）。</summary>
    public bool PresetExists(string name) =>
        PresetNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    private void OnModPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModItemVm.IsSelected))
        {
            MakeGroupCommand.RaiseCanExecuteChanged();
            AddStandaloneCommand.RaiseCanExecuteChanged();
        }
    }

    private void RaiseCanExecute()
    {
        LoadPresetCommand.RaiseCanExecuteChanged();
        DeletePresetCommand.RaiseCanExecuteChanged();
        AddGroupPresetCommand.RaiseCanExecuteChanged();
        DeleteGroupPresetCommand.RaiseCanExecuteChanged();
        MakeGroupCommand.RaiseCanExecuteChanged();
        AddStandaloneCommand.RaiseCanExecuteChanged();
    }
}
