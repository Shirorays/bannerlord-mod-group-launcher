using System.Collections.ObjectModel;
using System.Windows;
using BannerlordGroupLauncher.ViewModels;

namespace BannerlordGroupLauncher.Services;

/// <summary>可切换语言的描述项。</summary>
public sealed record LanguageInfo(string Code, string DisplayName);

/// <summary>
/// 本地化服务：加载对应语言的字符串资源字典，提供取词与语言切换。
/// 界面控件通过 <c>{DynamicResource 键}</c> 绑定；切换语言时替换应用级合并字典，
/// DynamicResource 会在运行时重新解析并刷新已有控件。
/// </summary>
public sealed class LocalizationService : ObservableObject
{
    private static readonly Lazy<LocalizationService> _instance = new(() => new LocalizationService());

    /// <summary>全局单例。</summary>
    public static LocalizationService Instance => _instance.Value;

    /// <summary>默认语言（简体中文）。</summary>
    public const string DefaultLanguage = "zh-CN";

    private string _currentLanguage = DefaultLanguage;

    private LocalizationService() { }

    /// <summary>语言切换后触发（用于重建含本地化文本的视图）。</summary>
    public event EventHandler? LanguageChanged;

    /// <summary>受支持的语言列表。</summary>
    public ReadOnlyObservableCollection<LanguageInfo> Languages { get; } = new(
        new ObservableCollection<LanguageInfo>
        {
            new("zh-CN", "简体中文"),
            new("en-US", "English"),
        });

    /// <summary>当前语言代码（zh-CN / en-US）。</summary>
    public string CurrentLanguage
    {
        get => _currentLanguage;
        set
        {
            var code = Normalize(value);
            if (SetField(ref _currentLanguage, code)) ApplyDictionary(code);
        }
    }

    private static string Normalize(string? code) =>
        code switch
        {
            "en-US" => "en-US",
            _ => DefaultLanguage,
        };

    /// <summary>取指定键的界面文案；资源缺失时回退返回键名本身。资源中的字面 \n 统一转为换行。</summary>
    public static string Get(string key)
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return key;
        return resources[key] is string s ? s.Replace("\\n", "\n") : key;
    }

    /// <summary>取词并按占位符格式化（{0}、{1} …）。</summary>
    public static string Format(string key, params object[] args) => string.Format(Get(key), args);

    /// <summary>加载指定语言的资源字典并替换应用级合并字典，随后通知界面刷新。</summary>
    public void Apply(string? code)
    {
        var normalized = Normalize(code);
        _currentLanguage = normalized;
        ApplyDictionary(normalized);
        RaisePropertyChanged(nameof(CurrentLanguage));
    }

    private void ApplyDictionary(string code)
    {
        var dict = new ResourceDictionary
        {
            Source = new Uri($"Resources/Strings.{code}.xaml", UriKind.Relative),
        };
        var resources = Application.Current?.Resources;
        if (resources is null) return;
        resources.MergedDictionaries.Clear();
        resources.MergedDictionaries.Add(dict);
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }
}
