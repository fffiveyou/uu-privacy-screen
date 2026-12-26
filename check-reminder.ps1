# Run with 64-bit Windows PowerShell. Exercises the policy in the compiled EXE.
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFile((Join-Path $PSScriptRoot 'UUPrivacy.exe'))
$policy = $assembly.GetType('UUPrivacy.Reminder', $true)
$link = $assembly.GetType('UUPrivacy.Link', $true)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$update = $policy.GetMethod('Update', $flags)
$choose = $policy.GetMethod('Choose', $flags)

function New-Reminder { [Activator]::CreateInstance($policy, $true) }
function Check-State($reminder, [string]$signal, [long]$time, [bool]$covered, [bool]$expected) {
    $argsForCall = [object[]]@([Enum]::Parse($link, $signal), $time, $covered)
    $actual = $update.Invoke($reminder, $argsForCall)
    if ($actual -ne $expected) { throw "At ${time}s signal=$signal covered=$covered expected=$expected got=$actual" }
}
function Choose-Once($reminder) { [void]$choose.Invoke($reminder, $null) }

$r = New-Reminder
Check-State $r Offline     0    $false $false
Check-State $r Unknown     400  $false $false
Check-State $r Streaming   401  $false $false
Check-State $r Streaming   580  $false $false
Check-State $r Streaming   581  $false $true
Choose-Once $r
Check-State $r Streaming   763  $false $false
Check-State $r Unknown     770  $false $false
Check-State $r Offline     780  $false $false
Check-State $r Streaming   790  $false $false
Check-State $r Streaming   1200 $false $false
Check-State $r Offline     1210 $false $false
Check-State $r Offline     1215 $false $false
Check-State $r Streaming   1220 $false $false
Check-State $r Streaming   1399 $false $false
Check-State $r Streaming   1400 $false $true
Choose-Once $r
Check-State $r Streaming   1401 $true  $false
Check-State $r Streaming   1700 $false $false

$r = New-Reminder
Check-State $r Streaming   0   $false $false
Check-State $r Streaming   60  $true  $false
Check-State $r Streaming   180 $false $false
Check-State $r Streaming   600 $false $false

$r = New-Reminder
Check-State $r Streaming   0   $false $false
Check-State $r Unknown     190 $false $false
Check-State $r Offline     195 $false $false
Check-State $r Offline     200 $false $false
Check-State $r Streaming   205 $false $false
Check-State $r Streaming   385 $false $true
'PASS: 180-second threshold, both choices, prior manual activation, transient/unknown signals, disconnect and reconnect.'

$activated = $policy.GetMethod('Activated', $flags)
$r = New-Reminder
Check-State $r Streaming 0 $false $false
[void]$activated.Invoke($r, [object[]]@($true))
# Early preview exit: no full activation and no explicit choice.
Check-State $r Streaming 179 $false $false
Check-State $r Streaming 180 $false $true
Check-State $r Unknown   181 $false $false
Check-State $r Streaming 185 $false $true
[void]$activated.Invoke($r, [object[]]@($false))
Check-State $r Streaming 190 $false $false
Check-State $r Streaming 400 $false $false
Check-State $r Offline   410 $false $false
Check-State $r Offline   415 $false $false
Check-State $r Streaming 420 $false $false
Check-State $r Streaming 600 $false $true
$remaining = $policy.GetMethod('Remaining', [Reflection.BindingFlags]'Static,NonPublic')
foreach ($case in @(@(0,15),@(1,15),@(999,15),@(1000,14),@(14999,1),@(15000,0),@(16500,0))) {
    $actual = $remaining.Invoke($null, [object[]]@([long]15000, [long]$case[0]))
    if ($actual -ne $case[1]) { throw "Preview countdown at $($case[0])" }
}
'PASS: early preview exit, interruption, full activation, reconnection and countdown boundaries.'

$recovery = $assembly.GetType('UUPrivacy.Recovery', $true)
$guard = [Activator]::CreateInstance($recovery, $true)
$delay = $recovery.GetMethod('Delay', $flags)
$repair = $recovery.GetMethod('NeedsRepair', $flags)
foreach ($case in @(@(0,3000),@(5,6000),@(12,0),@(600,6000))) {
    if ($delay.Invoke($guard, [object[]]@([long]$case[0])) -ne $case[1]) { throw 'Recovery limit' }
}
foreach ($case in @(@($false,$false),@($true,$false),@($false,$false),@($false,$true))) {
    if ($repair.Invoke($guard, [object[]]@($case[0])) -ne $case[1]) { throw 'Tray probe' }
}
'PASS: bounded restarts, expiry, icon recovery and transient misses.'
