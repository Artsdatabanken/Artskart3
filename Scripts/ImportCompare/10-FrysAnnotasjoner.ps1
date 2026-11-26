<#
    10-FrysAnnotasjoner.ps1 - henter annotasjonene for gullsettet og lagrer dem som
    fikstur, slik at begge losningene kan lese det SAMME settet.

    HVORFOR FRYSING. Annotasjonstjenesten er levende. Artskart 2 henter den under
    kjoringen (AnnotationsService.cs:181) og Artskart 3 ville gjort det samme - men de
    to sidene kjorer atte timer fra hverandre i medium-settet, saa en annotasjon lagt
    til eller slettet i mellomtiden gir et avvik som ikke har noe med porten aa gjore.
    Det er samme klasse ustabilitet som dedupliseringsrekkefolgen.

    ATTE KALL, ETT ENDEPUNKT. Importen henter paa to nivaaer, men begge gaar til
    forDataSet:

      ImportService.cs:113   GetForDataset(null)   -> de globale, filterbaserte
      ImportService.cs:193   GetForDataset(id)     -> per datasett

    De globale MAA med. Det er de filterbaserte - polygon, fylke, datointervall - og
    nettopp dem hull A5 handler om. En fikstur uten dem gir en falsk grunnlinje der A5
    ser mindre ut enn det er.

    LEGITIMASJON. forDataSet krever bearer-token: GetClient(true), OAuth2 client
    credentials, scope annotations_api. Malt: uten token svarer tjenesten 401.
    Verdiene ligger i Artskart.Import\App.config linje 30-32 og leses her fra
    miljovariabler, slik at de ikke staar i dette skriptet.

    SETT DEM PAA BRUKERNIVAA, ikke bare i okten - ellers ser ikke en ny prosess dem:

      [Environment]::SetEnvironmentVariable('ADB_IDP_AUTHORITY',     '...', 'User')
      [Environment]::SetEnvironmentVariable('ADB_IDP_CLIENT_ID',     '...', 'User')
      [Environment]::SetEnvironmentVariable('ADB_IDP_CLIENT_SECRET', '...', 'User')

    KJORING:

      pwsh -File Scripts\ImportCompare\10-FrysAnnotasjoner.ps1 -UtKatalog C:\AnnotasjonsFikstur

    Skriptet SKRIVER BARE TIL DISK. Det rorer ingen database og ingen av basene.
#>

param(
    # Nodene som skal fryses. Tom liste tar medium-gullsettets sju, slik skriptet
    # gjorde for det ble parameterisert. Node-for-node-driveren sender EN node.
    [int[]]$Noder = @(),
    [string]$UtKatalog = "C:\AnnotasjonsFikstur",
    [string]$ServiceUri = "https://artskart.artsdatabanken.no",
    [string]$ApiPath = "/annotationapi/api",
    [string]$RavenUri = "http://localhost:8080",
    [string]$Ravenbase = "Artskart2Core",
    # Globalsettet er 17 MB og endrer seg sjelden. En nattkjoring over mange
    # noder skal ikke hente det paa nytt for hver, men det MAA friskes opp innen
    # samme okt: hentes det en gang i doegnet er fiksturen fortsatt ett sett.
    [int]$GlobaleMaksAlderTimer = 12,
    [switch]$TvingGlobale
)

$ErrorActionPreference = 'Stop'

# Medium-gullsettet, med GbifDataSetId fra RavenDB (SourceDataBases/<node>).
# Gullsettbasenes DataSource-tabell har tomme GUID-er - den er riggstillas - saa
# verdiene maa hentes fra Raven.
$standardnoder = @(
    @{ Node = 135; DataSetId = '00000000-0000-0000-0000-000000000000' }  # Elvemusling FMNT - ingen id i Raven
    @{ Node = 194; DataSetId = 'b2bdfd8c-edc6-4306-b6ea-868548a6d24c' }  # Naturbase - Villrein
    @{ Node =  43; DataSetId = '594e0bf8-d08c-4a69-9c76-1c620554e719' }  # NINA botanical collection
    @{ Node =  39; DataSetId = '56fb17ca-adb2-4d82-81e1-f14803db0418' }  # Naturbase - funksjonsomraader
    @{ Node =  59; DataSetId = '2e4cc37b-302e-4f1b-bbbb-1f674ff90e14' }  # Biofokus
    @{ Node =  23; DataSetId = 'd34ed8a4-d3cb-473c-a11c-79c5fec4d649' }  # Vascular Plants, Field notes, Oslo
    @{ Node = 101; DataSetId = '46293000-ddd1-4c32-a1e7-b5e793223ecd' }  # Vannmiljo - artsforekomster
)

