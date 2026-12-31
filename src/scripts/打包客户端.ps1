<#
  打包私服客户端分发包（不含 Unity 资源缓存）

  产物（同一目录）：
    client-base-<ver>.zip     客户端核心（NIKKE\game + Launcher + sail_files）
    client-files-<ver>.json   文件清单（path/size/sha256），安装器与增量更新共用
    client-patches.zip        两处适配：935 官方原版启动器 + 私服 CA 证书

  白名单打包 + 广告关键词自检，避免第三方改过的页面混进来。

  155 起点（2027-01-01）：源目录用官方 155.6.11 / 启动器 935 整包
  client\candidate-935-20261231-172653\NIKKEG（只读）；935 启动器校验
  Authenticode 与 Launcher 目录完整性，补丁包只带官方原版 exe + myCA.pem，
  CA 追加到 game 的 intl_cacert.pem 与 Launcher\cacert.pem（后者运行时由
  Laplacehub 的 ClientGuard.HoldCacert 锁住防重写）。
#>
param(
    [string]$Version = '',
    [string]$OfficialRoot = 'E:\[3]Nikke\client\candidate-935-20261231-172653\NIKKEG',
    [string]$LauncherRoot = 'E:\[3]Nikke\client\candidate-935-20261231-172653\NIKKEG\Launcher',
    [string]$OutDir = '',
    [string]$WorkDir = '',
    [string]$ReleaseBaseUrl = '',
    [string]$GiteeRepo = 'nikke-client',
    [string]$GiteeTag = '',
    [int]$GiteePartMB = 95,
    [switch]$PatchOnly,
    [switch]$KeepStage
)

$ErrorActionPreference = 'Stop'
$ScriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$WsRoot = Split-Path -Parent (Split-Path -Parent $ScriptRoot)

if (-not $OutDir) { $OutDir = Join-Path $WsRoot '20_交付\client' }
if (-not $WorkDir) { $WorkDir = Join-Path $WsRoot '临时车间\client-stage' }

function Log([string]$m) { Write-Host ("[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss'), $m) }

# 生成适配补丁包：只含 935 官方原版启动器 + 私服 CA（全量打包与 -PatchOnly 共用）
function New-PatchArchive {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $patchStage = Join-Path $WorkDir "patches-$Version"
    if (Test-Path -LiteralPath $patchStage) { Remove-Item -LiteralPath $patchStage -Recurse -Force }
    New-Item -ItemType Directory -Path "$patchStage\Launcher" -Force | Out-Null
    $assetRoot = Split-Path -Parent $ScriptRoot
    Copy-Item -LiteralPath (Join-Path $assetRoot 'assets\launcher-0.0.6.935.exe') -Destination "$patchStage\Launcher\nikke_launcher.exe"
    Copy-Item -LiteralPath (Join-Path $assetRoot 'assets\myCA.pem') -Destination "$patchStage\myCA.pem"

    @'
Laplacehub 客户端适配包（155.6.11 / 启动器 0.0.6.935）
====================================================

包含两样东西，安装器会这样用：

1) Launcher\nikke_launcher.exe
   官方 0.0.6.935 原版启动器（SHA-256 9281ae230476cf2bf27b54c31d65fbd1fde7779312ecba6eb8191b5c49f97a0d）。
   935 启动器会校验 Authenticode 与 Launcher 目录完整性（改 exe 或
   intl_service\intl_cacert.pem 都会弹「文件校验失败 0.2」），所以固定用官方原版。

2) myCA.pem
   私服根证书。安装器把它**追加**到这两个文件末尾（不要替换）：
     <安装目录>\NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem
     <安装目录>\Launcher\cacert.pem

   Launcher\cacert.pem 每次启动会被启动器用内嵌官服 CA 包重写，运行时由
   Laplacehub 锁住该文件（只共享读句柄）阻止重写，启动结束后释放。
   Launcher\intl_service\intl_cacert.pem 属于完整性校验范围，不动。

   对应服务端 gameversion.json 里的 launcher_version_info 应报 nikke_launcher_0.0.6.935。
'@ | Set-Content -LiteralPath "$patchStage\README.txt" -Encoding UTF8

    $zip = Join-Path $OutDir "client-patches-$Version.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($patchStage, $zip)
    Log "适配包：$zip（$([math]::Round((Get-Item -LiteralPath $zip).Length/1KB,1)) KB）"
    return $zip
}

