$ErrorActionPreference="Stop"
Push-Location $PSScriptRoot
try{
 $dir=New-Item -ItemType Directory -Path rules -Force
 if(Test-Path -LiteralPath rules\prefs.v23.json){Remove-Item -LiteralPath rules\prefs.v23.json}
 $csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
 & $csc /nologo /codepage:65001 /out:rules\adb.exe Fake.cs
 if($LASTEXITCODE){throw 'Fake'}
 & $csc /nologo /codepage:65001 /out:rules\Rules.exe /main:Rules /define:TEST /r:System.Web.Extensions.dll Rules.cs ..\src\Host.cs ..\src\Bridge.cs ..\src\Preferences.cs ..\src\ScrcpyToolbar.cs ..\src\Tools.cs ..\src\Transfers.cs ..\src\Toolbar.Images.cs ..\src\Toolbar.Input.cs
 if($LASTEXITCODE){throw 'Rules'}
 & $csc /nologo /codepage:65001 /out:rules\ListCheck.exe ListCheck.cs ..\src\Host.cs ..\src\Bridge.cs ..\src\Transfers.cs
 if($LASTEXITCODE){throw 'List compile'}
 $env:V21_FAKE="one"
 Set-Location rules
 .\Rules.exe
 if($LASTEXITCODE){throw 'Rules check'}
 .\ListCheck.exe
 if($LASTEXITCODE){throw 'List check'}
}finally{Remove-Item Env:\V21_FAKE -ErrorAction SilentlyContinue;Pop-Location}
