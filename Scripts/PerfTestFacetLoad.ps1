#Requires -Version 7.0
<#
.SYNOPSIS
    Lasttest av tallene i filterpanelet. Viser bare planen uten -Run.

.DESCRIPTION
    Svarer på to spørsmål ytelsessuiten ikke kan svare på, fordi den sender ett kall om
    gangen:

      1. Hvor raskt svarer FacetCounts når flere brukere endrer filteret samtidig, og
         hvor mange kall blir avvist eller feiler?
      2. Blir kart og liste tregere imens?

    Testen har to like lange faser. Først måles kart og liste alene. Deretter måles de
    igjen mens brukerne sender kall til FacetCounts. Hver bruker venter på svar, tar en
    pause og sender et nytt filter. Frontend avbryter det forrige kallet når filteret
    endres; det gjør ikke denne testen.

    Filtrene kombinerer de største artsgruppene og kategoriene, pluss to egendefinerte
    områder. De fleste gruppene må derfor telles direkte. Verdiene hentes fra API-et, så
    bare kjøringer mot den samme databasen kan sammenlignes.

    Skriptet skriver ikke til databasen, men legger tung last på den. Det nektes mot alt
    annet enn den lokale maskinen, men vet ikke hvilken database API-et bruker.

.PARAMETER Run
    Kjører testen. Uten denne sendes ingen kall.

.EXAMPLE
    ./Scripts/PerfTestFacetLoad.ps1

.EXAMPLE
    ./Scripts/PerfTestFacetLoad.ps1 -Run -Users 8 -DurationSec 30

.NOTES
    For å sammenligne grenser: start API-et på nytt med en annen verdi, for eksempel
    $env:FacetCount__MaxTotalConcurrency = 3, og kjør med de samme parameterne.

    Kjør hver innstilling minst tre ganger og i vekslende rekkefølge. Én kjøring skiller
    ikke en endring fra støy.
#>

[CmdletBinding()]
param(
    [string] $BaseUrl = 'https://localhost:5088',

    # Antall samtidige brukere av FacetCounts. Køen i API-et har 16 plasser, og 32 kan vente.
    [ValidateRange(1, 64)]
    [int] $Users = 8,

    # Lengden på hver av de to fasene.
    [ValidateRange(5, 120)]
    [int] $DurationSec = 30,

    # Pausen etter hvert svar, også etter et avvist kall.
    [ValidateRange(100, 10000)]
    [int] $ThinkTimeMs = 500,

    [ValidateRange(1, 300)]
    [int] $RequestTimeoutSec = 60,

    [switch] $Run
)

$ErrorActionPreference = 'Stop'
$BaseUrl = $BaseUrl.TrimEnd('/')

if (-not ([uri] $BaseUrl).IsLoopback) {
    throw "Lasttesten kan bare kjøres mot en lokal adresse, ikke $BaseUrl."
}

Write-Host ''
Write-Host 'Lasttest av tallene i filterpanelet' -ForegroundColor Green
Write-Host "  API:        $BaseUrl"
Write-Host "  Fase 1:     kart og liste alene, $DurationSec s"
Write-Host "  Fase 2:     kart og liste, og $Users samtidige brukere av FacetCounts, $DurationSec s"
Write-Host "  Pause:      $ThinkTimeMs ms etter hvert svar"
Write-Host "  Tak:        $RequestTimeoutSec s per kall. Kall som er sendt når en fase slutter, får svare ferdig."

if (-not $Run) {
    Write-Host ''
    Write-Host 'Ingen kall er sendt. Bruk -Run for å kjøre testen.' -ForegroundColor Yellow
    exit 0
}

# Polygonene er de samme som ytelsessuiten bruker.
. (Join-Path $PSScriptRoot 'PerfSuite/Fixtures.ps1')

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.ServerCertificateCustomValidationCallback =
    [System.Net.Http.HttpClientHandler]::DangerousAcceptAnyServerCertificateValidator
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds($RequestTimeoutSec)
# X-CSRF kreves av Duende BFF, også for anonyme kall.
$client.DefaultRequestHeaders.Add('X-CSRF', '1')

$facetUrl = "$BaseUrl/api/Search/FacetCounts" +
    '?dimensions=basisOfRecord,behavior,category,institution,registrationStatus,taxonGroup' +
    '&boolFilters=changedByAnnotation,sensitive,withImages&includeAreas=true'