# Datasett-id-en slaas opp i RavenDB nar en nodeliste er oppgitt. Den hardkodede
# tabellen over dekker bare sju av 420 noder, og en plan over flere ma kunne
# finne id-en selv.
#
# TOM ID ER GYLDIG OG BETYR NOE: `GetForDataset(null)` svarer med globalsettet,
# og det er nettopp det Artskart 2 gjor for en node uten GbifDataSetId (node 135
# er et slikt tilfelle). Mangler dokumentet derimot helt, er noden ikke i Raven,
# og da skal vi stoppe framfor aa fryse et sett som ikke hoerer til noden.
function HentDataSetId([int]$node) {
    $url = "$($RavenUri.TrimEnd('/'))/databases/$Ravenbase/docs?id=SourceDataBases/$node"

    try {
        $svar = Invoke-RestMethod -Method Get -Uri $url -TimeoutSec 30
    }
    catch {
        throw "Fikk ikke SourceDataBases/$node fra RavenDB paa $url : $($_.Exception.Message)"
    }

    # Raven svarer enten med dokumentet direkte eller pakket i Results.
    $dok = if ($svar.PSObject.Properties.Name -contains 'Results') { $svar.Results[0] } else { $svar }

    if (-not $dok) { throw "SourceDataBases/$node finnes ikke i RavenDB - noden kan ikke fryses." }

    $id = [string]$dok.GbifDataSetId

    if ([string]::IsNullOrWhiteSpace($id)) { $id = '' }

    return @{ Node = $node; DataSetId = $id; Navn = [string]$dok.Name }
}

if ($Noder.Count -gt 0) {
    Write-Host "Slaar opp datasett-id i RavenDB for $($Noder.Count) node(r)."
    # $nodeliste OG IKKE $noder: PowerShell-variabler er case-insensitive, saa
    # $noder er SAMME variabel som parameteren $Noder, som er typebundet til
    # [int[]]. En tilordning av objekter dit ga MetadataError paa denne linja.
    $nodeliste = @($Noder | ForEach-Object { HentDataSetId $_ })
    foreach ($n in $nodeliste) {
        $vist = if ($n.DataSetId) { $n.DataSetId } else { '(tom - gir globalsettet)' }
        Write-Host ("  node {0,-5} {1,-34} {2}" -f $n.Node, $n.Navn, $vist)
    }
}
else {
    $nodeliste = $standardnoder
}

$autoritet = $env:ADB_IDP_AUTHORITY
$klientId = $env:ADB_IDP_CLIENT_ID
$hemmelighet = $env:ADB_IDP_CLIENT_SECRET

foreach ($par in @(@('ADB_IDP_AUTHORITY', $autoritet), @('ADB_IDP_CLIENT_ID', $klientId),
                   @('ADB_IDP_CLIENT_SECRET', $hemmelighet))) {
    if ([string]::IsNullOrWhiteSpace($par[1])) {
        throw "Miljovariabelen $($par[0]) er ikke satt. Se kommentaren i toppen av skriptet."
    }
}

New-Item -ItemType Directory -Force -Path $UtKatalog | Out-Null

# --- Token ------------------------------------------------------------------
# Discovery for aa finne token-endepunktet, slik IdentityModel gjor i Artskart 2.
Write-Host "Henter discovery fra $autoritet"
$disco = Invoke-RestMethod -Method Get -Uri "$($autoritet.TrimEnd('/'))/.well-known/openid-configuration" -TimeoutSec 30

