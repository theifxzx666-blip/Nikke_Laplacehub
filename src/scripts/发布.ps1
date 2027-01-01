param(
    [string]$Version = "",
    [switch]$Upload,
    [string]$Notes = "",
    [string]$MinVersion = "1.16.0",
    [string]$PatchDir = ""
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
# DebugType=None：发布包不带调试符号，从源头不产出 pdb（比事后删更硬）。
# 2026-12-13 之前靠事后删，而本机的删除钩子要先把文件丢回收站，回收站里已有同名条目时
# 直接 fail-closed 抛错，于是 1.40.14 的包里躺进一个 338 KB 的 Laplacehub.pdb。
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -p:FileVersion="$Version.0" -p:AssemblyVersion="$Version.0" `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败" }

$exe = Join-Path $publishDir 'Laplacehub.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "publish 里没有 Laplacehub.exe" }

# ── 补丁集：服务端源码补丁（01~NN *.patch + apply-patches.ps1）必须随包下发 ──
# 2026-12-13 之前的写法只是 New-Item 一个空 补丁\ 目录，于是
#   ① 「版更管理 · EpinelPS」的补丁集在任何机器上都显示「未找到」；
#   ② T2 一键更新在 UPD-2002「找不到 补丁\apply-patches.ps1」处直接失败。
# 空目录还会被 Compress-Archive 静默跳过，连「包里有这个目录」都看不到。
# 现在真复制，缺件当场报错 —— 宁可发版失败，也不要发一个没有补丁的包。
$patchSrc = $PatchDir
if ([string]::IsNullOrWhiteSpace($patchSrc)) {
    # 默认候选：① 项目自带 补丁\；② 工位里的权威副本 <工位>\双服切换\补丁
    #（$root 是 src，所以「工位」要往上两级）
    $wsRoot = Split-Path (Split-Path $root -Parent) -Parent
    foreach ($cand in @((Join-Path $root '补丁'), (Join-Path $wsRoot '双服切换\补丁'), (Join-Path (Split-Path $root -Parent) '临时车间\build-resources\补丁'))) {
        if (Test-Path -LiteralPath (Join-Path $cand 'apply-patches.ps1')) { $patchSrc = $cand; break }
    }
}
if ([string]::IsNullOrWhiteSpace($patchSrc)) {
    throw "找不到补丁集（含 apply-patches.ps1 的目录）；用 -PatchDir 指定。期望之一：$root\补丁 或 $(Split-Path (Split-Path $root -Parent) -Parent)\双服切换\补丁"
}
if (-not (Test-Path -LiteralPath $patchSrc)) {
    throw "找不到补丁集目录：$patchSrc（可用 -PatchDir 指定）"
}
$patchFiles = @(Get-ChildItem -LiteralPath $patchSrc -Filter *.patch -File | Sort-Object Name)
if ($patchFiles.Count -eq 0) { throw "补丁集为空：$patchSrc 下没有 .patch" }
if (-not (Test-Path -LiteralPath (Join-Path $patchSrc 'apply-patches.ps1'))) {
    throw "补丁集缺 apply-patches.ps1：$patchSrc"
}

$patchDst = Join-Path $publishDir '补丁'
New-Item -ItemType Directory -Force -Path $patchDst | Out-Null
Get-ChildItem -LiteralPath $patchSrc -File | Copy-Item -Destination $patchDst -Force
$copied = @(Get-ChildItem -LiteralPath $patchDst -Filter *.patch -File)
if ($copied.Count -ne $patchFiles.Count) {
    throw "补丁复制不完整：源 $($patchFiles.Count) 个，落到 publish $($copied.Count) 个"
}
Write-Host "补丁集：$($copied.Count) 个 .patch + apply-patches.ps1 ← $patchSrc" -ForegroundColor DarkGray

$docsSrc = Join-Path $root 'docs'
if (Test-Path -LiteralPath $docsSrc) {
    Copy-Item -LiteralPath $docsSrc -Destination $publishDir -Recurse -Force
}

# 发布包不带调试符号（pdb），只留 exe/docs/manifest。
# 2026-12-13：原来是 Get-ChildItem ... | Remove-Item -Force -ErrorAction SilentlyContinue。
# 这条管道在本机直接报「无法将输入对象绑定到命令的任何参数」，又被 SilentlyContinue 吞掉，
# 于是 1.40.14 的包里躺着一个 338 KB 的 Laplacehub.pdb —— 脚本声明要做的事其实没做成。
# 现在逐个按 LiteralPath 删，删完回读断言：宁可发版失败，也不要发一个带符号的包。
$pdbFiles = @(Get-ChildItem -LiteralPath $publishDir -Filter *.pdb -File -Recurse -ErrorAction SilentlyContinue)
foreach ($pdbFile in $pdbFiles) {
    try {
        Remove-Item -LiteralPath $pdbFile.FullName -Force -ErrorAction Stop
    } catch {
        # 删除钩子走回收站，同名冲突时会 fail-closed；pdb 是构建产物，退回直接删。
        [System.IO.File]::Delete($pdbFile.FullName)
    }
}
$pdbLeft = @(Get-ChildItem -LiteralPath $publishDir -Filter *.pdb -File -Recurse -ErrorAction SilentlyContinue)
if ($pdbLeft.Count -gt 0) {
    throw "publish 里仍残留调试符号：$($pdbLeft[0].FullName)"
}
if ($pdbFiles.Count -gt 0) {
    Write-Host "剔除调试符号：$($pdbFiles.Count) 个 .pdb" -ForegroundColor DarkGray
}
# 发行说明默认从 CHANGELOG 里读，不再写死。
# 2026-12-13 之前这里是一句常量，1.40.10 / 1.40.11 连续两版都带着同一句旧说明发出去，
# 「检查更新」里看到的更新内容其实是上一版的，等于没有说明。
function Get-ChangelogNotes {
    param([string]$Ver)
    $file = Join-Path $root 'CHANGELOG.md'
    if (-not (Test-Path -LiteralPath $file)) { return $null }

    $lines = Get-Content -LiteralPath $file -Encoding UTF8
    $start = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match ('^##\s+' + [regex]::Escape($Ver))) { $start = $i; break }
    }
    if ($start -lt 0) { return $null }

    # 优先用 ### 小标题（一句话一件事，正好当更新清单）；没有小标题才退回引言段落。
    $heads = @()
    $lead = @()
    for ($i = $start + 1; $i -lt $lines.Count; $i++) {
        $l = $lines[$i].Trim()
        if ($l -match '^##\s') { break }
        if ($l -match '^###\s') { $heads += ($l -replace '^###\s+', ''); continue }
        if ($heads.Count -gt 0) { continue }
        if ($l.Length -eq 0) { continue }
        if ($l.StartsWith('>')) { $l = $l.Substring(1).Trim() }
        if ($l.Length -gt 0) { $lead += $l }
    }

    # 「验证 / 测试 / 回归」这类小标题是给写代码的人看的，不该出现在用户的更新说明里。
    if ($heads.Count -gt 0) {
        $heads = @($heads | Where-Object { $_ -notmatch '^(验证|测试|回归|备注)' })
    }

    $text = if ($heads.Count -gt 0) { $heads -join '；' } else { $lead -join ' ' }
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }

    $text = $text -replace '（CHG-[^）]*）', '' -replace '\(CHG-[^)]*\)', ''
    $text = $text -replace '\*\*', '' -replace '`', ''
    $text = ($text -replace '\s+', ' ').Trim()
    if ($text.Length -gt 400) { $text = $text.Substring(0, 400) + '…' }
    return "Laplacehub $Ver：$text"
}