# ---------- 1. 版本 ----------
$sail = Join-Path $OfficialRoot 'sail_files\sail_version.dat'
if (-not (Test-Path -LiteralPath $sail)) { throw "找不到 sail_version.dat：$sail（-OfficialRoot 应指向官服 NIKKE 根目录）" }
$sailText = [System.Text.Encoding]::Default.GetString([System.IO.File]::ReadAllBytes($sail))
if (-not $Version) {
    $m = [regex]::Match($sailText, '\d+\.\d+\.\d+')
    if (-not $m.Success) { throw "解不出客户端版本，请用 -Version 指定" }
    $Version = $m.Value
}
Log "客户端版本：$Version"

# -PatchOnly：只重出补丁包并更新现有清单的 patches.size / patches.sha256，不重打整包
if ($PatchOnly) {
    $manifestPath = Join-Path $OutDir 'client-manifest.json'
    if (-not (Test-Path -LiteralPath $manifestPath)) { throw "找不到现有清单：$manifestPath；补丁模式只更新已有版本，请先跑全量打包" }
    $patchZip = New-PatchArchive
    $manifestObj = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ([string]$manifestObj.version -ne $Version) { throw "清单版本 $($manifestObj.version) 与本次打包版本 $Version 不一致：$manifestPath" }
    $manifestObj.patches.size = (Get-Item -LiteralPath $patchZip).Length
    $manifestObj.patches.sha256 = (Get-FileHash -LiteralPath $patchZip -Algorithm SHA256).Hash.ToLowerInvariant()
    [System.IO.File]::WriteAllText($manifestPath, ($manifestObj | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
    Log ("清单已更新 patches：size={0} sha256={1}" -f $manifestObj.patches.size, $manifestObj.patches.sha256)
    if (-not $KeepStage) { Remove-Item -LiteralPath (Join-Path $WorkDir "patches-$Version") -Recurse -Force -ErrorAction SilentlyContinue }
    return
}

# ---------- 2. 白名单拷贝 ----------
$stage = Join-Path $WorkDir "stage-$Version"
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }

$map = @(
    @{ From = Join-Path $OfficialRoot 'NIKKE\game'; To = 'NIKKE\game' },
    @{ From = $LauncherRoot;                        To = 'Launcher' },
    @{ From = Join-Path $OfficialRoot 'sail_files'; To = 'sail_files' }
)

# 这些运行时目录不进包
$excludeDirs = @('log', 'logs', 'Cache', 'cache', 'tiny_cache', '.tiny_cache', 'CrashSightLog', 'CSLog', 'diagnosis_tool', 'diagnosis_tool.bak', 'optempdl', 'GCloudSDKLog', '.laplacehub-client')

foreach ($m in $map) {
    if (-not (Test-Path -LiteralPath $m.From)) { throw "源目录不存在：$($m.From)" }
    $dest = Join-Path $stage $m.To
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    Log "拷贝 $($m.From) → $($m.To)"
    robocopy $m.From $dest /E /NFL /NDL /NJH /NJS /R:1 /W:1 /XD @excludeDirs /XF *.log *.pdb pld.dat NIKKE.exe_crashsight_data_db | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy 失败（$LASTEXITCODE）：$($m.From)" }
}

# ---------- 3. 广告/第三方内容自检 ----------
$patterns = '毛哥', '淘宝', 'taobao', 'shop\d*\.html', '购买请', '加群'
$bad = @()
Get-ChildItem -LiteralPath $stage -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Length -lt 5MB -and $_.Extension -in '.html', '.htm', '.js', '.json', '.txt', '.css', '.xml' } |
    ForEach-Object {
        try {
            $t = [System.IO.File]::ReadAllText($_.FullName)
            foreach ($p in $patterns) { if ($t -match $p) { $bad += "$($_.FullName)  ← $p"; break } }
        } catch { }
    }
if ($bad.Count -gt 0) {
    $bad | ForEach-Object { Write-Host "  ✗ $_" -ForegroundColor Red }
    throw "自检失败：分发包里发现第三方内容（见上），已中止"
}
Log "第三方内容自检：通过（0 命中）"

