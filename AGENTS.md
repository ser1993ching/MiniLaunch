# AGENTS.md — MiniLaunch 极简启动器

Windows 桌面启动器（对标 uTools，只做「呼出 → 搜索 → 启动」）。**核心非功能需求是常驻内存极小**（隐藏状态 ≤ 60MB，AOT 后 ≤ 30MB），任何改动不得破坏这一点。

## 技术栈与硬性约束（违反即回退）

- C# / .NET 8 / `net8.0-windows`，**纯 Win32 P/Invoke 自绘 UI**。
- 禁止引入：WinForms、WPF、WebView、Electron、System.Drawing、任何 NuGet 包。
- 禁止反射：JSON 必须走源生成（`JsonCtx`）；新增可序列化类型需在 `JsonCtx` 加 `[JsonSerializable]`。
- 所有 Win32 API 用 **W 版本**（中文路径必须可用）。
- 源文件必须 **UTF-8 with BOM**（系统代码页为 GBK 时会乱码；csproj 已设 `CodePage=65001`，BOM 是双保险）。新建/重写任何 `.cs` 都要带 BOM。
- 常驻内存来源：窗口隐藏用 `SW_HIDE`（不销毁）、零定时器、零轮询、图标只保留 LRU 64 项 HICON。

## 常用命令

```bash
# 构建（Debug，JIT；日常调试用这个；在仓库根目录执行）
dotnet build MiniLaunch/MiniLaunch.csproj

# 无头自检（必须全绿，退出码 0）——改代码后必跑
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --selftest
# 报告：会产生 selftest-report.txt（结论同时写 stdout 管道）

# 发布单文件（NativeAOT 原生编译，约 3.8MB；csproj 已设 PublishAot=true）
# 需要 VS Build Tools 的 MSVC 链接器 + Windows SDK（本机已装），CI 的 windows-latest 自带。
# 根目录的 Directory.Build.props 设置了 ArtifactsPath：bin/obj/publish 全部落在
# 仓库内的 artifacts\ 下（artifacts\bin|obj|publish\MiniLaunch\<config>[_<rid>]\）。
# 所以 dotnet publish【不需要 -o】：不带 -o 就写进 artifacts\publish\MiniLaunch\release_win-x64\，
# 仓库外不再产生任何目录。（早先的做法是发到仓库外的 E:\code\_tmp_publish 再拷回来——
# 因为本仓库路径含中文，命令行传相对路径时中文段会被 shell 吞掉；现在根本不用传路径。）
dotnet publish MiniLaunch/MiniLaunch.csproj -c Release -r win-x64 --self-contained
# 交付目录固定为仓库内 publish/win-x64（归档版本另建 publish/win-x64-<版本>）：
cp artifacts/publish/MiniLaunch/release_win-x64/MiniLaunch.exe \
   artifacts/publish/MiniLaunch/release_win-x64/MiniLaunch.pdb \
   "/e/code/启动器/publish/win-x64/"
# 发布后必须核对：./MiniLaunch.exe --selftest 应显示 201 项通过（拿到旧产物会显示 198/186/155/127/70/60/45/38）
```

开发辅助（仅调试用，发布不包含）：

```bash
# 预览模式：显示主窗口且失焦不自动隐藏（配合截图脚本）
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --preview
# 热键录制窗预览
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --hotkey-dialog
# 名称输入窗预览（文件夹快捷入口起名）
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --preview --name-dialog
# 文件夹选择对话框预览（验证 STA 线程方案，见坑 #28）
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --preview --pick-folder
# 预填搜索词（排查搜索/排版问题；建议配合 --preview）
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --preview --query docker

# 截图窗口（PrintWindow 直出 PNG，不依赖窗口是否在最前）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/shot.ps1 -Out C:\temp\shot.png
# 校验列表行图标/文字对齐（读 PNG 像素）
python tools/rows.py C:\temp\shot.png
```

发布时允许的唯一已知告警：`IL2008 System.Diagnostics.FileVersionInfo ... System.SR`（无害）。若新增裁剪告警，必须逐条核对是否因引入反射。
发布走 NativeAOT（`PublishAot=true` 写在 csproj 里）：无需再传 `PublishSingleFile/PublishTrimmed`，也不开 R2R；产物是原生单文件 exe（约 3.8MB），Debug 构建仍是 JIT。

## 发版流程（Releases 页面放 exe，仓库正文不放二进制）

仓库只放源码；**程序本体挂在 Releases 页**（GitHub + Gitee 各一份），历史版本的 Release 永远不删。

```bash
# 0) 版本号：打标签（标签即版本）
git tag -a 1.1 -m "MiniLaunch 1.1：..." && git push origin 1.1 && git push gitee 1.1

# 1) GitHub：推标签后由 Actions 自动发版
#    .github/workflows/release.yml：publish 单文件 → --selftest 全绿才发 → 挂 exe/zip/VERSION.txt
#    手动补传本地构建产物（gh CLI 已登录）：
GH="/c/Users/72641/AppData/Local/Programs/gh-cli/bin/gh.exe"
"$GH" release upload 1.1 publish/win-x64/MiniLaunch.exe --repo ser1993ching/MiniLaunch --clobber

# 2) Gitee：需要私人令牌（https://gitee.com/personal_access_tokens，勾选 projects 权限）
GITEE_TOKEN=<令牌> python tools/gitee_release.py 1.1 "MiniLaunch 1.1" \
    publish/win-x64/MiniLaunch.exe publish/win-x64/MiniLaunch.zip publish/win-x64/VERSION.txt
```

**校验上传完整性不要下载全量**（GitHub Release 附件走 release-assets.githubusercontent.com，
国内被限速到 ~12KB/s，12MB 要十几分钟）：用 API 的 sha256 对比本地文件即可。

```bash
"$GH" api repos/ser1993ching/MiniLaunch/releases/tags/1.1 --jq '.assets[] | "\(.name) \(.digest)"'
sha256sum publish/win-x64/MiniLaunch.exe
```

**CI 坑**：MiniLaunch.exe 是 WinExe（GUI 子系统），PowerShell 直接调用**不会等待**进程结束，
`$LASTEXITCODE` 是 $null → 会被误判成失败。必须用
`Start-Process -Wait -PassThru` 取真实退出码（见 workflow 的 Self-test 步骤）。

