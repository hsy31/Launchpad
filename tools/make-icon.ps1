# 生成 Launchpad 图标(多尺寸 .ico) + 桌面快捷方式
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
# 注意：资源管理器的图标缓存按「图标文件路径 + 尺寸」缓存，同名覆盖不会刷新，
# 所以改图标时换个文件名（launchpad-icon-2.ico …）最省事。
# 另外旧位置 D:\dsh 带 Low Mandatory Level 标签，shell 解析快捷方式图标时读不到，
# 所以真正给快捷方式用的是 %LOCALAPPDATA%\Launchpad 下的副本（启动台已搬到 D:\app-launcher）。
$ico   = Join-Path $root 'public\launchpad-icon.ico'
$icoPub = Join-Path $env:LOCALAPPDATA 'Launchpad\launchpad.ico'

Add-Type -AssemblyName System.Drawing

$draw = @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public static class BrandIcon
{
    static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static GraphicsPath Hexagon(PointF c, float r)
    {
        var p = new GraphicsPath();
        var pts = new PointF[6];
        for (int i = 0; i < 6; i++)
        {
            double a = Math.PI / 180 * (60 * i - 90);
            pts[i] = new PointF((float)(c.X + r * Math.Cos(a)), (float)(c.Y + r * Math.Sin(a)));
        }
        p.AddPolygon(pts);
        return p;
    }

    // 以 size 为基准等比绘制，小尺寸下加粗描边，避免 16px 时糊成一块
    public static Bitmap Render(int s)
    {
        float k = s / 256f;
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            float m = Math.Max(1f, 4f * k);
            var rect = new RectangleF(m, m, s - 2 * m, s - 2 * m);
            using (var path = RoundRect(rect, 60f * k))
            {
                using (var lg = new LinearGradientBrush(rect, Color.FromArgb(255, 24, 32, 52), Color.FromArgb(255, 8, 11, 18), 60f))
                    g.FillPath(lg, path);
                using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255), Math.Max(1f, 2f * k)))
                    g.DrawPath(pen, path);
            }

            var center = new PointF(s / 2f, s / 2f + 2f * k);
            using (var glow = new SolidBrush(Color.FromArgb(26, 110, 168, 255)))
                g.FillEllipse(glow, center.X - 88 * k, center.Y - 88 * k, 176 * k, 176 * k);

            float outerW = Math.Max(1.6f, 10f * k);
            using (var outer = Hexagon(center, 78f * k))
            using (var pen = new Pen(Color.FromArgb(255, 122, 176, 255), outerW))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, outer);
            }

            if (s >= 32)
            {
                using (var inner = Hexagon(center, 40f * k))
                using (var pen = new Pen(Color.FromArgb(150, 160, 200, 255), Math.Max(1.2f, 6f * k)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, inner);
                }
            }
        }
        return bmp;
    }
}
'@
Add-Type -TypeDefinition $draw -ReferencedAssemblies System.Drawing

# 多尺寸载荷：16/24/32/48/64 用 DIB(BMP)，128/256 用 PNG
# 只放 PNG 的话，资源管理器解析快捷方式的图标位置时会失败（显示成空白文档图标）
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$payloads = @()
foreach ($s in $sizes) {
    $bmp = [BrandIcon]::Render($s)
    $ms = New-Object IO.MemoryStream
    if ($s -ge 128) {
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    } else {
        # --- DIB：BITMAPINFOHEADER(40) + BGRA 自底向上 + AND 掩码 ---
        $bw2 = New-Object IO.BinaryWriter($ms)
        $bw2.Write([UInt32]40)
        $bw2.Write([Int32]$s)
        $bw2.Write([Int32]($s * 2))
        $bw2.Write([UInt16]1)
        $bw2.Write([UInt16]32)
        $bw2.Write([UInt32]0)
        $bw2.Write([UInt32]($s * $s * 4))
        $bw2.Write([Int32]0); $bw2.Write([Int32]0)
        $bw2.Write([UInt32]0); $bw2.Write([UInt32]0)

        $rect = New-Object Drawing.Rectangle 0, 0, $s, $s
        $data = $bmp.LockBits($rect, [Drawing.Imaging.ImageLockMode]::ReadOnly, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        try {
            $buf = New-Object byte[] ($data.Stride * $s)
            [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $buf, 0, $buf.Length)
            for ($y = $s - 1; $y -ge 0; $y--) { $bw2.Write($buf, $y * $data.Stride, $s * 4) }
        } finally { $bmp.UnlockBits($data) }

        $maskStride = [Math]::Floor(($s + 31) / 32) * 4
        $bw2.Write((New-Object byte[] ($maskStride * $s)))
        $bw2.Flush()
    }
    $payloads += , @{ size = $s; bytes = $ms.ToArray() }
    $bmp.Dispose(); $ms.Dispose()
}

# 组装 ICO
$out = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter($out)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($p in $payloads) {
    $d = [byte]($(if ($p.size -ge 256) { 0 } else { $p.size }))
    $bw.Write($d); $bw.Write($d)
    $bw.Write([Byte]0); $bw.Write([Byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$p.bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $p.bytes.Length
}
foreach ($p in $payloads) { $bw.Write($p.bytes) }
$bw.Flush()
[IO.File]::WriteAllBytes($ico, $out.ToArray())
$bw.Dispose(); $out.Dispose()

# 复制一份到 shell 能读到的位置（普通完整性级别），快捷方式指向它
$icoDir = Split-Path -Parent $icoPub
if (-not (Test-Path $icoDir)) { New-Item -ItemType Directory -Path $icoDir -Force | Out-Null }
Copy-Item $ico $icoPub -Force

# 桌面根目录快捷方式
$vbs = Join-Path $root 'tools\launch.vbs'
$lnkPath = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Launchpad 启动台.lnk'
$sh = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut($lnkPath)
$lnk.TargetPath = "$env:WINDIR\System32\wscript.exe"
$lnk.Arguments = "`"$vbs`""
$lnk.WorkingDirectory = $root
$lnk.IconLocation = "$icoPub,0"
$lnk.Description = 'Launchpad — 本机应用启动台（41 个应用）'
$lnk.WindowStyle = 1
$lnk.Save()

"ico   = $ico ($((Get-Item $ico).Length) bytes, $($sizes.Count) sizes)"
"pub   = $icoPub"
"lnk   = $lnkPath"
"icon  = $((New-Object -ComObject WScript.Shell).CreateShortcut($lnkPath).IconLocation)"
