param([string]$Cache = (Join-Path $PSScriptRoot "obj\sense"),[switch]$OnlyVad)
$ErrorActionPreference='Stop'
$revision='2365baeacb507f821a0c8120fcee3d484dba7a07'
$prefix="https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/$revision"
$assets=@{
    'model.int8.onnx'='C71F0CE00BEC95B07744E116345E33D8CBBE08CEF896382CF907BF4B51A2CD51'
    'tokens.txt'='F449EB28DC567533D7FA59BE34E2ABCA8784F771850C78A47FB731A31429A1DC'
    'test_wavs/zh.wav'='B77F1794FE374A0BA1EE1DC458BFAF9349496CBBFC32780C50BA3C5A7AD8E373'
}
New-Item -ItemType Directory -Path $Cache -Force | Out-Null
$vadFile=Join-Path $Cache "silero_vad.onnx"
$vadHash="9E2449E1087496D8D4CABA907F23E0BD3F78D91FA552479BB9C23AC09CBB1FD6"
if(!(Test-Path -LiteralPath $vadFile) -or (Get-FileHash -LiteralPath $vadFile).Hash -ne $vadHash){
    & "$env:SystemRoot\System32\curl.exe" -fsSL --retry 2 --connect-timeout 15 --max-time 90 -o "$vadFile.partial" "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad.onnx"
    if ($LASTEXITCODE -or (Get-FileHash -LiteralPath "$vadFile.partial").Hash -ne $vadHash) { throw 'Failed Silero VAD checksum' }
    Move-Item -LiteralPath "$vadFile.partial" -Destination $vadFile -Force
}
if($OnlyVad){return}
foreach($name in $assets.Keys) {
    $target=Join-Path $Cache (Split-Path -Leaf $name)
    if((Test-Path -LiteralPath $target) -and (Get-FileHash -LiteralPath $target).Hash -eq $assets[$name]) { continue }
    & "$env:SystemRoot\System32\curl.exe" -fsSL --retry 2 --connect-timeout 15 --max-time 600 -o "$target.partial" "$prefix/$name"
    if ($LASTEXITCODE -or (Get-FileHash -LiteralPath "$target.partial").Hash -ne $assets[$name]) { throw "Failed to fetch or verify $name" }
    Move-Item -LiteralPath "$target.partial" -Destination $target -Force
}
