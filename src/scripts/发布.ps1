param(
    [string]$Version = "",
    [switch]$Upload,
    [string]$Notes = "",
    [string]$MinVersion = "1.16.0"
)

# 打包发布：publish → 包内 manifest.json → zip → 发布用 manifest.json → （可选）gh release
#
# 2026-12-12 两条修正：
#   ① manifest.json 现在会一起打进 zip（包里自带版本/校验信息），
#      同时仍单独写一份给自更新用（那份记的是 zip 的 sha256，包里那份记的是 exe 的）。
#   ② 版本号只从 csproj 读，不再有脚本默认值 —— 之前脚本默认 1.18.7、csproj 里是别的，
#      发出来的包和自更新判断对不上。

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'Laplacehub.csproj'
# 产物不进源码树：publish / release 都放到工位级的 临时车间\ 下
$publishDir = Join-Path (Split-Path $root -Parent) '临时车间\publish'
$releaseRoot = Join-Path (Split-Path $root -Parent) "临时车间\release\$Version"

# ── 版本号：csproj 是唯一来源 ──
$projText = Get-Content -LiteralPath $project -Raw
if ([string]::IsNullOrWhiteSpace($Version)) {
    $m = [regex]::Match($projText, '<Version>\s*([^<]+?)\s*</Version>')
    if (-not $m.Success) { throw "csproj 里没有 <Version>" }
    $Version = $m.Groups[1].Value
}
$releaseRoot = Join-Path (Split-Path $root -Parent) "临时车间\release\$Version"
$zipName = "Laplacehub-v$Version-win-x64.zip"
$zipPath = Join-Path $releaseRoot $zipName
$manifestPath = Join-Path $releaseRoot 'manifest.json'

Write-Host "== Laplacehub WPF $Version ==" -ForegroundColor Cyan

if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $publishDir, $releaseRoot | Out-Null

