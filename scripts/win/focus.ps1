# Keeps launched game instances from stealing the user's focus.
#   focus.ps1 save            -> prints the current foreground window handle
#   focus.ps1 restore -Hwnd H [-HidePid P] [-WaitSec S]
#       waits up to S s for a Terraria window of process P (if given), hides it (dev instances need no UI), and gives
#       the foreground back to window H (the window the user was using before the launch).
param([string]$Mode = "save", [long]$Hwnd = 0, [int]$HidePid = 0, [int]$WaitSec = 120, [switch]$NoHide)
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class F {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
"@
if ($Mode -eq "save") { [long][F]::GetForegroundWindow(); exit 0 }
$found = [IntPtr]::Zero
if ($HidePid -gt 0) {
  $deadline = (Get-Date).AddSeconds($WaitSec)
  while ($found -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline) {
    [F]::EnumWindows({ param($h, $l)
      $p = [uint32]0; [void][F]::GetWindowThreadProcessId($h, [ref]$p)
      if ($p -eq [uint32]$HidePid) { $sb = New-Object System.Text.StringBuilder 256; [void][F]::GetWindowText($h, $sb, 256)
        if ($sb.ToString() -like 'Terraria*') { $script:found = $h } }
      return $true }, [IntPtr]::Zero) | Out-Null
    if ($found -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 500 }
  }
  if ($found -ne [IntPtr]::Zero -and -not $NoHide) { [void][F]::ShowWindow($found, 0) }
}
if ($Hwnd -ne 0) {
  # Windows only lets a process take the foreground in some cases; a synthetic Alt press satisfies that rule.
  [F]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); [F]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
  [void][F]::SetForegroundWindow([IntPtr]$Hwnd)
}
"window: $(if ($found -ne [IntPtr]::Zero) { if ($NoHide) { 'found' } else { 'hidden' } } else { 'not found' }); focus back to $Hwnd"
