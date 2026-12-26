using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniLaunch;

public class CustomEntry
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public string WorkDir { get; set; } = "";
    public bool RunAs { get; set; }
    /// <summary>
    /// 是否为「文件夹」条目：回车直接进入该目录（资源管理器）。
    /// 旧配置没有这个字段时按默认值 false 处理；扫描时若路径确实是目录，会自动推断为文件夹。
    /// </summary>
    public bool IsFolder { get; set; }
}

/// <summary>
/// 「网站快捷入口」：用户自定义的一组常用网址，回车用默认浏览器打开。
/// 存在 config.json 的 Websites 字段里（与 Custom 条目并列，互不影响）。
/// </summary>
public class WebSiteEntry
{
    /// <summary>显示名（留空时自动取网址的域名）。</summary>
    public string Name { get; set; } = "";
    /// <summary>网址（保存前会用 WebUrl.Normalize 补全协议头）。</summary>
    public string Url { get; set; } = "";
}

public class AppConfig
{
    public string Hotkey { get; set; } = HotkeyParser.DefaultHotkey;
    public bool AutoStart { get; set; }
    public int MaxResults { get; set; } = 8;
    public List<CustomEntry> Custom { get; set; } = new();
    /// <summary>网站快捷入口（百度 / 淘宝 / GitHub 等，由用户自行添加）。</summary>
    public List<WebSiteEntry> Websites { get; set; } = new();
}

public class UsageRec
{
    public int Count { get; set; }
    public long LastTicks { get; set; }
}

public class UsageDb
{
    public Dictionary<string, UsageRec> Recs { get; set; } = new();

    /// <summary>
    /// 并发保护。Recs 会被两条线程碰：UI 线程（启动条目时记用量）与扫描线程（扫描结束后
    /// 裁剪失效记录）。Dictionary 并发读写会破坏内部结构（抛异常或死循环），所以统一走
    /// 下面几个方法。注意 public field 不参与 System.Text.Json 序列化（IncludeFields 默认 false），
    /// 所以不会改变 usage.json 的格式。
    /// </summary>
    public readonly object Lock = new();

    /// <summary>记一次使用。</summary>
    public void Bump(string key)
    {
        lock (Lock)
        {
            Recs ??= new Dictionary<string, UsageRec>();
            if (!Recs.TryGetValue(key, out var r) || r == null) Recs[key] = r = new UsageRec();
            r.Count++;
            r.LastTicks = DateTime.UtcNow.Ticks;
        }
    }

    /// <summary>查用量（搜索排序用）。</summary>
    public bool TryGet(string key, out UsageRec? rec)
    {
        lock (Lock)
        {
            if (Recs == null) { rec = null; return false; }
            return Recs.TryGetValue(key, out rec);
        }
    }

    /// <summary>把一条记录从 oldKey 搬到 newKey（重命名条目后保持用量不丢），返回是否发生搬迁。</summary>
    public bool Move(string oldKey, string newKey)
    {
        lock (Lock)
        {
            if (oldKey == newKey || Recs == null) return false;
            if (!Recs.TryGetValue(oldKey, out var rec) || rec == null)
            {
                Recs.Remove(oldKey);
                return false;
            }
            Recs.Remove(oldKey);
            Recs[newKey] = rec;
            return true;
        }
    }

    /// <summary>
    /// 剔除「不在 keep 里」且「早于 beforeTicks 未使用」的记录，返回删除条数。
    /// 为什么要加时间滞回：某次扫描如果因权限/临时错误少扫了一大批（比如开始菜单读失败），
    /// 无条件按 keep 裁剪会把用户多年的使用历史一次抹干。30 天内用过的记录一律留着。
    /// </summary>
    public int PruneTo(HashSet<string> keep, long beforeTicks)
    {
        lock (Lock)
        {
            if (Recs == null) return 0;
            List<string>? dead = null;
            foreach (var (k, v) in Recs)
                if (v == null || (!keep.Contains(k) && v.LastTicks < beforeTicks)) (dead ??= new List<string>()).Add(k);
            if (dead == null) return 0;
            foreach (var k in dead) Recs.Remove(k);
            return dead.Count;
        }
    }

