# 計測用の部屋（固定の中身・専用データ）を用意する共通部分。Measure-Loomo.ps1 と Update-StartupProfile.ps1 が dot-source する。
# 普段使いの Loomo とは別のデータ（%TEMP%\Loomo-perf）で起こし、常駐ホスト・MCP の窓口など起動中の Loomo すべてで共有するものは使わない。

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
# 部屋の exe（ペインの画面を持つほう）と、それを起こす箱の exe。部屋はじかに起こせない（箱を起こして終わる）。
$exe = Join-Path $repo 'src\Loomo.App\bin\Release\sk0ya.Loomo.Room.exe'
$boxExe = Join-Path (Split-Path $exe) 'sk0ya.Loomo.App.exe'
$work = Join-Path ([IO.Path]::GetTempPath()) 'Loomo-perf'
$data = Join-Path $work 'data'
$room = Join-Path $work 'room'
$workspaceId = '10000000-0000-4000-8000-000000000001'
$snapshot = Join-Path $work 'real-snapshot'

function New-Room {
    # 中身は毎回同じ。リポジトリの中身で値が動かないよう、Loomo 自身は開かない。
    if (Test-Path $room) { Remove-Item $room -Recurse -Force }
    foreach ($p in 1..20) {
        $dir = Join-Path $room ('src\part-{0:00}' -f $p)
        New-Item -ItemType Directory -Force $dir | Out-Null
        foreach ($f in 1..10) {
            $lines = 1..200 | ForEach-Object { "part $p file $f line $_ : the quick brown fox jumps over the lazy dog" }
            [IO.File]::WriteAllLines((Join-Path $dir ('notes-{0:00}.txt' -f $f)), [string[]]$lines)
        }
    }
    [IO.File]::WriteAllText((Join-Path $room 'page.html'), '<!doctype html><meta charset="utf-8"><title>page</title><h1>page</h1>')
    git -C $room init -q
    git -C $room add -A
    git -C $room -c user.name=perf -c user.email=perf@example.invalid -c commit.gpgsign=false commit -q -m room
    if ($LASTEXITCODE -ne 0) { throw '計測用の部屋のリポジトリを作れませんでした。' }
}

function Reset-Data {
    # WebView2 のプロファイルだけ残す（作り直すと毎回「初めての起動」を測ることになる）。
    New-Item -ItemType Directory -Force $data | Out-Null
    Get-ChildItem $data -Force | Where-Object Name -ne 'WebView2' | Remove-Item -Recurse -Force
    $now = [DateTime]::UtcNow.ToString('o')
    @{ persistentTerminalSessions = $false; claudeCodeIdeIntegration = $false; gitAutoFetch = $false } |
        ConvertTo-Json | Set-Content (Join-Path $data 'settings.json') -Encoding utf8NoBOM
    @{ left = 80; top = 80; right = 1360; bottom = 880; shape = 'Normal' } |
        ConvertTo-Json | Set-Content (Join-Path $data 'window.json') -Encoding utf8NoBOM
    @{ version = 2; activeWorkspaceId = $workspaceId
       workspaces = @(@{ id = $workspaceId; rootPath = $room; name = 'room'; lastUsedUtc = $now; pinned = $false; additionalFolders = @() }) } |
        ConvertTo-Json -Depth 5 | Set-Content (Join-Path $data 'workspaces.json') -Encoding utf8NoBOM
    @{ rooms = @($room); active = $room; ratio = 0.5 } | ConvertTo-Json | Set-Content (Join-Path $data 'box.json') -Encoding utf8NoBOM
    $stateDir = Join-Path $data "workspaces\$($workspaceId.Replace('-', ''))"
    New-Item -ItemType Directory -Force $stateDir | Out-Null
    (Get-Content (Join-Path $PSScriptRoot 'room.state.json') -Raw).
        Replace('{{ROOT_URL}}', $room.Replace('\', '/')).Replace('{{ROOT}}', $room.Replace('\', '\\')) |
        Set-Content (Join-Path $stateDir 'state.json') -Encoding utf8NoBOM
}

function Get-Tree([int]$rootId) {
    $children = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId | Group-Object ParentProcessId -AsHashTable
    $queue = [Collections.Generic.Queue[int]]::new(); $queue.Enqueue($rootId)
    while ($queue.Count) {
        $id = $queue.Dequeue(); $id
        if ($children.ContainsKey([uint32]$id)) { foreach ($c in $children[[uint32]$id]) { $queue.Enqueue([int]$c.ProcessId) } }
    }
}

function Read-Mark([string]$name) {
    $log = Join-Path $data 'startup.log'
    if (-not (Test-Path $log)) { return $null }
    $hit = Select-String -Path $log -Pattern "^\s*(\d+) ms .*$([regex]::Escape($name))" | Select-Object -First 1
    if ($hit) { [int]$hit.Matches[0].Groups[1].Value }
}

# 普段の部屋（%APPDATA%\Loomo）の写し。WebView2 のプロファイル（Cookie など）は写さない。
# 写しで起こすときも、起動中の Loomo すべてで共有するもの（常駐ホスト・MCP の窓口）と自動 fetch は切る。
function Save-RealSnapshot {
    $source = Join-Path $env:APPDATA 'Loomo'
    if (Test-Path $snapshot) { Remove-Item $snapshot -Recurse -Force }
    robocopy $source $snapshot /E /NFL /NDL /NJH /NJS /NP /R:1 /W:1 /XD (Join-Path $source 'WebView2') /XF crash.log startup.log '*.bak*' | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "普段の部屋を写せませんでした（robocopy $LASTEXITCODE）。" }
    $global:LASTEXITCODE = 0
}

function Reset-RealData {
    New-Item -ItemType Directory -Force $data | Out-Null
    Get-ChildItem $data -Force | Where-Object Name -ne 'WebView2' | Remove-Item -Recurse -Force
    Copy-Item (Join-Path $snapshot '*') $data -Recurse -Force
    $settingsPath = Join-Path $data 'settings.json'
    $settings = if (Test-Path $settingsPath) { Get-Content $settingsPath -Raw | ConvertFrom-Json -AsHashtable } else { @{} }
    $settings['persistentTerminalSessions'] = $false
    $settings['claudeCodeIdeIntegration'] = $false
    $settings['gitAutoFetch'] = $false
    $settings | ConvertTo-Json -Depth 64 | Set-Content $settingsPath -Encoding utf8NoBOM
}
