using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BannerlordGroupLauncher.Models;
using BannerlordGroupLauncher.Services;
using BannerlordGroupLauncher.ViewModels;

namespace BannerlordGroupLauncher.Views;

public partial class MainWindow : Window
{
    private readonly UiStateRepository _uiRepo = new();
    private readonly UiState? _ui;

    /// <summary>左侧 GridView 列宽持久化键，顺序与界面列一致。</summary>
    private static readonly string[] _columnKeys =
    {
        "Check", "Index", "Name", "Category", "Note", "Size", "Version", "Required", "Action"
    };

    private Point _pressPoint;
    private bool _dragging;

    private Point _modPressPoint;
    private bool _modDragging;
    private ModItemVm? _modPressItem;
    private List<ModItemVm> _modDragSelection = new();

    // 左侧行点击选择锚点：与右侧对称，选择态统一到 ModItemVm.IsSelected。
    private ModItemVm? _anchorMod;

    // 右侧多选锚点：独立项与块内成员分属两类，不可混合多选。
    private OrderEntryVm? _anchorEntry;
    private MemberVm? _anchorMember;

    private ScrollViewer? _orderScrollViewer;
    private DispatcherTimer? _edgeScrollTimer;
    // 拖拽期间由 DragOver 持续记录的鼠标视口坐标（OLE 拖拽内 Mouse.GetPosition 不可靠）。
    private Point? _edgePointerPos;

    public MainWindow()
    {
        _ui = _uiRepo.Load();
        InitializeComponent();
        KeyDown += MainWindow_KeyDown;
    }

