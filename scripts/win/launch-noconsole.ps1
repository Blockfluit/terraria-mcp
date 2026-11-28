# Starts a console program (the dev instances' dotnet tModLoader.dll) without any console window
# (ProcessStartInfo.CreateNoWindow = CREATE_NO_WINDOW). Start-Process -WindowStyle Hidden is ignored when Windows
# Terminal is the default console host: the consoles showed up as terminal windows. Prints the new process id.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$WorkDir, [Parameter(Mandatory)][string]$CmdArgs,
      [string]$EnvName = "", [string]$EnvValue = "")
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $Exe
$psi.Arguments = $CmdArgs
$psi.WorkingDirectory = $WorkDir
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
if ($EnvName) { $psi.EnvironmentVariables[$EnvName] = $EnvValue }
try { $p = [System.Diagnostics.Process]::Start($psi); $p.Id } catch { "launch failed: $($_.Exception.Message)"; exit 1 }
