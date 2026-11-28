# Lists every console host with the process that owns it (to find idle windows our scripts left open).
$all = Get-CimInstance Win32_Process
$byId = @{}; foreach ($p in $all) { $byId[[int]$p.ProcessId] = $p }
foreach ($c in ($all | Where-Object { $_.Name -eq 'conhost.exe' })) {
  $o = $byId[[int]$c.ParentProcessId]
  $cmd = if ($o -and $o.CommandLine) { $o.CommandLine.Substring(0, [Math]::Min(120, $o.CommandLine.Length)) } else { '' }
  "{0} <- {1} {2} | {3}" -f $c.ProcessId, $c.ParentProcessId, $(if ($o) { $o.Name } else { '?' }), $cmd
}
