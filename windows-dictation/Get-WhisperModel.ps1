$ErrorActionPreference = 'Stop'
$folder = Join-Path $env:LOCALAPPDATA 'PocketMic\Dictation\models'
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$name = 'whisper-large-v3-turbo-Q8_0.gguf'
$target = Join-Path $folder $name
$sha = '257aa7ec9121c22c167d5e2c49e3e76b4ba0e6e27ebc13074eba0a80f8190220'
$url = "https://huggingface.co/handy-computer/whisper-large-v3-turbo-gguf/resolve/18ada752005f5fddef499256f9a458d0b37a203a/$name"
if (Test-Path -LiteralPath $target) {
    if ((Get-FileHash -LiteralPath $target).Hash -ne $sha) { throw 'Existing file differs. Preserved.' }
    return
}
$part = "$target.part"
curl.exe --fail --silent --show-error --location --retry 3 --continue-at - --output $part $url
if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $part).Hash -ne $sha) { throw 'Download or verification failed.' }
Move-Item -LiteralPath $part -Destination $target
Write-Output 'Whisper model verified.'
