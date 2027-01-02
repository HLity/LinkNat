$ErrorActionPreference = 'Stop'
$folder = 'D:\Program Files\LinkNat'
$session = (Get-Process -Id $PID).SessionId
$apps = Get-Process -Name LinkNat -ErrorAction SilentlyContinue | Where-Object {
    $_.SessionId -eq $session -and $_.Path -eq "$folder\LinkNat.exe"
}
foreach ($app in $apps) {
    $signal = $null
    if ([Threading.EventWaitHandle]::TryOpenExisting('Local\LinkNat_InstallExit_01',[ref]$signal)) {
        try { [void]$signal.Set() } finally { $signal.Dispose() }
    } else {
        # Only legacy builds lack the graceful setup exit event.
        if ([version]$app.MainModule.FileVersionInfo.FileVersion -ge [version]'1.3.1.0') { exit 1 }
        $tools = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($app.Id)" | Where-Object {
            $_.ExecutablePath -in "$folder\Tools\easytier-core.exe","$folder\Tools\natmap.exe"
        }
        if (!$app.HasExited) { $app.Kill() }
        foreach ($tool in $tools) {
            $p = Get-Process -Id $tool.ProcessId -ErrorAction SilentlyContinue
            if ($p -and $p.SessionId -eq $session -and $p.Path -eq $tool.ExecutablePath) { $p.Kill() }
        }
    }
    if (!$app.WaitForExit(60000)) { exit 1 }
}
