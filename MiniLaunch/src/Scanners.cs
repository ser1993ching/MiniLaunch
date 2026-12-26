using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace MiniLaunch;

public static class Scanners
{
    // ============ 自定义条目 ============
    public static List<Entry> ScanCustom(AppConfig cfg)
    {
        var list = new List<Entry>();
        // 快照遍历：UI 线程可能在扫描进行中修改 _cfg.Custom（拖放添加 / 添加文件夹 / 重命名 / 删除）。
        // List<T>.ToArray() 本身不是线程安全的（并发 Add 可能抛 ArgumentException / 复制到 null），
        // 所以必须与 UI 线程的修改共用同一把锁（lock (cfg)）。
        CustomEntry[] items;
        lock (cfg) items = cfg.Custom?.ToArray() ?? Array.Empty<CustomEntry>();
        foreach (var c in items)
        {
            if (string.IsNullOrWhiteSpace(c.Path)) continue;
            string path = c.Path.Trim();
            // 文件夹判定：配置里显式标记，或路径确实是一个存在的目录（兼容旧配置/拖入的目录）
            bool isFolder = c.IsFolder || Directory.Exists(path);
            string name = string.IsNullOrWhiteSpace(c.Name)
                ? (isFolder ? Path.GetFileName(path.TrimEnd('\\', '/')) : Path.GetFileNameWithoutExtension(path))
                : c.Name;
            if (name.Length == 0) name = path;
            list.Add(Make(name, path, c.Args?.Trim() ?? "", EntrySource.Custom,
                iconRef: path, workDir: c.WorkDir ?? "", runAs: c.RunAs,
                isFolder: isFolder));
        }
        return list;
    }

    // ============ 网站快捷入口 ============
    /// <summary>
    /// 扫描用户自定义的网站（config.json 的 Websites 字段）。
    /// 网址在这里统一规范化（补协议头），无效的地址直接丢弃。
    /// </summary>
    public static List<Entry> ScanWebsites(AppConfig cfg)
    {
        var list = new List<Entry>();
        WebSiteEntry[] items;
        lock (cfg) items = cfg.Websites?.ToArray() ?? Array.Empty<WebSiteEntry>();
        foreach (var w in items)
        {
            string url = WebUrl.Normalize(w.Url);
            if (!WebUrl.IsValid(url)) continue;
            string name = string.IsNullOrWhiteSpace(w.Name) ? WebUrl.DefaultName(url) : w.Name.Trim();
            if (name.Length == 0) continue;
            list.Add(Make(name, url, "", EntrySource.Web,
                iconRef: "", isWeb: true));
        }
        return list;
    }

