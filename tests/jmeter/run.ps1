param(
    [ValidateSet('Security', 'Performance')][string]$Mode = 'Security',
    [string]$Api = 'http://localhost:5169',
    [string]$JMeterHome = $env:JMETER_HOME,
    [string]$Label = 'after',
    [string]$OrderId = '',
    [int]$Threads = 10,
    [int]$Loops = 50,
    [int]$Warmup = 30,
    [switch]$DevTokens
)
$ErrorActionPreference = 'Stop'
if ($Label -notmatch '^[a-zA-Z0-9_-]+$') { throw 'Label must contain only letters, digits, underscores or hyphens.' }
if ($Threads -lt 1 -or $Loops -lt 1 -or $Warmup -lt 0) { throw 'Invalid thread, loop or warmup count.' }
if (-not $JMeterHome) {
    $localJMeter = Join-Path $env:USERPROFILE 'Downloads/apache-jmeter-5.6.3/apache-jmeter-5.6.3'
    if (Test-Path -LiteralPath (Join-Path $localJMeter 'bin/jmeter.bat')) { $JMeterHome = $localJMeter }
    else { throw 'Set JMETER_HOME or pass -JMeterHome with the installed Apache JMeter directory.' }
}
$jmeter = Join-Path $JMeterHome 'bin/jmeter.bat'
if (-not (Test-Path -LiteralPath $jmeter)) { throw "JMeter not found: $jmeter" }
$uri = [Uri]$Api
if ($uri.Scheme -notin @('http', 'https') -or $uri.AbsolutePath -ne '/') { throw 'Api must be an HTTP(S) origin with no path.' }
if ($DevTokens -and $uri.Host -notin @('localhost', '127.0.0.1', '::1')) { throw 'Development signing is restricted to localhost.' }
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$resultRoot = Join-Path $repo 'artifacts/requirement-1/results'
$runtimeRoot = Join-Path $repo 'artifacts/requirement-1/runtime'
New-Item -ItemType Directory -Force -Path $resultRoot, $runtimeRoot | Out-Null
$runName = "$Label-$($Mode.ToLowerInvariant())"
$jtl = Join-Path $resultRoot "$runName.jtl"
$dashboard = Join-Path $resultRoot "$runName-dashboard"
if ((Test-Path -LiteralPath $jtl) -or (Test-Path -LiteralPath $dashboard)) { throw 'Use a new Label: existing evidence is never overwritten.' }
$plan = Join-Path $PSScriptRoot "requirement-1-$($Mode.ToLowerInvariant()).jmx"
$arguments = @('-n', '-t', $plan, '-l', $jtl, '-j', (Join-Path $runtimeRoot "$runName.log"), '-e', '-o', $dashboard,
    "-Jhost=$($uri.Host)", "-Jport=$($uri.Port)", "-Jprotocol=$($uri.Scheme)",
    "-JscriptDir=$($PSScriptRoot.Replace('\','/'))", "-JorderId=$OrderId",
    "-Jthreads=$Threads", "-Jloops=$Loops", "-Jwarmup=$Warmup", '-Jramp=2',
    "-JdevTokens=$([int]$DevTokens.IsPresent)",
    '-Jjmeter.save.saveservice.output_format=csv', '-Jjmeter.save.saveservice.print_field_names=true',
    '-Jjmeter.save.saveservice.assertion_results_failure_message=true',
    '-Jjmeter.save.saveservice.response_data=false', '-Jjmeter.save.saveservice.response_data.on_error=false',
    '-Jjmeter.save.saveservice.url=false', '-Jjmeter.save.saveservice.requestHeaders=false',
    '-Jjmeter.save.saveservice.responseHeaders=false', '-Jjmeter.save.saveservice.samplerData=false')
if ($Mode -eq 'Security') { $arguments += '-Jsample_variables=expected_code,status_ok,schema_ok,headers_ok,instance_id' }
& $jmeter @arguments
if ($LASTEXITCODE -ne 0) { throw "JMeter execution or dashboard generation failed: exit $LASTEXITCODE" }
$prefix = if ($Mode -eq 'Security') { 'SEC ' } else { 'PERF ' }
$samples = @(Import-Csv -LiteralPath $jtl | Where-Object { $_.label.StartsWith($prefix) })
$failed = @($samples | Where-Object { $_.success -ne 'true' }).Count
Write-Host "Evidence: $jtl"
Write-Host "Dashboard: $(Join-Path $dashboard 'index.html')"
Write-Host "Measured samples: $($samples.Count); failed assertions: $failed"
# Before runs may intentionally fail the new security contract. Preserve their evidence.
if ($samples.Count -eq 0) { throw 'JMeter produced no measured samples.' }
