# Run only inside a disposable, dual-stack Windows guest. This harness observes
# network state. The operator controls the VPN, crash injection and VM network.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('10','11')][string]$Windows,
    [Parameter(Mandatory)][ValidateSet('before','vpn','direct','blocked','after')][string]$Phase,
    [Parameter(Mandatory)][ipaddress]$ExpectedIPv4,
    [Parameter(Mandatory)][ipaddress]$ExpectedIPv6,
    [Parameter(Mandatory)][string]$DnsSuffix,
    [Parameter(Mandatory)][ipaddress]$DnsAnswer,
    [string]$Probe=(Join-Path $PSScriptRoot '../dist-v1.06/NetworkProbe.exe'),
    [string]$Evidence=(Join-Path $PSScriptRoot '../test-output/1.06/lab'),
    [switch]$IsolatedGuest
)
$ErrorActionPreference='Stop'
if(!$IsolatedGuest -or $env:DOOMRA_ISOLATED_LAB -ne '1'){throw 'Only permitted in an isolated test guest.'}
$os=Get-CimInstance Win32_OperatingSystem
if($os.ProductType -ne 1 -or $os.Version -notlike '10.*' -or (([int]$os.BuildNumber -ge 22000) -ne ($Windows -eq '11'))){throw 'Wrong test OS.'}
if($ExpectedIPv4.AddressFamily -ne 'InterNetwork' -or $ExpectedIPv6.AddressFamily -ne 'InterNetworkV6' -or
   $DnsSuffix -notmatch '^[A-Za-z0-9][A-Za-z0-9.-]{1,178}$'){throw 'Invalid dual-stack test parameters.'}
$exe=(Resolve-Path -LiteralPath $Probe).Path
$dir=New-Item -ItemType Directory -Force -Path $Evidence
$baseline=Join-Path $dir.FullName "baseline-$Windows.txt"
$summary=Join-Path $dir.FullName "results-$Windows.txt"
function Get-LabNetworkDigest {
    $items=@(Get-NetRoute -PolicyStore ActiveStore | Where-Object { $_.DestinationPrefix -in @('0.0.0.0/0','::/0','0.0.0.0/1','128.0.0.0/1','::/1','8000::/1') } |
        ForEach-Object { 'route|'+$_.InterfaceIndex+'|'+$_.DestinationPrefix+'|'+$_.NextHop+'|'+$_.RouteMetric })
    $items+=@(Get-DnsClientServerAddress | Where-Object { $_.ServerAddresses.Count -gt 0 } |
        ForEach-Object { 'dns|'+$_.InterfaceIndex+'|'+$_.AddressFamily+'|'+($_.ServerAddresses -join ',') })
    $sha=[Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes((($items | Sort-Object) -join "\n")))) }
    finally { $sha.Dispose() }
}
if($Phase -ne 'before' -and !(Test-Path -LiteralPath $baseline)){throw 'Capture a successful baseline first.'}
$parameters=@('--lab-observe',$Phase,$ExpectedIPv4.IPAddressToString,$ExpectedIPv6.IPAddressToString,$DnsSuffix,$DnsAnswer.IPAddressToString)
$child=Start-Process -FilePath $exe -ArgumentList $parameters -WindowStyle Hidden -PassThru -Wait
$code=$child.ExitCode
$state='unchecked'
if($code -eq 0 -and $Phase -eq 'before'){
    Get-LabNetworkDigest | Set-Content -LiteralPath $baseline -Encoding ASCII
    $state='baseline'
}
if($Phase -eq 'after'){
    $state=if((Get-LabNetworkDigest) -eq (Get-Content -LiteralPath $baseline -Raw).Trim()){'restored'}else{'different'}
}
"$(Get-Date -Format o) Windows=$Windows phase=$Phase code=$code routesAndDns=$state" | Add-Content -LiteralPath $summary -Encoding ASCII
if($code -eq 3){Write-Warning 'Inconclusive. Inspect capture, resolver and control host.';exit 3}
if($code -ne 0 -or $state -eq 'different'){throw 'Lab check failed. Preserve guest evidence.'}
Write-Output "Observed expected addresses and DNS answer for $Phase. This alone cannot establish leak protection."
