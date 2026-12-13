param([string]$Destination)
$ErrorActionPreference='Stop'
$cache=Join-Path $PSScriptRoot 'obj\embedding'
$source='https://huggingface.co/Xenova/bge-small-zh-v1.5/resolve/75c43b069aac4d136ba6bc1122f995fedcfd2781'
$assets=@{
    'vocab.txt'='45BBAC6B341C319ADC98A532532882E91A9CEFC0329AA57BAC9AE761C27B291C'
    'onnx/model_quantized.onnx'='15B717C382BCB518BA457B93EA6850EDE7F4F1CD8937454AA06972366CD19BCC'
}
New-Item -ItemType Directory -Path $cache,$Destination -Force|Out-Null
foreach($name in $assets.Keys) {
    $target=Join-Path $cache (Split-Path -Leaf $name)
    if(!(Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target).Hash -ne $assets[$name]){
        & "$env:SystemRoot\System32\curl.exe" -fsSL --retry 2 --connect-timeout 15 --max-time 240 -o "$target.partial" "$source/$name"
        if($LASTEXITCODE -or (Get-FileHash -LiteralPath "$target.partial").Hash -ne $assets[$name]){throw "Memory model checksum failed: $name"}
        Move-Item -LiteralPath "$target.partial" -Destination $target -Force
    }
    Copy-Item -LiteralPath $target -Destination $Destination -Force
}
