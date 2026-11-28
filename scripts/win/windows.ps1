Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class V { public delegate bool E(IntPtr h, IntPtr l);
 [DllImport("user32.dll")] public static extern bool EnumWindows(E f, IntPtr l);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n); }
"@
$script:o = New-Object System.Collections.ArrayList
[V]::EnumWindows({ param($h,$l) $sb = New-Object System.Text.StringBuilder 256; [void][V]::GetWindowText($h,$sb,256)
  if ($sb.ToString() -like 'Terraria*' -or $sb.ToString() -like '*dotnet*' -or $sb.ToString() -like '*cmd*') { $p=[uint32]0; [void][V]::GetWindowThreadProcessId($h,[ref]$p); [void]$script:o.Add("$p visible=$([V]::IsWindowVisible($h)) $($sb.ToString())") }
  return $true }, [IntPtr]::Zero) | Out-Null
$script:o
