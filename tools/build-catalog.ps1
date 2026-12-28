# 生成应用清单 + 提取/裁切图标
# 用法: powershell -ExecutionPolicy Bypass -File tools\build-catalog.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$iconDir = Join-Path $root 'public\icons'
$dataDir = Join-Path $root 'data'
$tmpDir = Join-Path $root '_tmp_icons'
$stageDir = Join-Path $tmpDir 'out'
Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $iconDir, $dataDir, $tmpDir, $stageDir -Force | Out-Null
$desktop = [Environment]::GetFolderPath('Desktop')

$extractSrc = @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
public static class ShellExtract
{
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx; public int cy; public SIZE(int x,int y){cx=x;cy=y;} }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory { void GetImage(SIZE size, int flags, out IntPtr phbm); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    public static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
    public static string Save(string path, string outFile, int size)
    {
        Guid iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
        IShellItemImageFactory f;
        SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out f);
        IntPtr hbmp; f.GetImage(new SIZE(size,size), 0x4, out hbmp);
        if (hbmp == IntPtr.Zero) throw new Exception("no bitmap");
        try {
            BitmapSource bs = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bs));
            using (var fs = File.Create(outFile)) enc.Save(fs);
            return bs.PixelWidth + "x" + bs.PixelHeight;
        } finally { DeleteObject(hbmp); }
    }
}
'@
$trimSrc = @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
public static class TrimTool
{
    public static string Run(string inFile, string outFile, int maxSide, int pad)
    {
        using (var src = new Bitmap(inFile))
        {
            int w = src.Width, h = src.Height;
            int minX = w, minY = h, maxX = -1, maxY = -1;
            var rect = new Rectangle(0, 0, w, h);
            var data = src.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try {
                unsafe {
                    byte* p = (byte*)data.Scan0;
                    for (int y = 0; y < h; y++) {
                        byte* row = p + y * data.Stride;
                        for (int x = 0; x < w; x++) {
                            if (row[x * 4 + 3] > 96) {
                                if (x < minX) minX = x; if (x > maxX) maxX = x;
                                if (y < minY) minY = y; if (y > maxY) maxY = y;
                            }
                        }
                    }
                }
            } finally { src.UnlockBits(data); }
            if (maxX < 0) { minX = 0; minY = 0; maxX = w - 1; maxY = h - 1; }
            minX = Math.Max(0, minX - 3); minY = Math.Max(0, minY - 3);
            maxX = Math.Min(w - 1, maxX + 3); maxY = Math.Min(h - 1, maxY + 3);
            int cw = maxX - minX + 1, ch = maxY - minY + 1;
            double scale = Math.Min((double)maxSide / Math.Max(cw, ch), 1.6);
            int ow = Math.Max(1, (int)Math.Round(cw * scale)), oh = Math.Max(1, (int)Math.Round(ch * scale));
            using (var outBmp = new Bitmap(ow + pad * 2, oh + pad * 2, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(outBmp)) {
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(pad, pad, ow, oh), new Rectangle(minX, minY, cw, ch), GraphicsUnit.Pixel);
                outBmp.Save(outFile, ImageFormat.Png);
                return ow + "x" + oh;
            }
        }
    }
}
'@
Add-Type -TypeDefinition $extractSrc -ReferencedAssemblies PresentationCore, WindowsBase, System.Xaml, System.Drawing
$cp = New-Object System.CodeDom.Compiler.CompilerParameters
$cp.CompilerOptions = '/unsafe'
$cp.ReferencedAssemblies.Add([System.Drawing.Bitmap].Assembly.Location) | Out-Null
$cp.GenerateInMemory = $true
$r = (New-Object Microsoft.CSharp.CSharpCodeProvider).CompileAssemblyFromSource($cp, $trimSrc)
if ($r.Errors.HasErrors) { $r.Errors | ForEach-Object { $_.ToString() }; throw 'trim compile failed' }
$trimType = $r.CompiledAssembly.GetType('TrimTool')

