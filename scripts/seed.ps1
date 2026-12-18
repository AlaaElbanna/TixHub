<#
  Demo data for trying TixHub by hand. Run it against a LOCAL API in Development (see docs/test-guide.md).

    powershell -File scripts\seed.ps1

  It talks to the real API, so everything goes through the same rules as a user would. It is safe to run twice:
  accounts that exist are reused, and an event whose title is already listed for its organizer is skipped.

  Secrets stay out of the repository. The administrator password is the one you set for the API
  (Identity:Admin:Password) and the password of every demo account is read from user secrets too:
      dotnet user-secrets set "Seed:Password" "<password>" --project src\TixHub.Api
  (8+ characters, with upper and lower case letters and a digit). The script refuses to run against a host that is not
  localhost.
#>
param([string]$Api = 'http://localhost:5184')

$ErrorActionPreference = 'Stop'
if (([uri]$Api).Host -notin 'localhost', '127.0.0.1') { throw 'The seed is for a local API only.' }
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src\TixHub.Api'

function Secret($key) {
    $line = dotnet user-secrets list --project $project | Where-Object { $_ -like "$key *" }
    if (-not $line) { throw "Set the user secret $key first (see the comment at the top of this file)." }
    ($line -split ' = ', 2)[1]
}

$settings = Get-Content (Join-Path $project 'appsettings.Development.json') -Raw | ConvertFrom-Json
$adminEmail = $settings.Identity.Admin.Email
$adminPassword = Secret 'Identity:Admin:Password'
$demoPassword = Secret 'Seed:Password'

function Call($method, $path, $token, $body) {
    $h = @{}
    if ($token) { $h.Authorization = "Bearer $token" }
    $args = @{ Method = $method; Uri = "$Api$path"; Headers = $h; ContentType = 'application/json'; UseBasicParsing = $true }
    if ($null -ne $body) { $args.Body = ($body | ConvertTo-Json -Depth 8) }
    try { $r = Invoke-WebRequest @args } catch {
        $resp = $_.Exception.Response
        if ($resp) { $text = try { (New-Object IO.StreamReader($resp.GetResponseStream())).ReadToEnd() } catch { '' }; return [pscustomobject]@{ Ok = $false; Status = [int]$resp.StatusCode; Body = $null; Text = $text } }
        throw
    }
    $json = if ($r.Content) { try { $r.Content | ConvertFrom-Json } catch { $null } } else { $null }
    [pscustomobject]@{ Ok = $true; Status = [int]$r.StatusCode; Body = $json }
}

function Login($email, $password) {
    $r = Call Post '/api/auth/login' $null @{ email = $email; password = $password }
    if (-not $r.Ok) { throw "Cannot sign in as $email (status $($r.Status))." }
    $r.Body.accessToken
}

$admin = Login $adminEmail $adminPassword

function Account($email, $name, $role) {
    $r = Call Post '/api/auth/register' $null @{ email = $email; password = $demoPassword; fullName = $name }
    if ($r.Ok) { $id = $r.Body.userId } else {
        $id = (Call Get "/api/admin/users?email=$email" $admin $null).Body.users | Where-Object { $_.email -eq $email } | Select-Object -First 1 -ExpandProperty id
    }
    if ($role) { $null = Call Post "/api/admin/users/$id/roles" $admin @{ role = $role } }
    [pscustomobject]@{ Email = $email; Id = $id; Token = (Login $email $demoPassword) }
}

Write-Host 'Accounts...'
$org1 = Account 'organizer1@demo.tixhub.local' 'Layla Organizer' 'Organizer'
$org2 = Account 'organizer2@demo.tixhub.local' 'Omar Organizer' 'Organizer'
$staff = Account 'gate1@demo.tixhub.local' 'Gate Staff Demo' 'GateStaff'
$cust = 1..8 | ForEach-Object { Account "customer$_@demo.tixhub.local" "Customer $_" $null }

function Venue($org, $name, $city, $sections) {
    $sections = @($sections)
    $have = @((Call Get '/api/venues' $org.Token $null).Body.venues) | Where-Object { $_.name -eq $name } | Select-Object -First 1
    if ($have) {
        $v = $have.id
        $current = (Call Get "/api/venues/$v" $org.Token $null).Body
        if (@($current.sections).Count -gt 0) { return $v }
        $version = $current.layoutVersion
    } else {
        $cap = ($sections | ForEach-Object { $_.rows | ForEach-Object { $_.seats } } | Measure-Object -Sum).Sum
        $v = (Call Post '/api/venues' $org.Token @{ name = $name; address = '1 Demo Street'; city = $city; capacity = $cap }).Body.venueId
        $version = 0
    }
    $null = Call Put "/api/venues/$v/layout" $org.Token @{ version = $version; sections = $sections }
    $v
}

