# 箱の試作を写して、サンドボックスの中で 1 本のスクリプトを動かす。サンドボックスは先に Start-LoomoSandbox で起こしておく。
#   ./tools/RoomBox/Test-RoomBox.ps1 -Copy { Start-Box '--room','A','--room','B'; State '起動' }
param([Parameter(Mandatory, Position = 0)][scriptblock]$Script, [switch]$Copy, [int]$TimeoutSeconds = 80)
Import-Module "$PSScriptRoot\..\ui\LoomoSandbox.psm1"
$share = Join-Path $env:LOCALAPPDATA 'Loomo\dev\sandbox\share\box'
New-Item -ItemType Directory -Force $share | Out-Null
Copy-Item "$PSScriptRoot\guest.ps1" $share -Force
if ($Copy) { Copy-Item "$PSScriptRoot\bin\Debug\*" $share -Recurse -Force }
$head = '. C:\host\share\box\guest.ps1; '
if ($Copy) { $head += 'Stop-Box; New-Item -ItemType Directory -Force C:\Loomo\box | Out-Null; Copy-Item C:\host\share\box\* C:\Loomo\box -Recurse -Force; ' }
Invoke-LoomoSandbox ([scriptblock]::Create($head + $Script.ToString())) -TimeoutSeconds $TimeoutSeconds