function Get-LookupItems {
    param([string] $Path)
    return $client.GetStringAsync("$BaseUrl$Path").GetAwaiter().GetResult() | ConvertFrom-Json
}

function Get-Percentile {
    # Nærmeste rang: den minste verdien som minst $Percent prosent er mindre enn eller lik.
    param([double[]] $Values, [int] $Percent)
    if ($Values.Count -eq 0) { return $null }
    $sorted = @($Values | Sort-Object)
    return [int] $sorted[[Math]::Max(0, [int] [Math]::Ceiling($sorted.Count * $Percent / 100) - 1)]
}

# Sender kall etter tur fra $Requests til tiden er ute, og returnerer én rad per kall.
$worker = {
    param($Client, $Requests, [int] $StartIndex, [int] $DurationSec, [int] $PauseMs, $Ready, $Go)

    $null = $Ready.Signal()
    $Go.Wait()

    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $index = $StartIndex
    while ($watch.Elapsed.TotalSeconds -lt $DurationSec) {
        $request = $Requests[$index % $Requests.Count]
        $index++

        $content = [System.Net.Http.StringContent]::new($request.Body, [System.Text.Encoding]::UTF8, 'application/json')
        $response = $null
        $call = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            # PostAsync venter til hele svaret er lest.
            $response = $Client.PostAsync($request.Url, $content).GetAwaiter().GetResult()
            $status = [string] [int] $response.StatusCode
        }
        catch {
            $status = if ($_.Exception.GetBaseException() -is [System.OperationCanceledException] -or
                          $_.Exception.GetBaseException() -is [System.TimeoutException]) { 'TIMEOUT' } else { 'FEIL' }
        }
        finally {
            $call.Stop()
            if ($response) { $response.Dispose() }
            $content.Dispose()
        }

        [PSCustomObject]@{ Name = $request.Name; Status = $status; Ms = $call.Elapsed.TotalMilliseconds }
        Start-Sleep -Milliseconds $PauseMs
    }
}

function Invoke-Phase {
    # Alle arbeiderne er klare før de slippes løs. Ellers ville oppstarten spist av fasen.
    param([object[]] $Probes, [object[]] $FacetRequests, [int] $FacetUsers)

    $workerCount = $Probes.Count + $FacetUsers
    $ready = [System.Threading.CountdownEvent]::new($workerCount)
    $go = [System.Threading.ManualResetEventSlim]::new($false)
    $jobs = @()
    try {
        $jobs += @(foreach ($probe in $Probes) {
            Start-ThreadJob -ThrottleLimit $workerCount -ScriptBlock $worker -ArgumentList $client, @($probe), 0, $DurationSec, 250, $ready, $go
        })
        $jobs += @(for ($user = 0; $user -lt $FacetUsers; $user++) {
            Start-ThreadJob -ThrottleLimit $workerCount -ScriptBlock $worker -ArgumentList $client, $FacetRequests, $user, $DurationSec, $ThinkTimeMs, $ready, $go
        })

        if (-not $ready.Wait([TimeSpan]::FromSeconds(30))) {
            throw 'Arbeiderne ble ikke klare innen 30 sekunder.'
        }
        $go.Set()
        return @($jobs | Receive-Job -Wait -ErrorAction Stop | Select-Object Name, Status, Ms)
    }
    finally {
        # Slipper løs arbeidere som fortsatt venter, så de kan stoppes.
        $go.Set()
        $jobs | Remove-Job -Force
        $ready.Dispose()
        $go.Dispose()
    }
}

function Get-Summary {
    param([object[]] $Rows, [string] $Name, [string] $Phase)

    $all = @($Rows | Where-Object Name -eq $Name)
    $ok = @($all | Where-Object Status -eq '200')
    $times = [double[]] @($ok | ForEach-Object Ms)
    return [PSCustomObject]@{
        Fase      = $Phase
        Endepunkt = $Name
        Kall      = $all.Count
        OK        = $ok.Count
        Avvist    = @($all | Where-Object Status -eq '429').Count
        Feil      = @($all | Where-Object { $_.Status -notin '200', '429' }).Count
        MedianMs  = Get-Percentile -Values $times -Percent 50
        P95Ms     = Get-Percentile -Values $times -Percent 95
        MaksMs    = Get-Percentile -Values $times -Percent 100
    }
}

