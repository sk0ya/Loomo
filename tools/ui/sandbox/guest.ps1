# Windows サンドボックスの中で使う関数。agent.ps1 が読み込み、Invoke-LoomoSandbox に渡したスクリプトからそのまま呼べる。
#
#   Start-LoomoApp            # Loomo を起こして窓が出るまで待つ（データは C:\Loomo\data。閉じて起こし直しても残る）
#   Start-LoomoApp -Update    # 共有フォルダーの版を写し直してから起こす（ホストの Update-LoomoSandbox が使う）
#   Start-LoomoApp -Fresh     # 設定と部屋を最初の状態に戻してから起こす
#   Stop-LoomoApp             # 閉じる（-Force で落とす）
#   Save-ScreenShot C:\out\x.png   # 画面全体を撮る（右クリックメニュー・ポップアップ・ツールチップは窓が別なので、これで撮る）
#   Get-LoomoLog              # 例外の記録など、データフォルダーに出たログの末尾

$LoomoAppDir = 'C:\Loomo\app'
$LoomoData = 'C:\Loomo\data'
$LoomoRoom = 'C:\Loomo\room'

function Initialize-Guest {
    $env:PATH = "C:\host\pwsh;C:\Program Files\dotnet;C:\Program Files\Git\cmd;$env:PATH"
    [Environment]::SetEnvironmentVariable('PATH', "C:\host\pwsh;C:\Program Files\dotnet;C:\Program Files\Git\cmd;" +
        [Environment]::GetEnvironmentVariable('PATH', 'User'), 'User')
    git config --global user.name sandbox
    git config --global user.email sandbox@example.invalid
    git config --global safe.directory '*'
    git config --global core.autocrlf false
    Import-Module C:\host\share\ui\LoomoUi.psm1 -Force -Global
    New-SampleRoom
    Update-LoomoApp
}

function New-SampleRoom {
    # 触ってよい見本のリポジトリ。履歴・未コミットの変更・Markdown・長い名前をひととおり持つ。
    if (Test-Path $LoomoRoom) { Remove-Item $LoomoRoom -Recurse -Force }
    New-Item -ItemType Directory -Force "$LoomoRoom\src", "$LoomoRoom\docs" | Out-Null
    $write = { param($path, $text) [IO.File]::WriteAllText((Join-Path $LoomoRoom $path), $text) }
    & $write 'README.md' "# 見本の部屋`n`n実機確認で触ってよいリポジトリ。`n`n- [手引き](docs/guide.md)`n- [プログラム](src/Program.cs)`n"
    & $write 'docs\guide.md' ("# 手引き`n`n" + ((1..80 | ForEach-Object { "## 節 $_`n`n本文 $_。日本語と English が混ざる段落。`n" }) -join "`n"))
    & $write 'src\Program.cs' "using System;`n`nclass Program`n{`n    static void Main()`n    {`n        Console.WriteLine(`"hello`");`n    }`n}`n"
    & $write 'src\とても長い名前のファイルは一覧でどう見えるかを確かめるためのもの.txt' "長い名前`n"
    & $write 'src\data.json' "{`n  `"name`": `"sample`",`n  `"items`": [1, 2, 3]`n}`n"
    git -C $LoomoRoom init -q -b main
    git -C $LoomoRoom add -A
    git -C $LoomoRoom commit -q -m '最初のコミット'
    & $write 'src\Program.cs' "using System;`n`nclass Program`n{`n    static void Main(string[] args)`n    {`n        Console.WriteLine(`$`"hello {args.Length}`");`n    }`n}`n"
    git -C $LoomoRoom commit -q -a -m '引数の数を出す'
    [IO.File]::AppendAllText("$LoomoRoom\README.md", "`n未コミットの 1 行。`n")
    if ($LASTEXITCODE -ne 0) { throw '見本のリポジトリを作れなかった。' }
}

