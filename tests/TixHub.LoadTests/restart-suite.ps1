<#
  Restart and outage tests (NFR-4). Run from the repository root after building the API, both simulators and the
  load tool in Release:   powershell -File tests\TixHub.LoadTests\restart-suite.ps1 -Scenario api-random -Runs 5

  Scenarios (each starts the system, sends a burst of customers who reserve and pay, breaks something, repairs it,
  waits for the jobs to settle, then checks what is true in the database):
    api-random     kills the API at a random moment (0.5 to 8 s after the burst starts) and starts it again
    payment-sim    kills the payment simulator for 5 s
    messaging-sim  kills the messaging simulator for 8 s
    db-outage      takes the TixHub database offline for 12 s (SQL Server itself keeps running)
  The administrator account for the test data comes from user secrets (see the README).
#>
param(
    [Parameter(Mandatory)][ValidateSet('api-random', 'payment-sim', 'messaging-sim', 'db-outage')][string]$Scenario,
    [int]$Customers = 60,
    [int]$Runs = 1
)
$root = Split-Path (Split-Path $PSScriptRoot)
Set-Location $root
$helper = Join-Path $PSScriptRoot 'restart-helper.ps1'
$out = Join-Path $root 'logs'; New-Item -ItemType Directory -Force $out | Out-Null

$settings = Get-Content (Join-Path $root 'src\TixHub.Api\appsettings.Development.json') -Raw | ConvertFrom-Json
$env:TIXHUB_ADMIN_EMAIL = $settings.Identity.Admin.Email
$secret = dotnet user-secrets list --project (Join-Path $root 'src\TixHub.Api') | Where-Object { $_ -like 'Identity:Admin:Password*' }
$env:TIXHUB_ADMIN_PASSWORD = ($secret -split ' = ', 2)[1]

