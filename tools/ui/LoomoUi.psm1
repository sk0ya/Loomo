# 起動中の Loomo を「人と同じ入力」で動かして撮る道具（.claude/skills/ui-usability の「本体で確かめる」）。
#
# 実機確認はふつう Windows サンドボックスの中でする（LoomoSandbox.psm1 が中でこれを読み込む）。ホストで直に使うのは、中で見られないものだけ。
#
#   Import-Module ./tools/ui/LoomoUi.psm1 -Force
#   Get-LoomoWindow                                   # Loomo の窓の一覧（設定・別窓も）
#   Save-LoomoShot -Title '設定' -Path shot.png       # 窓を撮る（前面化しない・座標はこの画像の px）
#   Save-LoomoShot -Title '設定' -Path part.png -Crop 190,560,510,130   # 一部だけ撮る（X,Y,幅,高さ）
#   Save-LoomoCrop -Source shot.png -Path part.png -Crop 190,560,510,130 # 既にある PNG を切り出す（この PC に PIL は無い）
#   $w = Get-LoomoWindow -Title 'Loomo' | Select-Object -First 1         # 主窓の題名はタブに合わせて変わるので、
#   Invoke-LoomoClick -Window $w -X 58 -Y 73                            # 続けて操作するなら -Window（窓かハンドル）で指す
#   Find-LoomoElement -Title '設定' -Name '自分で作る…' # UIA で名前から探して窓内の座標を返す
#   Invoke-LoomoClick -Title '設定' -X 420 -Y 310      # 画像の px で実クリック（SendInput）
#   Invoke-LoomoClick -Title '設定' -Name '自分で作る…' # 名前で探してその中央を実クリック
#   Send-LoomoKeys -Title 'Loomo' -Keys 'Ctrl+Shift+P' # キーを送る（-Text で文字列）
#   Wait-LoomoIdle -Seconds 10 -TimeoutSeconds 100     # 人の手が止まるまで待つ（この道具が送った入力は数えない）
#
# 決まりごと（メモリの罠から）:
# - 合成イベント（RaiseEvent・UIA の Invoke）は実マウスの検証にならない。クリックは SendInput で撃つ。
# - 入力を送る前に前面の窓のプロセスが Loomo か照合し、違えば送らずに止める（他のアプリへの誤爆防止）。
# - 座標は物理 px。このモジュールは読み込み時にプロセスを Per-Monitor DPI にするので、撮った画像の px がそのまま使える。
# - WebView2（ブラウザ・プレビュー・面）の中は UIA で名前が取れないことが多い。画像から座標を読む。
# - 素の ItemsControl の行は UIA に出ない。座標で押す。
# - 人が PC を使っている最中は、入力を送る前に Wait-LoomoIdle で手が止まるのを待つ（作業中の窓を奪う）。撮るだけなら前面化しない。

Set-StrictMode -Version Latest

