# 在仓库内独立编译，不写入现有的 scrcpy 安装目录。
param(
    [string]$ScrcpyDir,
    [switch]$TestBuild,
    [switch]$IconCheck,
    [switch]$PhoneCheck
)
$ErrorActionPreference = 'Stop'
if ($IconCheck -and $PhoneCheck) { throw '请选择一种测试模式。' }
if ($IconCheck -or $PhoneCheck) { $TestBuild = $true }
if ($ScrcpyDir) { $ScrcpyDir = (Resolve-Path -LiteralPath $ScrcpyDir).Path }

function Get-WebViewSdk {
    $version = '1.0.4258.31'
    $id = 'microsoft.web.webview2'
    $file = "$id.$version.nupkg"
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$env:USERPROFILE\.nuget\packages" }
    $installed = Join-Path $cache "$id\$version"
    if (Test-Path "$installed\lib\net462\Microsoft.Web.WebView2.Core.dll") { return $installed }

    $folder = Join-Path $PSScriptRoot ".packages\$id.$version"
    if (Test-Path "$folder\.ready") { return $folder }
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    $archive = Join-Path $folder $file
    if (!(Test-Path -LiteralPath $archive)) {
        $url = "https://api.nuget.org/v3-flatcontainer/$id/$version/$file"
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile "$archive.tmp"
        Move-Item -LiteralPath "$archive.tmp" -Destination $archive -Force
    }
    $sha = [Security.Cryptography.SHA512]::Create()
    try { $digest = [Convert]::ToBase64String($sha.ComputeHash([IO.File]::ReadAllBytes($archive))) }
    finally { $sha.Dispose() }
    if ($digest -ne 'HlGVwvyP/IWiXAU8K57Vmg59khY3DWMOxMnH4AHusFRy0/vDAjKItXUIVNXiXXaq4CLfSZyNUic1wOIlnPLsPQ==') {
        throw "WebView2 包校验不通过，请删除 $archive 后重试。"
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -notmatch '^(lib/net462/Microsoft\.Web\.WebView2\.(Core|WinForms)\.dll|runtimes/win-x64/native/WebView2Loader\.dll|LICENSE\.txt|NOTICE\.txt)$') { continue }
            $target = Join-Path $folder $entry.FullName
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$target,$true)
        }
    } finally { $zip.Dispose() }
    Set-Content -Path "$folder\.ready" -Value $version
    return $folder
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $dir = if ($PhoneCheck) { 'tests\real' } elseif ($IconCheck) { 'tests\icons' } elseif ($TestBuild) { 'tests\bin' } else { 'dist' }
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (!(Test-Path -LiteralPath $csc)) { throw '未找到 .NET Framework 4.x 的 64 位 C# 编译器。' }
    $w = Get-WebViewSdk
    Copy-Item -LiteralPath "$w\lib\net462\Microsoft.Web.WebView2.WinForms.dll","$w\lib\net462\Microsoft.Web.WebView2.Core.dll","$w\runtimes\win-x64\native\WebView2Loader.dll" -Destination $dir
    foreach ($name in 'LICENSE','NOTICE') {
        Copy-Item -LiteralPath "$w\$name.txt" -Destination "$dir\WebView2-$name.txt"
    }

    & $csc /nologo /codepage:65001 /optimize+ /out:$dir\MakeIcon.exe src\AppIcon.cs
    if ($LASTEXITCODE) { throw '编译图标生成器失败。' }
    & ".\$dir\MakeIcon.exe"
    if ($LASTEXITCODE) { throw '生成图标失败。' }
    Remove-Item -LiteralPath "$dir\MakeIcon.exe"
    New-Item -ItemType Directory -Path "$dir\branding" -Force | Out-Null
    Copy-Item -LiteralPath 'branding\scrcpy.png' -Destination "$dir\branding"

    $flags = @('/nologo','/target:winexe','/platform:x64','/win32icon:mirror.ico','/codepage:65001','/optimize+','/r:System.Web.Extensions.dll')
    $common = @('src\Host.cs','src\Bridge.cs','src\Preferences.cs')
    $extra = @()
    if ($TestBuild) { $extra = @('/define:TEST','tests\UiChecks.cs') }
    if ($PhoneCheck) { $extra = @('/define:TEST,PHONECHECK','tests\PhoneCheck.cs') }
    if ($IconCheck) { $extra = @('/define:TEST,ICONCHECK','tests\IconCheck.cs') }
    $resources = @('/resource:src\ui.html,ui.html','/resource:branding\scrcpy.png,app.png','/resource:mirror.ico,app.ico','/resource:assets\phone.png,phone.png')
    & $csc @flags /out:$dir\ScrcpyLauncher.exe /r:$dir\Microsoft.Web.WebView2.Core.dll /r:$dir\Microsoft.Web.WebView2.WinForms.dll @resources @common src\Launcher.cs src\Connection.cs src\Desktop.cs @extra
    if ($LASTEXITCODE) { throw '编译启动器失败。' }
    $toolbarFlag = if ($TestBuild) { '/define:TEST' } else { '/define:RELEASE' }
    & $csc @flags /out:$dir\ScrcpyToolbar_v23.exe @common src\ScrcpyToolbar.cs src\Tools.cs src\Transfers.cs src\Toolbar.Images.cs src\Toolbar.Input.cs $toolbarFlag
    if ($LASTEXITCODE) { throw '编译工具栏失败。' }

    if ($ScrcpyDir -and !$TestBuild) {
        $files = @('scrcpy.exe','scrcpy-server','adb.exe','AdbWinApi.dll','AdbWinUsbApi.dll','SDL3.dll','libusb-1.0.dll','avcodec-62.dll','avformat-62.dll','avutil-60.dll','swresample-6.dll')
        foreach ($name in $files) {
            if (!(Test-Path -LiteralPath "$ScrcpyDir\$name" -PathType Leaf)) { throw "缺少 $name，请指定已解压的 scrcpy 4.1 Windows x64 目录。" }
        }
        foreach ($name in $files + @('LICENSE.txt','NOTICE.txt')) {
            if (Test-Path -LiteralPath "$ScrcpyDir\$name") { Copy-Item -LiteralPath "$ScrcpyDir\$name" -Destination $dir }
        }
    }
    Write-Host "构建完成 $PSScriptRoot\$dir"
} finally { Pop-Location }
