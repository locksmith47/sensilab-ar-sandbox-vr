<#
.SYNOPSIS
  Compile-checks the QuestSandbox Unity project and (optionally) plays the VR scene headless and saves
  screenshots of the sandpit, without touching the Unity editor you have open.

.DESCRIPTION
  Mirrors the project's Assets, Packages and ProjectSettings (exactly as they are on disk, uncommitted changes
  included) into a shadow copy with its own Library, injects Tools/AutoCheck/AutoCheck.cs as an editor script,
  and runs Unity in batch mode there. Because it never opens the real project folder, it works while the editor
  has the project open. The first run imports everything into the shadow Library (slow); later runs only
  reimport what changed.

  Modes:
    compile  Script compile errors and warnings, plus shader / compute shader errors and warnings.
    capture  Everything compile does, then enters Play mode in the VR scene (no headset, fixed 1/72 s steps),
             takes screenshots of the tray before and after scripted sand edits (a steep mound and a pit), and
             reports slope angles and runtime errors.

  Results go to -OutDir (default %LOCALAPPDATA%\SandboxAutoCheck\runs\<time>): summary.md, result.json,
  compile.txt, shaders.txt, unity.log and the PNGs. Exit code: 0 ok, 1 runtime errors, 2 shader errors,
  3 harness failure or timeout, 4 script compile errors.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File QuestSandbox\Tools\AutoCheck\autocheck.ps1 -Mode compile
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File QuestSandbox\Tools\AutoCheck\autocheck.ps1 -Mode capture -SettleFrames 432
#>
[CmdletBinding()]
param(
    [ValidateSet('compile', 'capture')] [string] $Mode = 'capture',
    # The QuestSandbox folder to check. Default: the one this script sits in.
    [string] $ProjectPath,
    [string] $OutDir,
    [string] $ShadowPath = (Join-Path $env:LOCALAPPDATA 'SandboxAutoCheck\shadow\QuestSandbox'),
    [string] $UnityPath,
    [string] $Scene = 'Assets/Sandbox/Scenes/SandboxVR.unity',
    [int] $WarmupFrames = 120,
    [int] $SettleFrames = 300,
    [switch] $NoEdits,
    # Run the gardening-mode script (Gardening.GardenScenario) instead of the sand edits.
    [switch] $Garden,
    # Run Sandbox > Set Up VR in the shadow copy before playing (always on with -Garden).
    [switch] $SetUpVR,
    [switch] $XR,
    [string] $Size = '1600x900',
    [int] $TimeoutMinutes = 60
)

$ErrorActionPreference = 'Stop'
# Set here, not as the param default: Windows PowerShell 5.1 leaves $PSScriptRoot empty inside param().
if (-not $ProjectPath) {
    $scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $ProjectPath = (Resolve-Path (Join-Path $scriptDir '..\..')).Path
}
$started = Get-Date

function Find-Unity([string] $project) {
    $verLine = Get-Content (Join-Path $project 'ProjectSettings\ProjectVersion.txt') | Where-Object { $_ -like 'm_EditorVersion:*' }
    $ver = ($verLine -split ':', 2)[1].Trim()
    $candidates = @(
        "C:\Program Files\Unity\Hub\Editor\$ver\Editor\Unity.exe",
        "C:\Program Files\$ver\Editor\Unity.exe"
    )
    $hubCfg = Join-Path $env:APPDATA 'UnityHub\secondaryInstallPath.json'
    if (Test-Path $hubCfg) {
        $p = (Get-Content $hubCfg -Raw).Trim().Trim('"')
        if ($p) { $candidates += (Join-Path $p "$ver\Editor\Unity.exe") }
    }
    # Any running editor of the right version.
    $candidates += Get-Process Unity -ErrorAction SilentlyContinue | ForEach-Object { $_.Path } | Where-Object { $_ -and $_ -like "*$ver*" }
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return @{ Path = $c; Version = $ver } } }
    throw "Unity $ver not found. Pass -UnityPath."
}

function Test-ProjectOpen([string] $project) {
    # Unity holds Temp\UnityLockfile open exclusively while it has the project open.
    $lock = Join-Path $project 'Temp\UnityLockfile'
    if (-not (Test-Path $lock)) { return $false }
    try { $fs = [IO.File]::Open($lock, 'Open', 'ReadWrite', 'None'); $fs.Close(); return $false } catch { return $true }
}

