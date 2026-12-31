# 本体の実機確認を Windows サンドボックスの中でする道具。人の画面・マウス・キーボードを奪わず、普段使いの Loomo にも触れない。
#
#   Import-Module ./tools/ui/LoomoSandbox.psm1 -Force
#   Start-LoomoSandbox                      # ビルドしてサンドボックスを起こす（既に起きていればそのまま使う）
#   Invoke-LoomoSandbox { Start-LoomoApp }  # 中で Loomo を起こす
#   Invoke-LoomoSandbox { $w = Get-LoomoWindow | Select-Object -First 1; Save-LoomoShot -Window $w -Path C:\out\s01.png }
#   Invoke-LoomoSandbox { Invoke-LoomoClick -Window $w -X 58 -Y 73; Save-LoomoShot -Window $w -Path C:\out\s02.png }
#   Update-LoomoSandbox                     # 直したら、ビルドして写し直し、中の Loomo を起こし直す（-Fresh も可）
#   Stop-LoomoSandbox                       # 片付ける（中のものは全部消える）
#
# 渡したスクリプトはサンドボックスの中の pwsh で動く（ホストの変数は見えない）。変数は次の呼び出しへ残る。
# 中では LoomoUi.psm1 と sandbox/guest.ps1 の関数がそのまま使える。C:\out に書いたものはホストの Get-LoomoSandboxOut の場所に出る。

Set-StrictMode -Version Latest

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$root = Join-Path $env:LOCALAPPDATA 'Loomo\dev\sandbox'
$share = Join-Path $root 'share'
$out = Join-Path $root 'out'
$jobs = Join-Path $share 'jobs'
$clientNames = 'WindowsSandboxClient', 'WindowsSandboxRemoteSession', 'WindowsSandboxServer', 'WindowsSandbox'