## 应用图标

- **图标源在 `newIcon/`**（美术维护）：
  `newIcon/MiniLaunch-icon-final.svg`（1024×1024 母版，内嵌 PNG base64）与
  `newIcon/MiniLaunch-icon-final.ico`（同源多尺寸 ICO，各帧即母版的 LANCZOS 缩放）。
  **改图标 = 换 newIcon 下的源文件 → 重跑脚本**，不要手改 `app.ico`。
- `MiniLaunch/app.ico`（10 个尺寸：16~256，≤128 为 32 位 BMP，256 为 PNG）由 `tools/make_icon.py`
  离线生成：`python tools/make_icon.py` → 重新生成 `MiniLaunch/app.ico` + `tools/icon-preview.png` +
  `tools/icon-sizes.png`（浅底/深底两行，看边缘是否干净）。依赖 Pillow + numpy（仅开发机）。
- **坑：母版是「不透明」的**，底层是一整块方形近黑蓝画布（`#010514`），上面才是圆角深蓝 tile。
  直接缩放会得到**方形黑底**，必须先抠底（脚本已自动做，改脚本时别把这步删了）：
  ①检测 tile 包围盒 + 圆角半径（蓝通道阈值 + 左上角「内缩量 vs 深度」拟合 r）
  → ②圆角矩形算覆盖率 c（4× 超采样）→ ③母版是画在平底色上的
  `观测色 = 底色×(1-c) + tile色×c`，用 c **反解 tile 真色**，否则透明后边缘留一圈黑边
  → ④裁到 tile 边界（满幅方案 B），再放进正方形画布（tile 837×824，竖向居中补透明）。
- 注入方式：csproj 的 `<ApplicationIcon>app.ico</ApplicationIcon>` → csc 以 `/win32icon` 嵌入程序集
  （`RT_GROUP_ICON` 的资源 ID 固定 **32512**）→ SDK 的 `CreateAppHost` 再把它复制进 exe。
- 运行时取图标：`AppIcon.Load()` 用 `LoadImageW(GetModuleHandle(null), 32512, IMAGE_ICON)`；
  托盘用 `Tray`，主窗口用 `WM_SETICON`。
- **坑**：单文件发布 + `PublishReadyToRun=true` 时，SDK 打包器（HostModel.Bundle）会重建宿主 exe
  并**丢弃图标资源**（PE 里只剩 RCDATA/VERSION/MANIFEST）；不开 R2R 则图标正常。
  本项目 R2R 收益很小（常驻进程，热键唤醒不走启动路径），所以发布命令不带 R2R。
  `--selftest` 里有「应用图标：exe 模块资源可加载」断言，发布配置回归时会第一时间报红。
- **坑**：替换 `publish/win-x64/MiniLaunch.exe` 时若启动器正在运行，文件会被占用
  （`Device or resource busy`）→ 先 `Stop-Process MiniLaunch`，替换完再重新启动。

## 目录

```
MiniLaunch/src/
  Program.cs     入口：--selftest 分发、单实例 Mutex + 命名 Event、热键、托盘、消息循环、后台扫描（分两阶段，见「易踩的坑」第 18/19 条；
                 扫描期间的新增/删除请求走 `_scanPending` 记账重扫，见坑 #39）
  Win32.cs       全部 P/Invoke / 结构体 / 常量（新增 API 只加在这里）
  Config.cs      AppConfig / CustomEntry / WebSiteEntry / UsageDb / JsonCtx 源生成 / Paths / ConfigStore 原子写 / HotkeyParser
  Entry.cs       Entry 模型 + EntryMerger（优先级：Custom > Web > StartMenu > Registry > Uwp，按小写名去重）
  Scanners.cs    StartMenuScanner（递归 .lnk/.url）/ RegistryScanner（3 个 Uninstall 键 + 噪声过滤）/ UwpScanner（powershell Get-StartApps → JSON，7 天磁盘缓存）/ ScanWebsites（用户自建网址）
  WebUrl.cs      网址规范化与校验（补 https://、取域名）+ WebSites 增删改（供 UI 与自检共用；**没有关键词属性**）
  Pinyin.cs      拼音搜索：① 手工别名表（wx→微信、jsq→计算器、多音字兜底）② 通用拼音表（GB2312 一级+二级 6763 字）
                 提供 全拼(qidongqi) / 首字母(qdq) / 中段后缀(hy→会议) 三种命中，全部拼进 Entry.HayLower 走 55 分档
  PinyinTable.g.cs  <auto-generated> 由 tools/make_pinyin.py 生成：位图 2613 B + 9bit 稠密索引 7609 B + 音节表 1692 B ≈ 11.9 KB
                 （按 Unicode 位置用 popcount 求 rank 再取 9bit 索引；改表只改脚本再重跑，勿手改）
  Search.cs      分词 AND 匹配（分隔符：半角空格 / Tab / 全角空格）+ 打分（名前缀 100 > 名包含 80+位置 > 路径/别名包含 55；
                 +log2(1+Count)*12；24h 内 +15 / 7 天内 +8；用量读走 UsageDb.TryGet 的锁）
                 空查询（刚呼出）排序键：① 使用次数降序 ② 次数相同时「自定义文件夹快捷入口」优先 ③ 最近使用时间降序 ④ 名称序数
                 （文件夹曾无条件置顶，用户配 4~5 个文件夹时首屏 8 行全被占满、常用程序被挤掉；现降为次级键，自检有两条断言守住）
  IconCache.cs   HICON 提取（SHGetFileInfo / ExtractIconEx）+ LRU(64)，驱逐时 DestroyIcon；提取走后台线程（UI 只读缓存，见「易踩的坑」第 19 条）；
                 提取失败按 10 分钟冷却重试（坑 #44），工作线程自带 STA 初始化
  AppIcon.cs     应用图标加载（exe 模块 RT_GROUP_ICON 32512 → LoadImageW）
  Dpi.cs         DPI 感知设置与 DPI 查询（老系统降级，见「易踩的坑」第 17 条）
  Launcher.cs    ShellExecuteEx 封装（runas / 工作目录 / explorer /select）
  Theme.cs       配色表 + GDI 绘制工具（竖向渐变 / 圆角填充 / 按键帽 / 放大镜 / 地球图标 / DWM 圆角）
                 三个自绘窗口共用的绘制件也在这里：`MakeFont` / `DialogButtonLayout` / `HitDialogButton` / `DrawButton` /
                 `BufferedPaint`（双缓冲）/ `Brush`（按颜色缓存画刷，坑 #45）/
                 `RoundBorderBox`（1px 圆角描边 + 内圈底色）/ `SingleLineField`（输入框 + EDIT 几何，坑 #50）
  TagRow.cs      底部「已添加条目」标签行的共用实现（网站窗 / 文件夹名称窗）：Build 算一次布局，
                 Draw 与 Hit 读同一份结果；命中编号 HitBase(100)+i / DelBase(200)+i（坑 #35/#51）；
                 `Build(..., out hidden)` 回报被截掉的条目数（窗口用「另有 N 个未显示」提示，坑 #52）
  MainWindow.cs  无边框 WS_POPUP + 原生 EDIT 子类化 + 自绘双缓冲列表 + 拖放 + DPI + 右键菜单 + 失焦隐藏；
                 双缓冲 DC/位图按客户区尺寸缓存（尺寸变了才重建），悬停只失效两行；WM_CLOSE 只隐藏（坑 #47）
  AutoStart.cs   开机自启：HKCU Run 项读写（写入后回读校验）+ 启动自愈 + 安装到本地
  HotkeyDialog.cs 热键录制小窗（按下即生效，Esc 取消）
  Tray.cs        托盘菜单（显示主窗口 / 设置热键 / 添加程序 / 添加文件夹 / 添加网站 / 重新扫描 / 开机自启 / 打开配置文件 / 退出）
  FolderPicker.cs shell 选择对话框（现代「资源管理器风格」IFileDialog）：`Pick` 选文件夹（FOS_PICKFOLDERS）、
                 `PickFile` 选文件（托盘「添加程序…」已改用它，坑 #41）；STA 线程见坑 #28、手工 vtable 见坑 #30/#34、
                 泵消息时必须保住 WM_QUIT（坑 #38）
  NameDialog.cs  名称输入小窗（给文件夹快捷入口起名 / 重命名；Enter 确认 · Esc 取消 · 也可点自绘的「取消 / 确定」按钮）；
                 调用方传了文件夹列表时底部加「已添加的文件夹」标签行（与网站窗同一套 TagRow，坑 #51）：
                 **最多 4 行**、窗口高度随之变化（352 / 214），放不下时右上角提示「另有 N 个未显示」（坑 #52）
  WebDialog.cs   网站编辑小窗（名称 / 网址两个输入框 + 底部「已添加的网站」标签行：点标签编辑、点 × 删除；Enter 确认 · Esc 取消 · Tab 切换输入框）
  NativeOut.cs   管道 stdout 输出（WinExe 无控制台）
  SelfTest.cs    --selftest 全部断言
方案.md / 详细计划.md / 审查记录.md   设计依据与已知问题处置（改架构前先读；.gitignore 里仅本地保留，不进仓库）
```

