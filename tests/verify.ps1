$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try{
 if (Get-Process -Name ScrcpyLauncher,ScrcpyToolbar_v23,ScrcpyToolbar_v22,ScrcpyToolbar_v21 -ErrorAction SilentlyContinue) {throw "A user session is running"}
 & ..\build.ps1 -TestBuild
 $dir=(Resolve-Path -LiteralPath '.\bin').Path
 if($dir -ne (Join-Path $PSScriptRoot "bin")){throw "invalid test directory"}
 foreach($name in @('autohide.ok','album.png','files.png','history.png','phone.v23.id','last_addr.v23.txt','devices.v23.json','opened','test.log','Toolbar.png','calls','launcher-v23.log','prefs.v23.json','phone.v21.id','last_addr.txt','ScrcpyToolbar22.layout','ScrcpyToolbar22.pin')){
   if(Test-Path -LiteralPath "$dir\$name"){Remove-Item -LiteralPath "$dir\$name"}
 }
 & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /out:bin\adb.exe Fake.cs
 if($LASTEXITCODE){throw 'fake build'}
 Copy-Item -LiteralPath bin\adb.exe -Destination bin\scrcpy.exe
 $env:V21_FAKE="one"
 $p=Start-Process -FilePath "$dir\ScrcpyLauncher.exe" -WorkingDirectory $dir -WindowStyle Hidden -PassThru
 if(!$p.WaitForExit(52000)){if (!$p.HasExited) {$p.Kill()};throw 'Timeout'}
 Start-Sleep -Milliseconds 700
 Get-Content -LiteralPath bin\test.log -Encoding UTF8 -Tail 12
 Get-Content -LiteralPath bin\launcher-v23.log -Encoding UTF8
 $argsLog=Get-Content -LiteralPath bin\opened
 $calls=Get-Content -LiteralPath bin\calls -Raw
 if(!(Test-Path -LiteralPath 'bin\Toolbar.png') -or $argsLog.Count -ne 2 -or $argsLog[0] -notmatch '2160' -or $calls -notmatch 'long_press_timeout' -or (Get-Content bin\test.log -Raw) -match 'FAILED'){throw 'UI check failed'}
 $result=Get-Content -Encoding UTF8 bin\test.log -Raw
 if($result -notmatch 'album 15 ([2-9]|1[0-6])' -or $result -notmatch 'files 3' -or $result -notmatch 'history 0' -or $result -notmatch 'PASS toolbar hidden'){throw 'Toolbar check failed'}
 'PASS'
}finally{Remove-Item Env:\V21_FAKE -ErrorAction SilentlyContinue;Pop-Location}
