# Verify the exact built pair before packaging. No service clients, installations or network.
param([switch]$Desktop)
$ErrorActionPreference='Stop'
$base=Split-Path -Parent $PSScriptRoot
$app=Join-Path $base 'build\NyxPulse.exe'
$setup=Join-Path $base 'build\NyxPulseSetup.exe'
if (!([Environment]::Is64BitProcess)) {throw 'Use 64-bit Windows PowerShell'}
$version=(Get-Item $app).VersionInfo.ProductVersion
$source=Get-Content -LiteralPath "$base\src\Settings.cs" -Raw -Encoding UTF8
if($source -cnotmatch 'AssemblyInformationalVersion\("([0-9a-z.\-]+)"' -or $Matches[1] -cne $version){throw 'Version stamp mismatch'}
if($version -cnotmatch '\A(?:0|[1-9][0-9]{0,5})(?:\.(?:0|[1-9][0-9]{0,5})){2}(?:-(?:rc|beta)\.[1-9][0-9]{0,5})?\z' -or
   (Get-Item $setup).VersionInfo.ProductVersion -cne $version) {throw 'Unexpected release identities'}
function Invoke-PulseCheck([string]$task) {
    $job=Start-Process -FilePath $app -ArgumentList $task -WorkingDirectory (Split-Path $app) -WindowStyle Hidden -PassThru
    $null=$job.Handle
    if(!$job.WaitForExit(100000)){ $job.Kill(); throw "Timed out on $task" }
    if($job.ExitCode){throw "Failed on $task"}
    "PASS $task"
}
Invoke-PulseCheck '--check-core'
if($Desktop){Invoke-PulseCheck '--check'}
# Reflection is limited to the binaries compiled from this checkout in this job.
$code=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($app))
$pack=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($setup))
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$t=$code.GetType('Pulse')
if($t.GetField('AppId',$flags).GetRawConstantValue() -cne 'NyxPulseBeta'){throw 'Not a public build'}
$local=[Reflection.BindingFlags]'NonPublic,Instance'
foreach($n in 'LegacyConnectionDefaults','LoadOldConnections','StartObservation') {
    if($t.GetMethod($n,$local)){throw 'Unexpected edition adapter'}
}
$engine=$pack.GetType('SetupEngine')
$valid=$engine.GetMethod('PayloadValid',$flags)
$payload=$engine.GetMethod('Resource',$flags).Invoke($null,@('NyxPulse.exe'))
$sha=[Security.Cryptography.SHA256]::Create()
try {
    $hash=[BitConverter]::ToString($sha.ComputeHash($payload)).Replace('-','')
    if($hash -ne (Get-FileHash $app).Hash -or !$valid.Invoke($null,(,$payload))){throw 'Wrong embedded payload'}
    $payload[0]=$payload[0] -bxor 1
    if($valid.Invoke($null,(,$payload))){throw 'Damaged payload accepted'}
    $license=$engine.GetMethod('Resource',$flags).Invoke($null,@('LICENSE'))
    if([BitConverter]::ToString($sha.ComputeHash($license)).Replace('-','') -ne (Get-FileHash "$base\LICENSE").Hash){throw 'Wrong terms'}
} finally { $sha.Dispose() }
"PASS public $version, embedded app, license, negative control"