根目录其他文件：`Directory.Build.props`（构建产物统一到仓库内 `artifacts/`）、`README.md`（对外介绍，含下载指引）、`docs/github-about.md`（GitHub 仓库简介文案）、`docs/代码审查报告.md`、`docs/screenshots/`、`LICENSE`（MIT）、`.github/workflows/release.yml`（推标签自动发版 + 跑 `--selftest` 门禁）、`.gitattributes`。

`tools/`：`shot.ps1`（PrintWindow 截图）/ `rows.py`（像素校验行对齐）/ `make_icon.py`（生成 app.ico）/ `make_pinyin.py`（生成拼音表 PinyinTable.g.cs，离线依赖 pypinyin）/ `gitee_release.py`（Gitee 发版）/ `hotkey-check.ps1`（按类名查窗口、读标题，排查热键与窗口状态）/ `push-all.sh`（手动推双远端，未提交改动会先拦下）/ `install-autopush-hook.sh` + `git-hooks/`（post-commit 自动推送钩子）。

`MiniLaunch/app.ico` 为应用图标（生成脚本 `tools/make_icon.py`，见「应用图标」）。

改动完成基线（2026-12-26 实测）：`dotnet build` 0 警告 0 错误，`--selftest` **201 通过 / 0 失败**，退出码 0；
发布版（NativeAOT 原生单文件）同样是 201 项全绿。

## 运行时数据

`%APPDATA%\MiniLaunch\`：`config.json`（热键/自启/自定义条目/网站快捷入口）、`usage.json`（使用次数与时间）、`uwp-cache.json`（UWP 条目 + 一条空名“哨兵”记录最近成功时间 `CachedTicks`、最近尝试时间 `LastAttemptTicks` 与 `Ok`；0 条时也要写，否则每次启动都会重跑 powershell）。缓存 30 天有效；刷新失败后 24 小时内退避，不再每次启动重试；手动“重新扫描”强制刷新。
写入一律走 `ConfigStore.SaveAtomic`（写 `.tmp` 再替换）。改配置格式要兼容旧文件（缺字段用默认值，`LoadConfig` 已有 try-catch 兜底）。

**自定义条目**：`config.json` 的 `Custom[]`，每项含 `Name/Path/Args/WorkDir/RunAs/IsFolder`。
`IsFolder=true` 表示这是「文件夹快捷入口」（回车直接进目录，右键菜单里的「管理员运行」会置灰）。旧文件没这个字段时按 `false` 处理，扫描时再用 `Directory.Exists` 兜底推断（见坑 #29）。
**关键词属性已移除**（`Custom[]` 与 `Websites[]` 都不再有 `Keywords`）：靠名称（+拼音、路径）搜索即可。旧配置里残留的 `"Keywords"` 字段会被 JSON 忽略（不报错、不丢条目），下次保存时自动消失。

**网站快捷入口**：`config.json` 的 `Websites[]`，每项含 `Name/Url`（旧文件没这个字段时按空列表处理）。
网址在保存前用 `WebUrl.Normalize` 补协议头（只写 `www.baidu.com` → `https://www.baidu.com`），扫描时用 `WebUrl.IsValid` 过滤无效地址。
条目在列表里带「网站」标记与地球图标，右键菜单是「打开网页 / 复制网址 / 编辑网站… / 删除网站」（没有「管理员运行」「所在位置」）。
添加/编辑窗口底部是「已添加的网站」标签行：**点标签**=把该网站填进表单继续改（标题变「编辑网站」），**点标签上的 ×**=直接删除。

