param([string]$What)
Set-Location C:\Users\alaae\source\repos\TixHub
$env:Logging__LogLevel__Default='Warning'; $env:Logging__LogLevel__Microsoft='Warning'
if ($What -eq 'sims') {
  Start-Process dotnet -ArgumentList 'run','-c','Release','--no-build','--project','src/Simulators/TixHub.PaymentSimulator','--launch-profile','http' -WindowStyle Hidden -RedirectStandardOutput logs\r-pay.log -RedirectStandardError logs\r-pay.err.log
  Start-Process dotnet -ArgumentList 'run','-c','Release','--no-build','--project','src/Simulators/TixHub.MessagingSimulator','--launch-profile','http' -WindowStyle Hidden -RedirectStandardOutput logs\r-msg.log -RedirectStandardError logs\r-msg.err.log
}
if ($What -eq 'api') {
  Start-Process dotnet -ArgumentList 'run','-c','Release','--no-build','--project','src/TixHub.Api','--launch-profile','http' -WindowStyle Hidden -RedirectStandardOutput logs\r-api.log -RedirectStandardError logs\r-api.err.log
}
if ($What -eq 'killapi') {
  $p = Get-NetTCPConnection -LocalPort 5184 -State Listen -ErrorAction SilentlyContinue | Select -Expand OwningProcess -Unique
  foreach($i in $p){ taskkill /PID $i /T /F | Out-Null }
}
if ($What -eq 'killall') {
  $p = Get-NetTCPConnection -LocalPort 5184,5290,5291 -State Listen -ErrorAction SilentlyContinue | Select -Expand OwningProcess -Unique
  foreach($i in $p){ taskkill /PID $i /T /F | Out-Null }
}
if ($What -eq 'startpay') {
  Start-Process dotnet -ArgumentList 'run','-c','Release','--no-build','--project','src/Simulators/TixHub.PaymentSimulator','--launch-profile','http' -WindowStyle Hidden -RedirectStandardOutput logs\r-pay.log -RedirectStandardError logs\r-pay.err.log
}
if ($What -eq 'startmsg') {
  Start-Process dotnet -ArgumentList 'run','-c','Release','--no-build','--project','src/Simulators/TixHub.MessagingSimulator','--launch-profile','http' -WindowStyle Hidden -RedirectStandardOutput logs\r-msg.log -RedirectStandardError logs\r-msg.err.log
}
if ($What -eq 'killpay') {
  $p = Get-NetTCPConnection -LocalPort 5290 -State Listen -ErrorAction SilentlyContinue | Select -Expand OwningProcess -Unique
  foreach($i in $p){ taskkill /PID $i /T /F | Out-Null }
}
if ($What -eq 'killmsg') {
  $p = Get-NetTCPConnection -LocalPort 5291 -State Listen -ErrorAction SilentlyContinue | Select -Expand OwningProcess -Unique
  foreach($i in $p){ taskkill /PID $i /T /F | Out-Null }
}
