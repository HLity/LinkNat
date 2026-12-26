$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force dist | Out-Null
& $compiler /nologo /optimize+ /platform:x64 /out:dist\LinkNat-Relay.exe src\PalRelay.cs
if ($LASTEXITCODE) { throw 'Relay compilation failed.' }
$zip = 'LinkNat-Relay-win-x64.zip'
Compress-Archive -Path dist\LinkNat-Relay.exe,README.md -DestinationPath "dist\$zip" -Force
$hash = (Get-FileHash "dist\$zip").Hash.ToLowerInvariant()
"$hash  $zip" | Set-Content dist\SHA256SUMS.txt -Encoding Ascii
} finally { Pop-Location }