**默认热键 `Ctrl+Space`**（`HotkeyParser.DefaultHotkey`）。它常被中文输入法占用：
- 注册失败只弹气泡，不崩溃、不自动改配置；
- 托盘菜单「设置热键…」可现场录制（`HotkeyDialog`），成功后立即重注册并写盘，无需重启；
- 录制期间先注销旧热键，避免自己触发自己；关闭录制窗时统一重注册兜底。

## 易踩的坑（已在实现中处理，勿改回去）

1. **失焦隐藏**：只在「前台窗口线程 ≠ 本线程」时隐藏，否则右键菜单/文件对话框会导致误隐藏。
2. **TrackPopupMenu**：菜单前 `SetForegroundWindow`，菜单后 `PostMessage(WM_NULL)`，否则点外部关不掉。
3. **IME**：EDIT 需子类化（comctl32 `SetWindowSubclass`），`VK_PROCESSKEY` 必须直通给输入法。
4. **热键**：`RegisterHotKey` 失败要在托盘气泡提示并允许改 `config.json`；抢前台失败用 `AttachThreadInput` 兜底。
5. **扫描线程**结束要 `PostMessage(WM_APP_SCAN_DONE)` 刷新列表，不能直接碰 UI。
6. **图标提取不在 UI 线程同步做重活**：IconRef 指向网络盘时 WM_PAINT 会卡。（现已在 `IconCache` 内部改为后台线程提取：绘制时 `TryGet` 只读缓存，未命中 `Request` 排队；后台取完回调 `WM_APP_ICON_READY` → UI 线程 `Pump()` 并入 LRU 再重绘。**HICON 的创建/销毁只在 UI 线程做**，避免绘制过程中图标被驱逐销毁。）
7. **UWP**：`LaunchPath=explorer.exe` + `Args=shell:AppsFolder\<AUMID>`；powershell 输出前置 `[Console]::OutputEncoding=[Text.Encoding]::UTF8`。
8. **用量落盘**：每次启动成功立即写 + 进程退出 + `WM_QUERYENDSESSION`。
9. **`WM_CTLCOLOREDIT` 的 wParam 是 HDC、lParam 才是控件句柄**（写反会让 EDIT 变白底）。
10. **`SWP_*` 常量别写错**：`SWP_NOSIZE=0x1`、`SWP_NOZORDER=0x4`（当年写错导致窗口被重设成 0×0）。
11. **占位提示需要 `app.manifest` 里的 comctl32 v6**；没有清单则 `EM_SETCUEBANNER` 静默失效，菜单也是老样式。
12. **`Theme.FillRoundSolid/Gradient` 的参数是圆角半径**（内部 ×2 传给 `CreateRoundRectRgn`）。
13. **搜索框的 EDIT 用「缩进」避开圆角**：EDIT 是方形区域，靠 `SetWindowRgn` 在 PrintWindow 下不可靠，所以横向内缩 14px 落在圆角矩形直边内。
14. **截图验证**：`PrintWindow` 用 flag `2`（PW_RENDERFULLCONTENT）会把遮挡窗口一起拍进来；本仓库用 flag `0` 只渲染自身。`FindWindowW` 在本机某些进程里查不到类名窗口，脚本一律用 `EnumWindows` 按类名找。另外 `PrintWindow` 抓原生 `EDIT` 子控件时偶发空白（同一状态重拍就好），所以截图判读搜索框文字时要多拍几次再下结论。
15. **W 版 API 必须写 `CharSet = CharSet.Unicode`**：漏了它，`StringBuilder` 会按 ANSI/GBK 解码 UTF-16 字节流，`"docker"` 会读成 `"d"`（表现为「只能按首字母搜索」）。新增任何带 `string`/`StringBuilder` 的 `DllImport` 都要检查这一点。
16. **单行 `EDIT` 的文字贴客户区顶部**：`EM_SETRECT(NP)` 只对多行控件生效，要垂直居中只能把控件本身按行高摆好。
    口径已统一到 `Theme.SingleLineField`（名称窗 / 网站窗共用）：控件高度取行高（~22px）、垂直居中；
    另外原生 `EDIT` 是**方角**的，圆角输入框必须由父窗口把「描边 + 内圈底色」都画完（`Theme.RoundBorderBox`），
    EDIT 再内缩 3px 坐在里面——否则它的方角会把四角弧线切掉，视觉上就是四个「缺角」（坑 #50）。