if (-not ('LoomoUi.Native' -as [type])) {
    Add-Type -ReferencedAssemblies System.Collections, System.Threading.Thread, System.Runtime.InteropServices, System.Runtime -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LoomoUi
{
    public sealed class WindowInfo
    {
        public IntPtr Handle;
        public int ProcessId;
        public string Title = "";
        public int Left, Top, Width, Height;
        public override string ToString() { return string.Format("{0} [{1}x{2} at {3},{4}] hwnd=0x{5:X}", Title, Width, Height, Left, Top, Handle.ToInt64()); }
    }

    public static class Native
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
        delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT r, int size);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize, dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

        // GetLastInputInfo は SendInput の入力も数える。送る前後の時刻を控え、最後の入力がこの道具のものなら、その前の人の入力から測る。
        // 呼び出しごとに別の pwsh になっても続きから測れるよう、控えは一時フォルダーのファイルに置く（「道具の時刻 人の時刻」）。
        static readonly string InputLog = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "loomo-ui-last-input.txt");

        static uint LastInputTick()
        {
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref info)) throw new InvalidOperationException("最後の入力の時刻が取れない（GetLastInputInfo）。");
            return info.dwTime;
        }

        static uint LastHumanTick()
        {
            var last = LastInputTick();
            try
            {
                var log = System.IO.File.ReadAllText(InputLog).Split(' ');
                if (uint.Parse(log[0]) == last) return uint.Parse(log[1]);
            }
            catch (Exception e) when (e is System.IO.IOException || e is FormatException || e is IndexOutOfRangeException) { }   // 控えが無ければ人の入力とみなす
            return last;
        }

        static void AsOwnInput(Action send)
        {
            var human = LastHumanTick();
            send();
            try { System.IO.File.WriteAllText(InputLog, LastInputTick() + " " + human); }
            catch (System.IO.IOException) { }   // 控え損ねたら人の入力と数えるだけ（長めに待つ側に倒れる）
        }

        /// <summary>人の最後の入力からの秒数（この道具が送った入力は数えない）。</summary>
        public static double HumanIdleSeconds() { return unchecked((uint)Environment.TickCount - LastHumanTick()) / 1000.0; }

        static void MoveTo(int x, int y) { AsOwnInput(() => SetCursorPos(x, y)); }

        public static void MakeDpiAware() { SetProcessDpiAwarenessContext(new IntPtr(-4)); }

        public static List<WindowInfo> Windows(int[] pids)
        {
            var set = new HashSet<int>(pids);
            var list = new List<WindowInfo>();
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h)) return true;
                int pid; GetWindowThreadProcessId(h, out pid);
                if (!set.Contains(pid)) return true;
                var sb = new StringBuilder(512); GetWindowText(h, sb, 512);
                var r = Bounds(h);
                if (r.R - r.L < 50 || r.B - r.T < 50) return true;
                list.Add(new WindowInfo { Handle = h, ProcessId = pid, Title = sb.ToString(), Left = r.L, Top = r.T, Width = r.R - r.L, Height = r.B - r.T });
                return true;
            }, IntPtr.Zero);
            return list;
        }

        // 影を含まない見た目どおりの枠（DWM）。取れなければ GetWindowRect。
        static RECT Bounds(IntPtr h)
        {
            RECT r;
            if (DwmGetWindowAttribute(h, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out r, Marshal.SizeOf(typeof(RECT))) != 0) GetWindowRect(h, out r);
            return r;
        }

        // [影込みの GetWindowRect の L,T,R,B, 見た目の枠（DWM）の L,T,R,B]。撮るのは PowerShell 側（System.Drawing は Add-Type から参照しにくい）。
        public static int[] Rects(IntPtr h)
        {
            RECT wr; GetWindowRect(h, out wr);
            var b = Bounds(h);
            return new[] { wr.L, wr.T, wr.R, wr.B, b.L, b.T, b.R, b.B };
        }

        public static bool PrintTo(IntPtr h, IntPtr hdc) { return PrintWindow(h, hdc, 2 /* PW_RENDERFULLCONTENT：WebView2 も写る */); }

        /// <summary>同じ Loomo のプロセスか（箱と、その中の部屋。同じフォルダーの exe で見る）。</summary>
        static bool SameLoomo(int a, int b)
        {
            var x = ExeOf(a);
            return a == b || x.Contains("\\sk0ya.Loomo.") && System.IO.Path.GetDirectoryName(x) == System.IO.Path.GetDirectoryName(ExeOf(b));
        }

        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        static string ExeOf(int pid)
        {
            var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            if (process == IntPtr.Zero) return "";
            var name = new StringBuilder(1024);
            var size = name.Capacity;
            var ok = QueryFullProcessImageName(process, 0, name, ref size);
            CloseHandle(process);
            return ok ? name.ToString() : "";
        }

        /// <summary>マウスで押す前：箱の帯は、前面が中の部屋のまま押すもの。同じ Loomo が前面なら動かさない。</summary>
        public static void ForegroundForMouse(IntPtr h, int pid)
        {
            int fgPid; GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (fgPid == pid || !SameLoomo(fgPid, pid)) Foreground(h, pid);
        }

        public static void Foreground(IntPtr h, int pid)
        {
            if (IsIconic(h)) ShowWindow(h, 9 /* SW_RESTORE */);
            // 裏のプロセスからの SetForegroundWindow は 1 回目で通らないことがある（2026-11-28 実測）。Windows は最後に入力を
            // 送ったプロセスにだけ前面化を許すので、やり直す前に動かないマウス移動を 1 つ送る（ALT を押す手は焦点を壊すので使わない）。
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var fg = GetForegroundWindow();
                int fgPid;
                var fgThread = GetWindowThreadProcessId(fg, out fgPid);
                if (attempt > 0 && SameLoomo(fgPid, pid)) break;   // 箱を前に出すと、箱はすぐ中の部屋へ渡す
                if (attempt > 0) Send(MouseInput(0x0001 /* MOVE 0,0 */));
                var me = GetCurrentThreadId();
                AttachThreadInput(me, fgThread, true);
                SetForegroundWindow(h);
                AttachThreadInput(me, fgThread, false);
                Thread.Sleep(150);
            }
            EnsureForeground(pid);
        }

        public static void EnsureForeground(int pid)
        {
            int fgPid; GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (!SameLoomo(fgPid, pid))
                throw new InvalidOperationException("前面の窓が Loomo ではない（pid " + fgPid + "）。誤爆を避けるため入力を送らない。");
        }

        public static void Click(int x, int y, bool right, bool dbl)
        {
            MoveTo(x, y);
            Thread.Sleep(60);
            uint down = right ? 0x0008u : 0x0002u, up = right ? 0x0010u : 0x0004u;
            for (var i = 0; i < (dbl ? 2 : 1); i++)
            {
                Send(MouseInput(down)); Thread.Sleep(30); Send(MouseInput(up)); Thread.Sleep(60);
            }
        }

        public static void Move(int x, int y) { MoveTo(x, y); }

        /// <summary>押したまま動かして離す（OLE のドラッグ＆ドロップも通るよう、刻んで動かし、離す前に待つ）。</summary>
        public static void Drag(int x1, int y1, int x2, int y2, bool shift)
        {
            MoveTo(x1, y1);
            Thread.Sleep(80);
            Send(MouseInput(0x0002));
            Thread.Sleep(80);
            const int steps = 24;
            for (var i = 1; i <= steps; i++)
            {
                MoveTo(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps);
                Send(MouseInput(0x0001));
                Thread.Sleep(20);
            }
            if (shift) { Send(Key(0x10, 0, 0)); Thread.Sleep(60); Send(MouseInput(0x0001)); }
            Thread.Sleep(300);
            Send(MouseInput(0x0004));
            if (shift) Send(Key(0x10, 0, 2));
            Thread.Sleep(120);
        }

        static INPUT MouseInput(uint flags) { var i = new INPUT { type = 0 }; i.u.mi.dwFlags = flags; return i; }
        static INPUT Key(ushort vk, ushort scan, uint flags) { var i = new INPUT { type = 1 }; i.u.ki.wVk = vk; i.u.ki.wScan = scan; i.u.ki.dwFlags = flags; return i; }
        static void Send(params INPUT[] inputs) { AsOwnInput(() => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)))); }

        public static void Chord(ushort[] modifiers, ushort vk)
        {
            foreach (var m in modifiers) Send(Key(m, 0, 0));
            Send(Key(vk, 0, 0)); Send(Key(vk, 0, 2));
            for (var i = modifiers.Length - 1; i >= 0; i--) Send(Key(modifiers[i], 0, 2));
            Thread.Sleep(60);
        }

        // WPF は Unicode 注入（VK_PACKET）の文字コードを仮想キーとしても読み、U+0070「p」は VK_F1（既定の Help ジェスチャ）になって
        // 文字ごと消える（ターミナルでも素の TextBox でも。2026-11-28 実測・他の ASCII と「ば」U+3070 等は届く）。
        // 「p」だけ本物の P キーで打つ。IME が開いていると変換に吸われるので、その 1 打のあいだ閉じて戻す。
        public static void Text(string s)
        {
            foreach (var ch in s)
            {
                if (ch == 'p') TypeRealP();
                else Send(Key(0, ch, 4 /* UNICODE */), Key(0, ch, 4 | 2));
                Thread.Sleep(10);
            }
        }

        [DllImport("imm32.dll")] static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);
        [StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);

        static void TypeRealP()
        {
            const uint WM_IME_CONTROL = 0x283;
            var fg = GetForegroundWindow();
            int dummy;
            var info = new GUITHREADINFO { cbSize = Marshal.SizeOf(typeof(GUITHREADINFO)) };
            var target = GetGUIThreadInfo(GetWindowThreadProcessId(fg, out dummy), ref info) && info.hwndFocus != IntPtr.Zero ? info.hwndFocus : fg;
            var ime = ImmGetDefaultIMEWnd(target);
            var wasOpen = ime != IntPtr.Zero && SendMessage(ime, WM_IME_CONTROL, new IntPtr(5) /* IMC_GETOPENSTATUS */, IntPtr.Zero) != IntPtr.Zero;
            if (wasOpen) { SendMessage(ime, WM_IME_CONTROL, new IntPtr(6) /* IMC_SETOPENSTATUS */, IntPtr.Zero); Thread.Sleep(30); }
            var caps = (GetKeyState(0x14 /* VK_CAPITAL */) & 1) != 0;
            Chord(caps ? new ushort[] { 0x10 } : new ushort[0], 0x50 /* 'P' */);
            if (wasOpen) { Thread.Sleep(30); SendMessage(ime, WM_IME_CONTROL, new IntPtr(6), new IntPtr(1)); }
        }
    }
}
'@
}
[LoomoUi.Native]::MakeDpiAware()

