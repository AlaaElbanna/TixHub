<#
  Starts the whole system with one command: both simulators, the API and the web app.
  Run:   ./start.ps1
  Stop:  Ctrl+C (everything it started is stopped).
  Needs: .NET 10 SDK, Node, and SQL Server on localhost (see README).
  Output of each part is written to logs/<name>.log.
  To use RabbitMQ: "docker compose up -d", then ./start.ps1 -RabbitMq
#>
param([switch]$RabbitMq)

$root = $PSScriptRoot
$logs = Join-Path $root 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$started = @()

function Start-Part($name, $dir, $command) {
    Write-Host "Starting $name ..."
    $p = Start-Process powershell -PassThru -WindowStyle Hidden -WorkingDirectory (Join-Path $root $dir) `
        -RedirectStandardOutput (Join-Path $logs "$name.log") -RedirectStandardError (Join-Path $logs "$name.err.log") `
        -ArgumentList '-NoProfile', '-Command', $command
    $script:started += $p
}

function Wait-Ready($name, $url, $seconds) {
    for ($i = 0; $i -lt $seconds; $i += 2) {
        try { if ((Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 2).StatusCode -lt 500) { Write-Host "  $name ready: $url"; return } } catch {
            # A 401/404 still means the server answers.
            if ($_.Exception.Response) { Write-Host "  $name ready: $url"; return }
        }
        Start-Sleep -Seconds 2
    }
    Write-Warning "$name did not answer within $seconds seconds. See logs/$name.err.log and logs/$name.log"
}

try {
    if ($RabbitMq) { $env:Messaging__Transport = 'RabbitMq' }
    Start-Part 'payment-simulator' '.' 'dotnet run --project src/Simulators/TixHub.PaymentSimulator --launch-profile http'
    Start-Part 'messaging-simulator' '.' 'dotnet run --project src/Simulators/TixHub.MessagingSimulator --launch-profile http'
    Start-Part 'api' '.' 'dotnet run --project src/TixHub.Api --launch-profile http'
    Start-Part 'web' 'web' 'npm.cmd start'

    Wait-Ready 'payment-simulator' 'http://localhost:5290/health' 120
    Wait-Ready 'messaging-simulator' 'http://localhost:5291/health' 120
    Wait-Ready 'api' 'http://localhost:5184/health' 120
    Wait-Ready 'web' 'http://localhost:4200/' 180
    Write-Host "`nOpen http://localhost:4200 . Press Ctrl+C to stop everything."
    while ($true) { Start-Sleep -Seconds 2 }
}
finally {
    foreach ($p in $started) { if (-not $p.HasExited) { & taskkill /PID $p.Id /T /F | Out-Null } }
    Write-Host 'Stopped.'
}
