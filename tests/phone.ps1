$ErrorActionPreference="Stop"
Push-Location $PSScriptRoot
try {
 if(Get-Process scrcpy,ScrcpyLauncher,ScrcpyToolbar_v23 -ErrorAction SilentlyContinue){throw "Active session"}
 if(@(..\dist\adb.exe devices | Where-Object {$_ -match '\sdevice$'}).Count -ne 1){throw "Requires one connected device"}
 & ..\build.ps1 -PhoneCheck
 $dir=(Resolve-Path real).Path
 if($dir -ne "$PSScriptRoot\real"){throw "Test directory"}
 foreach($name in 'scrcpy.exe','scrcpy-server','adb.exe','AdbWinApi.dll','AdbWinUsbApi.dll','SDL3.dll','libusb-1.0.dll','avcodec-62.dll','avformat-62.dll','avutil-60.dll','swresample-6.dll'){
   Copy-Item -LiteralPath "..\dist\$name" -Destination $dir
 }
  New-Item -ItemType Directory -Force -Path "$dir\branding" | Out-Null
 Copy-Item -LiteralPath '..\branding\scrcpy.png' -Destination "$dir\branding"
 foreach($name in 'phone-test.txt','prefs.v23.json','devices.v23.json','phone.v21.id','last_addr.txt','phone.v23.id','last_addr.v23.txt','launcher-v23.log','Toolbar.png'){
   if(Test-Path -LiteralPath "$dir\$name"){Remove-Item -LiteralPath "$dir\$name"}
 }
 $p=Start-Process -FilePath "$dir\ScrcpyLauncher.exe" -WorkingDirectory $dir -WindowStyle Hidden -PassThru
 if(!$p.WaitForExit(36000)){if(!$p.HasExited){$p.Kill()};throw "Timed out"}
 Get-Content -Encoding UTF8 real\launcher-v23.log
 if(Select-String -Path real\scrcpy-v23-last.log -Pattern 'ERROR:'){throw "scrcpy errors"}
 $report=Get-Content -Encoding UTF8 real\phone-test.txt
 $report
 if($report -notmatch '^PASS' -or !(Test-Path real\Toolbar.png)){throw 'Device smoke test failed'}
} finally {Pop-Location}
