# Imports the Peacekeeper into the Unity project, renders previews to logs\, builds the bundles headlessly and
# copies them (plus bundles.json) into the BUTTERSTATE server mod folder.
#   .\build_bundle.ps1            import + previews + bundles
#   .\build_bundle.ps1 -Preview   import + previews only
#   .\build_bundle.ps1 -RenderOnly previews of the last import only (no import)
# Requires an activated Unity licence (sign in to Unity Hub once and activate Personal).
param([switch]$Preview, [switch]$RenderOnly)
$ErrorActionPreference = 'Stop'

$unity   = 'E:\Unity\2022.3.43f1\Editor\Unity.exe'
$here    = $PSScriptRoot
$project = Join-Path $here 'UnityProject'
$logDir  = Join-Path $here 'logs'
New-Item -ItemType Directory -Force $logDir | Out-Null

function Invoke-Unity([string[]]$UnityArgs, [string]$LogName) {
    $log = Join-Path $logDir $LogName
    $p = Start-Process -FilePath $unity -ArgumentList ($UnityArgs + @('-logFile', "`"$log`"")) -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0) {
        Get-Content $log -Tail 40
        throw "Unity exited with $($p.ExitCode). Full log: $log"
    }
}

if (-not (Test-Path (Join-Path $project 'Assets'))) {
    Write-Host 'Creating Unity project...'
    Invoke-Unity @('-batchmode', '-quit', '-createProject', "`"$project`"") 'create_project.log'
}

Write-Host 'Syncing UnityAssets -> project Assets...'
Copy-Item (Join-Path $here 'UnityAssets\Peacekeeper') (Join-Path $project 'Assets') -Recurse -Force

$method = if ($RenderOnly) { 'Peacekeeper.Editor.PeacekeeperBundleTools.RenderOnlyBatch' } elseif ($Preview) { 'Peacekeeper.Editor.PeacekeeperBundleTools.PreviewBatch' } else { 'Peacekeeper.Editor.PeacekeeperBundleTools.RunAllBatch' }
Write-Host "Running $method..."
Invoke-Unity @('-batchmode', '-quit', '-projectPath', "`"$project`"", '-executeMethod', $method) 'build_bundle.log'

Select-String -Path (Join-Path $logDir 'build_bundle.log') -Pattern '\[Peacekeeper\]' | ForEach-Object { $_.Line }
Write-Host 'Done.'
