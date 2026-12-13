param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $PSScriptRoot 'obj\tts'
$name = 'kokoro-int8-multi-lang-v1_1'
$archive = Join-Path $dir 'kokoro.tar.bz2'
$hash = '259C9C8BC906D6078E4E0570421885DABB68B539C2F970FCBB890A58EEAF3E9C'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $hash) {
    & "$env:SystemRoot\System32\curl.exe" -fsSL --retry 3 -o $archive "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/$name.tar.bz2"
    if ($LASTEXITCODE -or (Get-FileHash -LiteralPath $archive).Hash -ne $hash) { throw 'Invalid Kokoro archive' }
}
$files = 'model.int8.onnx','voices.bin','tokens.txt','lexicon-us-en.txt','lexicon-zh.txt','number-zh.fst','date-zh.fst','phone-zh.fst','LICENSE','README.md'
$members = @($files | ForEach-Object { "$name/$_" })
& "$env:SystemRoot\System32\tar.exe" -xf $archive -C $dir @members
if ($LASTEXITCODE) { throw 'Kokoro unpack failed' }
$target = Join-Path $Destination 'Kokoro'
New-Item -ItemType Directory -Path $target -Force | Out-Null
foreach ($item in $members) { Copy-Item -LiteralPath (Join-Path $dir $item) -Destination $target -Force }
