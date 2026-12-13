param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $PSScriptRoot 'obj\tts'
$name = 'vits-melo-tts-zh_en'
$archive = Join-Path $dir 'melo.tar.bz2'
$hash = 'E58351ED7149F290A54534538BADD4077CDBE6FDDC964B24D0BEE870415D1514'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $hash) {
    & "$env:SystemRoot\System32\curl.exe" -fsSL --retry 3 -o $archive "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/$name.tar.bz2"
    if ($LASTEXITCODE -or (Get-FileHash -LiteralPath $archive).Hash -ne $hash) { throw 'Invalid MeloTTS archive' }
}
$members = @('model.onnx','tokens.txt','lexicon.txt','number.fst','date.fst','phone.fst','LICENSE','README.md' | ForEach-Object { "$name/$_" })
& "$env:SystemRoot\System32\tar.exe" -xf $archive -C $dir @members
if ($LASTEXITCODE) { throw 'MeloTTS unpack failed' }
$modelHash = 'BF30582EB1B012250A35B1A4A80E7DFBCF8485E7BB9DE0D95EFBBEEF0E4AD86D'
if ((Get-FileHash -LiteralPath (Join-Path $dir "$name/model.onnx")).Hash -ne $modelHash) { throw 'Invalid MeloTTS model' }
$target = Join-Path $Destination 'MeloTTS'
New-Item -ItemType Directory -Path $target -Force | Out-Null
foreach ($item in $members) { Copy-Item -LiteralPath (Join-Path $dir $item) -Destination $target -Force }
