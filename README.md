<div align="center">

<img src="tools/icon-preview.png" width="96" alt="MiniLaunch icon" />

# MiniLaunch 极简启动器

### Minimal Windows Launcher · 呼出 → 搜索 → 启动 / Invoke → Search → Launch

**一个把「程序启动」压缩到两次按键的 Windows 桌面启动器。**
**A Windows launcher that compresses "launching an app" into two keystrokes.**

纯 Win32 原生自绘 UI · 零 NuGet 依赖 · 零反射 · **空闲 CPU 占用 0%**
Native Win32 self-drawn UI · Zero NuGet packages · Zero reflection · **0% CPU while idle**

<p align="center">
  <img src="https://img.shields.io/badge/idle_CPU-0.000%25-brightgreen" alt="0.000% idle CPU" />
  <img src="https://img.shields.io/badge/memory-13.9MB-brightgreen" alt="13.9 MB private memory" />
  <img src="https://img.shields.io/badge/NuGet_deps-0-brightgreen" alt="Zero NuGet dependencies" />
  <img src="https://img.shields.io/badge/reflection-none-brightgreen" alt="Zero reflection" />
  <img src="https://img.shields.io/badge/exe-3.8MB-blue" alt="3.8 MB NativeAOT executable" />
  <img src="https://img.shields.io/badge/UI-pure_Win32_P%2FInvoke-0078D4" alt="Pure Win32 P/Invoke" />
  <img src="https://img.shields.io/badge/platform-Windows_10%2B-0078D4" alt="Windows 10+" />
  <img src="https://img.shields.io/badge/language-C%23-239120" alt="C#" />
</p>