17. **高版本系统 API 必须降级**：`SetProcessDpiAwarenessContext`（Win10 1703+）、`GetDpiForWindow`（Win10 1607+）在老系统上直接 P/Invoke 会抛 `EntryPointNotFoundException` **直接崩**。统一走 `Dpi.EnableAwareness()`（降级到 `SetProcessDPIAware`）与 `Dpi.ForWindow()`（降级到 `GetDeviceCaps(LOGPIXELSX)`）；`DwmSetWindowAttribute`（Win8+）已在 `Theme.ApplyModernFrame` 的 try/catch 里。
18. **子进程管道必须显式指定编码**：`Process.StandardOutput` 默认按「**父进程控制台代码页**」解码（本机 GBK），而 powershell 按 `[Console]::OutputEncoding=UTF8` 输出的是 UTF-8 → 中文乱码；更糟的是 GBK 双字节解码会把 JSON 里的 `"` 吞掉，抛 `JsonException: FoundInvalidCharacter`，**UWP 列表全丢且缓存永远写不出来**（于是每次启动都白跑一次 1.3s 的 powershell）。必须在 `ProcessStartInfo` 里设 `StandardOutputEncoding = Encoding.UTF8`（同理 `StandardErrorEncoding`）。**两条管道都要用 `ReadToEndAsync` 并行读**（只并行 stderr 不够：同步读 stdout 会先无限阻塞，让后面的 `WaitForExit(超时)` 永远轮不到，powershell 挂住时扫描线程永久卡死）；超时判断必须放在同步读之前。
19. **扫描分两阶段，UWP 刷新必须与快速扫描解耦**：`DoScan` 只做自定义/网站/开始菜单/注册表 + 读取 `uwp-cache.json`（约 30ms），**绝不启动 powershell**；UWP 刷新由独立后台线程 `ScheduleUwpRefresh` 执行：开机自启/常驻隐藏启动约 2 秒后直接后台预取（不等首次调出 UI），首次运行/预览模式才等首显后、窗口隐藏后刷新。`uwp-cache.json` 里要有一条**空名哨兵**记录 `CachedTicks`/`LastAttemptTicks`/`Ok`，否则 0 条时会被当成“无缓存”而每次重跑 powershell；失败也写哨兵以退避 24 小时。
20. **开机自启必须“写入后回读校验”**：`Registry.SetValue` 被组策略/安全软件拦截时**不抛异常**，只是不生效——所以写入后必须回读比对，不一致就回滚 UI 状态并提示。菜单勾选状态一律以**注册表**为准（真相源），不是 config.json。
21. **自启目标要用稳定路径**：`Environment.ProcessPath` 拿到的是“当前正在跑的那个 exe”，在 `bin\Debug` 下就是构建目录，下次 `git clean` 就失效了。开关「开机自启」时若当前 exe 在构建目录，程序会**自动**复制到 `%LOCALAPPDATA%\MiniLaunch` 再指向它（不需要单独的菜单项）。
22. **启动时要自愈**：注册表项指向的文件没了（构建目录被清理/搬走/换机）→ 每次启动检查并改写回当前 exe；用户关闭过自启 → 清理注册表残留。`AutoStart.Heal` 的第三个参数是「配置文件**存在**」，而 `firstRun` 是「配置文件**不存在**」，语义相反，传参必须取反。
23. **自启常驻时窗口可能永远不显示**：`FirstShown` 只在 `MainWindow.ShowWin()` 里 set（现在移到 `ShowWindow`/`ForceForeground` 之后），所以 UWP 刷新线程不能无限 `Wait()`——否则 UWP 应用永远搜不到。现在开机自启/常驻隐藏启动走 `startupHidden` 分支：约 2 秒后直接后台预取，不等首显；首次运行/预览模式才走「首显 或 3 秒超时」+ 窗口可见时等 `Hidden`（`HideWin` 里 `NotifyHidden`）最多 15 秒。
24. **高 DPI 首显必须 resize 窗口**：窗口按 96 DPI 尺寸创建，`WM_CREATE` 里重算度量后必须 `SetWindowPos` 撑到新 `_w×_h`（主窗口与热键录制窗都要）——`WM_DPICHANGED` 只在 DPI *变化* 时触发，主屏缩放 ≠100% 时首显不会补，底部行/底栏会被裁剪。自检有「主窗口客户区与 DPI 布局一致」断言。
25. **托盘必须响应 `TaskbarCreated`**：explorer 崩溃/重启后托盘图标全丢，不重建就永久消失。`RegisterWindowMessageW("TaskbarCreated")` 动态注册，主窗口收到后 `Tray.Readd()`。
26. **空查询排序不能把 Count 拼进 Ticks**：`DateTime.Ticks≈6.4e17`，`Count*1e10` 的权重会被完全淹没，退化成「最近使用」排序。必须先比 Count 再比 LastTicks（拼一个 long 会溢出）。自检有「空查询频率优先于最近使用」回归断言。
27. **按键会「响一声」：EDIT 的 `WM_CHAR` 控制字符必须一起吞掉**：`TranslateMessage` 会把 Esc/Enter/Tab 的 `WM_KEYDOWN` 再派生一条 `WM_CHAR`（wParam 就是字符码：27/13/9）投给焦点窗口（搜索框 EDIT）。只拦 `WM_KEYDOWN` 时这条 `WM_CHAR` 会透传给 `DefSubclassProc`，EDIT 对「它自己不用」的控制字符走默认路径 `MessageBeep` → 每按一次 Esc 退出 / Enter 启动 / Tab 都「叮」一声（系统「默认提示音」）。修法见 `MainWindow.IsSilentKeyChar`：27/13/10/9 直接 `return 0`。
   **反向注意**：`0x01(^A)`、`0x03(^C)`、`0x16(^V)`、`0x18(^X)`、`0x1A(^Z)`、`0x08(退格)` 是 EDIT 真正执行的编辑命令，吞了会破坏编辑功能；其中 `^X` 只有**无选区可剪**时才响（属于 EDIT 报「无效操作」），所以按 `EM_GETSEL` 判断选区为空才吞。
   **其他发声点**（一处不改就会漏）：托盘气泡 `Shell_NotifyIcon` 用 `NIIF_INFO` 会播系统「通知」音 → 加 `NIIF_NOSOUND`；`MessageBoxW` 带 `MB_ICON*` 会播对应系统音 → 本项目所有对话框一律只留 `MB_OK`。
   定位手段（可复用）：WASAPI `IAudioMeterInformation.GetPeakValue` 轮询默认渲染设备峰值 + `keybd_event` 注入按键，量出修前 0.6604（51~65 采样）/ 修后 0.0000。注意本机 IME（`OimeTsfNotifyWindow`）会吃掉注入的字母键，验证「打字/剪切」类功能要用 `WM_SETTEXT`+`EM_SETSEL`+剪贴板核对，别依赖注入字母。