$list = @(
  @{id='5e';        name='5E 对战平台';    cat='game';  file='游戏\5e对战平台.lnk';        keys=@('5e','5eplay','wudui')},
  @{id='apex';      name='Apex 英雄';      cat='game';  file='游戏\Apex Legends.url';      keys=@('apex','apex英雄')},
  @{id='gta';       name='GTA V';          cat='game';  file='游戏\GTA5.lnk';              keys=@('gta','gta5','侠盗猎车')},
  @{id='pubg';      name='PUBG';           cat='game';  file='游戏\PUBG BATTLEGROUNDS.url'; keys=@('pubg','吃鸡','绝地求生')},
  @{id='rockstar';  name='Rockstar Games'; cat='game';  file='游戏\Rockstar Games Launcher.lnk'; keys=@('rockstar','r星')},
  @{id='steam';     name='Steam';          cat='game';  file='游戏\Steam.lnk';             keys=@('steam','蒸汽')},
  @{id='pcl';       name='PCL 启动器';     cat='game';  file='游戏\PCL.lnk';               keys=@('pcl','mc启动器')},
  @{id='minecraft'; name='我的世界';       cat='game';  file='游戏\我的世界.lnk';          keys=@('minecraft','mc','wdsj')},
  @{id='valorant';  name='无畏契约';       cat='game';  file='游戏\无畏契约.lnk';          keys=@('valorant','瓦罗兰特','wwqy'); exe=$true},
  @{id='roblox';    name='Roblox';         cat='game';  file='Roblox Player.lnk';         keys=@('roblox','罗布乐思')},
  @{id='robloxstudio'; name='安装 Roblox Studio'; cat='game'; file='游戏\安装 Roblox Studio.lnk'; keys=@('studio','robloxstudio','安装studio'); exe=$true},
  @{id='wegame';    name='WeGame';         cat='game';  file='WeGame.lnk';                keys=@('wegame','腾讯游戏','wg')},
  @{id='ldmulti';   name='雷电多开器';     cat='game';  file='游戏\雷电多开器.lnk';        keys=@('ldmulti','多开')},
  @{id='ldplayer';  name='雷电模拟器 9';   cat='game';  file='游戏\雷电模拟器9.lnk';       keys=@('ldplayer','ld','雷电')},
  @{id='leigod';    name='雷神加速器';     cat='game';  file='游戏\雷神加速器.lnk';        keys=@('leigod','雷神','ls')},
  @{id='jkchess';   name='金铲铲之战 PC版'; cat='game';  file='游戏\金铲铲之战PC版（BETA测试）.lnk'; keys=@('jkchess','jcc','jinchanchan','jcczz','金铲铲')},

  @{id='chrome';    name='Chrome';         cat='tool';  file='软件工具\Google Chrome.lnk';  keys=@('chrome','谷歌浏览器')},
  @{id='edge';      name='Edge';           cat='tool';  file='软件工具\Microsoft Edge.lnk'; keys=@('edge','浏览器')},
  @{id='dsh';       name='DeepSeek Harness'; cat='tool'; file='软件工具\DeepSeek Harness.lnk'; keys=@('dsh','deepseek','harness','深度求索')},
  @{id='codex';     name='Codex';          cat='tool';  file='软件工具\Codex.lnk';         keys=@('codex','openai','chatgpt','gpt','ai')},
  @{id='wps';       name='WPS Office';     cat='tool';  file='软件工具\WPS Office.lnk';    keys=@('wps','word','excel','ppt','办公')},
  @{id='nvidia';    name='NVIDIA App';     cat='tool';  file='软件工具\NVIDIA App.lnk';    keys=@('nvidia','显卡','驱动')},
  @{id='onedrive';  name='OneDrive';       cat='tool';  file='软件工具\OneDrive.lnk';      keys=@('onedrive','微软网盘')},
  @{id='todesk';    name='ToDesk';         cat='tool';  file='软件工具\ToDesk.lnk';        keys=@('todesk','远程')},
  @{id='proton';    name='Proton VPN';     cat='tool';  file='软件工具\Proton VPN.lnk';    keys=@('proton','vpn')},
  @{id='cloudflare'; name='Cloudflare WARP'; cat='tool'; file='软件工具\Cloudflare One Client.lnk'; keys=@('cloudflare','warp'); exe=$true},
  @{id='ccswitch';  name='CCSwitch';       cat='tool';  file='软件工具\CCSwitch.lnk';      keys=@('ccswitch','cc')},
  @{id='watt';      name='Watt Toolkit';   cat='tool';  file='软件工具\Watt Toolkit.lnk';  keys=@('watt','steam++','加速')},
  @{id='geek';      name='Geek Uninstaller'; cat='tool'; file='软件工具\Geek Uninstaller.lnk'; keys=@('geek','卸载')},
  @{id='baidu';     name='百度网盘';       cat='tool';  file='软件工具\百度网盘.lnk';      keys=@('baidu','bdwp','网盘')},
  @{id='xunlei';    name='迅雷';           cat='tool';  file='软件工具\迅雷.lnk';          keys=@('xunlei','xl','下载')},
  @{id='doubao';    name='豆包';           cat='tool';  file='软件工具\豆包.lnk';          keys=@('doubao','db','ai')},
  @{id='ikf';       name='iKF Audio';      cat='tool';  file='软件工具\iKF Audio.lnk';     keys=@('ikf','耳机')},
  @{id='mhub';      name='M HUB';          cat='tool';  file='软件工具\M HUB.lnk';         keys=@('mhub','鼠标')},
  @{id='aula';      name='AULA 驱动';      cat='tool';  file='软件工具\AULA 键盘驱动.lnk'; keys=@('aula','键盘')},
  @{id='brightup';  name='亮度 +';         cat='tool';  file='软件工具\亮度+.lnk';         keys=@('亮度','bright','brightness')},
  @{id='brightdown'; name='亮度 −';        cat='tool';  file='软件工具\亮度-.lnk';         keys=@('亮度','bright','brightness')},
  @{id='battery';   name='设备电量';       cat='tool';  file='软件工具\设备电量.lnk';      keys=@('battery','电量','键盘','鼠标','耳机','外设','sbdl')},

  @{id='qq';        name='QQ';             cat='media'; file='影音社交\QQ.lnk';            keys=@('qq')},
  @{id='wechat';    name='微信';           cat='media'; file='影音社交\微信.lnk';          keys=@('wechat','weixin','wx'); exe=$true},
  @{id='oopz';      name='Oopz';           cat='media'; file='影音社交\Oopz.lnk';          keys=@('oopz','语音')},
  @{id='qqmusic';   name='QQ 音乐';        cat='media'; file='影音社交\QQ音乐.lnk';        keys=@('qqmusic','音乐')},
  @{id='tencentvideo'; name='腾讯视频';    cat='media'; file='影音社交\腾讯视频.lnk';      keys=@('tencent','txsp','vip')},
  @{id='douyin';    name='抖音';           cat='media'; file='影音社交\抖音.lnk';          keys=@('douyin','dy','tiktok')},
  @{id='jianying';  name='剪映';           cat='media'; file='影音社交\剪映专业版.lnk';    keys=@('jianying','jy','capcut')}
)

