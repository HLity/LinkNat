$ErrorActionPreference='Stop'
$sdk='D:\Program Files\LinkNat-Build'
$bt="$sdk\build\android-15"
$android="$sdk\platform\android-35\android.jar"
$work=(Resolve-Path "$PSScriptRoot\..\..").Path
$out="$work\apk-et"
[xml]$desktop=Get-Content "$PSScriptRoot\..\Preview\LinkNat.csproj" -Raw
$version=$desktop.Project.PropertyGroup.Version
$code=1010000
$apk="$work\..\outputs\LinkNat-$version-android.apk"
function Run($tool,[string[]]$params){
    & $tool @params
    if($LASTEXITCODE){throw "$tool failed: $LASTEXITCODE"}
}
foreach($dir in 'classes','res\drawable-nodpi','assets','payload\lib'){
    New-Item -Type Directory -Path "$out\$dir" -Force | Out-Null
}
Copy-Item "$PSScriptRoot\..\Desktop\Art\mark.png" "$out\res\drawable-nodpi\mark.png"
Copy-Item "$work\EasyTier-LICENSE.txt" "$out\assets\LICENSE.txt"
$lib="$work\libeasytier_android_jni.so"
if(!(Test-Path $lib)){
    Invoke-WebRequest 'https://api.github.com/repos/qingkong9579/easytier-miuix/contents/app/src/main/jniLibs/arm64-v8a/libeasytier_android_jni.so?ref=d76cba02f85df0ab29711e5cdf65842a893e702e' -Headers @{Accept='application/vnd.github.raw+json'} -OutFile $lib
}
if((Get-FileHash $lib).Hash -ne 'DB48456B3AAD71FF60A19C33DAD884AFEB00774731CBAA5E0602A15249AC3141'){throw 'JNI digest mismatch'}
New-Item -Type Directory -Path "$out\payload\lib\arm64-v8a" -Force | Out-Null
Copy-Item $lib "$out\payload\lib\arm64-v8a"
Run "$bt\aapt2.exe" @('compile','--dir',"$out\res",'-o',"$out\res.zip")
Run "$bt\aapt2.exe" @('link','-I',$android,'--manifest',"$PSScriptRoot\AndroidManifest.xml",'--version-name',"$version",'--version-code',"$code",'-A',"$out\assets",'--java',"$out\src",'-o',"$out\base.apk","$out\res.zip")
Run javac @('-encoding','UTF-8','-source','17','-target','17','-classpath',$android,'-d',"$out\classes","$out\src\xyz\hlity\linknat\R.java","$PSScriptRoot\Network.java","$PSScriptRoot\Main.java","$PSScriptRoot\LinkVpn.java","$PSScriptRoot\EasyTierJNI.java")
Run jar @('cf',"$out\app.jar",'-C',"$out\classes",'.')
Run java @('-cp',"$bt\lib\d8.jar",'com.android.tools.r8.D8','--release','--min-api','33','--lib',$android,'--output',"$out\payload","$out\app.jar")
Run jar @('uf',"$out\base.apk",'-C',"$out\payload",'.')
Run "$bt\zipalign.exe" @('-f','-P','16','4',"$out\base.apk","$out\aligned.apk")
$key="$work\LinkNat-signing.p12"
$pass="$work\LinkNat-signing.dpapi"
try{
    if(!(Test-Path $pass)){
        if(Test-Path $key){throw 'Signing password missing'}
        $pwdbytes=[Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
        [IO.File]::WriteAllBytes($pass,[Security.Cryptography.ProtectedData]::Protect($pwdbytes,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser))
    }
    $env:LINKNAT_SIGN_PASS=[Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($pass),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser))
    if(!(Test-Path $key)){
        Run keytool @('-genkeypair','-keystore',$key,'-storetype','PKCS12','-storepass:env','LINKNAT_SIGN_PASS','-keyalg','RSA','-keysize','3072','-validity','10000','-alias','linknat','-dname','CN=LinkNat Android')
    }
    Run java @('-jar',"$bt\lib\apksigner.jar",'sign','--ks',$key,'--ks-pass','env:LINKNAT_SIGN_PASS','--v4-signing-enabled','false','--out',$apk,"$out\aligned.apk")
}finally{Remove-Item Env:LINKNAT_SIGN_PASS -ErrorAction SilentlyContinue}
