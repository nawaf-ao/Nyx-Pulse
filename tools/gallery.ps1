# Rebuild offscreen samples. Requires Windows PowerShell 5.1 and FFmpeg on PATH.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$fw = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$ffmpeg = (Get-Command ffmpeg.exe -CommandType Application | Select-Object -First 1).Source
$media = Join-Path $root 'media'
$tempPath = [IO.Path]::GetTempPath()
$work = Join-Path $tempPath ('NyxGallery-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
Push-Location -LiteralPath $root
try {
    $exe = Join-Path $work 'Gallery.exe'
    & "$fw\csc.exe" /nologo "/lib:$fw\WPF" "/out:$exe" /main:GalleryRender '@core.rsp' src\Edition.cs tools\Gallery.cs
    if ($LASTEXITCODE) { throw 'Gallery compilation failed' }
    $job = Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList ('"'+$work+'"') -RedirectStandardOutput "$work\out.log" -RedirectStandardError "$work\err.log" -PassThru
    $null = $job.Handle
    if (!$job.WaitForExit(150000)) { $job.Kill(); throw 'Offscreen render timed out' }
    if ($job.ExitCode) { Get-Content "$work\err.log"; throw 'Gallery render failed' }
    & $ffmpeg -hide_banner -loglevel error -framerate 10 -i "$work\frame%02d.png" -filter_complex_threads 1 -filter_complex 'split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle' -map_metadata -1 -loop 0 "$work\pulse.gif"
    if ($LASTEXITCODE -or (Get-Item "$work\pulse.gif").Length -gt 5000000) { throw 'Preview GIF failed' }
    New-Item -ItemType Directory -Force -Path $media | Out-Null
    foreach ($name in 'hero.png','onyx.png','carbon.png','afterglow.png','integrations.png','pulse.gif') {
        Copy-Item -LiteralPath (Join-Path $work $name) -Destination $media -Force
    }
}
finally {
    Pop-Location
    if ((Split-Path $work -Leaf) -match '^NyxGallery-[0-9a-f]{32}$' -and
        (Split-Path (Resolve-Path -LiteralPath $work).Path -Parent) -eq $tempPath.TrimEnd('\')) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
