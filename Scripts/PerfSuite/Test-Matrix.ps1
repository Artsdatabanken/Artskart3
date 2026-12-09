#Requires -Version 7.0
<#
.SYNOPSIS
    Selvtest av matrisegenereringen. Trygg aa kjoere - roerer verken API eller database.

.DESCRIPTION
    Suiten er verdiloes hvis matrisen er feil. Denne testen bygger syntetiske
    fixtures som ligner det Lookup-endepunktene ville gitt, og kontrollerer at
    casene blir riktige.

    Den finnes fordi to reelle feil slapp gjennom under utviklingen, og begge
    ville gitt maalinger som saa fine ut:

      1. '-is [PSCustomObject]' er sant for tilnaermet alt i PowerShell. Tallet 5
         ble til en tom hashtable og strengen '0301' til @{ Length = 4 }.
         Filterkroppen saa riktig ut i PowerShell, men ble serialisert til
         {"categoryIds":{}} - og API-et filtrerte paa ingenting. Vi ville maalt
         ufiltrerte spoerringer og trodd kombinasjonene var raske.

      2. En funksjon som returnerer @(11) pakker ut lista til skalaren 11.
         "taxonIds": 11 binder ikke til int[] i System.Text.Json.

    Kjoer denne etter endringer i Fixtures.ps1 eller Cases.ps1.

.EXAMPLE
    ./Scripts/PerfSuite/Test-Matrix.ps1
#>

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'PerfLib.psm1') -Force
. (Join-Path $PSScriptRoot 'Fixtures.ps1')
. (Join-Path $PSScriptRoot 'Cases.ps1')
. (Join-Path $PSScriptRoot 'Kartverket.ps1')

$feilTotalt = 0

function Assert-Perf {
    param([string] $Navn, [bool] $Betingelse, [string] $Detalj)

    if ($Betingelse) {
        Write-Host ("  {0,-28} OK" -f $Navn) -ForegroundColor DarkGray
    }
    else {
        Write-Host ("  {0,-28} FEIL {1}" -f $Navn, $Detalj) -ForegroundColor Red
        $script:feilTotalt++
    }
}

# ---------------------------------------------------------------------------
# Syntetiske fixtures
# ---------------------------------------------------------------------------

function New-FakeDimension {
    param([string] $Name, [string] $Field, [switch] $AsString)

    $mk = {
        param($v)
        if ($AsString) { @{ $Field = @("$v") } } else { @{ $Field = @([int]$v) } }
    }.GetNewClosure()

    New-PerfDimension -Name $Name -Tiers @(
        New-PerfTier -Key "$Name`:tung"  -Role 'tung'  -Label "$Name tung"  -Filter (& $mk 1)
        New-PerfTier -Key "$Name`:lett"  -Role 'lett'  -Label "$Name lett"  -Filter (& $mk 2)
        New-PerfTier -Key "$Name`:annen" -Role 'annen' -Label "$Name annen" -Filter (& $mk 3)
    )
}

$dims = @(
    (New-PerfDimension -Name 'takson' -Tiers @(
        New-PerfTier -Key 'takson:Order'    -Role 'tung'  -Label 'Passeriformes' -Filter @{ taxonIds = @(11) }
        New-PerfTier -Key 'takson:Species'  -Role 'annen' -Label 'Larus'         -Filter @{ taxonIds = @(22) }
        New-PerfTier -Key 'takson:art-lett' -Role 'lett'  -Label 'Sjelden art'   -Filter @{ taxonIds = @(99) }
    )),
    (New-FakeDimension 'taksongruppe' 'taxonGroupIds'),
    # Med et «Velg alle»-nivaa, fordi reise:roedlista-uten-tyngste bruker det.
    (New-PerfDimension -Name 'kategori' -Tiers @(
        New-PerfTier -Key 'kategori:tung'           -Role 'tung'  -Label 'kategori tung'  -Filter @{ categoryIds = @(1) }
        New-PerfTier -Key 'kategori:lett'           -Role 'lett'  -Label 'kategori lett'  -Filter @{ categoryIds = @(2) }
        New-PerfTier -Key 'kategori:annen'          -Role 'annen' -Label 'kategori annen' -Filter @{ categoryIds = @(3) }
        New-PerfTier -Key 'kategori:alle-roedliste-uten-tyngste' -Role 'annen' -Label 'Rødliste: alle unntatt tung' -Filter @{ categoryIds = @(2, 3) }
    )),
    # Med ett flerverdi-nivaa, fordi matrikkel-laget bruker det.
    (New-PerfDimension -Name 'institusjon' -Tiers @(
        New-PerfTier -Key 'institusjon:tung'         -Role 'tung'  -Label 'institusjon tung'  -Filter @{ organizationIds = @(1) }
        New-PerfTier -Key 'institusjon:lett'         -Role 'lett'  -Label 'institusjon lett'  -Filter @{ organizationIds = @(2) }
        New-PerfTier -Key 'institusjon:annen'        -Role 'annen' -Label 'institusjon annen' -Filter @{ organizationIds = @(3) }
        New-PerfTier -Key 'institusjon:x2-tung-lett' -Role 'annen' -Label 'tung + lett'       -Filter @{ organizationIds = @(1, 2) }
    )),
    (New-FakeDimension 'funntype'     'basisOfRecordIds'),
    (New-FakeDimension 'atferd'       'behaviorIds'),
    # Med et mange-nivaa, fordi skjult-laget bruker det.
    (New-PerfDimension -Name 'fylke' -Tiers @(
        New-PerfTier -Key 'fylke:tung'  -Role 'tung'  -Label 'fylke tung'  -Filter @{ countyIds = @('1') }
        New-PerfTier -Key 'fylke:lett'  -Role 'lett'  -Label 'fylke lett'  -Filter @{ countyIds = @('2') }
        New-PerfTier -Key 'fylke:annen' -Role 'annen' -Label 'fylke annen' -Filter @{ countyIds = @('3') }
        New-PerfTier -Key 'fylke:mange' -Role 'annen' -Label '8 tyngste'   -Filter @{ countyIds = @('1', '2', '3') }
    )),
    (New-FakeDimension 'verneomraade' 'restrictedAreaIds' -AsString),
    (New-FakeDimension 'havomraade'   'oceanAreaIds'      -AsString),
    (New-FakeDimension 'datasett'     'datasetOrgIds'),
    (New-FakeDimension 'prosjekt'     'projectOrgIds'),
    (New-PerfDimension -Name 'kommune' -Tiers @(
        New-PerfTier -Key 'kommune:tung'  -Role 'tung'  -Label 'Oslo'        -Filter @{ municipalityIds = @('0301') }
        New-PerfTier -Key 'kommune:lett'  -Role 'lett'  -Label 'Utsira'      -Filter @{ municipalityIds = @('1151') }
        New-PerfTier -Key 'kommune:mange' -Role 'annen' -Label '15 tyngste'  -Filter @{ municipalityIds = @('0301', '1103', '5001') }
    )),
    (New-PerfDimension -Name 'katalognr' -Tiers @(
        New-PerfTier -Key 'katalognr:tung' -Role 'tung' -Label '12345' -Filter @{ observationIds = @(1, 2, 3) }
    )),
    (New-PerfDimension -Name 'regstatus' -Tiers @(
        New-PerfTier -Key 'regstatus:tung' -Role 'tung' -Label 'paavist'      -Filter @{ registrationStatusId = 1 }
        New-PerfTier -Key 'regstatus:lett' -Role 'lett' -Label 'ikke paavist' -Filter @{ registrationStatusId = 2 }
    )),
    (New-PerfDimension -Name 'bilder' -Tiers @(
        New-PerfTier -Key 'bilder:lett' -Role 'lett' -Label 'med bilder'  -Filter @{ withImages = $true }
        New-PerfTier -Key 'bilder:tung' -Role 'tung' -Label 'uten bilder' -Filter @{ withImages = $false }
    )),
    (New-PerfDimension -Name 'annotering' -Tiers @(
        New-PerfTier -Key 'annotering:lett' -Role 'lett' -Label 'endret av annotering'      -Filter @{ changedByAnnotation = $true }
        New-PerfTier -Key 'annotering:tung' -Role 'tung' -Label 'ikke endret av annotering' -Filter @{ changedByAnnotation = $false }
    )),
    (New-PerfDimension -Name 'skjulte' -Tiers @(
        New-PerfTier -Key 'skjulte:lett' -Role 'lett' -Label 'kun skjulte funn'         -Filter @{ hiddenObservations = 'Only' }
        New-PerfTier -Key 'skjulte:tung' -Role 'tung' -Label 'alle funn, ogsaa skjulte' -Filter @{ hiddenObservations = 'Include' }
    )),
    (New-PerfDimension -Name 'sensitivitet' -Tiers @(
        New-PerfTier -Key 'sensitivitet:lett' -Role 'lett' -Label 'sensitive funn'      -Filter @{ sensitive = $true }
        New-PerfTier -Key 'sensitivitet:tung' -Role 'tung' -Label 'ikke sensitive funn' -Filter @{ sensitive = $false }
    )),
    (New-PerfDimension -Name 'artsbestemmelse' -Tiers @(
        New-PerfTier -Key 'artsbestemmelse:lett' -Role 'lett' -Label 'usikker artsbestemmelse' -Filter @{ uncertainIdentification = $true }
        New-PerfTier -Key 'artsbestemmelse:tung' -Role 'tung' -Label 'sikker artsbestemmelse'  -Filter @{ uncertainIdentification = $false }
    )),
    (New-PerfDimension -Name 'opprinnelse' -Tiers @(
        New-PerfTier -Key 'opprinnelse:lett' -Role 'lett' -Label 'innfoert forekomst' -Filter @{ introduced = $true }
        New-PerfTier -Key 'opprinnelse:tung' -Role 'tung' -Label 'naturlig forekomst' -Filter @{ introduced = $false }
    )),
    (New-PerfDimension -Name 'periode' -Tiers @(
        New-PerfTier -Key 'periode:tung' -Role 'tung' -Label '1970-2026' -Filter @{ period = @{ from = 1970; to = 2026 } }
        New-PerfTier -Key 'periode:lett' -Role 'lett' -Label '2023-2024' -Filter @{ period = @{ from = 2023; to = 2024 } }
    )),
    (New-PerfDimension -Name 'koordpresisjon' -Tiers @(
        New-PerfTier -Key 'koordpresisjon:tung' -Role 'tung' -Label 'vid'    -Filter @{ coordinatePrecision = @{ from = 0; to = 10000 } }
        New-PerfTier -Key 'koordpresisjon:lett' -Role 'lett' -Label 'presis' -Filter @{ coordinatePrecision = @{ from = 0; to = 10 } }
    ))
)

