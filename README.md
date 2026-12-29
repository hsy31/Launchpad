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

## 🎁 给好友的安装包：可选安装位置，重启后仍然在（v1.2.0）

Windows 10/11 x64 的好友安装包已附在 [GitHub Release · v1.2.0](https://github.com/hsy31/Launchpad/releases/tag/v1.2.0)：`RainLaunchpad-Friend-v1.2.0.exe`（构建时原名 `启动台-雨樱好友版.exe`；线上附件使用英文名以便各浏览器下载），59,763,200 字节，SHA-256 `FFD8BB6E528EA30DF289CC4A3B6B01BF338F9E757E9DA0047689242D74B5B5C2`。**发这一份新包即可**，它是安装器 `2026.12.28.3`、加入了安装位置选择与持久化逻辑并实际验收过的原文件。旧版 `v1.1` 的摘要 `CF7604…FFF0` 已被取代，请勿继续转发旧包。

- **以前为什么一关机就“没了”**：旧好友包只是一个“自解压后立即运行”的安装器，默认解压到 `%LOCALAPPDATA%\RainLaunchpad` 后直接打开界面，没有安装桌面 / 开始菜单入口，也没有登录自启。好友当时点开的快捷方式只是那个安装器文件；关机结束了内存里的进程，重启后自然没有东西能把它再拉起来。它缺的是安装集成，不是界面或 × 关闭逻辑。
- **新版装了什么**：
  - **第一次双击先选安装位置**：安装包的暗色引导页标题是「启动台 · 选择安装位置」，默认填入 `%LOCALAPPDATA%\RainLaunchpad`，点「安装到这里」即可；想放别的盘，可以直接改路径，也可以点「浏览…」挑一个已有文件夹，或者在「快速选盘」里选可用硬盘，让路径自动填成该盘下的独立文件夹（例如 `E:\RainLaunchpad`）。当前用户即可安装，不用管理员权限，也不改 `D:\app-launcher` 里的原版程序、主版 8765 服务或原版桌面入口。
  - **位置校验与提醒**：不会直接装进磁盘根目录，也不会把程序散进已有其他文件的文件夹；盘不存在、盘不可用、空间不足或没有写入权限时，会在对话框里用红字说明，安装文件不会被改动。建议选固定硬盘，移动盘或网络盘断开后入口和自启会找不到程序。若检测到之前的好友版安装，会预选原位置并把主按钮改成「更新到这里」，也可以改去别的位置；换目录不会自动删除旧目录里的文件。
  - 桌面和开始菜单各放一个 `启动台 · 雨樱版.lnk`，运行目标为 `<安装目录>\Launchpad.exe --show`，工作目录为安装目录。
  - 在当前用户 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 写入 `RainLaunchpad`：`"<安装目录>\Launchpad.exe" --detached --min`。它只影响当前 Windows 用户，不需要管理员，也不会改系统级启动项。
- **好友要怎么装**：双击新的 `启动台-雨樱好友版.exe`，先在「选择安装位置」页保留默认位置，或改成自己想放的盘 / 文件夹，再点「安装到这里」或「更新到这里」，等它完成。已经装过旧好友版也可以直接运行，新版会请旧版退出、等一小会儿，必要时停止旧 `Launchpad.exe` 和旧版自己拉起的捆绑 `runtime\node.exe`，再覆盖程序文件并重建入口；不用先卸载。装在新的位置后旧目录的文件不会自动删除。之后如果快捷方式或自启项被误删、被优化软件关掉，再运行同一份新包一次就会补齐。旧包不会自动更新，必须把新包发过去并让好友运行。
- **重启后是什么状态**：重新登录时 `--detached --min` 会**隐藏启动** `Launchpad.exe`，不会主动弹主界面；它会在后台拉起自带 Node、WebView2 和顶部热区。鼠标移到屏幕顶部中间就会展开，也可以双击 `启动台 · 雨樱版.lnk`（`--show`）唤出已在待机的同一个实例，不会重复开进程或服务。任务管理器里隐藏启动看不到可见窗口是正常的，进程仍在即可。其他应用全屏时启动台遵守勿扰规则、不抢前台，退出全屏后再悬停或双击入口。
- **点 × 不会把后台关掉**：真实点击右上角 × 只是把窗口缩回顶部待机，进程、捆绑 Node、热区监听都继续运行；只有真正退出（或系统注销 / 关机）才结束进程，下一次登录再由上面的 `Run` 项拉起。它不是每次关机后“忘记启动”，以前只是没有自启和入口。
- **验证范围**：用最终发布文件实测了全新环境的安装位置选择（实际装到 `E:\RainLaunchpad`）、在 D 盘已有安装上点「更新到这里」原位升级、取消安装后文件 / 入口 / 进程均不变，以及按登录时同一条 `Run` 命令重启隐藏主进程和捆绑 Node 并监听 `18765`。还验证了非法路径拦截、桌面 / 开始菜单与自启指向新目录，原版开发环境的主进程未受影响。测试在独立安装目录 / 独立桌面目录 / 独立注册表键中进行，验收后测试进程、测试文件和测试入口已清理。没有操作开发机真实注销 / 重启，也没有在好友那台机器上实机验收；实际验收的是隔离环境及同一条自启命令。
- **安装包未签名**：首次运行可能看到 Windows 的未知发布者 / SmartScreen 提示；只运行你确认由本人发来的文件。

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
- 好友版安装包：新增可视安装位置选择（路径框 / 浏览 / 快速选盘，带校验与原位更新识别）；继续提供桌面 / 开始菜单快捷方式与当前用户登录自启，支持覆盖升级与再次运行修复入口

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
