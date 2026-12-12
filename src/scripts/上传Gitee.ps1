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
    [string]$Tag = ''
)

$ErrorActionPreference = 'Stop'
$ScriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$WsRoot = Split-Path -Parent (Split-Path -Parent $ScriptRoot)

if (-not $PartsDir) { $PartsDir = Join-Path $WsRoot '20_交付\client\gitee' }
if (-not $Tag) { $Tag = $Version }

$token = $env:GITEE_TOKEN
if (-not $token) { throw '缺少 GITEE_TOKEN 环境变量（Gitee → 设置 → 私人令牌，勾选 projects）' }
if (-not (Test-Path -LiteralPath $PartsDir)) { throw "分卷目录不存在：$PartsDir" }

$parts = Get-ChildItem -LiteralPath $PartsDir -File | Sort-Object Name
if ($parts.Count -eq 0) { throw "分卷目录里没有文件：$PartsDir" }
Write-Host ("发现 {0} 个分卷，合计 {1} MB" -f $parts.Count, [math]::Round(($parts | Measure-Object Length -Sum).Sum / 1MB, 1))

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

Write-Host "完成。把上面的直链按 001…009 顺序写进 client-manifest.json 的 parts。"
