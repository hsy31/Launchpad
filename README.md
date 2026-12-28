<div align="center">

# 🚀 Launchpad — 本机应用启动台

**把 Windows 桌面收进一块暗色玻璃面板：鼠标移到屏幕顶部，滑出、搜索、回车启动。**

![dock](docs/screenshot-dock.jpg)

![demo](docs/demo.gif)

</div>

## ✨ 它能做什么

- 🖱️ **顶部悬停唤出**：鼠标移到屏幕顶部中间就展开，离开自动收回；右上角 × 只收回待机，不退出进程
- 🗂️ **自动分类**：扫描桌面与开始菜单快捷方式，按 游戏 / 软件工具 / 影音社交 / 文件夹 归类并计数
- 🔎 **搜索**：中文名 / 拼音 / 关键字（如输入「微信」即时出结果）；`Ctrl+K` 或 `/` 快速定位，`Esc` 清空
- ⌨️ **纯键盘操作**：方向键移动、回车启动；最近使用卡片
- 🪟 **无边框暗色玻璃窗体**：可拖动（顶部透明条）、最小化、最大化；同一时间单实例
- 🎞️ **动态壁纸**：雨樱 Rain Sakura 1080p 循环背景（19.8MB）
- 🧊 **待机省资源**：隐藏时暂停背景视频与 CSS 动画，WebView2 内存目标降为 Low；实测隐藏后整组进程约 92MB，待机 3 秒 CPU 约 0.016 秒
- 🕹️ **全屏自动暂停**：其他应用全屏（游戏、视频）时自动收起并挂起 WebView2（`TrySuspendAsync`），退出全屏后恢复
- ⚡ **流畅开合动画**：展开 420ms / 收回 280ms / 再展开 240ms；多媒体高精度计时器约 8ms/帧（展开 53 步 / 423ms）
- 📁 **文件夹整理**：桌面文件夹拆成图标网格；可手动隐藏 / 恢复 Windows 桌面图标（只改快捷方式属性，不删文件）
- 📋 **状态与工具**：目录生成时间、应用 / 文件夹 / 图标数量统计、重新扫描应用、恢复所有图标、启动反馈 toast

## 📸 界面

| 搜索 | 游戏分类 |
|---|---|
| ![search](docs/screenshot-search.jpg) | ![games](docs/screenshot-games.jpg) |

| 悬停卡片 | 待机收回后 |
|---|---|
| ![hover](docs/screenshot-hover.jpg) | ![after](docs/screenshot-after-esc.jpg) |

## ⚡ 快速开始

> 原生源码里的安装路径写死为 `D:\app-launcher`（`build/native/Launchpad.cs` 的 `BaseDir` 等），克隆后请改成自己的目录再编译。

**环境**：Windows 10/11 x64、.NET Framework 4.8（系统自带 `csc.exe`）、Node.js 18+、WebView2 Runtime（Win11 自带）。

1. **WebView2 运行文件**：NuGet `Microsoft.Web.WebView2` 包里的 `Microsoft.Web.WebView2.Core.dll`、`Microsoft.Web.WebView2.WinForms.dll` 和 `runtimes\win-x64\native\WebView2Loader.dll`，放到仓库根目录（与 exe 同目录）。
2. **编译原生外壳**（在 `build\native` 目录下执行）：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /out:..\..\Launchpad.exe /win32icon:..\..\public\launchpad-icon.ico /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:..\..\Microsoft.Web.WebView2.Core.dll /r:..\..\Microsoft.Web.WebView2.WinForms.dll Launchpad.cs AutoHideModel.cs DockMotion.cs
```

3. **生成应用目录**（扫描开始菜单 / 桌面快捷方式并提取图标）：

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-catalog.ps1
```

4. **运行** `Launchpad.exe`（`--min` 可最小化启动）。启动后会在 `127.0.0.1:8765` 拉起本地 Node 服务（`server.js`）。

## 🏗️ 架构

```
Launchpad.exe (WinForms 无边框窗口)
  ├─ WebView2  → public/index.html + style.css + app.js   界面
  ├─ AutoHideModel.cs   顶部悬停 / 收回状态机（热区 240×10、离开延迟 320ms）
  ├─ DockMotion.cs      展开 / 收回 / 再展开缓动（420 / 280 / 240ms）
  └─ HTTP 127.0.0.1:8765 ── server.js (Node)
        ├─ /api/*   目录扫描 / 启动应用 / 桌面图标开关 / 状态
        ├─ public/  静态资源与图标
        └─ data/apps.json  应用目录（由 tools\build-catalog.ps1 生成）
```

## 📁 目录结构

```
public/           界面（index.html / app.js / style.css）
  assets/         背景图与雨樱视频、素材版权说明
  icons/          应用与文件夹图标
build/native/     原生窗口源码（Launchpad.cs / AutoHideModel.cs / DockMotion.cs）
server.js         本地服务（Node，无第三方依赖）
tools/            扫描应用、提取图标、桌面图标隐藏、窗口聚焦等脚本
docs/             截图与演示视频
```

## 🛠️ 常见问题

- **点右上角 × 没退出？** 设计如此：× 只把面板收回顶部待机，进程与本地服务继续运行；再悬停顶部或双击启动台快捷方式即可唤出。彻底退出请用任务管理器结束 `Launchpad.exe`。
- **悬停没反应？** 确认鼠标在屏幕顶部**中间**（约 240×10px 热区）；或再次运行 `Launchpad.exe` 强制唤出已运行实例。
- **全屏游戏 / 视频时不出来？** 正常：检测到其他窗口全屏时会收起并暂停（挂起 WebView2），退出全屏自动恢复。
- **桌面图标被隐藏了？** 界面底部「恢复所有图标」，或 `tools\desktop-icons.ps1` 恢复。
- **应用或分类不对？** 改 `tools\build-catalog.ps1` 的分类表后重新运行扫描即可。
- **端口被占用？** `server.js` 默认 8765，可改端口（同步修改 `Launchpad.cs` 里的服务地址）。

## 📝 更新记录

### 2026-12-28
- 修复：展开 / 收回后状态机未复位导致偶发「展开即隐、反复闪动、无法唤出」（`HideDockNow` 中 `dock.RequestHide()`）
- 新增：其他应用全屏时自动收起并挂起 WebView2；待机暂停背景视频与动画
- 性能：背景视频 4K→1080p（101.9MB→19.8MB）；开合动画改由 8ms 高精度计时器驱动；待机时 WebView2 内存降为 Low（隐藏后约 92MB）

### 2026-12-27
- 顶部悬停显示、鼠标离开自动收回；收回时等比缩小内收
- 无边框暗色玻璃窗体；右上角按钮与窗口拖拽
- 手动隐藏 / 恢复桌面图标；应用分类与数量统计；文件夹图标网格
- 动态壁纸「雨樱 Rain Sakura」；图标更新为清透液态玻璃

### 更早
- 基础启动台：应用扫描、分类、搜索、键盘启动、最近使用、本地服务

## 🙏 致谢 / Credits

- 壁纸「雨樱 Rain Sakura」来自 Wallpaper Engine 创意工坊（id 2970331102，作者 YouTube 频道 @雨林studio），素材版权说明见 `public/assets/launchpad-bg-rain-sakura.CREDITS.txt`。
- 界面代码、原生外壳、本地服务与工具为本项目原创。
- 应用图标取自本机快捷方式 / 程序，版权归各应用厂商所有。

## 📄 许可

个人学习与自用项目，代码可参考；第三方壁纸 / 图标素材版权归原作者。
