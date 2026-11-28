# Lists (or with -Kill closes) console windows left behind by our scripts: conhost.exe processes whose creating
# process has exited and that no running game (tModLoader dotnet.exe) is attached to.
param([switch]$Kill)
$all = Get-CimInstance Win32_Process
$alive = @{}; foreach ($p in $all) { $alive[[int]$p.ProcessId] = $p }
$keep = @{}
foreach ($g in ($all | Where-Object { $_.Name -eq 'dotnet.exe' })) { $keep[[int]$g.ProcessId] = 1; $keep[[int]$g.ParentProcessId] = 1 }
$orphans = $all | Where-Object { $_.Name -eq 'conhost.exe' -and -not $alive.ContainsKey([int]$_.ParentProcessId) -and -not $keep.ContainsKey([int]$_.ParentProcessId) }
foreach ($o in $orphans) {
  "{0} (parent {1} gone) started {2}" -f $o.ProcessId, $o.ParentProcessId, $o.CreationDate
  if ($Kill) { Stop-Process -Id $o.ProcessId -Force -ErrorAction SilentlyContinue }
}
"orphans: $(@($orphans).Count)"