function Get-LoomoWindow {
    <# Loomo（sk0ya.Loomo.App）の見えている窓。-Title は部分一致（既定は全部）。 #>
    param([string]$Title)
    $pids = @(Get-Process -Name 'sk0ya.Loomo.Room', 'sk0ya.Loomo.App' -ErrorAction SilentlyContinue | ForEach-Object Id)
    # 安定版と開発版が両方動いていると窓の題名が同じ（「Loomo」）になる。$env:LOOMO_UI_PID でプロセスを絞れる。
    if ($env:LOOMO_UI_PID) { $pids = @($pids | Where-Object { $_ -eq [int]$env:LOOMO_UI_PID }) }
    if ($pids.Count -eq 0) { throw 'Loomo が起動していない（sk0ya.Loomo.App のプロセスが無い）。' }
    $all = [LoomoUi.Native]::Windows([int[]]$pids)
    if ($Title) { $all = @($all | Where-Object { $_.Title -like "*$Title*" }) }
    return $all
}

function Wait-LoomoIdle {
    <# 人の手（マウス・キー。Loomo の外も含む）が -Seconds 秒止まるまで待ち、止まっている秒数を返す。
       -TimeoutSeconds を過ぎたら例外で止める（後ろに書いた操作を撃たせない）。この道具が送った入力は数えない。 #>
    param([double]$Seconds = 10, [double]$TimeoutSeconds = 100)
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    while (($idle = [LoomoUi.Native]::HumanIdleSeconds()) -lt $Seconds) {
        if ($clock.Elapsed.TotalSeconds -ge $TimeoutSeconds) { throw "人の手が $Seconds 秒止まるのを $TimeoutSeconds 秒待ったが、まだ操作中。入力は送っていない。" }
        Start-Sleep -Milliseconds 250
    }
    return [math]::Round($idle, 1)
}

