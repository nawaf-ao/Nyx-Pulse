# Windows PowerShell 5.1. Build the public app first. Supply the approved
# SHA-256 digest in automation to bind Setup to the exact tested payload.
param([ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedHash)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$fw=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
Push-Location -LiteralPath $root
$stamp="build\Setup-$([Guid]::NewGuid().ToString('N')).cs"
try {
    $app=Get-Item -LiteralPath 'build\NyxPulse.exe'
    if ($app.Length -gt 7MB) { throw 'Public app exceeds the supported payload limit' }
    $hash=(Get-FileHash -LiteralPath $app.FullName -Algorithm SHA256).Hash
    if ($ExpectedHash -and $ExpectedHash -ne $hash) { throw 'Approved payload hash mismatch' }
    $v=$app.VersionInfo.ProductVersion
    if ($app.VersionInfo.ProductName -cne 'Nyx Pulse' -or
        $app.VersionInfo.FileDescription -cne 'Nyx Pulse' -or
        $app.VersionInfo.InternalName -cne 'NyxPulse.exe' -or
        $v -cnotmatch '\A(?:0|[1-9][0-9]{0,5})(?:\.(?:0|[1-9][0-9]{0,5})){2}(?:-(?:rc|beta)\.[1-9][0-9]{0,5})?\z') {
        throw 'Expected the public Windows executable'
    }
    $wire=[Text.Encoding]::GetEncoding(28591)
    $image=$wire.GetString([IO.File]::ReadAllBytes($app.FullName))
    if (!$image.Contains($wire.GetString([Text.Encoding]::Unicode.GetBytes('NyxPulseBeta')))) { throw 'Wrong app ID' }
    $license=Get-Item -LiteralPath 'LICENSE'
    if ($license.Length -eq 0 -or $license.Length -gt 65536) { throw 'Expected a license' }
    @"
[assembly:System.Reflection.AssemblyInformationalVersion("$v")]
internal static class BuildStamp {
    internal const string Version="$v";
    internal const string Hash="$hash";
}
"@ | Set-Content -LiteralPath $stamp -Encoding ASCII
    & "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /debug- /codepage:65001 "/lib:$fw\WPF" /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /win32icon:Pulse.ico /win32manifest:app.manifest /resource:build\NyxPulse.exe,NyxPulse.exe /resource:LICENSE,LICENSE /out:build\NyxPulseSetup.exe setup\Engine.cs setup\Setup.cs $stamp
    if ($LASTEXITCODE -ne 0) { throw 'Setup compilation failed' }
    if ((Get-FileHash -LiteralPath $app.FullName -Algorithm SHA256).Hash -ne $hash) { throw 'Payload changed during setup build' }
    if ((Get-Item 'build\NyxPulseSetup.exe').Length -gt 8MB) { throw 'Setup exceeds the installation limit' }
    Get-FileHash -LiteralPath 'build\NyxPulseSetup.exe' -Algorithm SHA256
} finally {
    if (Test-Path -LiteralPath $stamp -PathType Leaf) { Remove-Item -LiteralPath $stamp }
    Pop-Location
}
