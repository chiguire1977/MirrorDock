$ErrorActionPreference="Stop"
Push-Location $PSScriptRoot
try{
    $dir=New-Item -ItemType Directory -Force -Path real
    Copy-Item -LiteralPath ..\dist\adb.exe,..\dist\AdbWinApi.dll,..\dist\AdbWinUsbApi.dll -Destination $dir
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /debug /codepage:65001 /out:real\StorageCheck.exe StorageCheck.cs ..\src\Host.cs ..\src\Bridge.cs ..\src\Transfers.cs
    if($LASTEXITCODE){throw "compile failed"}
    $phones=@(real\adb.exe devices | Where-Object {$_ -match '\sdevice$'})
    if($phones.Count -ne 1){throw "Requires a single online, remembered phone"}
    & real\StorageCheck.exe ($phones[0].Split()[0]) "..\dist\phone.v23.id"
    if($LASTEXITCODE){throw "Storage test failed"}
}finally{Pop-Location}