function Resolve-LoomoWindow([string]$Title, $Window) {
    # -Window は Get-LoomoWindow の返した窓かハンドル。題名が変わっても同じ窓を指す（位置と題名は今のものを取り直す）。
    if ($null -ne $Window) {
        $handle = if ($Window -is [LoomoUi.WindowInfo]) { $Window.Handle } else { [IntPtr]$Window }
        $same = @(Get-LoomoWindow | Where-Object { $_.Handle -eq $handle })
        if ($same.Count -eq 0) { throw "窓 $Window が見つからない（閉じたか隠れた）。Get-LoomoWindow で一覧を見る。" }
        return $same[0]
    }
    $w = @(Get-LoomoWindow -Title $Title)
    if ($w.Count -eq 0) { throw "窓 '$Title' が見つからない。題名はタブに合わせて変わるので、Get-LoomoWindow で一覧を見て -Window で指す。" }
    if ($w.Count -gt 1 -and $Title) {
        $exact = @($w | Where-Object Title -eq $Title)
        if ($exact.Count -eq 1) { return $exact[0] }
    }
    # 主窓（タイトル末尾が「Loomo」）を優先する
    $main = @($w | Where-Object { $_.Title -like '*Loomo' })
    if ($main.Count -ge 1 -and -not $Title) { return @($main | Sort-Object { -$_.Width * $_.Height })[0] }   # 箱（中の部屋より大きい）
    return $w[0]
}