function Helper($what) { $p = Start-Process powershell -WindowStyle Hidden -PassThru -ArgumentList '-NoProfile', '-File', $helper, $what; $null = $p.WaitForExit(60000) }
function Wait-Health($url, $seconds = 120) {
    for ($i = 0; $i -lt $seconds; $i += 2) {
        try { if ((Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200) { return $true } } catch { }
        Start-Sleep 2
    }
    return $false
}
function Sql($query, $db = 'TixHub') { sqlcmd -S localhost -d $db -E -h -1 -W -Q "SET NOCOUNT ON; $query" 2>&1 }

function Start-System {
    Helper killall
    Start-Sleep 2
    Helper sims; Helper api
    foreach ($u in 'http://localhost:5290/health', 'http://localhost:5291/health', 'http://localhost:5184/health') {
        if (-not (Wait-Health $u)) { throw "Did not start: $u" }
    }
}

function Check($event) {
    $q = @"
SELECT
 (SELECT COUNT(*) FROM ticketing.Orders WHERE EventId='$event'),
 (SELECT COUNT(*) FROM ticketing.Orders WHERE EventId='$event' AND Status='Confirmed'),
 (SELECT COUNT(*) FROM ticketing.Orders o WHERE o.EventId='$event' AND o.Status='Confirmed' AND NOT EXISTS (SELECT 1 FROM payments.Payments p WHERE p.OrderId=o.Id AND p.Kind='Charge' AND p.Status='Succeeded')),
 (SELECT COUNT(*) FROM payments.Payments p JOIN ticketing.Orders o ON o.Id=p.OrderId WHERE o.EventId='$event' AND p.Kind='Charge' AND p.Status='Succeeded' AND o.Status<>'Confirmed'),
 (SELECT COUNT(*) FROM (SELECT p.OrderId FROM payments.Payments p JOIN ticketing.Orders o ON o.Id=p.OrderId WHERE o.EventId='$event' AND p.Kind='Charge' AND p.Status='Succeeded' GROUP BY p.OrderId HAVING COUNT(*)>1) d),
 (SELECT COUNT(*) FROM ticketing.Orders o WHERE o.EventId='$event' AND o.Status='Confirmed' AND (SELECT COUNT(*) FROM ticketing.Tickets t WHERE t.OrderId=o.Id)<>1),
 (SELECT COUNT(*) FROM ticketing.Tickets t WHERE t.EventId='$event' AND NOT EXISTS (SELECT 1 FROM ticketing.Orders o WHERE o.Id=t.OrderId AND o.Status='Confirmed')),
 (SELECT COUNT(*) FROM ticketing.Checkouts c JOIN ticketing.Orders o ON o.Id=c.OrderId WHERE o.EventId='$event' AND c.Step NOT IN ('Completed','Failed')),
 (SELECT COUNT(*) FROM ticketing.Orders o WHERE o.EventId='$event' AND o.Status='Confirmed' AND NOT EXISTS (SELECT 1 FROM notifications.Notifications n WHERE n.Dedup='OrderConfirmed:'+CAST(o.Id AS varchar(36)) AND n.Status='Sent')),
 (SELECT COUNT(*) FROM (SELECT n.Dedup FROM notifications.Notifications n JOIN ticketing.Orders o ON n.Dedup='OrderConfirmed:'+CAST(o.Id AS varchar(36)) WHERE o.EventId='$event' GROUP BY n.Dedup HAVING COUNT(*)>1) d)
"@
    $row = ((Sql $q) | Select-Object -First 1) -split '\s+'
    [pscustomobject]@{
        Orders = [int]$row[0]; Confirmed = [int]$row[1]
        ConfirmedWithoutCharge = [int]$row[2]; ChargeOnUnconfirmedOrder = [int]$row[3]; OrdersChargedTwice = [int]$row[4]
        ConfirmedWithoutOneTicket = [int]$row[5]; TicketsWithoutConfirmedOrder = [int]$row[6]
        StuckCheckouts = [int]$row[7]; ConfirmedWithoutSentEmail = [int]$row[8]; DuplicateEmails = [int]$row[9]
    }
}

function Run-Once($n) {
    $log = Join-Path $out "suite-burst-$n.log"; Remove-Item $log -ErrorAction SilentlyContinue
    $tool = Start-Process dotnet -PassThru -WindowStyle Hidden -RedirectStandardOutput $log -RedirectStandardError "$log.err" `
        -ArgumentList 'run', '-c', 'Release', '--no-build', '--project', 'tests/TixHub.LoadTests', '--', 'burst', '--customers', $Customers
    $event = $null
    for ($i = 0; $i -lt 400; $i++) {
        if ((Get-Content $log -ErrorAction SilentlyContinue) -contains "ready") { break }
        Start-Sleep 1
    }
    $event = ((Get-Content $log) | Where-Object { $_ -like 'event: *' } | Select-Object -First 1) -replace 'event: ', ''
    $what = ''
    switch ($Scenario) {
        'api-random' {
            $delay = Get-Random -Minimum 500 -Maximum 8000; Start-Sleep -Milliseconds $delay
            Helper killapi; Start-Sleep 3; Helper api; $what = "API killed $delay ms after the burst started"
            if (-not (Wait-Health 'http://localhost:5184/health')) { throw 'API did not come back' }
        }
        'payment-sim' { Start-Sleep -Milliseconds 2500; Helper killpay; Start-Sleep 5; Helper startpay; $what = 'payment simulator down for 5 s'; [void](Wait-Health 'http://localhost:5290/health') }
        'messaging-sim' { Start-Sleep 3; Helper killmsg; Start-Sleep 8; Helper startmsg; $what = 'messaging simulator down for 8 s'; [void](Wait-Health 'http://localhost:5291/health') }
        'db-outage' {
            Start-Sleep -Milliseconds 2500
            Sql 'ALTER DATABASE TixHub SET OFFLINE WITH ROLLBACK IMMEDIATE' master | Out-Null
            Start-Sleep 12
            Sql 'ALTER DATABASE TixHub SET ONLINE' master | Out-Null
            $what = 'database offline for 12 s'
        }
    }
    [void]$tool.WaitForExit(240000)
    # The jobs finish what the break interrupted: wait until nothing is stuck, at most 5 minutes.
    $state = $null
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep 5
        $state = Check $event
        if ($state.StuckCheckouts -eq 0 -and $state.ConfirmedWithoutSentEmail -eq 0) { break }
    }
    $state | Add-Member what $what -PassThru | Add-Member event $event -PassThru | Add-Member settledAfter ($i * 5) -PassThru
}

Start-System
$results = @()
for ($n = 1; $n -le $Runs; $n++) {
    Write-Host "--- run $n of $Runs ($Scenario)"
    $r = Run-Once $n
    $bad = $r.ConfirmedWithoutCharge + $r.ChargeOnUnconfirmedOrder + $r.OrdersChargedTwice + $r.ConfirmedWithoutOneTicket + $r.TicketsWithoutConfirmedOrder + $r.StuckCheckouts + $r.ConfirmedWithoutSentEmail + $r.DuplicateEmails
    $r | Format-List | Out-String | Write-Host
    Write-Host ("RESULT run {0}: {1}" -f $n, $(if ($bad -eq 0) { 'all checks hold' } else { "VIOLATIONS: $bad" }))
    $results += $r
}
Helper killall
$results | ConvertTo-Json | Set-Content (Join-Path $out "suite-$Scenario.json")


