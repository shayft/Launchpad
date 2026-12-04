using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;

namespace PersonalApps;

/// <summary>
/// Every word on screen, in English and Simplified Chinese. English is the default.
/// The table here holds the standard words, the ones every app uses, so they read the same everywhere.
/// An app adds its own words with Add at startup.
/// </summary>
public static class Strings
{
    private static readonly Dictionary<string, (string En, string Zh)> Table = new()
    {
        // Settings
        ["Settings"] = ("Settings", "设置"),
        ["General"] = ("General", "常规"),
        ["Appearance"] = ("Appearance", "外观"),
        ["Theme"] = ("Theme", "主题"),
        ["ThemeNote"] = ("System follows Windows", "“系统”跟随 Windows"),
        ["System"] = ("System", "系统"),
        ["Light"] = ("Light", "浅色"),
        ["Dark"] = ("Dark", "深色"),
        ["Color"] = ("Color", "颜色"),
        ["Language"] = ("Language", "语言"),
        ["StartWithWindows"] = ("Start with Windows", "开机启动"),
        ["CloseToTray"] = ("Close to tray", "关闭到托盘"),
        ["Shortcuts"] = ("Shortcuts", "快捷键"),
        ["Notifications"] = ("Notifications", "通知"),
        ["Storage"] = ("Storage", "存储"),
        ["Advanced"] = ("Advanced", "高级"),
        ["About"] = ("About", "关于"),
        ["Version"] = ("Version", "版本"),

        // The seven hues
        ["Blue"] = ("Blue", "蓝色"),
        ["Purple"] = ("Purple", "紫色"),
        ["Pink"] = ("Pink", "粉色"),
        ["Orange"] = ("Orange", "橙色"),
        ["Green"] = ("Green", "绿色"),
        ["Teal"] = ("Teal", "青色"),
        ["Graphite"] = ("Graphite", "石墨色"),

        // Actions
        ["Cancel"] = ("Cancel", "取消"),
        ["Undo"] = ("Undo", "撤销"),
        ["Delete"] = ("Delete", "删除"),
        ["Clear"] = ("Clear", "清除"),
        ["Copy"] = ("Copy", "复制"),
        ["Edit"] = ("Edit", "编辑"),
        ["Change"] = ("Change", "更改"),
        ["Choose"] = ("Choose", "选择"),
        ["Add"] = ("Add", "添加"),
        ["Rename"] = ("Rename", "重命名"),
        ["Paste"] = ("Paste", "粘贴"),
        ["Save"] = ("Save", "保存"),
        ["Pin"] = ("Pin", "固定"),
        ["Unpin"] = ("Unpin", "取消固定"),
        ["More"] = ("More", "更多"),
        ["Help"] = ("Help", "帮助"),
        ["None"] = ("None", "无"),
        ["PressKeys"] = ("Press keys", "按下按键"),
        ["AlreadyInUse"] = ("Already in use", "已被占用"),
        ["NeedsModifier"] = ("Add Ctrl, Alt or Shift", "需加 Ctrl、Alt 或 Shift"),
        ["Folder"] = ("Folder", "文件夹"),
        ["FolderNotFound"] = ("Folder not found", "找不到文件夹"),
        ["Done"] = ("Done", "完成"),
        ["Back"] = ("Back", "返回"),
        ["Start"] = ("Start", "开始"),
        ["Stop"] = ("Stop", "停止"),
        ["Pause"] = ("Pause", "暂停"),
        ["On"] = ("On", "开"),
        ["Off"] = ("Off", "关"),
        ["Show"] = ("Show", "显示"),
        ["Hide"] = ("Hide", "隐藏"),
        ["Open"] = ("Open", "打开"),
        ["Close"] = ("Close", "关闭"),
        ["Quit"] = ("Quit", "退出"),
        ["Search"] = ("Search", "搜索"),
        ["TryAgain"] = ("Try again", "重试"),
        ["ClearSearch"] = ("Clear search", "清除搜索"),

        // What just happened
        ["Deleted"] = ("Deleted", "已删除"),
        ["Cleared"] = ("Cleared", "已清除"),
        ["Copied"] = ("Copied", "已复制"),
        ["Loading"] = ("Loading", "正在加载"),
        ["NoMatches"] = ("No matches", "没有匹配项"),
        ["CouldntLoad"] = ("Couldn't load", "无法加载"),
    };

    public static bool Chinese { get; private set; }

    /// <summary>Raised after the language changes. Each screen sets its words again.</summary>
    public static event Action? Changed;

    /// <summary>Adds an app's own words. A key already in the table is replaced.</summary>
    public static void Add(Dictionary<string, (string En, string Zh)> words)
    {
        foreach (KeyValuePair<string, (string En, string Zh)> word in words) Table[word.Key] = word.Value;
    }

    public static void SetLanguage(bool chinese)
    {
        if (chinese == Chinese) return;
        Chinese = chinese;
        Changed?.Invoke();
    }

    /// <summary>The word for a key. A missing key comes back as the key itself, so it shows up on screen instead of crashing.</summary>
    public static string Get(string key) =>
        Table.TryGetValue(key, out (string En, string Zh) word) ? (Chinese ? word.Zh : word.En) : key;

    public static string Get(string key, params object[] values) => string.Format(Get(key), values);

    /// <summary>Microsoft YaHei UI has no semibold, so Chinese headings use its bold. Call again after the language changes.</summary>
    public static void Headings(params TextBlock[] headings)
    {
        foreach (TextBlock heading in headings) heading.FontWeight = Chinese ? FontWeights.Bold : FontWeights.SemiBold;
    }
}