# ---------- 4. 文件清单 ----------
$files = @()
Get-ChildItem -LiteralPath $stage -Recurse -File | ForEach-Object {
    $rel = $_.FullName.Substring($stage.Length).TrimStart('\', '/').Replace('\', '/')
    $files += [pscustomobject]@{
        path   = $rel
        size   = $_.Length
        sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}
$totalMb = [math]::Round((($files | Measure-Object size -Sum).Sum) / 1MB, 1)
Log "文件数：$($files.Count)  合计：$totalMb MB"

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$filesJson = Join-Path $OutDir "client-files-$Version.json"
$manifest = [pscustomobject]@{
    schema      = 1
    product     = 'laplacehub-client'
    version     = $Version
    root        = 'NIKKE'      # 安装到 <安装目录>\ 下，即 NIKKE\game、Launcher、sail_files
    totalFiles  = $files.Count
    totalSize   = ($files | Measure-Object size -Sum).Sum
    generatedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    files       = $files
}
[System.IO.File]::WriteAllText($filesJson, ($manifest | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
Log "清单：$filesJson"

# ---------- 5. 客户端包 ----------
$baseZip = Join-Path $OutDir "client-base-$Version.zip"
if (Test-Path -LiteralPath $baseZip) { Remove-Item -LiteralPath $baseZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
Log "压缩客户端包（这一步最慢）…"
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $baseZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$baseItem = Get-Item -LiteralPath $baseZip
Log ("客户端包：{0}（{1} MB，sha256 {2}）" -f $baseZip, [math]::Round($baseItem.Length / 1MB, 1), (Get-FileHash -LiteralPath $baseZip -Algorithm SHA256).Hash.Substring(0, 16))

# ---------- 7.5 Gitee 分卷（单附件 ≤100 MB、单仓附件 ≤1 GB）----------
# 为什么在打包时切：Gitee 直链是国内用户的主力源，830 MB 整包传不上去；切卷必须与清单同批生成，
# 否则清单里的 sha256 和实际分卷对不上，安装会在「拼接后整包校验」才失败。
$parts = @()
$giteeBase = ''
if ($GiteeRepo) {
    if (-not $GiteeTag) { $GiteeTag = $Version }
    $giteeDir = Join-Path $OutDir 'gitee'
    New-Item -ItemType Directory -Path $giteeDir -Force | Out-Null
    $partSize = [int64]$GiteePartMB * 1MB
    $expect = [int][math]::Ceiling($baseItem.Length / $partSize)
    $existing = @(Get-ChildItem -LiteralPath $giteeDir -Filter "client-base-$Version.zip.0*" -ErrorAction SilentlyContinue | Sort-Object Name)
    if ($existing.Count -ne $expect) {
        foreach ($old in $existing) { Remove-Item -LiteralPath $old.FullName -Force -ErrorAction SilentlyContinue }
        $in = [System.IO.File]::OpenRead($baseZip)
        try {
            $buf = New-Object byte[] $partSize
            for ($i = 0; $i -lt $expect; $i++) {
                $name = "client-base-$Version.zip.{0:D3}" -f ($i + 1)
                $dst = Join-Path $giteeDir $name
                $out = [System.IO.File]::Create($dst)
                try {
                    $remain = [math]::Min($partSize, $baseItem.Length - $i * $partSize)
                    while ($remain -gt 0) {
                        $read = $in.Read($buf, 0, [int][math]::Min([int64]$buf.Length, $remain))
                        if ($read -le 0) { break }
                        $out.Write($buf, 0, $read)
                        $remain -= $read
                    }
                } finally { $out.Dispose() }
                Log ("分卷 {0}（{1} MB）" -f $name, [math]::Round((Get-Item -LiteralPath $dst).Length / 1MB, 1))
            }
        } finally { $in.Dispose() }
    } else {
        Log ("复用已切好的 {0} 个分卷：{1}" -f $existing.Count, $giteeDir)
    }

    $parts = @(Get-ChildItem -LiteralPath $giteeDir -Filter "client-base-$Version.zip.0*" | Sort-Object Name | ForEach-Object {
        [pscustomobject]@{
            url    = "https://gitee.com/kabosu666/$GiteeRepo/releases/download/$GiteeTag/$($_.Name)"
            size   = $_.Length
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    })
    $giteeBase = "https://gitee.com/kabosu666/$GiteeRepo/releases/download/$GiteeTag/client-base-$Version.zip.001"
    Log ("Gitee 直链基址：{0}（{1} 卷）" -f $giteeBase, $parts.Count)
}

# ---------- 6. 适配补丁包 ----------
$patchZip = New-PatchArchive

# ---------- 7. 增量包（与上一版清单 diff）----------
if (-not $ReleaseBaseUrl) {
    $ReleaseBaseUrl = "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/client-$Version"
}
$ReleaseBaseUrl = $ReleaseBaseUrl.TrimEnd('/')

$deltas = @()
$prevJson = Get-ChildItem -LiteralPath $OutDir -Filter 'client-files-*.json' -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -ne "client-files-$Version.json" } |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1

if ($prevJson) {
    $prev = Get-Content -LiteralPath $prevJson.FullName -Raw | ConvertFrom-Json
    $prevVer = [string]$prev.version
    $prevMap = @{}; foreach ($f in $prev.files) { $prevMap[$f.path] = $f.sha256 }
    $newMap  = @{}; foreach ($f in $files)     { $newMap[$f.path]  = $f.sha256 }

    $changed = @($files | Where-Object { -not $prevMap.ContainsKey($_.path) -or $prevMap[$_.path] -ne $_.sha256 })
    $deleted = @($prevMap.Keys | Where-Object { -not $newMap.ContainsKey($_) })

    Log ("与 $prevVer 比对：变化 $($changed.Count) 个，删除 $($deleted.Count) 个")
    if ($changed.Count -gt 0) {
        $dStage = Join-Path $WorkDir "delta-$prevVer-to-$Version"
        if (Test-Path -LiteralPath $dStage) { Remove-Item -LiteralPath $dStage -Recurse -Force }
        foreach ($f in $changed) {
            $src = Join-Path $stage ($f.path -replace '/', '\')
            $dst = Join-Path $dStage ($f.path -replace '/', '\')
            New-Item -ItemType Directory -Path (Split-Path -Parent $dst) -Force | Out-Null
            Copy-Item -LiteralPath $src -Destination $dst -Force
        }
        $dzip = Join-Path $OutDir "client-delta-$prevVer-to-$Version.zip"
        if (Test-Path -LiteralPath $dzip) { Remove-Item -LiteralPath $dzip -Force }
        [System.IO.Compression.ZipFile]::CreateFromDirectory($dStage, $dzip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
        $dItem = Get-Item -LiteralPath $dzip
        $deltas += [pscustomobject]@{
            from    = $prevVer
            url     = "$ReleaseBaseUrl/client-delta-$prevVer-to-$Version.zip"
            size    = $dItem.Length
            sha256  = (Get-FileHash -LiteralPath $dzip -Algorithm SHA256).Hash.ToLowerInvariant()
            deleted = $deleted
        }
        Log ("增量包：{0}（{1} MB）" -f $dzip, [math]::Round($dItem.Length / 1MB, 1))
        if (-not $KeepStage) { Remove-Item -LiteralPath $dStage -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

# ---------- 8. 客户端 manifest ----------
# 主源写 Gitee（国内直连、免代理），GitHub 由 mirrorRules 兜底；base/files/patches 三处共用一条规则。
$giteeReleaseRoot = "https://gitee.com/kabosu666/$GiteeRepo/releases/download/$GiteeTag"
$primaryRoot = $(if ($giteeBase) { $giteeReleaseRoot } else { $ReleaseBaseUrl })
$mirrorRules = @()
if ($giteeBase) { $mirrorRules = @([pscustomobject]@{ from = "$giteeReleaseRoot/"; to = "$ReleaseBaseUrl/" }) }

$manifestObj = [pscustomobject]@{
    schema   = 1
    product  = 'laplacehub-client'
    version  = $Version
    root     = 'NIKKE'
    base     = [pscustomobject]@{
        url    = $(if ($giteeBase) { $giteeBase } else { "$ReleaseBaseUrl/client-base-$Version.zip" })
        size   = $baseItem.Length
        sha256 = (Get-FileHash -LiteralPath $baseZip -Algorithm SHA256).Hash.ToLowerInvariant()
        parts  = $parts
    }
    files    = [pscustomobject]@{
        url    = "$primaryRoot/client-files-$Version.json"
        sha256 = (Get-FileHash -LiteralPath $filesJson -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    patches  = [pscustomobject]@{
        url    = "$primaryRoot/client-patches-$Version.zip"
        size   = (Get-Item -LiteralPath $patchZip).Length
        sha256 = (Get-FileHash -LiteralPath $patchZip -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    deltas      = $deltas
    mirrors     = @('https://ghfast.top/', 'https://gh-proxy.com/')
    mirrorRules = $mirrorRules
}
$manifestPath = Join-Path $OutDir 'client-manifest.json'
[System.IO.File]::WriteAllText($manifestPath, ($manifestObj | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
Log "清单：$manifestPath"

if (-not $KeepStage) { Remove-Item -LiteralPath $stage -Recurse -Force; Remove-Item -LiteralPath (Join-Path $WorkDir "patches-$Version") -Recurse -Force -ErrorAction SilentlyContinue }

Log "完成。产物目录：$OutDir"
