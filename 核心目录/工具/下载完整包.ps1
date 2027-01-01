param([string]$OutputDirectory = $PSScriptRoot, [string]$Proxy = '')
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$null = New-Item -ItemType Directory -Path $OutputDirectory -Force
Add-Type -AssemblyName System.Net.Http
$handler = New-Object Net.Http.HttpClientHandler
if ($Proxy) { $handler.Proxy = New-Object Net.WebProxy($Proxy); $handler.UseProxy = $true }
$http = New-Object Net.Http.HttpClient($handler)
$http.Timeout = [TimeSpan]::FromMinutes(30)
$http.DefaultRequestHeaders.UserAgent.ParseAdd('Laplacehub-Full-Download/1')
$manifestUrl = 'https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/v1.44.0/full-manifest.json'
$buffer = New-Object byte[] (4MB)
try {
    $text = $http.GetStringAsync($manifestUrl).GetAwaiter().GetResult()
    $data = $text | ConvertFrom-Json
    if ($data.format -ne 'raw-split-zip64' -or $data.name -ne [IO.Path]::GetFileName($data.name) -or
        $data.name -match '[:\x00-\x1f]' -or $data.sha256 -notmatch '^[a-f0-9]{64}$') { throw '完整包清单格式无效。' }
    $total = [long]0
    foreach ($part in $data.parts) {
        if ([long]$part.size -le 0 -or $part.sha256 -notmatch '^[a-f0-9]{64}$' -or
            $part.url -notlike 'https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/v1.44.0/*') {
            throw '分卷清单格式无效。'
        }
        $total += [long]$part.size
    }
    if ($total -le 0 -or $total -ne [long]$data.size) { throw '分卷总大小不一致。' }
    $manifestPath = Join-Path $OutputDirectory 'full-manifest.json'
    [IO.File]::WriteAllText($manifestPath, $text, (New-Object Text.UTF8Encoding($false)))
    $target = Join-Path $OutputDirectory $data.name
    if (Test-Path -LiteralPath $target) {
        if ((Get-Item -LiteralPath $target).Length -eq $total -and
            (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -eq $data.sha256) {
            Write-Host '完整包已存在，校验通过。'
            return
        }
        throw '目标 ZIP 已存在且摘要不匹配，原文件已保留。请选择另一输出目录。'
    }
    $temporary = $target + '.download'
    $file = [IO.File]::Open($temporary, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite)
    try {
        if ($file.Length -gt $total) { throw '临时文件超过预期大小，已保留。请选择另一输出目录。' }
        $offset = [long]0
        $index = 0
        foreach ($part in $data.parts) {
            $index++
            $valid = $false
            if ($file.Length -ge $offset + [long]$part.size) {
                $file.Position = $offset
                $hash = [Security.Cryptography.SHA256]::Create()
                try {
                    $left = [long]$part.size
                    while ($left -gt 0) {
                        $read = $file.Read($buffer, 0, [int][Math]::Min($buffer.Length, $left))
                        if ($read -le 0) { throw '读取下载缓存时意外结束。' }
                        $null = $hash.TransformBlock($buffer, 0, $read, $buffer, 0)
                        $left -= $read
                    }
                    $null = $hash.TransformFinalBlock($buffer, 0, 0)
                    $valid = [BitConverter]::ToString($hash.Hash).Replace('-', '').ToLowerInvariant() -eq $part.sha256
                } finally { $hash.Dispose() }
            }
            if ($valid) { Write-Host "复用已校验分卷 $index / $($data.parts.Count)" }
            else {
                $success = $false
                for ($attempt = 1; $attempt -le 4; $attempt++) {
                    $response = $null
                    $stream = $null
                    $hash = [Security.Cryptography.SHA256]::Create()
                    try {
                        $response = $http.GetAsync([string]$part.url, [Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
                        $null = $response.EnsureSuccessStatusCode()
                        $stream = $response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
                        $file.Position = $offset
                        $received = [long]0
                        $watch = [Diagnostics.Stopwatch]::StartNew()
                        $last = [long]-1
                        while (($read = $stream.Read($buffer, 0, $buffer.Length)) -gt 0) {
                            $received += $read
                            if ($received -gt [long]$part.size) { throw '分卷响应超过清单大小。' }
                            $null = $hash.TransformBlock($buffer, 0, $read, $buffer, 0)
                            $file.Write($buffer, 0, $read)
                            if ([long]$watch.Elapsed.TotalSeconds -ne $last) {
                                $last = [long]$watch.Elapsed.TotalSeconds
                                Write-Progress -Activity "下载完整包分卷 $index / $($data.parts.Count)" -Status ("{0:N1} / {1:N1} GiB" -f (($offset + $received) / 1GB), ($total / 1GB)) -PercentComplete ([int](100 * ($offset + $received) / $total))
                            }
                        }
                        $null = $hash.TransformFinalBlock($buffer, 0, 0)
                        $actual = [BitConverter]::ToString($hash.Hash).Replace('-', '').ToLowerInvariant()
                        if ($received -ne [long]$part.size -or $actual -ne $part.sha256) { throw '分卷大小或 SHA-256 不符。' }
                        $file.Flush()
                        $success = $true
                        break
                    } catch {
                        Write-Warning "分卷 $index 第 $attempt 次未完成，已保留缓存。"
                        if ($attempt -eq 4) { throw }
                        Start-Sleep -Seconds ([Math]::Min(30, 2 * $attempt))
                    } finally {
                        if ($stream) { $stream.Dispose() }
                        if ($response) { $response.Dispose() }
                        $hash.Dispose()
                    }
                }
                if (-not $success) { throw '下载未完成，请稍后重新运行以复用已校验分卷。' }
                Write-Host "已下载并校验 $index / $($data.parts.Count)"
            }
            $offset += [long]$part.size
        }
    } finally { $file.Dispose() }
    Write-Progress -Activity '下载完整包' -Completed
    if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash.ToLowerInvariant() -ne $data.sha256) { throw '整包 SHA-256 不符，缓存已保留。' }
    Move-Item -LiteralPath $temporary -Destination $target
    Write-Host "完整包校验通过，可解压 $target"
    Write-Host '本脚本直接生成完整 ZIP，无需另外保存全部分卷。'
} finally { $http.Dispose(); $handler.Dispose() }
