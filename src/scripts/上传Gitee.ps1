<#
  把客户端分包上传到 Gitee Release（国内下载快，免费）

  用法：
    $env:GITEE_TOKEN = "你的私人令牌"        # 需要 projects 权限
    pwsh -File 上传Gitee.ps1 -Version 154.8.6

  产物：9 个分卷作为 release 附件，返回的直链可直接写进 client-manifest.json 的 parts。
#>
param(
    [string]$Version = '154.8.6',
    [string]$Owner = 'kabosu666',
    [string]$Repo = 'nikke-client',
    [string]$PartsDir = '',
    [string]$Tag = '',
    # 只传匹配的文件（默认全传）；分卷目录里常混着整包，整包 >100 MB 会被 Gitee 拒绝，所以默认只取 .0xx 分卷
    [string]$Include = '*.0*',
    # 额外要带上的小文件（在 $PartsDir 或其父目录里找），例如客户端清单与补丁包
    [string[]]$ExtraFiles = @()
)

$ErrorActionPreference = 'Stop'
$ScriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$WsRoot = Split-Path -Parent (Split-Path -Parent $ScriptRoot)

if (-not $PartsDir) { $PartsDir = Join-Path $WsRoot '20_交付\client\gitee' }
if (-not $Tag) { $Tag = $Version }

$token = $env:GITEE_TOKEN
if (-not $token) { throw '缺少 GITEE_TOKEN 环境变量（Gitee → 设置 → 私人令牌，勾选 projects）' }
if (-not (Test-Path -LiteralPath $PartsDir)) { throw "分卷目录不存在：$PartsDir" }

$parts = @(Get-ChildItem -LiteralPath $PartsDir -File | Where-Object { $_.Name -like $Include } | Sort-Object Name)
if ($ExtraFiles.Count -gt 0) {
    $candidates = @(Get-ChildItem -LiteralPath $PartsDir -File) + @(Get-ChildItem -LiteralPath (Split-Path -Parent $PartsDir) -File -ErrorAction SilentlyContinue)
    foreach ($pat in $ExtraFiles) {
        $parts += @($candidates | Where-Object { $_.Name -like $pat } | Sort-Object Name -Descending | Select-Object -First 1)
    }
    $parts = @($parts | Where-Object { $_ } | Sort-Object Name -Unique)
}
if ($parts.Count -eq 0) { throw "目录里没有匹配 $Include 的文件：$PartsDir" }

# Gitee 硬限制：单附件 100 MB、单仓附件总量 1 GB（社区版）。超限要提前炸，不能等传到一半。
$oversize = @($parts | Where-Object { $_.Length -gt 100MB })
if ($oversize.Count -gt 0) { throw ("超过 Gitee 单附件 100 MB：" + (($oversize | ForEach-Object { "$($_.Name) $([math]::Round($_.Length/1MB,1))MB" }) -join ', ')) }
$totalMB = [math]::Round(($parts | Measure-Object Length -Sum).Sum / 1MB, 1)
Write-Host ("发现 {0} 个文件，合计 {1} MB" -f $parts.Count, $totalMB)
if ($totalMB -gt 900) { Write-Host "⚠ 该仓附件将超过 900 MB（上限 1 GB）：下一版上传前要先删旧版附件" -ForegroundColor Yellow }

$api = "https://gitee.com/api/v5/repos/$Owner/$Repo"

# 1) 建 release（已存在则复用）
$releaseId = $null
$existing = Invoke-RestMethod -Uri "$api/releases?access_token=$token&per_page=100" -Method Get
$hit = $existing | Where-Object { $_.tag_name -eq $Tag } | Select-Object -First 1
if ($hit) {
    $releaseId = $hit.id
    Write-Host "复用已有 release：$Tag（id=$releaseId）"
} else {
    $body = @{
        tag_name   = $Tag
        name       = "私服客户端 $Version"
        body       = "客户端基础包分卷（$($parts.Count) 个）。用工作台「版更管理 → 私服客户端 → 安装」自动下载并拼接，不需要手动处理。"
        target_commitish = 'master'
        prerelease = $false
    } | ConvertTo-Json
    $r = Invoke-RestMethod -Uri "$api/releases?access_token=$token" -Method Post -Body $body -ContentType 'application/json'
    $releaseId = $r.id
    Write-Host "已创建 release：$Tag（id=$releaseId）"
}

# 2) 逐个上传附件（Gitee 单文件 ≤100MB）
foreach ($p in $parts) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $uri = "$api/releases/$releaseId/attach_files?access_token=$token"
    $resp = curl.exe -s -X POST -F "file=@$($p.FullName)" $uri | ConvertFrom-Json
    $sw.Stop()
    if ($resp.browser_download_url) {
        Write-Host ("✓ {0}  {1} MB  {2}s" -f $p.Name, [math]::Round($p.Length / 1MB, 1), [math]::Round($sw.Elapsed.TotalSeconds, 1))
        Write-Host ("   " + $resp.browser_download_url)
    } else {
        Write-Host ("✗ {0} 上传失败" -f $p.Name) -ForegroundColor Red
        if ($resp.message) { Write-Host ("   " + $resp.message) }
    }
}

Write-Host "完成。清单本身不放附件（走仓库 raw 的 manifests/），直链前缀应与清单里的 url 前缀一致。"