function Sections($spec) { @($spec.GetEnumerator() | Sort-Object Name | ForEach-Object { @{ name = $_.Name; rows = @($_.Value | ForEach-Object { @{ name = $_[0]; seats = $_[1] } }) } }) }

function NewEvent($org, $venue, $title, $category, $description, $startsIn, $cats, $salesOpenIn) {
    $mine = (Call Get '/api/my/events' $org.Token $null).Body.events
    $existing = @($mine) | Where-Object { $_.title -eq $title } | Select-Object -First 1
    if ($existing -and $existing.state -ne 'Draft') { Write-Host "  exists: $title"; return $existing.id }
    $start = [DateTimeOffset]::UtcNow.Add($startsIn)
    $e = if ($existing) { $existing.id } else { (Call Post '/api/events' $org.Token @{ venueId = $venue; title = $title; description = $description; category = $category
            startsAt = $start.ToString('o'); endsAt = $start.AddHours(3).ToString('o') }).Body.eventId }
    $pc = Call Put "/api/events/$e/ticket-categories" $org.Token @{ earlyBirdEndsAt = $(if ($startsIn.TotalDays -gt 3) { $start.AddDays(-2) } else { $start.AddMinutes(-20) }).ToString('o'); categories = $cats }
    if (-not $pc.Ok) { throw "Categories for '$title' refused (status $($pc.Status)): $($pc.Text)" }
    $t = if ($salesOpenIn) { [DateTimeOffset]::UtcNow.Add($salesOpenIn) } else { [DateTimeOffset]::UtcNow.AddMinutes(-5) }
    $opens = [DateTimeOffset]::new($t.Year, $t.Month, $t.Day, $t.Hour, $t.Minute, 0, [TimeSpan]::Zero)
    $r = Call Post "/api/events/$e/publish" $org.Token @{ salesOpenAt = $opens.ToString('o') }
    if (-not $r.Ok) { throw "Could not publish '$title' (status $($r.Status)): $($r.Text)" }
    Write-Host "  created: $title"
    $e
}

function WaitOnSale($event) {
    for ($i = 0; $i -lt 90; $i++) {
        $d = (Call Get "/api/events/$event" $null $null).Body
        if ($d.state -in 'OnSale', 'SoldOut') { return }
        Start-Sleep 1
    }
    throw "Sales did not open for $event."
}

function SeatIds($event) {
    @((Call Get "/api/events/$event/seat-map" $null $null).Body.sections | ForEach-Object { $_.rows } | ForEach-Object {
            $row = $_; $_.seats | ForEach-Object { [pscustomobject]@{ Id = $_.id; Section = $null; Row = $row.name; Available = $_.available } } })
}

function Buy($customer, $event, $seatIds) {
    $r = Call Post "/api/events/$event/reservations" $customer.Token @{ seatIds = @($seatIds) }
    if (-not $r.Ok) { Write-Host "  reservation refused ($($r.Status))"; return $null }
    $order = $r.Body.orderId
    $p = Call Post "/api/orders/$order/payment" $customer.Token $null
    if (-not $p.Ok) { Write-Host "  payment refused ($($p.Status))" }
    $order
}

Write-Host 'Venues...'
$hall = Venue $org1 'Cairo Opera Hall' 'Cairo' (Sections @{ A = @(@('1', 8), @('2', 8), @('3', 8)); B = @(@('1', 10), @('2', 10)) })
$arena = Venue $org1 'Alexandria Arena' 'Alexandria' (Sections @{ A = @(@('1', 6), @('2', 6)) })
$club = Venue $org2 'Giza Comedy Club' 'Giza' (Sections @{ A = @(@('1', 8), @('2', 8)) })

Write-Host 'Events...'
function NewCat($name, $price, $early, $rows) { @{ name = $name; price = $price; earlyBirdPrice = $early; rows = @($rows | ForEach-Object { @{ section = $_[0]; row = $_[1] } }) } }

$jazz = NewEvent $org1 $hall 'Cairo Jazz Night' 'Music' 'An evening of live jazz with a quartet from Alexandria.' ([TimeSpan]::FromDays(12)) @(
    (NewCat 'VIP' 600 450 @(@('A', '1'), @('A', '2'))), (NewCat 'Regular' 250 200 @(@('A', '3'), @('B', '1'), @('B', '2')))) $null
