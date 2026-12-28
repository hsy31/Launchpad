# 用资源管理器同一套（IShellItemImageFactory）把任意文件/文件夹/CLSID 的图标导出成 PNG
# 用法: powershell -ExecutionPolicy Bypass -File tools\extract-icon.ps1 -Path "E:\Weixin\Weixin.exe" -Out "D:\tmp\wechat.png" [-Size 256]
param(
  [Parameter(Mandatory = $true)][string]$Path,
  [Parameter(Mandatory = $true)][string]$Out,
  [int]$Size = 256
)

$ErrorActionPreference = 'Stop'

$src = @'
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

Add-Type -TypeDefinition $src -ReferencedAssemblies PresentationCore, WindowsBase, System.Xaml

$dir = Split-Path -Parent $Out
if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
$r = [ShellExtract]::Save($Path, $Out, $Size)
"$Path -> $Out ($r)"