    /// <summary>快照（序列化落盘用，避免写盘期间被另一条线程改）。</summary>
    public UsageDb Clone()
    {
        lock (Lock) return new UsageDb { Recs = Recs == null ? new Dictionary<string, UsageRec>() : new Dictionary<string, UsageRec>(Recs) };
    }
}

public class UwpCacheItem
{
    public string Name { get; set; } = "";
    public string AppId { get; set; } = "";
    /// <summary>最近一次成功扫描的时间戳（旧缓存只有这个字段）。</summary>
    public long CachedTicks { get; set; }
    /// <summary>最近一次尝试刷新（成功或失败）的时间戳；旧缓存为 0。</summary>
    public long LastAttemptTicks { get; set; }
    /// <summary>最近一次尝试是否成功；旧缓存按 CachedTicks&gt;0 推断。</summary>
    public bool Ok { get; set; }
}

/// <summary>UWP 磁盘缓存状态（不参与序列化，由 ReadUwpCacheState 汇总）。</summary>
public class UwpCacheState
{
    public List<UwpCacheItem> Items { get; set; } = new();
    public long LastSuccessTicks { get; set; }
    public long LastAttemptTicks { get; set; }
    public bool LastOk { get; set; }
}

public enum UwpRefreshOutcome
{
    SkippedFresh,
    SkippedBackoff,
    Success,
    Failed,
}

public class UwpRefreshResult
{
    public UwpRefreshOutcome Outcome { get; set; }
    public List<Entry> Entries { get; set; } = new();
    public long LastSuccessTicks { get; set; }
    public long LastAttemptTicks { get; set; }
}

// powershell Get-StartApps 输出项
public class StartAppItem
{
    [JsonPropertyName("Name")] public string Name { get; set; } = "";
    [JsonPropertyName("AppID")] public string AppId { get; set; } = "";
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(UsageDb))]
[JsonSerializable(typeof(List<UwpCacheItem>))]
[JsonSerializable(typeof(StartAppItem))]
[JsonSerializable(typeof(List<StartAppItem>))]
public partial class JsonCtx : JsonSerializerContext { }

public static class Paths
{
    public static string Dir { get; internal set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiniLaunch");
    public static string ConfigPath => Path.Combine(Dir, "config.json");
    public static string UsagePath => Path.Combine(Dir, "usage.json");
    public static string UwpCachePath => Path.Combine(Dir, "uwp-cache.json");

    public static void EnsureDir()
    {
        if (!Directory.Exists(Dir)) Directory.CreateDirectory(Dir);
    }
}

public static class ConfigStore
{
    public static AppConfig LoadConfig()
    {
        try
        {
            if (File.Exists(Paths.ConfigPath))
            {
                var c = JsonSerializer.Deserialize(File.ReadAllText(Paths.ConfigPath), JsonCtx.Default.AppConfig);
                if (c != null)
                {
                    // 用户手改 config.json 写成 "Custom": null 时，反序列化会覆盖默认值：
                    // 不补的话后续 cfg.Custom.ToArray()/Any() 全线 NRE
                    c.Custom ??= new List<CustomEntry>();
                    // 同理：用户手改 config.json 写成 "Websites": null 也要补空列表
                    c.Websites ??= new List<WebSiteEntry>();
                    // 数组里可能混进 null 元素（"Custom":[null]）：不先剔除的话下面 foreach 会 NRE，
                    // 被外层 catch 吞掉后返回默认配置 → 用户全部配置静默丢失。
                    c.Custom = c.Custom.Where(e => e != null).ToList();
                    c.Websites = c.Websites.Where(w => w != null).ToList();
                    c.Hotkey ??= HotkeyParser.DefaultHotkey;
                    // 条目字段也要洗净：写成 "Path": null 时，所有 c.Path.Equals(...) 都会 NRE，
                    // 而这些调用点全在 UI 线程（拖放 / 添加文件夹 / 重命名 / 删除），
                    // 未处理异常 = 进程直接退出。集中在这里兜一次，比到处写 ?? "" 可靠。
                    foreach (var e in c.Custom)
                    {
                        e.Name ??= "";
                        e.Path ??= "";
                        e.Args ??= "";
                        e.WorkDir ??= "";
                    }
                    foreach (var w in c.Websites)
                    {
                        w.Name ??= "";
                        w.Url ??= "";
                    }
                    return c;
                }
            }
        }
        catch { }
        return new AppConfig();
    }