function Get-CropRectangle([int[]]$Crop, [int]$Width, [int]$Height) {
    if ($Crop.Count -ne 4) { throw '-Crop は X,Y,幅,高さ の 4 つで指定する。' }
    $rect = [System.Drawing.Rectangle]::new($Crop[0], $Crop[1], $Crop[2], $Crop[3])
    $rect.Intersect([System.Drawing.Rectangle]::new(0, 0, $Width, $Height))   # はみ出しは画像の端で切る
    if ($rect.Width -le 0 -or $rect.Height -le 0) { throw "切り出し範囲 $($Crop -join ',') が画像（${Width}x${Height}）の外。" }
    return $rect
}

function Save-LoomoCrop {
    <# 既にある画像の一部（-Crop X,Y,幅,高さ）を PNG に切り出す。-Path は -Source と同じでもよい。 #>
    param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][int[]]$Crop)
    Add-Type -AssemblyName System.Drawing
    $full = [System.IO.Path]::GetFullPath($Path)
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($full)) | Out-Null
    # ファイルから直に開くと閉じるまで掴まれ、同じ名前へ書けない。
    $stream = [System.IO.MemoryStream]::new([System.IO.File]::ReadAllBytes([System.IO.Path]::GetFullPath($Source)))
    $bmp = $null
    try {
        $bmp = [System.Drawing.Bitmap]::new($stream)
        $rect = Get-CropRectangle $Crop $bmp.Width $bmp.Height
        $cut = $bmp.Clone($rect, $bmp.PixelFormat)
        try { $cut.Save($full, [System.Drawing.Imaging.ImageFormat]::Png) } finally { $cut.Dispose() }
    } finally { if ($bmp) { $bmp.Dispose() }; $stream.Dispose() }
    [pscustomobject]@{ Path = $full; Width = $rect.Width; Height = $rect.Height }
}

