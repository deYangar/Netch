Set-Location (Split-Path $MyInvocation.MyCommand.Path -Parent)

# mihomo 官方发行二进制（GPL-3.0，随包分发），版本固定便于复现。
# 选 windows-amd64-v1 构建（老 CPU 可跑，不要求 AVX2；2026-11-29 咩咩拍板，与上游一致）
$version = 'v1.19.34'
$zipName = "mihomo-windows-amd64-v1-$version.zip"
$url = "https://github.com/MetaCubeX/mihomo/releases/download/$version/$zipName"
# mihomo-windows-amd64-v1-v1.19.34.zip 官方 SHA256（2026-11-29 gh api 实测）
$sha256 = '703e325bfeee582f874b06d054eaae55ab7c194645d1835411685aafa85da5ea'

Invoke-WebRequest -Uri $url -OutFile $zipName
if ( -Not $? ) {
    exit $lastExitCode
}

$fileHash = (Get-FileHash $zipName -Algorithm SHA256).Hash.ToLower()
if ( $fileHash -ne $sha256 ) {
    Write-Host "mihomo SHA256 mismatch: $fileHash"
    exit 1
}

Expand-Archive -Path $zipName -DestinationPath 'extract'
if ( -Not $? ) {
    exit $lastExitCode
}

# 包内文件名是 mihomo-windows-amd64-v1.exe，落到 bin 的统一名 mihomo.exe
Copy-Item 'extract\mihomo-windows-amd64-v1.exe' '..\..\release\mihomo.exe'
Remove-Item -Recurse -Force 'extract'
Remove-Item $zipName

exit 0
