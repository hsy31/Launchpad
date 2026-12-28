# 桌面整理助手：隐藏/恢复桌面项目，以及隐藏「此电脑」虚拟图标
#   -Mode hide      隐藏桌面上除启动台快捷方式以外的所有项目
#   -Mode show      还原 -Mode hide 隐藏过的项目（读 data\desktop-hidden.json）
#   -ThisPC hide    隐藏桌面的「此电脑」图标
#   -ThisPC show    恢复桌面的「此电脑」图标
#   -List           只打印当前状态
# 不带参数运行不会改动任何东西。
param(
  [ValidateSet('hide', 'show')][string]$Mode,
  [ValidateSet('hide', 'show')][string]$ThisPC,
  [switch]$List
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$desktop = [Environment]::GetFolderPath('Desktop')
$stateFile = Join-Path $root 'data\desktop-hidden.json'
$Hidden = [IO.FileAttributes]::Hidden
$ThisPcClsid = '{20D04FE0-3AEA-1069-A2D8-08002B30309D}'

function Test-Hidden($item) { [bool]($item.Attributes -band [IO.FileAttributes]::Hidden) }

# 启动台快捷方式永远不隐藏（名字可能被改过，按关键字判断）
function Test-Keeper([string]$name) {
  if ($name -eq 'desktop.ini') { return $true }
  return ($name -like '*启动台*') -or ($name -like '*Launchpad*')
}

function Get-DesktopItems {
  Get-ChildItem -LiteralPath $desktop -Force -ErrorAction SilentlyContinue |
    Where-Object { -not (Test-Keeper $_.Name) }
}

function Send-Refresh {
  $sig = '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);'
  try {
    Add-Type -MemberDefinition $sig -Name ShellNotify -Namespace Win32 -ErrorAction Stop | Out-Null
    [Win32.ShellNotify]::SHChangeNotify(0x8000000, 0x1000, [IntPtr]::Zero, [IntPtr]::Zero)
  } catch { }
}

function Set-ThisPcIcon([bool]$hidden) {
  $paths = @(
    'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel',
    'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\ClassicStartMenu'
  )
  foreach ($k in $paths) {
    if (-not (Test-Path $k)) { New-Item -Path $k -Force | Out-Null }
    New-ItemProperty -Path $k -Name $ThisPcClsid -PropertyType DWord -Value ([int]$hidden) -Force | Out-Null
  }
  Send-Refresh
  if ($hidden) { '桌面「此电脑」图标已隐藏。' } else { '桌面「此电脑」图标已恢复。' }
}

if ($List) {
  Get-ChildItem -LiteralPath $desktop -Force -ErrorAction SilentlyContinue |
    Select-Object Name, @{ n = 'Hidden'; e = { Test-Hidden $_ } }, @{ n = 'Type'; e = { if ($_.PSIsContainer) { 'dir' } else { 'file' } } } |
    Format-Table -AutoSize
  $v = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel' -ErrorAction SilentlyContinue).$ThisPcClsid
  "此电脑桌面图标: " + $(if ($v -eq 1) { '已隐藏' } else { '显示中' })
  return
}

if ($ThisPC) { Set-ThisPcIcon ($ThisPC -eq 'hide') }

if ($Mode -eq 'hide') {
  $records = @()
  foreach ($item in Get-DesktopItems) {
    if (Test-Hidden $item) { continue }
    $records += [pscustomobject]@{ name = $item.Name; path = $item.FullName }
    $item.Attributes = $item.Attributes -bor $Hidden
  }

  if ($records.Count -gt 0) {
    $old = @()
    if (Test-Path -LiteralPath $stateFile) {
      try { $old = @(Get-Content -LiteralPath $stateFile -Raw -Encoding UTF8 | ConvertFrom-Json) } catch { $old = @() }
    }
    $merged = @($old + $records) | Group-Object path | ForEach-Object { $_.Group[0] }
    [IO.File]::WriteAllText($stateFile, (ConvertTo-Json -InputObject @($merged) -Depth 4), (New-Object Text.UTF8Encoding($false)))
  }

  Send-Refresh
  "已隐藏 $($records.Count) 项，桌面只留启动台快捷方式。"
  $records | ForEach-Object { "  · $($_.name)" }
}
elseif ($Mode -eq 'show') {
  if (-not (Test-Path -LiteralPath $stateFile)) { throw "没有找到隐藏记录：$stateFile" }
  $records = @(Get-Content -LiteralPath $stateFile -Raw -Encoding UTF8 | ConvertFrom-Json)
  $count = 0
  foreach ($r in $records) {
    $full = [IO.Path]::Combine($desktop, $r.name)
    if (Test-Path -LiteralPath $full) {
      $item = Get-Item -LiteralPath $full -Force
      $item.Attributes = $item.Attributes -band (-bnot $Hidden)
      $count++
    }
  }
  Remove-Item -LiteralPath $stateFile -Force
  Send-Refresh
  "已还原 $count 项。"
}
elseif (-not $ThisPC) {
  '用法：-Mode hide|show（桌面项目）、-ThisPC hide|show（此电脑图标）、-List（看状态）'
}