# Rundtur via JSON — det er slik fixtures faktisk leses inn i en ekte kjoering,
# og det er der de to feilene over oppsto.
$fixtures = [PSCustomObject]@{
    createdUtc = 'test'; baseUrl = 'https://localhost:5088'
    dimensions = $dims;  envelopes = $script:PerfEnvelopes
    matrikkel  = (New-PerfCadastralDimension)
    historisk  = (New-PerfHistoricalAreaDimension)
    egendefinert = (New-PerfCustomAreaDimension)
    skjult     = (New-PerfHiddenDimension)
    sjelden    = (New-PerfRarePairDimension)
} | ConvertTo-Json -Depth 12 | ConvertFrom-Json

# ---------------------------------------------------------------------------
# Stoerrelse
# ---------------------------------------------------------------------------

Write-Host "`nMatrisestoerrelse ($($fixtures.dimensions.Count) dimensjoner):" -ForegroundColor Cyan

# Maalingene kan ikke lenger regnes ut som case x endepunkt: hvert endepunkt kan
# snevre inn hvilke case det gjelder for. Vi teller det samme veien Run.ps1 gjoer.
function Measure-PerfMatrixSize {
    param($Cases, $Endpoints)
    $filterCases = @($Cases | Where-Object Layer -ne 'oppslag')
    $n = @($Cases | Where-Object Layer -eq 'oppslag').Count
    foreach ($ep in $Endpoints) {
        $n += @($filterCases | Where-Object { Test-PerfEndpointRunsCase -Endpoint $ep -Case $_ }).Count
    }
    return $n
}

foreach ($level in @('Quick', 'Standard', 'Full')) {
    $c   = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level)
    $eps = @(New-PerfEndpointMatrix -Level $level -Envelopes $fixtures.envelopes)

    Write-Host ("  {0,-9} {1,4} case x {2,2} endepunkt = {3,5} maalinger  ({4})" -f `
        $level, $c.Count, $eps.Count, (Measure-PerfMatrixSize -Cases $c -Endpoints $eps),
        ((@($c | Group-Object Layer | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', ')))
}

# Per endepunkt paa Full — det er her et feilstavet utsnittsnavn eller en
# CaseKeys-liste som ikke treffer noe ville vist seg som en tom kolonne.
$fullCases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level 'Full')
$fullEps   = @(New-PerfEndpointMatrix -Level 'Full' -Envelopes $fixtures.envelopes)
$fullFilter = @($fullCases | Where-Object Layer -ne 'oppslag')
Write-Host "`nMaalinger per endepunkt (Full):" -ForegroundColor Cyan
foreach ($ep in $fullEps) {
    $n = @($fullFilter | Where-Object { Test-PerfEndpointRunsCase -Endpoint $ep -Case $_ }).Count
    Write-Host ("  {0,-28} {1,5}" -f "$($ep.Endpoint)/$($ep.Variant)", $n)
}

# ---------------------------------------------------------------------------
# Kontroller
# ---------------------------------------------------------------------------

Write-Host "`nMatrise:" -ForegroundColor Cyan

$cases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level 'Full')

$dupes = @($cases | Group-Object CaseKey | Where-Object Count -gt 1)
Assert-Perf 'Unike case-noekler' ($dupes.Count -eq 0) "$($dupes.Count) duplikater"

# Determinisme er ikke kosmetikk: uten den kan ikke kjoering N sammenlignes med N-1.
$igjen = @(New-PerfCaseMatrix -Fixtures $fixtures -Level 'Full')
Assert-Perf 'Deterministisk' ((@($cases.CaseKey) -join '|') -eq (@($igjen.CaseKey) -join '|')) 'matrisen varierer'

$annen = @(New-PerfCaseMatrix -Fixtures $fixtures -Level 'Full' -Seed 12345)
$t1 = @($cases | Where-Object Layer -eq 'trippel').CaseKey -join '|'
$t2 = @($annen | Where-Object Layer -eq 'trippel').CaseKey -join '|'
Assert-Perf 'Seed paavirker tripler' ($t1 -ne $t2) 'utvalget endret seg ikke'

$dekket = @($cases | Where-Object Layer -eq 'enkelt' |
    ForEach-Object { $_.Dimensions } | Where-Object { $_ } | Sort-Object -Unique)
Assert-Perf 'Alle dimensjoner dekket' ($dekket.Count -eq $fixtures.dimensions.Count) `
    "$($dekket.Count) av $($fixtures.dimensions.Count)"

$reiser = @($cases | Where-Object Layer -eq 'reise')
Assert-Perf 'Brukerreiser bygget' ($reiser.Count -eq 9) "$($reiser.Count) av 9"

# ---------------------------------------------------------------------------
# Filterkropper
# ---------------------------------------------------------------------------

Write-Host "`nFilterkropper:" -ForegroundColor Cyan

$filterCases = @($cases | Where-Object Layer -ne 'oppslag')

# Et sjeldent par er ett nivaa med to felt, se Sjelden under.
$feil = @($filterCases | Where-Object Layer -ne 'sjelden' | Where-Object {
    $ant = if ($_.Dimensions) { @($_.Dimensions -split ',').Count } else { 0 }
    $null -eq $_.Filter -or $_.Filter.Keys.Count -ne $ant
})
Assert-Perf 'Ett felt per dimensjon' ($feil.Count -eq 0) "$($feil.Count) case"

$feil = @($filterCases | Where-Object { $_.Layer -ne 'reise' } | Where-Object {
    $d = @($_.CaseKey -split '\+' | ForEach-Object { ($_ -split ':')[0] })
    @($d | Sort-Object -Unique).Count -ne $d.Count
})
Assert-Perf 'Ingen dobbel dimensjon' ($feil.Count -eq 0) "$($feil.Count) case"

# Fanget feil 1: tall og strenger som ble til objekter.
$feil = @($filterCases | Where-Object {
    $json = $_.Filter | ConvertTo-Json -Depth 8 -Compress
    $json -match '"Length"' -or $json -match ':\{\}' -or $json -match ':\[\]'
})
Assert-Perf 'JSON uten tomme objekter' ($feil.Count -eq 0) `
    "$($feil.Count) case, f.eks. $(@($feil)[0].CaseKey)"

# Fanget feil 2: ett-elements lister som ble skalarer.
$arrayFelt = @('taxonIds', 'taxonGroupIds', 'categoryIds', 'organizationIds', 'municipalityIds',
               'countyIds', 'restrictedAreaIds', 'oceanAreaIds', 'behaviorIds', 'basisOfRecordIds',
               'observationIds', 'cadastralUnitIds', 'historicalAreaIds')
$feil = 0
foreach ($c in $filterCases) {
    foreach ($felt in $arrayFelt) {
        if (-not $c.Filter.ContainsKey($felt)) { continue }
        $json = @{ $felt = $c.Filter[$felt] } | ConvertTo-Json -Depth 8 -Compress
        if ($json -notmatch "`"$felt`":\[") { $feil++ }
    }
}
Assert-Perf 'Arrayfelt er arrayer' ($feil -eq 0) "$feil felt"