function Invoke-Mirror([string] $from, [string] $to, [string[]] $extra) {
    New-Item -ItemType Directory -Force $to | Out-Null
    $rcArgs = @($from, $to, '/MIR', '/NFL', '/NDL', '/NJH', '/NJS', '/NP', '/R:2', '/W:1') + $extra
    & robocopy @rcArgs | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy $from -> $to failed ($LASTEXITCODE)" }
}

# ------ Set up ------
$ProjectPath = (Resolve-Path $ProjectPath).Path
if (-not (Test-Path (Join-Path $ProjectPath 'ProjectSettings\ProjectVersion.txt'))) { throw "$ProjectPath is not a Unity project" }
if (-not $OutDir) { $OutDir = Join-Path $env:LOCALAPPDATA ("SandboxAutoCheck\runs\" + $started.ToString('yyyyMMdd-HHmmss') + "-$Mode") }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

if ($UnityPath) { $unity = @{ Path = $UnityPath; Version = '?' } } else { $unity = Find-Unity $ProjectPath }
if (Test-ProjectOpen $ShadowPath) { throw "Another AutoCheck run (or an editor) has the shadow project open: $ShadowPath" }
$editorOpen = Test-ProjectOpen $ProjectPath

$branch = ''; $commit = ''; $dirty = 0
try {
    $branch = (git -C $ProjectPath rev-parse --abbrev-ref HEAD 2>$null)
    $commit = (git -C $ProjectPath rev-parse --short HEAD 2>$null)
    $dirty = @(git -C $ProjectPath status --porcelain 2>$null).Count
} catch { }

Write-Host "AutoCheck $Mode | $branch @ $commit ($dirty uncommitted) | Unity $($unity.Version)"
Write-Host "Shadow: $ShadowPath  (editor has the real project open: $editorOpen)"
Write-Host "Output: $OutDir"

# ------ Mirror the project and inject the check script ------
$inject = '_AutoCheck'
Invoke-Mirror (Join-Path $ProjectPath 'Assets') (Join-Path $ShadowPath 'Assets') @('/XD', (Join-Path $ShadowPath "Assets\$inject"))
Invoke-Mirror (Join-Path $ProjectPath 'Packages') (Join-Path $ShadowPath 'Packages') @()
Invoke-Mirror (Join-Path $ProjectPath 'ProjectSettings') (Join-Path $ShadowPath 'ProjectSettings') @()
$injectDir = Join-Path $ShadowPath "Assets\$inject\Editor"
New-Item -ItemType Directory -Force $injectDir | Out-Null
$src = Join-Path $PSScriptRoot 'AutoCheck.cs'
$dst = Join-Path $injectDir 'AutoCheck.cs'
if (-not (Test-Path $dst) -or (Get-FileHash $src).Hash -ne (Get-FileHash $dst).Hash) { Copy-Item $src $dst -Force }

# ------ Run Unity ------
$log = Join-Path $OutDir 'unity.log'
$unityArgs = @(
    '-batchmode', '-projectPath', "`"$ShadowPath`"", '-buildTarget', 'Android', '-logFile', "`"$log`"",
    '-executeMethod', 'ARSandbox.AutoCheck.AutoCheckRunner.Run',
    '-autocheckOut', "`"$OutDir`"", '-autocheckMode', $Mode, '-autocheckScene', "`"$Scene`"",
    '-autocheckWarmup', $WarmupFrames, '-autocheckSettle', $SettleFrames, '-autocheckSize', $Size
)
if ($NoEdits) { $unityArgs += '-autocheckNoEdits' }
if ($Garden) { $unityArgs += '-autocheckGarden' }
if ($SetUpVR) { $unityArgs += '-autocheckSetUpVR' }
if ($XR) { $unityArgs += '-autocheckXR' }

$proc = Start-Process -FilePath $unity.Path -ArgumentList $unityArgs -PassThru -WindowStyle Hidden
$timedOut = $false
if (-not $proc.WaitForExit($TimeoutMinutes * 60 * 1000)) {
    $timedOut = $true
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
}
$exit = if ($timedOut) { 3 } else { $proc.ExitCode }

# ------ Read the log ------
$logText = if (Test-Path $log) { Get-Content $log } else { @() }
$csErrors = @($logText | Where-Object { $_ -match '\.cs\(\d+,\d+\): error CS\d+' } | Sort-Object -Unique)
$csWarnings = @($logText | Where-Object { $_ -match '^Assets[/\\].*\.cs\(\d+,\d+\): warning CS\d+' } | Sort-Object -Unique)
$shaderLog = @($logText | Where-Object { $_ -match "^(Shader|Compute shader) .*(error|warning)|^Shader (error|warning) in" } | Sort-Object -Unique)
@("Script errors: $($csErrors.Count)") + $csErrors + @('', "Script warnings (Assets only): $($csWarnings.Count)") + $csWarnings +
    @('', "Shader lines in unity.log: $($shaderLog.Count)") + $shaderLog | Set-Content (Join-Path $OutDir 'compile.txt') -Encoding utf8

$resultFile = Join-Path $OutDir 'result.json'
$result = if (Test-Path $resultFile) { Get-Content $resultFile -Raw | ConvertFrom-Json } else { $null }
if ($csErrors.Count -gt 0) { $exit = 4 }
elseif (-not $result -and $exit -eq 0) { $exit = 3 }

# ------ Summary ------
$status = switch ($exit) { 0 { 'OK' } 1 { 'RUNTIME ERRORS' } 2 { 'SHADER ERRORS' } 3 { if ($timedOut) { "TIMED OUT after $TimeoutMinutes min" } else { 'HARNESS FAILURE' } } 4 { 'SCRIPT COMPILE ERRORS' } default { "UNITY EXIT $exit" } }
$mins = [math]::Round(((Get-Date) - $started).TotalMinutes, 1)
$md = New-Object System.Collections.Generic.List[string]
$md.Add("# AutoCheck: $status")
$md.Add('')
$md.Add("- Mode: $Mode, $mins min, exit $exit")
$md.Add("- Source: $ProjectPath ($branch @ $commit, $dirty uncommitted files)")
if ($result) { $md.Add("- Unity $($result.unityVersion), $($result.graphicsDevice), $($result.framesRun) frames played") }
$md.Add("- Script errors: $($csErrors.Count), script warnings in Assets: $($csWarnings.Count)")
if ($result) {
    $md.Add("- Shader errors: $($result.shaderErrors), shader warnings: $($result.shaderWarnings) (see shaders.txt)")
    if ($Mode -eq 'capture') { $md.Add("- Runtime errors: $($result.runtimeErrors), runtime warnings: $($result.runtimeWarnings)") }
}
if ($csErrors.Count -gt 0) { $md.Add(''); $md.Add('## Script errors'); $csErrors | Select-Object -First 30 | ForEach-Object { $md.Add("    $_") } }
if ($result -and $result.slopes) {
    $md.Add(''); $md.Add('## Sand slopes (degrees, steepest step to a neighbouring height sample; the slump should hold this near the angle of repose)')
    $md.Add('| When | Max | 99th pct | Mound max | Mound peak (m) | Pit depth (m) |')
    $md.Add('|---|---|---|---|---|---|')
    foreach ($s in $result.slopes) { $md.Add(('| {0} | {1:N1} | {2:N1} | {3:N1} | {4:N3} | {5:N3} |' -f $s.when, $s.maxDeg, $s.p99Deg, $s.moundMaxDeg, $s.moundPeakMetres, $s.pitDepthMetres)) }
}
if ($result -and $result.log) {
    $md.Add(''); $md.Add('## Runtime log (errors and warnings, first 40, deduplicated)')
    $result.log | Group-Object { $_.type + ': ' + ($_.message -split "`n")[0] } | Select-Object -First 40 | ForEach-Object {
        $md.Add("- $($_.Name) (x$($_.Count), first at frame $($_.Group[0].frame))")
    }
}
if ($result -and $result.notes) { $md.Add(''); $md.Add('## Notes'); $result.notes | ForEach-Object { $md.Add("- $_") } }
if ($result -and $result.screenshots) { $md.Add(''); $md.Add('## Screenshots'); $result.screenshots | ForEach-Object { $md.Add("- $(Join-Path $OutDir $_)") } }
$md | Set-Content (Join-Path $OutDir 'summary.md') -Encoding utf8
$md | ForEach-Object { Write-Host $_ }
Write-Host ''
Write-Host "Full results: $OutDir"
exit $exit