    // 落盘失败静默吞掉：这些调用点都在 UI 线程（启动条目 / 拖放 / 重命名），
    // 杀软/索引器短暂锁住 json 文件时抛 IOException 会在 WndProc 派发里变成未处理异常直接崩。
    // 持久化本来就是尽力而为，丢了下次启动还有机会再写；SaveAtomic 本身仍保持原样（调用方各自包 try）。
    public static void SaveConfig(AppConfig c)
    {
        try
        {
            // 与扫描线程的快照（lock (cfg)）共用同一把锁：序列化期间列表不会被并发修改。
            string json;
            lock (c) json = JsonSerializer.Serialize(c, JsonCtx.Default.AppConfig);
            SaveAtomic(Paths.ConfigPath, json);
        }
        catch { }
    }

    public static UsageDb LoadUsage()
    {
        try
        {
            if (File.Exists(Paths.UsagePath))
            {
                var u = JsonSerializer.Deserialize(File.ReadAllText(Paths.UsagePath), JsonCtx.Default.UsageDb);
                if (u != null)
                {
                    // 与 LoadConfig 同样洗净：手改/写坏的 usage.json 可能带 "Recs":null 或 null 值，
                    // 否则 UI 线程 Requery（TryGet）或启动条目（Bump）会 NRE 直接崩进程。
                    u.Recs ??= new Dictionary<string, UsageRec>();
                    List<string>? dead = null;
                    foreach (var (k, v) in u.Recs)
                        if (v == null) (dead ??= new List<string>()).Add(k);
                    if (dead != null)
                        foreach (var k in dead) u.Recs.Remove(k);
                    return u;
                }
            }
        }
        catch { }
        return new UsageDb();
    }

    public static void SaveUsage(UsageDb u)
    {
        try { SaveAtomic(Paths.UsagePath, JsonSerializer.Serialize(u.Clone(), JsonCtx.Default.UsageDb)); } catch { }
    }

    static readonly object SaveLock = new();

    public static void SaveAtomic(string path, string content)
    {
        // 串行化落盘：UI 线程 SaveUsage 与扫描线程 PruneUsage 可能并发写同一路径，
        // 固定 .tmp 名会互相覆盖，而并发 File.Move(overwrite) 在 Windows 上也可能失败。
        lock (SaveLock)
        {
            Paths.EnsureDir();
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, content);
                File.Move(tmp, path, overwrite: true);
            }
            catch
            {
                try { File.Delete(tmp); } catch { }
                throw;
            }
        }
    }
}

public static class HotkeyParser
{
    /// <summary>默认热键：Ctrl+Space（与输入法切换冲突时可在托盘菜单里改）。</summary>
    public const string DefaultHotkey = "Ctrl+Space";

