# Starts a console program (the dev instances' dotnet tModLoader.dll) detached and without any console window, via
# WMI Win32_Process.Create with CREATE_NO_WINDOW. Why not the alternatives (seen in play):
#   Start-Process -WindowStyle Hidden: ignored when Windows Terminal is the default console host (terminal windows).
#   ProcessStartInfo(UseShellExecute=false, CreateNoWindow): the child inherits the caller's stdout pipe, so the
#   calling WSL shell waited until the game exited.
# The new process inherits no handles and no window. Prints the new process id.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$WorkDir, [Parameter(Mandatory)][string]$CmdArgs)
$startup = New-CimInstance -ClassName Win32_ProcessStartup -ClientOnly -Property @{ ShowWindow = [uint16]0 }
$r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
  CommandLine = "`"$Exe`" $CmdArgs"; CurrentDirectory = $WorkDir; ProcessStartupInformation = $startup }
if ($r.ReturnValue -ne 0) { "launch failed: Win32_Process.Create returned $($r.ReturnValue)"; exit 1 }
$r.ProcessId
