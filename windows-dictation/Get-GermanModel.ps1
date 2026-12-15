$ErrorActionPreference = 'Stop'
$folder = Join-Path $env:LOCALAPPDATA 'PocketMic\Dictation\models'
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$name = 'parakeet-primeline-Q8_0.gguf'
$target = Join-Path $folder $name
$sha = 'dbd1ec2985aea64d16550a0068ea9153c0bc01955bf2a5c18b74ca213546d3cd'
$url = "https://huggingface.co/handy-computer/parakeet-primeline-gguf/resolve/cf04224dee82c8ad7184e99562680f2926c82bf7/$name"
if (Test-Path -LiteralPath $target) {
    if ((Get-FileHash -LiteralPath $target).Hash -ne $sha) { throw 'Existing file differs. Preserved.' }
    return
}
$part = "$target.part"
curl.exe --fail --silent --show-error --location --retry 3 --continue-at - --output $part $url
if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $part).Hash -ne $sha) { throw 'Download or verification failed.' }
Move-Item -LiteralPath $part -Destination $target
Write-Output 'German model verified.'