28. **shell 对话框必须在 STA 线程上调用**：`SHBrowseForFolderW` / `IFileDialog::Show`（选文件夹）在 **MTA** 线程上调用时，对话框窗口**会被创建但永远不显示**（`WS_VISIBLE` 没置上，句柄存在却看不见），且不报错。.NET 主线程默认是 MTA（`CoInitializeEx(COINIT_APARTMENTTHREADED)` 会返回 `RPC_E_CHANGED_MODE`），所以本项目的「添加文件夹…」必须放到自建的 STA 线程执行（`FolderPicker.Pick`），并在等待期间用 `PeekMessage` 继续泵消息保持 UI 响应。**改任何 shell 对话框调用都要检查这一点。**
29. **文件夹条目标记 `IsFolder` 要向后兼容**：旧 `config.json` 没有这个字段（默认 `false`），所以扫描时还要用 `Directory.Exists(path)` 兜底推断，否则老配置里的目录条目会退化成「启动程序」。自检有「旧配置按目录路径自动识别为文件夹」断言。
30. **现代文件夹对话框（IFileDialog）三个大坑**：
   - **vtable 槽位顺序 ≠ 微软文档顺序**：文档里 IFileDialog 的方法列表是**按字母排的**，而 COM 调用按 vtable 位置。实际顺序（本机逐槽实测）：`3 Show / 4 SetFileTypes / 5 SetFileTypeIndex / 6 GetFileTypeIndex / 7 Advise / 8 Unadvise / 9 SetOptions / 10 GetOptions / 11 SetFolder / 12 SetDefaultFolder / 13 GetFolder / 14 GetCurrentSelection / 15 SetFileName / 16 GetFileName / 17 SetFileNameLabel / 18 SetDefaultExtension / 19 Close / 20 GetResult`。**按文档顺序写会把 `GetResult` 写到槽 19（Close）上 → 选完目录拿不到结果，表现为「选完又弹出旧的小树形窗」**。自检有「IFileDialog 槽位对齐（GetResult 槽位探测）」断言（未显示时槽 20 返回 `E_UNEXPECTED 0x8000FFFF`，错位则返回别的值）。
   - **COM 调用必须走手工 vtable，不能用 ComImport 接口**（坑 #34）：裁剪会让 ComImport 封送失效（见 #34），所以 `FolderPicker` 里的 COM 调用全部用 `GetDelegateForFunctionPointer` 手工取槽。裸指针是**我们**的引用：`CoCreateInstance` / `GetResult`（返回 `IShellItem*`）拿到的指针用完都要自己 `Marshal.Release`。
   - 附：CLSID 用 `DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7`（comdlg32.dll 的「File Open Dialog」）、IID 用 `d57c7288-d4ad-4768-be02-9d969532d960`（IID_IFileOpenDialog）；`FOS_PATHMUSTEXIST` 与 `FOS_PICKFOLDERS` 同时使用会被 shell 判为非法（`SetOptions` 返回 `E_INVALIDARG`），所以只留 `PICKFOLDERS|FORCEFILESYSTEM|FILEMUSTEXIST|NOCHANGEDIR`。
