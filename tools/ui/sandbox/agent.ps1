# Windows サンドボックスの中で動く受け口。ホスト（LoomoSandbox.psm1）が共有フォルダーへ置いた仕事を順に実行し、結果を返す。
# 仕事は 1 つの実行空間で続けて動くので、変数（$w など）は次の仕事へ残る。

$ErrorActionPreference = 'Stop'
$jobs = 'C:\host\share\jobs'
$utf8 = [Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = $utf8

function Write-Atomic([string]$path, [string]$text) {
    [IO.File]::WriteAllText("$path.tmp", $text, $utf8)
    [IO.File]::Move("$path.tmp", $path, $true)
}

try {
    $state = [Management.Automation.Runspaces.InitialSessionState]::CreateDefault()
    $state.ExecutionPolicy = 'Bypass'
    $space = [Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace($state)
    $space.ApartmentState = 'STA'
    $space.ThreadOptions = 'ReuseThread'
    $space.Open()

    $setup = [PowerShell]::Create(); $setup.Runspace = $space
    [void]$setup.AddScript(". C:\host\share\ui\sandbox\guest.ps1; Initialize-Guest").Invoke()
    if ($setup.HadErrors) { throw ($setup.Streams.Error | Out-String) }
    $setup.Dispose()
    Write-Atomic 'C:\host\share\ready.txt' ([DateTime]::Now.ToString('o'))
}
catch {
    Write-Atomic 'C:\host\share\failed.txt' ($_ | Out-String)
    return
}

while ($true) {
    $job = Get-ChildItem $jobs -Filter '*.job.json' -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -First 1
    if (-not $job) { Start-Sleep -Milliseconds 100; continue }
    $request = [IO.File]::ReadAllText($job.FullName) | ConvertFrom-Json
    Remove-Item $job.FullName

    $clock = [Diagnostics.Stopwatch]::StartNew()
    $shell = [PowerShell]::Create(); $shell.Runspace = $space
    # 途中で落ちても、そこまでの出力は返す。
    $output = [Management.Automation.PSDataCollection[psobject]]::new()
    $none = [Management.Automation.PSDataCollection[psobject]]::new(); $none.Complete()
    [void]$shell.AddScript("`$ErrorActionPreference = 'Stop'`n" + $request.script)
    $errorText = ''
    try {
        $running = $shell.BeginInvoke($none, $output)
        if ($running.AsyncWaitHandle.WaitOne([int]$request.timeoutSeconds * 1000)) { $shell.EndInvoke($running) }
        else { $errorText = "$($request.timeoutSeconds) 秒で終わらなかったので止めた。"; $shell.Stop() }
    }
    catch { $errorText = ($_.Exception.InnerException ?? $_.Exception).Message }
    $errors = @($shell.Streams.Error | ForEach-Object { $_ | Out-String }) -join ''
    $text = (@($shell.Streams.Information | ForEach-Object { "$_" }) + @($shell.Streams.Warning | ForEach-Object { "警告: $_" }) -join "`n")
    $text = (@($text, ($output | Out-String -Width 200).Trim()) | Where-Object { $_ }) -join "`n"
    $shell.Dispose()
    Write-Atomic (Join-Path $jobs "$($request.id).result.json") (@{
        output = $text; error = ($errorText + $errors).Trim(); milliseconds = $clock.ElapsedMilliseconds
    } | ConvertTo-Json)
}
