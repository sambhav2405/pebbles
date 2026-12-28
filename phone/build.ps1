$ErrorActionPreference='Stop'
if (!$env:JAVA_HOME) { throw 'Set JAVA_HOME to JDK 24' }
$env:Path="$env:JAVA_HOME\bin;$env:Path"
$sdk="$env:LOCALAPPDATA\Android\Sdk";$bt="$sdk\build-tools\36.0.0";$android="$sdk\platforms\android-36\android.jar"
$d=Join-Path $env:TEMP ("PebblesUSB-"+[guid]::NewGuid())
New-Item -ItemType Directory -Force "$d\assets","$d\classes" | Out-Null
$exe=(Resolve-Path 'bin\Release\net8.0-windows10.0.19041.0\Pebbles.exe').Path
$adb=(Get-Command adb.exe).Source
& $exe --usb-pair $adb "$d\assets\receiver.der" | Out-String
if ($LASTEXITCODE -or !(Test-Path "$d\assets\receiver.der")){throw 'pair failed'}
& "$env:JAVA_HOME\bin\javac.exe" --release 11 -classpath $android -d "$d\classes" phone\Inbox.java
if($LASTEXITCODE){throw 'javac'}
& "$env:JAVA_HOME\bin\jar.exe" cf "$d\inbox.jar" -C "$d\classes" .
& "$bt\d8.bat" --lib $android --min-api 28 --output $d "$d\inbox.jar"
if($LASTEXITCODE){throw 'd8'}
& "$bt\aapt2.exe" link -o "$d\base.apk" -I $android --manifest phone\AndroidManifest.xml -A "$d\assets"
if($LASTEXITCODE){throw 'aapt'}
Push-Location $d
try {
& "$bt\aapt.exe" add base.apk classes.dex
& "$bt\zipalign.exe" -f 4 base.apk aligned.apk
$ks="$env:LOCALAPPDATA\Pebbles\phone-signing.p12"
$kp="$env:LOCALAPPDATA\Pebbles\phone-signing.dpapi"
if (!(Test-Path $ks)){
 $env:PB_BUILD_SECRET=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
 ConvertTo-SecureString $env:PB_BUILD_SECRET -AsPlainText -Force | ConvertFrom-SecureString | Set-Content $kp
 & "$env:JAVA_HOME\bin\keytool.exe" -genkeypair -keystore $ks -storepass:env PB_BUILD_SECRET -keypass:env PB_BUILD_SECRET -alias inbox -dname "CN=Pebbles Local USB" -keyalg RSA -keysize 3072 -validity 3650
} else {$env:PB_BUILD_SECRET=[Net.NetworkCredential]::new('',(Get-Content $kp | ConvertTo-SecureString)).Password}
& "$bt\apksigner.bat" sign --ks $ks --ks-pass env:PB_BUILD_SECRET --out PebblesUSB.apk aligned.apk
if($LASTEXITCODE){throw 'sign'}
& "$bt\apksigner.bat" verify --verbose PebblesUSB.apk
if($LASTEXITCODE){throw 'verify'}
& "$bt\aapt.exe" dump permissions PebblesUSB.apk
if ($LASTEXITCODE){throw 'permissions'}
Write-Host "$d\PebblesUSB.apk"
} finally {
    $env:PB_BUILD_SECRET=$null
    Pop-Location
}
