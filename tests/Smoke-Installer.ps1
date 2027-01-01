param(
    [Parameter(Mandatory = $true)][string]$SetupPath,
    [Parameter(Mandatory = $true)][string]$PortableExe
)
$ErrorActionPreference = 'Stop'
$setup = (Resolve-Path $SetupPath).Path
$portable = (Resolve-Path $PortableExe).Path
$dir = Join-Path $env:RUNNER_TEMP ("MauveBar installer smoke " + [guid]::NewGuid().ToString('N'))
$exe = Join-Path $dir 'MauveBar.exe'
$taskName = 'MauveBar-' + [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
function Find-Task {
    Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
}
function Invoke-Checked([string]$File, [string[]]$Arguments) {
    $out = Join-Path $env:RUNNER_TEMP ('mauvebar-smoke-' + [guid]::NewGuid().ToString('N') + '.log')
    try {
        $p = Start-Process -FilePath $File -ArgumentList $Arguments -Wait -PassThru -RedirectStandardError $out
        if ($p.ExitCode -ne 0) {
            if (Test-Path $out) { Get-Content $out | Write-Host }
            throw "Process failed: $([IO.Path]::GetFileName($File)), exit $($p.ExitCode)"
        }
    } finally { Remove-Item $out -ErrorAction SilentlyContinue }
}
if (Find-Task) { throw 'Refusing to overwrite an existing MauveBar startup task during smoke test.' }
try {
    # The first-run and repeated-removal paths must be harmless.
    Invoke-Checked $portable @('--remove-startup')
    if (Find-Task) { throw 'Removing a missing task unexpectedly created one.' }
    Invoke-Checked $setup @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-', ('/DIR="{0}"' -f $dir))
    if (-not (Test-Path $exe)) { throw 'Installer did not install MauveBar.exe.' }
    $task = Find-Task
    if (-not $task) {
        # Retry the exact CLI directly to provide diagnostic details if Setup was unable to register it.
        Invoke-Checked $exe @('--enable-startup')
        throw 'Setup did not create its default startup task.'
    }
    $actual = ($task.Actions | Select-Object -First 1).Execute.Trim('"')
    if ($actual -ne $exe) { throw 'Startup action points at the wrong executable.' }
    # Task Scheduler may omit default-valued XML elements when exporting a registered
    # task. Inspect its actual CIM principal and trigger, not only the serialized XML.
    [xml]$xml = Export-ScheduledTask -TaskName $taskName -TaskPath '\'
    $delay = [string]($task.Triggers | Select-Object -First 1).Delay
    if ([string]::IsNullOrWhiteSpace($delay)) { $delay = [string]$xml.Task.Triggers.LogonTrigger.Delay }
    $seconds = [System.Xml.XmlConvert]::ToTimeSpan($delay).TotalSeconds
    $logon = [string]$task.Principal.LogonType
    $level = [string]$task.Principal.RunLevel
    $state = [string]$task.State
    Write-Host "Startup task properties: delay=$seconds seconds; logon=$logon; run level=$level; state=$state"
    if ($seconds -ne 30) { throw 'Incorrect startup delay.' }
    if ($logon -notin @('Interactive', 'InteractiveToken', '3')) { throw 'Incorrect startup logon type.' }
    if ($level -notin @('Limited', 'LeastPrivilege', '0')) { throw 'Startup task requests elevation.' }
    if ($state -eq 'Disabled' -or [string]$xml.Task.Settings.Enabled -eq 'false') { throw 'Startup task is disabled.' }
    Write-Host 'PASS: setup installed the application and created the default 30-second startup task.'
    # The other (portable) copy must not remove the installed copy's task.
    Invoke-Checked $portable @('--remove-startup')
    if (-not (Find-Task)) { throw 'Portable removal deleted another copy''s task.' }
    Invoke-Checked $exe @('--enable-startup')
    if (-not (Find-Task)) { throw 'Repeated startup configuration failed.' }
    # Reinstall after the user deliberately disables startup: never silently re-enable it.
    Invoke-Checked $exe @('--remove-startup')
    if (Find-Task) { throw 'User startup disable failed.' }
    Invoke-Checked $setup @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-', ('/DIR="{0}"' -f $dir))
    if (Find-Task) { throw 'Reinstallation re-enabled the user-disabled startup task.' }
    Invoke-Checked $exe @('--enable-startup')
    if (-not (Find-Task)) { throw 'Could not manually re-enable startup.' }
    $uninstaller = Get-ChildItem -LiteralPath $dir -Filter 'unins*.exe' | Select-Object -First 1
    if (-not $uninstaller) { throw 'Uninstaller is missing.' }
    Invoke-Checked $uninstaller.FullName @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART')
    if (Find-Task) { throw 'Uninstaller left its startup task registered.' }
    if (Test-Path $exe) { throw 'Uninstaller left the executable installed.' }
    Invoke-Checked $portable @('--remove-startup')
    Write-Host 'PASS: uninstall removed the executable and startup task; absent task is safe.'
} finally {
    # Clean only a test-owned task targeting this test installation, never an unrelated one.
    $task = Find-Task
    if ($task -and (($task.Actions | Select-Object -First 1).Execute.Trim('"') -eq $exe)) {
        Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false -ErrorAction SilentlyContinue
    }
}