    /// <summary>解析 "Alt+Space" / "Ctrl+Alt+P" / "Ctrl+Shift+F1" / "Ctrl+PageUp" 形式的热键串。</summary>
    public static (uint mods, uint vk, bool ok) Parse(string s)
    {
        uint mods = 0, vk = 0;
        bool keyOk = false;
        if (string.IsNullOrWhiteSpace(s)) return (0, 0, false);
        foreach (var raw in s.Split('+'))
        {
            var t = raw.Trim();
            if (t.Length == 0) return (0, 0, false);
            var lower = t.ToLowerInvariant();
            switch (lower)
            {
                case "alt": mods |= Win32.MOD_ALT; continue;
                case "ctrl":
                case "control": mods |= Win32.MOD_CONTROL; continue;
                case "shift": mods |= Win32.MOD_SHIFT; continue;
                case "win":
                case "windows": mods |= Win32.MOD_WIN; continue;
            }
            if (keyOk) return (0, 0, false); // 出现第二个普通键
            if (t.Length == 1)
            {
                char c = lower[0];
                if (c is >= 'a' and <= 'z') { vk = (uint)(c - 32); keyOk = true; }
                else if (c is >= '0' and <= '9') { vk = c; keyOk = true; }
            }
            if (!keyOk && NameToVk.TryGetValue(NormKey(t), out uint mapped))
            {
                vk = mapped;
                keyOk = true;
            }
            if (!keyOk) return (0, 0, false);
        }
        return mods != 0 && keyOk ? (mods, vk, true) : (0, 0, false);
    }

    // 规范键名表：Format 与 Parse 共用，保证录制出来的字符串一定能解析回去。
    // 不用 GetKeyNameTextW 作为主路径：它返回的名字与系统/键盘布局相关（可能本地化），
    // 且扩展键（方向键/Home/End 等）必须置 lParam bit 24 才能拿到正确名字，
    // 否则 Left 会变成 Num 4（实测 MapVirtualKeyW(VK_LEFT, MAPVK_VK_TO_VSC_EX) 返回 0x004B）。
    static readonly (uint Vk, string Name)[] KeyTable =
    {
        (0x08, "Backspace"), (0x09, "Tab"), (0x0D, "Enter"), (0x13, "Pause"), (0x14, "CapsLock"),
        (0x1B, "Esc"), (0x20, "Space"), (0x21, "PageUp"), (0x22, "PageDown"), (0x23, "End"),
        (0x24, "Home"), (0x25, "Left"), (0x26, "Up"), (0x27, "Right"), (0x28, "Down"),
        (0x2C, "PrintScreen"), (0x2D, "Insert"), (0x2E, "Delete"),
        (0x5D, "Apps"), (0x6A, "Multiply"), (0x6B, "Add"), (0x6C, "Separator"), (0x6D, "Subtract"),
        (0x6E, "Decimal"), (0x6F, "Divide"), (0x90, "NumLock"), (0x91, "ScrollLock"),
        (0xBA, "Semicolon"), (0xBB, "Equals"), (0xBC, "Comma"), (0xBD, "Minus"), (0xBE, "Period"),
        (0xBF, "Slash"), (0xC0, "Backquote"), (0xDB, "LeftBracket"), (0xDC, "Backslash"),
        (0xDD, "RightBracket"), (0xDE, "Quote"),
    };

    static readonly Dictionary<uint, string> VkToName = BuildVkToName();
    static readonly Dictionary<string, uint> NameToVk = BuildNameToVk();

    static Dictionary<uint, string> BuildVkToName()
    {
        var d = new Dictionary<uint, string>();
        for (uint c = 'A'; c <= 'Z'; c++) d[c] = ((char)c).ToString();
        for (uint c = '0'; c <= '9'; c++) d[c] = ((char)c).ToString();
        for (uint i = 1; i <= 24; i++) d[0x70u + i - 1] = "F" + i;
        for (uint i = 0; i <= 9; i++) d[0x60u + i] = "Num" + i;
        foreach (var (vk, name) in KeyTable) d[vk] = name;
        return d;
    }