function Reset-LoomoData {
    if (Test-Path $LoomoData) { Remove-Item $LoomoData -Recurse -Force }
    New-Item -ItemType Directory -Force $LoomoData | Out-Null
    Copy-Item C:\host\share\settings\* $LoomoData -Recurse -Force
    $id = '10000000-0000-4000-8000-000000000001'
    @{ version = 2; activeWorkspaceId = $id
       workspaces = @(@{ id = $id; rootPath = $LoomoRoom; name = 'room'; lastUsedUtc = [DateTime]::UtcNow.ToString('o'); pinned = $false; additionalFolders = @() }) } |
        ConvertTo-Json -Depth 5 | Set-Content "$LoomoData\workspaces.json"
    # 既定の大きさ（1280x800）はサンドボックスの画面からはみ出すので、作業領域に合わせる。
    Add-Type -AssemblyName System.Windows.Forms
    $area = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    @{ left = $area.Left; top = $area.Top; right = $area.Right; bottom = $area.Bottom; shape = 'Normal' } |
        ConvertTo-Json | Set-Content "$LoomoData\window.json"
}

function Update-LoomoApp {
    # 共有フォルダーから直に起こすと、ホストが次の版を写せなくなる。
    robocopy C:\host\share\app $LoomoAppDir /MIR /MT:8 /NFL /NDL /NJH /NJS /NP /R:2 /W:1 | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Loomo を写せなかった（robocopy $LASTEXITCODE）。" }
    $global:LASTEXITCODE = 0
}

function Stop-LoomoApp {
    param([switch]$Force)
    # 窓を持つのは部屋（Room）。閉じれば入口（App）も終わる。
    foreach ($p in @(Get-Process 'sk0ya.Loomo.Room', 'sk0ya.Loomo.App' -ErrorAction SilentlyContinue)) {
        if (-not $Force) { [void]$p.CloseMainWindow() }
        if ($Force -or -not $p.WaitForExit(10000)) { $p.Kill($true); [void]$p.WaitForExit(5000) }
    }
}

function Start-LoomoApp {
    param([switch]$Update, [switch]$Fresh, [int]$TimeoutSeconds = 60)
    Stop-LoomoApp
    if ($Update) {
        Get-Process 'sk0ya.Loomo.*' -ErrorAction SilentlyContinue | Stop-Process -Force   # 常駐の端末ホストも古い版のまま残さない
        Start-Sleep -Milliseconds 500
        Update-LoomoApp
    }
    if ($Fresh) { New-SampleRoom }
    if ($Fresh -or -not (Test-Path $LoomoData)) { Reset-LoomoData }
    $env:LOOMO_DATA_DIR = $LoomoData
    $env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER = 'C:\host\webview2'   # サンドボックスに WebView2 の実行環境は入っていない
    $app = Start-Process "$LoomoAppDir\sk0ya.Loomo.App.exe" -WorkingDirectory $LoomoRoom -PassThru
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        if ($app.HasExited) { throw "Loomo が起動の途中で終わった（終了コード $($app.ExitCode)）。`n$(Get-LoomoLog)" }
        $window = @(Get-LoomoWindow | Where-Object { $_.Width -gt 400 }) | Select-Object -First 1
        if ($window) { break }
        if ($clock.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "$TimeoutSeconds 秒たっても窓が出ない。`n$(Get-LoomoLog)" }
        Start-Sleep -Milliseconds 250
    }
    Start-Sleep -Seconds 3   # 部屋の復元が落ち着くまで
    Get-LoomoWindow
}

function Save-ScreenShot {
    param([Parameter(Mandatory)][string]$Path)
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $size = [Windows.Forms.Screen]::PrimaryScreen.Bounds.Size
    $image = [Drawing.Bitmap]::new($size.Width, $size.Height)
    try {
        $g = [Drawing.Graphics]::FromImage($image)
        $g.CopyFromScreen(0, 0, 0, 0, $size); $g.Dispose()
        $image.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
    } finally { $image.Dispose() }
}

function Get-LoomoLog {
    param([int]$Tail = 40)
    Get-ChildItem $LoomoData -Filter '*.log' -ErrorAction SilentlyContinue | ForEach-Object {
        "--- $($_.Name)"; Get-Content $_.FullName -Tail $Tail
    } | Out-String
}