try {
    # Svaret kan være nøstet, så ForEach-Object pakker ut listene.
    $groups = @(Get-LookupItems '/api/Lookup/TaxonGroups' | ForEach-Object { $_ } |
        Sort-Object observationCount -Descending | Select-Object -First 4)
    $categories = @(Get-LookupItems '/api/Lookup/Categories' | ForEach-Object { $_ } | ForEach-Object { $_.categories } |
        Sort-Object observationCount -Descending | Select-Object -First 3)
    if ($groups.Count -eq 0 -or $categories.Count -eq 0) {
        throw 'Fant ingen artsgrupper eller kategorier i API-et.'
    }

    $filters = @(foreach ($group in $groups) {
        foreach ($category in $categories) {
            @{ taxonGroupIds = @([int] $group.id); categoryIds = @([int] $category.id) }
        }
    })
    $filters += @('tung', 'delt') | ForEach-Object { @{ customAreaWkt = $script:PerfCustomAreas[$_].Wkt } }

    $facetRequests = @($filters | ForEach-Object {
        @{ Name = 'FacetCounts'; Url = $facetUrl; Body = ($_ | ConvertTo-Json -Depth 5 -Compress) }
    })

    # Ingen av disse svarene bufres i API-et, så hvert kall går til databasen.
    $probeFilter = @{ taxonGroupIds = @([int] $groups[0].id); categoryIds = @([int] $categories[0].id) }
    $probes = @(
        @{ Name = 'Kart (LocationCount)'; Url = "$BaseUrl/api/Search/LocationCount"
           Body = ($probeFilter | ConvertTo-Json -Compress) },
        @{ Name = 'Liste (Observation)'; Url = "$BaseUrl/api/Search/Observation"
           Body = (($probeFilter + @{ pageNumber = 1; resultsPerPage = 10 }) | ConvertTo-Json -Compress) }
    )

    # Egendefinerte områder bufres i API-et, og første kall kompilerer spørringene. Ingen
    # av delene skal telle med. Feiler oppvarmingen, er det ingen vits i å måle.
    Write-Host ''
    Write-Host 'Varmer opp ...' -ForegroundColor DarkGray
    foreach ($request in @($probes) + @($facetRequests[0]) + @($facetRequests[-2]) + @($facetRequests[-1])) {
        $content = [System.Net.Http.StringContent]::new($request.Body, [System.Text.Encoding]::UTF8, 'application/json')
        $response = $client.PostAsync($request.Url, $content).GetAwaiter().GetResult()
        $code = [int] $response.StatusCode
        $response.Dispose()
        if ($code -ne 200) { throw "$($request.Name) svarte $code under oppvarmingen." }
    }

    Write-Host 'Fase 1: kart og liste alene ...' -ForegroundColor DarkGray
    $alone = Invoke-Phase -Probes $probes -FacetRequests @() -FacetUsers 0

    Write-Host "Fase 2: med $Users brukere ..." -ForegroundColor DarkGray
    $loaded = Invoke-Phase -Probes $probes -FacetRequests $facetRequests -FacetUsers $Users

    $summary = @(
        foreach ($probe in $probes) {
            Get-Summary -Rows $alone -Name $probe.Name -Phase 'alene'
            Get-Summary -Rows $loaded -Name $probe.Name -Phase 'med last'
        }
        Get-Summary -Rows $loaded -Name 'FacetCounts' -Phase 'med last'
    )

    Write-Host ''
    $summary | Format-Table -AutoSize
    Write-Host 'Tidene gjelder bare kall som svarte 200. Avvist betyr 429, altså full kø.' -ForegroundColor DarkGray
    Write-Host 'Feil er alle andre svar, for eksempel 500 når en telling når tidsgrensen i API-et, og tidsavbrudd i klienten.' -ForegroundColor DarkGray

    $failed = @($loaded + $alone | Where-Object { $_.Status -ne '200' } | Group-Object Name, Status)
    if ($failed.Count -gt 0) {
        Write-Host ''
        Write-Host 'Svar som ikke var 200:' -ForegroundColor Yellow
        $failed | ForEach-Object { Write-Host "  $($_.Name): $($_.Count)" -ForegroundColor Yellow }
    }
}
finally {
    $client.Dispose()
    $handler.Dispose()
}