function Save-LoomoShot {
    <# 窓を PNG に撮る。前面化しない（人の作業を邪魔しない）。画像の px がクリック座標になる。
       -Crop X,Y,幅,高さ で一部だけ撮る（そのときのクリック座標は、画像の px に X,Y を足したもの）。 #>
    param([string]$Title, [Parameter(Mandatory)][string]$Path, [int[]]$Crop, $Window)
    $w = Resolve-LoomoWindow $Title $Window
    $full = [System.IO.Path]::GetFullPath($Path)
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($full)) | Out-Null
    Add-Type -AssemblyName System.Drawing
    $r = [LoomoUi.Native]::Rects($w.Handle)
    $full_bmp = [System.Drawing.Bitmap]::new($r[2] - $r[0], $r[3] - $r[1])
    try {
        $g = [System.Drawing.Graphics]::FromImage($full_bmp)
        $hdc = $g.GetHdc()
        [void][LoomoUi.Native]::PrintTo($w.Handle, $hdc)
        $g.ReleaseHdc($hdc); $g.Dispose()
        # GetWindowRect は見えない影の分だけ広いので、見た目の枠に切り詰める（クリック座標と原点を揃える）。
        $area = [System.Drawing.Rectangle]::new($r[4] - $r[0], $r[5] - $r[1], $r[6] - $r[4], $r[7] - $r[5])
        if ($Crop) {
            $part = Get-CropRectangle $Crop $area.Width $area.Height
            $part.Offset($area.X, $area.Y)
            $area = $part
        }
        $cut = $full_bmp.Clone($area, $full_bmp.PixelFormat)
        $cut.Save($full, [System.Drawing.Imaging.ImageFormat]::Png); $cut.Dispose()
    } finally { $full_bmp.Dispose() }
    [pscustomobject]@{ Path = $full; Window = $w.Title; Width = $area.Width; Height = $area.Height }
}

function Find-LoomoElement {
    <# UIA で名前（部分一致）から要素を探し、窓内の座標（画像の px）を返す。WebView2 の中や素の ItemsControl の行は出ない。 #>
    param([string]$Title, [Parameter(Mandatory)][string]$Name, [int]$Max = 20, $Window)
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $w = Resolve-LoomoWindow $Title $Window
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($w.Handle)
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    $hits = foreach ($e in $all) {
        $n = $e.Current.Name
        if ($n -and $n -like "*$Name*") {
            $r = $e.Current.BoundingRectangle
            if ($r.IsEmpty) { continue }
            [pscustomobject]@{
                Name = $n; Type = $e.Current.ControlType.ProgrammaticName -replace '^ControlType\.', ''
                X = [int]($r.X - $w.Left); Y = [int]($r.Y - $w.Top); Width = [int]$r.Width; Height = [int]$r.Height
                CenterX = [int]($r.X - $w.Left + $r.Width / 2); CenterY = [int]($r.Y - $w.Top + $r.Height / 2)
            }
        }
    }
    @($hits | Select-Object -First $Max)
}

function Invoke-LoomoClick {
    <# 窓内の座標（Save-LoomoShot の画像の px）か、-Name（UIA の名前）の中央を実クリックする。 #>
    param([string]$Title, [int]$X = -1, [int]$Y = -1, [string]$Name, [switch]$Right, [switch]$Double, $Window)
    $w = Resolve-LoomoWindow $Title $Window
    if ($Name) {
        $hit = @(Find-LoomoElement -Window $w -Name $Name -Max 2)
        if ($hit.Count -eq 0) { throw "'$Name' が UIA に見つからない（WebView2 の中・素の ItemsControl なら座標で）。" }
        if ($hit.Count -gt 1) { Write-Warning "'$Name' が複数ある。最初の $($hit[0].Type) を押す。" }
        $X = $hit[0].CenterX; $Y = $hit[0].CenterY
    }
    if ($X -lt 0 -or $Y -lt 0) { throw '-X/-Y か -Name を指定する。' }
    [LoomoUi.Native]::ForegroundForMouse($w.Handle, $w.ProcessId)
    [LoomoUi.Native]::Click($w.Left + $X, $w.Top + $Y, [bool]$Right, [bool]$Double)
}