$sh = New-Object -ComObject WScript.Shell
$apps = @()
$failed = @()
foreach ($it in $list) {
  $p = Join-Path $desktop $it.file
  if (-not (Test-Path -LiteralPath $p)) { $failed += "missing: $($it.file)"; continue }
  $kind = [IO.Path]::GetExtension($p).ToLower().TrimStart('.')
  $target = ''
  if ($kind -eq 'lnk') { $target = $sh.CreateShortcut($p).TargetPath }
  elseif ($kind -eq 'url') { $target = ((Get-Content -LiteralPath $p | Where-Object { $_ -match '^URL=' }) -replace '^URL=','') }
  $cmd = if ($kind -eq 'url') { $target } else { $p }

  # 只认「快捷方式 + 目标都还在」的应用：软件删了/卸了以后，桌面 .lnk 往往还留着，
  # 以前只判断 .lnk 存在，删掉的东西会一直以死条目的形式挂在启动台里。
  if ($kind -eq 'lnk' -and $target -and ($target -match '^[A-Za-z]:[\\/]') -and -not (Test-Path -LiteralPath $target)) {
    $failed += "dead-target: $($it.file) -> $target"
    continue
  }

  $iconRel = $null
  if ($kind -eq 'lnk') {
    # 快捷方式的 IconLocation 优先：直接对 .lnk 取图标会拿到目标程序图标而忽略自定义图标，
    # 用 powershell 启动的脚本快捷方式（如“设备电量”）就只剩白纸图标。
    $source = $p
    try {
      $iconLoc = $sh.CreateShortcut($p).IconLocation
      if ($iconLoc) {
        $iconFile = [Environment]::ExpandEnvironmentVariables(($iconLoc -replace ',\s*-?\d+\s*$','').Trim().Trim('"'))
        if ($iconFile -and (Test-Path -LiteralPath $iconFile) -and [IO.Path]::GetExtension($iconFile).ToLower() -in '.ico','.exe','.dll') {
          $source = $iconFile
        }
      }
    } catch { }
    if ($source -eq $p -and $target -and (Test-Path -LiteralPath $target) -and [IO.Path]::GetExtension($target).ToLower() -in '.exe','.ico','.dll') {
      # 快捷方式里记录的图标路径失效时退回目标程序（例如抖音升级后旧版本图标目录被删）
      $source = $target
    }
    if ($it.exe -and $target -and (Test-Path -LiteralPath $target)) { $source = $target }
    $raw = Join-Path $tmpDir "$($it.id).png"
    $staged = Join-Path $stageDir "$($it.id).png"
    try {
      [ShellExtract]::Save($source, $raw, 256) | Out-Null
      $trimType::Run($raw, $staged, 248, 4) | Out-Null
      $iconRel = "icons/$($it.id).png"
    } catch { $failed += "icon $($it.id): $($_.Exception.Message)" }
  }

  $apps += [ordered]@{
    id = $it.id
    name = $it.name
    category = $it.cat
    icon = $iconRel
    kind = $kind
    target = $target
    cmd = $cmd
    keywords = @($it.keys)
  }
}