31. **后台线程改共享 List 时 UI 线程可能同时在改它 → 崩进程**：扫描线程 `ScanCustom` 里 `foreach cfg.Custom`，UI 线程（拖放添加 / 添加文件夹 / 重命名 / 删除）会 `Add/RemoveAll` 同一列表，`List<T>` 枚举中变更会抛 `InvalidOperationException`，而后台线程未处理异常 = 整个进程崩溃。`ScanCustom` 已改为快照遍历（`cfg.Custom?.ToArray()`，同时容忍手改 config.json 出现的 `"Custom": null`，`LoadConfig` 会补空列表），扫描线程体另有 catch 兑底。任何后台线程的未处理异常都会崩，不要裸抛。
32. **热键录制窗的 Alt+F4 是关闭手势，不是组合键**：录制是「按下即生效」，Alt+F4 会被当成组合录进去、全局热键被静默改写并落盘。用 `IsCloseGesture(vk, mods)` 过滤后再走录制。顺带：自绘对话框若把 WM_KEYDOWN/WM_SYSKEYDOWN 一律吞掉，Alt+F4 就关不了窗（NameDialog 只拦 Enter/Esc，其余必须落到 DefWindowProc）。
33. **UI 线程落盘必须吞异常**：`SaveConfig/SaveUsage` 的调用点几乎都在 UI 线程（启动条目/拖放/退出），杀软/索引器短暂锁住 json 会抛 IOException，在 WndProc 派发里变成未处理异常直接崩。持久化本来就是尽力而为：`SaveConfig/SaveUsage` 内部 catch 空吞（`SaveAtomic` 保持原样，由调用方各自包 try）。自检有「文件被锁定不崩」断言。
34. **裁剪（PublishTrimmed）会杀死 ComImport 封送**：ILLink 默认把 `BuiltInComInteropSupport` 关到 false → `Marshal.GetObjectForIUnknown` 直接抛 `NotSupported_COM`（被 catch 吞掉后表现为「静默退化」，发布版曾一直回退到旧树形窗，Debug 全绿毫无察觉）；显式强开后，ComImport 接口里**没被调用的方法**又会被裁剪压缩 → vtable 槽位错位，实测 `SetOptions` 直接 AccessViolation。结论：发布配置（单文件+裁剪）里**禁止新增任何 ComImport 接口**，COM 调用一律走手工 vtable（见 `FolderPicker.Vtable<T>`）；改 COM 相关代码必须跑**发布版的** `--selftest`，Debug 版绿不算数。
35. **自绘小窗要主动置顶，且命中编号不能为负**：① 主窗口与对话框都是 `WS_EX_TOPMOST`，只 `ShowWindow(SW_SHOW)` 不保证新窗盖在主窗口之上（实测对话框被主窗口完全挡住，点不到）——创建后补一次 `SetWindowPos(hwnd, HWND_TOPMOST, …, SWP_NOMOVE|SWP_NOSIZE|SWP_SHOWWINDOW)`（`NameDialog` / `WebDialog` 均已加）。② `WebDialog` 里「常用站点」标签的命中编号用 `ChipHitBase(100)+序号`，**不能用负数**：负编号会让 `if (hit >= 0)` 判断失灵（按下状态记不进去 → 点击永远不触发，而按钮编号 0/1 一切正常，最难排查）。
36. **「搜索框 + 回车」的自动化测试会误启动程序**：向 `EDIT` 发 `WM_SETTEXT` + `WM_KEYDOWN(VK_RETURN)` 会真的启动选中的条目（本机曾误启动百度网盘）。测启动链路前先用只含网站条目的查询串（如 `www.baidu`）保证选中项唯一。
37. **自绘「描边圆角」的顺序：先描边、后底色**：`FillRoundSolid` 是**实心填充**，先画底色再画描边圈，描边会把底色整个盖住（表现为标签块变成一整块描边色、文字看不清）。正确顺序：先画**外扩 1px 的圆角矩形**填描边色，再画**内圈**填底色。同理，单行 `EDIT` 为了文字垂直居中会把控件做矮（行高），框内多出来的空隙要用底色补上（否则会露出背景渐变）。
38. **shell 对话框的等待泵绝不能把 `WM_QUIT` 摘掉**：`FolderPicker.RunOnStaThread` 在主线程上用 `PeekMessage` 泵消息等 STA 线程的对话框，必须先用 `PM_NOREMOVE` 看一眼、见到 `WM_QUIT` 就收手（`DispatchMessage(WM_QUIT)` 什么都不做，一旦 `PM_REMOVE` 摘下，退出信号就永久丢失 → 外层 `GetMessageW` 永远阻塞；此时窗口已销毁、托盘已删，但单实例 Mutex 还占着，用户双击 exe 完全没反应，只能去任务管理器杀进程）。
39. **扫描进行中的重扫请求必须记账，不能直接丢弃**：`StartScan` 原来遇到 `_scanning != 0` 就 `return`，而正在跑的扫描用的是开始时的配置快照 —— 结果是「刚加的文件夹要重启才出现」「刚删的条目被旧快照 publish 回去（删了还在）」。现在记 `_scanPending`，`DoScan` 结束后立刻补扫一轮。**任何再次引入「忙则丢请求」的写法都是回归。**
40. **UAC 提权不能在 UI 线程同步调 `ShellExecuteEx`**：`runas` 会阻塞到用户点完 UAC 确认，期间消息循环停摆（热键/托盘全部假死）。`Program.OnLaunch` 对提权条目改走 `ThreadPool`，用量先乐观记一次（避免后台线程碰 `_usage`）。
41. **「添加程序…」也走 `IFileOpenDialog` + STA 线程**：原来用 comdlg32 的 `GetOpenFileNameW`（Win95 风格对话框 + MTA 线程同步调用，与坑 #28 相悖）。现在 `FolderPicker.PickFile` 复用选文件夹那套手工 vtable，只把 `FILEOPENDIALOGOPTIONS` 换成「选文件」；老系统兑底路径改成在同一 STA 线程上调 `GetOpenFileNameW`。
42. **config.json 的条目字段可能为 `null`**：`"Path": null` 时 `c.Path.Equals(...)` 全线 NRE，而这些调用点（拖放去重 / 添加文件夹 / 重命名 / 删除）全在 UI 线程 → 未处理异常直接退进程。已集中在 `ConfigStore.LoadConfig` 里洗净 `Name/Path/Args/WorkDir` 与 `Name/Url`、`Hotkey`；**新增可序列化字段也要在那里补一行**。
43. **`AutoStart.IsBuildOutput` 必须同时认 artifacts 布局**：`Directory.Build.props` 把产物收到 `artifacts\bin\MiniLaunch\debug\`（小写 debug + 多一层项目名），老的 `\\bin\\Debug\\` 模式匹配不到 —— 后果是勾「开机自启」会直接把构建目录里的临时 exe 写进 Run 项，重启后不自启、`Heal` 也判定为「稳定路径」不修。自检有两条断言守住（老布局 + artifacts 布局）。
44. **用量表要并发锁 + 定期裁剪 + 改名迁移**：`UsageDb.Recs` 会被 UI 线程（启动条目）与扫描线程（扫完裁剪）同时碰，`Dictionary` 并发读写会毁掉内部结构 → 统一走 `UsageDb.Bump/TryGet/Move/PruneTo/Clone`（内部 `Lock`）。裁剪只在**完整扫描结束后**做（第一阶段还没 UWP 条目，早裁会清空 UWP 用量），并且只删「已不在条目里 **且** 30 天没用过」的记录（防一次扫挂就把历史抹干）；自定义条目改名时把旧键的用量搬到新键（否则「常用」排序立刻跌到谷底）。
45. **图标提取失败要冷却重试，工作线程要初始化 COM**：失败永久拉黑的话，程序稍后装好/网络盘恢复也不会再取图标（要重启）。现在按 10 分钟冷却重试（上限 256 条）。另：工作线程调 `SHGetFileInfo` 前先 `CoInitializeEx(APARTMENTTHREADED)`，否则部分 shell 扩展静默失败、图标退化成默认图标。
46. **绘制路径不要每次 `CreateSolidBrush`/`DeleteObject`**：每帧的 `HLine`/地球图标/按钮描边原来都现建现删，属于白送的 GDI 句柄开销。颜色是固定的一小撮 → 走 `Theme.Brush(color)` 缓存（故意不释放，进程退出由系统回收）。同理三个自绘窗口的双缓冲统一用 `Theme.BufferedPaint`（内建 try/finally，绘制中途抛异常也不会漏 DC/位图）。
47. **常驻启动器的主窗口 `WM_CLOSE` 只能隐藏**：不拦的话 Alt+F4 走 `DefWindowProc` → `DestroyWindow` → `PostQuitMessage`，整个进程退出，热键和托盘一起消失，用户会以为程序「自己没了」。退出只走托盘菜单。
48. **开机自启诊断报告必须晚于热键注册**：报告里含「热键 → 已注册/注册失败」与「UWP 扫描是否完成」，以前在 `HealAutoStart`（热键注册之前）里写，两个字段永远是 false → 报告一直误报「★ 热键注册失败」。现在改为 `WriteAutoStartReport()`（热键注册后一次、UWP 扫完再一次，后台线程低优先级写）。
49. **开始菜单递归要挡重解析点 + 深度上限**：目录联接/符号链接指回自身就是无限递归，而 `StackOverflowException` 在 .NET 里**无法捕获**，直接崩进程。`Scanners.CollectFiles` 现在跳过 `FileAttributes.ReparsePoint` 且深度上限 8。
53. **窗口显示动画用 `WS_EX_LAYERED` + 临时 `SetTimer`**：主窗口创建时带 `WS_EX_LAYERED`，`OnCreate` 必须 `SetLayeredWindowAttributes(alpha=255)`，否则分层窗口默认不可见；`ShowWin` 首次显示时只做约 140ms 的淡入（ease-out 透明度，窗口位置一步到位、**不做位移**），`PreviewMode`/系统关闭动画时跳过。动画只在显示期间存在临时 timer，结束、隐藏、`WM_DESTROY`、`WM_DPICHANGED` 都要 `KillTimer` 并恢复 alpha=255；`PrintWindow` 截图已验证可用。

## 运行环境兼容性

- **不依赖 .NET 环境**：发布用 `--self-contained`，运行时打包进 exe（单文件约 12MB）；单文件不解压到磁盘（原生库直接内存映射）。
- **Win10 1607+ / Win11**：支持（.NET 8 官方最低 Win10 1607；本程序实际最低 Win10 1607，DPI 已降级兼容）。Win10 1703+ 走 Per-Monitor V2。
- **Win7 / 8.1**：不支持。.NET 8 运行时本身就不支持（Win7 最后能跑的是 .NET 5/6，且已 EOL）；要适配需改目标框架到 net48，而 JSON 源生成依赖 `System.Text.Json`（net48 必须引 NuGet 包，与「禁止任何 NuGet 包」矛盾），成本过高，不建议。
- **其他架构**：本机已装 `win-x86` / `win-arm64` apphost 包，加 `-r win-x86` 等即可发布对应版本。

## UI 结构（MainWindow）

所有尺寸以 96 DPI 为基准，经 `_scale` 缩放（`RecalcMetrics`），DPI 变化时重建字体并 `LayoutEdit`。

```
_pad           16   窗口外边距
_searchTop/_searchH   搜索区（EDIT 胶囊/圆角框，左侧放大镜在框外）
_dividerY      搜索区下方 1px 分隔线
_listTop       列表起点，8 行 × _rowH(54)
_footerY/_footerH   底部快捷键栏（38）
```

绘制顺序（`OnPaint` → 双缓冲 `CreateCompatibleDC` → `DrawAll`）：
1. `Theme.GradientV` 整窗竖向渐变（#33353F → #1C1D22）
2. `DrawSearchBand`：放大镜 + 1px 描边圆角框（EDIT 自己填底色，父窗口只画边框）
3. `DrawResults`：圆角选中（渐变）/悬停底 + 图标 + 两行文本（标题 16 半粗、路径 12 灰）+ 右侧细滚动条
4. `DrawFooter`：按键帽（↑↓ / Enter / Esc）+ 右侧当前热键

窗口颜色一律走 `Theme.*`；字体懒创建、`WM_DESTROY`/`WM_DPICHANGED` 释放；新增 GDI 对象必须成对 Delete。

## 工作方式约定

- 先读 `方案.md` / `详细计划.md` / `审查记录.md` 再动结构性代码；功能裁剪清单在 `方案.md` 第八节（插件/剪贴板/截图/同步等**明确不做**）。
- 改动完成的标准：`dotnet build` 0 警告 0 错误 + `--selftest` 全绿（当前基线 201 项通过）。新增能力时同步加断言到 `SelfTest.cs`。
- 提交后会自动推送到 GitHub 和 Gitee（全局 git hook，见 `tools/install-autopush-hook.sh`）：
  每次 `git commit` 触发 `post-commit` → 逐个检查 **github.com / gitee.com** 的远端，
  先判断平台上**是否已创建对应仓库**（GitHub 走 `api.github.com`，Gitee 走 `gitee.com/api/v5`），
  存在才推，不存在则跳过（不报错）；名为 `upstream` 的远端不自动推（那是别人的仓库）。
  两个远端均使用 **SSH**（免密，不依赖凭据管理器）：
  `origin = git@github.com:ser1993ching/MiniLaunch.git`，
  `gitee = git@gitee.com:yangwei01/mini-launch.git`。
  单次关闭：`ML_NO_AUTOPUSH=1 git commit ...`；单仓库关闭：`git config autoPush.enabled false`；
  演练不真推：`ML_AUTOPUSH_DRYRUN=1 git commit ...`。
- 注释与 UI 文案用中文，风格与现有文件一致（`file-scoped namespace`、`static` 工具类、紧凑写法）。
- 本地 git 仓库已初始化（分支 `master`）；提交前先跑构建与自检，提交信息用中文简述「做了什么 + 为什么」。
- 本机 bash 输出可能被 rtk 钩子压缩（行被折叠成裸花括号），需要看完整源码请用 read 工具而非 cat/head。
- 界面改动必须截图核验，不要只凭想象：跑 `--preview` 后用 `tools/shot.ps1` 出图，再人工/视觉模型检查像素对齐（`tools/rows.py` 可验证列表行基线）。
50. **圆角输入框 = 父窗口画两层 + EDIT 内缩，缺一不可**：`EDIT` 是原生方角子窗口，还会自己填底色。只画「实心圆角矩形」让它盖内部，或只画外圈描边，它的方角都会把圆角弧线切掉 → 四个「缺角」（名称窗 / 网站窗曾经都是这样，HEAD 版本同样有此问题，属历史缺陷）。正确姿势：`Theme.RoundBorderBox`（外圈 `SurfaceBorder` + 内圈 `Surface`）+ `Theme.SingleLineField` 算出内缩 3px 的 EDIT 矩形，绘制与 `LayoutEdit`/`PlaceEdit` **必须共用同一个几何函数**，否则缩放/DPI 变化后两边会各算一套、又错位。自检有 4 个缩放档位的「EDIT 内缩且垂直居中」断言。
51. **底部标签行只能有一套实现**：网站窗与文件夹名称窗的标签（点标签=切到该条、点 ×=删除）现在共用 `TagRow`
    （`Build` 算布局、`Draw` 画、`Hit` 命中），两个窗只负责「把列表转成 (Name, Key)」。以前各写一套时，
    两个窗的坐标算法会各自漂移（DPI 缩放后尤其明显），出现「看得到点不到」。新增类似交互请直接复用
    `TagRow`，不要再抄一遍；窗口高度要跟着有没有标签行走（`NameDialog.HeightFor(withTags, scale)`）。
52. **标签行截断必须告诉用户，行数上限按窗口文案定**：网站窗 2 行够用，文件夹名称窗放 **4 行**
    （`NameDialog` 内 `TagMaxRows = 4`，窗口高度 352；无标签行时仍 214）。`TagRow.Build(..., out hidden)`
    会返回放不下的条目数，`TagRow.Draw` 在标题行右侧画「另有 N 个未显示」—— 以前直接 break，
    用户会以为「刚添加的文件夹丢了」。调节行数时记得同步 `HeightFor`、`ErrorY` 与自检里的
    「标签行不压按钮」断言（`140 + 32*rows <= btnY - 8`）。