function Move-LoomoPointer {
    <# ホバーだけ（ツールチップ・ホバー強調を見る）。前面化はしない。 #>
    param([string]$Title, [Parameter(Mandatory)][int]$X, [Parameter(Mandatory)][int]$Y, $Window)
    $w = Resolve-LoomoWindow $Title $Window
    [LoomoUi.Native]::Move($w.Left + $X, $w.Top + $Y)
}

function Invoke-LoomoDrag {
    <# 窓内の座標（Save-LoomoShot の画像の px）から別の座標へ、押したまま動かして離す。-Shift で離す前に Shift を押す。 #>
    param([string]$Title, [Parameter(Mandatory)][int]$FromX, [Parameter(Mandatory)][int]$FromY,
          [Parameter(Mandatory)][int]$ToX, [Parameter(Mandatory)][int]$ToY, [switch]$Shift, $Window)
    $w = Resolve-LoomoWindow $Title $Window
    [LoomoUi.Native]::ForegroundForMouse($w.Handle, $w.ProcessId)
    [LoomoUi.Native]::EnsureForeground($w.ProcessId)
    [LoomoUi.Native]::Drag($w.Left + $FromX, $w.Top + $FromY, $w.Left + $ToX, $w.Top + $ToY, [bool]$Shift)
}

function Send-LoomoKeys {
    <# -Keys 'Ctrl+Shift+P' / 'Esc' / 'Tab' のような組み合わせ、または -Text で文字列（IME を通さず Unicode で）を送る。 #>
    param([string]$Title, [string]$Keys, [string]$Text, $Window)
    $w = Resolve-LoomoWindow $Title $Window
    [LoomoUi.Native]::Foreground($w.Handle, $w.ProcessId)
    if ($Keys) {
        foreach ($chord in ($Keys -split '\s+')) {
            $parts = $chord -split '\+'
            $mods = [System.Collections.Generic.List[uint16]]::new()
            foreach ($m in $parts[0..($parts.Count - 2)]) {
                if ($parts.Count -lt 2) { break }
                switch ($m.ToLower()) { 'ctrl' { $mods.Add(0x11) } 'shift' { $mods.Add(0x10) } 'alt' { $mods.Add(0x12) } 'win' { $mods.Add(0x5B) } default { throw "知らない修飾キー: $m" } }
            }
            $k = $parts[-1] -replace '^\{(.+)\}$', '$1'   # SendKeys 風の {ESC} も受ける
            $vk = switch ($k.ToLower()) {
                { $_ -in 'esc', 'escape' } { 0x1B } 'enter' { 0x0D } 'tab' { 0x09 } 'space' { 0x20 } 'back' { 0x08 } 'delete' { 0x2E }
                'up' { 0x26 } 'down' { 0x28 } 'left' { 0x25 } 'right' { 0x27 } 'home' { 0x24 } 'end' { 0x23 }
                'pageup' { 0x21 } 'pagedown' { 0x22 } 'f6' { 0x75 } 'f2' { 0x71 } 'f5' { 0x74 } 'f12' { 0x7B }
                default {
                    if ($k.Length -eq 1) { [int][char]$k.ToUpper() }
                    elseif ($k -match '^[Ff](\d{1,2})$') { 0x6F + [int]$Matches[1] }
                    else { throw "知らないキー: $k" }
                }
            }
            [LoomoUi.Native]::EnsureForeground($w.ProcessId)
            [LoomoUi.Native]::Chord($mods.ToArray(), [uint16]$vk)
        }
    }
    if ($Text) {
        [LoomoUi.Native]::EnsureForeground($w.ProcessId)
        [LoomoUi.Native]::Text($Text)
    }
}

Export-ModuleMember -Function Get-LoomoWindow, Save-LoomoShot, Save-LoomoCrop, Find-LoomoElement, Invoke-LoomoClick, Invoke-LoomoDrag, Move-LoomoPointer, Send-LoomoKeys, Wait-LoomoIdle
