# GitHub 仓库 About 设置 / GitHub Repo About Settings

在仓库主页右侧栏（或 `Settings → General`）设置。下面的内容已按 GitHub 字段长度限制校验过。

Use the repo sidebar's **About** gear (or `Settings → General`). The values below are pre-validated against GitHub's field limits.

---

## Description（描述，上限 350 字符，当前 246）

> 极简 Windows 启动器：呼出 → 搜索 → 启动。纯 Win32 原生自绘，NativeAOT 单文件约 3.8MB，无需安装 .NET；零 NuGet、零反射，空闲 CPU 0.000%、私有内存约 14MB。支持全拼/首字母/别名搜索、开始菜单/注册表/Store 应用、文件夹与网站快捷入口、拖放添加、使用频率排序、开机自启与后台预取。Minimal Win32 launcher: hotkey, search, launch — tiny, fast, low-memory.

**设计要点 / Rationale**

- 第一句说明它是什么（极简 Windows 启动器：呼出 → 搜索 → 启动）
- 中段说明技术底座与交付形态（纯 Win32 自绘、NativeAOT 单文件约 3.8MB、无需 .NET、零 NuGet、零反射）
- **核心卖点：低内存、低资源占用**，附实测数字（0.000% 空闲 CPU、约 14MB 私有内存）
- 补充主要能力（拼音/别名搜索、多来源应用、文件夹/网站快捷入口、拖放、频率排序、开机自启与后台预取）
- 末尾附英文短句，便于国际访客一眼读懂

---

## Topics（最多 20 个，当前 20 个）

```
launcher,win32,low-memory,memory-efficient,lightweight,performance,csharp,dotnet8,native-ui,no-nuget,no-dependencies,single-file,pinvoke,gdi,windows,hotkey,global-hotkey,fuzzy-search,utools-alternative,start-menu
```

**分类 / Categories**

| 类别 | Topics |
| --- | --- |
| 定位 | `launcher` `utools-alternative` `start-menu` `hotkey` `global-hotkey` `fuzzy-search` |
| 技术栈 | `win32` `csharp` `dotnet8` `native-ui` `pinvoke` `gdi` `windows` |
| **低内存卖点** | `low-memory` `memory-efficient` `lightweight` `performance` |
| 轻量化交付 | `no-nuget` `no-dependencies` `single-file` |

> Topics 在 GitHub 搜索里是重要的发现入口，`low-memory` / `memory-efficient` / `lightweight` 这几个正是本项目的核心差异化关键词。

---

## 相关链接 / Related links

- 仓库首页：<https://github.com/ser1993ching/MiniLaunch>
- 设置页：<https://github.com/ser1993ching/MiniLaunch/settings>
- 顶部横幅（About 右侧的 **Customize** 可添加）：
  - 徽章 `https://img.shields.io/badge/memory-15MB-brightgreen` （内存）
  - 徽章 `https://img.shields.io/badge/idle_CPU-0.000%25-brightgreen` （空闲 CPU）
  - 徽章 `https://img.shields.io/badge/deps-0_NuGet-brightgreen` （零依赖）
