param(
  [string]$ProcessName = '',
  [string]$Title = '',
  [int]$TimeoutMs = 12000
)

# Wait for a window matching ProcessName (preferred) or Title, then bring it to the
# foreground. Used after /api/launch so a click in the launcher never looks like a
# no-op: an already-running app gets its minimized/hidden window restored, and a
# freshly started app cannot stay buried behind the launcher window.

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class FocusWin {
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
  [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr h, bool alt);
}
"@

function Find-Target {
  if ($ProcessName) {
    $hit = @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue |
      Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } |
      ForEach-Object { @{ Handle = $_.MainWindowHandle; Text = $_.MainWindowTitle } })
    if ($hit.Count -gt 0) { return $hit[0] }
  }
  if ($Title) {
    $hit = @(Get-Process -ErrorAction SilentlyContinue |
      Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero -and $_.MainWindowTitle -like "*$Title*" } |
      ForEach-Object { @{ Handle = $_.MainWindowHandle; Text = $_.MainWindowTitle } })
    if ($hit.Count -gt 0) { return $hit[0] }
  }
  return $null
}

$deadline = (Get-Date).AddMilliseconds($TimeoutMs)
$target = $null
while ((Get-Date) -lt $deadline -and -not $target) {
  $target = Find-Target
  if (-not $target) { Start-Sleep -Milliseconds 300 }
}
if (-not $target) { exit 1 }

$h = [IntPtr]$target.Handle
if ([FocusWin]::IsIconic($h)) { [void][FocusWin]::ShowWindow($h, 9) }   # SW_RESTORE
[void][FocusWin]::ShowWindow($h, 5)                                     # SW_SHOW
Start-Sleep -Milliseconds 120

if ([FocusWin]::GetForegroundWindow() -ne $h) {
  $fg = [FocusWin]::GetForegroundWindow()
  $fgThread = [FocusWin]::GetWindowThreadProcessId($fg, [IntPtr]::Zero)
  $myThread = [FocusWin]::GetCurrentThreadId()
  if ($fgThread -ne 0 -and $fgThread -ne $myThread) {
    [void][FocusWin]::AttachThreadInput($myThread, $fgThread, $true)
  }
  [void][FocusWin]::BringWindowToTop($h)
  [void][FocusWin]::SetForegroundWindow($h)
  [void][FocusWin]::SetFocus($h)
  if ($fgThread -ne 0 -and $fgThread -ne $myThread) {
    [void][FocusWin]::AttachThreadInput($myThread, $fgThread, $false)
  }
  Start-Sleep -Milliseconds 80
  if ([FocusWin]::GetForegroundWindow() -ne $h) {
    [FocusWin]::SwitchToThisWindow($h, $true)
  }
}
exit 0