[低内存](#-低内存--低资源占用--low-memory--low-resource-footprint) · [功能特性](#-功能特性--features) · [界面截图](#-界面截图--screenshots) · [快速开始](#-快速开始--getting-started) · [技术细节](#-技术细节--technical-notes) · [English](#english-readme)

</div>

---

## 🧠 低内存 · 低资源占用 / Low Memory · Low Resource Footprint

<div align="center">

### 空闲时 **0.000% CPU** · 私有内存 **15 MB** · 内存零增长
### **0.000% CPU** while idle · **15 MB** private memory · Zero growth over time

</div>

**常驻内存占用低、消耗资源少**是 MiniLaunch 的第一设计目标，而不是事后优化。
**Minimal resident memory and resource consumption** is the *first* design goal of MiniLaunch, not a later optimization.

下表为**实测数据**（Windows 10/11，Release NativeAOT 原生单文件版，`--preview` 模式运行 12 秒后采样 10 秒）：
The table below shows **measured numbers** (Windows 10/11, Release NativeAOT build, sampled for 10 s after a 12 s warm-up in `--preview` mode):

| 指标 | Metric | 实测 | Measured |
| --- | --- | --- | --- |
| **空闲 CPU 占用** | **Idle CPU usage** | **0.0 ms / 10 s（0.000% 单核）** | **0.0 ms per 10 s (0.000% of one core)** |
| **私有内存（常驻）** | **Private memory (resident)** | **13.9 MB** | **13.9 MB** |
| 工作集（含共享运行时页） | Working set (incl. shared runtime pages) | 43 MB，10 秒内**零增长** | 43 MB, **zero growth** over 10 s |
| 线程数 | Threads | 16 | 16 |
| 句柄数 | Handles | 375 | 375 |
| 可执行文件体积 | Executable size | **3.8 MB**（NativeAOT 原生单文件） | **3.8 MB** (NativeAOT native single file) |
| 无 UI 纯逻辑进程 | Headless process (self-test) | **1.3 MB** 工作集 | **1.3 MB** working set |

#### 是怎么做到的 / How it stays small

| 手段 | Technique | 效果 |
| --- | --- | --- |
| **零定时器、零轮询** | No timers, no polling | 整个进程不注册任何 `SetTimer`、不用 `Thread.Sleep` 循环、不做后台刷新。**空闲时 CPU 时间增量为 0**，不是「很低」，是零 |
| **窗口隐藏用 `SW_HIDE`** | Hidden with `SW_HIDE`, never destroyed | 呼出/隐藏不销毁窗口、不重建字体与 GDI 对象，避免反复申请与释放系统资源 |
| **图标 LRU 硬上限 64** | Icon cache capped at 64 HICONs | 图标数量再多，常驻 GDI 对象也只有 64 个；驱逐时立即 `DestroyIcon`，不泄漏句柄 |
| **纯原生 Win32 UI** | Native Win32 UI only | 没有 WebView / Electron 的多进程渲染器（一个 Electron 应用光渲染进程就上百 MB），也没有 WinForms/WPF 的控件与样式对象开销 |
| **源生成 JSON + NativeAOT** | Source-generated JSON + NativeAOT | 无反射、无 JIT、无元数据膨胀；发布为原生单文件 exe（约 3.8 MB），运行时不需要加载整棵类型图 |
| **扫描分两阶段** | Two-phase scanning | UWP 扫描（要拉 powershell）推迟到窗口首次显示之后，**开机自启常驻时完全不消耗启动资源** |

> **对比参照**：一个基于 Electron 的启动器常驻内存普遍在 150–300 MB 量级；MiniLaunch 的私有内存约为其 **1/10 ~ 1/20**，且空闲 CPU 为 0。
> **For reference**: an Electron-based launcher typically sits at 150–300 MB resident. MiniLaunch uses roughly **1/10 – 1/20** of that, with zero idle CPU.

---

## 📖 项目简介 / About

<div align="center">

| 中文 | English |
| --- | --- |
| **MiniLaunch** 是一个对标 uTools 的 Windows 桌面启动器，但只保留最核心的一条链路：**呼出 → 搜索 → 启动**。 | **MiniLaunch** is a Windows desktop launcher in the spirit of uTools, stripped down to one single flow: **invoke → search → launch**. |
| **常驻内存占用低、消耗资源少**：实测**空闲 CPU 0.000%**（10 秒内 0.0 ms）、**私有内存 13.9 MB**、句柄 375、线程 16，且**内存零增长**。 | **Minimal resident memory and resource consumption**: measured **0.000% CPU while idle** (0.0 ms over 10 s), **13.9 MB private memory**, 375 handles, 16 threads, and **zero memory growth**. |
| 全部界面用 **Win32 P/Invoke 自绘**：没有 WinForms、没有 WPF、没有 WebView、没有 Electron，也**不引用任何 NuGet 包**。 | The entire UI is **hand-drawn with raw Win32 P/Invoke**: no WinForms, no WPF, no WebView, no Electron, and **no NuGet packages at all**. |
| JSON 序列化走 **`System.Text.Json` 源生成**，全程无反射，因此可以用 **NativeAOT** 直接编译成原生 exe。 | JSON serialization uses **`System.Text.Json` source generation** — zero reflection, so it compiles cleanly with **NativeAOT** into a native executable. |
| 窗口隐藏使用 `SW_HIDE`（不销毁）、**零定时器、零轮询**，图标只保留 LRU 64 项 HICON，因此**长期挂机也不涨内存、不吃 CPU**。 | The window is hidden with `SW_HIDE` (never destroyed), there are **no timers and no polling**, and only 64 HICONs are kept in an LRU cache — so it can sit in the tray for days without growing or burning CPU. |
| 一次按键呼出（默认 `Ctrl+Space`），输入即筛，方向键选，`Enter` 启动。 | One keystroke to summon (default `Ctrl+Space`), type to filter, arrow keys to select, `Enter` to launch. |

</div>

---

## ✨ 功能特性 / Features

<div align="center">

| 功能 | Feature | 说明 |
| --- | --- | --- |
| **全局热键呼出** | Global hotkey | 默认 `Ctrl+Space`，可从托盘菜单现场录制修改，注册失败时气泡提示并保留旧配置 |
| **模糊搜索** | Fuzzy search | 空格分词 **AND** 匹配；打分顺序：名称前缀 > 名称包含 > 别名/路径，再叠加使用频率权重 |
| **拼音搜索** | Pinyin search | 内置 GB2312 全字集（6763 字）拼音表：全拼 `qidongqi`、首字母 `qdq`、中段 `hy` 都能搜到中文名；另有一张常见软件别名表（`wx`→微信）。零 NuGet、零外部依赖 |
| **四路来源聚合** | Multi-source aggregation | 自定义条目 > 开始菜单 > 注册表卸载项 > UWP 商店应用，按小写名称去重合并 |
| **图标缓存** | Icon cache | 图标在**后台线程**提取，UI 绘制只读缓存；LRU 保留 64 项 HICON，驱逐时销毁 |
| **拖放添加** | Drag & drop | 把 exe / 快捷方式拖进窗口，立即添加为自定义条目并持久化 |
| **文件夹快速启动** | Folder shortcuts | 托盘菜单「添加文件夹…」选目录并起名，回车直接进目录；使用次数相同时，文件夹快捷入口优先显示 |
| **网站快速访问** | Website shortcuts | 托盘菜单「添加网站…」自定义常用网址（名称 + 网址，回车用默认浏览器打开）；窗口底部以 tag 形式列出已添加的网站（点标签编辑，点 × 删除）；支持名称 / 拼音 / 域名搜索 |
| **使用频率排序** | Usage-based ranking | 最近 24 小时用过的条目额外加权，常用程序自然浮到前面 |
| **托盘菜单** | Tray menu | 设置热键 / 添加程序 / 重新扫描 / 开机自启 / 退出 |
| **开机自启** | Auto-start | 可选开机常驻；启动时分两阶段扫描，开机不占启动资源 |
| **数据本地化** | Fully local | 配置与统计只落在 `%APPDATA%\MiniLaunch\`，不上传任何数据 |

</div>

### 搜索是怎么打分的 / How ranking works

| 命中位置 | Match | 基础分 |
| --- | --- | --- |
| 名称前缀 | Name prefix | `100` |
| 名称包含 | Name contains | `80 - min(位置, 20)` |
| 别名 / 路径 / 其他字段 | Alias / path / others | `55` |
| 历史使用次数 | Usage count | `+ log2(1+次数) × 12`（上限 30） |
| 24 小时内用过 | Used within 24h | `+15`（7 天内 `+8`） |

> 多个关键词之间为 **AND** 关系，得分相加后降序排列；得分相同时按名称字典序，保证结果稳定可预期。
> Multiple keywords are combined with **AND**; scores are summed and sorted descending, with a stable name-ordinal tie-break.

---

## 📸 界面截图 / Screenshots

> 以下均为**真实运行截图**（Windows 10/11，100% 缩放）。 / All screenshots below are taken from the real running app.

### 1. 主界面 · Main window

呼出后的完整列表：搜索框 + 图标/标题/路径三段式结果行 + 底部快捷键栏。
The full list after invoking: search box, three-part result rows (icon / title / path) and a shortcut hint bar at the bottom.

<p align="center">
  <img src="docs/screenshots/main-empty.png" width="520" alt="Main window" />
</p>

### 2. 搜索 · Search

输入「微信」即时筛选，命中项高亮显示。
Type "微信" to filter instantly; the matched row is highlighted.

<p align="center">
  <img src="docs/screenshots/main-search.png" width="520" alt="Search" />
</p>

### 3. 拼音搜索 · Pinyin search

中文名支持三种输入：全拼 `qidongqi`、首字母 `qdq`、中段 `hy`（腾讯会议）；常见软件另有别名 `wx`→微信。
Chinese names match by full pinyin (`qidongqi`), initials (`qdq`) or any middle segment (`hy` → 腾讯会议); popular apps also have aliases like `wx` → 微信.

拼音表覆盖 GB2312 一级 + 二级共 6763 字，由 `tools/make_pinyin.py` 离线生成（运行时零依赖、零 NuGet）：
The table covers all 6763 GB2312 characters and is generated offline by `tools/make_pinyin.py` (no runtime dependency, no NuGet):

```bash
python tools/make_pinyin.py    # → MiniLaunch/src/PinyinTable.g.cs（位图 2613 B + 9bit 索引 7609 B + 音节表 1692 B ≈ 11.9 KB）
```

应用图标同样离线生成（母版在 `newIcon/`，脚本会**自动抠掉母版的方形底色**，输出真·透明圆角）：

```bash
python tools/make_icon.py    # → MiniLaunch/app.ico（16~256，≤128 为 32 位 BMP、256 为 PNG）
                           #   + tools/icon-preview.png + tools/icon-sizes.png
```

换图标只需替换 `newIcon/` 下的母版（`MiniLaunch-icon-final.svg` / `.ico`）并重跑上面的命令，**不要手改 `app.ico`**。
The app icon is generated offline as well: the 1024 master lives in `newIcon/`, and the script strips the master's opaque square backdrop so the corners are truly transparent.

<p align="center">
  <img src="docs/screenshots/main-pinyin.png" width="520" alt="Pinyin search" />
</p>

### 4. 热键设置 · Hotkey recorder

从托盘菜单打开，按下即生效，`Esc` 取消，无需重启。
Opened from the tray menu; the new combo applies immediately, `Esc` cancels.

<p align="center">
  <img src="docs/screenshots/hotkey-dialog.png" width="360" alt="Hotkey dialog" />
</p>

### 5. 网站快速访问 · Website shortcuts

上：搜索 `baidu` 命中自建网站条目（地球图标 + 「网站」标记），回车用默认浏览器打开。
Top: searching `baidu` hits your own website entry (globe icon + "网站" tag); `Enter` opens it in the default browser.
下：托盘菜单「添加网站…」的编辑窗（名称 + 网址，底部是已添加网站的 tag 列表：点标签编辑，点 × 删除）。
Bottom: the *Add website…* dialog — name + URL, with the already-added websites as tags at the bottom (click a tag to edit it, click × to delete it).

<p align="center">
  <img src="docs/screenshots/main-web.png" width="520" alt="Website entry in the result list" />
  <img src="docs/screenshots/web-dialog.png" width="380" alt="Website dialog" />
</p>

---

## 📥 下载 / Download

程序本体挂在**Releases 页面**上（不在仓库正文里，仓库只放源码）：

| 平台 | Releases 页面 | 附件 | 国内速度 |
| --- | --- | --- | --- |
| GitHub | [ser1993ching/MiniLaunch/releases](https://github.com/ser1993ching/MiniLaunch/releases) | `MiniLaunch.exe`（单文件免安装，双击即用）<br>`MiniLaunch-<版本>-win-x64.zip` | 慢（Release 附件被限速 ~12KB/s） |
| Gitee | [yangwei01/mini-launch/releases](https://gitee.com/yangwei01/mini-launch/releases) | 同上两个附件 | **快（实测 3.8MB 约 2 秒），国内首选** |

| 版本 | 说明 |
| --- | --- |
| **1.8（当前）** | 改用 **NativeAOT** 发布：原生编译单文件，exe **3.8 MB**（原 12.1 MB），空闲私有内存 13.9 MB；无 JIT、无需安装 .NET 运行时；自检 155 项 |
| 1.7（历史版本） | 新版应用图标：深蓝圆角底 + 冰白放大镜 + 青色右箭头（真·透明圆角，自动抠掉母版的方形底色）；图标源独立到 `newIcon/`；自检 155 项 |
| 1.6（历史版本） | 第二轮全面审查修复（扫描/退出/配置/自启）+ 输入框缺角修复 + 文件夹标签行；自检 155 项 |
| 1.5（历史版本） | 新增网站快速访问等；自检 127 项 |
| 1.4（历史版本） | 拼音搜索（全字集）；自检 96 项 |
| 1.3 / 1.2 / 1.1 / 1.0（历史版本） | 呼出排序、文件夹快速启动、首个公开版本 —— **旧版本不会被删除**，始终可在 Releases 页面翻到 |

> 每次推送版本标签（`git push origin 1.8`）都会由 GitHub Actions 自动构建、自检并把
> `MiniLaunch.exe` 挂到该标签的 Release 上，无需手工上传。
> Windows 运行时会弹出「已保护你的电脑」蓝色窗口 —— 点 **更多信息 → 仍要运行** 即可。

---

## 🚀 快速开始 / Getting Started

### 系统要求 / Requirements

| | |
| --- | --- |
| 操作系统 / OS | Windows 10 1607+ / Windows 11（**不支持** Win7 / 8.1，.NET 8 运行时本身不支持） |
| 运行时 / Runtime | **无需安装 .NET** — NativeAOT 原生编译，运行时已直接编进 exe |
| 磁盘 / Disk | 单文件约 **3.8 MB**（NativeAOT 原生单文件） |

### 构建 / Build

```bash
cd MiniLaunch
dotnet build
```

日常调试用 Debug（JIT）即可。

### 自检 / Self-test

```bash
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --selftest
```

必须**全绿**（当前基线 **155 项通过**），退出码为 `0`。每次改动后请务必执行。
Must be **all green** (current baseline: **155 assertions passed**) with exit code `0`. Run it after every change.

```
===== 自检结果: 通过 155 / 失败 0，耗时 1636ms =====
当前进程工作集: 1.3 MB
```

### 发布单文件 / Publish a single file

> 根目录 `Directory.Build.props` 把 bin/obj/publish 统一收进仓库内的 `artifacts/`，所以**不需要 `-o`**，也**不会往仓库外写任何东西**。
> The root `Directory.Build.props` redirects bin/obj/publish into the in-repo `artifacts/` folder, so **no `-o` is needed** and nothing is written outside the repository.

```bash
# 输出：artifacts/publish/MiniLaunch/release_win-x64/（NativeAOT 原生单文件，约 3.8 MB）
# csproj 已设 PublishAot=true；需要 MSVC 链接器（VS Build Tools）+ Windows SDK
dotnet publish MiniLaunch/MiniLaunch.csproj -c Release -r win-x64 --self-contained

cp artifacts/publish/MiniLaunch/release_win-x64/MiniLaunch.exe \
   artifacts/publish/MiniLaunch/release_win-x64/MiniLaunch.pdb \
   "/e/code/启动器/publish/win-x64/"
```

发布后核对：运行 `./MiniLaunch.exe --selftest`，应显示 **155 项通过**（拿到旧产物会显示 127/96/70/60）。

> `dotnet build` 仍是常规 JIT 构建（调试用），只有 `dotnet publish` 走 NativeAOT；发布产物是原生 exe，不依赖 JIT/运行时安装。

---

## 🔧 技术细节 / Technical Notes

| 约束 | Constraint | 说明 |
| --- | --- | --- |
| 常驻内存 | Tiny footprint | **空闲 CPU 0.000%（实测 10 秒 0.0 ms）· 私有内存 13.9 MB · 句柄 375 · 线程 16 · 内存零增长**；窗口隐藏用 `SW_HIDE` 不销毁，零定时器、零轮询，图标 LRU 上限 64 项 |
| 纯 Win32 | No UI framework | 所有控件都是原生窗口（`EDIT` 子控件经 `SetWindowSubclass` 子类化），列表用 GDI 双缓冲自绘；无 WebView/Electron 渲染进程 |
| 零 NuGet | No NuGet packages | 只依赖 .NET 8 BCL；JSON 用源生成上下文 `JsonCtx` |
| 零反射 | No reflection | 所有可序列化类型都在 `JsonCtx` 中登记 `[JsonSerializable]`，保证裁剪/NativeAOT 安全 |
| W 版 API | Unicode-only P/Invoke | 所有带 `string`/`StringBuilder` 的 `DllImport` 均声明 `CharSet = CharSet.Unicode`，保证中文路径可用 |
| UTF-8 BOM | BOM-encoded sources | 源文件一律 UTF-8 with BOM（系统代码页为 GBK 时会乱码），csproj 另设 `CodePage=65001` |
| 低版本降级 | Graceful degradation | `SetProcessDpiAwarenessContext`、`GetDpiForWindow` 等高版本 API 统一降级到 `SetProcessDPIAware` / `GetDeviceCaps`，老系统不会崩 |
| 常驻内存 | Tiny footprint | 窗口隐藏用 `SW_HIDE` 不销毁；零定时器、零轮询；图标 LRU 64 项；后台线程用完即退 |
| 两阶段扫描 | Two-phase scanning | 开始菜单/注册表（约 30 ms）先发布；UWP 需拉 powershell（约 1.3 s），等窗口首次显示后再执行 |
| 图标后台化 | Background icon extraction | 提取走后台线程，UI 只读缓存；**HICON 的创建/销毁只在 UI 线程**，避免绘制过程中被驱逐 |
| UWP 缓存哨兵 | Cache sentinel | `uwp-cache.json` 写入一条空名哨兵记录扫描时间戳，否则 0 条时每次启动都会重跑 powershell |
| 应用图标 | App icon | 1024 母版在 `newIcon/`，`tools/make_icon.py` 自动抠掉母版的方形底色后打包 16~256（≤128 为 32 位 BMP、256 为 PNG），嵌入 `RT_GROUP_ICON` 32512 |

### 目录结构 / Project layout

```
MiniLaunch/src/
  Program.cs       入口：单实例 Mutex、命名 Event、热键、托盘、消息循环、两阶段扫描
  Win32.cs         全部 P/Invoke / 结构体 / 常量（新增 API 只加在这里）
  Config.cs        AppConfig / CustomEntry / WebSiteEntry / UsageDb / JsonCtx 源生成 / 原子写配置
  Entry.cs         条目模型与合并去重（Custom > Web > StartMenu > Registry > Uwp）
  Scanners.cs      自定义 / 网站 / 开始菜单 / 注册表 / UWP 扫描器
  WebUrl.cs        网址规范化与校验（补协议头、取域名）+ 网站条目增删改（WebSites）
  Pinyin.cs        拼音搜索：手工别名表 + GB2312 全字集（6763 字）全拼/首字母/中段
                   （表见 PinyinTable.g.cs，由 tools/make_pinyin.py 生成）
  PinyinTable.g.cs <auto-generated> 拼音位图 + 9bit 稠密索引 + 音节表（≈ 11.9 KB）
  Search.cs        分词 AND 匹配与打分排序
  IconCache.cs     HICON 提取与 LRU 缓存（后台线程提取，UI 只读缓存）
  AppIcon.cs       应用图标加载（RT_GROUP_ICON 32512）
  Dpi.cs           DPI 感知设置与降级
  Launcher.cs      ShellExecuteEx 封装
  Theme.cs         配色表与 GDI 绘制工具（字体/按钮布局/双缓冲/画刷缓存）
  TagRow.cs        底部「已添加条目」标签行的共用实现（网站窗 / 文件夹名称窗）
  MainWindow.cs    主窗口（无边框自绘 + 原生 EDIT 子类化 + 拖放 + 右键菜单）
  HotkeyDialog.cs  热键录制小窗
  NameDialog.cs    名称输入小窗（文件夹快捷入口起名 / 重命名）
  WebDialog.cs     网站编辑小窗（名称 / 网址 + 底部已添加网站标签行）
  FolderPicker.cs  shell 文件夹 / 文件选择对话框（IFileDialog 手工 vtable）
  AutoStart.cs     开机自启（HKCU Run 写入后回读校验 + 启动自愈）
  Tray.cs          托盘菜单
  NativeOut.cs     管道 stdout 输出（WinExe 无控制台）
  SelfTest.cs      --selftest 全部断言（当前 155 项）

newIcon/           图标母版（1024 SVG + 同源 ICO，美术维护；脚本自动抠掉方形底色）
tools/
  make_icon.py     生成 app.ico + icon-preview.png + icon-sizes.png
  make_pinyin.py   生成 PinyinTable.g.cs（离线依赖 pypinyin）
  shot.ps1 / rows.py  窗口截图（PrintWindow）/ 像素校验行对齐
  gitee_release.py Gitee Release 上传（私人令牌）
  push-all.sh / install-autopush-hook.sh  手动/自动双远端推送
```

### 运行时数据 / Runtime data

`%APPDATA%\MiniLaunch\` 下的三个文件，写入一律走「写临时文件再原子替换」：

| 文件 | 用途 |
| --- | --- |
| `config.json` | 热键、开机自启、自定义条目、**网站快捷入口（Websites）** |
| `usage.json` | 各条目的使用次数与最后使用时间 |
| `uwp-cache.json` | UWP 条目缓存 + 扫描时间戳哨兵（7 天有效期） |

---

## ❓ 常见问题 / FAQ

**Q：热键 `Ctrl+Space` 按不动？**
A：它常被中文输入法占用。注册失败时程序会弹气泡提示但**不会崩溃、也不会偷偷改你的配置**；打开托盘菜单「设置热键…」现场录制一个别的组合即可，改完立即生效、无需重启。

**Q：怎么把不在列表里的程序加进来？**
A：直接把 exe 或快捷方式**拖进窗口**，或者用托盘菜单「添加程序…」。自定义条目的优先级最高。

**Q：常用网站怎么加？**
A：托盘菜单「添加网站…」，填名称与网址（只填 `www.baidu.com` 也会自动补 `https://`）即可。窗口底部的 tag 列表是**已经添加过的网站**：点标签=把它填进表单继续改，点标签上的 `×`=删掉它。保存后在搜索框输入名称、拼音（如 `bd`）或域名都能搜到，回车用默认浏览器打开；右键条目也可「编辑网站…」或「删除网站」。

**Q：UWP 应用为什么有时候搜不到？**
A：UWP 列表来自 `Get-StartApps`（powershell），有 7 天磁盘缓存。开机自启常驻时该扫描会推迟到窗口首次显示之后执行，属于正常行为。

**Q：为什么发布产物比预期大 / 图标丢了？**
A：确认没有开启 `PublishReadyToRun`，并确认用的是**最新**产物（`--selftest` 显示 155 项而不是 127/96/70/60）。

---

## 🗂 版本记录 / Releases

| 版本 | 发布日期 | 内容 |
| --- | --- | --- |
| **1.8** | 2026-11-17 | **改用 NativeAOT 发布**：`PublishAot=true` 直接产出原生单文件 exe，体积从 12.1 MB 降到 **3.8 MB**；空闲私有内存 13.9 MB、工作集 43 MB、线程 16、句柄 375，仍空闲 CPU 为零、内存零增长；COM 走手工 vtable、JSON 走源生成，无反射，发布版自检 155 项全绿。 |
| **1.7** | 2026-11-17 | **全新应用图标**：深蓝圆角底 + 冰白放大镜 + 青色右向箭头。图标源独立到 `newIcon/`（1024 母版），`tools/make_icon.py` 改为「取源 → 抠底 → 打包」：自动检测圆角几何、算覆盖率反解真实底色，**去掉母版自带的方形黑底**，四角为真透明圆角；重新打包 16~256 共 10 个尺寸（≤128 为 32 位 BMP、256 为 PNG）。自检 155 项。 |
| **1.6** | 2026-11-16 | 第二轮全面代码审查修复：扫描重扫记账（新增/删除/改名不再被丢弃）、选目录僵尸进程（消息泵不再吞 WM_QUIT）、`config.json` 空字段崩溃、开机自启指向构建目录、开始菜单无限递归、UAC 提权卡界面；界面侧修复输入框「缺角」与文字垂直居中，新增「已添加的文件夹」标签行（最多 4 行 + 未显示提示）。自检 155 项。 |
| 1.5 | 2026-11-16 | 新增**网站快速访问**：托盘「添加网站…」自定义常用网址，回车用默认浏览器打开；列表带地球图标与「网站」标记，支持名称/拼音/域名搜索，右键可编辑或删除；编辑窗底部以 tag 形式列出已添加的网站（点标签编辑、点 × 删除）。同时移除条目上的「关键词」属性（搜索靠名称/拼音/路径），并修复自绘小窗被主窗口遮挡、输入框文字未垂直居中的问题。自检 127 项。 |
| 1.4 | 2026-11-15 | 新增**拼音搜索（全字集）**：GB2312 6763 字全拼/首字母/中段命中；呼出排序改为使用次数优先。自检 96 项。 |
| 1.3 | 2026-11-15 | 呼出排序改为使用次数优先（文件夹不再无条件置顶），构建产物收进仓库内 artifacts。自检 82 项。 |
| 1.2 | 2026-11-14 | 修复发布版文件夹选择退化为旧树形窗（裁剪使 ComImport 封送失效）。自检 70 项。 |
| **1.1** | 2026-11-14 | 新增**文件夹快速启动**：托盘「添加文件夹…」选目录并起名，回车直接进目录；文件夹条目带「文件夹」标记、可重命名；空查询时常用文件夹置顶。同时修复 shell 选择对话框在 MTA 线程上不显示的问题。自检 70 项。 |
| **1.0** | 2026-11-07 | 首个公开版本：热键呼出 / 模糊搜索 / 四路来源聚合 / 使用频率排序 / 托盘菜单 / 开机自启 / 单文件 11.8MB。自检 60 项。 |

> 旧版本产物不会被删除：Releases 页面保留每个标签的 exe；本地 `publish\win-x64\` 是当前版本，历史版本归档在 `publish\win-x64-<版本号>\`。
> Older builds are never deleted: every tag keeps its exe on the Releases page; locally `publish\win-x64\` holds the current build and older ones are archived under `publish\win-x64-<version>\`.

---

## 📚 设计文档 / Design docs

| 文档 | 内容 |
| --- | --- |
| `方案.md`、`详细计划.md`、`审查记录.md` | 总体方案 / 分阶段计划 / 已知问题处置。**仅本地保留，不发布到仓库**（内部工作文档） |
| [`AGENTS.md`](AGENTS.md) | 面向 AI/协作者的工程约定与「易踩的坑」清单 |

---

## 📄 许可 / License

[MIT License](LICENSE) — Copyright (c) 2026 yangwei

本项目采用 MIT 许可协议。 / Released under the MIT License.

---

# English README

<div align="center">

<img src="tools/icon-preview.png" width="80" alt="MiniLaunch icon" />

**MiniLaunch** — a minimal Windows launcher.
Pure Win32 self-drawn UI · Zero NuGet packages · Zero reflection · **0% CPU while idle**

<p align="center">
  <img src="https://img.shields.io/badge/idle_CPU-0.000%25-brightgreen" alt="0.000% idle CPU" />
  <img src="https://img.shields.io/badge/memory-13.9MB-brightgreen" alt="13.9 MB private memory" />
  <img src="https://img.shields.io/badge/NuGet_deps-0-brightgreen" alt="Zero NuGet dependencies" />
  <img src="https://img.shields.io/badge/exe-3.8MB-blue" alt="3.8 MB NativeAOT executable" />
</p>

</div>

## What it is

MiniLaunch does exactly one thing, extremely well: **invoke → search → launch**.
Press `Ctrl+Space`, type a few characters, hit `Enter`. Everything else is deliberately left out.

- **Tiny memory footprint and near-zero resource usage.** This is the *first* design goal, not a later optimization: **0.000% CPU while idle** (measured: 0.0 ms of CPU time over a 10-second idle window), **13.9 MB private memory**, 375 handles, 16 threads, and **zero memory growth** over time. The window is hidden with `SW_HIDE` instead of being destroyed, there are **no timers and no polling loops**, and the icon cache is hard-capped at 64 HICONs. No WebView or Electron renderer processes.
- **Pure Win32, self-drawn UI.** No WinForms, no WPF, no WebView, no Electron. The search box is a native `EDIT` control subclassed with `SetWindowSubclass`; the result list is painted by hand with double-buffered GDI.
- **Zero NuGet packages, zero reflection.** JSON is handled by `System.Text.Json` source generation (`JsonCtx`), so the app compiles cleanly with NativeAOT.
- **Tiny resident footprint.** The window is hidden with `SW_HIDE` instead of being destroyed, there are no timers and no polling loops, and only 64 HICONs are kept in an LRU cache.
- **NativeAOT native executable.** The published executable is a **3.8 MB** native binary and needs **no .NET installation** on the target machine.

## Screenshots

| | |
| --- | --- |
| **Main window** — the full list after invoking<br><img src="docs/screenshots/main-empty.png" width="420" alt="Main window" /> | **Search** — filter as you type<br><img src="docs/screenshots/main-search.png" width="420" alt="Search" /> |
| **Pinyin alias** — `wx` finds 「微信」<br><img src="docs/screenshots/main-pinyin.png" width="420" alt="Pinyin search" /> | **Hotkey recorder** — applies instantly<br><img src="docs/screenshots/hotkey-dialog.png" width="300" alt="Hotkey dialog" /> |
| **Website entry** — your own URL in the list<br><img src="docs/screenshots/main-web.png" width="420" alt="Website entry" /> | **Website dialog** — add / edit a URL<br><img src="docs/screenshots/web-dialog.png" width="300" alt="Website dialog" /> |

## Features

| Feature | Details |
| --- | --- |
| Global hotkey | Defaults to `Ctrl+Space`; re-recordable from the tray menu, applies immediately without a restart |
| Fuzzy search | Space-separated tokens combined with **AND**; name prefix (100) > name contains (80−offset) > alias/path (55), plus a usage-frequency boost |
| Pinyin search | The full GB2312 character set (6763 chars) is embedded: full pinyin (`qidongqi`), initials (`qdq`) and any middle segment (`hy` → 腾讯会议) all match Chinese names, plus a curated alias table (`wx` → 微信). No NuGet, no runtime dependency |
| Four-source aggregation | Custom entries > Start Menu > Registry uninstall keys > UWP apps, de-duplicated by lowercase name |
| Icon cache | Icons are extracted on a **background thread**; the UI only reads the cache. LRU of 64 HICONs, destroyed on eviction |
| Drag & drop | Drop an `.exe` or a shortcut onto the window to add a custom entry |
| Folder shortcuts | Tray menu → *Add folder…* picks a directory and names it; Enter opens it directly, and folder shortcuts get priority among equally-used entries |
| Website shortcuts | Tray menu → *Add website…* stores your own shortcuts (name + URL); Enter opens them in the default browser. The dialog lists your existing sites as tags at the bottom (click to edit, × to delete), and they are searchable by name, pinyin or domain |
| Usage ranking | Apps used in the last 24 hours get an extra boost and float to the top |
| Tray menu | Set hotkey / Add app / Rescan / Start with Windows / Quit |
| Fully local | Config and usage stats live in `%APPDATA%\MiniLaunch\`; nothing ever leaves your machine |

## Measured footprint

| Metric | Measured |
| --- | --- |
| **Idle CPU usage** | **0.0 ms per 10 s (0.000% of one core)** |
| **Private memory (resident)** | **13.9 MB** |
| Working set (incl. shared runtime pages) | 43 MB — **zero growth** over 10 s |
| Threads / Handles | 16 / 375 |
| Executable size | **3.8 MB** (NativeAOT native single file) |
| Headless process (self-test) | **1.3 MB** working set |

> Measured on Windows 10/11 with the Release NativeAOT build.
> For reference, an Electron-based launcher typically sits at 150–300 MB resident — roughly **1/10 – 1/20** of MiniLaunch's private memory, with zero idle CPU.

## Build, test, publish

```bash
# build (Debug / JIT is enough for day-to-day work)
cd MiniLaunch && dotnet build

# headless self-test — must be all green (baseline: 155 assertions), exit code 0
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --selftest

# regenerate the app icon from the 1024 master in newIcon/ (strips the master's
# opaque square backdrop, so the corners are truly transparent)
python tools/make_icon.py

# publish a NativeAOT native single file (output: artifacts/publish/MiniLaunch/release_win-x64/)
# requires the MSVC linker (VS Build Tools) + Windows SDK; needs no -o
cd MiniLaunch && dotnet publish MiniLaunch/MiniLaunch.csproj -c Release -r win-x64 --self-contained
```

> All build output (obj/bin/publish) stays inside the repository under `artifacts/` (see the root `Directory.Build.props`), so no `-o` is needed.
> `PublishAot=true` is set in the csproj: `dotnet build` stays a regular JIT build for debugging, only `dotnet publish` produces the native executable.

## Requirements

Windows 10 1607+ / Windows 11. Windows 7 and 8.1 are not supported (the .NET 8 runtime itself does not support them). No .NET runtime needs to be installed on the target machine.

## Design notes

- All UI metrics are defined at 96 DPI and scaled at runtime; DPI changes rebuild the fonts and re-layout the edit control.
- High-version APIs (`SetProcessDpiAwarenessContext`, `GetDpiForWindow`) are probed and gracefully downgraded so older systems never crash.
- Scanning runs in two phases: Start Menu + Registry (~30 ms) publish immediately, while UWP (which needs PowerShell, ~1.3 s) waits until the window has been shown for the first time.
- Icon `HICON`s are created and destroyed **only on the UI thread**, so a cache eviction can never pull an icon out from under a paint operation.
- The app icon is generated offline from a 1024 master in `newIcon/`: the script detects the rounded-rect geometry, computes a per-pixel coverage mask and un-mixes the master's opaque square backdrop, so the shipped icon has genuinely transparent corners (16–256 px, embedded as `RT_GROUP_ICON` 32512).

See [`AGENTS.md`](AGENTS.md) for the full design rationale, the engineering conventions and the "pitfalls" list. The internal design documents (`方案.md` / `详细计划.md` / `审查记录.md`) are kept locally and are not published in this repository.
