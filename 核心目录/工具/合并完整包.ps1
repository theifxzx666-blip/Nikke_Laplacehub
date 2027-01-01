param([string]$Manifest = '', [string]$OutputDirectory = '')
$ErrorActionPreference = 'Stop'
if (-not $Manifest) { $Manifest = Join-Path $PSScriptRoot 'full-manifest.json' }
$Manifest = (Resolve-Path -LiteralPath $Manifest).Path
$folder = Split-Path -Parent $Manifest
if (-not $OutputDirectory) { $OutputDirectory = $folder }
$null = New-Item -ItemType Directory -Path $OutputDirectory -Force
$data = Get-Content -LiteralPath $Manifest -Raw -Encoding UTF8 | ConvertFrom-Json
if ($data.format -ne 'raw-split-zip64' -or $data.name -ne [IO.Path]::GetFileName($data.name) -or
    $data.name -match '[:\x00-\x1f]' -or $data.sha256 -notmatch '^[a-f0-9]{64}$') { throw '完整包清单格式无效。' }
$total = [long]0
foreach ($part in $data.parts) {
    if ($part.name -ne [IO.Path]::GetFileName($part.name) -or $part.name -match '[:\x00-\x1f]' -or
        $part.sha256 -notmatch '^[a-f0-9]{64}$' -or [long]$part.size -le 0) { throw '分卷清单格式无效。' }
    $total += [long]$part.size
}
if ($total -le 0 -or $total -ne [long]$data.size) { throw '分卷总大小不一致。' }
$target = Join-Path $OutputDirectory $data.name
if (Test-Path -LiteralPath $target) {
    if ((Get-Item -LiteralPath $target).Length -eq $total -and
        (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -eq $data.sha256) {
        Write-Host '完整包已存在，SHA-256 校验通过。'
        exit 0
    }
    throw '目标 ZIP 已存在且摘要不匹配，原文件已保留。请选择另一输出目录。'
}
$partial = $target + '.partial-' + [Guid]::NewGuid().ToString('N')
$buffer = New-Object byte[] (4MB)
$output = [IO.File]::Open($partial, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
try {
    $index = 0
    foreach ($part in $data.parts) {
        $path = Join-Path $folder $part.name
        if ((Get-Item -LiteralPath $path).Length -ne [long]$part.size) { throw "分卷大小不符 $($part.name)" }
        $hash = [Security.Cryptography.SHA256]::Create()
        $input = [IO.File]::OpenRead($path)
        try {
            while (($read = $input.Read($buffer, 0, $buffer.Length)) -gt 0) {
                $null = $hash.TransformBlock($buffer, 0, $read, $buffer, 0)
                $output.Write($buffer, 0, $read)
            }
            $null = $hash.TransformFinalBlock($buffer, 0, 0)
            $actual = [BitConverter]::ToString($hash.Hash).Replace('-', '').ToLowerInvariant()
            if ($actual -ne $part.sha256) { throw "分卷 SHA-256 不符 $($part.name)" }
        } finally { $input.Dispose(); $hash.Dispose() }
        $index++
        Write-Host "已校验并合并 $index / $($data.parts.Count)"
    }
} finally { $output.Dispose() }
if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash.ToLowerInvariant() -ne $data.sha256) {
    throw '整包 SHA-256 不符，未生成正式 ZIP，临时文件已保留。'
}
Move-Item -LiteralPath $partial -Destination $target
Write-Host "完整包校验通过，可解压 $target"
Write-Host '下载分卷已保留，没有自动删除文件。'
