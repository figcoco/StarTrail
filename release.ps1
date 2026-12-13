param([string]$Python = "python",[switch]$Portable,[switch]$Verify,[switch]$SpeechChecks)
$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
New-Item -ItemType Directory -Path obj -Force | Out-Null
if ($SpeechChecks -and !$Portable) { throw '-SpeechChecks requires -Portable' }
if ($Verify) {
    & $Python test_lens.py
    if ($LASTEXITCODE) { throw 'Lens fixture failed' }
    if (Get-Command ffmpeg.exe -ErrorAction SilentlyContinue) {
        foreach ($codec in 'wav','ogg','mp3') {
            & ffmpeg.exe -hide_banner -loglevel error -f lavfi -i 'sine=frequency=400:duration=0.3' -ar 16000 -y "obj\voice-test.$codec"
            if ($LASTEXITCODE) { throw 'Audio fixture failed' }
        }
    }
}
$project=[xml](Get-Content StarTrail.csproj -Raw -Encoding UTF8)
$version=$project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid release version' }
$dest = if ($Portable) { "StarTrail-$version-Portable-win-x64" } else { "StarTrail-$version-win-x64" }
$out = Join-Path $PSScriptRoot "artifacts\$dest"
$bundled = $Portable.IsPresent.ToString().ToLowerInvariant()
& .\prepare-asr.ps1 -OnlyVad:(!$Portable)
dotnet publish -c Release --self-contained $bundled -p:PublishSingleFile=true "-p:IncludeNativeLibrariesForSelfExtract=$bundled" -p:DebugType=None -o $out
if ($LASTEXITCODE) { throw 'publish failed' }
if (!(Test-Path -LiteralPath (Join-Path $out "silero_vad.onnx"))) { throw 'VAD not published' }
if ($Portable) {
    & .\prepare-memory.ps1 -Destination (Join-Path $out 'Embedding')
    $asr=Join-Path $out 'ASR'
    New-Item -ItemType Directory -Path $asr -Force | Out-Null
    Copy-Item -LiteralPath obj\sense\model.int8.onnx,obj\sense\tokens.txt -Destination $asr -Force
    & .\prepare-tts.ps1 -Destination $out
    & .\prepare-melo.ps1 -Destination $out
}
if ($Verify) {
    & (Join-Path $out 'StarTrail.exe') --verify | Out-Host
    if ($LASTEXITCODE) { Get-Content verify.error; throw 'app checks failed' }
    Get-Content obj\verify.log
}
if ($SpeechChecks) {
    & (Join-Path $out 'StarTrail.exe') --verify-input | Out-Host
    if ($LASTEXITCODE) { Get-Content verify.error; throw 'Mandarin and fan noise tests failed' }
    Copy-Item -LiteralPath obj\input-test.log -Destination obj\portable-input.log -Force
    & (Join-Path $out 'StarTrail.exe') --asr-bench | Out-Host
    if ($LASTEXITCODE) { Get-Content verify.error; throw 'ASR benchmark failed' }
    if ((Get-Content obj\transcripts.log -First 1) -ne "SenseVoice") { throw 'Wrong recognition engine' }
    Get-Content -LiteralPath obj\transcripts.log -Encoding UTF8
}
if ($Portable) {
    & (Join-Path $out 'StarTrail.exe') --voice-samples | Out-Host
    if ($LASTEXITCODE) { Get-Content verify.error; throw 'Kokoro or MeloTTS smoke checks failed' }
    Get-Content -LiteralPath obj\voices.log -Encoding UTF8
    $samples=Join-Path $out 'Samples'
    New-Item -ItemType Directory -Path $samples -Force | Out-Null
    Copy-Item -Path obj\voices\*.wav -Destination $samples -Force
    if ((Get-ChildItem -LiteralPath $samples -Filter *.wav).Count -ne 7) { throw 'Expected six Kokoro voices and one MeloTTS voice' }
}
$addon = Join-Path $out 'StarTrailState'
New-Item -ItemType Directory -Path $addon -Force | Out-Null
Copy-Item .\StarTrailState\*.lua,.\StarTrailState\*.toc -Destination $addon -Force
Copy-Item -LiteralPath README.md,README.en.md,Voices.md,NOTICE.txt -Destination $out -Force
Copy-Item -LiteralPath Licenses -Destination $out -Recurse -Force
Copy-Item -LiteralPath docs -Destination $out -Recurse -Force
$package = "$out.zip"
Compress-Archive -LiteralPath $out -DestinationPath $package -CompressionLevel Optimal -Force
if ($Verify) {
    & (Join-Path $out 'StarTrail.exe') --verify-package | Out-Host
    if ($LASTEXITCODE) { Get-Content verify.error; throw 'Updater package check failed' }
    Get-Content "obj\$dest.zip.log"
}
Get-FileHash -LiteralPath $package
