<#
  把清单推到 Gitee 仓库 raw（manifests/ 目录）——国内直连的落点。

  为什么清单不放 release 附件：附件地址带 tag，每版都变，客户端得先拿到「新地址」才知道去哪下，
  而拿地址这一步本身就要走 GitHub（死循环）。放 raw 的固定路径，地址永不变，只覆盖内容。

  用法：
    $env:GITEE_TOKEN = "私人令牌"        # 需要 projects 权限
    pwsh -File 上传清单.ps1 -File ..\..\临时车间\release\1.40.9\manifest.json
    pwsh -File 上传清单.ps1 -File ..\..\20_交付\client\client-manifest.json -Repo nikke-client -Path manifests/client-manifest.json

  不带 -File 时按 -Repo 用默认产物路径（发布/打包脚本的默认输出）。
#>
param(
    [string]$File = '',
    [ValidateSet('nikke_laplacehub', 'nikke-client', 'nikke_-epine-ips')]
    [string]$Repo = 'nikke_laplacehub',
    [string]$Path = '',
    [string]$Owner = 'kabosu666',
    [string]$Branch = 'master',
    [string]$Message = ''
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

# $PSScriptRoot 在「以文件方式执行」时才有值；以内存脚本块调用时为空，退回当前目录
$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
$WsRoot = Split-Path -Parent (Split-Path -Parent $ScriptRoot)

# 各仓的默认落点：文件名固定，换版本只换内容
$defaults = @{
    'nikke_laplacehub' = @{ Rel = '临时车间\release\manifest.json'; Path = 'manifests/manifest.json' }
    'nikke-client'     = @{ Rel = '20_交付\client\client-manifest.json'; Path = 'manifests/client-manifest.json' }
    'nikke_-epine-ips' = @{ Rel = '20_交付\server\server-manifest.json'; Path = 'manifests/server-manifest.json' }
}

if (-not $Path) { $Path = $defaults[$Repo].Path }

# -File 省略时按仓找默认产物；发布脚本产出的清单在 临时车间\release\<版本>\ 下，取最新一份
if (-not $File) {
    $guess = Join-Path $WsRoot $defaults[$Repo].Rel
    if (-not (Test-Path -LiteralPath $guess)) {
        $relDir = Join-Path $WsRoot '临时车间\release'
        if (Test-Path -LiteralPath $relDir) {
            $guess = @(Get-ChildItem -LiteralPath $relDir -Recurse -Filter 'manifest.json' -File |
                       Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
        }
    }
    if (-not $guess -or -not (Test-Path -LiteralPath $guess)) {
        throw "找不到要上传的清单，请用 -File 指定（仓库：$Repo）"
    }
    $File = $guess
}

if (-not (Test-Path -LiteralPath $File)) { throw "清单不存在：$File" }
$token = $env:GITEE_TOKEN
if (-not $token) { throw '缺少 GITEE_TOKEN 环境变量（Gitee → 设置 → 私人令牌，勾选 projects）' }

$item = Get-Item -LiteralPath $File
$bytes = [System.IO.File]::ReadAllBytes($File)
$text = [System.IO.File]::ReadAllText($File) -replace '^\uFEFF', ''
try { $ver = ($text | ConvertFrom-Json).version } catch { $ver = '(解析失败)' }
if (-not $Message) { $Message = "manifest v$ver" }

# 上传前自检：推一份坏 JSON 上去，三个资源会一起「检查失败」，且现场没有别的信号
try { $null = $text | ConvertFrom-Json } catch { throw "清单不是合法 JSON，拒绝上传：$($_.Exception.Message)" }
if ($text -match '^\s*\{?\s*"schema"') { } else { throw '清单缺少 schema 字段，看起来不是清单文件' }

$api = "https://gitee.com/api/v5/repos/$Owner/$Repo"
$b64 = [Convert]::ToBase64String($bytes)

# 文件已存在时 Gitee 要求带 sha，否则 400（"sha is missing"）；不存在时只能 POST
$sha = $null
try {
    $cur = Invoke-RestMethod -Uri "$api/contents/$Path`?access_token=$token&ref=$Branch" -Method Get
    if ($cur -is [array]) { $cur = $cur | Select-Object -First 1 }
    if ($cur -and $cur.type -eq 'file') { $sha = $cur.sha }
} catch {
    # 404 = 还没这个文件，走新建
}

$payload = @{
    access_token = $token
    content      = $b64
    message      = $Message
    branch       = $Branch
}
if ($sha) { $payload.sha = $sha }
$body = [System.Text.Encoding]::UTF8.GetBytes(($payload | ConvertTo-Json -Compress))

$method = if ($sha) { 'Put' } else { 'Post' }
$resp = Invoke-RestMethod -Uri "$api/contents/$Path" -Method $method -Body $body -ContentType 'application/json; charset=utf-8'
Write-Host ("✓ {0} {1}  {2:N1} KB  v{3}" -f $Repo, $Path, ($bytes.Length / 1KB), $ver) -ForegroundColor Green

# 回读一次 raw：推成功不等于国内能拿到（raw 走 CDN，302 到 raw.giteeusercontent.com）
$rawUrl = "https://gitee.com/$Owner/$Repo/raw/$Branch/$Path"
try {
    $probe = Invoke-WebRequest -Uri $rawUrl -UseBasicParsing -TimeoutSec 30
    $same = ($probe.RawContentLength -eq $bytes.Length)
    Write-Host ("  回读 {0}  {1} B{2}" -f $probe.StatusCode, $probe.RawContentLength, $(if ($same) { '（与本地一致）' } else { ' ⚠ 字节数不一致' })) -ForegroundColor $(if ($same) { 'DarkGray' } else { 'Yellow' })
    Write-Host "  $rawUrl"
} catch {
    Write-Host "  回读失败（不影响上传结果，稍后由客户端实际拉取验证）：$($_.Exception.Message)" -ForegroundColor Yellow
}
