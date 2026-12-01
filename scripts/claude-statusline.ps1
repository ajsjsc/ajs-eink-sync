# ajs-eink-sync - statusLine cho Claude Code.
# Claude Code gửi JSON trạng thái qua stdin; script lưu phần rate_limits (hạn mức gói Pro/Max) ra
# %APPDATA%\ajs-eink-sync\claude_usage.json để ajs-eink-sync đọc, rồi in một dòng trạng thái ngắn.
$ErrorActionPreference = 'SilentlyContinue'
[Console]::InputEncoding = [Text.Encoding]::UTF8
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$raw = [Console]::In.ReadToEnd()
$line = 'Claude'
try {
    $j = $raw | ConvertFrom-Json
    if ($j.model.display_name) { $line = $j.model.display_name }
    if ($j.rate_limits) {
        $dir = Join-Path $env:APPDATA 'ajs-eink-sync'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $out = [ordered]@{
            updatedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
            rate_limits  = $j.rate_limits
        }
        $tmp = Join-Path $dir ('claude_usage.' + $PID + '.tmp')
        [IO.File]::WriteAllText($tmp, ($out | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
        Move-Item -Force -Path $tmp -Destination (Join-Path $dir 'claude_usage.json')
        $parts = @()
        if ($j.rate_limits.five_hour) { $parts += ('5h {0:0}%' -f [double]$j.rate_limits.five_hour.used_percentage) }
        if ($j.rate_limits.seven_day) { $parts += ('7d {0:0}%' -f [double]$j.rate_limits.seven_day.used_percentage) }
        if ($parts.Count -gt 0) { $line = (@($line) + $parts) -join ' · ' }
    }
} catch { }
Write-Output $line
