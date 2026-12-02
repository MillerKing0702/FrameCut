param([Parameter(Mandatory)][string]$Sdk,[Parameter(Mandatory)][ValidatePattern('^emulator-[0-9]+$')][string]$Serial,
    [string]$SigningDirectory=(Join-Path $env:LOCALAPPDATA 'FrameCut\Signing'))
$ErrorActionPreference='Stop'
$work=Join-Path ([IO.Path]::GetTempPath()) ('FrameCut-instrument-'+[guid]::NewGuid().ToString('N'))
$android=Join-Path $Sdk 'platforms\android-35\android.jar'
$build=Join-Path $Sdk 'build-tools\35.0.0'
$adb=Join-Path $Sdk 'platform-tools\adb.exe'
function RunTool([string]$app,[string[]]$argv){& $app @argv;if($LASTEXITCODE){throw "$app failed: $LASTEXITCODE"}}
New-Item -Type Directory -Path $work,"$work\classes","$work\dex"|Out-Null
$manifest='<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="app.framecut.validation"><uses-sdk android:minSdkVersion="29" android:targetSdkVersion="35"/><application android:label="FrameCut tests"><activity android:name=".ShareSink" android:label="FrameCut test receiver" android:exported="true"><intent-filter><action android:name="android.intent.action.SEND"/><category android:name="android.intent.category.DEFAULT"/><data android:mimeType="image/*"/><data android:mimeType="text/plain"/></intent-filter></activity></application><instrumentation android:name="app.framecut.CanvasCheck" android:targetPackage="app.framecut"/></manifest>'
[IO.File]::WriteAllText("$work\AndroidManifest.xml",$manifest)
RunTool "$build\aapt2.exe" @('link','-I',$android,'--manifest',"$work\AndroidManifest.xml",'-o',"$work\base.apk")
RunTool (Get-Command javac.exe).Source @('-encoding','UTF-8','--release','8','-classpath',$android,'-d',"$work\classes",(Join-Path $PSScriptRoot 'CanvasCheck.java'),(Join-Path $PSScriptRoot 'ShareSink.java'))
RunTool (Get-Command jar.exe).Source @('cf',"$work\test.jar",'-C',"$work\classes",'.')
RunTool "$build\d8.bat" @('--min-api','29','--lib',$android,'--output',"$work\dex","$work\test.jar")
RunTool (Get-Command jar.exe).Source @('uf',"$work\base.apk",'-C',"$work\dex",'classes.dex')
RunTool "$build\zipalign.exe" @('-f','4',"$work\base.apk","$work\aligned.apk")
RunTool "$build\apksigner.bat" @('sign','--ks',(Join-Path $SigningDirectory 'framecut.p12'),'--ks-pass',('file:'+(Join-Path $SigningDirectory 'password.txt')),'--out',"$work\test.apk","$work\aligned.apk")
RunTool $adb @('-s',$Serial,'install','-r',"$work\test.apk")
$result=& $adb -s $Serial shell am instrument -w 'app.framecut.validation/app.framecut.CanvasCheck'
$result
if($LASTEXITCODE -ne 0 -or (($result -join ' ') -notmatch 'PASS:')){throw 'Canvas interaction checks failed'}
