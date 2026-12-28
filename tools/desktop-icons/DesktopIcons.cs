using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// Command-line helper for Launchpad's status-bar toggle.
// "hide" keeps the real Launchpad desktop shortcut visible and sets
// FILE_ATTRIBUTE_HIDDEN on every other ordinary item on the user's Desktop.
// "show" reveals ALL of them again, including ones hidden by an older cleanup,
// and restores the This PC desktop icon. Read-only Public Desktop shortcuts
// are represented by visible copies on the user's Desktop. Internal items such
// as desktop.ini and dot-prefixed state folders are never touched. It never
// moves or deletes desktop files.
internal static class DesktopIcons
{
    private const uint WmCommand = 0x0111;
    private const int ToggleDesktopIcons = 0x7402;
    private const uint SmtoAbortIfHung = 0x0002;
    private const int LvmGetItemCount = 0x1004;
    private const int ShcneAttributes = 0x00000800;
    private const uint ShcnfPathw = 0x0005;
    private const uint ShcnfFlushNoWait = 0x3000;
    private const string AdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string ManifestHeader = "launchpad-desktop-icons-v2";
    private const string ThisPcClsid = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    private static readonly string[] ThisPcKeys = new string[]
    {
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\ClassicStartMenu",
    };
    private static readonly string AppRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
    private static readonly string ManifestPath = Path.Combine(AppRoot, "state", "desktop-icons-hidden.tsv");

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private sealed class Entry
    {
        public string Path;
        public FileAttributes Attributes;
        public Entry(string path, FileAttributes attributes)
        {
            Path = path;
            Attributes = attributes;
        }
    }