$summit = NewEvent $org1 $hall 'Tech Summit 2027' 'Conference' 'One day of talks on software, data and cloud.' ([TimeSpan]::FromDays(30)) @(
    (NewCat 'Standard' 900 700 @(@('A', '1'), @('A', '2'), @('A', '3'), @('B', '1'), @('B', '2')))) $null
$derby = NewEvent $org1 $arena 'Derby Night: Delta vs Harbor' 'Sports' 'The match of the season. Small arena, few seats.' ([TimeSpan]::FromDays(20)) @(
    (NewCat 'Stand' 120 100 @(@('A', '1'), @('A', '2')))) $null
$comedy = NewEvent $org2 $club 'Stand-up Comedy Night' 'Comedy' 'Four comedians, one stage, no mercy.' ([TimeSpan]::FromDays(5)) @(
    (NewCat 'Table' 180 150 @(@('A', '1'), @('A', '2')))) $null
$festival = NewEvent $org2 $club 'Summer Festival' 'Festival' 'Open-air festival. This one gets cancelled so you can see refunds.' ([TimeSpan]::FromDays(25)) @(
    (NewCat 'Entry' 300 250 @(@('A', '1'), @('A', '2')))) $null
$premiere = NewEvent $org1 $hall 'Film Premiere Gala' 'Film' 'Red carpet premiere. Sales have not opened yet.' ([TimeSpan]::FromDays(40)) @(
    (NewCat 'Guest' 400 350 @(@('A', '1'), @('A', '2'), @('A', '3'), @('B', '1'), @('B', '2')))) ([TimeSpan]::FromDays(10))
$tonight = NewEvent $org1 $arena 'Tonight: Open Mic Live' 'Music' 'Starts in about an hour, so gate check-in is open now.' ([TimeSpan]::FromHours(1)) @(
    (NewCat 'General' 50 40 @(@('A', '1'), @('A', '2')))) $null

function Seeded($event) {
    if (-not $event) { return $true }
    foreach ($c in $cust) { if (@((Call Get '/api/orders' $c.Token $null).Body) | Where-Object { $_.eventId -eq $event }) { return $true } }
    $false
}

Write-Host 'Orders...'
if (-not (Seeded $jazz)) {
    WaitOnSale $jazz; $s = SeatIds $jazz
    $null = Buy $cust[0] $jazz @($s[0].Id, $s[1].Id)
    $null = Buy $cust[1] $jazz @($s[8].Id)
    $null = Buy $cust[2] $jazz @($s[24].Id, $s[25].Id, $s[26].Id)
}
if (-not (Seeded $summit)) { WaitOnSale $summit }
if (-not (Seeded $derby)) {
    WaitOnSale $derby; $s = SeatIds $derby
    $null = Buy $cust[0] $derby @($s[0..5] | ForEach-Object Id)
    $null = Buy $cust[1] $derby @($s[6..11] | ForEach-Object Id)
    $null = Call Post "/api/events/$derby/waitlist" $cust[3].Token $null
}
if (-not (Seeded $comedy)) {
    WaitOnSale $comedy; $s = SeatIds $comedy
    $o = Buy $cust[2] $comedy @($s[0].Id, $s[1].Id)
    $o2 = Buy $cust[3] $comedy @($s[2].Id)
    if ($o2) { $null = Call Post "/api/orders/$o2/cancellation" $cust[3].Token $null }
}
if (-not (Seeded $festival)) {
    WaitOnSale $festival; $s = SeatIds $festival
    $null = Buy $cust[4] $festival @($s[0].Id, $s[1].Id)
    $null = Buy $cust[5] $festival @($s[5].Id)
    $null = Call Post "/api/events/$festival/cancel" $org2.Token $null
}
if (-not (Seeded $tonight)) {
    WaitOnSale $tonight; $s = SeatIds $tonight
    $null = Call Post "/api/events/$tonight/gate-staff" $org1.Token @{ email = $staff.Email }
    $null = Buy $cust[6] $tonight @($s[0].Id, $s[1].Id)
    $null = Buy $cust[7] $tonight @($s[2].Id)
}

Write-Host ''
Write-Host 'Done. Accounts (password: the Seed:Password user secret):'
$all = @($org1, $org2, $staff) + $cust
$all | ForEach-Object { Write-Host "  $($_.Email)" }
Write-Host "  $adminEmail (administrator, password: Identity:Admin:Password)"
