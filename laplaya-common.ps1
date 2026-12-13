# laplaya-common.ps1 -- shared by laplaya-driver.ps1 (api cli) and
# laplaya-daemon.ps1 (playback daemon). dot-source, never run alone.
# pure ascii: ps5.1 reads bom-less files as ansi.
#
# the passcode is never saved anywhere. the oz token (30-day) in
# laplaya-remote.ini beside these scripts is the credential.

# no hardcoded deployment values: every knob below is config --
# env override wins, then laplaya-remote.ini [config], then the
# default. defaults point at oz's instance so it works out of the
# box; self-hosters set api_base_url (primary: base serving the
# api) or player_base_url (web installation, api derived as
# <web>/api/player; first run prompts) and
# whatever else they like. see readme config table.
$script:LaplayaDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $script:LaplayaDir) { $script:LaplayaDir = (Get-Location).Path }
$script:LaplayaIni = Join-Path $script:LaplayaDir 'laplaya-remote.ini'

function Read-IniValue($section, $key) {
    if (-not (Test-Path $script:LaplayaIni)) { return '' }
    $current = ''
    foreach ($line in Get-Content $script:LaplayaIni) {
        $t = $line.Trim()
        if ($t -match '^\[(.+)\]$') { $current = $Matches[1]; continue }
        if ($current -eq $section -and $t -match '^([^=;]+)=(.*)$') {
            if ($Matches[1].Trim() -eq $key) { return $Matches[2].Trim() }
        }
    }
    return ''
}

function Write-IniValue($section, $key, $value) {
    $lines = @()
    if (Test-Path $script:LaplayaIni) { $lines = @(Get-Content $script:LaplayaIni) }
    $current = ''
    $done = $false
    $out = @()
    foreach ($line in $lines) {
        $t = $line.Trim()
        if ($t -match '^\[(.+)\]$') {
            if ($current -eq $section -and -not $done) {
                $out += "$key=$value"; $done = $true
            }
            $current = $Matches[1]
            $out += $line
            continue
        }
        if ($current -eq $section -and $t -match '^([^=;]+)=') {
            if ($Matches[1].Trim() -eq $key) {
                if (-not $done) { $out += "$key=$value"; $done = $true }
                continue
            }
        }
        $out += $line
    }
    if (-not $done) {
        if ($current -ne $section) { $out += "[$section]" }
        $out += "$key=$value"
    }
    Set-Content -Path $script:LaplayaIni -Value $out -Encoding Ascii
}

function Get-OzToken { return Read-IniValue 'auth' 'token' }

function Get-Config($envName, $key, $default) {
    $v = [Environment]::GetEnvironmentVariable($envName)
    if ($v) { return $v }
    $v = Read-IniValue 'config' $key
    if ($v) { return $v }
    return $default
}
function Get-ConfigInt($envName, $key, $default) {
    $v = Get-Config $envName $key ''
    $n = 0
    if ($v -and [int]::TryParse($v, [ref]$n) -and $n -gt 0) { return $n }
    return $default
}