if (-not ('LoomoSandbox.Window' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace LoomoSandbox
{
    public static class Window
    {
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        /// <summary>最小化されていたら、前面化せずに戻して一番後ろへ置く（最小化中は中の画面が止まり、入力が届かない）。</summary>
        public static void WakeBehind(IntPtr h)
        {
            if (!IsIconic(h)) return;
            ShowWindow(h, 4 /* SW_SHOWNOACTIVATE */);
            ToBack(h);
        }

        public static void ToBack(IntPtr h) { SetWindowPos(h, new IntPtr(1) /* HWND_BOTTOM */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }

        /// <summary>前面を奪っていたら、元の窓へ返す。</summary>
        public static void GiveBack(IntPtr h, IntPtr previous)
        {
            var current = GetForegroundWindow();
            if (current == h && previous != IntPtr.Zero && previous != h)
            {
                int pid; var thread = GetWindowThreadProcessId(current, out pid); var me = GetCurrentThreadId();
                AttachThreadInput(me, thread, true);
                SetForegroundWindow(previous);
                AttachThreadInput(me, thread, false);
            }
            ToBack(h);
        }
    }
}
'@
}

function Get-SandboxWindow {
    foreach ($p in @(Get-Process WindowsSandboxClient, WindowsSandboxRemoteSession -ErrorAction SilentlyContinue)) {
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { return $p.MainWindowHandle }
    }
    return [IntPtr]::Zero
}

function Get-SandboxProcess { @(Get-Process -Name $clientNames -ErrorAction SilentlyContinue) }

function Remove-WhenFree([string]$path, [int]$seconds = 20) {
    # サンドボックスは窓が閉じたあとも数秒、共有フォルダーを掴んでいる。
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (Test-Path $path) {
        try { Remove-Item $path -Recurse -Force -ErrorAction Stop }
        catch { if ($clock.Elapsed.TotalSeconds -gt $seconds) { throw }; Start-Sleep -Milliseconds 300 }
    }
}

function Get-LoomoSandboxOut { <# サンドボックスの C:\out に当たるホストのフォルダー。 #> $out }

function Build-Loomo {
    $env:MSBUILDDISABLENODEREUSE = '1'
    dotnet build (Join-Path $repo 'src\Loomo.App\Loomo.App.csproj') -nologo -v:quiet | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗した（終了コード $LASTEXITCODE）。" }
}

function Copy-Folder([string]$from, [string]$to) {
    robocopy $from $to /MIR /MT:8 /COPY:DT /DCOPY:T /NFL /NDL /NJH /NJS /NP /R:2 /W:1 | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "$from を写せなかった（robocopy $LASTEXITCODE）。" }
    $global:LASTEXITCODE = 0
}

function Copy-ToShare {
    # リポジトリのフォルダーを直に共有すると、起きている間ホスト側でファイルを置き換えられない（編集・git・ビルドが失敗する）。写しだけを見せる。
    Copy-Folder (Join-Path $repo 'src\Loomo.App\bin\Debug') (Join-Path $share 'app')
    Copy-Folder $PSScriptRoot (Join-Path $share 'ui')
}

function Start-LoomoSandbox {
    param([switch]$NoBuild, [int]$MemoryMB = 4096, [int]$TimeoutSeconds = 240)
    if (Get-SandboxProcess) {
        if (Test-Path (Join-Path $share 'ready.txt')) { return 'サンドボックスは起きている。作り直した Loomo は Update-LoomoSandbox で写す。' }
        throw 'この道具が起こしたのではない Windows サンドボックスが動いている（同時に 1 つしか動かせない）。閉じてよいかを人に聞く。'
    }
    if (-not (Get-Command WindowsSandbox.exe -ErrorAction SilentlyContinue)) {
        throw 'Windows サンドボックスが入っていない。「Windows の機能の有効化または無効化」で「Windows サンドボックス」を入れて再起動する。'
    }
    if (-not $NoBuild) { Build-Loomo }

    Remove-WhenFree $root
    $settings = Join-Path $share 'settings'
    New-Item -ItemType Directory -Force $jobs, $settings, $out | Out-Null
    # 見た目と道具の設定だけ普段使いから写す（Start-LoomoDev.ps1 と同じ範囲）。
    foreach ($item in 'settings.json', 'lsp-servers.json', 'formatters.json', 'themes') {
        $source = Join-Path $env:APPDATA "Loomo\$item"
        if (Test-Path $source) { Copy-Item $source $settings -Recurse -Force }
    }

    # 実行に要るものはホストのものを読み取り専用で見せる（中では何も入れない）。
    $webView = Get-ChildItem "${env:ProgramFiles(x86)}\Microsoft\EdgeWebView\Application" -Directory |
        Where-Object Name -match '^\d' | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    # Store 版の pwsh（WindowsApps の下）は共有しようとすると「アクセスが拒否されました」で起動ごと失敗するので、写しを渡す。
    $pwsh = Join-Path $env:LOCALAPPDATA "Loomo\dev\pwsh-$($PSVersionTable.PSVersion)"
    Copy-Folder $PSHOME $pwsh
    Copy-ToShare
    $maps = @(
        @{ from = $share; to = 'C:\host\share'; write = $true }
        @{ from = $out; to = 'C:\out'; write = $true }
        @{ from = $pwsh; to = 'C:\host\pwsh' }
        @{ from = $webView.FullName; to = 'C:\host\webview2' }
        @{ from = "$env:ProgramFiles\dotnet"; to = 'C:\Program Files\dotnet' }
        @{ from = "$env:ProgramFiles\Git"; to = 'C:\Program Files\Git' }
    )
    $folders = foreach ($m in $maps) {
        "    <MappedFolder><HostFolder>$([Security.SecurityElement]::Escape($m.from))</HostFolder><SandboxFolder>$($m.to)</SandboxFolder><ReadOnly>$(if ($m['write']) { 'false' } else { 'true' })</ReadOnly></MappedFolder>"
    }
    $config = Join-Path $root 'loomo.wsb'
    # クリップボードは切る：中でのコピーが、人のコピーしたものを上書きしてしまう。
    @"
<Configuration>
  <VGpu>Disable</VGpu>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <PrinterRedirection>Disable</PrinterRedirection>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MemoryInMB>$MemoryMB</MemoryInMB>
  <MappedFolders>
$($folders -join "`n")
  </MappedFolders>
  <LogonCommand><Command>C:\host\pwsh\pwsh.exe -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\host\share\ui\sandbox\agent.ps1</Command></LogonCommand>
</Configuration>
"@ | Set-Content $config -Encoding utf8NoBOM

    $previous = [LoomoSandbox.Window]::GetForegroundWindow()
    Start-Process WindowsSandbox.exe -ArgumentList "`"$config`""
    $seen = [IntPtr]::Zero
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path (Join-Path $share 'ready.txt'))) {
        if (Test-Path (Join-Path $share 'failed.txt')) { throw "中の準備に失敗した。`n$(Get-Content (Join-Path $share 'failed.txt') -Raw)" }
        if ($clock.Elapsed.TotalSeconds -gt 15 -and -not (Get-SandboxProcess)) { throw 'サンドボックスが準備の途中で閉じた。' }
        if ($clock.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "$TimeoutSeconds 秒たってもサンドボックスの準備ができない。" }
        # 窓は起動の途中で作り直される。出たらすぐ後ろへ回し、奪った前面を返す（人が打っている字を吸わないように）。
        $window = Get-SandboxWindow
        if ($window -ne $seen -or $window -eq [LoomoSandbox.Window]::GetForegroundWindow()) {
            if ($window -ne [IntPtr]::Zero) { [LoomoSandbox.Window]::GiveBack($window, $previous) }
            $seen = $window
        }
        Start-Sleep -Milliseconds 100
    }
    "サンドボックスの準備ができた（$([int]$clock.Elapsed.TotalSeconds) 秒）。撮ったものは $out に出る。"
}

function Invoke-LoomoSandbox {
    param([Parameter(Mandatory, Position = 0)][scriptblock]$Script, [int]$TimeoutSeconds = 90)
    if (-not (Get-SandboxProcess)) { throw 'サンドボックスが起きていない。Start-LoomoSandbox で起こす。' }
    $window = Get-SandboxWindow
    if ($window -ne [IntPtr]::Zero) { [LoomoSandbox.Window]::WakeBehind($window) }
    $id = '{0:yyyyMMddHHmmssfff}-{1}' -f [DateTime]::UtcNow, [Guid]::NewGuid().ToString('N').Substring(0, 6)
    $temp = Join-Path $jobs "$id.tmp"
    @{ id = $id; script = $Script.ToString(); timeoutSeconds = $TimeoutSeconds } | ConvertTo-Json | Set-Content $temp -Encoding utf8NoBOM
    Move-Item $temp (Join-Path $jobs "$id.job.json")
    $result = Join-Path $jobs "$id.result.json"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path $result)) {
        if ($clock.Elapsed.TotalSeconds -gt $TimeoutSeconds + 30) { throw 'サンドボックスから返事がない。' }
        if (-not (Get-SandboxProcess)) { throw 'サンドボックスが途中で閉じた。' }
        Start-Sleep -Milliseconds 100
    }
    # 中からの書き込みは共有フォルダー越しに届くので、名前が見えた直後はまだ掴まれていて読めないことがある。
    $answer = $null
    foreach ($try in 1..50) {
        try { $answer = [System.IO.File]::ReadAllText($result) | ConvertFrom-Json; if ($answer) { break } }
        catch { if ($try -eq 50) { throw } }
        Start-Sleep -Milliseconds 100
    }
    Remove-Item $result
    if ($answer.output) { $answer.output }
    if ($answer.error) { throw "サンドボックスの中で失敗した: $($answer.error)" }
}