# Endepunktets pageNumber/envelope skal ikke bli liggende igjen i casens filter
# og lekke videre til neste endepunkt.
$eps  = @(New-PerfEndpointMatrix -Level 'Full' -Envelopes $fixtures.envelopes)
$case = @($cases | Where-Object Layer -eq 'par')[0]
$foer = $case.Filter | ConvertTo-Json -Compress -Depth 6
foreach ($ep in $eps) {
    $body = @{}
    foreach ($k in $case.Filter.Keys) { $body[$k] = $case.Filter[$k] }
    foreach ($k in $ep.Extra.Keys)    { $body[$k] = $ep.Extra[$k] }
}
Assert-Perf 'Ingen lekkasje i kroppen' (($case.Filter | ConvertTo-Json -Compress -Depth 6) -eq $foer) 'filteret ble mutert'

# ---------------------------------------------------------------------------
# Lokasjonsutsnittene
# ---------------------------------------------------------------------------

Write-Host "`nLokasjonsutsnitt:" -ForegroundColor Cyan

$filterCases = @($cases | Where-Object Layer -ne 'oppslag')

# Et endepunkt uten case maaler ingenting. Det skjer stille hvis et utsnittsnavn
# er feilstavet (Write-Warning i matrisen) eller CaseKeys peker paa case som ikke
# finnes — begge ville bare gitt faerre tall i rapporten, ikke en feilmelding.
$tomme = @()
foreach ($ep in $eps) {
    $n = @($filterCases | Where-Object { Test-PerfEndpointRunsCase -Endpoint $ep -Case $_ }).Count
    if ($n -eq 0) { $tomme += "$($ep.Endpoint)/$($ep.Variant)" }
}
Assert-Perf 'Alle endepunkter maaler noe' ($tomme.Count -eq 0) ($tomme -join ', ')

# Frontend henter lokasjoner foerst fra zoom 11, der utsnittet er hoeyst 185 x 103 km.
# Stoerre utsnitt faar bare filtre med hoeyst 10 000 lokasjoner, i direkte klustering.
# Et bredt filter i et stort utsnitt er en kallform som ikke finnes — det var feilen
# med de gamle norge- og trondelag-utsnittene. Litt slakk for at utsnittene er
# hentet fra kartet for haand.
$maksBredde = 190000
$maksHoyde  = 110000
$direkteKeys = @(Get-PerfDirectClusterCaseKeys)
$forStore = @()
foreach ($level in @('Quick', 'Standard', 'Full')) {
    $lvlCases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level | Where-Object Layer -ne 'oppslag')
    foreach ($ep in @(New-PerfEndpointMatrix -Level $level -Envelopes $fixtures.envelopes | Where-Object { $_.Extra.envelope })) {
        $e = $ep.Extra.envelope
        $b = $e.maxX - $e.minX
        $h = $e.maxY - $e.minY
        if ($b -le $maksBredde -and $h -le $maksHoyde) { continue }
        $brede = @($lvlCases | Where-Object { (Test-PerfEndpointRunsCase -Endpoint $ep -Case $_) -and $direkteKeys -notcontains $_.CaseKey })
        if (-not $ep.CaseKeys -or $brede.Count -gt 0) {
            $forStore += "$level $($ep.Endpoint)/$($ep.Variant) ($([int]($b/1000)) x $([int]($h/1000)) km)"
        }
    }
}
Assert-Perf 'Store utsnitt bare med direkte klustering' ($forStore.Count -eq 0) ($forStore -join ', ')

# LocationCount skal IKKE ha utsnitt. Frontend kaller det uten envelope, saa en
# envelope her ville gjort maalingen til en kallform som ikke finnes i produksjon
# - og den ville dessuten vaert langt billigere enn den ekte landsdekkende
# spoerringen, slik at endepunktet saa raskere ut enn det er.
$medUtsnitt = @($eps | Where-Object { $_.Endpoint -eq 'LocationCount' -and $_.Extra.envelope } |
                ForEach-Object Variant)
Assert-Perf 'LocationCount kjoerer uten utsnitt' ($medUtsnitt.Count -eq 0) ($medUtsnitt -join ', ')

# LocationPolygons skal kjoere paa noeyaktig samme utsnitt som Locations. Ellers
# kan ikke en regresjon plasseres: ligger den i lokasjonssoeket eller i
# polygonhentingen?
$locV  = @($eps | Where-Object Endpoint -eq 'Locations'        | ForEach-Object Variant | Sort-Object)
$polyV = @($eps | Where-Object Endpoint -eq 'LocationPolygons' | ForEach-Object Variant | Sort-Object)
Assert-Perf 'LocationPolygons foelger Locations' (($locV -join ',') -eq ($polyV -join ',')) `
    "Locations: $($locV -join ','); Polygons: $($polyV -join ',')"

# Samme gating paa begge — ellers maaler de to endepunktene ulike case og kan
# ikke sammenlignes case for case.
$ulik = @()
foreach ($v in $locV) {
    $a = @($eps | Where-Object { $_.Endpoint -eq 'Locations'        -and $_.Variant -eq $v })[0]
    $b = @($eps | Where-Object { $_.Endpoint -eq 'LocationPolygons' -and $_.Variant -eq $v })[0]
    if ((($a.Layers -join ',') -ne ($b.Layers -join ',')) -or
        (($a.CaseKeys -join ',') -ne ($b.CaseKeys -join ','))) { $ulik += $v }
}
Assert-Perf 'Samme gating paa begge lokasjonsendepunkter' ($ulik.Count -eq 0) ($ulik -join ', ')

# CaseKeys-listene maa treffe ekte case. En skrivefeil her ville bare gitt
# faerre maalinger, i stillhet.
$alleKeys = @($cases.CaseKey)
$ukjente  = @()
foreach ($ep in @($eps | Where-Object { $_.CaseKeys })) {
    foreach ($k in $ep.CaseKeys) { if ($alleKeys -notcontains $k) { $ukjente += $k } }
}
$ukjente = @($ukjente | Sort-Object -Unique)
Assert-Perf 'CaseKeys peker paa ekte case' ($ukjente.Count -eq 0) ($ukjente -join ', ')

# ---------------------------------------------------------------------------
# Matrikkelenhetene
# ---------------------------------------------------------------------------

Write-Host "`nMatrikkel:" -ForegroundColor Cyan

$matrikkelCase = @($cases | Where-Object Layer -eq 'matrikkel')
Assert-Perf 'Matrikkel-laget bygget' ($matrikkelCase.Count -eq 20) "$($matrikkelCase.Count) av 20"

$quickMatrikkel = @(New-PerfCaseMatrix -Fixtures $fixtures -Level 'Quick' | Where-Object Layer -eq 'matrikkel')
Assert-Perf 'Quick har tung og lett' ($quickMatrikkel.Count -eq 2) "$($quickMatrikkel.Count) case"

# Kom matrikkelen inn i parene eller utvalgene, ville case-noeklene for alle de
# andre casene endret seg, og ingen gammel baseline vaert sammenlignbar. Historisk-
# og egendefinert-laget er haandplukket som dette, og har case med matrikkel.
$lekket = @($cases | Where-Object { $_.Layer -notin 'matrikkel', 'historisk', 'egendefinert' -and $_.Filter -and $_.Filter.ContainsKey('cadastralUnitIds') })
Assert-Perf 'Matrikkel bare i eget lag' ($lekket.Count -eq 0) "$($lekket.Count) case, f.eks. $(@($lekket)[0].CaseKey)"

# Eiendommene ligger i oslo-utsnittet. Andre utsnitt ville maalt et tomt svar,
# og med matrikkel i filteret gaar selv det til databasen.
foreach ($level in @('Standard', 'Full')) {
    $lvlCases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level | Where-Object Layer -eq 'matrikkel')
    $lvlEps   = @(New-PerfEndpointMatrix -Level $level -Envelopes $fixtures.envelopes | Where-Object { $_.Extra.envelope })
    $utsnitt  = @($lvlEps | Where-Object { $ep = $_; @($lvlCases | Where-Object { Test-PerfEndpointRunsCase -Endpoint $ep -Case $_ }).Count -gt 0 } |
                  ForEach-Object Variant | Sort-Object -Unique)
    Assert-Perf "Matrikkel bare paa oslo ($level)" (($utsnitt -join ',') -eq 'oslo') "kjoerer paa: $($utsnitt -join ', ')"
}

