<#
Test helper: start a Debug build with its own settings folder, size its window, and save a picture of it.
  .\tools\shot-window.ps1 -Exe path\DiscusDesktop.App.exe -Data C:\temp\disc-test -Out C:\temp\shot.png -Width 1280 -Height 800
Never points at the real settings folder; the caller copies what it needs into -Data first.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Data,
    [Parameter(Mandatory)][string]$Out,
    [int]$Width = 1280, [int]$Height = 800, [int]$Wait = 8,
    [string[]]$Click = @(),
    [switch]$Keep
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class ShotWin {
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@
[ShotWin]::SetProcessDPIAware() | Out-Null # sizes and clicks in real pixels
$env:DISCUS_SETTINGS_DIR = $Data
$env:DISCUS_CRED_PREFIX = "DiscusShotTest:"
$env:DISCUS_SHORTCUT_DIR = Join-Path $Data "shortcuts"
$env:DISCUS_UPDATE_DIR = Join-Path $Data "updates"
$env:DISCUS_VOLUME = "0"
$p = Start-Process $Exe -PassThru
for ($i = 0; $i -lt 60 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh() }
$h = $p.MainWindowHandle
[ShotWin]::MoveWindow($h, 20, 20, $Width, $Height, $true) | Out-Null
Start-Sleep -Seconds $Wait
if ($Click) {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    # the first click on a window in the background only brings it forward: spend it on the title bar
    $t = New-Object ShotWin+RECT; [ShotWin]::GetWindowRect($h, [ref]$t) | Out-Null
    [ShotWin]::SetCursorPos($t.L + 400, $t.T + 12) | Out-Null
    [ShotWin]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [ShotWin]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 1
    foreach ($name in $Click) {
        $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
        $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        $inMenu = $false
        if (-not $el) {
            # a menu opens in a window of its own
            $byProc = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $p.Id
            foreach ($w in [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $byProc)) {
                if (-not $el) { $el = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond); $inMenu = $true }
            }
        }
        if (-not $el) { "no element named $name"; continue }
        # a real mouse click, so Click handlers run as they do for a person
        if (-not $inMenu) { [ShotWin]::SetForegroundWindow($h) | Out-Null }
        $b = $el.Current.BoundingRectangle
        [ShotWin]::SetCursorPos([int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2)) | Out-Null
        [ShotWin]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [ShotWin]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Seconds 3
    }
}
$r = New-Object ShotWin+RECT
[ShotWin]::GetWindowRect($h, [ref]$r) | Out-Null
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$dc = $g.GetHdc(); [ShotWin]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc)
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
if (-not $Keep) { $p.CloseMainWindow() | Out-Null; Start-Sleep 2; if (-not $p.HasExited) { $p.Kill() } }
"saved $Out (pid $($p.Id))"