function Update-LoomoSandbox {
    <# ビルドして写し直し、中の Loomo を起こし直す。-Fresh で設定と見本の部屋も最初の状態へ。 #>
    param([switch]$NoBuild, [switch]$Fresh)
    if (-not (Get-SandboxProcess)) { throw 'サンドボックスが起きていない。Start-LoomoSandbox で起こす。' }
    if (-not $NoBuild) { Build-Loomo }
    Copy-ToShare
    if ($Fresh) { Invoke-LoomoSandbox { . C:\host\share\ui\sandbox\guest.ps1; Start-LoomoApp -Update -Fresh } }
    else { Invoke-LoomoSandbox { . C:\host\share\ui\sandbox\guest.ps1; Start-LoomoApp -Update } }
}

function Stop-LoomoSandbox {
    <# この道具が起こしたサンドボックスだけを片付ける。撮ったもの（C:\out）はホストに残る。 #>
    if (-not (Get-SandboxProcess)) { return 'サンドボックスは起きていない。' }
    # 起こした証拠は wsb のパス。人が自分で開いたサンドボックスは閉じない。
    $config = Join-Path $root 'loomo.wsb'
    $mine = Get-CimInstance Win32_Process -Filter "Name LIKE 'WindowsSandbox%'" | Where-Object { $_.CommandLine -and $_.CommandLine.Contains($config, [StringComparison]::OrdinalIgnoreCase) }
    if (-not $mine) { throw 'この道具が起こしたサンドボックスではないので閉じない。' }
    Get-SandboxProcess | Stop-Process -Force
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-SandboxProcess) -and $clock.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 200 }
    Remove-WhenFree $share
    'サンドボックスを片付けた。'
}

Export-ModuleMember -Function Start-LoomoSandbox, Update-LoomoSandbox, Stop-LoomoSandbox, Invoke-LoomoSandbox, Get-LoomoSandboxOut
