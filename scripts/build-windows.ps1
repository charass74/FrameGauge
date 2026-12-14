[CmdletBinding()]
param([switch]$Test, [switch]$BorderlessTest, [switch]$LiveTest, [string]$Python = 'python')
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
if (![Environment]::Is64BitProcess) { throw 'Use a 64-bit PowerShell process.' }
New-Item -ItemType Directory -Force build, dist | Out-Null
function Get-VerifiedFile([string]$Uri, [string]$Path, [string]$Expected) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) {
        Invoke-WebRequest -UseBasicParsing -Uri $Uri -OutFile $Path
    }
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "SHA-256 mismatch for $Path"
    }
}
Get-VerifiedFile 'https://github.com/GameTechDev/PresentMon/releases/download/v2.6.1/PresentMon-2.6.1-x64.exe' 'build/PresentMon.exe' '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a'
& $Python scripts/icon.py build
if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed.' }
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs=@('Graphics','Foundation') | ForEach-Object {"/r:$env:windir\System32\WinMetadata\Windows.$_.winmd"}
$refs+=@('System.Runtime.WindowsRuntime','System.Runtime','System.Runtime.InteropServices.WindowsRuntime') | ForEach-Object {"/r:"+ (Get-Item "$env:windir\Microsoft.NET\assembly\GAC_MSIL\$_\*\$_.dll")[0].FullName}
$refs+=@('PresentationCore','PresentationFramework','WindowsBase') | ForEach-Object {"/r:$fx\WPF\$_.dll"}
$refs+='/r:System.Xaml.dll'
$refs+='/r:System.Drawing.dll'
$refs+='/r:System.Windows.Forms.dll'
$options = @('/nologo','/codepage:65001','/optimize+','/unsafe+','/platform:x64','/target:winexe','/warn:4',
    '/win32manifest:Windows\app.manifest', '/win32icon:build\FrameGauge.ico',
    '/resource:build\FrameGauge.png,FrameGauge.png',
    '/resource:Windows\Main.xaml,Main.xaml', '/resource:Windows\Hud.xaml,Hud.xaml',
    '/resource:Windows\PresentMon-LICENSE.txt,PresentMon-LICENSE.txt',
    '/resource:build\PresentMon.exe,PresentMon.exe', '/out:dist\FrameGauge.exe')
& "$fx\csc.exe" @refs @options Windows\*.cs tests\Checks.cs
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
if ($Test) {
    Get-VerifiedFile 'https://raw.githubusercontent.com/GameTechDev/PresentMon/v2.6.1/Tests/Gold/test_case_0.etl' 'build/sample.etl' '7127ED1325FD9D179604DF2A7356DC3C4CB805CB15220175E34B4FAF918A31BE'
    $cases = @('--self-test','--smoke-test')
    if ($BorderlessTest) { $cases += '--borderless-test' }
    foreach ($kind in $cases) {
        $process = Start-Process -FilePath (Resolve-Path 'dist\FrameGauge.exe') -ArgumentList $kind -WorkingDirectory (Resolve-Path 'build') -PassThru -WindowStyle Hidden
        if (!$process.WaitForExit(45000)) { $process.Kill(); throw "$kind timed out" }
        $report = "build/$($kind.TrimStart('-')).txt"
        if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report }
        if ($process.ExitCode -ne 0) { throw "$kind failed with exit code $($process.ExitCode)" }
    }
}
if ($LiveTest) {
    & "$fx\csc.exe" /nologo /codepage:65001 /platform:x64 @refs /resource:build\PresentMon.exe,PresentMon.exe /out:build\PresentLoop.exe Windows\Frames.cs Windows\Present.cs tests\PresentLoop.cs
    if ($LASTEXITCODE -ne 0) { throw 'D3D11 integration test did not compile.' }
    & '.\build\PresentLoop.exe'
    if ($LASTEXITCODE -ne 0) { throw 'Live FPS test failed.' }
}
Get-FileHash dist\FrameGauge.exe -Algorithm SHA256
