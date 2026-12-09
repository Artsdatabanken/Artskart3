#Requires -Version 7.0
<#
    Oppdagelse og lagring av testdata for ytelsessuiten.

    Dot-sources av Run.ps1. Krever at PerfLib er importert foerst.

    HVORFOR FRYSE TESTDATAENE
    Suiten skal kunne svare paa "ble noe tregere siden sist". Da maa casene vaere
    de samme mellom kjoeringer. Hvis vi slaar opp "tyngste institusjon" paa nytt
    hver gang, kan den bytte identitet naar data vokser, og sammenligningen maaler
    noe helt annet enn den tror.

    Derfor skrives det oppdagede utvalget til fixtures.json og gjenbrukes.
    -RefreshFixtures regenererer bevisst, og det boer gjoeres sjelden — helst
    samtidig som man forkaster gamle baselinjer.

    EN DIMENSJON er ett filterfelt (kommune, takson, periode ...).
    ET NIVAA (tier) er én konkret verdi for den dimensjonen, med en rolle:
      tung  - lav selektivitet, mange treff
      lett  - hoey selektivitet, faa treff
      annen - varianter vi vil dekke, men ikke bruke i parkombinasjonene

    Rollene styrer parkombinasjonene. Begge trengs: omraadetellingene er tregest
    for TUNGE filtre (mye aa aggregere), mens listevisningen er tregest for LETTE
    (TOP-en maa lese langt ned i klyngeindeksen foer den er fylt).
#>

# Kartutsnitt i EPSG:25833 (UTM 33N). Brukes av Locations og LocationPolygons.
#
# HVORFOR AKKURAT DISSE
# Frontend henter lokasjoner foerst fra OpenLayers-zoom 11 (ZoomConfig, ApiZoomLevel
# .LocationPoints), der utsnittet er hoeyst 185 x 103 km — maalt i kartet, ikke antatt.
#
# Unntaket er direkte klustering (DIRECT_CLUSTER_MAX_LOCATIONS i map.component.ts).
# Gir filteret hoeyst 10 000 lokasjoner etter LocationCount, viser kartet lokasjonene
# paa alle zoomnivaaer og henter dem med hele kartutsnittet, ogsaa hele landet. Den
# kallformen har sin egen gruppe, direkte, og kjoeres bare for slike filtre.
#
# De gamle utsnittene var norge (1200 x 1510 km) og trondelag (200 x 200 km), begge
# over taket, pluss oslo paa 40 km. Verre: omraadefixturene laa ingen steder i
# naerheten av oslo-utsnittet — Farsund, Trondelag, Nordland og Troms ga alle NULL
# lokasjoner der. 419 av 777 oslo-case maalte altsaa et tomt svar, og fylke:tung
# brukte 2005 ms paa aa returnere ingenting.
#
# TRE GRUPPER
# store  - fire utsnitt der endepunktet har mest aa gjoere. oslo, trondheim og
#          trollheimen ligger over MaxResults og returnerer 100 000 rader uansett
#          hvor mange lokasjoner utsnittet inneholder. kristiansand ligger like
#          under, og er det eneste store utsnittet der TOP-en faktisk maa rangere
#          alle gruppene i stedet for bare aa kutte.
#          trondheim og trollheimen er hentet rett fra kartet; oslo har samme
#          stoerrelse, sentrert paa tyngdepunktet til lokasjonene i kommunen.
# stige  - tolv mindre utsnitt valgt slik at de gir ca. 50 000, 10 000, 1 000 og
#          100 lokasjoner, tre av hver. De maaler hvordan endepunktet skalerer med
#          tetthet, ikke med filter.
# direkte - hele landet og en landsdel, for filtre med hoeyst 10 000 lokasjoner.
#          direkte-norge er utsnittet kartet sendte paa fylkesnivaa. Med et selektivt
#          filter er det her utsnittsfilteret koster mest i forhold til svaret.
#
# Alle utsnitt er disjunkte, saa ingen maaling kan lese data en tidligere maaling
# nettopp varmet opp. Unntakene er trollheimen/trondheim, som overlapper fordi begge
# er hentet direkte fra kartet, og de to direkte-utsnittene, som dekker de andre.
#
# Lokasjonstallene er hvor mange lokasjoner som FINNES i utsnittet, ikke hvor mange
# endepunktet returnerer. MaxResults er 100 000 (LocationSearchFilterDto), saa alt
# over det kuttes. Tallene er maalt mot Artskart3IndexProdLikeTestMigrations og
# staar som dokumentasjon - de brukes ikke av koden.
$script:PerfEnvelopes = [ordered]@{
    # store: tre paa zoom 11-takstoerrelsen (185 x 103 km), alle over MaxResults
    oslo         = @{ minX =  170566; maxX =  355820; minY = 6599473; maxY = 6702091 }  # 967 649 lok, kuttes
    trondheim    = @{ minX =  191505; maxX =  376758; minY = 6987009; maxY = 7089626 }  # 274 481, kuttes
    trollheimen  = @{ minX =  148449; maxX =  297444; minY = 6946372; maxY = 7028906 }  # 158 550, kuttes
    # ... og ett like under taket, saa vi ogsaa maaler et stort svar som IKKE kuttes
    kristiansand = @{ minX =   40000; maxX =  120000; minY = 6400000; maxY = 6480000 }  #  90 278

    # stige: ca. 50 000 lokasjoner
    telemark50k  = @{ minX =  200000; maxX =  240000; minY = 6520000; maxY = 6560000 }  #  49 939
    innlandet50k = @{ minX =  240000; maxX =  280000; minY = 6760000; maxY = 6800000 }  #  46 557
    ostfold50k   = @{ minX =  300000; maxX =  320000; minY = 6560000; maxY = 6580000 }  #  45 076

    # stige: ca. 10 000
    salten10k    = @{ minX =  400000; maxX =  440000; minY = 7520000; maxY = 7560000 }  #  10 046
    ostfold10k   = @{ minX =  270000; maxX =  275000; minY = 6570000; maxY = 6575000 }  #  10 024
    valdres10k   = @{ minX =  120000; maxX =  160000; minY = 6760000; maxY = 6800000 }  #   9 955

    # stige: ca. 1 000
    gudbrand1k   = @{ minX =  200000; maxX =  210000; minY = 6800000; maxY = 6810000 }  #   1 001
    varanger1k   = @{ minX = 1070000; maxX = 1075000; minY = 7855000; maxY = 7860000 }  #   1 000
    agder1k      = @{ minX =   50000; maxX =   60000; minY = 6570000; maxY = 6580000 }  #   1 000

    # stige: ca. 100
    mjosa100     = @{ minX =  208000; maxX =  210000; minY = 6838000; maxY = 6840000 }  #     101
    namdal100    = @{ minX =  330000; maxX =  331000; minY = 7112000; maxY = 7113000 }  #     100
    telemark100  = @{ minX =  126000; maxX =  127000; minY = 6593000; maxY = 6594000 }  #     100

    # direkte: bare for filtre med hoeyst 10 000 lokasjoner, se Get-PerfDirectClusterCaseKeys
    'direkte-norge'    = @{ minX = -1090701; maxX = 2071015; minY = 5863864; maxY = 8342874 }  # 3 161 x 2 479 km
    'direkte-landsdel' = @{ minX =   100000; maxX =  400000; minY = 6550000; maxY = 6850000 }  #   300 x 300 km
}