    private static IntPtr FindDesktopDefView()
    {
        IntPtr progman = FindWindow("Progman", null);
        IntPtr direct = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (direct != IntPtr.Zero) return direct;

        // Wallpaper slideshow / some Explorer builds host the same view under WorkerW.
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
        {
            IntPtr child = FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (child != IntPtr.Zero)
            {
                found = child;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static IntPtr FindDesktopList()
    {
        IntPtr view = FindDesktopDefView();
        return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }

    private static int? ReadDesktopItemCount()
    {
        IntPtr list = FindDesktopList();
        if (list == IntPtr.Zero) return null;
        return unchecked((int)SendMessage(list, LvmGetItemCount, IntPtr.Zero, IntPtr.Zero).ToInt64());
    }

    private static int ReadRegistryHidden()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AdvancedKey))
            {
                if (key == null) return -1;
                object value = key.GetValue("HideIcons");
                if (value is int) return (int)value == 0 ? 0 : 1;
                return -1;
            }
        }
        catch
        {
            return -1;
        }
    }

    private static bool IsThisPcHidden()
    {
        foreach (string keyPath in ThisPcKeys)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath))
            {
                if (key == null) continue;
                object value = key.GetValue(ThisPcClsid);
                if (value != null && Convert.ToInt32(value) != 0) return true;
            }
        }
        return false;
    }

    private static bool SetThisPcHidden(bool hidden)
    {
        bool changed = false;
        foreach (string keyPath in ThisPcKeys)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                if (key == null) throw new InvalidOperationException("无法打开「此电脑」图标的显示设置");
                object old = key.GetValue(ThisPcClsid);
                int have = old == null ? 0 : Convert.ToInt32(old);
                int want = hidden ? 1 : 0;
                if (have != want)
                {
                    key.SetValue(ThisPcClsid, want, RegistryValueKind.DWord);
                    changed = true;
                }
            }
        }
        if (changed)
        {
            try { SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero); }
            catch { /* Explorer also notices registry changes by itself. */ }
        }
        return changed;
    }

    private static bool GetGlobalHidden(out bool? listVisible, out int registryHidden)
    {
        IntPtr list = FindDesktopList();
        listVisible = list == IntPtr.Zero ? (bool?)null : IsWindowVisible(list);
        registryHidden = ReadRegistryHidden();
        if (registryHidden >= 0) return registryHidden == 1;
        if (listVisible.HasValue) return !listVisible.Value;
        throw new InvalidOperationException("无法读取 Windows 桌面图标状态");
    }

    private static bool EnsureGlobalVisible(out bool? listVisible, out int registryHidden)
    {
        bool hidden = GetGlobalHidden(out listVisible, out registryHidden);
        if (!hidden) return false;

        IntPtr view = FindDesktopDefView();
        if (view == IntPtr.Zero) throw new InvalidOperationException("找不到 Windows 桌面图标区域");
        IntPtr result;
        IntPtr ok = SendMessageTimeout(view, WmCommand, new IntPtr(ToggleDesktopIcons), IntPtr.Zero,
            SmtoAbortIfHung, 3000, out result);
        if (ok == IntPtr.Zero)
        {
            int code = Marshal.GetLastWin32Error();
            throw new InvalidOperationException(code == 1460 || code == 0
                ? "Windows 桌面没有及时响应，请稍后再试"
                : "Windows 拒绝了显示桌面图标的请求（错误 " + code + "）");
        }
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 2000)
        {
            hidden = GetGlobalHidden(out listVisible, out registryHidden);
            if (!hidden) return true;
            Thread.Sleep(40);
        }
        throw new InvalidOperationException("Windows 桌面没有恢复图标显示区域");
    }

    private static string[] GetDesktopDirectories()
    {
        List<string> dirs = new List<string>();
        foreach (Environment.SpecialFolder folder in new Environment.SpecialFolder[]
                 { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
        {
            string dir = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            dir = Path.GetFullPath(dir).TrimEnd('\\');
            bool exists = false;
            foreach (string existing in dirs)
                if (string.Equals(existing, dir, StringComparison.OrdinalIgnoreCase)) exists = true;
            if (!exists) dirs.Add(dir);
        }
        return dirs.ToArray();
    }

    // Only the signed-in user's Desktop is writable with normal privileges.
    // C:\Users\Public\Desktop shortcuts are owned by Administrators and usually
    // have Hidden set (read-only for INTERACTIVE). Their visible copies live on
    // the user's Desktop and are managed here; the originals are left untouched.
    private static string[] GetManagedDesktopDirectories()
    {
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            throw new DirectoryNotFoundException("找不到当前用户的桌面文件夹");
        return new string[] { Path.GetFullPath(dir).TrimEnd('\\') };
    }

    private static bool IsLaunchpadShortcut(string path)
    {
        string name = Path.GetFileName(path);
        return string.Equals(name, "启动台.lnk", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "Launchpad.lnk", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDirectDesktopChild(string path, out string fullPath)
    {
        fullPath = null;
        try
        {
            if (string.IsNullOrEmpty(path)) return false;
            fullPath = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(parent)) return false;
            foreach (string dir in GetDesktopDirectories())
                if (string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), parent.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        catch
        {
            fullPath = null;
        }
        return false;
    }

    private static List<Entry> ReadManifest()
    {
        if (!File.Exists(ManifestPath)) return null;
        try
        {
            string[] lines = File.ReadAllLines(ManifestPath, new UTF8Encoding(false));
            if (lines.Length == 0 || lines[0] != ManifestHeader)
                throw new InvalidDataException("文件头不正确");
            List<Entry> entries = new List<Entry>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                string[] parts = lines[i].Split('\t');
                if (parts.Length != 2) throw new InvalidDataException("记录格式不正确");
                int attrs = Convert.ToInt32(parts[0], 16);
                string path = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
                string full;
                if (!IsDirectDesktopChild(path, out full)) throw new InvalidDataException("记录指向了桌面以外的位置");
                if (seen.Add(full)) entries.Add(new Entry(full, (FileAttributes)attrs));
            }
            return entries;
        }
        catch (Exception e)
        {
            throw new InvalidOperationException("桌面图标隐藏记录损坏，无法继续操作：" + e.Message);
        }
    }

    private static void WriteManifest(List<Entry> entries)
    {
        string dir = Path.GetDirectoryName(ManifestPath);
        Directory.CreateDirectory(dir);
        StringBuilder b = new StringBuilder();
        b.Append(ManifestHeader).Append('\n');
        foreach (Entry entry in entries)
        {
            b.Append(((int)entry.Attributes).ToString("X8")).Append('\t')
             .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(entry.Path))).Append('\n');
        }
        string tmp = ManifestPath + ".tmp";
        File.WriteAllText(tmp, b.ToString(), new UTF8Encoding(false));
        if (File.Exists(ManifestPath)) File.Replace(tmp, ManifestPath, null);
        else File.Move(tmp, ManifestPath);
    }

    private static void DeleteManifest()
    {
        if (File.Exists(ManifestPath)) File.Delete(ManifestPath);
    }

    private static void NotifyAttributes(string path)
    {
        try { SHChangeNotify(ShcneAttributes, ShcnfPathw | ShcnfFlushNoWait, path, IntPtr.Zero); }
        catch { /* Explorer also receives the attribute change from the filesystem. */ }
    }

    // Shell/system bookkeeping (desktop.ini, dot-prefixed app state) is never a
    // desktop icon and must keep its attributes. Everything else is an ordinary
    // item, whether an older cleanup had hidden it or not.
    private static bool IsInfrastructureItem(string path, FileAttributes attrs)
    {
        string name = Path.GetFileName(path);
        if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith(".", StringComparison.Ordinal)) return true;
        return (attrs & FileAttributes.System) != 0;
    }

    // All ordinary desktop items from both desktop folders, including items
    // that currently carry FILE_ATTRIBUTE_HIDDEN and including Launchpad itself.
    private static List<Entry> ScanDesktopItems()
    {
        List<Entry> items = new List<Entry>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in GetManagedDesktopDirectories())
        {
            foreach (string raw in Directory.EnumerateFileSystemEntries(dir))
            {
                string path = Path.GetFullPath(raw);
                if (!seen.Add(path)) continue;
                FileAttributes attrs;
                try { attrs = File.GetAttributes(path); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                if (IsInfrastructureItem(path, attrs)) continue;
                items.Add(new Entry(path, attrs));
            }
        }
        return items;
    }

    private static List<Entry> HideItems(List<Entry> candidates)
    {
        List<Entry> applied = new List<Entry>();
        try
        {
            foreach (Entry candidate in candidates)
            {
                FileAttributes current = File.GetAttributes(candidate.Path);
                if ((current & FileAttributes.Hidden) != 0) continue;
                File.SetAttributes(candidate.Path, current | FileAttributes.Hidden);
                applied.Add(new Entry(candidate.Path, current));
                NotifyAttributes(candidate.Path);
            }
            return applied;
        }
        catch
        {
            RestoreAttributes(applied);
            throw;
        }
    }

    private static void RestoreAttributes(List<Entry> entries)
    {
        List<string> failed = new List<string>();
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            Entry entry = entries[i];
            try
            {
                if (!File.Exists(entry.Path) && !Directory.Exists(entry.Path)) continue;
                FileAttributes current = File.GetAttributes(entry.Path);
                if ((current & FileAttributes.Hidden) != 0)
                {
                    File.SetAttributes(entry.Path, current & ~FileAttributes.Hidden);
                    NotifyAttributes(entry.Path);
                }
            }
            catch (Exception e)
            {
                failed.Add(Path.GetFileName(entry.Path) + "：" + e.Message);
            }
        }
        if (failed.Count > 0) throw new InvalidOperationException("有桌面图标未能恢复：" + string.Join("；", failed.ToArray()));
    }

    private static int CountVisibleLaunchpadShortcuts()
    {
        int count = 0;
        foreach (string dir in GetDesktopDirectories())
        {
            foreach (string name in new string[] { "启动台.lnk", "Launchpad.lnk" })
            {
                string path = Path.Combine(dir, name);
                try
                {
                    if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.Hidden) == 0) count++;
                }
                catch { /* Item disappeared during the check. */ }
            }
        }
        return count;
    }

    private static int CountVisibleDesktopItems()
    {
        int count = 0;
        foreach (Entry entry in ScanDesktopItems())
            if ((entry.Attributes & FileAttributes.Hidden) == 0) count++;
        return count;
    }

    private static int CountHiddenDesktopItems()
    {
        int count = 0;
        foreach (Entry entry in ScanDesktopItems())
            if ((entry.Attributes & FileAttributes.Hidden) != 0) count++;
        return count;
    }

    private static void WaitForDesktopCount(int expected, bool atLeast)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 2200)
        {
            int? count = ReadDesktopItemCount();
            if (count.HasValue && (count.Value == expected || (atLeast && count.Value >= expected))) return;
            Thread.Sleep(45);
        }
    }

    private static string JsonString(string text)
    {
        StringBuilder b = new StringBuilder("\"");
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': b.Append("\\\\"); break;
                case '"': b.Append("\\\""); break;
                case '\n': b.Append("\\n"); break;
                case '\r': b.Append("\\r"); break;
                case '\t': b.Append("\\t"); break;
                default:
                    if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4"));
                    else b.Append(c);
                    break;
            }
        }
        return b.Append('"').ToString();
    }

    private static string Bool(bool value) { return value ? "true" : "false"; }

    private static string BuildStatus(string action, bool changed)
    {
        List<Entry> manifest = ReadManifest();
        bool? listVisible;
        int registryHidden;
        bool globalHidden = GetGlobalHidden(out listVisible, out registryHidden);
        bool thisPcHidden = IsThisPcHidden();
        int hiddenItems = CountHiddenDesktopItems();
        bool hidden = manifest != null || globalHidden || thisPcHidden || hiddenItems > 0;
        string mode = manifest != null ? "hide-others" :
            globalHidden ? "legacy-all-hidden" :
            (thisPcHidden || hiddenItems > 0) ? "partial-hidden" : "normal";
        int kept = CountVisibleLaunchpadShortcuts();
        bool launchpadVisible = !globalHidden && kept > 0;
        int? items = ReadDesktopItemCount();
        string listJson = listVisible.HasValue ? Bool(listVisible.Value) : "null";
        string itemJson = items.HasValue ? items.Value.ToString() : "null";
        return "{\"ok\":true,\"action\":" + JsonString(action) +
            ",\"hidden\":" + Bool(hidden) + ",\"visible\":" + Bool(!hidden) +
            ",\"changed\":" + Bool(changed) + ",\"listVisible\":" + listJson +
            ",\"registryHidden\":" + registryHidden.ToString() +
            ",\"mode\":" + JsonString(mode) + ",\"managedCount\":" + (manifest == null ? 0 : manifest.Count) +
            ",\"launchpadVisible\":" + Bool(launchpadVisible) + ",\"desktopItems\":" + itemJson +
            ",\"thisPcVisible\":" + Bool(!thisPcHidden) + ",\"hiddenItemCount\":" + hiddenItems +
            ",\"allVisible\":" + Bool(!globalHidden && !thisPcHidden && hiddenItems == 0) + "}";
    }

    private static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            string action = args.Length == 0 ? "status" : args[0].ToLowerInvariant();
            if (action != "status" && action != "hide" && action != "show")
                throw new ArgumentException("未知操作：" + action);

            bool changed = false;
            if (action == "hide")
            {
                List<Entry> manifest = ReadManifest();
                Dictionary<string, FileAttributes> oldOriginals = new Dictionary<string, FileAttributes>(StringComparer.OrdinalIgnoreCase);
                if (manifest != null)
                    foreach (Entry entry in manifest) oldOriginals[entry.Path] = entry.Attributes;
                string previousManifest = File.Exists(ManifestPath)
                    ? File.ReadAllText(ManifestPath, new UTF8Encoding(false)) : null;
                bool? ignoredList;
                int ignoredRegistry;
                bool wasGloballyHidden = GetGlobalHidden(out ignoredList, out ignoredRegistry);
                bool wasThisPcHidden = IsThisPcHidden();
                bool thisPcChanged = false;
                List<Entry> applied = new List<Entry>();
                List<Entry> nextManifest = new List<Entry>();
                try
                {
                    // Hide every ordinary desktop item, INCLUDING the real
                    // Launchpad shortcut. Include items that were already hidden
                    // by an old cleanup, so "show" can bring ALL of them back later.
                    foreach (Entry item in ScanDesktopItems())
                    {
                        FileAttributes current = File.GetAttributes(item.Path);
                        FileAttributes original;
                        if (!oldOriginals.TryGetValue(item.Path, out original)) original = current;
                        nextManifest.Add(new Entry(item.Path, original));
                        if ((current & FileAttributes.Hidden) == 0)
                        {
                            File.SetAttributes(item.Path, current | FileAttributes.Hidden);
                            applied.Add(new Entry(item.Path, current));
                            NotifyAttributes(item.Path);
                            changed = true;
                        }
                    }
                    if (manifest == null || manifest.Count != nextManifest.Count) changed = true;
                    WriteManifest(nextManifest);
                    if (EnsureGlobalVisible(out ignoredList, out ignoredRegistry)) changed = true;
                    if (SetThisPcHidden(true))
                    {
                        thisPcChanged = true;
                        changed = true;
                    }
                }
                catch
                {
                    try { RestoreAttributes(applied); } catch { /* Keep the original failure. */ }
                    try
                    {
                        if (previousManifest == null) DeleteManifest();
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath));
                            File.WriteAllText(ManifestPath, previousManifest, new UTF8Encoding(false));
                        }
                    }
                    catch { /* Best-effort journal rollback. */ }
                    if (thisPcChanged)
                    {
                        try { SetThisPcHidden(wasThisPcHidden); } catch { /* Best-effort registry rollback. */ }
                    }
                    throw;
                }
                WaitForDesktopCount(CountVisibleDesktopItems(), false);
            }
            else if (action == "show")
            {
                List<Entry> manifest = ReadManifest();
                bool hadManifest = manifest != null;
                List<Entry> remaining = new List<Entry>();
                List<string> errors = new List<string>();
                // "show" means ALL desktop icons, not only the ones this cycle
                // touched. Clear Hidden from every ordinary item in both desktop
                // folders (including shortcuts/folders hidden by older cleanups).
                foreach (Entry item in ScanDesktopItems())
                {
                    try
                    {
                        FileAttributes current = File.GetAttributes(item.Path);
                        if ((current & FileAttributes.Hidden) != 0)
                        {
                            File.SetAttributes(item.Path, current & ~FileAttributes.Hidden);
                            NotifyAttributes(item.Path);
                            changed = true;
                        }
                    }
                    catch (Exception e)
                    {
                        remaining.Add(new Entry(item.Path, item.Attributes));
                        errors.Add(Path.GetFileName(item.Path) + "：" + e.Message);
                    }
                }
                if (errors.Count > 0)
                {
                    if (remaining.Count > 0) WriteManifest(remaining);
                    throw new InvalidOperationException("有桌面图标未能恢复：" + string.Join("；", errors.ToArray()));
                }
                DeleteManifest();
                if (hadManifest) changed = true;
                bool? listVisible;
                int registryHidden;
                if (EnsureGlobalVisible(out listVisible, out registryHidden)) changed = true;
                if (SetThisPcHidden(false)) changed = true;
                WaitForDesktopCount(CountVisibleDesktopItems(), true);
            }

            Console.WriteLine(BuildStatus(action, changed));
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine("{\"ok\":false,\"error\":" + JsonString(e.Message) + "}");
            return 1;
        }
    }
}