    // ============ 开始菜单快捷方式 ============
    public static List<Entry> ScanStartMenu()
    {
        var list = new List<Entry>();
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            var files = new List<string>();
            CollectFiles(root, files);
            foreach (var f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".lnk" && ext != ".url") continue;
                string name = Path.GetFileNameWithoutExtension(f).Trim();
                if (name.Length == 0) continue;
                string nl = name.ToLowerInvariant();
                if (nl.StartsWith("卸载") || nl.StartsWith("uninstall") ||
                    nl.Contains("readme") || nl.Contains("帮助")) continue;
                if (ext == ".lnk")
                {
                    list.Add(Make(name, f, "", EntrySource.StartMenu, f));
                }
                else
                {
                    string? url = ReadUrlLine(f, "URL");
                    if (string.IsNullOrEmpty(url)) continue;
                    string icon = ReadUrlLine(f, "IconFile") ?? "";
                    list.Add(Make(name, url!, "", EntrySource.StartMenu, icon.Length > 0 ? icon : url!));
                }
            }
        }
        return list;
    }

    /// <summary>开始菜单扫描的最大递归深度（已远超真实目录结构）。</summary>
    const int MaxScanDepth = 8;

    static void CollectFiles(string dir, List<string> sink) => CollectFiles(dir, sink, 0);

    static void CollectFiles(string dir, List<string> sink, int depth)
    {
        try { foreach (var f in Directory.EnumerateFiles(dir)) sink.Add(f); } catch { }
        // 双重保险：
        // ① 跳过重解析点（junction / 符号链接）——指回自身就是无限递归；
        // ② 深度上限——即便属性判定失败也不会无限往下跑。
        // 为什么要挡：StackOverflowException 在 .NET 里**无法捕获**，递归爆了就整个进程没了。
        if (depth >= MaxScanDepth) return;
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                try
                {
                    if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch { continue; }
                CollectFiles(d, sink, depth + 1);
            }
        }
        catch { }
    }

    static string? ReadUrlLine(string file, string prefix)
    {
        try
        {
            foreach (var line in File.ReadLines(file))
            {
                if (line.StartsWith(prefix + "=", StringComparison.OrdinalIgnoreCase))
                    return line[(prefix.Length + 1)..].Trim();
            }
        }
        catch { }
        return null;
    }

    // ============ 注册表卸载信息（补充无快捷方式的软件） ============
    public static List<Entry> ScanRegistry()
    {
        var list = new List<Entry>();
        var seen = new HashSet<string>();
        void ScanHive(RegistryKey root, string sub)
        {
            using RegistryKey? k = root.OpenSubKey(sub, writable: false);
            if (k == null) return;
            string[] names;
            try { names = k.GetSubKeyNames(); } catch { return; }
            foreach (var keyName in names)
            {
                RegistryKey? ck = null;
                try { ck = k.OpenSubKey(keyName); } catch { }
                if (ck == null) continue;
                using (ck)
                {
                    string? disp = ck.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(disp)) continue;
                    if (ToInt(ck.GetValue("SystemComponent")) == 1) continue;
                    if (!string.IsNullOrEmpty(ck.GetValue("ReleaseType") as string)) continue;
                    if (IsNoise(disp)) continue;
                    string dispLower = disp.ToLowerInvariant();
                    if (!seen.Add(dispLower)) continue;

                    string? displayIcon = ck.GetValue("DisplayIcon") as string;
                    if (string.IsNullOrWhiteSpace(displayIcon)) continue;
                    if (displayIcon!.StartsWith('@')) continue;

                    int iconIndex = 0;
                    string exe = ParseDisplayIcon(displayIcon, ref iconIndex);
                    if (exe.Length == 0) continue;
                    if (!File.Exists(exe)) continue;
                    // DisplayIcon 也可能指向 .ico / .dll（只是图标来源，不是可启动程序）：
                    // 直接当 LaunchPath 会打开图片查看器或启动失败，跳过。
                    string exeExt = Path.GetExtension(exe).ToLowerInvariant();
                    if (exeExt != ".exe" && exeExt != ".lnk" && exeExt != ".url" &&
                        exeExt != ".com" && exeExt != ".bat" && exeExt != ".cmd") continue;

                    list.Add(Make(disp, exe, "", EntrySource.Registry, exe, iconIndex: iconIndex, workDir: Path.GetDirectoryName(exe) ?? ""));
                }
            }
        }

        using (var hklm64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            ScanHive(hklm64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        using (var hklm32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
            ScanHive(hklm32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        using (var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default))
            ScanHive(hkcu, @"Software\Microsoft\Windows\CurrentVersion\Uninstall");
        return list;
    }

    static int ToInt(object? v)
    {
        if (v is int i) return i;
        if (v is string s && int.TryParse(s, out int r)) return r;
        return 0;
    }

    static bool IsNoise(string name)
    {
        string s = name.ToLowerInvariant();
        return s.Contains("update for") || s.Contains("security update") || s.Contains("hotfix") ||
               s.Contains(" redistributable") || s.Contains("(kb") || s.EndsWith(" driver") ||
               s.Contains("语言包") || s.Contains("language pack") || s.Contains("microsoft windows ");
    }

    internal static string ParseDisplayIcon(string di, ref int iconIndex)
    {
        // 先拆索引再 Trim 引号：注册表常见写法是 "C:\Program Files\App\app.exe",0，
        // 若先 Trim('"') 只会去掉前引号，逗号后留下尾引号 → File.Exists 失败 → 条目被跳过。
        string s = di.Trim();
        int comma = s.LastIndexOf(',');
        if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out int idx))
        {
            iconIndex = idx;
            s = s[..comma].Trim();
        }
        s = s.Trim('"');
        try { s = Environment.ExpandEnvironmentVariables(s); } catch { }
        return s;
    }

    // ============ UWP / 商店应用（powershell Get-StartApps，带磁盘缓存） ============
    /// <summary>缓存有效期：UWP 应用列表变化不频繁，30 天内直接复用；手动“重新扫描”可强制刷新。</summary>
    public const int UwpCacheTtlDays = 30;
    /// <summary>刷新失败后的退避时间：避免每次启动都重试 powershell。</summary>
    public static readonly TimeSpan UwpRetryBackoff = TimeSpan.FromHours(24);

    /// <summary>只读磁盘缓存并转成条目：不启动任何进程，供启动第一阶段快速发布。</summary>
    public static List<Entry> LoadUwpCacheEntries() => LoadUwpCacheEntries(out _);

    public static List<Entry> LoadUwpCacheEntries(out UwpCacheState state)
    {
        state = ReadUwpCacheState();
        return CacheToEntries(state.Items);
    }

    /// <summary>兼容旧调用：等价于 RefreshUwp(force).Entries。</summary>
    public static List<Entry> ScanUwp(bool force) => RefreshUwp(force).Entries;

    /// <summary>判断是否需要拉起 powershell 刷新缓存（纯逻辑，自检可直接验证）。</summary>
    public static bool ShouldRefreshUwp(UwpCacheState state, long nowTicks, bool force)
    {
        if (force) return true;
        if (state.LastOk && state.LastSuccessTicks > 0 &&
            nowTicks - state.LastSuccessTicks < TimeSpan.FromDays(UwpCacheTtlDays).Ticks)
            return false;
        if (!state.LastOk && state.LastAttemptTicks > 0 &&
            nowTicks - state.LastAttemptTicks < UwpRetryBackoff.Ticks)
            return false;
        return true;
    }

    /// <summary>
    /// 刷新 UWP 缓存：缓存有效或处于失败退避期时直接返回旧缓存，不启动 powershell。
    /// 失败时保留旧条目并写入失败哨兵（LastAttemptTicks/Ok=false），下次启动不会立刻重试。
    /// </summary>
    public static UwpRefreshResult RefreshUwp(bool force)
    {
        var state = ReadUwpCacheState();
        long now = DateTime.UtcNow.Ticks;
        if (!ShouldRefreshUwp(state, now, force))
        {
            return new UwpRefreshResult
            {
                Outcome = state.LastOk ? UwpRefreshOutcome.SkippedFresh : UwpRefreshOutcome.SkippedBackoff,
                Entries = CacheToEntries(state.Items),
                LastSuccessTicks = state.LastSuccessTicks,
                LastAttemptTicks = state.LastAttemptTicks,
            };
        }

        var apps = RunGetStartApps();
        if (apps == null)
        {
            WriteUwpCache(state.Items, state.LastSuccessTicks, now, ok: false);
            return new UwpRefreshResult
            {
                Outcome = UwpRefreshOutcome.Failed,
                Entries = CacheToEntries(state.Items),
                LastSuccessTicks = state.LastSuccessTicks,
                LastAttemptTicks = now,
            };
        }

        var items = new List<UwpCacheItem>();
        foreach (var a in apps)
        {
            if (string.IsNullOrEmpty(a.AppId) || !a.AppId.Contains('!')) continue; // 只留包化 AUMID
            items.Add(new UwpCacheItem
            {
                Name = a.Name ?? "",
                AppId = a.AppId,
                CachedTicks = now,
                LastAttemptTicks = now,
                Ok = true,
            });
        }
        WriteUwpCache(items, now, now, ok: true);
        return new UwpRefreshResult
        {
            Outcome = UwpRefreshOutcome.Success,
            Entries = CacheToEntries(items),
            LastSuccessTicks = now,
            LastAttemptTicks = now,
        };
    }

    /// <summary>读取 UWP 磁盘缓存状态：兼容旧格式（没有 LastAttemptTicks/Ok 字段）。</summary>
    public static UwpCacheState ReadUwpCacheState()
    {
        var state = new UwpCacheState();
        try
        {
            if (File.Exists(Paths.UwpCachePath))
            {
                var l = JsonSerializer.Deserialize(File.ReadAllText(Paths.UwpCachePath), JsonCtx.Default.ListUwpCacheItem);
                if (l != null)
                {
                    long maxTicks = 0;
                    UwpCacheItem? sentinel = null;
                    foreach (var it in l)
                    {
                        if (it == null) continue;
                        if (it.CachedTicks > maxTicks) maxTicks = it.CachedTicks;
                        if (string.IsNullOrEmpty(it.Name) || string.IsNullOrEmpty(it.AppId))
                        {
                            sentinel ??= it;
                            continue; // 哨兵
                        }
                        state.Items.Add(it);
                    }
                    state.LastSuccessTicks = sentinel != null && sentinel.CachedTicks > 0
                        ? sentinel.CachedTicks
                        : maxTicks;
                    if (sentinel != null && sentinel.LastAttemptTicks > 0)
                    {
                        state.LastAttemptTicks = sentinel.LastAttemptTicks;
                        state.LastOk = sentinel.Ok;
                    }
                    else
                    {
                        // 旧缓存只有 CachedTicks：有成功时间就视为成功缓存
                        state.LastAttemptTicks = state.LastSuccessTicks;
                        state.LastOk = state.LastSuccessTicks > 0;
                    }
                    return state;
                }
            }
        }
        catch { }
        return state;
    }

    /// <summary>读取 UWP 磁盘缓存：返回（有效条目，最近成功扫描时间戳）。</summary>
    public static (List<UwpCacheItem> Items, long Ticks) ReadUwpCache()
    {
        var state = ReadUwpCacheState();
        return (state.Items, state.LastSuccessTicks);
    }

    static void WriteUwpCache(List<UwpCacheItem> items, long lastSuccessTicks, long lastAttemptTicks, bool ok)
    {
        // 写盘时追加一条空名哨兵：即使一个包化应用都没有，也记录“已扫描/已尝试”的时间戳，
        // 否则每次启动都会重复拉 powershell（缓存里没条目 → 判定为无缓存）。
        var write = new List<UwpCacheItem>(items.Count + 1);
        foreach (var it in items)
        {
            if (string.IsNullOrEmpty(it.Name) || string.IsNullOrEmpty(it.AppId)) continue;
            write.Add(new UwpCacheItem
            {
                Name = it.Name,
                AppId = it.AppId,
                CachedTicks = it.CachedTicks,
                LastAttemptTicks = it.LastAttemptTicks,
                Ok = it.Ok,
            });
        }
        write.Add(new UwpCacheItem
        {
            Name = "",
            AppId = "",
            CachedTicks = lastSuccessTicks,
            LastAttemptTicks = lastAttemptTicks,
            Ok = ok,
        });
        try { ConfigStore.SaveAtomic(Paths.UwpCachePath, JsonSerializer.Serialize(write, JsonCtx.Default.ListUwpCacheItem)); } catch { }
    }

    static List<Entry> CacheToEntries(List<UwpCacheItem> items)
    {
        var list = new List<Entry>(items.Count);
        foreach (var it in items)
        {
            if (string.IsNullOrEmpty(it.Name) || string.IsNullOrEmpty(it.AppId)) continue;
            list.Add(Make(it.Name, "explorer.exe", "shell:AppsFolder\\" + it.AppId, EntrySource.Uwp,
                "shell32.dll", iconIndex: 2));
        }
        return list;
    }

    static string PowerShellPath()
    {
        try
        {
            string p = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(p)) return p;
        }
        catch { }
        return "powershell.exe";
    }

    static List<StartAppItem>? RunGetStartApps()
    {
        Process? p = null;
        try
        {
            var psi = new ProcessStartInfo(PowerShellPath(),
                "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; $a=@(Get-StartApps | Select-Object Name,AppID); ConvertTo-Json -InputObject $a -Compress\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                // 关键：默认会用「父进程控制台代码页」解码管道输出（本机 GBK），
                // 而 powershell 按上面命令输出的是 UTF-8 → 中文乱码，且 GBK 双字节
                // 解码会把 JSON 里的引号吞掉，直接导致 JsonException（UWP 列表全丢）。
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            p = Process.Start(psi);
            if (p == null) return null;
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            // 两条管道都并行读：顺序 ReadToEnd 会在另一条管道写满时死锁（坑 #18），
            // 而且同步读会先无限阻塞，让后面的 WaitForExit 超时永远轮不到。
            var errTask = p.StandardError.ReadToEndAsync();
            var outTask = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(20_000))
            {
                try { p.Kill(entireProcessTree: true); } catch { try { p.Kill(); } catch { } }
                try { p.WaitForExit(3000); } catch { }
                return null;
            }
            // 进程已退出 → stdout 必已关闭，任务会立即完成
            string json = outTask.GetAwaiter().GetResult();
            try { errTask.Wait(1000); } catch { }
            if (p.ExitCode != 0) return null;
            return ParseStartAppsJson(json);
        }
        catch
        {
            return null;
        }
        finally
        {
            p?.Dispose();
        }
    }

    /// <summary>解析 Get-StartApps 的 JSON 文本：容忍 BOM、控制字符与孤立代理项。</summary>
    public static List<StartAppItem>? ParseStartAppsJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        json = json.Trim().TrimStart('\uFEFF');
        if (json.Length == 0) return null;
        try
        {
            return ParseStartAppsJsonCore(json);
        }
        catch (Exception)
        {
            // 个别应用名带控制字符/孤立代理项 → 清洗后重试一次
            // （含 JsonException 与 System.Text.Json 转码孤立代理项时的 ArgumentException）
            try { return ParseStartAppsJsonCore(SanitizeJson(json)); }
            catch { return null; }
        }
    }

    static List<StartAppItem>? ParseStartAppsJsonCore(string json)
    {
        if (json.StartsWith('['))
            return JsonSerializer.Deserialize(json, JsonCtx.Default.ListStartAppItem);
        var one = JsonSerializer.Deserialize(json, JsonCtx.Default.StartAppItem);
        return one == null ? null : new List<StartAppItem> { one };
    }

    /// <summary>剔除 JSON 非法字符（控制字符、孤立代理项）。</summary>
    static string SanitizeJson(string json)
    {
        var sb = new StringBuilder(json.Length);
        for (int i = 0; i < json.Length; i++)
        {
            char c = json[i];
            if (c < 0x20)
            {
                if (c == '\n' || c == '\r' || c == '\t') sb.Append(c);
                continue;
            }
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < json.Length && char.IsLowSurrogate(json[i + 1])) { sb.Append(c).Append(json[i + 1]); i++; }
                else sb.Append('\uFFFD');
                continue;
            }
            if (char.IsLowSurrogate(c)) { sb.Append('\uFFFD'); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    // ============ 条目构建 ============
    public static Entry Make(string name, string launchPath, string args, EntrySource src,
        string iconRef, string workDir = "", int iconIndex = 0, bool runAs = false,
        bool isFolder = false, bool isWeb = false)
    {
        var e = new Entry
        {
            Name = name,
            LaunchPath = launchPath,
            Args = args,
            WorkDir = workDir,
            RunAs = runAs,
            IconRef = iconRef ?? "",
            IconIndex = iconIndex,
            Source = src,
            IsFolder = isFolder,
            IsWeb = isWeb,
        };
        e.NameLower = name.ToLowerInvariant();
        // 拼音检索串：手工别名 + GB2312 全字集（6763 字）的全拼/首字母/中段后缀
        string alias = Pinyin.Expand(name);
        string fileLower = SafeLower(launchPath, nameOnly: true);
        string dirLower = SafeLower(launchPath, nameOnly: false);
        // 网站条目：检索串里放完整网址（域名/路径都能搜到），不放文件名
        string extra = isWeb ? " " + launchPath.ToLowerInvariant() : "";
        // 文件夹条目的检索串里已含目录自身的名字（fileLower = 目录名），别名不同也能搜到
        e.HayLower = (e.NameLower + " " + alias + " " + fileLower + " " + dirLower + extra).Trim();
        e.UniqueKey = src + ":" + e.NameLower;
        // 网站没有「所在位置」可言；UWP 也没有
        e.RevealPath = (src == EntrySource.Uwp || isWeb) ? "" : launchPath;
        return e;
    }

    /// <summary>取小写文件名或目录名（非法路径/空值时返回空串，不让扫描线程崩）。</summary>
    static string SafeLower(string p, bool nameOnly)
    {
        try { return (nameOnly ? Path.GetFileName(p) : Path.GetDirectoryName(p))?.ToLowerInvariant() ?? ""; }
        catch { return ""; }
    }
}