# Matrikkelenheter (gaards- og bruksnummer) for matrikkel-laget i Cases.ps1.
#
# HAANDPLUKKET, IKKE OPPDAGET
# Databasen har ingen matrikkeltabell aa oppdage fra. Eiendommene er funnet ved aa
# slaa opp eiendommen under lokasjonene med flest observasjoner i Oslo-omraadet
# (Kartverkets /punkt), og deretter telle lokasjonene som snitter omrisset. De staar
# derfor her som konstanter, som kartutsnittene, og bytter ikke identitet ved
# -RefreshFixtures.
#
# Alle ligger innenfor oslo-utsnittet, saa Locations og LocationPolygons faar ekte
# treff. stor er den eneste med flere lokasjoner enn de 5 000 ID-ene katalognr-
# filteret er begrenset til, og maaler hvordan en lang lokasjonsliste gaar til
# databasen. Listen sendes alltid som én JSON-parameter (OPENJSON), uansett lengde.
#
# Omrisset kommer fra Kartverket, men suiten maaler mot opptak i Kartverket/ - se
# Kartverket.ps1. Kommer en ny eiendom til her, maa den tas opp med
# Record-Kartverket.ps1. Test-Matrix.ps1 feiler hvis et opptak mangler.
#
# Tallene er lokasjoner som snitter eiendommen og observasjonene paa dem, maalt mot
# Artskart3TestMigrations 28.10.2026. De staar som dokumentasjon - koden bruker dem
# ikke.
$script:PerfCadastralUnits = [ordered]@{
    tung   = @{ Label = 'Oestensjoevannet';           Ids = @('0301-147/378') }  #   801 lok, 174 919 obs
    stor   = @{ Label = 'Oestmarka, Loerenskog';      Ids = @('3222-91/1') }     # 5 357 lok,  31 643 obs, 34 km2
    median = @{ Label = 'gaard i Aas';                Ids = @('3218-55/1') }     #   172 lok,     999 obs
    lett   = @{ Label = 'tomt paa Ullevaal hageby';   Ids = @('0301-41/223') }   #     4 lok,       4 obs
    x2     = @{ Label = 'tung + lett';                Ids = @('0301-147/378', '0301-41/223') }
    # I tillegg til tung, median og lett: Fornebu (10 lok, 51 397 obs) og
    # Botanisk hage (255 lok, 17 877 obs). Tre kommuner.
    x5     = @{ Label = 'fem i tre kommuner';         Ids = @('0301-147/378', '3201-41/934', '0301-229/110', '3218-55/1', '0301-41/223') }
    # Gyldig nummer som ikke finnes. Kartverket svarer med en tom samling, og
    # filteret blir en tom lokasjonsliste.
    ukjent = @{ Label = 'finnes ikke hos Kartverket'; Ids = @('0301-9999/9999') }
}

function New-PerfCadastralDimension {
    <#
        Matrikkelenhetene som en dimensjon, for matrikkel-laget i Cases.ps1.

        Den legges IKKE i fixtures.dimensions. Der ville den kommet med i trippel- og
        kvadruppelutvalget, og da hadde utvalget - og case-noeklene - endret seg for
        alle de andre casene, slik at ingen gammel baseline lenger var sammenlignbar.
    #>
    $tiers = foreach ($navn in $script:PerfCadastralUnits.Keys) {
        $enhet = $script:PerfCadastralUnits[$navn]
        $rolle = if ($navn -in 'tung', 'lett') { $navn } else { 'annen' }
        New-PerfTier -Key "matrikkel:$navn" -Role $rolle -Label $enhet.Label `
            -Filter @{ cadastralUnitIds = @($enhet.Ids) }
    }
    return New-PerfDimension -Name 'matrikkel' -Tiers @($tiers)
}

# Historiske fylker og kommuner (Area.IsCurrent = 0) for historisk-laget i Cases.ps1.
#
# HAANDPLUKKET, SOM MATRIKKELENHETENE
# Laget skal maale en stor og en liten lokasjonsmengde, og omraadene staar derfor
# som konstanter med Area.Id. De holdes utenfor fixtures.dimensions av samme grunn
# som matrikkelen: case-noeklene til de andre lagene skal ikke endre seg.
#
# Alle unntatt utenfor ligger helt innenfor oslo-utsnittet, saa Locations og
# LocationPolygons faar ekte treff. utenfor har ingen lokasjoner der: historiske
# omraader lukes ikke mot utsnittet, saa spoerringen kjoeres likevel.
#
# Area.Id er ikke garantert lik paa tvers av databaser. Run.ps1 sjekker derfor foer
# maalingen at hvert omraade har forventet Fid og er historisk, og at det har
# lokasjoner i HistoricalAreaLocation. Se Test-PerfHistoricalAreas.
#
# Tallene er lokasjoner i HistoricalAreaLocation og observasjonene paa dem, maalt mot
# Artskart3TestMigrations 09.11.2026. De staar som dokumentasjon - koden bruker dem
# ikke.
$script:PerfHistoricalAreas = [ordered]@{
    tung    = @{ Label = 'Viken, fylke 2020-2023';      Areas = @(@{ Id = 663; Fid = '30' }) }   # 1 408 443 lok, 10 224 923 obs
    kommune = @{ Label = 'Baerum, kommune foer 2020';   Areas = @(@{ Id = 241; Fid = '219' }) }  #    64 765 lok,    701 724 obs
    lett    = @{ Label = 'Gjerdrum, kommune foer 2020'; Areas = @(@{ Id = 244; Fid = '234' }) }  #     4 929 lok,     14 340 obs
    # Asker foer 2020: 44 378 lok, 224 292 obs.
    x2      = @{ Label = 'Baerum + Asker';              Areas = @(@{ Id = 241; Fid = '219' }, @{ Id = 366; Fid = '220' }) }
    utenfor = @{ Label = 'Troms og Finnmark, utenfor oslo-utsnittet'; Areas = @(@{ Id = 669; Fid = '54' }) }  # 366 098 lok, 3 122 475 obs
}

function New-PerfHistoricalAreaDimension {
    <#
        De historiske omraadene som en dimensjon, for historisk-laget i Cases.ps1.
        Legges ikke i fixtures.dimensions - se New-PerfCadastralDimension.
    #>
    $tiers = foreach ($navn in $script:PerfHistoricalAreas.Keys) {
        $omraade = $script:PerfHistoricalAreas[$navn]
        $rolle = if ($navn -in 'tung', 'lett') { $navn } else { 'annen' }
        New-PerfTier -Key "historisk:$navn" -Role $rolle -Label $omraade.Label `
            -Filter @{ historicalAreaIds = @($omraade.Areas | ForEach-Object { $_.Id }) }
    }
    return New-PerfDimension -Name 'historisk' -Tiers @($tiers)
}