    /// <summary>键名归一化：忽略大小写、空格、下划线与连字符（"Page Up" / "page_up" / "PageUp" 等价）。</summary>
    static string NormKey(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s)
            if (c != ' ' && c != '_' && c != '-') sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    static Dictionary<string, uint> BuildNameToVk()
    {
        var d = new Dictionary<string, uint>();
        foreach (var (vk, name) in VkToName) d[NormKey(name)] = vk;
        void Alias(string name, uint vk) => d[NormKey(name)] = vk;
        Alias("Return", 0x0D); Alias("Escape", 0x1B); Alias("Back", 0x08); Alias("Ins", 0x2D);
        Alias("Del", 0x2E); Alias("PgUp", 0x21); Alias("PgDn", 0x22); Alias("PrtSc", 0x2C);
        Alias("Menu", 0x5D);
        for (uint i = 0; i <= 9; i++) Alias("Numpad" + i, 0x60u + i);
        Alias("NumpadMultiply", 0x6A); Alias("NumpadAdd", 0x6B); Alias("NumpadSubtract", 0x6D);
        Alias("NumpadDecimal", 0x6E); Alias("NumpadDivide", 0x6F);
        return d;
    }

    /// <summary>把虚拟键翻译成规范显示名（Format 的 Parse 逆运算）。</summary>
    public static string VkName(uint vk)
    {
        if (VkToName.TryGetValue(vk, out var name)) return name;
        try
        {
            uint scEx = Win32.MapVirtualKeyW(vk, Win32.MAPVK_VK_TO_VSC_EX);
            uint sc = scEx & 0xFF;
            if (sc != 0)
            {
                var sb = new System.Text.StringBuilder(64);
                int lp = (int)(sc << 16);
                // 扩展键标志在 lParam 的 bit 24；scEx 的高字节是 0xE0/0xE1（低字节才是扫描码）。
                // 注意：方向键/Home/End 等在本机 MapVirtualKeyW 返回 0x00xx（高字节为 0），
                // 所以还要用 IsExtendedVk 兜底，否则键名会变成小键盘数字。
                if (IsExtendedVk(vk) || (scEx & 0xFF00) == 0xE000) lp |= 0x1000000;
                if (Win32.GetKeyNameTextW(lp, sb, 64) > 0 && sb.Length > 0)
                    return sb.ToString();
            }
        }
        catch { }
        return "VK" + vk.ToString("X2");
    }

    static bool IsExtendedVk(uint vk) => vk is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28
        or 0x2C or 0x2D or 0x2E or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or 0xA3 or 0xA5;

    /// <summary>把修饰键 + 虚拟键拼回 "Ctrl+Alt+F5" 形式（Parse 的逆运算）。</summary>
    public static string Format(uint mods, uint vk)
    {
        var parts = new List<string>(5);
        if ((mods & Win32.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & Win32.MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & Win32.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & Win32.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(VkName(vk));
        return string.Join("+", parts);
    }

    /// <summary>从当前键盘状态读取修饰键（热键录制用）。</summary>
    public static uint ModsFromKeyboard()
    {
        uint mods = 0;
        if ((Win32.GetKeyState(Win32.VK_CONTROL) & 0x8000) != 0) mods |= Win32.MOD_CONTROL;
        if ((Win32.GetKeyState(Win32.VK_MENU) & 0x8000) != 0) mods |= Win32.MOD_ALT;
        if ((Win32.GetKeyState(Win32.VK_SHIFT) & 0x8000) != 0) mods |= Win32.MOD_SHIFT;
        if ((Win32.GetKeyState(Win32.VK_LWIN) & 0x8000) != 0 || (Win32.GetKeyState(Win32.VK_RWIN) & 0x8000) != 0)
            mods |= Win32.MOD_WIN;
        return mods;
    }

    /// <summary>是否为单独的修饰键（录制时应跳过）。</summary>
    public static bool IsModifierKey(int vk) =>
        vk is Win32.VK_CONTROL or Win32.VK_MENU or Win32.VK_SHIFT or Win32.VK_LWIN or Win32.VK_RWIN
           or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5; // L/R Shift/Ctrl/Alt
}