    private void MainWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            Vm?.Undo();
            e.Handled = true;
        }
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private static OrderEntryVm? EntryFrom(object sender) =>
        sender is Button { DataContext: OrderEntryVm vm } ? vm : null;

    private static MemberVm? MemberFrom(object sender) =>
        sender is MenuItem { DataContext: MemberVm m1 } ? m1 :
        sender is Button { DataContext: MemberVm m2 } ? m2 : null;

    private static ModItemVm? ModItemFrom(object sender) =>
        sender is FrameworkElement { DataContext: ModItemVm vm } ? vm : null;

    // ---- 表头排序 ----
    private void SortHeader_PreviewUp(object sender, MouseButtonEventArgs e) => SortByHeader(sender);

    private void SortByHeader(object sender)
    {
        // sender 为外层铺满列宽的 GridViewColumnHeader，排序键放在内层 Header 内容元素的 Tag 上
        if (sender is GridViewColumnHeader header
            && header.Content is FrameworkElement fe
            && fe.Tag is string key)
            Vm?.SortBy(key);
    }

    // ---- 左侧多选拖拽到右侧 ----
    private void ModList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 滚动条滑块 / 列宽块属于原生 Thumb，直接放行，不记录快照、不干涉原生拖拽。
        if (e.OriginalSource is System.Windows.Controls.Primitives.Thumb) return;

        _modPressPoint = e.GetPosition(ModList);
        _modDragging = false;

        var src = e.OriginalSource as DependencyObject;
        // 名字列是嵌套 ItemsControl，内部 TextBlock 的 DataContext 是分片段 TextSegment，
        // 逐元素反推会丢 ModItemVm；改为向上取 ListViewItem 项容器，其 DataContext 必为 ModItemVm。
        var lvi = FindVisualAncestor<ListViewItem>(src);
        _modPressItem = lvi?.DataContext as ModItemVm;
        _modDragSelection = CurrentLeftSelection();

        // 第一列勾选框由自身控件双向切换 IsSelected；记录锚点供后续 Shift 连选，不重复处理选择。
        if (FindVisualAncestor<CheckBox>(src) is not null)
        {
            if (_modPressItem is { IsInOrder: false }) _anchorMod = _modPressItem;
            return;
        }

        // 操作列按钮（打开文件夹 / 卸载）执行各自命令，不改变选择。
        if (FindVisualAncestor<Button>(src) is not null) return;

        // 行其余区域：按普通 / Ctrl / Shift 驱动 IsSelected。
        var mod = _modPressItem;
        if (mod is null || mod.IsInOrder) return;

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        ApplyModClick(mod, ctrl, shift);
    }

    /// <summary>左侧多选集合：以勾选状态为准（已加入右侧的不可勾选），不依赖 ListBox 原生选中项。</summary>
    private List<ModItemVm> CurrentLeftSelection() =>
        Vm?.AllMods.Where(m => m.IsSelected && !m.IsInOrder).ToList()
        ?? ModList.SelectedItems.Cast<ModItemVm>().ToList();

    private List<ModItemVm> ModListOrdered() =>
        Vm?.FilteredMods.ToList() ?? new List<ModItemVm>();

    /// <summary>左侧行点击选择：普通点击单选、Ctrl 逐个切换、Shift 首尾连选区间。</summary>
    private void ApplyModClick(ModItemVm mod, bool ctrl, bool shift)
    {
        var ordered = ModListOrdered();

        if (shift && _anchorMod is not null && !_anchorMod.IsInOrder && ordered.Contains(_anchorMod))
        {
            SelectModRange(_anchorMod, mod);
            return;
        }

        if (ctrl)
        {
            mod.IsSelected = !mod.IsSelected;
            _anchorMod = mod;
            return;
        }

        // 普通点击：若按下项已在多选集合内，保留现有选择（拖拽起手不清选）；
        // 仅当点的是未选中项时才清空其余、单选当前。
        if (!mod.IsSelected)
        {
            foreach (var m in ordered)
                if (!ReferenceEquals(m, mod)) m.IsSelected = false;
            mod.IsSelected = true;
        }
        _anchorMod = mod;
    }

    /// <summary>按当前可视顺序勾选锚点到目标项之间的区间（已加入右侧的项跳过）。</summary>
    private void SelectModRange(ModItemVm from, ModItemVm to)
    {
        var ordered = ModListOrdered();
        var a = ordered.IndexOf(from);
        var b = ordered.IndexOf(to);
        if (a < 0 || b < 0)
        {
            foreach (var m in ordered) m.IsSelected = false;
            to.IsSelected = true;
            return;
        }

        var lo = Math.Min(a, b);
        var hi = Math.Max(a, b);
        for (var i = 0; i < ordered.Count; i++)
            ordered[i].IsSelected = !ordered[i].IsInOrder && i >= lo && i <= hi;
    }

    private void ModList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _modDragging) return;

        // 滚动条滑块、列宽拖拽块属于原生 Thumb，交给原生处理，不启动模组拖拽。
        if (e.OriginalSource is System.Windows.Controls.Primitives.Thumb) return;

        var pos = e.GetPosition(ModList);
        if (Math.Abs(pos.X - _modPressPoint.X) < 4 && Math.Abs(pos.Y - _modPressPoint.Y) < 4) return;

        // 起手时重算勾选集合：点击前若未勾选任何项，把按下项作为单项候选，避免要点两次才拖得动。
        var selected = CurrentLeftSelection();
        if (selected.Count == 0 && _modPressItem is { IsInOrder: false })
            selected = new List<ModItemVm> { _modPressItem };
        if (selected.Count == 0) return;

        _modDragging = true;
        DragDrop.DoDragDrop(ModList, new DataObject(typeof(List<ModItemVm>), selected), DragDropEffects.Move);
        _modDragging = false;
    }

    // ---- 左侧模组右键菜单 ----
    private void SetCategory_Click(object sender, RoutedEventArgs e)
    {
        if (ModItemFrom(sender) is not { } vm) return;
        if (sender is MenuItem { Tag: string category })
            Vm?.SetCategory(vm, category);
    }

    private void EditNote_Click(object sender, RoutedEventArgs e)
    {
        if (ModItemFrom(sender) is not { } vm || Vm is null) return;
        var dialog = new NoteDialog(vm.Note) { Owner = this };
        if (dialog.ShowDialog() == true) Vm.SetNote(vm, dialog.Note);
    }

    // ---- 左侧模组：打开文件夹 / 卸载 ----
    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ModItemFrom(sender) is { } vm) Vm?.OpenModFolder(vm);
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (ModItemFrom(sender) is not { } vm) return;
        if (Vm is null) return;

        if (vm.IsWorkshop)
        {
            Vm.StatusText = $"“{vm.DisplayName}”来自 Steam 创意工坊，请在 Steam 创意工坊页面取消订阅后自动移除，本管理器不删除工坊文件。";
            return;
        }

        if (vm.Protected)
        {
            Vm.StatusText = $"“{vm.DisplayName}”为游戏官方本体 / DLC，不可卸载。";
            return;
        }

        if (MainViewModel.IsGameRunning())
        {
            MessageBox.Show(
                LocalizationService.Get("GameRunningMessage"),
                LocalizationService.Get("GameRunningTitle"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            LocalizationService.Format("UninstallMessage", vm.DisplayName, vm.Mod.Directory),
            LocalizationService.Get("UninstallTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm == MessageBoxResult.Yes) Vm.UninstallMod(vm);
    }

    // ---- 条目（块 / 独立项）按钮 ----
    private void EntryUp_Click(object sender, RoutedEventArgs e)
    {
        if (EntryFrom(sender) is { } vm) Vm?.MoveEntry(vm, -1);
    }

    private void EntryDown_Click(object sender, RoutedEventArgs e)
    {
        if (EntryFrom(sender) is { } vm) Vm?.MoveEntry(vm, +1);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (EntryFrom(sender) is { } vm) Vm?.RemoveEntry(vm);
    }

    private void ToggleExpand_Click(object sender, RoutedEventArgs e)
    {
        if (EntryFrom(sender) is { } vm) vm.IsExpanded = !vm.IsExpanded;
    }

    private void ExpandAll_Click(object sender, RoutedEventArgs e) => Vm?.ExpandAllGroups();

    private void CollapseAll_Click(object sender, RoutedEventArgs e) => Vm?.CollapseAllGroups();

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (EntryFrom(sender) is { } vm) Vm?.ToggleGroup(vm);
    }

    // ---- 块内成员按钮 ----
    private void MemberUp_Click(object sender, RoutedEventArgs e)
    {
        if (MemberFrom(sender) is { } m) Vm?.MoveMemberByVm(m, -1);
    }

    private void MemberDown_Click(object sender, RoutedEventArgs e)
    {
        if (MemberFrom(sender) is { } m) Vm?.MoveMemberByVm(m, +1);
    }

    private void MemberRemove_Click(object sender, RoutedEventArgs e)
    {
        if (MemberFrom(sender) is { } m) Vm?.RemoveMember(m);
    }

    // ---- 校验问题点击定位到左侧模组 ----
    private void Issue_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (Vm is null) return;
        if (sender is FrameworkElement fe && fe.DataContext is IssueItemVm issue)
        {
            var item = Vm.LocateMod(issue.ModId);
            if (item is null)
            {
                Vm.StatusText = $"问题模组 {issue.ModId} 当前本地列表中不存在（可能已卸载或未加载）。";
                return;
            }
            ModList.SelectedItem = item;
            ModList.ScrollIntoView(item);
        }
    }

    // ---- 成员右键：复制 Id / 查看依赖 / 左侧定位 ----
    private void CopyMemberId_Click(object sender, RoutedEventArgs e)
    {
        if (MemberFrom(sender) is not { } m || Vm is null) return;
        Clipboard.SetText(m.ModId);
        Vm.StatusText = $"已复制模组 Id：{m.ModId}";
    }

    private void ShowMemberDependencies_Click(object sender, RoutedEventArgs e)
    {
        if (MemberFrom(sender) is not { } m || Vm is null) return;
        var mod = Vm.GetMod(m.ModId);
        var deps = mod?.DependsOn;
        if (deps is null || deps.Count == 0)
        {
            MessageBox.Show(LocalizationService.Get("DepsNone"), LocalizationService.Get("DepsTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        MessageBox.Show(LocalizationService.Format("DepsMessage", m.DisplayName, string.Join("\n", deps)),
            LocalizationService.Get("DepsTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void LocateMember_Click(object sender, RoutedEventArgs e)
    {
        if (MemberFrom(sender) is not { } m || Vm is null) return;
        var item = Vm.LocateMod(m.ModId);
        if (item is null)
        {
            Vm.StatusText = $"模组 {m.ModId} 当前本地列表中不存在。";
            return;
        }
        ModList.SelectedItem = item;
        ModList.ScrollIntoView(item);
    }

    private void AddMembersToGroup_Click(object sender, RoutedEventArgs e)
    {
        if (EntryFrom(sender) is { } vm) Vm?.AddSelectedToGroup(vm);
    }

    // ---- 预设 / 块模板 ----
    private void SavePreset_Click(object sender, RoutedEventArgs e) => SaveCurrentPreset();

    /// <summary>保存当前组合到预设；同名先确认覆盖。返回是否已完成保存。</summary>
    private bool SaveCurrentPreset()
    {
        if (Vm is null) return false;

        var name = string.IsNullOrWhiteSpace(Vm.CurrentPresetName)
            ? Vm.SelectedPreset
            : Vm.CurrentPresetName.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            Vm.StatusText = "请填写预设名称。";
            return false;
        }

        if (Vm.PresetExists(name))
        {
            var confirm = MessageBox.Show(
                LocalizationService.Format("OverwritePresetMessage", name),
                LocalizationService.Get("OverwritePresetTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return false;
        }

        Vm.SavePreset();
        return true;
    }

    // ---- 窗口布局状态记忆 ----
    private void Window_SourceInitialized(object sender, EventArgs e)
    {
        if (_ui is null) return;
        if (_ui.WindowWidth >= 200 && _ui.WindowHeight >= 200)
        {
            Width = _ui.WindowWidth;
            Height = _ui.WindowHeight;
        }
        if (_ui.WindowLeft > -10000 && _ui.WindowTop > -10000)
        {
            Left = _ui.WindowLeft;
            Top = _ui.WindowTop;
        }
        if (_ui.WindowMaximized) WindowState = WindowState.Maximized;
        RestoreColumnWidths();
    }

    private void RestoreColumnWidths()
    {
        if (_ui?.ColumnWidths is not { } widths) return;
        if (ModList.View is not GridView grid) return;
        var cols = grid.Columns;
        for (var i = 0; i < _columnKeys.Length && i < cols.Count; i++)
            if (widths.TryGetValue(_columnKeys[i], out var w) && w > 0)
                cols[i].Width = w;
    }

    private void SaveUiState()
    {
        var state = new UiState
        {
            WindowWidth = ActualWidth,
            WindowHeight = ActualHeight,
            WindowLeft = Left,
            WindowTop = Top,
            WindowMaximized = WindowState == WindowState.Maximized,
            Language = LocalizationService.Instance.CurrentLanguage,
        };
        if (ModList.View is GridView grid)
        {
            var cols = grid.Columns;
            for (var i = 0; i < _columnKeys.Length && i < cols.Count; i++)
                if (!double.IsNaN(cols[i].Width))
                    state.ColumnWidths[_columnKeys[i]] = cols[i].Width;
        }
        _uiRepo.Save(state);
    }

    /// <summary>关闭窗口前：未保存改动先提示，再写回窗口 / 列宽布局状态。</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (Vm is { IsDirty: true })
        {
            var choice = MessageBox.Show(this,
                LocalizationService.Get("DirtyMessage"),
                LocalizationService.Get("DirtyTitle"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
            if (choice == MessageBoxResult.Cancel) { e.Cancel = true; return; }
            if (choice == MessageBoxResult.Yes) SaveCurrentPreset();
        }

        SaveUiState();
        base.OnClosing(e);
    }

    private void DeletePreset_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var name = Vm.SelectedPreset;
        if (string.IsNullOrWhiteSpace(name) && Vm.PresetNames.Count > 0)
            name = Vm.PresetNames[0];
        if (string.IsNullOrWhiteSpace(name)) return;

        var confirm = MessageBox.Show(
            LocalizationService.Format("DeletePresetConfirmMessage", name),
            LocalizationService.Get("DeletePresetConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm == MessageBoxResult.Yes) Vm.DeletePreset();
    }

    private void SaveGroupPreset_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var entry = OrderList.SelectedItem as OrderEntryVm;
        SaveGroupPresetWithConfirm(entry);
    }

    private void SaveGroupPresetForEntry_Click(object sender, RoutedEventArgs e)
    {
        SaveGroupPresetWithConfirm(EntryFrom(sender));
    }

    /// <summary>另存块模板：同名时先确认覆盖，再交给 VM 保存。</summary>
    private void SaveGroupPresetWithConfirm(OrderEntryVm? entry)
    {
        if (Vm is null) return;
        if (!Vm.TryResolveGroupForSave(entry, out _, out var name))
        {
            Vm.SaveGroupPreset(entry);
            return;
        }

        if (Vm.GroupPresetExists(name))
        {
            var confirm = MessageBox.Show(
                LocalizationService.Format("OverwriteTemplateMessage", name),
                LocalizationService.Get("OverwriteTemplateTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
        }

        Vm.SaveGroupPreset(entry);
    }

    private void DeleteGroupPreset_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var name = Vm.SelectedGroupPreset;
        if (string.IsNullOrWhiteSpace(name) && Vm.GroupPresetNames.Count > 0)
            name = Vm.GroupPresetNames[0];
        if (string.IsNullOrWhiteSpace(name)) return;

        var confirm = MessageBox.Show(
            LocalizationService.Format("DeleteTemplateConfirmMessage", name),
            LocalizationService.Get("DeleteTemplateConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm == MessageBoxResult.Yes) Vm.DeleteGroupPreset();
    }

    // ---- 压缩包安装 ----
    private static readonly string[] ArchiveExtensions = { ".zip", ".7z", ".rar" };

    private static bool IsArchiveFile(string path) =>
        ArchiveExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private void InstallArchive_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = LocalizationService.Get("InstallArchiveTitle"),
            Filter = "模组压缩包 (*.zip;*.7z;*.rar)|*.zip;*.7z;*.rar",
            Multiselect = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var file in dlg.FileNames) Vm.InstallArchive(file);
    }

    // ---- 游戏目录浏览 / 块分享文件导出导入 ----
    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择骑马与砍杀 2 游戏根目录（Modules 的上级）",
        };
        if (dlg.ShowDialog(this) != true) return;
        Vm.GameDirectory = dlg.FolderName;
        Vm.PersistGameDirectory();
        Vm.ScanCommand.Execute(null);
    }

    private void ExportGroupFile_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var entry = OrderList.SelectedItem as OrderEntryVm;
        var groupName = entry?.Group?.Name
            ?? Vm.OrderView.FirstOrDefault(v => v.IsGroup)?.Group?.Name;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出块分享文件",
            Filter = "块分享文件 (*.json)|*.json",
            FileName = !string.IsNullOrWhiteSpace(groupName) ? $"{groupName}.json" : "block.json",
        };
        if (dlg.ShowDialog(this) != true) return;
        Vm.ExportGroupToFile(entry, dlg.FileName);
    }

    private void ImportGroupFile_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入块分享文件",
            Filter = "块分享文件 (*.json)|*.json",
            Multiselect = false,
        };
        if (dlg.ShowDialog(this) != true) return;
        Vm.ImportGroupFromFile(dlg.FileName);
    }

    private void ExportPresetFile_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var presetName = !string.IsNullOrWhiteSpace(Vm.CurrentPresetName) ? Vm.CurrentPresetName : Vm.SelectedPreset;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出整体预设",
            Filter = "预设文件 (*.json)|*.json",
            FileName = !string.IsNullOrWhiteSpace(presetName) ? $"{presetName}.json" : "preset.json",
        };
        if (dlg.ShowDialog(this) != true) return;
        Vm.ExportPresetToFile(dlg.FileName);
    }

    private void ImportPresetFile_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入整体预设",
            Filter = "预设文件 (*.json)|*.json",
            Multiselect = false,
        };
        if (dlg.ShowDialog(this) != true) return;
        Vm.ImportPresetFromFile(dlg.FileName);
    }

    // ---- 右侧多选：Ctrl 逐个切换、Shift 首尾连选；独立项与块内成员不可混合 ----
    private enum RightSelectionKind { None, Standalone, Member }

    private List<OrderEntryVm> StandaloneView =>
        (Vm?.OrderView ?? Enumerable.Empty<OrderEntryVm>()).Where(o => !o.IsGroup).ToList();

    private List<MemberVm> MemberView =>
        (Vm?.OrderView ?? Enumerable.Empty<OrderEntryVm>()).SelectMany(o => o.MembersView).ToList();

    private RightSelectionKind CurrentRightKind()
    {
        bool hasEntry = StandaloneView.Any(o => o.IsSelected);
        bool hasMember = MemberView.Any(m => m.IsSelected);
        if (hasEntry && !hasMember) return RightSelectionKind.Standalone;
        if (hasMember && !hasEntry) return RightSelectionKind.Member;
        return RightSelectionKind.None;
    }

    private void ClearRightSelection()
    {
        foreach (var o in Vm?.OrderView ?? Enumerable.Empty<OrderEntryVm>())
        {
            o.IsSelected = false;
            foreach (var m in o.MembersView) m.IsSelected = false;
        }
        _anchorEntry = null;
        _anchorMember = null;
    }

    private void OrderList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.Primitives.Thumb) return;
        _pressPoint = e.GetPosition(OrderList);
        _dragging = false;

        var source = e.OriginalSource as DependencyObject;
        var member = DataContextFromAncestor<MemberVm>(source);
        var entry = member is null ? DataContextFromAncestor<OrderEntryVm>(source) : null;

        // 块模块不参与多选，仅整体拖拽。
        if (entry is { IsGroup: true }) return;

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

        if (member is not null)
            ApplyMemberClick(member, ctrl, shift);
        else if (entry is not null)
            ApplyStandaloneClick(entry, ctrl, shift);
    }

    private void ApplyMemberClick(MemberVm member, bool ctrl, bool shift)
    {
        var kind = CurrentRightKind();

        if (shift && _anchorMember is not null)
        {
            // 同类首尾连选；若锚点是独立项（跨类），先清空再单选当前成员。
            if (kind == RightSelectionKind.Standalone) ClearRightSelection();
            SelectMemberRange(_anchorMember, member);
            return;
        }

        if (ctrl)
        {
            // 与已有选择跨类（或存在混合残留）时先清空，避免独立项与成员混选。
            if (kind != RightSelectionKind.Member) ClearRightSelection();
            member.IsSelected = !member.IsSelected;
            _anchorMember = member;
            return;
        }

        // 普通点击：已在多选集合内则保留（拖拽起手不清选）；否则清空其余单选当前。
        if (!member.IsSelected)
        {
            ClearRightSelection();
            member.IsSelected = true;
        }
        _anchorMember = member;
    }

    private void ApplyStandaloneClick(OrderEntryVm entry, bool ctrl, bool shift)
    {
        var kind = CurrentRightKind();

        if (shift && _anchorEntry is not null)
        {
            if (kind == RightSelectionKind.Member) ClearRightSelection();
            SelectStandaloneRange(_anchorEntry, entry);
            return;
        }

        if (ctrl)
        {
            if (kind != RightSelectionKind.Standalone) ClearRightSelection();
            entry.IsSelected = !entry.IsSelected;
            _anchorEntry = entry;
            return;
        }

        // 普通点击：已在多选集合内则保留（拖拽起手不清选）；否则清空其余单选当前。
        if (!entry.IsSelected)
        {
            ClearRightSelection();
            entry.IsSelected = true;
        }
        _anchorEntry = entry;
    }

    private void SelectMemberRange(MemberVm from, MemberVm to)
    {
        var members = MemberView;
        var a = members.IndexOf(from);
        var b = members.IndexOf(to);
        if (a < 0 || b < 0) { ClearRightSelection(); to.IsSelected = true; return; }
        var lo = Math.Min(a, b);
        var hi = Math.Max(a, b);
        for (var i = 0; i < members.Count; i++)
            members[i].IsSelected = i >= lo && i <= hi;
    }

    private void SelectStandaloneRange(OrderEntryVm from, OrderEntryVm to)
    {
        var entries = StandaloneView;
        var a = entries.IndexOf(from);
        var b = entries.IndexOf(to);
        if (a < 0 || b < 0) { ClearRightSelection(); to.IsSelected = true; return; }
        var lo = Math.Min(a, b);
        var hi = Math.Max(a, b);
        for (var i = 0; i < entries.Count; i++)
            entries[i].IsSelected = i >= lo && i <= hi;
    }

    // ---- 拖拽排序 ----
    private void OrderList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragging) return;
        if (e.OriginalSource is System.Windows.Controls.Primitives.Thumb) return;
        if (Vm is { IsSortLocked: true }) return;

        var pos = e.GetPosition(OrderList);
        if (Math.Abs(pos.X - _pressPoint.X) < 4 && Math.Abs(pos.Y - _pressPoint.Y) < 4) return;

        var source = e.OriginalSource as DependencyObject;

        // 成员多选起手：收集选中成员；未选中则仅拖拽该项。
        var member = DataContextFromAncestor<MemberVm>(source);
        if (member is not null)
        {
            var selected = MemberView.Where(m => m.IsSelected).ToList();
            if (!member.IsSelected) selected = new List<MemberVm> { member };

            _dragging = true;
            StartOrderEdgeScroll();
            DragDrop.DoDragDrop(OrderList, new DataObject(typeof(List<MemberVm>), selected), DragDropEffects.Move);
            StopOrderEdgeScroll();
            _dragging = false;
            return;
        }

        var entry = DataContextFromAncestor<OrderEntryVm>(source);
        if (entry is null) return;

        // 块模块始终整体单个拖拽；独立项按多选集合拖拽（块模块不参与多选）。
        if (entry.IsGroup)
        {
            _dragging = true;
            StartOrderEdgeScroll();
            DragDrop.DoDragDrop(OrderList, new DataObject(typeof(OrderEntryVm), entry), DragDropEffects.Move);
            StopOrderEdgeScroll();
            _dragging = false;
            return;
        }

        var selectedEntries = StandaloneView.Where(o => o.IsSelected).ToList();
        if (!entry.IsSelected) selectedEntries = new List<OrderEntryVm> { entry };

        _dragging = true;
        StartOrderEdgeScroll();
        DragDrop.DoDragDrop(OrderList, new DataObject(typeof(List<OrderEntryVm>), selectedEntries), DragDropEffects.Move);
        StopOrderEdgeScroll();
        _dragging = false;
    }

    private void OrderList_PreviewDragEnter(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.Move;
        _edgePointerPos = e.GetPosition(OrderList);
        StartOrderEdgeScroll();
    }

    private void OrderList_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.Move;
        _edgePointerPos = e.GetPosition(OrderList);
        StartOrderEdgeScroll();
        ShowInsertLine(ResolveInsertIndex(_edgePointerPos.Value));
    }

    /// <summary>按鼠标 Y 坐标计算插入索引：条目上半插到其前，下半插到其后；越末返回末尾。</summary>
    private int ResolveInsertIndex(Point pos)
    {
        var count = OrderList.Items.Count;
        if (count == 0) return 0;

        for (var i = 0; i < count; i++)
        {
            if (OrderList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container) continue;
            var top = container.TransformToAncestor(OrderList).Transform(new Point(0, 0)).Y;
            var height = container.ActualHeight;
            if (pos.Y < top + height)
                return pos.Y < top + height / 2 ? i : i + 1;
        }
        return count;
    }

    private void ShowInsertLine(int index)
    {
        var count = OrderList.Items.Count;
        index = Math.Clamp(index, 0, count);

        double y;
        if (index == 0)
        {
            y = 0;
        }
        else if (index == count)
        {
            var last = OrderList.ItemContainerGenerator.ContainerFromIndex(count - 1) as FrameworkElement;
            y = last is null ? 0 : last.TransformToAncestor(OrderList).Transform(new Point(0, 0)).Y + last.ActualHeight;
        }
        else
        {
            var container = OrderList.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
            y = container is null ? 0 : container.TransformToAncestor(OrderList).Transform(new Point(0, 0)).Y;
        }

        InsertLine.Margin = new Thickness(0, y, 0, 0);
        InsertLine.Visibility = Visibility.Visible;
    }

    private void HideInsertLine() => InsertLine.Visibility = Visibility.Collapsed;

    private void OrderList_DragLeave(object sender, DragEventArgs e)
    {
        StopOrderEdgeScroll();
        _edgePointerPos = null;
        HideInsertLine();
    }

    private void OrderList_Drop(object sender, DragEventArgs e)
    {
        if (Vm is { IsSortLocked: true }) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        try
        {
            // 左侧模组拖入：落到展开的块内直接加成员；否则按落点索引插入为独立项 / 打包块。
            if (e.Data.GetData(typeof(List<ModItemVm>)) is List<ModItemVm> droppedMods && droppedMods.Count > 0)
            {
                if (Vm is null) return;

                var dropHit = OrderList.InputHitTest(e.GetPosition(OrderList)) as DependencyObject;
                var targetEntry = ResolveEntry(dropHit);
                var insertIndex = ResolveInsertIndex(e.GetPosition(OrderList));

                if (targetEntry is { IsGroup: true, IsExpanded: true })
                {
                    Vm.AddItemsToGroup(targetEntry, droppedMods);
                    return;
                }

                if (droppedMods.Count == 1)
                {
                    Vm.AddItemsToOrder(droppedMods, asGroup: false, insertIndex);
                    return;
                }

                var choice = MessageBox.Show(
                    LocalizationService.Format("JoinChoiceMessage", droppedMods.Count),
                    LocalizationService.Get("JoinChoiceTitle"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (choice == MessageBoxResult.Cancel) return;
                Vm.AddItemsToOrder(droppedMods, asGroup: choice == MessageBoxResult.Yes, insertIndex);
                return;
            }

            // 右侧成员拖入：单项复用统一落点（同块内排序 / 异块移入 / 块外出独立项）；多选命中展开块跨块批量移入，块外批量出块。
            if (e.Data.GetData(typeof(List<MemberVm>)) is List<MemberVm> droppedMembers && droppedMembers.Count > 0)
            {
                if (Vm is null) return;

                var dropHit = OrderList.InputHitTest(e.GetPosition(OrderList)) as DependencyObject;
                var targetEntry = ResolveEntry(dropHit);
                var targetMember = DataContextFromAncestor<MemberVm>(dropHit);

                if (droppedMembers.Count == 1)
                {
                    Vm.DropMember(droppedMembers[0], targetEntry, targetMember);
                    return;
                }

                if (targetEntry is { IsGroup: true, IsExpanded: true })
                {
                    Vm.MoveMembersToGroup(droppedMembers, targetEntry);
                    return;
                }

                var insertIndex = ResolveInsertIndex(e.GetPosition(OrderList));
                Vm.DetachMembersToStandalone(droppedMembers, insertIndex);
                return;
            }

            if (e.Data.GetData(typeof(MemberVm)) is MemberVm droppedMember)
            {
                if (Vm is null) return;

                var dropHit = OrderList.InputHitTest(e.GetPosition(OrderList)) as DependencyObject;
                var targetEntry = ResolveEntry(dropHit);
                var targetMember = DataContextFromAncestor<MemberVm>(dropHit);

                Vm.DropMember(droppedMember, targetEntry, targetMember);
                return;
            }

            // 右侧独立项多选拖入：命中展开块全部并入；否则多选整体移动到插入位置。
            if (e.Data.GetData(typeof(List<OrderEntryVm>)) is List<OrderEntryVm> droppedStandalones)
            {
                if (Vm is null) return;

                var dropHit = OrderList.InputHitTest(e.GetPosition(OrderList)) as DependencyObject;
                var targetEntry = ResolveEntry(dropHit);

                if (targetEntry is { IsGroup: true, IsExpanded: true })
                {
                    Vm.PromoteStandalonesToGroup(droppedStandalones, targetEntry);
                    return;
                }

                var insertIndex = ResolveInsertIndex(e.GetPosition(OrderList));
                Vm.MoveStandalonesToIndex(droppedStandalones, insertIndex);
                return;
            }

            if (e.Data.GetData(typeof(OrderEntryVm)) is not OrderEntryVm dropped) return;
            if (Vm is null) return;

            var hit = OrderList.InputHitTest(e.GetPosition(OrderList)) as DependencyObject;
            var entryTarget = ResolveEntry(hit);

            // 独立项拖入展开的块内：并入目标块，不再走条目间排序；折叠块按条目间整体排序。
            if (entryTarget is { IsGroup: true, IsExpanded: true } && !dropped.IsGroup)
            {
                Vm.PromoteStandaloneToGroup(dropped, entryTarget);
                return;
            }

            int targetIndex;
            if (entryTarget is not null)
            {
                targetIndex = Vm.IndexOf(entryTarget);
            }
            else
            {
                targetIndex = Vm.OrderCount - 1;
            }

            var fromIndex = Vm.IndexOf(dropped);
            if (fromIndex >= 0 && targetIndex >= 0)
                Vm.MoveEntry(fromIndex, targetIndex);
        }
        finally
        {
            StopOrderEdgeScroll();
            HideInsertLine();
        }
    }

    /// <summary>左侧列表落点：成员 / 独立项 / 块条目拖入即批量从顺序移除。</summary>
    private void ModList_Drop(object sender, DragEventArgs e)
    {
        if (Vm is null) return;

        // 从资源管理器拖入压缩包文件：安装到 Modules 目录，不改动右侧顺序。
        if (e.Data.GetData(DataFormats.FileDrop) is string[] dropFiles && dropFiles.Length > 0)
        {
            var archives = dropFiles.Where(IsArchiveFile).ToList();
            if (archives.Count == 0)
            {
                Vm.StatusText = "拖入的文件不是 zip / 7z / rar 模组包。";
                return;
            }
            foreach (var archive in archives) Vm.InstallArchive(archive);
            return;
        }

        // 右侧成员多选拖回左侧：批量从块内移除（不成为独立项）。
        if (e.Data.GetData(typeof(List<MemberVm>)) is List<MemberVm> droppedMembers)
        {
            Vm.RemoveMembersFromOrder(droppedMembers);
            return;
        }

        // 右侧独立项多选拖回左侧：批量移除。
        if (e.Data.GetData(typeof(List<OrderEntryVm>)) is List<OrderEntryVm> droppedStandalones)
        {
            Vm.RemoveEntries(droppedStandalones);
            return;
        }

        if (e.Data.GetData(typeof(MemberVm)) is MemberVm member)
        {
            Vm.RemoveMemberFromOrder(member);
            return;
        }

        if (e.Data.GetData(typeof(OrderEntryVm)) is OrderEntryVm entry)
        {
            Vm.RemoveEntry(entry);
        }
    }

    private void ModList_PreviewDragEnter(object sender, DragEventArgs e) => e.Effects = DragDropEffects.Move;

    /// <summary>沿可视树向上查找首个指定类型的 DataContext。</summary>
    private static T? DataContextFromAncestor<T>(DependencyObject? d) where T : class
    {
        while (d is not null)
        {
            if (d is FrameworkElement fe && fe.DataContext is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>沿可视树向上查找首个指定控件类型的祖先（含自身）。</summary>
    private static T? FindVisualAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>
    /// 沿可视树向上解析落点所属的外层条目（块 / 独立项）。
    /// 命中内层成员行时，向上取继承了外层条目 DataContext 的容器。
    /// </summary>
    private static OrderEntryVm? ResolveEntry(DependencyObject? d)
    {
        while (d is not null)
        {
            if (d is FrameworkElement fe && fe.DataContext is OrderEntryVm entry)
                return entry;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    // ---- 拖拽悬停自动滚动 ----
    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv) return sv;
            var nested = FindScrollViewer(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void StartOrderEdgeScroll()
    {
        _orderScrollViewer ??= FindScrollViewer(OrderList);
        _edgeScrollTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _edgeScrollTimer.Tick -= OrderEdgeScrollTick;
        _edgeScrollTimer.Tick += OrderEdgeScrollTick;
        _edgeScrollTimer.Start();
    }

    private void StopOrderEdgeScroll() => _edgeScrollTimer?.Stop();

    private void OrderEdgeScrollTick(object? sender, EventArgs e)
    {
        var sv = _orderScrollViewer ??= FindScrollViewer(OrderList);
        if (sv is null || sv.ScrollableHeight <= 0) return;
        if (_edgePointerPos is not { } pos) return;

        // 视口高度优先取内部 ScrollViewer 视口，兜底外层 ListBox 实际高度。
        var height = sv.ViewportHeight > 0 ? sv.ViewportHeight : OrderList.ActualHeight;
        const double edge = 28;
        const double step = 16;

        if (pos.Y < edge)
        {
            // 靠近上边界：持续向上翻滚（偏移减小），到顶部停止。
            sv.ScrollToVerticalOffset(Math.Max(0, sv.VerticalOffset - step));
        }
        else if (pos.Y > height - edge)
        {
            // 靠近下边界：持续向下翻滚（偏移增大），到底部停止。
            sv.ScrollToVerticalOffset(Math.Min(sv.ScrollableHeight, sv.VerticalOffset + step));
        }
    }
}
