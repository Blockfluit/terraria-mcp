# Makes the main game's window visible: the main game (instance 0) is launched with a hidden console window, and
# Windows may pass that hidden style on to the game window's first ShowWindow. Shows every top-level window of the
# tModLoader process started without -tmlsavedirectory (the main game); prints what it did.
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
}
"@
$game = Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'dotnet.exe' -and $_.CommandLine -like '*tModLoader.dll*' -and $_.CommandLine -notlike '*-tmlsavedirectory*' } | Select-Object -First 1
if (-not $game) { "no main game process"; exit 1 }
$target = [uint32]$game.ProcessId
$script:out = New-Object System.Collections.ArrayList
[W]::EnumWindows({ param($h, $l)
  $pid2 = [uint32]0; [void][W]::GetWindowThreadProcessId($h, [ref]$pid2)
  if ($pid2 -eq $target) {
    $sb = New-Object System.Text.StringBuilder 256; [void][W]::GetWindowText($h, $sb, 256)
    if ($sb.ToString() -like 'Terraria*') {
      if (-not [W]::IsWindowVisible($h)) { [void][W]::ShowWindow($h, 5); [void]$script:out.Add("shown: $($sb.ToString())") }
      else { [void]$script:out.Add("visible: $($sb.ToString())") }
    }
  }
  return $true }, [IntPtr]::Zero) | Out-Null
if ($script:out.Count -eq 0) { "no Terraria window found for pid $target" } else { $script:out }