function Test-PerfHistoricalAreas {
    <#
        Sjekker at de historiske omraadene er de $PerfHistoricalAreas mener, og at
        HistoricalAreaLocation er bygget for dem.

        Uten lokasjoner gir filteret et tomt svar, og laget ville maalt det i
        stillhet. Omraadesoeket viser bare historiske omraader som har lokasjoner, saa
        sjekken trenger ingen databasetilkobling.
    #>
    $omraader = @($script:PerfHistoricalAreas.Values | ForEach-Object { $_.Areas } | Sort-Object { $_.Id } -Unique)

    $feil = foreach ($omraade in $omraader) {
        try { $funnet = Invoke-PerfApi -Path "/api/Lookup/Areas/$($omraade.Id)" -TimeoutSec 30 }
        catch { "Area $($omraade.Id) finnes ikke."; continue }

        if ($funnet.fid -ne $omraade.Fid -or $funnet.isCurrent) {
            $hva = if ($funnet.isCurrent) { 'gjeldende' } else { 'historisk' }
            "Area $($omraade.Id) er $hva $($funnet.fid) $($funnet.name), ikke historisk $($omraade.Fid)."
            continue
        }

        $sok = [uri]::EscapeDataString($funnet.name)
        $treff = @(Invoke-PerfApi -Path "/api/Lookup/Areas/Search?search=$sok&maxCount=50" -TimeoutSec 30 | ForEach-Object { $_ })
        if (-not ($treff | Where-Object { $_.id -eq $omraade.Id })) {
            "Area $($omraade.Id) ($($funnet.name)) har ingen lokasjoner i HistoricalAreaLocation."
        }
    }

    if ($feil) {
        $feil | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        Write-Host 'Kjoer Scripts/BuildHistoricalAreaLocations.sql mot databasen API-et bruker, eller rett omraadene i $PerfHistoricalAreas i Fixtures.ps1.' -ForegroundColor Red
        return $false
    }
    return $true
}

# Egendefinerte omraader (polygoner tegnet i kartet) for egendefinert-laget i Cases.ps1.
#
# HAANDPLUKKET, IKKE OPPDAGET
# Konstanter, som matrikkelenhetene, saa de ikke bytter identitet ved -RefreshFixtures.
# Hvert polygon er valgt etter hvilken vei soeket tar:
#
#   - Under 20 000 lokasjoner gaar listen som JSON (LocationListStore.MinStoredLength),
#     over det lagres den i databasen og joines.
#   - Ligger et omraade helt innenfor polygonet, deles det: omraadene leses som et
#     vanlig omraadefilter, og bare kanten sendes som liste. Grensen paa 600 000
#     lokasjoner (SearchConstants.MaxCustomAreaLocations) gjelder da kanten.
#
# Alle ligger i oslo-utsnittet, saa Locations og LocationPolygons faar ekte treff.
#
# Tallene er lokasjonene soeket maa lese som liste, maalt mot Artskart3TestMigrations
# 13.11.2026. De staar som dokumentasjon - koden bruker dem ikke.
$script:PerfCustomAreas = [ordered]@{
    skog   = @{ Label = '3 x 3 km i Nordmarka'
                Wkt   = 'POLYGON((253500 6665500,256500 6665500,256500 6668500,253500 6668500,253500 6665500))' }   #     235 lok, JSON
    liten  = @{ Label = '2 x 2 km i sentrale Oslo'
                Wkt   = 'POLYGON((261000 6648000,263000 6648000,263000 6650000,261000 6650000,261000 6648000))' }   #   6 366 lok, JSON
    tung   = @{ Label = '16 x 12 km over Oslo'
                Wkt   = 'POLYGON((254000 6642600,270000 6642600,270000 6655400,254000 6655400,254000 6642600))' }   # 123 960 lok, lagret
    stor   = @{ Label = '32 x 25 km over Oslo'
                Wkt   = 'POLYGON((246000 6636200,278000 6636200,278000 6661800,246000 6661800,246000 6636200))' }   # 276 599 lok, lagret
    # Stoerst uten omraader helt innenfor: hele listen leses.
    stripe = @{ Label = '24 km bred stripe Drammen-Lillestroem'
                Wkt   = 'POLYGON((222753 6640792,294753 6675792,305246 6654207,233246 6619207,222753 6640792))' }   # 384 500 lok, lagret
    delt   = @{ Label = '40 x 32 km, Loerenskog helt innenfor'
                Wkt   = 'POLYGON((242000 6633000,282000 6633000,282000 6665000,242000 6665000,242000 6633000))' }   # 332 739 i kanten
    mange  = @{ Label = '90 x 72 km, 15 omraader helt innenfor'
                Wkt   = 'POLYGON((217000 6613000,307000 6613000,307000 6685000,217000 6685000,217000 6613000))' }   # 222 139 i kanten
    # Stoerst kant som slipper gjennom.
    maks   = @{ Label = 'kryss med 14 km brede armer, Aas helt innenfor'
                Wkt   = 'POLYGON((182000 6642000,255000 6642000,255000 6570000,269000 6570000,269000 6642000,342000 6642000,342000 6656000,269000 6656000,269000 6728000,255000 6728000,255000 6656000,182000 6656000,182000 6642000))' }   # 471 987 i kanten
}

# Over grensen, bare for oppslaget. Soekene ville svart 400 og maalt avvisningen.
$script:PerfCustomAreaTooLarge = @{
    Label = 'kryss med 26 km brede armer, over grensen'
    Wkt   = 'POLYGON((172000 6636000,249000 6636000,249000 6559000,275000 6559000,275000 6636000,352000 6636000,352000 6662000,275000 6662000,275000 6739000,249000 6739000,249000 6662000,172000 6662000,172000 6636000))'   # 660 761 i kanten
}

