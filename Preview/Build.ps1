param([switch]$Lite)
$ErrorActionPreference='Stop'
$work=(Resolve-Path "$PSScriptRoot\..\..").Path
$name=if($Lite){'LinkNatLite'}else{'LinkNat'}
$dest="$work\$name-fdd-publish"
$tools="$dest\Tools"
$archive="$work\et-checked.zip"
$nat='D:\0Nat\natmap-win-x64.exe'
if((Get-FileHash $archive).Hash -ne 'db80fa6721df18cd2a11df9a9ee5061fc39d6ce2ffca005f213eb2b5d9c8bc95'){throw 'EasyTier digest'}
if((Get-FileHash $nat).Hash -ne 'FBAAC52EF2FD90A21B1FEFE025921BDCF861D902926ADDB7FFACA98EA71B0702'){throw 'NATMap digest'}
if(Test-Path "$dest\Data"){throw 'Use a clean publish directory'}
dotnet publish $PSScriptRoot -c Release -r win-x64 --self-contained false "-p:Lite=$($Lite.IsPresent)" -p:SatelliteResourceLanguages=zh-Hans -p:DebugType=None -p:NuGetAudit=false -o $dest
if($LASTEXITCODE){throw 'publish'}
New-Item -ItemType Directory -Force $tools | Out-Null
Expand-Archive $archive "$work\$name-deps" -Force
foreach($file in 'easytier-core.exe','easytier-cli.exe','wintun.dll'){
    Copy-Item "$work\$name-deps\easytier-windows-x86_64\$file" $tools
}
$packet="$work\wpc-files\Packet_2.dll"
if((Get-FileHash $packet).Hash -ne 'AB3CCE674F5216895FD26A073771F82B05D4C8B214A89F0F288A59774A06B14B'){throw 'WinPcap digest'}
Copy-Item $packet "$tools\Packet.dll" -Force
Copy-Item "$PSScriptRoot\WinPcap-LICENSE.txt" $tools
Copy-Item $nat "$tools\natmap.exe"
Copy-Item "$work\wintun\wintun\LICENSE.txt" "$tools\Wintun-LICENSE.txt"
Copy-Item "$work\EasyTier-LICENSE.txt","$work\NatMap-LICENSE.txt","$PSScriptRoot\FluentIcons-LICENSE.txt","$PSScriptRoot\ThirdParty.txt" $tools
foreach($tool in 'easytier-core','easytier-cli'){
    & "$tools\$tool.exe" --version
    if($LASTEXITCODE){throw "$tool failed"}
}
$options=@('/Q')
if($Lite){$options+='/DLite'}
& 'D:\Program Files\Inno Setup 6\ISCC.exe' @options "$PSScriptRoot\Setup.iss"
if($LASTEXITCODE){throw 'installer'}