# resolve (web base, api root). api_base_url is primary and may
# be origin, origin/api, origin/api/player, or an api-host root
# like https://api.example/player. player_base_url is the web
# installation; api derived as <web>/api/player. they differ
# when the api lives on a separate host from the web ui.
function Get-DerivedBases($apiBase, $playerBase) {
    $apiBase = "$apiBase".Trim().TrimEnd('/')
    $playerBase = "$playerBase".Trim().TrimEnd('/')
    if ($apiBase) {
        if ($apiBase.EndsWith('/player')) { $api = $apiBase }
        elseif ($apiBase.EndsWith('/api')) { $api = "$apiBase/player" }
        else { $api = "$apiBase/api/player" }
        $web = $playerBase
        if (-not $web) {
            $web = $api -replace '/api/player$', '' -replace '/player$', ''
        }
        return @{ web = $web; api = $api }
    }
    if (-not $playerBase) {
        # default instance: api on the api box, web shell on tunes
        return @{ web = 'https://tunes.casuconsulto.click'; api = 'https://api.casuconsulto.click/player' }
    }
    $web = $playerBase
    return @{ web = $web; api = "$web/api/player" }
}
$bases = Get-DerivedBases (Get-Config 'LAPLAYA_API_BASE' 'api_base_url' '') `
    (Get-Config 'LAPLAYA_BASE' 'player_base_url' '')
$script:LaplayaBase = $bases.web
$script:LaplayaApi = $bases.api
$script:CacheDir = Get-Config 'LAPLAYA_CACHE_DIR' 'cache_dir' $script:LaplayaDir
$script:LaplayaCache = Join-Path $script:CacheDir 'data-cache.json'
$script:LaplayaStatus = Join-Path $script:CacheDir 'laplaya-status.json'
$script:LaplayaLog = Join-Path $script:CacheDir 'laplaya-daemon.log'
$script:PipeName = Get-Config 'LAPLAYA_PIPE' 'pipe_name' 'laplaya-daemon'
$script:DaemonSid = Get-Config 'LAPLAYA_SESSION_ID' 'session_id' 'desktop-daemon'
$script:DaemonLabel = Get-Config 'LAPLAYA_SESSION_LABEL' 'session_label' 'desktop-daemon'
$script:DaemonClass = Get-Config 'LAPLAYA_SESSION_CLASS' 'session_class' 'desktop'
$script:PollMs = Get-ConfigInt 'LAPLAYA_POLL_MS' 'poll_ms' 2000
$script:HeartbeatMs = Get-ConfigInt 'LAPLAYA_HEARTBEAT_MS' 'heartbeat_ms' 5000
$script:CacheHours = Get-ConfigInt 'LAPLAYA_CACHE_HOURS' 'cache_hours' 24


# returns @{ ok; status; data } -- never throws on http errors,
# callers decide (401 means prompt/re-login at the wrapper layer)
function Invoke-Api($method, $path, $body) {
    $params = @{
        Method = $method
        Uri = "$script:LaplayaApi$($path -replace '^/api/player', '')"
        TimeoutSec = 10
        UseBasicParsing = $true
    }
    if ($null -ne $body) {
        $params.ContentType = 'application/json'
        $params.Body = ($body | ConvertTo-Json -Compress -Depth 6)
    }
    try {
        $data = Invoke-RestMethod @params
        return @{ ok = $true; status = 200; data = $data }
    } catch {
        $status = 0
        if ($_.Exception.Response) {
            $status = [int]$_.Exception.Response.StatusCode
        }
        return @{ ok = $false; status = $status; error = $_.Exception.Message }
    }
}

function Get-Library {
    $stale = $true
    if (Test-Path $script:LaplayaCache) {
        $age = (Get-Date) - (Get-Item $script:LaplayaCache).LastWriteTime
        $stale = $age.TotalHours -ge $script:CacheHours
    }
    if ($stale) {
        try {
            Invoke-WebRequest -Uri "$script:LaplayaBase/data.json" `
                -OutFile $script:LaplayaCache -TimeoutSec 30 -UseBasicParsing
        } catch {
            if (-not (Test-Path $script:LaplayaCache)) { throw }
        }
    }
    return (Get-Content $script:LaplayaCache -Raw -Encoding UTF8 | ConvertFrom-Json)
}

# pure: all query terms must appear in "title artist"
function Filter-Library($data, $query, $cap = 50) {
    $terms = @(("$query".ToLower()) -split '\s+' | Where-Object { $_ })
    $results = @()
    foreach ($t in $data) {
        $hay = "$($t.title) $($t.artist)".ToLower()
        $ok = $true
        foreach ($term in $terms) {
            if (-not $hay.Contains($term)) { $ok = $false; break }
        }
        if ($ok) {
            $results += $t
            if ($results.Count -ge $cap) { break }
        }
    }
    return $results
}

# pure: where "next" lands. returns -1 for stop (end, no repeat).
# $rand is injected (0..1) so shuffle is testable.
function Resolve-NextIndex($count, $index, $repeat, $shuffle, $rand) {
    if ($count -le 0) { return -1 }
    if ($repeat -eq 'one') { return $index }
    if ($shuffle -and $count -gt 1) {
        $n = [int][Math]::Floor($rand * $count)
        if ($n -ge $count) { $n = $count - 1 }
        if ($n -eq $index) { $n = ($n + 1) % $count }
        return $n
    }
    if ($index + 1 -lt $count) { return $index + 1 }
    if ($repeat -eq 'all') { return 0 }
    return -1
}