function New-PerfCustomAreaDimension {
    <#
        De egendefinerte omraadene som en dimensjon, for egendefinert-laget i Cases.ps1.
        Utenfor fixtures.dimensions av samme grunn som matrikkelen, se
        New-PerfCadastralDimension.
    #>
    $tiers = foreach ($navn in $script:PerfCustomAreas.Keys) {
        $omraade = $script:PerfCustomAreas[$navn]
        $rolle = switch ($navn) { 'tung' { 'tung' } 'skog' { 'lett' } default { 'annen' } }
        New-PerfTier -Key "egendefinert:$navn" -Role $rolle -Label $omraade.Label `
            -Filter @{ customAreaWkt = $omraade.Wkt }
    }
    return New-PerfDimension -Name 'egendefinert' -Tiers @($tiers)
}

function New-PerfHiddenDimension {
    <#
        Skjulte funn (hiddenObservations) for skjult-laget i Cases.ps1.

        Dimensjonen 'skjulte' i New-PerfFixtures kommer foerst med i
        fixtures.dimensions ved neste -RefreshFixtures, som forkaster alle
        baselinjer. Laget maaler de samme to valgene som haandplukkede case
        allerede naa, med egne noekler saa de ikke kolliderer med dimensjonen naar
        den kommer. Verdiene er konstanter og trenger ikke oppdages.
    #>
    $tiers = @(
        New-PerfTier -Key 'skjult:kun'  -Role 'lett' -Label 'kun skjulte funn'         -Filter @{ hiddenObservations = 'Only' }
        New-PerfTier -Key 'skjult:alle' -Role 'tung' -Label 'alle funn, ogsaa skjulte' -Filter @{ hiddenObservations = 'Include' }
    )
    return New-PerfDimension -Name 'skjult' -Tiers $tiers
}

# Sjeldne kombinasjoner av vanlige verdier for sjelden-laget i Cases.ps1.
#
# Par-laget kombinerer bare nivaaer med samme rolle, og nivaaene er valgt etter hvor
# mange treff verdien har alene. Et par der begge verdiene er vanlige, men nesten
# aldri forekommer sammen, finnes derfor ikke der. Det er nettopp der anslagene
# bommer: optimizeren regner med gjennomsnittet per kombinasjon (395 310 for fugler +
# SE, mot 663 faktiske) og velger en plan som leser datoindeksen til TOP-en er fylt.
# Null treff er verst, for da leses hele indeksen.
#
# HAANDPLUKKET, IKKE OPPDAGET
# Konstanter, som de skjulte funnene, saa de ikke bytter identitet ved -RefreshFixtures.
# Taksongrupper kommer fra taksonomien, kategorier og funntyper fra
# SeedReferenceData, saa id-ene er de samme i alle miljoeer. Alle har hoeyst 10 000
# lokasjoner og kjoeres derfor ogsaa paa direkte-utsnittene.
#
# Tallene er observasjoner per verdi alene og sammen, og lokasjoner sammen, maalt mot
# Artskart3TestMigrations 09.12.2026. De staar som dokumentasjon - koden bruker dem ikke.
$script:PerfRarePairs = [ordered]@{
    'fugler-se'         = @{ Label = 'Fugler + Svaert hoey risiko';          Filter = @{ taxonGroupIds = @(8);  categoryIds = @(8) } }        # 35,9M + 529k:   663 obs, 133 lok
    'fugler-null'       = @{ Label = 'Fugler + Potensielt hoey risiko';      Filter = @{ taxonGroupIds = @(8);  categoryIds = @(6) } }        # 35,9M + 113k:     0
    'fisker-saarbar'    = @{ Label = 'Fisker + Saarbar';                     Filter = @{ taxonGroupIds = @(50); categoryIds = @(12) } }       #  1,3M + 4,8M: 1 335 obs, 529 lok
    'sommerfugler-null' = @{ Label = 'Sommerfugler + Svaert hoey risiko';    Filter = @{ taxonGroupIds = @(25); categoryIds = @(8) } }        #  2,2M + 529k:     0
    'karplanter-maskin' = @{ Label = 'Karplanter + machine_observation';     Filter = @{ taxonGroupIds = @(19); basisOfRecordIds = @(11) } }  #  9,4M + 898k:    64 obs,  29 lok
}

function New-PerfRarePairDimension {
    <#
        De sjeldne parene som en dimensjon, for sjelden-laget i Cases.ps1. Hvert nivaa
        er et helt par. Utenfor fixtures.dimensions av samme grunn som matrikkelen, se
        New-PerfCadastralDimension.
    #>
    $tiers = foreach ($navn in $script:PerfRarePairs.Keys) {
        $par = $script:PerfRarePairs[$navn]
        New-PerfTier -Key "sjelden:$navn" -Role 'annen' -Label $par.Label -Filter $par.Filter
    }
    return New-PerfDimension -Name 'sjelden' -Tiers @($tiers)
}

function ConvertTo-PerfHashtable {
    <#
        JSON-runden gjoer hashtables om til PSCustomObject. Filterfragmentene maa
        tilbake til hashtable for aa kunne slaas sammen til en request-kropp.
    #>
    param([object] $InputObject)

    if ($null -eq $InputObject) { return $null }

    # MERK: rekkefoelgen paa sjekkene er ikke tilfeldig.
    #
    # '-is [PSCustomObject]' er sant for tilnaermet ALT i PowerShell, fordi
    # PSCustomObject er PSObject og alle objekter kan ses som PSObject. Testes
    # den foerst, blir tallet 5 til en tom hashtable og strengen '0301' til
    # @{ Length = 4 } — filterkroppen ser riktig ut i PowerShell, men
    # serialiseres til {} og [{"Length":4}] i JSON, og API-et filtrerer paa
    # ingenting.
    #
    # Enkle verdier og samlinger maa derfor tas foerst, og et ekte
    # PSCustomObject kjennes igjen paa typenavnet.
    if ($InputObject -is [string] -or $InputObject -is [ValueType]) { return $InputObject }

    if ($InputObject -is [System.Collections.IDictionary]) {
        $result = @{}
        foreach ($key in $InputObject.Keys) { $result[$key] = ConvertTo-PerfHashtable $InputObject[$key] }
        return $result
    }

    if ($InputObject -is [System.Collections.IEnumerable]) {
        # Komma foran: uten den pakker PowerShell ut en ett-elements liste til en
        # skalar paa vei ut av funksjonen. @(11) ville blitt 11, og filteret
        # serialisert som "taxonIds": 11 i stedet for "taxonIds": [11] — som
        # System.Text.Json ikke binder til int[].
        return , @(@($InputObject) | ForEach-Object { ConvertTo-PerfHashtable $_ })
    }

    if ($InputObject.PSObject.TypeNames[0] -eq 'System.Management.Automation.PSCustomObject') {
        $result = @{}
        foreach ($prop in $InputObject.PSObject.Properties) {
            $result[$prop.Name] = ConvertTo-PerfHashtable $prop.Value
        }
        return $result
    }

    return $InputObject
}

function New-PerfTier {
    param(
        [Parameter(Mandatory)] [string]    $Key,
        [Parameter(Mandatory)] [string]    $Role,
        [Parameter(Mandatory)] [hashtable] $Filter,
        [string] $Label = ''
    )

    return [PSCustomObject]@{
        key    = $Key
        role   = $Role
        label  = $Label
        filter = $Filter
    }
}

function New-PerfDimension {
    param(
        [Parameter(Mandatory)] [string]   $Name,
        [Parameter(Mandatory)] [object[]] $Tiers
    )

    $tiers = @($Tiers | Where-Object { $null -ne $_ })
    if ($tiers.Count -eq 0) { return $null }

    return [PSCustomObject]@{ name = $Name; tiers = $tiers }
}

function Get-PerfSpreadTiers {
    <#
        Lager nivaaer for en dimensjon som har observationCount.

        ENKELTVERDIER: tung / median / lett, som foer.

        FLERE VERDIER I SAMME DIMENSJON: legges til naar $MultiFilterFactory er
        oppgitt. Ti av dimensjonene tar en array, men foer 11.09.2026 hadde bare
        fire av dem flerverdi-nivaaer - og alltid som «de N tyngste».
        Kombinasjonene tung+lett og median+lett var ikke dekket i det hele tatt.
        Det var hullet som gjorde at to institusjoner sammen kunne ta over et
        minutt i produksjon uten at suiten sa fra.
        (SQL blir IN (a, b), ikke to separate predikater - planen kan vippe fra
        seek til scan naar listen vokser, og spennet i selektivitet avgjoer.)

        Nye nivaaer faar rollen 'annen' med vilje: da havner de i enkelt-laget,
        men ikke i par- og trippellagene, som plukker paa 'tung' og 'lett'.
        Matrisen vokser dermed lineaert, ikke kvadratisk. Eksisterende
        case-noekler er uendret, saa sammenligning mot gamle baselinjer bestaar -
        de nye dukker bare opp som «nye case».

        $FilterFactory faar én id. $MultiFilterFactory faar en array av id-er.
    #>
    param(
        [Parameter(Mandatory)] [string]      $Name,
        [object]                             $Spread,
        [Parameter(Mandatory)] [scriptblock] $FilterFactory,
        [scriptblock]                        $MultiFilterFactory
    )

    if (-not $Spread) { return $null }

    $tiers = [System.Collections.Generic.List[object]]::new()
    $seen  = [System.Collections.Generic.HashSet[string]]::new()

    foreach ($item in @(
        @{ S = $Spread.Heaviest; Role = 'tung'   },
        @{ S = $Spread.Median;   Role = 'annen'  },
        @{ S = $Spread.Lightest; Role = 'lett'   })) {

        $sample = $item.S
        if (-not $sample) { continue }

        # Med faa elementer kan tung, median og lett vaere samme rad. Da ville vi
        # maalt samme spoerring tre ganger under tre navn.
        if (-not $seen.Add("$($sample.Id)")) { continue }

        $tiers.Add((New-PerfTier `
            -Key    "$Name`:$($item.Role)" `
            -Role   $item.Role `
            -Label  ("{0} ({1:N0} obs)" -f $sample.Name, $sample.Count) `
            -Filter (& $FilterFactory $sample.Id)))
    }

    # --- Flere verdier i samme dimensjon -----------------------------------
    if ($MultiFilterFactory) {
        # AllSamples, ikke All: den normaliserte lista har Id uavhengig av om
        # oppslaget kalte feltet 'id' eller 'fid'. Leses All direkte, faar
        # omraadene Area.Id i stedet for Fid, og filteret peker paa ingenting.
        $alle = @($Spread.AllSamples)

        # Posisjonene i den synkende lista. Median tas fra midten, ikke fra
        # $Spread.Median, slik at alle kombinasjonene leser samme kilde.
        $tung   = $alle[0]
        $lett   = $alle[-1]
        $median = $alle[[int]($alle.Count / 2)]

        $kombinasjoner = @(
            @{ Suffiks = 'x2-tung-tung';   Elementer = @($alle | Select-Object -First 2) },
            @{ Suffiks = 'x2-tung-lett';   Elementer = @($tung, $lett) },
            @{ Suffiks = 'x2-median-lett'; Elementer = @($median, $lett) },
            @{ Suffiks = 'x5-blandet';     Elementer = @(
                   $alle[0], $alle[[int]($alle.Count / 4)], $median,
                   $alle[[int]($alle.Count * 3 / 4)], $lett) }
        )

        foreach ($komb in $kombinasjoner) {
            $elementer = @($komb.Elementer | Where-Object { $null -ne $_ })

            # Unike id-er. Med faa elementer i dimensjonen kan tung, median og
            # lett falle sammen, og da ville «x2» vaert samme verdi to ganger -
            # altsaa et enkeltverdifilter under et navn som lover noe annet.
            $ider = @($elementer | ForEach-Object { $_.Id } | Select-Object -Unique)
            if ($ider.Count -lt 2) { continue }

            $sett = [System.Collections.Generic.HashSet[string]]::new()
            $etikett = (@($elementer | Where-Object { $sett.Add("$($_.Id)") } |
                          ForEach-Object { "{0} ({1:N0})" -f $_.Name, $_.Count }) -join ' + ')

            $tiers.Add((New-PerfTier `
                -Key    "$Name`:$($komb.Suffiks)" `
                -Role   'annen' `
                -Label  $etikett `
                -Filter (& $MultiFilterFactory $ider)))
        }
    }

    return New-PerfDimension -Name $Name -Tiers $tiers
}

function ConvertTo-PerfKeySlug {
    <# Et navn fra Lookup som del av en case-noekkel: 'Rødliste' blir 'roedliste'. #>
    param([Parameter(Mandatory)] [string] $Text)

    $slug = $Text.ToLowerInvariant().Replace('æ', 'ae').Replace('ø', 'oe').Replace('å', 'aa')
    return ($slug -replace '[^a-z0-9]+', '-').Trim('-')
}

function Get-PerfSelectAllTiers {
    <#
        Nivaaer for «Velg alle» i sidebaren: hele lista, og hele lista uten det
        tyngste elementet - det brukeren faar ved aa velge alle og saa fjerne
        for eksempel fugler.

        Filteret blir én IN-liste med alle verdiene. De andre flerverdi-nivaaene
        har hoeyst fem; her er det hele dimensjonen, og «alle» treffer
        tilnaermet alt. «Uten tyngste» fjerner verdien som ellers fyller TOP-en
        i listevisningen raskest.

        Elementer uten observasjoner tas med, fordi sidebaren viser og velger dem.
        Get-PerfSelectivitySpread luker dem bort, saa lista leses raa her.

        Rollen er 'annen', som for de andre flerverdi-nivaaene: de havner i
        enkelt-laget, ikke i par og tripler.

        Et nivaa med samme id-er som et dimensjonen allerede har
        (-ExistingIdSets) hoppes over, fordi det ville maalt samme spoerring
        under to navn. Det sjekkes, ikke antas: tung og lett plukkes paa tvers
        av alle kategoritypene, saa én kategori i én type er ikke det samme som
        tung-nivaaet.
    #>
    param(
        [Parameter(Mandatory)] [string]      $Key,
        [object[]]                           $Items,
        [string]                             $IdProperty = 'id',
        [string]                             $LabelPrefix = '',
        [string[]]                           $ExistingIdSets = @(),
        [Parameter(Mandatory)] [scriptblock] $MultiFilterFactory
    )

    $Items = @($Items | ForEach-Object { $_ } | Where-Object { $null -ne $_ -and $null -ne $_.$IdProperty })
    if ($Items.Count -eq 0) { return }

    $sumObs = { param($rader) [int64](($rader | ForEach-Object { [int64]($_.observationCount ?? 0) } | Measure-Object -Sum).Sum) }

    # Id som andre noekkel, saa valget er stabilt naar tellingene er like eller mangler.
    $tyngste = @($Items | Sort-Object -Property `
        @{ Expression = { [int64]($_.observationCount ?? 0) }; Descending = $true },
        @{ Expression = { "$($_.$IdProperty)" } })[0]
    $resten = @($Items | Where-Object { "$($_.$IdProperty)" -ne "$($tyngste.$IdProperty)" })

    $kandidater = @(
        @{ Key = $Key; Rader = $Items; Tekst = "alle" }
        @{ Key = "$Key-uten-tyngste"; Rader = $resten; Tekst = "alle unntatt $(Remove-PerfMarkup $tyngste.name)" }
    )

    foreach ($k in $kandidater) {
        $ider = @($k.Rader | ForEach-Object { $_.$IdProperty } | Select-Object -Unique)
        if ($ider.Count -eq 0) { continue }

        if ($ExistingIdSets -contains (ConvertTo-PerfIdSetKey $ider)) {
            Write-Host "  $($k.Key): samme filter som et annet nivaa, hoppes over" -ForegroundColor DarkGray
            continue
        }

        New-PerfTier -Key $k.Key -Role 'annen' `
            -Label ("{0}{1} - {2} verdier ({3:N0} obs)" -f $LabelPrefix, $k.Tekst, $ider.Count, (& $sumObs $k.Rader)) `
            -Filter (& $MultiFilterFactory $ider)
    }
}

