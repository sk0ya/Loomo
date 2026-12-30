# 箱の試作をサンドボックスの中で確かめる関数（ホストの Test-RoomBox.ps1 が読み込ませる）。
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
if (-not ('BoxTest.N' -as [type])) {
    Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text; using System.Collections.Generic;
namespace BoxTest { public static class N {
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint c);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  public static void To(int x, int y) { SetCursorPos(x, y); mouse_event(1, 0, 0, 0, IntPtr.Zero); }
  public static void Down() { mouse_event(2, 0, 0, 0, IntPtr.Zero); }
  public static void Up() { mouse_event(4, 0, 0, 0, IntPtr.Zero); }
  public static string Title(IntPtr h) { var s = new StringBuilder(200); GetWindowText(h, s, 200); return s.ToString(); }
  public static string Front() { return Title(GetForegroundWindow()); }
  public static string Order() { var l = new List<string>(); for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, 2)) if (IsWindowVisible(h)) { var t = Title(h); if (t != "" && t != "Program Manager") l.Add(t); } return string.Join(" > ", l); }
} }
'@
}
$BoxLog = 'C:\out\box.jsonl'

function Start-Box([string[]]$BoxArgs, [int]$ReadySeconds = 12) {
    Stop-Box
    Remove-Item $BoxLog -ErrorAction SilentlyContinue
    Start-Process C:\Loomo\box\RoomBox.exe -ArgumentList (@('--log', $BoxLog) + $BoxArgs)
    Wait-Log '"ready"' $ReadySeconds
    Start-Sleep -Milliseconds 700
}
function Stop-Box { $p = @(Get-Process RoomBox -ErrorAction SilentlyContinue); foreach ($x in $p) { try { $x.Kill() } catch { } }; foreach ($x in $p) { [void]$x.WaitForExit(5000) }; Start-Sleep -Milliseconds 300 }
function Read-Log { if (Test-Path $BoxLog) { $s = [IO.File]::Open($BoxLog, 'Open', 'Read', 'ReadWrite'); $r = [IO.StreamReader]::new($s); $r.ReadToEnd(); $r.Dispose() } }
function Wait-Log([string]$text, [int]$seconds) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (-not ("$(Read-Log)".Contains($text))) { if ($clock.Elapsed.TotalSeconds -gt $seconds) { throw "$text が $seconds 秒たっても出ない。`n$(Read-Log)" }; Start-Sleep -Milliseconds 100 }
}
function Find-Any([string]$Name) {
    $c = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $Name)
    $root = [Windows.Automation.AutomationElement]::RootElement
    foreach ($top in $root.FindAll('Children', [Windows.Automation.Condition]::TrueCondition)) {
        if ($top.Current.Name -eq $Name) { return $top }
        if ($top.Current.ProcessId -in $script:SkipPids) { continue }
        $hit = $top.FindFirst('Descendants', $c); if ($hit) { return $hit }
    }
    throw "'$Name' が見つからない"
}
# 座標を先に覚えておく（固まった部屋があると UIA の探索ごと待たされるため）。
$At = @{}
function Get-At([string]$Name) { if (-not $At[$Name]) { $r = (Find-Any $Name).Current.BoundingRectangle; $At[$Name] = @([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) }; , $At[$Name] }
function Press($Name) { $p = Get-At $Name; [BoxTest.N]::To($p[0], $p[1]); Start-Sleep -Milliseconds 60; [BoxTest.N]::Down(); Start-Sleep -Milliseconds 40; [BoxTest.N]::Up(); Start-Sleep -Milliseconds 350 }
function PressAt($x, $y) { [BoxTest.N]::To($x, $y); Start-Sleep -Milliseconds 60; [BoxTest.N]::Down(); Start-Sleep -Milliseconds 40; [BoxTest.N]::Up(); Start-Sleep -Milliseconds 350 }
function Drag($x, $y, $dx, $dy, [int]$Steps = 60, [string]$Shot) {
    # 行って戻る。1 歩 10ms ほど。Shot を渡すと途中で画面を撮る。
    [BoxTest.N]::To($x, $y); Start-Sleep -Milliseconds 100; [BoxTest.N]::Down(); Start-Sleep -Milliseconds 100
    for ($i = 1; $i -le $Steps * 2; $i++) {
        $k = if ($i -le $Steps) { $i / $Steps } else { 2 - $i / $Steps }
        [BoxTest.N]::To([int]($x + $dx * $k), [int]($y + $dy * $k)); Start-Sleep -Milliseconds 10
        if ($Shot -and $i -eq [int]($Steps * 0.7)) { Save-ScreenShot $Shot }
    }
    [BoxTest.N]::Up(); Start-Sleep -Milliseconds 400
}
function State([string]$label) { "[$label] 前面=$([BoxTest.N]::Front()) / 重なり=$([BoxTest.N]::Order())" }
if (-not ('BoxTest.S' -as [type])) {
    Add-Type 'using System; using System.Runtime.InteropServices; namespace BoxTest { public static class S { [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint a, uint p, ref int v, uint f); [DllImport("user32.dll", EntryPoint="SystemParametersInfoW")] public static extern bool Set(uint a, uint p, IntPtr v, uint f); } }'
}
# リモート画面では「ドラッグ中に窓の中身を表示する」が切れていて、箱が離すまで動かない。人の画面と同じにする。
function Enable-FullDrag { $v = 0; [void][BoxTest.S]::SystemParametersInfo(0x26, 0, [ref]$v, 0); [void][BoxTest.S]::Set(0x25, 1, [IntPtr]::Zero, 2); $w = 0; [void][BoxTest.S]::SystemParametersInfo(0x26, 0, [ref]$w, 0); "中身を表示してドラッグ: $v → $w" }
Add-Type -Namespace BoxTest -Name W -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int c);' -ErrorAction SilentlyContinue
$ErrorActionPreference = 'Continue'
function Interesting([string]$pattern = 'follow|stalled|resumed|hang|awake|before|closed|exited') { (Read-Log) -split "`n" | Where-Object { $_ -match $pattern } }
# 左の部屋 A を固め、その間に右の B へ字を打って箱を動かす。hang の記録が無ければ試験になっていない。
function Test-Hang([string]$Fit) {
    "==== 固まり: $Fit"; $At.Clear()
    Start-Box '--fit', $Fit, '--room', 'A', '--room', 'B'
    Press '2つ並べる'
    PressAt 700 130; [LoomoUi.Native]::Text('before'); Start-Sleep -Milliseconds 300
    PressAt 94 173; Start-Sleep -Milliseconds 300
    PressAt 700 130; [LoomoUi.Native]::Text('XYZ'); Start-Sleep -Milliseconds 300
    Drag 600 38 300 90 -Shot "C:\out\hang-$Fit.png"; Start-Sleep -Seconds 6
    Interesting
}
function Test-Life {
    '==== 出入り'; $At.Clear()
    Start-Box '--room', 'A', '--room', 'B'; Press '2つ並べる'
    Drag 600 38 300 90 -Shot C:\out\move.png; Drag 978 617 200 80 -Shot C:\out\size.png
    Press '最小化'; State '最小化'
    $box = Get-Process RoomBox | Where-Object MainWindowTitle -eq '箱'
    [void][BoxTest.W]::ShowWindow($box.MainWindowHandle, 9); Start-Sleep -Milliseconds 800; State '戻した'
    Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -match 'RoomBox.*--dummy A' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
    Start-Sleep -Milliseconds 800; State 'Aを落とした'; Save-ScreenShot C:\out\dead.png
    PressAt 260 330; Start-Sleep -Seconds 2; State '開き直した'; Save-ScreenShot C:\out\reopen.png
    Press '閉じる'; Start-Sleep -Milliseconds 1500; "残ったプロセス: $(@(Get-Process RoomBox -ErrorAction SilentlyContinue).Count)"
    Interesting 'follow|stalled|closed|exited'
}
# 本物の Loomo を 2 つ、無改造のまま箱へ入れる。
function Test-Loomo {
    '==== 本物の Loomo'; $At.Clear(); Stop-LoomoApp -Force
    New-SampleRoom; Reset-LoomoData
    if (-not (Test-Path C:\Loomo\room2)) { Copy-Item C:\Loomo\room C:\Loomo\room2 -Recurse }
    $env:LOOMO_DATA_DIR = $LoomoData; $env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER = 'C:\host\webview2'
    $exe = "$LoomoAppDir\sk0ya.Loomo.App.exe"
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Box -ReadySeconds 40 -BoxArgs '--room', "`"room|$exe|--workspace C:\Loomo\room`"", '--room', "`"room2|$exe|--workspace C:\Loomo\room2`""
    "2 つ揃うまで $([math]::Round($clock.Elapsed.TotalSeconds, 1)) 秒"; Start-Sleep -Seconds 3
    PressAt 816 38; Drag 978 617 480 100 -Steps 1; Save-ScreenShot C:\out\l1.png; State '並べた'
    Drag 600 38 300 90 -Shot C:\out\l2.png; Drag 978 617 300 80 -Shot C:\out\l3.png
    PressAt 38 38; State 'room へ'; [LoomoUi.Native]::Chord([uint16[]]@(0x11, 0x10), 0x50); Start-Sleep 1; Save-ScreenShot C:\out\l4.png
    [LoomoUi.Native]::Chord([uint16[]]@(), 0x1B); Start-Sleep -Milliseconds 300
    Get-Process 'sk0ya.Loomo.App', RoomBox | ForEach-Object { "$($_.ProcessName) $($_.Id) 専有 $([int]($_.PrivateMemorySize64 / 1MB))MB / 使用 $([int]($_.WorkingSet64 / 1MB))MB" }
    PressAt 950 38; Start-Sleep -Seconds 4
    "残った Loomo: $(@(Get-Process 'sk0ya.Loomo.App' -ErrorAction SilentlyContinue).Count) 箱: $(@(Get-Process RoomBox -ErrorAction SilentlyContinue).Count)"
    "一覧に残った部屋: $(((Get-Content $LoomoData\workspaces.json -Raw | ConvertFrom-Json).workspaces.rootPath) -join ', ')"
    Interesting 'follow|stalled|exited'
    Get-LoomoLog -Tail 6
}