Set-Location $root
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -p:FileVersion="$Version.0" -p:AssemblyVersion="$Version.0" `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败" }

$exe = Join-Path $publishDir 'Laplacehub.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "publish 里没有 Laplacehub.exe" }
if (-not (Test-Path -LiteralPath (Join-Path $publishDir '补丁'))) {
    New-Item -ItemType Directory -Force -Path (Join-Path $publishDir '补丁') | Out-Null
}

$docsSrc = Join-Path $root 'docs'
if (Test-Path -LiteralPath $docsSrc) {
    Copy-Item -LiteralPath $docsSrc -Destination $publishDir -Recurse -Force
}

# 发布包不带调试符号（pdb），只留 exe/docs/manifest
Get-ChildItem -LiteralPath $publishDir -Filter *.pdb -Recurse -ErrorAction SilentlyContinue |
    Remove-Item -Force -ErrorAction SilentlyContinue
if ([string]::IsNullOrWhiteSpace($Notes)) {
    $Notes = "Laplacehub $Version：首次引导可分别指定客户端/服务端路径；一键体检不再卡死；运行时日志落盘；服务端安装跨线程异常修复。"
}

$publishedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
$assetUrl = "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/v$Version/$zipName"
# Gitee 直连放第一位（国内主力，免代理）；资产名与 GitHub 同名，需用 上传Gitee.ps1 同步。
# 未上传时探测拿不到字节，自更新会按 0 KB/s 跳过，不影响其它通道。
$giteeAssetUrl = "https://gitee.com/kabosu666/nikke_laplacehub/releases/download/v$Version/$zipName"
$mirrors = @($giteeAssetUrl, "https://ghfast.top/$assetUrl", "https://gh-proxy.com/$assetUrl")

# ── ① 包内清单：记 exe 的 sha256，用于「这个包有没有被换过」自检 ──
$exeItem = Get-Item -LiteralPath $exe
$exeSha = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$packageManifest = [ordered]@{
    schema      = 1
    product     = 'laplacehub'
    channel     = 'stable'
    purpose     = 'package'
    version     = $Version
    minVersion  = $MinVersion
    publishedAt = $publishedAt
    notes       = $Notes
    assets      = @(
        [ordered]@{
            os     = 'win-x64'
            url    = $assetUrl
            size   = $exeItem.Length
            sha256 = $exeSha
            entry  = 'Laplacehub.exe'
        }
    )
}
$packageManifestPath = Join-Path $publishDir 'manifest.json'
[System.IO.File]::WriteAllText($packageManifestPath,
    ($packageManifest | ConvertTo-Json -Depth 8),
    (New-Object System.Text.UTF8Encoding($false)))

# ── ② 打 zip（含包内 manifest.json）──
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath -Force
$zip = Get-Item -LiteralPath $zipPath
$zipSha = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()

# ── ③ 发布清单：记 zip 的 size/sha256，自更新下载后按这个校验 ──
$manifest = [ordered]@{
    schema      = 1
    product     = 'laplacehub'
    channel     = 'stable'
    version     = $Version
    minVersion  = $MinVersion
    publishedAt = $publishedAt
    notes       = $Notes
    assets      = @(
        [ordered]@{
            os      = 'win-x64'
            url     = $assetUrl
            size    = $zip.Length
            sha256  = $zipSha
            entry   = 'Laplacehub.exe'
            mirrors = $mirrors
        }
    )
}
[System.IO.File]::WriteAllText($manifestPath,
    ($manifest | ConvertTo-Json -Depth 8),
    (New-Object System.Text.UTF8Encoding($false)))

Write-Host "zip: $zipPath ($($zip.Length) B)" -ForegroundColor Green
Write-Host "zip sha256: $zipSha"
Write-Host "exe sha256: $exeSha"
Write-Host "包内清单: $packageManifestPath"
Write-Host "发布清单: $manifestPath"

# 打包后立刻自检：包内清单的 exe 校验值必须和刚打出来的 exe 一致
$verify = Join-Path $publishDir 'Laplacehub.exe'
if ((Get-FileHash -LiteralPath $verify -Algorithm SHA256).Hash.ToLowerInvariant() -ne $exeSha) {
    throw "包自检失败：manifest.json 记的 exe sha256 与实际不一致"
}

if ($Upload) {
    gh release create "v$Version" $zipPath $manifestPath --title "Laplacehub v$Version" --notes $Notes

    # ── Gitee 同步：包 + 清单，国内直连的两件事，缺一件都白搭 ──
    # 包不传 → manifest 里的 gitee 直链 404，自更新退到 ghfast/gh-proxy；
    # 清单不传 → 国内无代理用户连「检查更新」都点不动（主地址在 GitHub），连兜底都走不到。
    if ($env:GITEE_TOKEN) {
        try {
            & (Join-Path $PSScriptRoot '上传Gitee.ps1') -Version $Version -Repo 'nikke_laplacehub' `
                -PartsDir $releaseRoot -Include 'Laplacehub-v*.zip' -Tag "v$Version"
        } catch {
            Write-Host "⚠ Gitee 包上传失败（清单仍会推，只是国内会退到 ghfast/gh-proxy）：$($_.Exception.Message)" -ForegroundColor Yellow
        }
        & (Join-Path $PSScriptRoot '上传清单.ps1') -File $manifestPath -Repo 'nikke_laplacehub'
    } else {
        Write-Host '⚠ 未设置 GITEE_TOKEN：这一次只发了 GitHub，国内用户要走 ghfast/gh-proxy 兜底。' -ForegroundColor Yellow
        Write-Host "   补发：`$env:GITEE_TOKEN='<令牌>'; pwsh -File src\scripts\上传清单.ps1 -File `"$manifestPath`""
    }
} else {
    Write-Host "未上传；加 -Upload 用 gh 创建 release（zip + 发布清单两份资产）。" -ForegroundColor Yellow
}