$oppslagMatrikkel = @($cases | Where-Object CaseKey -eq 'oppslag:matrikkel')
Assert-Perf 'Oppslag for matrikkel' ($oppslagMatrikkel.Count -eq 1 -and $oppslagMatrikkel[0].LookupPath -like '/api/Lookup/CadastralUnit?id=*') `
    'mangler eller feil sti'

# Et manglende opptak gir 500 fra stubben og feilede maalinger midt i en lang
# kjoering. Bedre aa se det her.
$ider = @($script:PerfCadastralUnits.Values | ForEach-Object { $_.Ids } | Sort-Object -Unique)
$utenOpptak = @($ider | Where-Object { -not (Test-Path (Get-PerfKartverketFile -Id $_)) })
Assert-Perf 'Opptak for alle eiendommer' ($utenOpptak.Count -eq 0) "mangler $($utenOpptak -join ', ') - kjoer Record-Kartverket.ps1"

# Stubben selv, paa en egen port. Roerer bare localhost.
$testPort = 5197
$hent = {
    param($id)
    $url = "http://localhost:$testPort/geokoding?matrikkelnummer=$([uri]::EscapeDataString($id))&omrade=true&utkoordsys=25833"
    try { $r = Invoke-WebRequest -Uri $url -TimeoutSec 5 -SkipHttpErrorCheck; @{ Status = [int]$r.StatusCode; Body = $r.Content } }
    catch { @{ Status = -1; Body = $_.Exception.Message } }
}

$startet = Start-PerfKartverketStub -Port $testPort
Assert-Perf 'Stubben starter' $startet "port $testPort"
if ($startet) {
    $tung = @($script:PerfCadastralUnits.tung.Ids)[0]
    $svar = & $hent $tung
    $forventet = Get-Content (Get-PerfKartverketFile -Id $tung) -Raw
    Assert-Perf 'Svarer med opptaket' ($svar.Status -eq 200 -and $svar.Body -eq $forventet) "status $($svar.Status)"

    $svar = & $hent $script:PerfKartverketSentinel
    Assert-Perf 'Kjenner kontrollnummeret' ($svar.Status -eq 200 -and $svar.Body -match 'Polygon') "status $($svar.Status)"

    $svar = & $hent '0301-1/1'
    Assert-Perf 'Uten opptak gir 500' ($svar.Status -eq 500) "status $($svar.Status)"

    Stop-PerfKartverketStub
    $svar = & $hent $tung
    Assert-Perf 'Stopper' ($svar.Status -eq -1) "svarte fortsatt med $($svar.Status)"
}

# ---------------------------------------------------------------------------
# Historiske omraader
# ---------------------------------------------------------------------------

Write-Host "`nHistoriske omraader:" -ForegroundColor Cyan

$historiskCase = @($cases | Where-Object Layer -eq 'historisk')
Assert-Perf 'Historisk-laget bygget' ($historiskCase.Count -eq 17) "$($historiskCase.Count) av 17"

$quickHistorisk = @(New-PerfCaseMatrix -Fixtures $fixtures -Level 'Quick' | Where-Object Layer -eq 'historisk')
Assert-Perf 'Quick har tung og lett' ($quickHistorisk.Count -eq 2) "$($quickHistorisk.Count) case"

# Samme grunn som for matrikkelen: case-noeklene til de andre lagene skal staa.
# Egendefinert- og skjult-laget er haandplukket som dette, og har ett case hver med
# et historisk omraade.
$lekket = @($cases | Where-Object { $_.Layer -notin 'historisk', 'egendefinert', 'skjult', 'fasett' -and $_.Filter -and $_.Filter.ContainsKey('historicalAreaIds') })
Assert-Perf 'Historisk bare i eget lag' ($lekket.Count -eq 0) "$($lekket.Count) case, f.eks. $(@($lekket)[0].CaseKey)"

foreach ($level in @('Standard', 'Full')) {
    $lvlCases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level | Where-Object Layer -eq 'historisk')
    $lvlEps   = @(New-PerfEndpointMatrix -Level $level -Envelopes $fixtures.envelopes | Where-Object { $_.Extra.envelope })
    $utsnitt  = @($lvlEps | Where-Object { $ep = $_; @($lvlCases | Where-Object { Test-PerfEndpointRunsCase -Endpoint $ep -Case $_ }).Count -gt 0 } |
                  ForEach-Object Variant | Sort-Object -Unique)
    Assert-Perf "Historisk bare paa oslo ($level)" (($utsnitt -join ',') -eq 'oslo') "kjoerer paa: $($utsnitt -join ', ')"
}

$oppslagOmraade = @($cases | Where-Object CaseKey -eq 'oppslag:omraadesoek')
Assert-Perf 'Oppslag for omraadesoek' ($oppslagOmraade.Count -eq 1 -and $oppslagOmraade[0].LookupPath -like '/api/Lookup/Areas/Search?search=*') `
    'mangler eller feil sti'

# Sjekken foer maalingen, mot et falskt API. Invoke-PerfApi i skriptets scope
# skygger for modulens, saa Test-PerfHistoricalAreas kaller denne.
$script:falskeOmraader = @{}
$script:falskeTreff    = @{}
function Invoke-PerfApi {
    param([string] $Path, [string] $Method, [object] $Body, [int] $TimeoutSec)
    if ($Path -match '^/api/Lookup/Areas/(\d+)$') {
        $omraade = $script:falskeOmraader[[int]$Matches[1]]
        if (-not $omraade) { throw 'Not Found' }
        return $omraade
    }
    if ($Path -match '^/api/Lookup/Areas/Search\?search=([^&]+)') {
        return ,@($script:falskeTreff[[uri]::UnescapeDataString($Matches[1])])
    }
    throw "uventet sti $Path"
}

function Set-FalskeOmraader {
    param([switch] $UtenLokasjoner, [int] $FeilFid)
    $script:falskeOmraader = @{}
    $script:falskeTreff    = @{}
    foreach ($omraade in @($script:PerfHistoricalAreas.Values | ForEach-Object { $_.Areas })) {
        $fid = if ($omraade.Id -eq $FeilFid) { '9999' } else { $omraade.Fid }
        $svar = [PSCustomObject]@{ id = $omraade.Id; fid = $fid; name = "omraade $($omraade.Id)"; isCurrent = $false }
        $script:falskeOmraader[$omraade.Id] = $svar
        $script:falskeTreff[$svar.name] = if ($UtenLokasjoner -and $omraade.Id -eq 244) { @() } else { @($svar) }
    }
}

Set-FalskeOmraader
Assert-Perf 'Sjekk: alt paa plass' (Test-PerfHistoricalAreas 6>$null) 'avviste et gyldig oppsett'

Set-FalskeOmraader -UtenLokasjoner
Assert-Perf 'Sjekk: uten lokasjoner' (-not (Test-PerfHistoricalAreas 6>$null)) 'godtok et omraade uten lokasjoner'

Set-FalskeOmraader -FeilFid 663
Assert-Perf 'Sjekk: annen Fid' (-not (Test-PerfHistoricalAreas 6>$null)) 'godtok feil omraade'

Remove-Item Function:\Invoke-PerfApi

# ---------------------------------------------------------------------------
# Egendefinerte omraader
# ---------------------------------------------------------------------------

Write-Host "`nEgendefinert:" -ForegroundColor Cyan

$egendefinertCase = @($cases | Where-Object Layer -eq 'egendefinert')
Assert-Perf 'Egendefinert-laget bygget' ($egendefinertCase.Count -eq 24) "$($egendefinertCase.Count) av 24"

$quick = @(New-PerfCaseMatrix -Fixtures $fixtures -Level 'Quick')
$quickEgendefinert = @($quick | Where-Object Layer -eq 'egendefinert')
Assert-Perf 'Quick har tung og delt' ($quickEgendefinert.Count -eq 2) "$($quickEgendefinert.Count) case"

# Samme grunn som for matrikkelen: et polygon i parene ville endret alle noeklene.
# Fasett-laget har egne nøkler.
$lekket = @($cases | Where-Object { $_.Layer -notin 'egendefinert', 'fasett' -and $_.Filter -and $_.Filter.ContainsKey('customAreaWkt') })
Assert-Perf 'Egendefinert bare i eget lag' ($lekket.Count -eq 0) "$($lekket.Count) case, f.eks. $(@($lekket)[0].CaseKey)"