function ConvertTo-PerfIdSetKey {
    <# Et id-sett som sammenlignbar tekst, uavhengig av rekkefoelge. #>
    param([object[]] $Ids)
    return (@($Ids | ForEach-Object { "$_" } | Sort-Object -Unique)) -join ','
}

function New-PerfFixtures {
    <#
        Kjoerer hele oppdagelsesfasen mot Lookup-endepunktene og bygger
        dimensjonskatalogen. Kalles kun ved foerste kjoering eller -RefreshFixtures.
    #>
    param([int] $TaxonSearchBudget = 80)

    Write-Host 'Bygger testdata (fixtures) fra Lookup-endepunktene...' -ForegroundColor Cyan

    $dimensions = [System.Collections.Generic.List[object]]::new()

    # --- Takson: ett nivaa per rang, pluss den letteste arten ---------------
    $taxa = Get-PerfTaxonSamples -MaxRequests $TaxonSearchBudget
    $taxonTiers = [System.Collections.Generic.List[object]]::new()
    $rankNames  = Get-PerfRankNames

    foreach ($rankId in (Get-PerfRankOrder)) {
        if (-not $taxa.Heavy.ContainsKey($rankId)) { continue }
        $s = $taxa.Heavy[$rankId]

        # Rollen 'tung' gis til Orden. Den er det tyngste nivaaet som fortsatt er
        # et realistisk brukervalg — Kingdom filtrerer i praksis ingenting bort.
        $role = if ($rankId -eq 11) { 'tung' } else { 'annen' }

        $taxonTiers.Add((New-PerfTier `
            -Key    "takson:$($rankNames[$rankId])" `
            -Role   $role `
            -Label  ("{0} ({1:N0} obs)" -f $s.Name, $s.Count) `
            -Filter @{ taxonIds = @($s.Id) }))
    }

    if ($taxa.Light.ContainsKey(22)) {
        $s = $taxa.Light[22]
        $taxonTiers.Add((New-PerfTier `
            -Key    'takson:art-lett' `
            -Role   'lett' `
            -Label  ("{0} ({1:N0} obs)" -f $s.Name, $s.Count) `
            -Filter @{ taxonIds = @($s.Id) }))
    }

    # Flere taksoner blir en UNION av delspoerringer — én per takson
    if ($taxa.Heavy.ContainsKey(19) -and $taxa.Heavy.ContainsKey(22)) {
        $taxonTiers.Add((New-PerfTier `
            -Key    'takson:union-x2' `
            -Role   'annen' `
            -Label  'slekt + art' `
            -Filter @{ taxonIds = @($taxa.Heavy[19].Id, $taxa.Heavy[22].Id) }))
    }

    $d = New-PerfDimension -Name 'takson' -Tiers $taxonTiers
    if ($d) { $dimensions.Add($d) }

    # --- Dimensjoner med observationCount fra Lookup ------------------------
    # SelectAll: lista har «Velg alle» i sidebaren, se Get-PerfSelectAllTiers.
    $lookups = @(
        @{ Name = 'taksongruppe'; Path = '/api/Lookup/TaxonGroups';    Nested = $null;         IdProp = 'id';  Field = 'taxonGroupIds';    SelectAll = $true  },
        @{ Name = 'kategori';     Path = '/api/Lookup/Categories';     Nested = 'categories';  IdProp = 'id';  Field = 'categoryIds';      SelectAll = $true  },
        @{ Name = 'institusjon';  Path = '/api/Lookup/Institutions';   Nested = $null;         IdProp = 'id';  Field = 'organizationIds';  SelectAll = $false },
        @{ Name = 'funntype';     Path = '/api/Lookup/BasisOfRecords'; Nested = $null;         IdProp = 'id';  Field = 'basisOfRecordIds'; SelectAll = $true  },
        @{ Name = 'atferd';       Path = '/api/Lookup/Behaviors';      Nested = $null;         IdProp = 'id';  Field = 'behaviorIds';      SelectAll = $true  }
    )

    foreach ($lookup in $lookups) {
        try { $response = Invoke-PerfApi -Path $lookup.Path }
        catch { Write-Warning "Kunne ikke hente $($lookup.Path): $($_.Exception.Message)"; continue }

        $items  = if ($lookup.Nested) { @($response) | ForEach-Object { $_.$($lookup.Nested) } } else { $response }
        $spread = Get-PerfSelectivitySpread -Items $items -IdProperty $lookup.IdProp -Label $lookup.Name

        $field = $lookup.Field
        $multiFilter = {
            # Komma foran: uten den pakker PowerShell ut en ett-elements
            # liste til en skalar, og filteret blir "ids": 5 i stedet for [5].
            param($ider) @{ $field = @($ider | ForEach-Object { [int]$_ }) }
        }.GetNewClosure()

        $d = Get-PerfSpreadTiers -Name $lookup.Name -Spread $spread `
            -FilterFactory {
                param($id) @{ $field = @([int]$id) }
            }.GetNewClosure() `
            -MultiFilterFactory $multiFilter

        if ($d -and $lookup.SelectAll) {
            $finnes = @($d.tiers | ForEach-Object { ConvertTo-PerfIdSetKey $_.filter[$field] })
            $alle = if ($lookup.Nested) {
                # Én «Velg alle» per kategoritype (Rødlista, Fremmedartslista), ikke på tvers.
                @($response) | Where-Object { $_.name } | ForEach-Object {
                    Get-PerfSelectAllTiers -Key "$($lookup.Name):alle-$(ConvertTo-PerfKeySlug $_.name)" `
                        -Items $_.$($lookup.Nested) -IdProperty $lookup.IdProp `
                        -LabelPrefix "$($_.name): " -ExistingIdSets $finnes -MultiFilterFactory $multiFilter
                }
            }
            else {
                Get-PerfSelectAllTiers -Key "$($lookup.Name):alle" -Items $response `
                    -IdProperty $lookup.IdProp -ExistingIdSets $finnes -MultiFilterFactory $multiFilter
            }
            $d.tiers = @($d.tiers) + @($alle)
        }

        if ($d) { $dimensions.Add($d); Write-Host ("  {0,-16} {1} nivaa" -f $lookup.Name, $d.tiers.Count) }
    }

    # --- Omraader -----------------------------------------------------------
    # AreaResponseDto pakker hver type i en AreaTypeDto med en areas-liste.
    # Verneomraader og havomraader var ikke dekket av de gamle skriptene i det
    # hele tatt. Verneomraader hoerer til de dyre: HasObservationAttributeFilters
    # inkluderer dem, mens fylker og kommuner bruker forhaandsberegnede antall.
    $areaTypes = @(
        @{ Name = 'fylke';        Prop = 'counties';        Field = 'countyIds'         },
        @{ Name = 'kommune';      Prop = 'municipalities';  Field = 'municipalityIds'   },
        @{ Name = 'verneomraade'; Prop = 'restrictedAreas'; Field = 'restrictedAreaIds' },
        @{ Name = 'havomraade';   Prop = 'oceanAreas';      Field = 'oceanAreaIds'      }
    )

    try { $areas = Invoke-PerfApi -Path '/api/Lookup/Areas' }
    catch { Write-Warning "Kunne ikke hente omraader: $($_.Exception.Message)"; $areas = $null }

    foreach ($areaType in $areaTypes) {
        if (-not $areas) { break }

        $items = $areas.$($areaType.Prop).areas
        if (-not $items) { Write-Warning "Ingen omraader av typen $($areaType.Name)"; continue }

        $spread = Get-PerfSelectivitySpread -Items $items -IdProperty 'fid' -Label $areaType.Name
        $field  = $areaType.Field

        $d = Get-PerfSpreadTiers -Name $areaType.Name -Spread $spread `
            -FilterFactory {
                param($id) @{ $field = @("$id") }
            }.GetNewClosure() `
            -MultiFilterFactory {
                param($ider) @{ $field = @($ider | ForEach-Object { "$_" }) }
            }.GetNewClosure()

        if (-not $d) { continue }

        # Mange omraader samtidig er et vanlig brukervalg og gir et helt annet
        # predikat enn ett omraade: en IN-liste i stedet for én verdi.
        #
        # ALDRI MER ENN HALVPARTEN AV DIMENSJONEN
        # Med et fast tak paa 15 valgte fylke:mange ALLE 15 fylkene i Norge.
        # Da var filteret semantisk nesten en no-op - det slapp gjennom
        # 56 685 004 av 56 685 004 fylkesrader - men kostet 1700 ms oppaa
        # gulvet, og caset laa som nummer 1, 2 og 3 paa lista over tregeste
        # kall. Vi maalte og optimaliserte paa noe ingen bruker gjoer: aa velge
        # alle fylker er det samme som aa ikke filtrere.
        #
        # Halvparten holder poenget - en lang IN-liste - uten aa degenerere.
        # Kommuner (357) og verneomraader (3394) paavirkes ikke; det er bare
        # fylke (15) og havomraade (4) som er smaa nok til aa treffe taket.
        $maksMange = [Math]::Min(15, [Math]::Max(2, [int](@($spread.All).Count / 2)))
        $mange = @($spread.All | Select-Object -First $maksMange | ForEach-Object { "$($_.fid)" })
        if ($mange.Count -gt 1) {
            # Noekkelen inneholder BEVISST ikke antallet. Het den "mange-x15" og
            # API-et en dag returnerte faerre omraader, ville noekkelen endret seg
            # og sammenligningen mot baselinen mistet casen.
            $d.tiers = @($d.tiers) + @(New-PerfTier `
                -Key    "$($areaType.Name):mange" `
                -Role   'annen' `
                -Label  "$($mange.Count) tyngste" `
                -Filter @{ $field = $mange })
        }

        $dimensions.Add($d)
        Write-Host ("  {0,-16} {1} nivaa" -f $areaType.Name, $d.tiers.Count)
    }

    # --- Datasett og prosjekt (typeahead) -----------------------------------
    # Endepunktene returnerer OrganizationDto uten observationCount, saa vi kan
    # ikke rangere paa selektivitet. Foerste og siste treff i et bredt soek gir
    # to stabile, men vilkaarlige verdier.
    foreach ($org in @(
        @{ Name = 'datasett'; Path = '/api/Lookup/Datasets?search=a&maxCount=50'; Field = 'datasetOrgIds' },
        @{ Name = 'prosjekt'; Path = '/api/Lookup/Projects?search=a&maxCount=50'; Field = 'projectOrgIds' })) {

        try { $hits = @(Invoke-PerfApi -Path $org.Path) }
        catch { Write-Warning "Kunne ikke hente $($org.Path): $($_.Exception.Message)"; continue }

        $hits = @($hits | ForEach-Object { $_ } | Where-Object { $null -ne $_.id })
        if ($hits.Count -eq 0) { Write-Warning "Ingen treff for $($org.Name)"; continue }

        $tiers = [System.Collections.Generic.List[object]]::new()
        $tiers.Add((New-PerfTier -Key "$($org.Name):tung" -Role 'tung' `
            -Label $hits[0].name -Filter @{ $($org.Field) = @([int]$hits[0].id) }))

        if ($hits.Count -gt 1) {
            $tiers.Add((New-PerfTier -Key "$($org.Name):lett" -Role 'lett' `
                -Label $hits[-1].name -Filter @{ $($org.Field) = @([int]$hits[-1].id) }))
        }

        $d = New-PerfDimension -Name $org.Name -Tiers $tiers
        if ($d) { $dimensions.Add($d); Write-Host ("  {0,-16} {1} nivaa" -f $org.Name, $d.tiers.Count) }
    }

    # --- Katalognummer ------------------------------------------------------
    # Filteret tar IDer fra typeaheaden, ikke strengen. Oppslaget selv maales som
    # eget case i Run.ps1 — gevinsten i filteret er ikke reell hvis kostnaden bare
    # er flyttet dit.
    try {
        $catalog = @(Invoke-PerfApi -Path '/api/Lookup/CatalogNumbers?search=12&maxCount=5' | ForEach-Object { $_ })
        $match   = $catalog | Where-Object { $_.observationIds.Count -gt 0 } | Select-Object -First 1

        if ($match) {
            $d = New-PerfDimension -Name 'katalognr' -Tiers @(
                New-PerfTier -Key 'katalognr:tung' -Role 'tung' `
                    -Label "$($match.catalogNumber) ($($match.observationIds.Count) obs)" `
                    -Filter @{ observationIds = @($match.observationIds) })
            if ($d) { $dimensions.Add($d); Write-Host ("  {0,-16} 1 nivaa" -f 'katalognr') }
        }
    }
    catch { Write-Warning "Kunne ikke hente katalognummer: $($_.Exception.Message)" }

    # --- Dimensjoner med faste verdier --------------------------------------
    # Disse trenger ingen oppslag. Rollene foelger selektivitet: et vidt aarsspenn
    # treffer mye (tung), et smalt treffer lite (lett).
    $dimensions.Add((New-PerfDimension -Name 'regstatus' -Tiers @(
        New-PerfTier -Key 'regstatus:tung'  -Role 'tung'  -Label 'paavist'          -Filter @{ registrationStatusId = 1 }
        New-PerfTier -Key 'regstatus:lett'  -Role 'lett'  -Label 'ikke paavist'     -Filter @{ registrationStatusId = 2 }
        New-PerfTier -Key 'regstatus:annen' -Role 'annen' -Label 'ikke gjenfunnet'  -Filter @{ registrationStatusId = 3 }
    )))

    $dimensions.Add((New-PerfDimension -Name 'bilder' -Tiers @(
        New-PerfTier -Key 'bilder:lett' -Role 'lett' -Label 'med bilder'  -Filter @{ withImages = $true }
        New-PerfTier -Key 'bilder:tung' -Role 'tung' -Label 'uten bilder' -Filter @{ withImages = $false }
    )))

    # Tagfiltrene. Rollene foelger selektivitet som ellers: den merkede
    # halvdelen er 'lett' (133k annoterte, 2k sensitive av 61M), negasjonen
    # 'tung'. Men det er den LETTE som var treg foer de filtrerte indeksene -
    # TOP 10 sortert paa dato maatte skanne 1,5 hhv. 6,3 millioner rader foer
    # ti treff hadde samlet seg. Begge retninger maales derfor.
    $dimensions.Add((New-PerfDimension -Name 'annotering' -Tiers @(
        New-PerfTier -Key 'annotering:lett' -Role 'lett' -Label 'endret av annotering'       -Filter @{ changedByAnnotation = $true }
        New-PerfTier -Key 'annotering:tung' -Role 'tung' -Label 'ikke endret av annotering'  -Filter @{ changedByAnnotation = $false }
    )))

    # Standardutvalget utelater skjulte funn, saa alle andre case maaler allerede den
    # negasjonen. Her maales de to andre valgene: kun skjulte (7 267 funn) og alle
    # funn, der verken maske eller dimensjon er aktiv.
    $dimensions.Add((New-PerfDimension -Name 'skjulte' -Tiers @(
        New-PerfTier -Key 'skjulte:lett' -Role 'lett' -Label 'kun skjulte funn'         -Filter @{ hiddenObservations = 'Only' }
        New-PerfTier -Key 'skjulte:tung' -Role 'tung' -Label 'alle funn, ogsaa skjulte' -Filter @{ hiddenObservations = 'Include' }
    )))

    $dimensions.Add((New-PerfDimension -Name 'sensitivitet' -Tiers @(
        New-PerfTier -Key 'sensitivitet:lett' -Role 'lett' -Label 'sensitive funn'      -Filter @{ sensitive = $true }
        New-PerfTier -Key 'sensitivitet:tung' -Role 'tung' -Label 'ikke sensitive funn' -Filter @{ sensitive = $false }
    )))

    # Artsbestemmelse og opprinnelse. Skannedybden for side 1 skilte dem foer
    # kolonnene kom: 708 863 rader for usikker bestemmelse mot 24 130 for innfoert,
    # mot 1 504 153 for annotering. Opprinnelse er rask fordi dataene er ferske,
    # ikke fordi de er faa - derfor maales begge retninger her ogsaa.
    $dimensions.Add((New-PerfDimension -Name 'artsbestemmelse' -Tiers @(
        New-PerfTier -Key 'artsbestemmelse:lett' -Role 'lett' -Label 'usikker artsbestemmelse' -Filter @{ uncertainIdentification = $true }
        New-PerfTier -Key 'artsbestemmelse:tung' -Role 'tung' -Label 'sikker artsbestemmelse'  -Filter @{ uncertainIdentification = $false }
    )))

    $dimensions.Add((New-PerfDimension -Name 'opprinnelse' -Tiers @(
        New-PerfTier -Key 'opprinnelse:lett' -Role 'lett' -Label 'innfoert forekomst'  -Filter @{ introduced = $true }
        New-PerfTier -Key 'opprinnelse:tung' -Role 'tung' -Label 'naturlig forekomst'  -Filter @{ introduced = $false }
    )))

    $dimensions.Add((New-PerfDimension -Name 'periode' -Tiers @(
        New-PerfTier -Key 'periode:tung'  -Role 'tung'  -Label '1970-2026'    -Filter @{ period = @{ from = 1970; to = 2026 } }
        New-PerfTier -Key 'periode:lett'  -Role 'lett'  -Label '2023-2024'    -Filter @{ period = @{ from = 2023; to = 2024 } }
        New-PerfTier -Key 'periode:annen' -Role 'annen' -Label 'sommermnd'    -Filter @{ period = @{ months = @(6, 7, 8) } }
        New-PerfTier -Key 'periode:aapen' -Role 'annen' -Label 'kun fra-aar'  -Filter @{ period = @{ from = 2015 } }
    )))

    $dimensions.Add((New-PerfDimension -Name 'koordpresisjon' -Tiers @(
        New-PerfTier -Key 'koordpresisjon:tung' -Role 'tung' -Label '0-10000 m' -Filter @{ coordinatePrecision = @{ from = 0; to = 10000 } }
        New-PerfTier -Key 'koordpresisjon:lett' -Role 'lett' -Label '0-10 m'    -Filter @{ coordinatePrecision = @{ from = 0; to = 10 } }
    )))

    $fixtures = [PSCustomObject]@{
        createdUtc = (Get-Date).ToUniversalTime().ToString('o')
        baseUrl    = $script:PerfBaseUrl
        dimensions = @($dimensions | Where-Object { $null -ne $_ })
        envelopes  = $script:PerfEnvelopes
        matrikkel  = New-PerfCadastralDimension
        historisk  = New-PerfHistoricalAreaDimension
        egendefinert = New-PerfCustomAreaDimension
        skjult     = New-PerfHiddenDimension
        sjelden    = New-PerfRarePairDimension
    }

    $antallNivaa = ($fixtures.dimensions | ForEach-Object { $_.tiers.Count } | Measure-Object -Sum).Sum
    Write-Host ("  {0} dimensjoner, {1} nivaaer totalt" -f $fixtures.dimensions.Count, $antallNivaa) -ForegroundColor Green

    return $fixtures
}

function Get-PerfFixtureSet {
    <#
        Laster fixtures fra disk, eller bygger dem hvis fila mangler eller
        -Refresh er satt.

        UTSNITTENE FRYSES IKKE
        Frysingen finnes fordi de oppdagede dataene - tyngste institusjon, letteste
        art - kan bytte identitet naar databasen vokser, og da ville sammenligningen
        maalt noe annet enn den tror. Kartutsnittene er ikke oppdaget: de er faste
        konstanter i denne fila. Leses de fra den lagrede JSON-en i stedet, blir en
        endring her stille ignorert til noen kjoerer -RefreshFixtures - som samtidig
        forkaster alle baselinjer. Derfor overstyres de alltid fra $PerfEnvelopes.
        Det samme gjelder matrikkelenhetene i $PerfCadastralUnits, de historiske
        omraadene i $PerfHistoricalAreas, de egendefinerte omraadene i
        $PerfCustomAreas, de skjulte funnene i New-PerfHiddenDimension og de sjeldne
        parene i $PerfRarePairs.
    #>
    param(
        [Parameter(Mandatory)] [string] $Path,
        [switch] $Refresh,
        [int]    $TaxonSearchBudget = 80
    )

    if ((Test-Path $Path) -and -not $Refresh) {
        $fixtures = Get-Content $Path -Raw | ConvertFrom-Json
        $antall = ($fixtures.dimensions | ForEach-Object { $_.tiers.Count } | Measure-Object -Sum).Sum
        Write-Host ("Bruker lagrede fixtures fra {0} (laget {1}, {2} dimensjoner, {3} nivaaer)" -f `
            (Split-Path -Leaf $Path), $fixtures.createdUtc, $fixtures.dimensions.Count, $antall) -ForegroundColor DarkGray
        Write-Host '  Kjoer med -RefreshFixtures for aa bygge dem paa nytt (forkaster sammenlignbarhet med gamle baselinjer).' -ForegroundColor DarkGray

        # Samme JSON-runde som resten av fixtures har vaert gjennom, slik at
        # ConvertTo-PerfHashtable ser samme form uansett hvor de kom fra.
        $ferske = $script:PerfEnvelopes | ConvertTo-Json -Depth 6 | ConvertFrom-Json
        $fixtures | Add-Member -NotePropertyName 'envelopes' -NotePropertyValue $ferske -Force
        Write-Host ("  Kartutsnitt fra Fixtures.ps1: {0}" -f $script:PerfEnvelopes.Count) -ForegroundColor DarkGray

        $matrikkel = New-PerfCadastralDimension | ConvertTo-Json -Depth 8 | ConvertFrom-Json
        $fixtures | Add-Member -NotePropertyName 'matrikkel' -NotePropertyValue $matrikkel -Force
        Write-Host ("  Matrikkelenheter fra Fixtures.ps1: {0}" -f $script:PerfCadastralUnits.Count) -ForegroundColor DarkGray

        $historisk = New-PerfHistoricalAreaDimension | ConvertTo-Json -Depth 8 | ConvertFrom-Json
        $fixtures | Add-Member -NotePropertyName 'historisk' -NotePropertyValue $historisk -Force
        Write-Host ("  Historiske omraader fra Fixtures.ps1: {0}" -f $script:PerfHistoricalAreas.Count) -ForegroundColor DarkGray

        $egendefinert = New-PerfCustomAreaDimension | ConvertTo-Json -Depth 8 | ConvertFrom-Json
        $fixtures | Add-Member -NotePropertyName 'egendefinert' -NotePropertyValue $egendefinert -Force
        Write-Host ("  Egendefinerte omraader fra Fixtures.ps1: {0}" -f $script:PerfCustomAreas.Count) -ForegroundColor DarkGray

        $skjult = New-PerfHiddenDimension | ConvertTo-Json -Depth 8 | ConvertFrom-Json
        $fixtures | Add-Member -NotePropertyName 'skjult' -NotePropertyValue $skjult -Force

        $sjelden = New-PerfRarePairDimension | ConvertTo-Json -Depth 8 | ConvertFrom-Json
        $fixtures | Add-Member -NotePropertyName 'sjelden' -NotePropertyValue $sjelden -Force
        Write-Host ("  Sjeldne par fra Fixtures.ps1: {0}" -f $script:PerfRarePairs.Count) -ForegroundColor DarkGray
        return $fixtures
    }

    $fixtures = New-PerfFixtures -TaxonSearchBudget $TaxonSearchBudget
    $fixtures | ConvertTo-Json -Depth 12 | Set-Content -Path $Path -Encoding utf8
    Write-Host "  Lagret til $(Split-Path -Leaf $Path)" -ForegroundColor DarkGray
    return $fixtures
}