# ---------------- 文件夹 ----------------
function New-DirId([string]$p) {
  $bytes = [Text.Encoding]::UTF8.GetBytes($p.ToLowerInvariant())
  $h = ([Security.Cryptography.MD5]::Create().ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') }) -join ''
  'd' + $h.Substring(0, 10)
}

$dirItems = @()
# 桌面文件夹即使被设为隐藏也要收进来（整理后桌面只留启动台，其它文件夹是 Hidden 状态）
$skipDirNames = @('win-capture', 'desktop.ini')
Get-ChildItem -LiteralPath $desktop -Directory -Force -ErrorAction SilentlyContinue |
  Where-Object {
    -not ($_.Attributes -band [IO.FileAttributes]::System) -and
    $skipDirNames -notcontains $_.Name -and
    -not $_.Name.StartsWith('.')
  } |
  Sort-Object Name |
  ForEach-Object { $dirItems += [pscustomobject]@{ name = $_.Name; path = $_.FullName; note = '桌面' } }

function Get-DownloadsPath {
  $k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders'
  $v = (Get-ItemProperty -Path $k -ErrorAction SilentlyContinue).'{374DE290-123F-4565-9164-39C4925E467B}'
  if ($v) { return [Environment]::ExpandEnvironmentVariables($v) }
  return (Join-Path $env:USERPROFILE 'Downloads')
}

$commonDirs = @(
  @{ name = '桌面'; path = [Environment]::GetFolderPath('Desktop') },
  @{ name = '下载'; path = (Get-DownloadsPath) },
  @{ name = '文档'; path = [Environment]::GetFolderPath('MyDocuments') },
  @{ name = '图片'; path = [Environment]::GetFolderPath('MyPictures') },
  @{ name = '音乐'; path = [Environment]::GetFolderPath('MyMusic') },
  @{ name = '视频'; path = [Environment]::GetFolderPath('MyVideos') }
)
foreach ($c in $commonDirs) {
  $p = $c.path
  if ($p -and (Test-Path -LiteralPath $p)) {
    if (-not ($dirItems | Where-Object { $_.path -eq $p })) {
      $dirItems += [pscustomobject]@{ name = $c.name; path = $p; note = '常用' }
    }
  }
}

$folders = @()

# 系统虚拟位置（不是磁盘目录，靠 explorer 打开）
$thisPcId = 'sys-thispc'
$thisPcIcon = $null
$driveCount = 0
try { $driveCount = @([IO.DriveInfo]::GetDrives() | Where-Object { $_.IsReady }).Count } catch { }
foreach ($cand in @('shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}', '::{20D04FE0-3AEA-1069-A2D8-08002B30309D}', 'C:\')) {
  if ($thisPcIcon) { break }
  try {
    $raw = Join-Path $tmpDir "dir-$thisPcId.png"
    [ShellExtract]::Save($cand, $raw, 256) | Out-Null
    $trimType::Run($raw, (Join-Path $stageDir "dir-$thisPcId.png"), 248, 4) | Out-Null
    $thisPcIcon = "icons/dir-$thisPcId.png"
  } catch { }
}
$folders += [ordered]@{
  id = $thisPcId
  name = '此电脑'
  path = 'shell:MyComputerFolder'
  cmd = (Join-Path $env:SystemRoot 'explorer.exe')
  args = 'shell:MyComputerFolder'
  count = $driveCount
  note = '系统'
  icon = $thisPcIcon
}

foreach ($d in $dirItems) {
  $id = New-DirId $d.path
  $count = 0
  try { $count = [IO.Directory]::GetFileSystemEntries($d.path).Length } catch { }
  $iconRel = $null
  try {
    $raw = Join-Path $tmpDir "dir-$id.png"
    [ShellExtract]::Save($d.path, $raw, 256) | Out-Null
    $trimType::Run($raw, (Join-Path $stageDir "dir-$id.png"), 248, 4) | Out-Null
    $iconRel = "icons/dir-$id.png"
  } catch { $failed += "icon $($d.path): $($_.Exception.Message)" }
  $folders += [ordered]@{
    id = $id
    name = $d.name
    path = $d.path
    count = $count
    note = $d.note
    icon = $iconRel
  }
}

# 先把新图标原地替换进 icons，再更新 apps.json；避免“先清空旧图再逐张生成”时启动台刷到一片空白
foreach ($f in (Get-ChildItem -LiteralPath $stageDir -Filter *.png -ErrorAction SilentlyContinue)) {
  Move-Item -LiteralPath $f.FullName -Destination (Join-Path $iconDir $f.Name) -Force
}

$doc = [ordered]@{
  generatedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm')
  categories = @(
    [ordered]@{ id='game';  name='游戏';     en='GAMES'; accent='#f2a33c' }
    [ordered]@{ id='tool';  name='软件工具'; en='TOOLS'; accent='#45c8f5' }
    [ordered]@{ id='media'; name='影音社交'; en='MEDIA'; accent='#b48cff' }
    [ordered]@{ id='dir';   name='文件夹';   en='FOLDERS'; accent='#7dd8a8' }
  )
  apps = $apps
  folders = $folders
}
$json = $doc | ConvertTo-Json -Depth 6
$jsonPath = Join-Path $dataDir 'apps.json'
$jsonTmp = "$jsonPath.tmp"
[IO.File]::WriteAllText($jsonTmp, $json, (New-Object Text.UTF8Encoding($false)))
Move-Item -LiteralPath $jsonTmp -Destination $jsonPath -Force
# 最后再清理不再被引用的旧图标
$usedIcons = @(@($apps | Where-Object { $_.icon } | ForEach-Object { Split-Path $_.icon -Leaf }) + @($folders | Where-Object { $_.icon } | ForEach-Object { Split-Path $_.icon -Leaf }))
Get-ChildItem -LiteralPath $iconDir -Filter *.png | Where-Object { $usedIcons -notcontains $_.Name } | Remove-Item -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
"apps=$($apps.Count) folders=$($folders.Count) icons=$(($apps | Where-Object { $_.icon }).Count)"
if ($failed) { "warnings:"; $failed }