# Polygonene ligger i oslo-utsnittet, som eiendommene.
foreach ($level in @('Standard', 'Full')) {
    $lvlCases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level | Where-Object Layer -eq 'egendefinert')
    $lvlEps   = @(New-PerfEndpointMatrix -Level $level -Envelopes $fixtures.envelopes | Where-Object { $_.Extra.envelope })
    $utsnitt  = @($lvlEps | Where-Object { $ep = $_; @($lvlCases | Where-Object { Test-PerfEndpointRunsCase -Endpoint $ep -Case $_ }).Count -gt 0 } |
                  ForEach-Object Variant | Sort-Object -Unique)
    Assert-Perf "Egendefinert bare paa oslo ($level)" (($utsnitt -join ',') -eq 'oslo') "kjoerer paa: $($utsnitt -join ', ')"
}

# Ett oppslag per polygon, pluss ett over grensen. POST med polygonet, én kjoering, og
# foer soekene: oppslaget bufres, saa en senere eller gjentatt maaling ville maalt bufferen.
$oppslagEgendefinert = @($cases | Where-Object CaseKey -like 'oppslag:egendefinert-*')
Assert-Perf 'Oppslag per polygon og for stort' ($oppslagEgendefinert.Count -eq ($script:PerfCustomAreas.Count + 1)) `
    "$($oppslagEgendefinert.Count) av $($script:PerfCustomAreas.Count + 1)"
$feil = @($oppslagEgendefinert | Where-Object {
    $_.Layer -ne 'oppslag' -or $_.LookupPath -ne '/api/Lookup/CustomArea' -or $_.LookupBody.wkt -notlike 'POLYGON((*' -or $_.LookupRuns -ne 1
})
Assert-Perf 'Oppslagene er POST med polygon, én gang' ($feil.Count -eq 0) "$($feil.Count) feil, f.eks. $(@($feil)[0].CaseKey)"
$noekler = @($cases.CaseKey)
$sisteOppslag = [Math]::Max(0, @($oppslagEgendefinert | ForEach-Object { [array]::IndexOf($noekler, $_.CaseKey) } | Measure-Object -Maximum).Maximum)
$foersteSoek  = @($egendefinertCase | ForEach-Object { [array]::IndexOf($noekler, $_.CaseKey) } | Measure-Object -Minimum).Minimum
Assert-Perf 'Oppslagene foer soekene' ($sisteOppslag -lt $foersteSoek) "siste oppslag $sisteOppslag, foerste soek $foersteSoek"
$quickOppslag = @($quick | Where-Object CaseKey -like 'oppslag:egendefinert-*')
Assert-Perf 'Quick har tre oppslag' ($quickOppslag.Count -eq 3) "$($quickOppslag.Count) oppslag"

# Et polygon som ikke er lukket, avvises av API-et med 400, og hele laget maaler feil.
$aapne = @(@($script:PerfCustomAreas.Values) + @($script:PerfCustomAreaTooLarge) | Where-Object {
    $punkter = @(($_.Wkt -replace '^POLYGON\(\(|\)\)$', '') -split ',')
    $punkter[0].Trim() -ne $punkter[-1].Trim() -or $punkter.Count -lt 4
} | ForEach-Object Label)
Assert-Perf 'Polygonene er lukket' ($aapne.Count -eq 0) ($aapne -join ', ')

# ---------------------------------------------------------------------------
# Skjulte funn
# ---------------------------------------------------------------------------

Write-Host "`nSkjult:" -ForegroundColor Cyan

$skjultCase = @($cases | Where-Object Layer -eq 'skjult')
Assert-Perf 'Skjult-laget bygget' ($skjultCase.Count -eq 9) "$($skjultCase.Count) av 9"

$quickSkjult = @($quick | Where-Object Layer -eq 'skjult')
Assert-Perf 'Quick har kun skjulte, alene og med mange fylker' ($quickSkjult.Count -eq 2) "$($quickSkjult.Count) case"

# Noeklene skal ikke kollidere med dimensjonen 'skjulte' naar den kommer med i
# fixtures.json. Testfixturene over har den alt, saa 'Unike case-noekler' dekker
# kollisjonen; her sjekkes at laget faktisk bruker sine egne noekler.
$feilNoekkel = @($skjultCase | Where-Object { $_.CaseKey -match '(^|\+)skjulte:' })
Assert-Perf 'Skjult-laget har egne noekler' ($feilNoekkel.Count -eq 0) "$($feilNoekkel.Count) case, f.eks. $(@($feilNoekkel)[0].CaseKey)"

$utenFilter = @($skjultCase | Where-Object { -not ($_.Filter -and $_.Filter.ContainsKey('hiddenObservations')) })
Assert-Perf 'Skjult-casene filtrerer paa skjulte funn' ($utenFilter.Count -eq 0) "$($utenFilter.Count) case"

foreach ($level in @('Standard', 'Full')) {
    $lvlCases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level | Where-Object Layer -eq 'skjult')
    $lvlEps   = @(New-PerfEndpointMatrix -Level $level -Envelopes $fixtures.envelopes | Where-Object { $_.Extra.envelope })
    $utsnitt  = @($lvlEps | Where-Object { $ep = $_; @($lvlCases | Where-Object { Test-PerfEndpointRunsCase -Endpoint $ep -Case $_ }).Count -gt 0 } |
                  ForEach-Object Variant | Sort-Object -Unique)
    Assert-Perf "Skjult bare paa oslo ($level)" (($utsnitt -join ',') -eq 'oslo') "kjoerer paa: $($utsnitt -join ', ')"
}

# ---------------------------------------------------------------------------
# Sjeldne par
# ---------------------------------------------------------------------------

Write-Host "`nSjelden:" -ForegroundColor Cyan

$sjeldenCase = @($cases | Where-Object Layer -eq 'sjelden')
Assert-Perf 'Sjelden-laget bygget' ($sjeldenCase.Count -eq $script:PerfRarePairs.Count) "$($sjeldenCase.Count) av $($script:PerfRarePairs.Count)"

$quickSjelden = @($quick | Where-Object Layer -eq 'sjelden')
Assert-Perf 'Quick har to sjeldne par' ($quickSjelden.Count -eq 2) "$($quickSjelden.Count) case"

# Poenget er to verdier som hver for seg er vanlige. Ett felt ville vaert et vanlig enkeltfilter.
$ikkePar = @($sjeldenCase | Where-Object { $_.Filter.Keys.Count -ne 2 })
Assert-Perf 'Hvert sjeldent par har to felt' ($ikkePar.Count -eq 0) "$($ikkePar.Count) case, f.eks. $(@($ikkePar)[0].CaseKey)"

$utenDirekte = @($sjeldenCase | Where-Object { $direkteKeys -notcontains $_.CaseKey })
Assert-Perf 'Sjeldne par i direkte klustering' ($utenDirekte.Count -eq 0) ($utenDirekte.CaseKey -join ', ')

foreach ($level in @('Standard', 'Full')) {
    $lvlCases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level | Where-Object Layer -eq 'sjelden')
    $lvlEps   = @(New-PerfEndpointMatrix -Level $level -Envelopes $fixtures.envelopes | Where-Object { $_.Extra.envelope })
    $utsnitt  = @($lvlEps | Where-Object { $ep = $_; @($lvlCases | Where-Object { Test-PerfEndpointRunsCase -Endpoint $ep -Case $_ }).Count -gt 0 } |
                  ForEach-Object Variant | Sort-Object -Unique)
    Assert-Perf "Sjelden paa oslo og direkte ($level)" (($utsnitt -join ',') -eq 'direkte-landsdel,direkte-norge,oslo') "kjoerer paa: $($utsnitt -join ', ')"
}

# ---------------------------------------------------------------------------
# Tallene i filterpanelet
# ---------------------------------------------------------------------------

Write-Host "`nFasett:" -ForegroundColor Cyan

$fasettCase = @($cases | Where-Object Layer -eq 'fasett')
Assert-Perf 'Fasett-laget bygget' ($fasettCase.Count -eq 11) "$($fasettCase.Count) av 11"

$quickFasett = @($quick | Where-Object Layer -eq 'fasett')
Assert-Perf 'Quick har seks fasett-case' ($quickFasett.Count -eq 6) "$($quickFasett.Count) case"

$feilNoekkel = @($cases | Where-Object { ($_.Layer -eq 'fasett') -ne ($_.CaseKey -like 'fasett:*') })
Assert-Perf 'Fasett-laget har egne nøkler' ($feilNoekkel.Count -eq 0) "$($feilNoekkel.Count) case"