Write-Host "Henter token, scope annotations_api"
$token = (Invoke-RestMethod -Method Post -Uri $disco.token_endpoint -TimeoutSec 30 -Body @{
    grant_type    = 'client_credentials'
    client_id     = $klientId
    client_secret = $hemmelighet
    scope         = 'annotations_api'
}).access_token

if ([string]::IsNullOrWhiteSpace($token)) { throw "Fikk ikke token." }

$hoder = @{ Authorization = "Bearer $token" }
$basis = "$($ServiceUri.TrimEnd('/'))$ApiPath/annotations/forDataSet"

# --- Hent ------------------------------------------------------------------
function Hent($url, $filnavn, $beskrivelse) {
    Write-Host "  $beskrivelse"
    $svar = Invoke-WebRequest -Method Get -Uri $url -Headers $hoder -TimeoutSec 120
    $sti = Join-Path $UtKatalog $filnavn
    # Raa tekst, ikke reserialisert: fiksturen skal vaere det tjenesten faktisk svarte.
    [System.IO.File]::WriteAllText($sti, $svar.Content, [System.Text.UTF8Encoding]::new($false))
    $antall = ($svar.Content | ConvertFrom-Json).Count
    Write-Host "    $antall annotasjoner -> $filnavn"
    return $antall
}

$sum = 0
Write-Host "Henter annotasjoner:"

# --- Globalsettet, med friskhetsvakt --------------------------------------
$globalsti = Join-Path $UtKatalog 'globale.json'
$globalealder = if (Test-Path $globalsti) {
    [DateTime]::UtcNow - [System.IO.File]::GetLastWriteTimeUtc($globalsti)
} else { $null }

if ($TvingGlobale -or -not $globalealder -or $globalealder.TotalHours -ge $GlobaleMaksAlderTimer) {
    $globaleAntall = Hent "$basis`?gbifDataSetId=" 'globale.json' 'globale (filterbaserte), GetForDataset(null)'
}
else {
    $globaleAntall = (Get-Content $globalsti -Raw | ConvertFrom-Json).Count
    Write-Host ("  globale: beholder fiksturen, {0:N1} t gammel ({1} annotasjoner)" -f `
                $globalealder.TotalHours, $globaleAntall)
}
$sum += $globaleAntall

# --- Nodenes egne sett ----------------------------------------------------
$frosne = @()
foreach ($n in $nodeliste) {
    $antall = Hent "$basis`?gbifDataSetId=$($n.DataSetId)" "node-$($n.Node).json" "node $($n.Node)"
    $sum += $antall
    $frosne += [pscustomobject]@{
        Node      = $n.Node
        DataSetId = $n.DataSetId
        Navn      = $n.Navn
        Antall    = $antall
        HentetUtc = [DateTime]::UtcNow.ToString('o')
    }
}

# --- Manifestet -----------------------------------------------------------
# AKKUMULERER. En node-for-node-kjoring freser en node av gangen, og et manifest
# som ble overskrevet ville da bare husket den siste. Uten historikken kan en
# maling ikke spores til hvilket annotasjonssett den ble gjort mot.
$manifeststi = Join-Path $UtKatalog 'manifest.json'
$tidligere = @()
if (Test-Path $manifeststi) {
    $gammelt = Get-Content $manifeststi -Raw | ConvertFrom-Json
    if ($gammelt.Noder) {
        $nye = @($frosne | ForEach-Object { $_.Node })
        $tidligere = @($gammelt.Noder | Where-Object { $nye -notcontains $_.Node })
    }
}

@{
    HentetUtc     = [DateTime]::UtcNow.ToString('o')
    ServiceUri    = $ServiceUri
    ApiPath       = $ApiPath
    GlobaleAntall = $globaleAntall
    Noder         = @($tidligere + $frosne | Sort-Object Node)
    SumAntall     = $sum
} | ConvertTo-Json -Depth 5 | Set-Content $manifeststi -Encoding UTF8

Write-Host ""
Write-Host "Ferdig. $sum annotasjoner hentet denne gangen, i $UtKatalog"
Write-Host "Manifest: manifest.json"
