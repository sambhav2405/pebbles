$ErrorActionPreference='Stop'
if (!$env:JAVA_HOME) {
    $jdk24 = 'C:\Program Files\Java\jdk-24'
    if (Test-Path $jdk24) { $env:JAVA_HOME = $jdk24 } else { throw 'Set JAVA_HOME to JDK 24' }
}
$env:Path="$env:JAVA_HOME\bin;$env:Path"
$sdk="$env:LOCALAPPDATA\Android\Sdk";$bt="$sdk\build-tools\36.0.0";$android="$sdk\platforms\android-36\android.jar"
$d=Join-Path $env:TEMP ("PebblesUSB-"+[guid]::NewGuid())
New-Item -ItemType Directory -Force "$d\assets","$d\classes","$d\res\mipmap-xxhdpi","$d\res\mipmap-xxxhdpi","$d\res\xml","$d\res\values" | Out-Null

Copy-Item 'phone\res\xml\auto_capture.xml' "$d\res\xml\auto_capture.xml" -Force
Copy-Item 'phone\res\values\strings.xml' "$d\res\values\strings.xml" -Force

# Generate crisp Pebbles launcher icons using System.Drawing
Add-Type -AssemblyName System.Drawing
foreach ($spec in @(@{Size=144;Dir="$d\res\mipmap-xxhdpi"},@{Size=192;Dir="$d\res\mipmap-xxxhdpi"})) {
    $sz = $spec.Size
    $bmp = New-Object System.Drawing.Bitmap($sz, $sz)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $pad = [int]($sz * 0.06); $r = [int]($sz * 0.22); $w = $sz - 2 * $pad
    $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
    $gp.AddArc($pad, $pad, $r*2, $r*2, 180, 90)
    $gp.AddArc($pad+$w-$r*2, $pad, $r*2, $r*2, 270, 90)
    $gp.AddArc($pad+$w-$r*2, $pad+$w-$r*2, $r*2, $r*2, 0, 90)
    $gp.AddArc($pad, $pad+$w-$r*2, $r*2, $r*2, 90, 90)
    $gp.CloseFigure()
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(0,0)), (New-Object System.Drawing.Point($sz,$sz)),
        [System.Drawing.Color]::FromArgb(255, 46, 58, 140), [System.Drawing.Color]::FromArgb(255, 29, 38, 99))
    $g.FillPath($bg, $gp)
    $b1 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 229, 233, 250))
    $b2 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 212, 134, 98))
    $b3 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $g.FillEllipse($b2, [float]($sz*0.19), [float]($sz*0.56), [float]($sz*0.50), [float]($sz*0.24))
    $g.FillEllipse($b1, [float]($sz*0.33), [float]($sz*0.37), [float]($sz*0.44), [float]($sz*0.22))
    $g.FillEllipse($b3, [float]($sz*0.30), [float]($sz*0.21), [float]($sz*0.30), [float]($sz*0.17))
    $g.Dispose(); $bg.Dispose(); $b1.Dispose(); $b2.Dispose(); $b3.Dispose(); $gp.Dispose()
    $bmp.Save((Join-Path $spec.Dir "ic_launcher.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

$exe=(Resolve-Path 'bin\Release\net8.0-windows10.0.19041.0\Pebbles.exe').Path
$adb=(Get-Command adb.exe).Source
& $exe --usb-pair $adb "$d\assets\receiver.der" | Out-String
if ($LASTEXITCODE -or !(Test-Path "$d\assets\receiver.der")){throw 'pair failed'}
& "$env:JAVA_HOME\bin\javac.exe" --release 11 -classpath $android -d "$d\classes" phone\CryptoBox.java phone\LiveStatus.java phone\AutoCaptureService.java phone\CaptureTileService.java phone\Inbox.java
if($LASTEXITCODE){throw 'javac'}
& "$env:JAVA_HOME\bin\jar.exe" cf "$d\inbox.jar" -C "$d\classes" .
& "$bt\d8.bat" --lib $android --min-api 28 --output $d "$d\inbox.jar"
if($LASTEXITCODE){throw 'd8'}
& "$bt\aapt2.exe" compile --dir "$d\res" -o "$d\res.zip"
if($LASTEXITCODE){throw 'aapt2 compile'}
& "$bt\aapt2.exe" link -o "$d\base.apk" -I $android --manifest phone\AndroidManifest.xml -A "$d\assets" "$d\res.zip"
if($LASTEXITCODE){throw 'aapt2 link'}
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