# Etter alt annet, så spørringene ikke varmer opp bufferpoolen for de andre målingene.
# Statistikk-laget har samme grunn og kommer etter fasett.
foreach ($level in @('Quick', 'Standard', 'Full')) {
    $lag = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level | ForEach-Object Layer)
    $foerste = [array]::IndexOf($lag, 'fasett')
    $etter = @($lag | Select-Object -Skip $foerste | Where-Object { $_ -notin 'fasett', 'statistikk' })
    Assert-Perf "Fasett og statistikk kjøres sist ($level)" ($foerste -ge 0 -and $etter.Count -eq 0) "$($etter.Count) andre case etterpå"

    $levelCases = @(New-PerfCaseMatrix -Fixtures $fixtures -Level $level | Where-Object Layer -ne 'oppslag')
    $levelEps = @(New-PerfEndpointMatrix -Level $level -Envelopes $fixtures.envelopes)
    $feil = 0
    foreach ($ep in $levelEps) {
        foreach ($c in $levelCases) {
            $kjoerer = Test-PerfEndpointRunsCase -Endpoint $ep -Case $c
            $erFasett = $c.Layer -eq 'fasett'
            if ($ep.Endpoint -eq 'FacetCounts') {
                if ($kjoerer -ne $erFasett) { $feil++ }
            }
            elseif ($kjoerer -and $erFasett) { $feil++ }
        }
    }
    Assert-Perf "FacetCounts bare i fasett ($level)" ($feil -eq 0) "$feil feil"
}

$varianter = @($eps | Where-Object Endpoint -eq 'FacetCounts' | ForEach-Object Variant | Sort-Object)
Assert-Perf 'Én og alle grupper' (($varianter -join ',') -eq 'alle-grupper,en-gruppe') ($varianter -join ',')

