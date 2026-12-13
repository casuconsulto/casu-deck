# unit checks for laplaya-common.ps1 pure logic.
# run: pwsh -NoProfile -File tests/test_common.ps1
# (windows powershell 5.1 works too; pure ascii on purpose)
$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'laplaya-common.ps1')

$script:Failures = 0
function Assert-Eq($got, $want, $name) {
    if ($got -ne $want) {
        Write-Output "FAIL $name : got $got want $want"
        $script:Failures++
    } else {
        Write-Output "ok $name"
    }
}

$data = @(
    [pscustomobject]@{ id = '1'; title = 'mvsk'; artist = 'yung innanet' },
    [pscustomobject]@{ id = '2'; title = 'aphid'; artist = 'an-kal-x-bad' },
    [pscustomobject]@{ id = '3'; title = 'mvsk reprise'; artist = 'someone' }
)
Assert-Eq @(Filter-Library $data 'mvsk').Count 2 'filter one term'
Assert-Eq @(Filter-Library $data 'yung mvsk').Count 1 'filter all terms'
Assert-Eq @(Filter-Library $data '').Count 3 'filter empty = all'
Assert-Eq @(Filter-Library $data 'zzz').Count 0 'filter none'
Assert-Eq @(Filter-Library $data 'mvsk' 1).Count 1 'filter cap'

Assert-Eq (Resolve-NextIndex 3 0 'off' $false 0.5) 1 'next plain'
Assert-Eq (Resolve-NextIndex 3 2 'off' $false 0.5) -1 'next end stops'
Assert-Eq (Resolve-NextIndex 3 2 'all' $false 0.5) 0 'next repeat all wraps'
Assert-Eq (Resolve-NextIndex 3 1 'one' $false 0.5) 1 'next repeat one'
Assert-Eq (Resolve-NextIndex 0 0 'off' $false 0.5) -1 'next empty queue'
$n = Resolve-NextIndex 5 2 'off' $true 0.4
if ($n -eq 2 -or $n -lt 0 -or $n -ge 5) {
    Write-Output "FAIL shuffle avoids current: $n"; $script:Failures++
} else { Write-Output 'ok shuffle avoids current' }

$b = Get-DerivedBases '' 'https://x.example/'
Assert-Eq $b.web 'https://x.example' 'derive web kept'
Assert-Eq $b.api 'https://x.example/api/player' 'derive api from web'
foreach ($given in @('https://api.example','https://api.example/api','https://api.example/api/player/')) {
    $b = Get-DerivedBases $given ''
    Assert-Eq $b.api 'https://api.example/api/player' "api base form $given"
    Assert-Eq $b.web 'https://api.example' "web from api $given"
}
$b = Get-DerivedBases 'https://api.example/player' ''
Assert-Eq $b.api 'https://api.example/player' 'api-host root form'
Assert-Eq $b.web 'https://api.example' 'web from api-host root'
$b = Get-DerivedBases 'https://api.example' 'https://x.example'
Assert-Eq $b.api 'https://api.example/api/player' 'both set api wins'
Assert-Eq $b.web 'https://x.example' 'both set web kept'

if ($script:Failures -gt 0) { exit 1 }
Write-Output 'all common tests passed'
