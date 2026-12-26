using System.Runtime.InteropServices;
using System.Text;

namespace MiniLaunch;

// 无头自检：--selftest 运行，结果写 stdout 管道与 selftest-report.txt
public static class SelfTest
{
    static readonly StringBuilder Report = new();
    static int _pass, _fail;

    static void Check(bool cond, string name, string detail = "")
    {
        string line = (cond ? "[PASS] " : "[FAIL] ") + name + (detail.Length > 0 ? "  — " + detail : "");
        if (cond) _pass++; else _fail++;
        Report.AppendLine(line);
        NativeOut.WriteLine(line);
    }

    public static int Run()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string origDir = Paths.Dir;
        string tmpDir = "";
        try
        {
            // 用临时目录隔离，避免污染真实配置
            tmpDir = Path.Combine(Path.GetTempPath(), "MiniLaunch-selftest-" + Guid.NewGuid().ToString("N")[..8]);
            Paths.Dir = tmpDir;
            RunAll();
        }
        catch (Exception ex)
        {
            _fail++;
            string line = "[FAIL] 自检异常中断: " + ex.GetType().Name + ": " + ex.Message;
            Report.AppendLine(line);
            NativeOut.WriteLine(line);
        }
        finally
        {
            Paths.Dir = origDir;
            // 清理临时目录（否则每次自检都会在 %TEMP% 留下一个垃圾目录）
            try { if (tmpDir.Length > 0 && Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); }
            catch { }
        }

        sw.Stop();
        string summary = $"\n===== 自检结果: 通过 {_pass} / 失败 {_fail}，耗时 {sw.ElapsedMilliseconds}ms =====";
        Report.AppendLine(summary);
        NativeOut.WriteLine(summary);

        // 内存快照
        if (Win32.GetProcessWorkingSetSize(Win32.GetCurrentProcess(), out var minWs, out var maxWs))
        {
            string mem = $"当前进程工作集: {maxWs.ToUInt64() / 1024.0 / 1024.0:F1} MB";
            Report.AppendLine(mem);
            NativeOut.WriteLine(mem);
        }

        try
        {
            string reportPath = Path.Combine(AppContext.BaseDirectory, "selftest-report.txt");
            File.WriteAllText(reportPath, Report.ToString());
        }
        catch { }