# Nøklene i frontend og i FacetCountCacheDimensions. API-et hopper over ukjente nøkler
# uten å feile, så en skrivefeil ville gitt en raskere måling.
$alleGrupper = [string]@($eps | Where-Object { $_.Endpoint -eq 'FacetCounts' -and $_.Variant -eq 'alle-grupper' })[0].Path
$register = Get-Content (Join-Path $PSScriptRoot '../../Artskart3.Core/Application/Services/FacetCountCacheDimensions.cs') -Raw
$brukt = @([regex]::Matches($alleGrupper, '(?:dimensions|boolFilters)=([^&]+)') | ForEach-Object { $_.Groups[1].Value -split ',' })
$ukjente = @($brukt | Where-Object { $register -notmatch "`"$_`"" })
Assert-Perf 'Gruppene finnes i API-et' ($brukt.Count -eq 9 -and $ukjente.Count -eq 0) "$($brukt.Count) nøkler, ukjente: $($ukjente -join ', ')"

# Varianten en-gruppe teller atferd. Filtrerte casene på den, ville de ikke dekket det de skal.
$medAtferd = @($fasettCase | Where-Object { $_.Filter.ContainsKey('behaviorIds') })
Assert-Perf 'Ingen fasett-case filtrerer på atferd' ($medAtferd.Count -eq 0) "$($medAtferd.Count) case"

# ---------------------------------------------------------------------------
# Statistikkfanen
# ---------------------------------------------------------------------------

Write-Host "`nStatistikk:" -ForegroundColor Cyan

$statistikkCase = @($cases | Where-Object Layer -eq 'statistikk')
Assert-Perf 'Statistikk-laget bygget' ($statistikkCase.Count -eq 7) "$($statistikkCase.Count) av 7"

$feilNoekkel = @($cases | Where-Object { ($_.Layer -eq 'statistikk') -ne ($_.CaseKey -like 'statistikk:*') })
Assert-Perf 'Statistikk-laget har egne nøkler' ($feilNoekkel.Count -eq 0) "$($feilNoekkel.Count) case"

$feil = 0
foreach ($ep in $eps) {
    foreach ($c in @($cases | Where-Object Layer -ne 'oppslag')) {
        $kjoerer = Test-PerfEndpointRunsCase -Endpoint $ep -Case $c
        $forventet = ($ep.Endpoint -like 'Statistics*') -and ($c.Layer -eq 'statistikk')
        if ((($ep.Endpoint -like 'Statistics*') -or ($c.Layer -eq 'statistikk')) -and $kjoerer -ne $forventet) { $feil++ }
    }
}
Assert-Perf 'Statistics-endepunktene og statistikk-laget hører bare sammen' ($feil -eq 0) "$feil feil"

# Artslista holdes i minnet. En andre kjøring av samme kall ville målt minnet.
$artssider = @($eps | Where-Object Endpoint -eq 'StatisticsSpecies')
$flereKjoeringer = @($artssider | Where-Object { $_.Runs -ne 1 })
Assert-Perf 'Artssidene kjøres én gang' ($artssider.Count -eq 2 -and $flereKjoeringer.Count -eq 0) "$($artssider.Count) varianter, $($flereKjoeringer.Count) med flere kjøringer"

# ---------------------------------------------------------------------------
# Oppdagelseshjelperne
# ---------------------------------------------------------------------------

Write-Host "`nFixture-hjelpere:" -ForegroundColor Cyan

$institusjoner = @(
    [PSCustomObject]@{ id = 1; name = 'Stor';   observationCount = 9000000 }
    [PSCustomObject]@{ id = 2; name = 'Mellom'; observationCount = 500000  }
    [PSCustomObject]@{ id = 3; name = 'Liten';  observationCount = 12      }
    [PSCustomObject]@{ id = 4; name = 'Tom';    observationCount = 0       }
)
$spread = Get-PerfSelectivitySpread -Items $institusjoner -IdProperty 'id' -Label 'institusjon'

Assert-Perf 'Tung/median/lett' `
    ($spread.Heaviest.Name -eq 'Stor' -and $spread.Lightest.Name -eq 'Liten') `
    "fikk $($spread.Heaviest.Name)/$($spread.Lightest.Name)"

# Et element uten observasjoner maaler bare hvor lang tid det tar aa lete forgjeves.
Assert-Perf 'Tomme elementer utelatt' ($spread.All.name -notcontains 'Tom')

# Fella her: uten .GetNewClosure() bruker alle dimensjonene feltet til den siste
# i loekka, og halve matrisen ville filtrert paa feil kolonne.
$laget = foreach ($l in @(
    @{ Name = 'institusjon'; Field = 'organizationIds' },
    @{ Name = 'kategori';    Field = 'categoryIds'     })) {
    $field = $l.Field
    Get-PerfSpreadTiers -Name $l.Name -Spread $spread -FilterFactory {
        param($id) @{ $field = @([int]$id) }
    }.GetNewClosure()
}
$feltNavn = @($laget | ForEach-Object { @((ConvertTo-PerfHashtable $_.tiers[0].filter).Keys)[0] })
Assert-Perf 'Closure fanger filterfelt' ($feltNavn[0] -eq 'organizationIds' -and $feltNavn[1] -eq 'categoryIds') `
    ($feltNavn -join ' og ')

# Med faa elementer er tung, median og lett samme rad. Da skal vi ikke maale
# samme spoerring tre ganger under tre navn.
$field = 'behaviorIds'
$ett = Get-PerfSpreadTiers -Name 'atferd' `
    -Spread (Get-PerfSelectivitySpread -Items @([PSCustomObject]@{ id = 1; name = 'Eneste'; observationCount = 100 }) -IdProperty 'id' -Label 'atferd') `
    -FilterFactory { param($id) @{ $field = @([int]$id) } }.GetNewClosure()
Assert-Perf 'Ett element gir ett nivaa' ($ett.tiers.Count -eq 1) "$($ett.tiers.Count) nivaaer"

# --- Flerverdi i samme dimensjon -------------------------------------------
# Ti dimensjoner tar en array, men foer 11.09.2026 hadde bare fire av dem
# kombinasjoner - og alltid «de N tyngste». Kombinasjonen tung+lett var udekket,
# og det var den som viste seg treg i produksjon.
$mange = @(1..20 | ForEach-Object {
    [PSCustomObject]@{ id = $_; name = "Org $_"; observationCount = [int](1000000 / $_) }
})
$field = 'organizationIds'
$md = Get-PerfSpreadTiers -Name 'institusjon' `
    -Spread (Get-PerfSelectivitySpread -Items $mange -IdProperty 'id' -Label 'institusjon') `
    -FilterFactory      { param($id)   @{ $field = @([int]$id) } }.GetNewClosure() `
    -MultiFilterFactory { param($ider) @{ $field = @($ider | ForEach-Object { [int]$_ }) } }.GetNewClosure()

$komb = @($md.tiers | Where-Object { $_.key -match ':x\d' })
Assert-Perf 'Flerverdi-nivaaer bygget' ($komb.Count -eq 4) "$($komb.Count) av 4"

$tungLett = @($md.tiers | Where-Object { $_.key -eq 'institusjon:x2-tung-lett' })[0]
$verdier  = @((ConvertTo-PerfHashtable $tungLett.filter).$field)
Assert-Perf 'tung+lett har to ulike' ($verdier.Count -eq 2 -and $verdier[0] -ne $verdier[1]) `
    ($verdier -join ',')

# Uten komma-operatoren blir en ett-elements liste til en skalar, og API-et faar
# "organizationIds": 5 i stedet for [5].
$feil = 0
foreach ($t in $komb) {
    $json = @{ $field = (ConvertTo-PerfHashtable $t.filter).$field } | ConvertTo-Json -Depth 6 -Compress
    if ($json -notmatch "`"$field`":\[") { $feil++ }
}
Assert-Perf 'Flerverdi er arrayer' ($feil -eq 0) "$feil nivaaer"

# Faa elementer: tung, median og lett faller sammen, og «x2» ville blitt samme
# verdi to ganger - et enkeltverdifilter under et navn som lover noe annet.
$to = @(
    [PSCustomObject]@{ id = 1; name = 'A'; observationCount = 100 }
    [PSCustomObject]@{ id = 2; name = 'B'; observationCount = 10 })
$td = Get-PerfSpreadTiers -Name 'liten' `
    -Spread (Get-PerfSelectivitySpread -Items $to -IdProperty 'id' -Label 'liten') `
    -FilterFactory      { param($id)   @{ $field = @([int]$id) } }.GetNewClosure() `
    -MultiFilterFactory { param($ider) @{ $field = @($ider | ForEach-Object { [int]$_ }) } }.GetNewClosure()
$duplikat = @($td.tiers | Where-Object { $_.key -match ':x\d' } | Where-Object {
    $v = @((ConvertTo-PerfHashtable $_.filter).$field)
    @($v | Select-Object -Unique).Count -lt $v.Count })
Assert-Perf 'Ingen duplikat i kombinasjon' ($duplikat.Count -eq 0) "$($duplikat.Count) nivaaer"

# Omraader identifiseres med 'fid', ikke 'id' - og rad-objektene fra Lookup har
# BEGGE (Area.Id og Area.Fid). Leser flerverdi-koden $_.Id paa raa-objektet, faar
# den primaernoekkelen i stedet for Fid, og filteret peker paa en verdi som ikke
# finnes. Det skjedde: {"municipalityIds":["807"]} der det skulle staa ["4206"].
# Enkeltverdi-nivaaene var riktige, saa bare kombinasjonene maalte ingenting.
$omr = @(
    [PSCustomObject]@{ id = 807;  fid = '4206'; name = 'Farsund';  observationCount = 2169747 }
    [PSCustomObject]@{ id = 113;  fid = '5029'; name = 'Skaun';    observationCount = 82842 }
    [PSCustomObject]@{ id = 4180; fid = '5526'; name = 'Soerreisa'; observationCount = 6782 })
$ofeltet = 'municipalityIds'
$od = Get-PerfSpreadTiers -Name 'kommune' `
    -Spread (Get-PerfSelectivitySpread -Items $omr -IdProperty 'fid' -Label 'kommune') `
    -FilterFactory      { param($id)   @{ $ofeltet = @("$id") } }.GetNewClosure() `
    -MultiFilterFactory { param($ider) @{ $ofeltet = @($ider | ForEach-Object { "$_" }) } }.GetNewClosure()

$gyldigeFid = @($omr.fid)
$feilId = @($od.tiers | Where-Object { $_.key -match ':x\d' } | Where-Object {
    $v = @((ConvertTo-PerfHashtable $_.filter).$ofeltet)
    @($v | Where-Object { $_ -notin $gyldigeFid }).Count -gt 0 })
Assert-Perf 'Omraader bruker Fid, ikke Id' ($feilId.Count -eq 0) `
    $(if ($feilId.Count) { (ConvertTo-PerfHashtable $feilId[0].filter).$ofeltet -join ',' } else { '' })

# Etiketten skal ha radantallet med. Tom parentes betyr at koden leste en
# egenskap som ikke finnes paa objektet.
$utenAntall = @($od.tiers | Where-Object { $_.key -match ':x\d' -and $_.label -match '\(\)' })
Assert-Perf 'Etiketter har radantall' ($utenAntall.Count -eq 0) `
    $(if ($utenAntall.Count) { $utenAntall[0].label } else { '' })

# Verneomraader kan mangle observationCount. Da faller vi tilbake til posisjon,
# men nivaaene maa fortsatt vaere de samme mellom kjoeringer.
$verne = @(
    [PSCustomObject]@{ fid = 'VA3'; name = 'Verne C' }
    [PSCustomObject]@{ fid = 'VA1'; name = 'Verne A' }
    [PSCustomObject]@{ fid = 'VA2'; name = 'Verne B' }
)
# 3>$null: advarselen er forventet her. $WarningPreference i skriptet hjelper
# ikke — Write-Warning inne i en modul leser modulens egen preference, ikke
# kallerens, saa stroemmen maa omdirigeres paa kallstedet.
$v1 = Get-PerfSelectivitySpread -Items $verne -IdProperty 'fid' -Label 'verneomraade' 3>$null
$v2 = Get-PerfSelectivitySpread -Items ($verne | Sort-Object name -Descending) -IdProperty 'fid' -Label 'verneomraade' 3>$null
Assert-Perf 'Stabilt uten telling' ($v1.Heaviest.Id -eq $v2.Heaviest.Id) 'rekkefoelgen varierer'

# --- «Velg alle» -------------------------------------------------------------
$grupper = @(
    [PSCustomObject]@{ id = 7; name = 'Fugler';     observationCount = 9000000 }
    [PSCustomObject]@{ id = 3; name = 'Karplanter'; observationCount = 500000  }
    [PSCustomObject]@{ id = 5; name = 'Sopper';     observationCount = 12      }
    [PSCustomObject]@{ id = 9; name = 'Tom';        observationCount = 0       }
)
$field = 'taxonGroupIds'
$alleFilter = { param($ider) @{ $field = @($ider | ForEach-Object { [int]$_ }) } }.GetNewClosure()
$va = @(Get-PerfSelectAllTiers -Key 'taksongruppe:alle' -Items $grupper -MultiFilterFactory $alleFilter)
$vaIder = { param($key) @(@((ConvertTo-PerfHashtable (@($va | Where-Object key -eq $key)[0]).filter).$field) | Sort-Object) -join ',' }

Assert-Perf 'Velg alle gir to nivaaer' (($va.key -join ',') -eq 'taksongruppe:alle,taksongruppe:alle-uten-tyngste') ($va.key -join ',')
# Sidebaren velger ogsaa elementer uten observasjoner, saa de skal vaere med.
Assert-Perf 'Alle tar med tomme' ((& $vaIder 'taksongruppe:alle') -eq '3,5,7,9') (& $vaIder 'taksongruppe:alle')
Assert-Perf 'Uten tyngste fjerner Fugler' ((& $vaIder 'taksongruppe:alle-uten-tyngste') -eq '3,5,9') (& $vaIder 'taksongruppe:alle-uten-tyngste')
Assert-Perf 'Velg alle har rollen annen' (@($va | Where-Object role -ne 'annen').Count -eq 0) ($va.role -join ',')

$feil = 0
foreach ($t in $va) {
    $json = @{ $field = (ConvertTo-PerfHashtable $t.filter).$field } | ConvertTo-Json -Depth 6 -Compress
    if ($json -notmatch "`"$field`":\[") { $feil++ }
}
Assert-Perf 'Velg alle er arrayer' ($feil -eq 0) "$feil nivaaer"

# Ett element gir bare «alle»: «uten tyngste» ville vaert tomt.
$en = @(Get-PerfSelectAllTiers -Key 'atferd:alle' -Items @($grupper[0]) -MultiFilterFactory $alleFilter)
Assert-Perf 'Velg alle med ett element' (($en.key -join ',') -eq 'atferd:alle') ($en.key -join ',')

# Et nivaa med samme id-er som et eksisterende hoppes over, og bare det.
$kjent = @(Get-PerfSelectAllTiers -Key 'atferd:alle' -Items @($grupper[0], $grupper[1]) `
    -ExistingIdSets @((ConvertTo-PerfIdSetKey @(3))) -MultiFilterFactory $alleFilter 6>$null)
Assert-Perf 'Hopper over kjent filter' (($kjent.key -join ',') -eq 'atferd:alle') ($kjent.key -join ',')

# Per kategoritype plukkes tung og lett paa tvers av typene, saa to kategorier i
# én type gir likevel to nivaaer. Uten dette ble alle-roedliste-uten-tyngste = [CR]
# aldri maalt.
$roedliste = @(
    [PSCustomObject]@{ id = 10; name = 'CR'; observationCount = 100  }
    [PSCustomObject]@{ id = 11; name = 'LC'; observationCount = 9000 })
$per = @(Get-PerfSelectAllTiers -Key 'kategori:alle-roedliste' -Items $roedliste -MultiFilterFactory $alleFilter)
$perUten = @($per | Where-Object key -eq 'kategori:alle-roedliste-uten-tyngste')
Assert-Perf 'To i én type gir to nivaaer' ($per.Count -eq 2) ($per.key -join ',')
Assert-Perf 'Uten tyngste per type er CR' ($perUten.Count -eq 1 -and (@((ConvertTo-PerfHashtable $perUten[0].filter).$field) -join ',') -eq '10') `
    $(if ($perUten.Count) { (ConvertTo-PerfHashtable $perUten[0].filter).$field -join ',' } else { 'mangler' })
Assert-Perf 'Id-sett uavhengig av rekkefoelge' ((ConvertTo-PerfIdSetKey @(3, 1, 2)) -eq (ConvertTo-PerfIdSetKey @(2, 3, 1))) 'ulik noekkel'

Assert-Perf 'Noekkel uten aeoeaa' ((ConvertTo-PerfKeySlug 'Rødliste') -eq 'roedliste') (ConvertTo-PerfKeySlug 'Rødliste')
Assert-Perf 'Noekkel uten mellomrom' ((ConvertTo-PerfKeySlug 'Fremmed art (2023)') -eq 'fremmed-art-2023') (ConvertTo-PerfKeySlug 'Fremmed art (2023)')

# ---------------------------------------------------------------------------
# Sammenligning
# ---------------------------------------------------------------------------

Write-Host "`nSammenligning:" -ForegroundColor Cyan

$tmpB = Join-Path ([System.IO.Path]::GetTempPath()) 'perf-test-baseline.csv'
$tmpC = Join-Path ([System.IO.Path]::GetTempPath()) 'perf-test-current.csv'

$skriv = {
    param($sti, $a, $b, $c)
    @(
        [PSCustomObject]@{ RunId='r'; Timestamp='t'; GitSha='s'; Level='Full'; Layer='par'; CaseKey='a+b'; Dimensions='a,b'; Endpoint='Observation'; Variant='side1'; ColdMs=$a; WarmMs=$a; Rows=10; Status='OK'; Label='' }
        [PSCustomObject]@{ RunId='r'; Timestamp='t'; GitSha='s'; Level='Full'; Layer='par'; CaseKey='c+d'; Dimensions='c,d'; Endpoint='Observation'; Variant='side1'; ColdMs=$b; WarmMs=$b; Rows=10; Status='OK'; Label='' }
        [PSCustomObject]@{ RunId='r'; Timestamp='t'; GitSha='s'; Level='Full'; Layer='par'; CaseKey='e+f'; Dimensions='e,f'; Endpoint='Observation'; Variant='side1'; ColdMs=$c; WarmMs=$c; Rows=10; Status='OK'; Label='' }
    ) | Export-Csv -Path $sti -NoTypeInformation
}

# a: +50 ms, under absoluttterskelen. b: +2000 ms, ekte regresjon. c: uendret.
& $skriv $tmpB 100 1000 500
& $skriv $tmpC 150 3000 500

# 6>&1 fanger Write-Host-stroemmen, som er der rapporten faktisk skrives.
$linjer = (Compare-PerfRuns -BaselinePath $tmpB -CurrentPath $tmpC 6>&1 | Out-String)

Assert-Perf 'Fanger regresjon' ($linjer -match '1 REGRESJONER') 'fant den ikke'
Assert-Perf 'Rapporterer riktig case' ($linjer -match [regex]::Escape('c+d')) 'feil case i tabellen'
# Pluss er en kvantifikator i regex, saa noekkelen maa escapes for aa bli lest bokstavelig.
Assert-Perf 'Ignorerer smaa utslag' ($linjer -notmatch [regex]::Escape('a+b')) 'rapporterte 100->150 ms'

Remove-Item $tmpB, $tmpC -Force -ErrorAction SilentlyContinue

# ---------------------------------------------------------------------------
# Median
#
# [int](3/2) er 2 i PowerShell, ikke 1. Den gamle formen pekte derfor paa
# MAKSIMUM av tre maalinger, og -Runs 4 ga systematisk hoeyere varmtid enn
# -Runs 2 - en regresjon over hele linja som bare var maalemetoden.
# ---------------------------------------------------------------------------

Write-Host "`nMedian:" -ForegroundColor Cyan

Assert-Perf 'Ett tall'            ((Get-PerfMedian -Verdier @(42)) -eq 42) 'feil verdi'
Assert-Perf 'Tre tall gir midten' ((Get-PerfMedian -Verdier @(100, 500, 110)) -eq 110) 'tok ikke midten'
Assert-Perf 'Tre tall er ikke maks' ((Get-PerfMedian -Verdier @(100, 500, 110)) -ne 500) 'tok maksimum'
Assert-Perf 'To tall gir snittet' ((Get-PerfMedian -Verdier @(100, 200)) -eq 150) 'tok ikke snittet'
Assert-Perf 'Fire tall'           ((Get-PerfMedian -Verdier @(10, 20, 30, 40)) -eq 25) 'feil verdi'
Assert-Perf 'Usortert input'      ((Get-PerfMedian -Verdier @(40, 10, 30, 20)) -eq 25) 'sorterte ikke'
Assert-Perf 'Tom gir null'        ($null -eq (Get-PerfMedian -Verdier @())) 'returnerte en verdi'

# Hele poenget: flere kjoeringer skal ikke flytte tallet systematisk oppover.
$median2 = Get-PerfMedian -Verdier @(100, 104)
$median4 = Get-PerfMedian -Verdier @(100, 104, 102, 103)
Assert-Perf 'Stabil naar Runs oekes' ([Math]::Abs($median4 - $median2) -le 2) "2 gav $median2, 4 gav $median4"

# ---------------------------------------------------------------------------
# Valg av filpar til sammenligning
# ---------------------------------------------------------------------------

Write-Host "`nFilvalg:" -ForegroundColor Cyan

$parDir = Join-Path ([System.IO.Path]::GetTempPath()) 'perf-test-par'
New-Item -ItemType Directory -Path $parDir -Force | Out-Null

# Tre filer med kjente, stigende tidsstempler.
$stier = @('gammel.csv', 'midt.csv', 'ny.csv') | ForEach-Object {
    $sti = Join-Path $parDir $_
    'x' | Set-Content -Path $sti
    $sti
}
(Get-Item $stier[0]).LastWriteTime = [datetime]'2026-01-01'
(Get-Item $stier[1]).LastWriteTime = [datetime]'2026-02-01'
(Get-Item $stier[2]).LastWriteTime = [datetime]'2026-03-01'

$parFiler = @(Get-ChildItem $parDir -Filter '*.csv')

$auto = Select-PerfRunPair -Filer $parFiler
Assert-Perf 'Uten argumenter' (
    (Split-Path -Leaf $auto.Current) -eq 'ny.csv' -and
    (Split-Path -Leaf $auto.Baseline) -eq 'midt.csv') 'valgte feil par'

# Den gamle formen valgte nyeste som naa OGSAA her, saa filen ble sammenlignet
# med seg selv - groent, og ingenting som avslørte det.
$medBaseline = Select-PerfRunPair -Baseline $stier[2] -Filer $parFiler
Assert-Perf 'Baseline oppgitt' (
    -not $medBaseline.Feil -and
    (Split-Path -Leaf $medBaseline.Current) -eq 'midt.csv') 'sammenlignet med seg selv'

# Og her valgte den en baseline som var NYERE enn naa-filen, slik at hver
# forbedring ble rapportert som en regresjon.
$medCurrent = Select-PerfRunPair -Current $stier[1] -Filer $parFiler
Assert-Perf 'Naa oppgitt' (
    -not $medCurrent.Feil -and
    (Split-Path -Leaf $medCurrent.Baseline) -eq 'gammel.csv') 'valgte en nyere baseline'

$eldst = Select-PerfRunPair -Current $stier[0] -Filer $parFiler
Assert-Perf 'Ingen eldre finnes' ($null -ne $eldst.Feil) 'skulle feilet'

$sammeFil = Select-PerfRunPair -Baseline $stier[1] -Current $stier[1] -Filer $parFiler
Assert-Perf 'Samme fil begge veier' ($null -ne $sammeFil.Feil) 'skulle feilet'

Remove-Item $parDir -Recurse -Force -ErrorAction SilentlyContinue

# ---------------------------------------------------------------------------

Write-Host ''
if ($feilTotalt -eq 0) {
    Write-Host 'Alle kontroller passerte.' -ForegroundColor Green
    exit 0
}
else {
    Write-Host "$feilTotalt kontroller feilet." -ForegroundColor Red
    exit 1
}