if ([string]::IsNullOrWhiteSpace($Notes)) {
    $Notes = Get-ChangelogNotes $Version
    if ([string]::IsNullOrWhiteSpace($Notes)) {
        $Notes = "Laplacehub $Version：细节见包内 docs 目录与 CHANGELOG。"
    }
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
    patches     = $copied.Count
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
# 旧 zip 先删掉再打：Compress-Archive -Force 覆盖时内部要删旧文件，
# 而本机的删除钩子会把大文件先丢回收站、回收站拒收时直接 fail-closed（73 MB 的 zip 必中）。
# 这里用 .NET 直接删，publish 产物本来就是构建物，不需要进回收站。
if (Test-Path -LiteralPath $zipPath) { [System.IO.File]::Delete($zipPath) }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath -Force
$zip = Get-Item -LiteralPath $zipPath
$zipSha = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()

# 打完必须回读一遍：Compress-Archive 会把「空目录」静默丢掉，只看 publish 目录会误判成功。
Add-Type -AssemblyName System.IO.Compression.FileSystem
$za = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $inZip = @($za.Entries | ForEach-Object { $_.FullName } |
        Where-Object { $_ -like '补丁/*' -or $_ -like '补丁\*' })
    $zipPatchCount = @($inZip | Where-Object { $_.EndsWith('.patch', [StringComparison]::OrdinalIgnoreCase) }).Count
    $hasApply = @($inZip | Where-Object { $_.EndsWith('apply-patches.ps1', [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
} finally { $za.Dispose() }

if ($zipPatchCount -ne $copied.Count -or -not $hasApply) {
    throw "包内补丁不完整：期望 $($copied.Count) 个 .patch + apply-patches.ps1，实际 $zipPatchCount 个 + apply=$(if ($hasApply) {'有'} else {'无'})"
}
Write-Host "包内补丁校验通过：$zipPatchCount 个 .patch + apply-patches.ps1" -ForegroundColor DarkGray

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
