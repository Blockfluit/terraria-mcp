# Hides every window (game window and console) of the dev/test instances: tModLoader processes started with
# -tmlsavedirectory. The main game (instance 0) is never touched. -Show makes them visible again (debugging).
param([switch]$Show)
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class H { public delegate bool E(IntPtr h, IntPtr l);
 [DllImport("user32.dll")] public static extern bool EnumWindows(E f, IntPtr l);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd); }
"@
$dev = @{}
Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'dotnet.exe' -and $_.CommandLine -like '*tModLoader.dll*' -and $_.CommandLine -like '*-tmlsavedirectory*' } |
  ForEach-Object { $dev[[uint32]$_.ProcessId] = 1 }
$script:n = 0
[H]::EnumWindows({ param($h,$l) $p=[uint32]0; [void][H]::GetWindowThreadProcessId($h,[ref]$p)
  if ($dev.ContainsKey($p)) {
    if ($Show) { if (-not [H]::IsWindowVisible($h)) { [void][H]::ShowWindow($h, 4); $script:n++ } }
    elseif ([H]::IsWindowVisible($h)) { [void][H]::ShowWindow($h, 0); $script:n++ } }
  return $true }, [IntPtr]::Zero) | Out-Null
"dev instances: $($dev.Count), windows $(if ($Show) {'shown'} else {'hidden'}): $script:n"