        return _fail == 0 ? 0 : 1;
    }

    static void RunAll()
    {
        // ---- 1. 热键解析 ----
        var (mods, vk, ok) = HotkeyParser.Parse("Alt+Space");
        Check(ok && mods == Win32.MOD_ALT && vk == Win32.VK_SPACE, "热键解析 Alt+Space");
        var (m2, v2, o2) = HotkeyParser.Parse("Ctrl+Shift+F3");
        Check(o2 && m2 == (Win32.MOD_CONTROL | Win32.MOD_SHIFT) && v2 == 0x72, "热键解析 Ctrl+Shift+F3");
        Check(!HotkeyParser.Parse("乱码键").ok, "热键解析拒绝非法输入");

        // ---- 1c. 开机自启：命令行解析 / 路径判定 / 注册表往返 ----
        Check(AutoStart.ParseExeFromCommand("\"C:\\a b\\MiniLaunch.exe\"") == "C:\\a b\\MiniLaunch.exe",
            "自启命令行解析：带引号路径", AutoStart.ParseExeFromCommand("\"C:\\a b\\MiniLaunch.exe\"") ?? "null");
        Check(AutoStart.ParseExeFromCommand("C:\\x\\MiniLaunch.exe --flag") == "C:\\x\\MiniLaunch.exe",
            "自启命令行解析：带参数时取 exe", AutoStart.ParseExeFromCommand("C:\\x\\MiniLaunch.exe --flag") ?? "null");
        Check(AutoStart.ParseExeFromCommand("") == null && AutoStart.ParseExeFromCommand(null) == null,
            "自启命令行解析：空值返回 null");
        Check(AutoStart.SameExe("\"C:\\X\\MiniLaunch.EXE\"", "c:\\x\\minilaunch.exe"),
            "自启路径比较：忽略大小写与引号");
        Check(AutoStart.IsBuildOutput("E:\\p\\MiniLaunch\\bin\\Debug\\net8.0-windows\\MiniLaunch.exe"),
            "自启目标判定：构建目录视为不稳定");        Check(!AutoStart.IsBuildOutput(AutoStart.InstalledExe),
            "自启目标判定：本地安装目录视为稳定", AutoStart.InstalledExe);
        // 回归：Directory.Build.props 把产物收到仓库内 artifacts\ 下（小写 debug + 多一层项目名），
        // 只用老的 bin\Debug\ 模式会漏判 → 自启被指向构建目录，重启后不自启且自愈不修。
        Check(AutoStart.IsBuildOutput(@"E:\code\启动器\artifacts\bin\MiniLaunch\debug\MiniLaunch.exe"),
            "自启目标判定：artifacts 布局的 debug 产物视为不稳定");
        Check(!AutoStart.IsBuildOutput(@"C:\Users\x\AppData\Local\MiniLaunch\MiniLaunch.exe"),
            "自启目标判定：%LOCALAPPDATA% 下的正式版视为稳定");

        // 注册表往返：用临时值名，不碰用户真实的 MiniLaunch 项
        const string tmpVal = "MiniLaunch__selftest";
        Check(!string.IsNullOrEmpty(Environment.ProcessPath) && File.Exists(Environment.ProcessPath),
            "Environment.ProcessPath 指向真实可执行文件", Environment.ProcessPath ?? "null");
        string asExe = Environment.ProcessPath ?? "";
        bool w = File.Exists(asExe) && AutoStart.TryEnable(asExe, tmpVal);
        bool rb = w && AutoStart.SameExe(AutoStart.ReadRawCommand(tmpVal) ?? "", asExe);
        AutoStart.TryDisable(tmpVal);
        bool cleaned = AutoStart.ReadRawCommand(tmpVal) == null;
        Check(w, "自启注册表：写入 Run 项成功");
        Check(rb, "自启注册表：写入后回读一致");
        Check(cleaned, "自启注册表：删除后回读为空");

        // 安装到本地：传入临时目录，避免在自检时污染 %LOCALAPPDATA%
        string tmpDir = Path.Combine(Path.GetTempPath(), "MiniLaunch-inst-" + Guid.NewGuid().ToString("N")[..6]);
        string tmpExe = Path.Combine(tmpDir, "fake.exe");
        try
        {
            Directory.CreateDirectory(tmpDir);
            File.WriteAllText(tmpExe, "fake-exe-content");
            var (iok, imsg) = AutoStart.InstallLocal(tmpExe, tmpDir);
            string installed = Path.Combine(tmpDir, "MiniLaunch.exe");
            Check(iok && File.Exists(installed), "安装到本地：复制 exe 到目标目录", imsg);
            bool same = false;
            try { same = File.ReadAllText(installed) == "fake-exe-content"; } catch { }
            Check(same, "安装到本地：内容一致");
        }
        catch { }
        finally { try { Directory.Delete(tmpDir, true); } catch { } }
        var (badOk, _) = AutoStart.InstallLocal("C:/nonexistent/x.exe", tmpDir);
        Check(!badOk, "安装到本地：源文件不存在时拒绝安装");

        // 未加引号且含空格的路径（手改注册表常见）：整串/带参数都要能解析出 exe
        string spaceDir = Path.Combine(Path.GetTempPath(), "MiniLaunch-space-" + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            Directory.CreateDirectory(spaceDir);
            string spaceExe = Path.Combine(spaceDir, "My App.exe");
            File.WriteAllText(spaceExe, "x");
            Check(AutoStart.ParseExeFromCommand(spaceExe) == spaceExe,
                "自启命令行解析：未加引号含空格路径", AutoStart.ParseExeFromCommand(spaceExe) ?? "null");
            Check(AutoStart.ParseExeFromCommand(spaceExe + " --flag") == spaceExe,
                "自启命令行解析：未加引号含空格路径+参数", AutoStart.ParseExeFromCommand(spaceExe + " --flag") ?? "null");
        }
        catch (Exception ex) { Check(false, "自启命令行解析：未加引号含空格路径", ex.Message); }
        finally { try { Directory.Delete(spaceDir, true); } catch { } }

        // ---- 1b. 默认热键 = Ctrl+Space，且可自定义（Format/Parse 往返）----
        var def = new AppConfig();
        Check(def.Hotkey == "Ctrl+Space", "默认热键为 Ctrl+Space", def.Hotkey);
        var (dm, dv, dok) = HotkeyParser.Parse(def.Hotkey);
        Check(dok && dm == Win32.MOD_CONTROL && dv == Win32.VK_SPACE, "默认热键解析为 Ctrl+Space",
            $"mods={dm} vk={dv}");
        Check(HotkeyParser.Format(dm, dv) == "Ctrl+Space", "热键格式化往返 Ctrl+Space",
            HotkeyParser.Format(dm, dv));
        var (cm, cv, cok) = HotkeyParser.Parse("Ctrl+Alt+F8");
        Check(cok && HotkeyParser.Format(cm, cv) == "Ctrl+Alt+F8", "热键格式化往返 Ctrl+Alt+F8",
            HotkeyParser.Format(cm, cv));
        // 扩展键/功能键：Format 与 Parse 必须能往返（以前方向键被命名成 Num 4，且 Parse 不认）
        Check(HotkeyParser.VkName(0x24) == "Home" && HotkeyParser.VkName(0x21) == "PageUp"
              && HotkeyParser.VkName(0x25) == "Left",
            "热键键名：扩展键不再退化成小键盘数字",
            $"Home={HotkeyParser.VkName(0x24)} PageUp={HotkeyParser.VkName(0x21)} Left={HotkeyParser.VkName(0x25)}");
        foreach (var key in new[] { "Ctrl+Left", "Ctrl+PageUp", "Ctrl+PageDown", "Ctrl+Home", "Ctrl+End",
                     "Ctrl+Insert", "Ctrl+Delete", "Ctrl+Backspace", "Ctrl+Num4", "Ctrl+Semicolon", "Ctrl+Minus", "Ctrl+F24" })
        {
            var (km, kv, kok) = HotkeyParser.Parse(key);
            Check(kok && HotkeyParser.Format(km, kv) == key, "热键格式化往返 " + key,
                kok ? HotkeyParser.Format(km, kv) : "parse failed");
        }
        Check(HotkeyParser.Parse("Ctrl+Page Up").ok && HotkeyParser.Parse("Ctrl+Num 4").ok,
            "热键解析：带空格的键名别名（Page Up / Num 4）");
        Check(HotkeyParser.IsModifierKey(Win32.VK_CONTROL) && !HotkeyParser.IsModifierKey(0x41),
            "修饰键识别");
        // 回归：Alt+F4 是标准关闭手势，录制窗不能把它当成组合键录进去（否则热键被静默改写）
        Check(HotkeyDialog.IsCloseGesture(Win32.VK_F4, Win32.MOD_ALT), "热键录制：Alt+F4 判定为关闭手势");
        Check(!HotkeyDialog.IsCloseGesture(Win32.VK_F4, Win32.MOD_CONTROL)
              && !HotkeyDialog.IsCloseGesture(Win32.VK_SPACE, Win32.MOD_ALT),
            "热键录制：非 Alt+F4 不误判为关闭手势");

        // ---- 2. 配置原子读写回环 ----
        var cfg = new AppConfig
        {
            Hotkey = "Ctrl+Alt+P",
            AutoStart = true,
            Custom = { new CustomEntry { Name = "测试程序", Path = @"C:\Windows\System32\notepad.exe" } },
        };
        ConfigStore.SaveConfig(cfg);
        var cfg2 = ConfigStore.LoadConfig();
        Check(cfg2.Hotkey == "Ctrl+Alt+P" && cfg2.AutoStart && cfg2.Custom.Count == 1
              && cfg2.Custom[0].Name == "测试程序", "配置保存/加载回环");
        var usage = new UsageDb();
        usage.Recs["x"] = new UsageRec { Count = 3, LastTicks = 123 };
        ConfigStore.SaveUsage(usage);
        var usage2 = ConfigStore.LoadUsage();
        Check(usage2.Recs.Count == 1 && usage2.Recs["x"].Count == 3, "用量库保存/加载回环");

        // ---- 2a2. 用量库并发安全 + 裁剪 + 搬迁 ----
        // 扫描线程会裁剪、UI 线程会记用量：只能通过 UsageDb 的方法访问 Recs
        var uPrune = new UsageDb();
        uPrune.Bump("keep:1");
        uPrune.Bump("keep:1");
        uPrune.Bump("dead:1");
        Check(uPrune.TryGet("keep:1", out var recKeep) && recKeep != null && recKeep.Count == 2,
            "用量库 Bump 累加正确", $"count={recKeep?.Count}");
        int removed = uPrune.PruneTo(new HashSet<string> { "keep:1" }, beforeTicks: DateTime.UtcNow.Ticks);
        Check(removed == 1 && uPrune.Recs.Count == 1 && !uPrune.TryGet("dead:1", out _),
            "用量库裁剪：不在条目集合里的记录被删除", $"removed={removed}");
        // 时间滞回：30 天内用过的记录即使当前扫不到也不能删（防一次扫挂就把历史抹干）
        var uPrune2 = new UsageDb();
        uPrune2.Bump("gone:1");
        int removed2 = uPrune2.PruneTo(new HashSet<string>(),
            beforeTicks: DateTime.UtcNow.Ticks - TimeSpan.FromDays(30).Ticks);
        Check(removed2 == 0 && uPrune2.TryGet("gone:1", out _),
            "用量库裁剪：刚用过的记录不会被误删", $"removed={removed2}");
        Check(uPrune.Move("keep:1", "keep:2") && uPrune.TryGet("keep:2", out var recMoved)
              && recMoved != null && recMoved.Count == 2 && !uPrune.TryGet("keep:1", out _),
            "用量库搬迁：重命名后用量不丢");
        Check(!uPrune.Move("不存在", "x") && !uPrune.Move("keep:2", "keep:2"),
            "用量库搬迁：不存在的键/同键返回 false");

        // ---- 2d. 落盘失败必须吞异常（杀软/索引器短暂锁住 json 时 UI 线程不能崩）----
        try
        {
            using (var fs = new FileStream(Paths.UsagePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                ConfigStore.SaveUsage(new UsageDb());   // 目标文件被独占锁定：内部吞掉 IOException，不许抛
            }
            Check(true, "落盘失败吞异常（文件被锁定时不崩溃）");
        }
        catch (Exception ex)
        {
            Check(false, "落盘失败吞异常（文件被锁定时不崩溃）", ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            try { File.Delete(Paths.UsagePath + ".tmp"); } catch { }
            ConfigStore.SaveUsage(usage);   // 恢复测试数据
        }

        // ---- 2d2. usage.json 写坏（Recs=null / 值为 null）时不能崩 UI 线程 ----
        File.WriteAllText(Paths.UsagePath, "{\"Recs\":null}");
        var uNull = ConfigStore.LoadUsage();
        bool uNullOk = uNull.Recs != null;
        try { uNull.TryGet("x", out _); uNull.Bump("x"); } catch { uNullOk = false; }
        Check(uNullOk && uNull.TryGet("x", out var ux) && ux != null && ux.Count == 1,
            "用量库 Recs=null 时自动洗净且可读写");
        File.WriteAllText(Paths.UsagePath, "{\"Recs\":{\"x\":null}}");
        var uNullVal = ConfigStore.LoadUsage();
        bool uNullValOk = true;
        try { uNullVal.PruneTo(new HashSet<string>(), DateTime.UtcNow.Ticks); uNullVal.Bump("x"); } catch { uNullValOk = false; }
        Check(uNullValOk && uNullVal.TryGet("x", out var ux2) && ux2 != null && ux2.Count == 1,
            "用量库 null 值自动洗净且 Bump 不崩");
        ConfigStore.SaveUsage(usage);

        // ---- 2d3. 原子写：并发写同一路径不能互相覆盖/抛异常（临时文件名唯一）----
        string atomicPath = Path.Combine(Paths.Dir, "atomic-test.json");
        bool atomicOk = true;
        try
        {
            var tasks = new List<Task>();
            for (int i = 0; i < 16; i++)
            {
                int n = i;
                tasks.Add(Task.Run(() => ConfigStore.SaveAtomic(atomicPath, "{\"n\":" + n + "}")));
            }
            Task.WaitAll(tasks.ToArray());
            string final = File.ReadAllText(atomicPath);
            atomicOk = final.StartsWith("{\"n\":", StringComparison.Ordinal) && final.EndsWith("}", StringComparison.Ordinal);
        }
        catch { atomicOk = false; }
        Check(atomicOk, "原子写：并发写同一路径不互相覆盖/不抛异常");
        try { File.Delete(atomicPath); } catch { }

        // ---- 2e. 用户手改 config.json 写成 "Custom": null 时不能 NRE ----
        File.WriteAllText(Paths.ConfigPath, "{\"Hotkey\":\"Ctrl+Space\",\"Custom\":null}");
        var cfgNull = ConfigStore.LoadConfig();
        Check(cfgNull.Custom != null && cfgNull.Custom.Count == 0, "配置 Custom=null 时自动补空列表");
        Check(Scanners.ScanCustom(cfgNull).Count == 0, "ScanCustom 对空 Custom 列表安全");

        // ---- 2e2. 条目字段为 null 时洗净（否则 c.Path.Equals(...) 在 UI 线程 NRE 崩进程）----
        File.WriteAllText(Paths.ConfigPath,
            "{\"Hotkey\":null,\"Custom\":[{\"Name\":null,\"Path\":null,\"Args\":null,\"WorkDir\":null}]," +
            "\"Websites\":[{\"Name\":null,\"Url\":null}]}");
        var cfgDirty = ConfigStore.LoadConfig();
        bool fieldsClean = cfgDirty.Custom.Count == 1 && cfgDirty.Custom[0].Path == ""
                           && cfgDirty.Custom[0].Name == "" && cfgDirty.Custom[0].Args == ""
                           && cfgDirty.Websites.Count == 1 && cfgDirty.Websites[0].Url == "";
        Check(fieldsClean, "配置条目字段为 null 时自动洗净",
            cfgDirty.Custom.Count > 0 ? $"Path={(cfgDirty.Custom[0].Path == null ? "null" : "\"\"")}" : "无条目");
        bool noNre = true;
        try
        {
            // 这些就是 UI 线程上会崩的写法（拖放去重 / 删除 / 重命名）
            _ = cfgDirty.Custom.Any(c => c.Path.Equals("C:\\x", StringComparison.OrdinalIgnoreCase));
            cfgDirty.Custom.RemoveAll(c => c.Path.Equals("C:\\x", StringComparison.OrdinalIgnoreCase));
        }
        catch { noNre = false; }
        Check(noNre, "洗净后的条目可用于 Path.Equals 系列操作（不 NRE）");
        Check(cfgDirty.Hotkey == HotkeyParser.DefaultHotkey, "配置 Hotkey=null 时回落到默认热键", cfgDirty.Hotkey);

        // ---- 2e3. 配置数组里混进 null 元素：剔除而不是整份配置回退默认 ----
        File.WriteAllText(Paths.ConfigPath,
            "{\"Hotkey\":\"Ctrl+Alt+P\",\"Custom\":[null,{\"Name\":\"x\",\"Path\":\"y\"}]," +
            "\"Websites\":[null,{\"Name\":\"百度\",\"Url\":\"www.baidu.com\"}]}");
        var cfgNullElem = ConfigStore.LoadConfig();
        Check(cfgNullElem.Hotkey == "Ctrl+Alt+P" && cfgNullElem.Custom.Count == 1 && cfgNullElem.Websites.Count == 1,
            "配置数组含 null 元素时剔除而不丢配置",
            $"hotkey={cfgNullElem.Hotkey} custom={cfgNullElem.Custom.Count} web={cfgNullElem.Websites.Count}");

        // ---- 2b. 文件夹快捷入口：配置字段 / 旧配置兼容 / 扫描识别 ----
        string folderDir = Path.Combine(Path.GetTempPath(), "MiniLaunch-folder-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folderDir);
        try
        {
            var cfgF = new AppConfig
            {
                Custom =
                {
                    new CustomEntry { Name = "工作", Path = folderDir, IsFolder = true },
                    new CustomEntry { Name = "记事本", Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe") },
                },
            };
            ConfigStore.SaveConfig(cfgF);
            var cfgF2 = ConfigStore.LoadConfig();
            Check(cfgF2.Custom.Count == 2 && cfgF2.Custom[0].IsFolder && !cfgF2.Custom[1].IsFolder,
                "文件夹标记 IsFolder 写入/读取回环");

            // 旧配置（没有 IsFolder 字段）→ 路径确实是目录时仍要识别为文件夹
            File.WriteAllText(Paths.ConfigPath,
                "{\"Hotkey\":\"Ctrl+Space\",\"Custom\":[{\"Name\":\"旧目录\",\"Path\":\"" +
                folderDir.Replace("\\", "\\\\") + "\"}]}");
            var legacy = ConfigStore.LoadConfig();
            Check(legacy.Custom.Count == 1 && !legacy.Custom[0].IsFolder, "旧配置缺少 IsFolder 字段时默认 false");
            var legacyEntries = Scanners.ScanCustom(legacy);
            Check(legacyEntries.Count == 1 && legacyEntries[0].IsFolder, "旧配置按目录路径自动识别为文件夹");

            var fEntries = Scanners.ScanCustom(cfgF2);
            var fEntry = fEntries.FirstOrDefault(e => e.IsFolder);
            Check(fEntry != null && fEntry.LaunchPath == folderDir && fEntry.Name == "工作",
                "文件夹条目字段完整（名称/路径）");
            Check(fEntry != null && fEntry.IconRef == folderDir, "文件夹条目图标来源为目录本身");
            Check(fEntries.Any(e => !e.IsFolder && e.Name == "记事本"), "普通程序条目不被误判为文件夹");

            // 目录名带点（node.js / v1.2）不能被当成扩展名截掉；拖入与空名配置都要保留完整目录名
            string dotDir = Path.Combine(folderDir, "node.js");
            Directory.CreateDirectory(dotDir);
            var cfgDot = new AppConfig { Custom = { new CustomEntry { Name = "", Path = dotDir, IsFolder = true } } };
            var dotEntries = Scanners.ScanCustom(cfgDot);
            Check(dotEntries.Count == 1 && dotEntries[0].Name == "node.js",
                "空名文件夹条目保留完整目录名（node.js）", dotEntries.Count > 0 ? dotEntries[0].Name : "none");
            Check(Program.DropName(dotDir, true) == "node.js" && Program.DropName(@"C:\x\app.exe", false) == "app",
                "拖入条目默认名：目录保留点号、程序去扩展名");

            // 空查询：文件夹不再无条件置顶（用户配了 4~5 个文件夹时会占满首屏、把常用程序挤下去），
            // 改为「次数相同时文件夹优先」——这里用空用量库（两边次数都是 0）验证次级键生效。
            var engF = new SearchEngine(new UsageDb());
            engF.SetEntries(fEntries);
            var idleF = engF.Query("", 10);
            Check(idleF.Count >= 2 && idleF[0].IsFolder && idleF[0].Name == "工作",
                "空查询次数相同时文件夹优先", $"r=[{string.Join(",", idleF.Select(e => e.Name))}]");

            // 本次改动的主诉求：常用程序必须排在未使用的文件夹前面
            var uIdleF = new UsageDb();
            var appEntry = fEntries.First(e => !e.IsFolder);
            uIdleF.Recs[appEntry.UniqueKey] = new UsageRec { Count = 3, LastTicks = DateTime.UtcNow.Ticks };
            var engF2 = new SearchEngine(uIdleF);
            engF2.SetEntries(fEntries);
            var idleF2 = engF2.Query("", 10);
            Check(idleF2.Count >= 2 && ReferenceEquals(idleF2[0], appEntry) && !idleF2[0].IsFolder,
                "空查询常用程序优先于未使用文件夹", $"r=[{string.Join(",", idleF2.Select(e => e.Name))}]");
            // 按别名搜索
            var hitF = engF.Query("工作", 10);
            Check(hitF.Count == 1 && hitF[0].IsFolder, "按别名搜索到文件夹条目");
            // 按目录名搜索（别名与真实目录名不同时也能搜到）
            var hitF2 = engF.Query(new DirectoryInfo(folderDir).Name.ToLowerInvariant(), 10);
            Check(hitF2.Count >= 1, "按真实目录名也能搜到文件夹");

            // 目录图标：SHGetFileInfo 对目录要能拿到「文件夹」图标（否则会退化成文档图标）
            var fiF = new Win32.SHFILEINFOW();
            IntPtr rF = Win32.SHGetFileInfoW(folderDir, 0, ref fiF,
                (uint)Marshal.SizeOf<Win32.SHFILEINFOW>(), Win32.SHGFI_ICON | Win32.SHGFI_LARGEICON);
            Check(rF != IntPtr.Zero && fiF.hIcon != IntPtr.Zero, "目录图标可提取（SHGetFileInfo）",
                $"r={rF} hIcon={fiF.hIcon}");
            if (fiF.hIcon != IntPtr.Zero) Win32.DestroyIcon(fiF.hIcon);
        }
        finally
        {
            try { Directory.Delete(folderDir, true); } catch { }
        }

        // ---- 2c. 名称输入窗按钮 / 现代文件夹选择对话框 ----
        // 名称窗以前只能按回车，现在有自绘的「取消 / 确定」按钮，点击即确认
        var bl = NameDialog.ButtonLayout(460, 214, 1f);
        bool btnsInside = bl[0] >= 0 && bl[1] >= 0 && bl[4] + bl[6] <= 460 && bl[5] + bl[7] <= 214
                          && bl[4] > bl[0] + bl[2];   // 确定在取消右侧，且都在窗口内
        Check(btnsInside, "名称输入窗：按钮布局在窗口内（取消在左、确定在右）",
            $"cancel=({bl[0]},{bl[1]},{bl[2]}x{bl[3]}) ok=({bl[4]},{bl[5]},{bl[6]}x{bl[7]})");
        Check(NameDialog.HitButton(460, 214, 1f, bl[4] + bl[6] / 2, bl[5] + bl[7] / 2) == NameDialog.BtnOk,
            "名称输入窗：点击「确定」按钮命中");
        Check(NameDialog.HitButton(460, 214, 1f, bl[0] + bl[2] / 2, bl[1] + bl[3] / 2) == NameDialog.BtnCancel,
            "名称输入窗：点击「取消」按钮命中");
        Check(NameDialog.HitButton(460, 214, 1f, 5, 5) == -1,
            "名称输入窗：空白处不误命中按钮");
        // vtable 槽位对齐回归：GetResult 必须落在槽 20（未显示时返回 E_UNEXPECTED）
        Check(FolderPicker.CanProbeResultSlot(),
            "文件夹选择：IFileDialog 槽位对齐（GetResult 槽位探测）",
            $"hr=0x{FolderPicker.LastResultSlotHr:X8} {FolderPicker.LastProbeError}");
        bool modernOk = FolderPicker.CanCreateModernDialog();
        Check(modernOk,
            "文件夹选择：现代（资源管理器风格）对话框 IFileDialog 可创建",
            $"hr=0x{FolderPicker.LastCreateHr:X8}");
        // 「添加程序…」也改用同一套 IFileOpenDialog（只是不置 PICKFOLDERS）
        Check(FolderPicker.CanCreateModernDialog(fileMode: true),
            "文件夹选择：同一套对话框也支持「选文件」模式", $"hr=0x{FolderPicker.LastSetOptionsHr:X8}");

        // 抽出来的共用绘制工具：两个小窗的按钮布局必须完全一致（否则点击命中会错位）
        var layA = NameDialog.ButtonLayout(470, 340, 1f);
        var layB = WebDialog.ButtonLayout(470, 340, 1f);
        Check(layA.SequenceEqual(layB), "名称窗/网站窗共用同一套按钮布局",
            $"name=[{string.Join(",", layA)}] web=[{string.Join(",", layB)}]");
        Check(Theme.Brush(Theme.Surface) == Theme.Brush(Theme.Surface) && Theme.Brush(Theme.Surface) != IntPtr.Zero,
            "画刷缓存：同色复用同一句柄");

        // 底部标签行（TagRow：网站窗 + 文件夹名称窗共用）：布局与命中必须严格一致
        var tagItems = new List<(string Name, string Key)>
        {
            ("百度", "https://www.baidu.com"),
            ("GitHub", "https://github.com"),
        };
        var tagList = TagRow.Build(tagItems, "https://GITHUB.com", 470, 1f);
        Check(tagList.Count == 2 && !tagList[0].IsCurrent && tagList[1].IsCurrent,
            "标签行：当前编辑项高亮（路径/网址比较忽略大小写）",
            $"cur=[{string.Join(",", tagList.Select(t => t.IsCurrent))}]");
        int tagHit = TagRow.Hit(tagList, 196, 26, 6, tagList[0].X + 4, 196 + 13);
        Check(tagHit == TagRow.HitBase, "标签行：点标签命中 HitBase+序号", $"hit={tagHit}");
        int tagDel = TagRow.Hit(tagList, 196, 26, 6, tagList[1].X + tagList[1].W - 4, 196 + 13);
        Check(tagDel == TagRow.DelBase + 1, "标签行：点 × 命中 DelBase+序号", $"hit={tagDel}");
        Check(TagRow.Hit(tagList, 196, 26, 6, 3, 3) == -1, "标签行：空白处不误命中");

        // 名称窗带文件夹标签行时必须够高（允许 4 行），且标签不能压到按钮
        int nameH = NameDialog.HeightFor(true, 1f);
        var nbl = NameDialog.ButtonLayout(460, nameH, 1f);
        Check(nameH == 352 && 140 + (26 + 6) * 4 <= nbl[1] - 8,
            "名称窗：4 行文件夹标签与按钮不重叠", $"h={nameH} btnY={nbl[1]}");
        Check(NameDialog.HeightFor(false, 1f) == 214, "名称窗：不带标签行时保持紧凑高度",
            NameDialog.HeightFor(false, 1f).ToString());

        // 放不下时不能静悄悄丢：Build 的 hidden 要准确，窗口右上角靠它提示「另有 N 个未显示」
        var manyItems = new List<(string Name, string Key)>();
        for (int i = 0; i < 6; i++) manyItems.Add((new string('长', 25) + i, "k" + i));   // 每个都占一整行
        var capped = TagRow.Build(manyItems, "k0", 460, 1f, maxRows: 4, padBase: 22f, out int hiddenCount);
        Check(capped.Count == 4 && hiddenCount == 2,
            "标签行：超过最大行数时截断并给出 hidden 计数", $"shown={capped.Count} hidden={hiddenCount}");
        var uncapped = TagRow.Build(manyItems, "k0", 460, 1f, maxRows: 6, padBase: 22f, out int hiddenNone);
        Check(uncapped.Count == 6 && hiddenNone == 0, "标签行：行数够时不虚报 hidden",
            $"shown={uncapped.Count} hidden={hiddenNone}");

        // 输入框几何（两个窗共用）：EDIT 必须严格内缩在框内（否则它的**方角**会把圆角描边切成四个「缺角」），
        // 且垂直方向居中（单行 EDIT 的文字贴客户区顶部，控件高度和位置得自己算）
        foreach (float sc in new[] { 1f, 1.25f, 1.5f, 2f })
        {
            var (boxRc, editRc) = Theme.SingleLineField(21, 439, 76, (int)Math.Round(32 * sc), sc);
            bool inside = editRc.L > boxRc.L + 1 && editRc.R < boxRc.R - 1
                          && editRc.T > boxRc.T + 1 && editRc.B < boxRc.B - 1;
            int bc = (boxRc.T + boxRc.B) / 2, ec = (editRc.T + editRc.B) / 2;
            Check(inside && Math.Abs(bc - ec) <= 2 * sc, "输入框几何：EDIT 内缩在框内且垂直居中",
                $"scale={sc} box={boxRc.Width}x{boxRc.Height} edit={editRc.Width}x{editRc.Height} dy={ec - bc}");
        }

        // ---- 2f. 网站快捷入口：配置 / 网址规范化 / 扫描 / 搜索 / 合并优先级 ----
        var cfgW = new AppConfig
        {
            Websites =
            {
                new WebSiteEntry { Name = "百度", Url = "www.baidu.com" },
                new WebSiteEntry { Name = "GitHub", Url = "https://github.com/" },
                new WebSiteEntry { Name = "无效站点", Url = "not a url" },
            },
        };
        ConfigStore.SaveConfig(cfgW);
        var cfgW2 = ConfigStore.LoadConfig();
        Check(cfgW2.Websites.Count == 3, "网站配置保存/加载回环", $"count={cfgW2.Websites.Count}");

        var webEntries = Scanners.ScanWebsites(cfgW2);
        Check(webEntries.Count == 2, "网站扫描：无效网址被丢弃", $"count={webEntries.Count}");
        var bd = webEntries.FirstOrDefault(e => e.Name == "百度");
        Check(bd != null && bd.IsWeb && bd.LaunchPath == "https://www.baidu.com",
            "网站网址自动补全 https 协议", bd?.LaunchPath ?? "null");
        Check(bd != null && bd.RevealPath.Length == 0, "网站条目没有「打开所在位置」目标");
        Check(bd != null && bd.HayLower.Contains("baidu.com"), "网站检索串包含域名", bd?.HayLower ?? "");

        Check(WebUrl.IsValid("https://www.baidu.com") && WebUrl.IsValid("www.baidu.com")
              && !WebUrl.IsValid("not a url") && !WebUrl.IsValid(""), "网址校验");
        Check(WebUrl.HostOf("https://www.baidu.com/s?wd=x") == "www.baidu.com",
            "网址取域名", WebUrl.HostOf("https://www.baidu.com/s?wd=x"));
        Check(WebUrl.DefaultName("https://www.taobao.com") == "taobao.com",
            "默认名称取域名（去 www.）", WebUrl.DefaultName("https://www.taobao.com"));

        // 搜索：名称 / 拼音 / 域名 都能命中（网站条目没有关键词属性）
        var engW = new SearchEngine(new UsageDb());
        engW.SetEntries(webEntries);
        Check(engW.Query("baidu", 5).Count == 1, "按域名搜索网站条目");
        Check(engW.Query("bd", 5) is { Count: 1 } qw && qw[0].Name == "百度", "拼音首字母搜索网站条目");
        Check(engW.Query("百度", 5).Count == 1, "按名称搜索网站条目");

        // 合并优先级：网站条目压过同名的开始菜单条目
        var eWebSame = Scanners.Make("百度", "https://www.baidu.com", "", EntrySource.Web, "", isWeb: true);
        var eAppSame = Scanners.Make("百度", @"C:\x\baidu.exe", "", EntrySource.StartMenu, @"C:\x\baidu.exe");
        var mergedW = EntryMerger.Merge(new(), new List<Entry> { eAppSame }, new(), new(), new List<Entry> { eWebSame });
        Check(mergedW.Count == 1 && mergedW[0].IsWeb, "同名时网站条目优先于开始菜单条目");

        // 用户手改 config.json 写成 "Websites": null 时不能 NRE
        File.WriteAllText(Paths.ConfigPath, "{\"Hotkey\":\"Ctrl+Space\",\"Websites\":null}");
        var cfgNullW = ConfigStore.LoadConfig();
        Check(cfgNullW.Websites != null && cfgNullW.Websites.Count == 0, "配置 Websites=null 时自动补空列表");
        Check(Scanners.ScanWebsites(cfgNullW).Count == 0, "ScanWebsites 对空 Websites 列表安全");

        // 旧配置里的 Keywords 字段（自定义条目/网站条目）已移除：读取时应忽略而不是报错
        File.WriteAllText(Paths.ConfigPath,
            "{\"Hotkey\":\"Ctrl+Space\",\"Custom\":[{\"Name\":\"旧程序\",\"Path\":\"C:\\\\x\\\\a.exe\",\"Keywords\":\"旧关键词\"}]," +
            "\"Websites\":[{\"Name\":\"百度\",\"Url\":\"https://www.baidu.com\",\"Keywords\":\"旧关键词\"}]}");
        var cfgLegacyKw = ConfigStore.LoadConfig();
        Check(cfgLegacyKw.Custom.Count == 1 && cfgLegacyKw.Websites.Count == 1,
            "旧配置里的 Keywords 字段被忽略（不报错、不丢条目）");
        Check(Scanners.ScanWebsites(cfgLegacyKw).Count == 1, "旧配置带 Keywords 的网站条目仍可扫描");

        // 网站编辑窗：按钮与标签的命中区
        var wbl = WebDialog.ButtonLayout(470, 340, 1f);
        Check(wbl[0] >= 0 && wbl[4] + wbl[6] <= 470 && wbl[5] + wbl[7] <= 340,
            "网站编辑窗：按钮布局在窗口内（取消在左、确定在右）",
            $"cancel=({wbl[0]},{wbl[1]}) ok=({wbl[4]},{wbl[5]})");
        Check(WebDialog.HitButton(470, 340, 1f, wbl[4] + wbl[6] / 2, wbl[5] + wbl[7] / 2) == WebDialog.BtnOk,
            "网站编辑窗：点击「确定」按钮命中");
        // 底部「已添加的网站」标签：布局不越界、删除区在最右
        var tagSites = new List<WebSiteEntry>
        {
            new WebSiteEntry { Name = "百度", Url = "https://www.baidu.com" },
            new WebSiteEntry { Name = "GitHub", Url = "https://github.com" },
        };
        var tags = WebDialog.BuildTags(tagSites, "https://www.baidu.com", 470, 1f);
        Check(tags.Count == 2 && tags[0].IsCurrent && !tags[1].IsCurrent,
            "网站编辑窗：标签按已添加的网站生成，当前编辑项高亮");
        Check(tags.All(t => t.X >= 22 && t.X + t.W <= 470 - 22) && tags[1].X > tags[0].X,
            "网站编辑窗：标签横向排列且不越界", $"x=[{string.Join(",", tags.Select(t => t.X))}]");

        // 网站条目的增删改（与 UI 解耦，直接验证）
        var wsList = new List<WebSiteEntry>();
        Check(WebSites.Upsert(wsList, "百度", "www.baidu.com"), "新增网站条目");
        Check(wsList.Count == 1 && wsList[0].Url == "https://www.baidu.com" && wsList[0].Name == "百度",
            "新增网站条目：网址自动补协议头", wsList.Count > 0 ? wsList[0].Url : "");
        Check(WebSites.Upsert(wsList, "百度一下", "www.baidu.com"), "同一网址重复添加不新增条目");
        Check(wsList.Count == 1 && wsList[0].Name == "百度一下",
            "同一网址重复添加时覆盖名称");
        Check(WebSites.Upsert(wsList, "淘宝", "https://www.taobao.com"), "新增第二个网站条目");
        Check(!WebSites.Upsert(wsList, "旧名", "not a url"), "无效网址拒绝写入");
        Check(wsList.Count == 2, "无效网址不改变条目数", $"count={wsList.Count}");
        Check(WebSites.Upsert(wsList, "淘宝商城", "https://www.taobao.com/x",
                "https://www.taobao.com"), "编辑网站条目（允许改网址）");
        Check(wsList.Count == 2 && wsList.Any(w => w.Url == "https://www.taobao.com/x" && w.Name == "淘宝商城"),
            "编辑网站条目生效");
        Check(WebSites.Remove(wsList, "https://www.baidu.com") && wsList.Count == 1, "按网址删除网站条目");
        Check(!WebSites.Remove(wsList, "https://www.baidu.com"), "删除不存在的网址返回 false");

        // 编辑已有条目时改成另一条已存在的网址：合并重复，避免之后按 URL 删除一次删两条
        var wsDup = new List<WebSiteEntry>();
        WebSites.Upsert(wsDup, "百度", "www.baidu.com");
        WebSites.Upsert(wsDup, "淘宝", "www.taobao.com");
        bool dupOk = WebSites.Upsert(wsDup, "淘宝商城", "https://www.baidu.com", "https://www.taobao.com");
        Check(dupOk && wsDup.Count == 1 && wsDup[0].Name == "淘宝商城" && wsDup[0].Url == "https://www.baidu.com",
            "编辑网站为已存在网址时合并重复条目",
            $"count={wsDup.Count} name={(wsDup.Count > 0 ? wsDup[0].Name : "")}");

        // ---- 3. 拼音：手工别名 + GB2312 全字集通用拼音表 ----
        Check(Pinyin.Expand("微信").Contains("wx"), "拼音别名 微信→wx");
        Check(Pinyin.Expand("企业微信").Contains("qywx"), "拼音别名 企业微信→qywx");
        Check(Pinyin.Expand("计算器").Contains("jsq"), "拼音别名 计算器→jsq");

        // 通用拼音表（tools/make_pinyin.py 生成）：一级汉字全拼/首字母/中段
        Check(Pinyin.TableCharCount() == 6763, "拼音表覆盖 GB2312 全字集 6763 字", $"count={Pinyin.TableCharCount()}");
        Check(Pinyin.SyllableOf('启') == "qi", "拼音表 启→qi", $"got={Pinyin.SyllableOf('启')}");
        Check(Pinyin.SyllableOf('淼') == "miao", "拼音表 二级汉字 淼→miao", $"got={Pinyin.SyllableOf('淼')}");
        Check(Pinyin.SyllableOf('鑫') == "xin", "拼音表 二级汉字 鑫→xin", $"got={Pinyin.SyllableOf('鑫')}");
        Check(Pinyin.SyllableOf('A') == null && Pinyin.SyllableOf((char)0x3000) == null,
            "拼音表 非汉字返回 null（不越界）");
        var expQD = Pinyin.Expand("启动器");
        Check(expQD.Contains("qidongqi") && expQD.Contains("qdq"), "拼音扩展 启动器→qidongqi/qdq", expQD);
        var expDC = Pinyin.Expand("电磁计算");
        Check(expDC.Contains("diancijisuan") && expDC.Contains("dcjs"), "拼音扩展 电磁计算→diancijisuan/dcjs", expDC);
        var expHY = Pinyin.Expand("腾讯会议");
        Check(expHY.Contains("hy") && expHY.Contains("huiyi"), "拼音扩展 支持中段（会议→hy/huiyi）", expHY);
        Check(Pinyin.Expand("docker desktop").Length == 0, "拼音扩展 纯英文名不产生拼音串");

        // 搜索层：拼音能搜到中文文件夹名 / 中段
        var uPy = new UsageDb();
        var engPy = new SearchEngine(uPy);
        var eDc = Scanners.Make("电磁计算", @"D:\Desktop\电磁计算", "", EntrySource.Custom, @"D:\Desktop\电磁计算", isFolder: true);
        var eQD = Scanners.Make("启动器", @"E:\code\启动器", "", EntrySource.Custom, @"E:\code\启动器", isFolder: true);
        var eHy = Scanners.Make("腾讯会议", @"C:\x\wemeet.exe", "", EntrySource.StartMenu, @"C:\x\wemeet.exe");
        var eDk = Scanners.Make("Docker Desktop", @"C:\x\docker.exe", "", EntrySource.StartMenu, @"C:\x\docker.exe");
        engPy.SetEntries(new List<Entry> { eDc, eQD, eHy, eDk });
        Check(engPy.Query("dcjs", 5) is { Count: 1 } q1 && ReferenceEquals(q1[0], eDc), "拼音搜索 dcjs→电磁计算");
        Check(engPy.Query("qidongqi", 5) is { Count: 1 } q2 && ReferenceEquals(q2[0], eQD), "全拼搜索 qidongqi→启动器");
        Check(engPy.Query("hy", 5) is { Count: 1 } q3 && ReferenceEquals(q3[0], eHy), "拼音中段 hy→腾讯会议");
        Check(engPy.Query("docker", 5) is { Count: 1 } q4 && ReferenceEquals(q4[0], eDk), "拼音表不影响英文名搜索");

        // 拼音扩展性能：扫描 267 条目时开销要可忽略（留足余量，避免机器惊动误报）
        var swPy = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 200; i++) Pinyin.Expand("腾讯会议启动器电磁计算网易云音乐");
        swPy.Stop();
        Check(swPy.ElapsedMilliseconds < 200, "拼音扩展 200 次调用 < 200ms", $"{swPy.ElapsedMilliseconds}ms");

        // ---- 4. 扫描器：开始菜单 ----
        var sm = Scanners.ScanStartMenu();
        Check(sm.Count > 0, "开始菜单扫描有条目", $"count={sm.Count}");
        Check(sm.All(e => e.Name.Length > 0 && e.LaunchPath.Length > 0), "开始菜单条目字段完整");
        Check(sm.All(e => !e.NameLower.StartsWith("卸载") && !e.NameLower.StartsWith("uninstall")), "开始菜单过滤卸载项");

        // ---- 5. 扫描器：注册表 ----
        var reg = Scanners.ScanRegistry();
        Check(reg.Count > 0, "注册表扫描有条目", $"count={reg.Count}");
        Check(reg.All(e => !e.Name.ToLowerInvariant().Contains("redistributable")), "注册表过滤运行库噪声");
        Check(reg.All(e => File.Exists(e.LaunchPath)), "注册表条目目标存在");

        // DisplayIcon 常见写法 "C:\Program Files\App\app.exe",0：先拆索引再 Trim 引号
        int diIdx = 0;
        string diPath = Scanners.ParseDisplayIcon("\"C:\\Program Files\\App\\app.exe\",0", ref diIdx);
        Check(diPath == @"C:\Program Files\App\app.exe" && diIdx == 0,
            "注册表 DisplayIcon：带引号+索引解析", diPath);
        int diIdx2 = 0;
        string diPath2 = Scanners.ParseDisplayIcon("\"C:\\Program Files\\App\\app.exe\"", ref diIdx2);
        Check(diPath2 == @"C:\Program Files\App\app.exe", "注册表 DisplayIcon：仅带引号解析", diPath2);
        int diIdx3 = 0;
        string diPath3 = Scanners.ParseDisplayIcon(@"C:\App\app.exe,-3", ref diIdx3);
        Check(diPath3 == @"C:\App\app.exe" && diIdx3 == -3, "注册表 DisplayIcon：负索引解析", diPath3);

        // ---- 6. 扫描器：UWP（powershell 可能不可用，容错） ----
        int uwpCount = 0;
        try { uwpCount = Scanners.ScanUwp(true).Count; }
        catch (Exception ex) { Check(false, "UWP 扫描无异常", ex.Message); }
        var (uwpCacheNow, _) = Scanners.ReadUwpCache();
        Check(uwpCount == uwpCacheNow.Count, "UWP 扫描执行且与磁盘缓存一致", $"count={uwpCount} cache={uwpCacheNow.Count}");

        // ---- 6b. UWP JSON 解析容错（BOM / 控制字符 / 孤立代理项）----
        string j1 = "\uFEFF[{\"Name\":\"A\u0001B\",\"AppID\":\"X_1!App\"}]";
        var parsed1 = Scanners.ParseStartAppsJson(j1);
        Check(parsed1 != null && parsed1.Count == 1 && parsed1[0].AppId == "X_1!App",
            "UWP JSON 解析容错（BOM + 控制字符）", parsed1 == null ? "null" : $"count={parsed1.Count}");
        string j2 = "[{\"Name\":\"C\uD800D\",\"AppID\":\"Y_1!App\"}]";
        var parsed2 = Scanners.ParseStartAppsJson(j2);
        Check(parsed2 != null && parsed2.Count == 1 && parsed2[0].AppId == "Y_1!App",
            "UWP JSON 解析容错（孤立代理项）", parsed2 == null ? "null" : $"count={parsed2.Count}");

        // ---- 6c. UWP 缓存能落盘并被复用（修复前因管道编码错误永远写不出缓存）----
        var (cacheItems, cacheTicks) = Scanners.ReadUwpCache();
        Check(cacheTicks > 0, "UWP 缓存已落盘（含扫描时间戳）", $"ticks={cacheTicks} items={cacheItems.Count}");
        if (cacheTicks > 0)
        {
            var cachedEntries = Scanners.ScanUwp(false); // 应直接走磁盘缓存，不再拉 powershell
            Check(cachedEntries.Count == cacheItems.Count, "UWP 缓存复用（不再重复拉 powershell）",
                $"entries={cachedEntries.Count} cache={cacheItems.Count}");
            var freshState = Scanners.ReadUwpCacheState();
            Check(freshState.LastOk && freshState.LastAttemptTicks > 0, "UWP 成功哨兵记录尝试时间",
                $"ok={freshState.LastOk} attempt={freshState.LastAttemptTicks}");
            Check(!Scanners.ShouldRefreshUwp(freshState, DateTime.UtcNow.Ticks, false), "UWP 新鲜缓存不刷新");
            Check(Scanners.ShouldRefreshUwp(freshState,
                    DateTime.UtcNow.Ticks + TimeSpan.FromDays(Scanners.UwpCacheTtlDays + 1).Ticks, false),
                "UWP 过期缓存需要刷新");
            Check(Scanners.ShouldRefreshUwp(freshState, DateTime.UtcNow.Ticks, true), "UWP 强制刷新绕过缓存");
            var freshResult = Scanners.RefreshUwp(false);
            Check(freshResult.Outcome == UwpRefreshOutcome.SkippedFresh && freshResult.Entries.Count == cacheItems.Count,
                "UWP 缓存有效时 RefreshUwp 跳过 powershell", $"outcome={freshResult.Outcome}");
            var loaded = Scanners.LoadUwpCacheEntries();
            Check(loaded.Count == cacheItems.Count, "UWP 只读缓存加载条目", $"loaded={loaded.Count}");
        }
        else
        {
            Check(true, "UWP 缓存复用（本机无法运行 powershell，跳过校验）");
        }

        // ---- 6d. UWP 缓存兼容与失败退避 ----
        long oldNow = DateTime.UtcNow.Ticks;
        try
        {
            File.WriteAllText(Paths.UwpCachePath,
                "[{\"Name\":\"OldApp\",\"AppId\":\"Old_1!App\",\"CachedTicks\":" + oldNow + "}]");
            var oldState = Scanners.ReadUwpCacheState();
            Check(oldState.Items.Count == 1 && oldState.LastOk && oldState.LastAttemptTicks == oldNow &&
                  !Scanners.ShouldRefreshUwp(oldState, oldNow, false),
                "UWP 旧缓存格式兼容（无 LastAttemptTicks/Ok）",
                $"items={oldState.Items.Count} ok={oldState.LastOk} attempt={oldState.LastAttemptTicks}");
        }
        catch (Exception ex) { Check(false, "UWP 旧缓存格式兼容", ex.Message); }

        long failNow = DateTime.UtcNow.Ticks;
        long oldSuccess = failNow - TimeSpan.FromDays(Scanners.UwpCacheTtlDays + 10).Ticks;
        try
        {
            File.WriteAllText(Paths.UwpCachePath,
                "[{\"Name\":\"OldApp\",\"AppId\":\"Old_1!App\",\"CachedTicks\":" + oldSuccess + "}," +
                "{\"Name\":\"\",\"AppId\":\"\",\"CachedTicks\":" + oldSuccess + ",\"LastAttemptTicks\":" + failNow + ",\"Ok\":false}]");
            var failState = Scanners.ReadUwpCacheState();
            Check(!failState.LastOk && failState.LastAttemptTicks == failNow && failState.Items.Count == 1,
                "UWP 失败哨兵读取", $"ok={failState.LastOk} attempt={failState.LastAttemptTicks} items={failState.Items.Count}");
            Check(!Scanners.ShouldRefreshUwp(failState, failNow, false), "UWP 失败退避期内不刷新");
            Check(Scanners.ShouldRefreshUwp(failState,
                    failNow + Scanners.UwpRetryBackoff.Ticks + TimeSpan.FromMinutes(1).Ticks, false),
                "UWP 失败退避期过后重试");
            Check(Scanners.ShouldRefreshUwp(failState, failNow, true), "UWP 强制刷新绕过失败退避");
            var backoff = Scanners.RefreshUwp(false);
            Check(backoff.Outcome == UwpRefreshOutcome.SkippedBackoff && backoff.Entries.Count == 1,
                "UWP 失败退避时 RefreshUwp 不拉 powershell", $"outcome={backoff.Outcome} entries={backoff.Entries.Count}");
        }
        catch (Exception ex) { Check(false, "UWP 失败退避", ex.Message); }

        // ---- 7. 合并去重 ----
        var e1 = Scanners.Make("Chrome", @"C:\x\chrome.exe", "", EntrySource.StartMenu, @"C:\x\chrome.exe");
        var e2 = Scanners.Make("chrome", @"C:\y\chrome2.exe", "", EntrySource.Registry, @"C:\y\chrome2.exe");
        var merged = EntryMerger.Merge(new(), new List<Entry> { e1 }, new List<Entry> { e2 }, new());
        Check(merged.Count == 1 && merged[0].Source == EntrySource.StartMenu, "合并去重且优先级正确");

        // ---- 8. 搜索 ----
        var u = new UsageDb();
        var eng = new SearchEngine(u);
        var a = Scanners.Make("Google Chrome", @"C:\x\chrome.exe", "", EntrySource.StartMenu, @"C:\x\chrome.exe");
        var b = Scanners.Make("Chrome Canary", @"C:\y\canary.exe", "", EntrySource.StartMenu, @"C:\y\canary.exe");
        var c = Scanners.Make("微信", @"C:\z\wechat.exe", "", EntrySource.Custom, @"C:\z\wechat.exe");
        eng.SetEntries(new List<Entry> { a, b, c });

        var r1 = eng.Query("chrome", 10);
        Check(r1.Count == 2 && r1[0] == b && r1[1] == a, "前缀匹配优先于包含匹配", $"r1=[{string.Join(",", r1.Select(e => e.Name))}]");
        var r2 = eng.Query("wx", 10);
        Check(r2.Count == 1 && r2[0] == c, "拼音缩写命中");
        var r3 = eng.Query("zzzz不存在的词", 10);
        Check(r3.Count == 0, "无结果返回空");
        var r4 = eng.Query("", 10);
        Check(r4.Count == 3, "空查询返回全部");
        var r5 = eng.Query("chrome canary", 10);
        Check(r5.Count == 1 && r5[0] == b, "多词 AND 查询");
        // 全角空格（中文输入法下很容易打出来）也必须当分隔符
        var r5b = eng.Query("chrome\u3000canary", 10);
        Check(r5b.Count == 1 && r5b[0] == b, "多词 AND 查询：全角空格分隔");
        var r5c = eng.Query("chrome\tcanary", 10);
        Check(r5c.Count == 1 && r5c[0] == b, "多词 AND 查询：Tab 分隔");

        // 频率加权
        u.Recs[b.UniqueKey] = new UsageRec { Count = 50, LastTicks = DateTime.UtcNow.Ticks };
        var r6 = eng.Query("chrome", 10);
        Check(r6.Count == 2 && r6[0] == b, "使用频率提升排序");

        // 回归：空查询必须「频率优先」而非「最近使用优先」
        // （历史 bug：Count 权重拼进 Ticks 的 long 被淹没，30 天前用过 100 次的会输给今天用过 1 次的）
        var uIdle = new UsageDb();
        var engIdle = new SearchEngine(uIdle);
        var eOld = Scanners.Make("老牌常用", @"C:\x\old.exe", "", EntrySource.StartMenu, @"C:\x\old.exe");
        var eNew = Scanners.Make("新近偶尔", @"C:\y\new.exe", "", EntrySource.StartMenu, @"C:\y\new.exe");
        uIdle.Recs[eOld.UniqueKey] = new UsageRec { Count = 100, LastTicks = DateTime.UtcNow.Ticks - TimeSpan.FromDays(30).Ticks };
        uIdle.Recs[eNew.UniqueKey] = new UsageRec { Count = 1, LastTicks = DateTime.UtcNow.Ticks };
        engIdle.SetEntries(new List<Entry> { eNew, eOld });
        var rIdle = engIdle.Query("", 10);
        Check(rIdle.Count == 2 && rIdle[0] == eOld, "空查询频率优先于最近使用", $"r=[{string.Join(",", rIdle.Select(e => e.Name))}]");

        // ---- 9. 图标提取 ----
        using (var icons = new IconCache())
        {
            string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
            var ne = Scanners.Make("记事本", notepad, "", EntrySource.Custom, notepad);
            IntPtr h = icons.Get(ne);
            Check(h != IntPtr.Zero, "图标提取 notepad.exe");
            IntPtr h2 = icons.Get(ne);
            Check(h2 == h, "图标 LRU 缓存命中");
        }

        // ---- 9b. 图标后台提取（UI 线程不再同步取图标，避免首屏卡顿）----
        using (var icons = new IconCache())
        {
            string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
            var ne = Scanners.Make("记事本", "notepad.exe", "", EntrySource.Custom, notepad);
            Check(!icons.TryGet(ne, out _), "图标缓存初始为空");
            icons.Request(ne);
            bool got = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 5000)
            {
                icons.Pump();
                if (icons.TryGet(ne, out var hi) && hi != IntPtr.Zero) { got = true; break; }
                Thread.Sleep(10);
            }
            Check(got, "图标后台提取后可被 UI 取用");
            icons.Request(ne); // 已在缓存：不应重复排队
            Check(icons.TryGet(ne, out var h3) && h3 != IntPtr.Zero, "图标缓存命中后不再重复提取");
        }

        // ---- 10. 扫描结果完整性 ----
        var full = EntryMerger.Merge(Scanners.ScanCustom(cfg2), sm, reg, new());
        Check(full.Count >= 10, "合并后总条目数量合理", $"count={full.Count}");
        Check(full.All(e => e.HayLower.Length > 0 && e.UniqueKey.Length > 0), "条目检索字段已构建");

        // ---- 11. 文本封送：GetWindowTextW 必须走 Unicode ----
        // 回归防护：漏 CharSet.Unicode 时 "docker" 会被读成 "d"（只能按首字母搜索）
        IntPtr he = Win32.CreateWindowExW(0, "EDIT", "", Win32.WS_POPUP, 0, 0, 200, 40,
            IntPtr.Zero, IntPtr.Zero, Win32.GetModuleHandleW(null), IntPtr.Zero);
        if (he != IntPtr.Zero)
        {
            const string sample = "docker 微信";
            Win32.SetWindowTextW(he, sample);
            var tsb = new StringBuilder(256);
            Win32.GetWindowTextW(he, tsb, 256);
            Check(tsb.ToString() == sample, "GetWindowTextW 多字符不被截断", $"读回“{tsb}”");
            Win32.DestroyWindow(he);
        }
        else Check(false, "创建 EDIT 用于文本封送回归", "CreateWindowExW 失败");

        // ---- 12. 应用图标（内嵌于 exe，资源管理器 / 任务栏 / 托盘共用）----
        string? selfExe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(selfExe))
        {
            uint iconCount = Win32.ExtractIconExW(selfExe, -1, null, null, 0);
            Check(iconCount > 0, "exe 内嵌应用图标可提取", $"图标数={iconCount}");

            // 托盘图标即取自自身 exe（见 Tray.MakeNid），此处确认该链路可用
            var fi = new Win32.SHFILEINFOW();
            IntPtr r = Win32.SHGetFileInfoW(selfExe, 0, ref fi,
                (uint)Marshal.SizeOf<Win32.SHFILEINFOW>(),
                Win32.SHGFI_ICON | Win32.SHGFI_LARGEICON);
            Check(r != IntPtr.Zero && fi.hIcon != IntPtr.Zero, "托盘图标来源可用（SHGetFileInfo 取自身 exe 图标）");
            if (fi.hIcon != IntPtr.Zero) Win32.DestroyIcon(fi.hIcon);
        }
        else Check(false, "获取自身可执行文件路径");

        // ---- 13. 应用图标加载（exe 模块内的 Win32 图标资源）----
        // 单文件发布且开启 PublishReadyToRun 时 SDK 会丢弃图标资源，此断言能第一时间发现
        IntPtr appIcon = AppIcon.Load();
        Check(appIcon != IntPtr.Zero, "应用图标：exe 模块资源可加载");
        if (appIcon != IntPtr.Zero) Win32.DestroyIcon(appIcon);

        // ---- 14. DPI 兼容兜底（Win10 1703 以前无 SetProcessDpiAwarenessContext / 1607 以前无 GetDpiForWindow）----
        try
        {
            Dpi.EnableAwareness();
            Check(true, "DPI 感知设置不抛异常");
        }
        catch (Exception ex) { Check(false, "DPI 感知设置不抛异常", ex.GetType().Name); }

        IntPtr hDpi = Win32.CreateWindowExW(0, "STATIC", "", Win32.WS_POPUP, 0, 0, 10, 10,
            IntPtr.Zero, IntPtr.Zero, Win32.GetModuleHandleW(null), IntPtr.Zero);
        if (hDpi != IntPtr.Zero)
        {
            uint dpi1 = Dpi.ForWindow(hDpi);
            uint dpi2 = Dpi.FromDeviceCaps(hDpi);
            Check(dpi1 >= 48 && dpi1 <= 480, "窗口 DPI 读取合理", $"GetDpiForWindow={dpi1}");
            Check(dpi2 >= 48 && dpi2 <= 480, "DPI 兜底路径（GetDeviceCaps）可用", $"={dpi2}");
            Win32.DestroyWindow(hDpi);
        }
        else Check(false, "创建窗口用于 DPI 自检");

        // ---- 15. 主窗口布局：客户区必须等于 DPI 重算后的尺寸 ----
        // 回归：窗口按 96 DPI 创建后只在 WM_CREATE 重算度量却不 resize，
        // 高 DPI 主屏下底部行/底栏被裁剪（本机 96 DPI 时此断言平凡通过，高 DPI 机器上才有鉴别力）
        using var mwIcons = new IconCache();
        var mw = MainWindow.Create(new AppConfig(), new SearchEngine(new UsageDb()), mwIcons,
            (e, ra) => { }, () => { }, files => { });
        Win32.GetClientRect(mw.Hwnd, out var mrc);
        Check(mrc.Width == mw.LayoutWidth && mrc.Height == mw.LayoutHeight,
            "主窗口客户区与 DPI 布局一致", $"client={mrc.Width}x{mrc.Height} layout={mw.LayoutWidth}x{mw.LayoutHeight}");
        // 回归：Alt+F4 / 系统关闭只能隐藏，不能把常驻启动器整个退掉（否则热键+托盘一起消失）
        Win32.SendMessageW(mw.Hwnd, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        Check(Win32.IsWindow(mw.Hwnd), "主窗口收到 WM_CLOSE 只隐藏、不销毁");
        Check(MainWindow.AnimEase(0f) == 0f && MainWindow.AnimEase(1f) == 1f, "窗口动画缓动端点正确");
        Check(MainWindow.AnimEase(0.5f) > 0.5f, "窗口动画缓动为 ease-out");
        Check(MainWindow.AnimEase(0.25f) < MainWindow.AnimEase(0.75f), "窗口动画缓动单调递增");
        Win32.DestroyWindow(mw.Hwnd);

        // 父目录：根目录下一级要返回 C:\（不是 C:），UNC 共享根没有父目录
        Check(MainWindow.ParentDir(@"C:\foo") == @"C:\", "父目录：根目录下一级返回 C:\\",
            MainWindow.ParentDir(@"C:\foo") ?? "null");
        Check(MainWindow.ParentDir(@"C:\foo\bar") == @"C:\foo", "父目录：普通子目录");
        Check(MainWindow.ParentDir(@"C:\") == null, "父目录：盘符根返回 null");
        Check(MainWindow.ParentDir(@"\\server\share") == null, "父目录：UNC 共享根返回 null");
        Check(MainWindow.ParentDir(@"\\server\share\dir") == @"\\server\share", "父目录：UNC 子目录");
    }
}
