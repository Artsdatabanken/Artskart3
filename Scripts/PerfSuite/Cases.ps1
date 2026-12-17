#Requires -Version 7.0
<#
    Generering av testmatrisen.

    Dot-sources av Run.ps1. Krever at PerfLib er importert og at Fixtures.ps1 er
    dot-sourcet foerst.

    HVORFOR GENERERE I STEDET FOR AA SKRIVE FOR HAAND
    Vi har 17 filterdimensjoner. Det gir 136 par og over 600 tripler. De gamle
    skriptene dekket kanskje aatte kombinasjoner, haandplukket. Da finner vi bare
    de trege kombinasjonene vi allerede mistenkte.

    Matrisen bygges i lag, og lagene kjoeres i rekkefoelge. Det gjoer en avbrutt
    kjoering brukbar: enkeltfiltrene er ferdig maalt lenge foer triplene starter.

      enkelt     - hvert nivaa av hver dimensjon alene
      par        - alle dimensjonspar, paa tunge og lette nivaaer
      trippel    - deterministisk utvalg av tre dimensjoner
      kvadruppel - deterministisk utvalg av fire
      reise      - haandplukkede, realistiske brukerflyter med mange filtre
      matrikkel  - matrikkelenheter, alene og med utvalgte filtre
      historisk  - historiske fylker og kommuner, alene og med utvalgte filtre
      egendefinert - polygoner tegnet i kartet, alene og med utvalgte filtre
      skjult     - kun skjulte og alle funn, alene og med utvalgte filtre
      oppslag    - typeahead-endepunktene, som ikke tar filterkropp
      fasett     - tallene i filterpanelet. Bare dette laget kjører FacetCounts
      statistikk - tabellene i statistikkfanen. Bare dette laget kjører Statistics-endepunktene

    Lagene deler seg ogsaa etter hvilken kodesti de treffer. Omraadebufferen dekker
    ett og to filtre; trippel og kvadruppel gaar garantert til databasen. Enkelt- og
    par-laget er blandet, fordi kommune, fylke, havomraade, katalognr og takson under
    ordensniva blokkerer bufferen uansett hvor faa filtre som er satt.

    Utvalget av tripler er deterministisk (fast seed i Get-PerfShuffledSample).
    Uten det ville kjoering N ikke kunne sammenlignes med N-1, som er hele poenget.
#>

function Merge-PerfFilter {
    <#
        Slaar sammen filterfragmentene fra flere nivaaer til én request-kropp.
        Nivaaer fra samme dimensjon kombineres aldri, saa ingen noekler kolliderer.
    #>
    param([object[]] $Tiers)

    $body = @{}
    foreach ($tier in $Tiers) {
        $fragment = ConvertTo-PerfHashtable $tier.filter
        foreach ($key in $fragment.Keys) { $body[$key] = $fragment[$key] }
    }
    return $body
}

function New-PerfCase {
    param(
        [Parameter(Mandatory)] [string]   $Layer,
        [Parameter(Mandatory)] [object[]] $Tiers,
        [string] $KeyOverride
    )

    $tiers = @($Tiers | Where-Object { $null -ne $_ })
    if ($tiers.Count -eq 0) { return $null }

    # Noekkelen sorteres slik at den er den samme uansett hvilken rekkefoelge
    # dimensjonene ble plukket i. Den er avledet av dimensjon og nivaa, ikke av
    # navnet paa det oppslaatte elementet — ellers ville sammenligningen mot en
    # baseline brytes hver gang "tyngste institusjon" bytter identitet.
    $key = if ($KeyOverride) { $KeyOverride }
           else { (@($tiers | ForEach-Object { $_.key } | Sort-Object) -join '+') }

    return [PSCustomObject]@{
        CaseKey     = $key
        Layer       = $Layer
        Dimensions  = (@($tiers | ForEach-Object { ($_.key -split ':')[0] } | Sort-Object -Unique) -join ',')
        Label       = (@($tiers | ForEach-Object { $_.label }) -join ' | ')
        Filter      = Merge-PerfFilter -Tiers $tiers
        LookupPath  = $null
    }
}

function Get-PerfTierByRole {
    param([object] $Dimension, [string] $Role)
    return @($Dimension.tiers | Where-Object { $_.role -eq $Role }) | Select-Object -First 1
}

function Get-PerfTierByKey {
    param([object[]] $Dimensions, [string] $Key)
    foreach ($d in $Dimensions) {
        $hit = @($d.tiers | Where-Object { $_.key -eq $Key }) | Select-Object -First 1
        if ($hit) { return $hit }
    }
    return $null
}

function New-PerfCaseMatrix {
    <#
        Bygger hele case-lista for det valgte nivaaet.

        -Level styrer bredden:
          Quick    enkeltfiltre og oppslag. Minutter.
          Standard + alle par paa tunge nivaaer, et utvalg tripler, reiser.
          Full     + alle par ogsaa paa lette nivaaer, langt flere tripler.
    #>
    param(
        [Parameter(Mandatory)] [object] $Fixtures,
        [ValidateSet('Quick', 'Standard', 'Full')] [string] $Level = 'Standard',
        [int] $Seed = 20260909
    )

    $dims  = @($Fixtures.dimensions)
    $cases = [System.Collections.Generic.List[object]]::new()

    # --- Lag 1: enkeltfiltre ------------------------------------------------
    # Referansecasen uten filter maa vaere med. Endrer den seg, er det ikke
    # filtrene som har blitt tregere, men noe under dem.
    $cases.Add([PSCustomObject]@{
        CaseKey = 'ingen-filter'; Layer = 'enkelt'; Dimensions = ''
        Label = 'referanse uten filter'; Filter = @{}; LookupPath = $null
    })

    foreach ($d in $dims) {
        foreach ($tier in $d.tiers) {
            $case = New-PerfCase -Layer 'enkelt' -Tiers @($tier)
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 2: alle dimensjonspar -----------------------------------------
    # Begge roller er tatt med med vilje. Omraadetellingene er tregest for TUNGE
    # filtre, listevisningen for LETTE. Ett av nivaaene ville skjult halvparten
    # av problemene.
    if ($Level -ne 'Quick') {
        $roller = if ($Level -eq 'Full') { @('tung', 'lett') } else { @('tung') }

        for ($i = 0; $i -lt $dims.Count; $i++) {
            for ($j = $i + 1; $j -lt $dims.Count; $j++) {
                foreach ($rolle in $roller) {
                    $a = Get-PerfTierByRole -Dimension $dims[$i] -Role $rolle
                    $b = Get-PerfTierByRole -Dimension $dims[$j] -Role $rolle
                    if (-not $a -or -not $b) { continue }

                    $case = New-PerfCase -Layer 'par' -Tiers @($a, $b)
                    if ($case) { $cases.Add($case) }
                }
            }
        }
    }

    # --- Lag 3: tripler -----------------------------------------------------
    # Alle tripler ville vaert over 600 kombinasjoner ganget med endepunktene.
    # Vi trekker et deterministisk utvalg i stedet.
    #
    # Tre eller flere filtre er den ENE stien omraadebufferen aldri dekker: den har
    # ett- og toernivaa, ikke tre. Blokkerte filtre (kommune, fylke, havomraade,
    # katalognr, takson under ordensniva) gaar ogsaa til databasen, men de finnes
    # allerede i mengde blant enkelt- og par-casene. Rene "for mange filtre"-case
    # var derimot bare 51 av 519, saa utvalget er doblet.
    if ($Level -ne 'Quick') {
        $antallTripler = if ($Level -eq 'Full') { 300 } else { 60 }

        $alleTripler = [System.Collections.Generic.List[object]]::new()
        for ($i = 0; $i -lt $dims.Count; $i++) {
            for ($j = $i + 1; $j -lt $dims.Count; $j++) {
                for ($k = $j + 1; $k -lt $dims.Count; $k++) {
                    $alleTripler.Add(@($dims[$i], $dims[$j], $dims[$k]))
                }
            }
        }

        $valgte = Get-PerfShuffledSample -Items $alleTripler.ToArray() -Count $antallTripler -Seed $Seed

        $n = 0
        foreach ($trippel in $valgte) {
            # Veksler rolle slik at utvalget dekker begge endene av
            # selektivitetsskalaen, ikke bare den ene.
            $rolle = if ($n % 2 -eq 0) { 'tung' } else { 'lett' }
            $n++

            $tiers = @($trippel | ForEach-Object {
                (Get-PerfTierByRole -Dimension $_ -Role $rolle) ?? ($_.tiers[0])
            })
            if (@($tiers | Where-Object { $_ }).Count -lt 3) { continue }

            $case = New-PerfCase -Layer 'trippel' -Tiers $tiers
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 4: kvadrupler --------------------------------------------------
    # Fire dimensjoner. Samme begrunnelse som triplene, men lenger ut: her er
    # tellingen garantert databasedrevet, og filtrene skjaerer hverandre saa smalt
    # at optimalisereren maa velge rekkefoelge paa predikatene. Det er der
    # bitmap-selektiviteten historisk har bommet.
    #
    # Eget seed-tillegg slik at utvalget ikke blir de samme dimensjonene som
    # triplene bare med én til paa slutten.
    if ($Level -ne 'Quick') {
        $antallKvadrupler = if ($Level -eq 'Full') { 120 } else { 30 }

        $alleKvadrupler = [System.Collections.Generic.List[object]]::new()
        for ($i = 0; $i -lt $dims.Count; $i++) {
            for ($j = $i + 1; $j -lt $dims.Count; $j++) {
                for ($k = $j + 1; $k -lt $dims.Count; $k++) {
                    for ($l = $k + 1; $l -lt $dims.Count; $l++) {
                        $alleKvadrupler.Add(@($dims[$i], $dims[$j], $dims[$k], $dims[$l]))
                    }
                }
            }
        }

        $valgteKvad = Get-PerfShuffledSample -Items $alleKvadrupler.ToArray() `
            -Count $antallKvadrupler -Seed ($Seed + 1)

        $n = 0
        foreach ($kvad in $valgteKvad) {
            $rolle = if ($n % 2 -eq 0) { 'tung' } else { 'lett' }
            $n++

            $tiers = @($kvad | ForEach-Object {
                (Get-PerfTierByRole -Dimension $_ -Role $rolle) ?? ($_.tiers[0])
            })
            if (@($tiers | Where-Object { $_ }).Count -lt 4) { continue }

            $case = New-PerfCase -Layer 'kvadruppel' -Tiers $tiers
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 5: realistiske brukerflyter ------------------------------------
    # Haandplukket, i motsetning til resten. Disse skal ligne det brukerne
    # faktisk gjoer, og er de casene det er verdt aa se paa foerst i rapporten.
    if ($Level -ne 'Quick') {
        $reiser = @(
            @{ Navn = 'reise:artsjakt';       Keys = @('takson:art-lett', 'fylke:tung', 'periode:lett') },
            @{ Navn = 'reise:forvaltning';    Keys = @('kategori:tung', 'kommune:tung', 'periode:tung') },
            # Som forvaltning, men med «Velg alle» på Rødlista og så den tyngste
            # kategorien fjernet igjen, slik «Velg alle» typisk brukes.
            @{ Navn = 'reise:roedlista-uten-tyngste'; Keys = @('kategori:alle-roedliste-uten-tyngste', 'kommune:tung', 'periode:tung') },
            @{ Navn = 'reise:institusjon';    Keys = @('institusjon:lett', 'periode:tung', 'bilder:tung') },
            @{ Navn = 'reise:verneomraade';   Keys = @('verneomraade:tung', 'taksongruppe:tung', 'periode:lett') },
            @{ Navn = 'reise:marin';          Keys = @('havomraade:tung', 'taksongruppe:tung', 'funntype:tung') },
            @{ Navn = 'reise:kartlegging';    Keys = @('takson:Order', 'kommune:mange', 'koordpresisjon:lett', 'periode:tung') },
            @{ Navn = 'reise:datasett';       Keys = @('datasett:tung', 'fylke:tung', 'periode:tung') },
            @{ Navn = 'reise:alt-paa-en-gang'; Keys = @(
                'takson:Order', 'kategori:tung', 'taksongruppe:tung', 'institusjon:tung',
                'kommune:mange', 'periode:tung', 'koordpresisjon:tung', 'funntype:tung') }
        )

        foreach ($reise in $reiser) {
            $tiers = @($reise.Keys | ForEach-Object { Get-PerfTierByKey -Dimensions $dims -Key $_ } | Where-Object { $_ })

            # Reisen droppes hvis noe mangler. Et delvis filter ville faatt samme
            # navn som den fulle reisen i baselinen, og sammenligningen ville
            # sammenlignet to ulike spoerringer.
            if ($tiers.Count -ne $reise.Keys.Count) {
                Write-Warning "$($reise.Navn): mangler nivaa, hoppes over"
                continue
            }

            $case = New-PerfCase -Layer 'reise' -Tiers $tiers -KeyOverride $reise.Navn
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 6: matrikkelenheter -------------------------------------------
    # Eget lag, ikke en dimensjon i parene - se New-PerfCadastralDimension.
    #
    # Matrikkelfilteret gaar utenom begge tellebufferne, og OR-es med
    # omraadefiltrene paa LocationId. Kombinasjonene er valgt etter kodestiene det
    # treffer:
    #   omraade     eiendommen blir en egen gren ved siden av omraadene: UNION
    #               ALL mot indekstabellen, en ekstra gren i listevisningen, og
    #               omraadetellingene fra bufferen pluss eiendommens treff
    #               utenfor omraadene
    #   listedybde  lette filtre, der TOP-en maa lese langt foer den er fylt
    #   buffer      kombinasjoner bufferne ellers ville svart paa
    #   grening     to institusjoner gaar gjennom GetBranchedObservationIdsAsync
    #
    # Enkeltcasene kjoeres foerst. Lokasjonene til en eiendom bufres i en time, saa
    # STIntersects-kostnaden havner i den kalde tiden til foerste case per eiendom.
    $matrikkel = $Fixtures.matrikkel
    if ($matrikkel) {
        $matrikkelCase = if ($Level -eq 'Quick') {
            @(@{ Keys = @('matrikkel:tung') }, @{ Keys = @('matrikkel:lett') })
        }
        else {
            @($matrikkel.tiers | ForEach-Object { @{ Keys = @($_.key) } }) + @(
                # omraade
                @{ Keys = @('matrikkel:tung', 'kommune:tung') },
                @{ Keys = @('matrikkel:tung', 'fylke:tung') },
                @{ Keys = @('matrikkel:tung', 'verneomraade:tung') },
                @{ Keys = @('matrikkel:lett', 'kommune:mange') },
                @{ Keys = @('matrikkel:stor', 'kommune:tung') },
                # listedybde
                @{ Keys = @('matrikkel:tung', 'periode:lett') },
                @{ Keys = @('matrikkel:tung', 'taksongruppe:lett') },
                @{ Keys = @('matrikkel:lett', 'takson:Order') },
                @{ Keys = @('matrikkel:stor', 'periode:lett') },
                # buffer
                @{ Keys = @('matrikkel:tung', 'taksongruppe:tung') },
                @{ Keys = @('matrikkel:tung', 'kategori:tung') },
                # grening
                @{ Keys = @('matrikkel:tung', 'institusjon:x2-tung-lett') },
                # En grunneier som ser hvilke fugler som er sett paa gaarden.
                @{ Keys = @('matrikkel:median', 'taksongruppe:tung', 'periode:lett'); Navn = 'reise:eiendom' }
            )
        }

        $alleDims = @($dims) + @($matrikkel)
        foreach ($m in $matrikkelCase) {
            $tiers = @($m.Keys | ForEach-Object { Get-PerfTierByKey -Dimensions $alleDims -Key $_ } | Where-Object { $_ })

            # Samme grunn som for reisene: et delvis filter ville faatt samme noekkel
            # som det fulle i baselinen.
            if ($tiers.Count -ne $m.Keys.Count) {
                Write-Warning "$($m.Keys -join '+'): mangler nivaa, hoppes over"
                continue
            }

            $case = New-PerfCase -Layer 'matrikkel' -Tiers $tiers -KeyOverride $m.Navn
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 7: historiske omraader ------------------------------------------
    # Eget lag av samme grunn som matrikkelen - se New-PerfHistoricalAreaDimension.
    #
    # Historiske omraader gaar utenom begge tellebufferne og minnelageret for
    # polygoner, og slaas opp via lokasjonene i LocationAreas. De har alltid
    # RECOMPILE, fordi et fylke har flere hundre ganger saa mange lokasjoner som en
    # kommune. Kombinasjonene er valgt etter kodestiene det treffer:
    #   omraade     omraadet blir en egen gren ved siden av de gjeldende omraadene,
    #               og omraadetellingene faar dets treff utenfor dem lagt til
    #   listedybde  lette filtre, der den datosorterte TOP-en maa lese langt
    #   plan        tunge og lette filtre paa store og smaa omraader
    #   grening     to institusjoner gaar gjennom GetBranchedObservationIdsAsync
    #   matrikkel   OR mellom de to lokasjonsbaserte filtrene
    $historisk = $Fixtures.historisk
    if ($historisk) {
        $historiskCase = if ($Level -eq 'Quick') {
            @(@{ Keys = @('historisk:tung') }, @{ Keys = @('historisk:lett') })
        }
        else {
            @($historisk.tiers | ForEach-Object { @{ Keys = @($_.key) } }) + @(
                # omraade
                @{ Keys = @('historisk:tung', 'kommune:tung') },
                @{ Keys = @('historisk:kommune', 'fylke:tung') },
                @{ Keys = @('historisk:lett', 'kommune:mange') },
                # listedybde
                @{ Keys = @('historisk:tung', 'periode:lett') },
                @{ Keys = @('historisk:tung', 'taksongruppe:lett') },
                @{ Keys = @('historisk:kommune', 'takson:Order') },
                # plan
                @{ Keys = @('historisk:tung', 'taksongruppe:tung') },
                @{ Keys = @('historisk:lett', 'taksongruppe:tung') },
                @{ Keys = @('historisk:tung', 'kategori:tung') },
                # grening
                @{ Keys = @('historisk:tung', 'institusjon:x2-tung-lett') },
                # matrikkel
                @{ Keys = @('historisk:kommune', 'matrikkel:tung') },
                # Hvilke fugler er sett i gamle Baerum kommune de siste aarene?
                @{ Keys = @('historisk:kommune', 'taksongruppe:tung', 'periode:lett'); Navn = 'reise:historisk' }
            )
        }

        $alleDims = @($dims) + @($matrikkel) + @($historisk) | Where-Object { $_ }
        foreach ($h in $historiskCase) {
            $tiers = @($h.Keys | ForEach-Object { Get-PerfTierByKey -Dimensions $alleDims -Key $_ } | Where-Object { $_ })

            if ($tiers.Count -ne $h.Keys.Count) {
                Write-Warning "$($h.Keys -join '+'): mangler nivaa, hoppes over"
                continue
            }

            $case = New-PerfCase -Layer 'historisk' -Tiers $tiers -KeyOverride $h.Navn
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 8: egendefinerte omraader --------------------------------------
    # Eget lag, som matrikkelen, og av samme grunn: som dimensjon i parene ville det
    # endret utvalget og noeklene for alle de andre casene. Se $PerfCustomAreas.
    #
    # OPPSLAGET FOERST, OG KALDT
    # Frontend kaller POST /api/Lookup/CustomArea naar tegningen er ferdig. Det finner
    # lokasjonene, deler polygonet og starter lagringen av listen i bakgrunnen, og
    # svaret bufres en time. Bare foerste kall maaler arbeidet, saa oppslagene kjoeres
    # én gang (LookupRuns), og foer soekene, som ellers ville bufret det. De ligger i
    # oppslag-laget fordi Run.ps1 kjenner oppslag paa laget; -Layer egendefinert
    # kjoerer derfor soekene uten dem.
    #
    # Kombinasjonene er valgt etter kodestiene:
    #   tetthet   tunge og sjeldne filtre mot én spoerring for alle lokasjonene
    #   deling    omraadene helt innenfor leses hvert for seg, nyeste foerst; sjeldne
    #             filtre faar grenene til aa lese langt
    #   omraade   med kommune, matrikkel eller historisk omraade deles ikke
    #             polygonet, og hele listen gaar til databasen sammen med det andre
    #             filteret
    #   skjulte   kun skjulte funn leses fra sin egen indeks, ikke per omraade
    $egendefinert = $Fixtures.egendefinert
    if ($egendefinert) {
        $oppslagNavn = if ($Level -eq 'Quick') { @('tung', 'delt') }
                       else { @($egendefinert.tiers | ForEach-Object { $_.key -replace '^egendefinert:', '' }) }
        $polygonOppslag = @($oppslagNavn | ForEach-Object {
            $tier = Get-PerfTierByKey -Dimensions @($egendefinert) -Key "egendefinert:$_"
            @{ Key = "oppslag:egendefinert-$_"; Wkt = $tier.filter.customAreaWkt; Label = $tier.label }
        })
        $polygonOppslag += @{ Key = 'oppslag:egendefinert-forstor'; Wkt = $script:PerfCustomAreaTooLarge.Wkt
                              Label = $script:PerfCustomAreaTooLarge.Label }

        foreach ($o in $polygonOppslag) {
            $cases.Add([PSCustomObject]@{
                CaseKey = $o.Key; Layer = 'oppslag'; Dimensions = ''
                Label = "POST /api/Lookup/CustomArea: $($o.Label)"; Filter = $null
                LookupPath = '/api/Lookup/CustomArea'; LookupBody = @{ wkt = $o.Wkt }; LookupRuns = 1
            })
        }

        $egendefinertCase = if ($Level -eq 'Quick') {
            @(@{ Keys = @('egendefinert:tung') }, @{ Keys = @('egendefinert:delt') })
        }
        else {
            @($egendefinert.tiers | ForEach-Object { @{ Keys = @($_.key) } }) + @(
                # tetthet
                @{ Keys = @('egendefinert:tung', 'taksongruppe:tung') },
                @{ Keys = @('egendefinert:tung', 'taksongruppe:lett') },
                @{ Keys = @('egendefinert:tung', 'kategori:lett') },
                @{ Keys = @('egendefinert:tung', 'periode:lett') },
                @{ Keys = @('egendefinert:tung', 'bilder:lett') },
                @{ Keys = @('egendefinert:stor', 'taksongruppe:tung') },
                # deling
                @{ Keys = @('egendefinert:delt', 'taksongruppe:tung') },
                @{ Keys = @('egendefinert:delt', 'kategori:lett') },
                @{ Keys = @('egendefinert:mange', 'taksongruppe:lett') },
                @{ Keys = @('egendefinert:mange', 'kategori:tung') },
                @{ Keys = @('egendefinert:maks', 'taksongruppe:tung') },
                # omraade
                @{ Keys = @('egendefinert:tung', 'kommune:mange') },
                @{ Keys = @('egendefinert:tung', 'matrikkel:tung') },
                @{ Keys = @('egendefinert:delt', 'historisk:kommune') },
                # skjulte
                @{ Keys = @('egendefinert:delt', 'skjult:kun') },
                # En ornitolog som ser hvilke fugler som er sett rundt Oslo de siste aarene.
                @{ Keys = @('egendefinert:stor', 'taksongruppe:tung', 'periode:lett'); Navn = 'reise:egendefinert' }
            )
        }

        $alleDims = @(@($dims) + @($matrikkel) + @($Fixtures.historisk) + @($egendefinert) + @($Fixtures.skjult) |
            Where-Object { $null -ne $_ })
        foreach ($e in $egendefinertCase) {
            $tiers = @($e.Keys | ForEach-Object { Get-PerfTierByKey -Dimensions $alleDims -Key $_ } | Where-Object { $_ })

            # Samme grunn som for reisene: et delvis filter ville faatt samme noekkel
            # som det fulle i baselinen.
            if ($tiers.Count -ne $e.Keys.Count) {
                Write-Warning "$($e.Keys -join '+'): mangler nivaa, hoppes over"
                continue
            }

            $case = New-PerfCase -Layer 'egendefinert' -Tiers $tiers -KeyOverride $e.Navn
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 9: skjulte funn ------------------------------------------------
    # Eget lag fordi dimensjonen 'skjulte' ikke er i fixtures.json foer neste
    # -RefreshFixtures - se New-PerfHiddenDimension. Alle andre case maaler
    # standardvalget, der skjulte funn utelates.
    #
    # Kun skjulte funn er 7 267 av 61 millioner. Listevisningen leser dem fra
    # IX_Observation_HiddenByAnnotation og hopper over grenene per omraade og per
    # verdi, som ellers maatte lest hele omraadet foer siden var fylt.
    # Kombinasjonene er valgt etter kodestiene:
    #   omraade   ett, mange og over taket for grenene
    #   grening   to institusjoner gaar ellers gjennom GetBranchedObservationIdsAsync
    #   historisk ID-spoerringen for historiske omraader
    #   alle      uten maske i tellebufferne, og uten predikatet i grenene
    $skjult = $Fixtures.skjult
    if ($skjult) {
        $skjultCase = if ($Level -eq 'Quick') {
            @(@{ Keys = @('skjult:kun') }, @{ Keys = @('skjult:kun', 'fylke:mange') })
        }
        else {
            @($skjult.tiers | ForEach-Object { @{ Keys = @($_.key) } }) + @(
                # omraade
                @{ Keys = @('skjult:kun', 'fylke:tung') },
                @{ Keys = @('skjult:kun', 'kommune:mange') },
                @{ Keys = @('skjult:kun', 'fylke:mange') },
                # grening
                @{ Keys = @('skjult:kun', 'institusjon:x2-tung-lett') },
                # historisk
                @{ Keys = @('skjult:kun', 'historisk:tung') },
                # En annoterer som gaar gjennom de skjulte fuglefunnene.
                @{ Keys = @('skjult:kun', 'taksongruppe:tung') },
                # alle
                @{ Keys = @('skjult:alle', 'fylke:tung') }
            )
        }

        $alleDims = @(@($dims) + @($Fixtures.historisk) + @($skjult) | Where-Object { $null -ne $_ })
        foreach ($k in $skjultCase) {
            $tiers = @($k.Keys | ForEach-Object { Get-PerfTierByKey -Dimensions $alleDims -Key $_ } | Where-Object { $_ })

            if ($tiers.Count -ne $k.Keys.Count) {
                Write-Warning "$($k.Keys -join '+'): mangler nivaa, hoppes over"
                continue
            }

            $case = New-PerfCase -Layer 'skjult' -Tiers $tiers
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 12: sjeldne par ------------------------------------------------
    # To vanlige verdier som nesten aldri forekommer sammen, se $PerfRarePairs i
    # Fixtures.ps1. Quick tar fugler + SE og et par uten treff.
    $sjelden = $Fixtures.sjelden
    if ($sjelden) {
        $sjeldenTiers = if ($Level -eq 'Quick') {
            @($sjelden.tiers | Where-Object { $_.key -in 'sjelden:fugler-se', 'sjelden:fugler-null' })
        }
        else {
            @($sjelden.tiers)
        }

        foreach ($tier in $sjeldenTiers) {
            $case = New-PerfCase -Layer 'sjelden' -Tiers @($tier)
            if ($case) { $cases.Add($case) }
        }
    }

    # --- Lag 5: oppslag (typeahead) ----------------------------------------
    # Strengsoeket forsvant ikke fra loesningen, det flyttet hit da filtrene gikk
    # over til aa ta IDer. Maales derfor for seg: gevinsten i filterspoerringen er
    # ikke reell hvis kostnaden bare er flyttet til oppslaget.
    #
    # Blir katalognummer tregt, sjekk om soeket har blitt gjort om til delstreng
    # ('%x%') — det kan ikke bruke IX_Observation_CatalogNumber.
    $oppslag = @(
        @{ Key = 'oppslag:datasett';        Path = '/api/Lookup/Datasets?search=a'          },
        @{ Key = 'oppslag:prosjekt';        Path = '/api/Lookup/Projects?search=a'          },
        @{ Key = 'oppslag:institusjoner';   Path = '/api/Lookup/Institutions'               },
        @{ Key = 'oppslag:katalognr-kort';  Path = '/api/Lookup/CatalogNumbers?search=12'   },
        @{ Key = 'oppslag:katalognr-lang';  Path = '/api/Lookup/CatalogNumbers?search=123456' },
        @{ Key = 'oppslag:artstre-rot';     Path = '/api/Lookup/TaxonTree'                  },
        @{ Key = 'oppslag:omraader';        Path = '/api/Lookup/Areas'                      },
        # To tegn er det korteste feltet soeker paa, og gir flest treff.
        @{ Key = 'oppslag:omraadesoek';     Path = '/api/Lookup/Areas/Search?search=os'     }
    )

    # Omrisset til den stoerste eiendommen, som WKT. Kjoeres etter matrikkel-laget,
    # saa geometrien er bufret og det er serialiseringen som maales.
    $stor = if ($matrikkel) { Get-PerfTierByKey -Dimensions @($matrikkel) -Key 'matrikkel:stor' }
    if ($stor) {
        $id = [uri]::EscapeDataString(@($stor.filter.cadastralUnitIds)[0])
        $oppslag += @{ Key = 'oppslag:matrikkel'; Path = "/api/Lookup/CadastralUnit?id=$id" }
    }

    foreach ($o in $oppslag) {
        $cases.Add([PSCustomObject]@{
            CaseKey = $o.Key; Layer = 'oppslag'; Dimensions = ''
            Label = $o.Path; Filter = $null; LookupPath = $o.Path
        })
    }

    # --- Lag 10: tallene i filterpanelet -------------------------------------
    # Eget lag, sist, med egne nøkler. Kjørte FacetCounts på casene over, ville
    # spørringene varmet opp bufferpoolen for målingene som kommer etter, og gamle
    # baselinjer vært vanskeligere å sammenligne med.
    #
    # Casene er valgt etter kilden tallene kommer fra. Varianten en-gruppe ber om atferd,
    # som ingen av filtrene bruker, så gruppens eget valg ikke endrer dekningen:
    #   buffer    ingen-filter og dekket
    #   telling   bred og bred-fylke har to og tre filtre, mer enn bufferen dekker
    #   lokasjon  historiske og egendefinerte områder telles alltid. Egendefinerte
    #             områder enten som liste eller delt i områder og en kant
    #   maske     skjulte funn, fra bufferen
    $fasettCase = @(
        @{ Navn = 'ingen-filter';       Keys = @() },
        @{ Navn = 'dekket';             Keys = @('taksongruppe:tung') },
        @{ Navn = 'bred';               Keys = @('taksongruppe:tung', 'kategori:tung') },
        @{ Navn = 'historisk';          Keys = @('historisk:tung') },
        @{ Navn = 'egendefinert-liste'; Keys = @('egendefinert:tung') },
        @{ Navn = 'egendefinert-delt';  Keys = @('egendefinert:delt') }
    )
    if ($Level -ne 'Quick') {
        $fasettCase += @(
            @{ Navn = 'bred-fylke';                     Keys = @('taksongruppe:tung', 'kategori:tung', 'fylke:tung') },
            @{ Navn = 'historisk-taksongruppe';         Keys = @('historisk:tung', 'taksongruppe:tung') },
            @{ Navn = 'egendefinert-delt-taksongruppe'; Keys = @('egendefinert:delt', 'taksongruppe:tung') },
            @{ Navn = 'egendefinert-maks';              Keys = @('egendefinert:maks') },
            @{ Navn = 'skjult';                         Keys = @('skjult:kun') }
        )
    }

    $alleDims = @(@($dims) + @($Fixtures.historisk) + @($egendefinert) + @($skjult) | Where-Object { $null -ne $_ })
    foreach ($f in $fasettCase) {
        $caseKey = "fasett:$($f.Navn)"

        # New-PerfCase krever minst ett nivå.
        if ($f.Keys.Count -eq 0) {
            $cases.Add([PSCustomObject]@{
                CaseKey = $caseKey; Layer = 'fasett'; Dimensions = ''
                Label = 'uten filter'; Filter = @{}; LookupPath = $null
            })
            continue
        }

        $tiers = @($f.Keys | ForEach-Object { Get-PerfTierByKey -Dimensions $alleDims -Key $_ } | Where-Object { $_ })
        if ($tiers.Count -ne $f.Keys.Count) {
            Write-Warning "${caseKey}: mangler nivå, hoppes over"
            continue
        }

        $cases.Add((New-PerfCase -Layer 'fasett' -Tiers $tiers -KeyOverride $caseKey))
    }

    # --- Lag 11: statistikkfanen ----------------------------------------------
    # Eget lag, sist, av samme grunn som fasett-laget. Casene er valgt etter kilden:
    #   buffer   ingen-filter og ett filter, også område og periode
    #   telling  bred har to filtre, art et takson under ordensnivå
    $statistikkCase = @(
        @{ Navn = 'ingen-filter';  Keys = @() },
        @{ Navn = 'taksongruppe';  Keys = @('taksongruppe:tung') },
        @{ Navn = 'fylke';         Keys = @('fylke:tung') },
        @{ Navn = 'periode';       Keys = @('periode:tung') },
        @{ Navn = 'institusjon';   Keys = @('institusjon:tung') },
        @{ Navn = 'bred';          Keys = @('taksongruppe:tung', 'kategori:tung') },
        @{ Navn = 'art';           Keys = @('takson:Species') }
    )

    foreach ($s in $statistikkCase) {
        $caseKey = "statistikk:$($s.Navn)"

        if ($s.Keys.Count -eq 0) {
            $cases.Add([PSCustomObject]@{
                CaseKey = $caseKey; Layer = 'statistikk'; Dimensions = ''
                Label = 'uten filter'; Filter = @{}; LookupPath = $null
            })
            continue
        }

        $tiers = @($s.Keys | ForEach-Object { Get-PerfTierByKey -Dimensions $dims -Key $_ } | Where-Object { $_ })
        if ($tiers.Count -ne $s.Keys.Count) {
            Write-Warning "${caseKey}: mangler nivå, hoppes over"
            continue
        }

        $cases.Add((New-PerfCase -Layer 'statistikk' -Tiers $tiers -KeyOverride $caseKey))
    }

    return $cases
}

function Get-PerfDirectClusterCaseKeys {
    <#
        Casene direkte-utsnittene kjoerer: filtre kartet viser i direkte klustering,
        altsaa med hoeyst 10 000 lokasjoner etter LocationCount. Bredere filtre hentes
        aldri med et saa stort utsnitt.

        De sjeldne parene har alle faa nok. Enkeltfiltrene er maalt mot
        Artskart3TestMigrations 09.12.2026 med verdiene i fixtures.json; de seks foerste
        har under 500 observasjoner, datasett:lett 6 439 lokasjoner, regstatus:lett
        5 977 og sensitivitet:lett 1 279. En -RefreshFixtures kan bytte verdiene.
    #>
    $sjeldne = @($script:PerfRarePairs.Keys | ForEach-Object { "sjelden:$_" })
    return @($sjeldne) + @(
        'takson:art-lett', 'taksongruppe:lett', 'kategori:lett', 'institusjon:lett',
        'funntype:lett', 'katalognr:tung',
        'datasett:lett', 'regstatus:lett', 'sensitivitet:lett'
    )
}

function Test-PerfEndpointRunsCase {
    <#
        Skal dette endepunktet kjoeres for dette caset?

        Uten begrensninger kjoeres hvert endepunkt for hvert case. To valgfrie
        egenskaper snevrer inn:

          Layers   - bare case i disse lagene (enkelt, par, trippel, ...)
          CaseKeys - bare disse konkrete casene

        Er begge satt maa begge stemme. Oppslagscasene gaar aldri hit; de kjoerer
        sitt eget GET-kall i Run.ps1.

        Fasett-laget og FacetCounts hører bare sammen med hverandre, og det samme gjør
        statistikk-laget og Statistics-endepunktene. Uten den regelen ville endepunktene
        uten begrensninger målt disse casene på nytt.
    #>
    param([Parameter(Mandatory)] $Endpoint, [Parameter(Mandatory)] $Case)

    if (($Case.Layer -eq 'fasett') -ne ($Endpoint.Endpoint -eq 'FacetCounts')) { return $false }
    if (($Case.Layer -eq 'statistikk') -ne ($Endpoint.Endpoint -like 'Statistics*')) { return $false }

    if ($Endpoint.Layers   -and $Endpoint.Layers   -notcontains $Case.Layer)   { return $false }
    if ($Endpoint.CaseKeys -and $Endpoint.CaseKeys -notcontains $Case.CaseKey) { return $false }
    return $true
}

function New-PerfEndpointMatrix {
    <#
        Hvilke endepunkter hvert filter kjoeres mot.

        AREAMARKERS KJOERES BARE UFILTRERT
        Frontend henter AreaMarkers noeyaktig to ganger per sidelast, ufiltrert,
        ett kall per zoomnivaa (prefetchAreaGeometries). Geometrien legges saa i en
        klientside cache som aldri toemmes, og alle senere filterendringer gaar til
        AreaCounts. Filtrert AreaMarkers forekommer ikke.

        Suiten maalte tidligere 1012 filtrerte AreaMarkers-kall. De maalte riktignok
        tellestien, men med geometrilasting, WKT-konvertering og 21 MB serialisering
        oppaa - stoey som skjulte det vi faktisk ville maale. CaseKeys = ingen-filter
        kjoerer dem bare for referansecaset.

        AREACOUNTS ER METRIKKEN FOR TELLESTIEN
        Samme FilterAndComputeCounts som AreaMarkers, uten geometri. Endepunktet har
        fem minutters minnecache per filter (SearchService), saa bare FOERSTE kall
        per filter maaler databasen; kjoering 2 og utover maaler cachen.

        Derfor Runs = 1. Hvert case har sitt eget filter, saa foerste kall er alltid
        kaldt. Measure-PerfRequest faller tilbake til den kalde tiden naar det ikke
        finnes varme kjoeringer, saa BAADE ColdMs og WarmMs blir det kalde tallet -
        og Compare.ps1, som sammenligner paa WarmMs, trenger ingen endring.

        LOCATIONCOUNT KJOERER UTEN KARTUTSNITT
        Endepunktet avgjoer om kartet skal klustre lokasjoner direkte i stedet for
        aa vise omraadelag, og frontend kaller det paa HVERT filterbytte (debounced
        200 ms i setupLocationCountPipeline).

        Det sender ingen envelope. buildFilterBody legger bare paa envelope naar
        den faar et extent, og getLocationCount kaller den uten - i motsetning til
        Locations, som alltid kalles per kartutsnitt. Spoerringen er altsaa en
        GROUP BY LocationId over hele landet, ikke over et utsnitt. Derfor staar
        den her blant de utsnittsloese endepunktene og ikke i lokasjonsloekken
        under; legger vi paa en envelope, maaler vi en kallform som ikke finnes.

        Ingen Runs-overstyring: SearchService bufrer ikke dette endepunktet slik
        den bufrer AreaCounts, saa kjoering 2 maaler databasen paa nytt og baade
        kald og varm tid er ekte.

        LOKASJONSUTSNITTENE ER IKKE LIKEVERDIGE
        16 utsnitt x 2 endepunkter x 777 case ville gitt 24 864 maalinger - mer enn
        fire ganger hele dagens kjoering, for to endepunkter. Utsnittene har derfor
        ulik rolle, styrt av Layers/CaseKeys:

          oslo         hele filtermatrisen. Tyngste utsnitt (967 649 lokasjoner),
                       og det eneste stedet vi vil se hvordan filtre kombinerer seg.
          trondheim    enkelt + par. Fanger planvipping mellom to utsnitt av samme
                       stoerrelse uten aa doble hele matrisen.
          kristiansand enkelt. Eneste store utsnitt under MaxResults — her maa
                       TOP-en rangere alle gruppene, ikke bare kutte.
          trollheimen  enkelt. Spredt fjellomraade, motsatt tetthetsprofil av byene.
          stigen       et fast utvalg paa ti case. De tolv utsnittene skal svare paa
                       hvordan endepunktet skalerer med antall lokasjoner, og da er
                       777 filtervarianter per utsnitt stoey, ikke signal.

        LOCATIONPOLYGONS FOELGER LOCATIONS
        Samme filterkropp, samme utsnitt, samme kodesti fram til geometrien hentes.
        Kjoerer den ikke paa de samme utsnittene, kan vi ikke se om en regresjon
        ligger i lokasjonssoeket eller i polygonhentingen.

        OBSERVATIONIMAGES ER GALLERIET
        Samme filterkropp som listevisningen, men 25 per side som i frontend, og
        siden telles i bilder, ikke funn. Kostnaden avhenger av to ting listen ikke
        har: hvor tett funnene med bilder ligger i filteret, og om omraadefilteret
        gaar per omraade (ett eller to valgt) eller gjennom den generelle
        spoerringen. Derfor kjoerer den hele filtermatrisen, og side 50 fra
        Standard som listen.
    #>
    param(
        [ValidateSet('Quick', 'Standard', 'Full')] [string] $Level = 'Standard',
        [object] $Envelopes,
        [int]    $ResultsPerPage = 10
    )

    $env = ConvertTo-PerfHashtable $Envelopes
    $m   = [System.Collections.Generic.List[object]]::new()

    # Listevisningen. Side 1 er det brukeren moeter; en dyp side er der OFFSET
    # begynner aa koste, fordi sorteringen paa Observation.Id maa telle seg forbi
    # radene en for en.
    $m.Add(@{ Endpoint = 'Observation'; Variant = 'side1'
              Path = '/api/Search/Observation'
              Extra = @{ pageNumber = 1; resultsPerPage = $ResultsPerPage } })

    # Galleriet. Se OBSERVATIONIMAGES over.
    $m.Add(@{ Endpoint = 'ObservationImages'; Variant = 'side1'
              Path = '/api/Search/ObservationImages'
              Extra = @{ pageNumber = 1; resultsPerPage = 25 } })

    # Kartmarkoerene paa laveste zoom - faerrest celler, mest aggregering per celle.
    $m.Add(@{ Endpoint = 'AreaMarkers'; Variant = 'z1'; Path = '/api/Search/AreaMarkers?zoomLevel=1'; Extra = @{}; CaseKeys = @('ingen-filter') })
    $m.Add(@{ Endpoint = 'AreaCounts';  Variant = 'z1'; Path = '/api/Search/AreaCounts?zoomLevel=1';  Extra = @{}; Runs = 1 })

    # Lokasjonsantallet. Styrer valget mellom omraadelag og direkte klustering, og
    # kalles paa hvert filterbytte. Ingen envelope - se LOCATIONCOUNT over.
    $m.Add(@{ Endpoint = 'LocationCount'; Variant = 'norge'; Path = '/api/Search/LocationCount'; Extra = @{} })

    if ($Level -ne 'Quick') {
        $m.Add(@{ Endpoint = 'Observation'; Variant = 'side50'
                  Path = '/api/Search/Observation'
                  Extra = @{ pageNumber = 50; resultsPerPage = $ResultsPerPage } })
        $m.Add(@{ Endpoint = 'ObservationImages'; Variant = 'side50'
                  Path = '/api/Search/ObservationImages'
                  Extra = @{ pageNumber = 50; resultsPerPage = 25 } })

        # Sortering av listevisningen. Eldst først leser de samme indeksene baklengs, men
        # starter i gamle, spredte data.
        $m.Add(@{ Endpoint = 'Observation'; Variant = 'eldst'
                  Path = '/api/Search/Observation'
                  Extra = @{ pageNumber = 1; resultsPerPage = $ResultsPerPage
                             sort = @{ column = 'Date'; descending = $false } }
                  Layers = @('enkelt', 'matrikkel', 'historisk', 'egendefinert', 'skjult', 'sjelden') })

        # De andre kolonnene leser alle treffene, høyst MaxSortableObservations. Én kolonne
        # per oppslagstabell: takson, indekstabellen og funndetaljene. Uten filter er det for
        # mange treff, og da måles det å finne ut av det. Rekkefølgen holdes i minnet i ti
        # minutter per filter, så bare første kall måler databasen.
        foreach ($kolonne in @('PopularName', 'Municipality', 'Collector')) {
            $m.Add(@{ Endpoint = 'Observation'; Variant = "sortert-$($kolonne.ToLowerInvariant())"
                      Path = '/api/Search/Observation'
                      Extra = @{ pageNumber = 1; resultsPerPage = $ResultsPerPage
                                 sort = @{ column = $kolonne; descending = $false } }
                      CaseKeys = @('ingen-filter', 'kommune:tung', 'kommune:lett', 'taksongruppe:tung', 'fylke:tung', 'atferd:tung', 'atferd:lett') + (Get-PerfDirectClusterCaseKeys)
                      Runs = 1 })
        }
    }

    # LOKASJONSUTSNITT PER NIVAA
    # Nivaaene er en trapp, ikke av/paa. Arbeidsflyten er: Quick for en kjapp
    # bekreftelse paa at en ytelsesendring virker, Standard hvis det ser bra ut,
    # Full naar noe skal dokumenteres.
    #
    # Derfor maa Quick ha ETT utsnitt fra hvert tetthetsnivaa - en forbedring som
    # bare slaar inn paa store svar, eller bare paa smaa, skal synes med én gang.
    # Tidligere kjoerte Quick ingen lokasjoner i det hele tatt, og Standard hoppet
    # rett til de fire tyngste.
    #
    # Hvert utsnitt sier hva det kjoerer per nivaa:
    #   $null   - ikke med paa dette nivaaet
    #   @{}     - alle case
    #   @{ Layers = ... } / @{ CaseKeys = ... } - snevret inn, se
    #   Test-PerfEndpointRunsCase

    # Quick: seks case som spenner spekteret. Referansen, det verste
    # omraadefilteret (fylke gir en OR mellom omraadetype 2 og 6 som columnstore
    # ikke kan pushe ned), to brede listefiltre, taksonhierarkiet, og ett
    # selektivt som fanger regresjoner i den raske stien.
    $quickCases = @(
        'ingen-filter', 'fylke:tung', 'periode:tung',
        'taksongruppe:tung', 'takson:Order', 'taksongruppe:lett'
    )

    # Stigens faste utvalg: referansen, de fem enkeltfiltrene som har vist seg
    # tregest i maalingene (fylke, periode, regstatus, funntype, kategori), to
    # brede taksonfiltre og to reiser. Nok til aa se om tetthet og filter spiller
    # sammen, uten aa gjenta hele matrisen seksten ganger.
    $stigeCases = @(
        'ingen-filter', 'fylke:tung', 'periode:tung', 'regstatus:tung',
        'funntype:tung', 'kategori:tung', 'taksongruppe:tung', 'takson:Order',
        'reise:forvaltning', 'reise:kartlegging'
    )

    $qQuick = @{ CaseKeys = $quickCases }
    $qStige = @{ CaseKeys = $stigeCases }

    # Direkte klustering, se Get-PerfDirectClusterCaseKeys. Quick tar fugler + SE og
    # ett selektivt enkeltfilter.
    $qDirekteQuick = @{ CaseKeys = @('sjelden:fugler-se', 'institusjon:lett') }
    $qDirekte      = @{ CaseKeys = Get-PerfDirectClusterCaseKeys }

    $lokasjonsUtsnitt = @(
        # De fire store. Paa Quick er oslo (over taket) og kristiansand (under)
        # med; de to andre foerst fra Standard.
        #
        # Matrikkel-, historisk- og egendefinert-laget kjoerer bare paa oslo, der alle
        # eiendommene og polygonene og de fleste historiske omraadene ligger. Det
        # samme gjoer skjult-laget, som ellers bare ville gjentatt seg. Sjelden-laget
        # kjoerer i tillegg paa direkte-utsnittene.
        @{ Navn='oslo';         Quick=$qQuick; Standard=@{ Layers=@('enkelt', 'matrikkel', 'historisk', 'egendefinert', 'skjult', 'sjelden') }; Full=@{} }
        @{ Navn='trondheim';    Quick=$null;   Standard=$qStige; Full=@{ Layers=@('enkelt','par') } }
        @{ Navn='trollheimen';  Quick=$null;   Standard=$qStige; Full=@{ Layers=@('enkelt') } }
        @{ Navn='kristiansand'; Quick=$qQuick; Standard=$qStige; Full=@{ Layers=@('enkelt') } }

        # Tetthetsstigen. Ett fra hvert nivaa er med paa Quick, alle fra Standard.
        @{ Navn='telemark50k';  Quick=$qQuick; Standard=$qStige; Full=$qStige }
        @{ Navn='innlandet50k'; Quick=$null;   Standard=$qStige; Full=$qStige }
        @{ Navn='ostfold50k';   Quick=$null;   Standard=$qStige; Full=$qStige }

        @{ Navn='salten10k';    Quick=$qQuick; Standard=$qStige; Full=$qStige }
        @{ Navn='ostfold10k';   Quick=$null;   Standard=$qStige; Full=$qStige }
        @{ Navn='valdres10k';   Quick=$null;   Standard=$qStige; Full=$qStige }

        @{ Navn='gudbrand1k';   Quick=$qQuick; Standard=$qStige; Full=$qStige }
        @{ Navn='varanger1k';   Quick=$null;   Standard=$qStige; Full=$qStige }
        @{ Navn='agder1k';      Quick=$null;   Standard=$qStige; Full=$qStige }

        @{ Navn='mjosa100';     Quick=$qQuick; Standard=$qStige; Full=$qStige }
        @{ Navn='namdal100';    Quick=$null;   Standard=$qStige; Full=$qStige }
        @{ Navn='telemark100';  Quick=$null;   Standard=$qStige; Full=$qStige }

        # Direkte klustering: hele landet og en landsdel, bare for selektive filtre.
        @{ Navn='direkte-norge';    Quick=$qDirekteQuick; Standard=$qDirekte; Full=$qDirekte }
        @{ Navn='direkte-landsdel'; Quick=$null;          Standard=$qDirekte; Full=$qDirekte }
    )

    foreach ($u in $lokasjonsUtsnitt) {
        $spec = $u[$Level]
        if ($null -eq $spec) { continue }

        $e = $env[$u.Navn]
        if (-not $e) {
            Write-Warning "Utsnittet $($u.Navn) finnes ikke i fixtures, hoppes over"
            continue
        }

        foreach ($endepunkt in @('Locations', 'LocationPolygons')) {
            $m.Add(@{ Endpoint = $endepunkt; Variant = $u.Navn
                      Path = "/api/Search/$endepunkt"
                      Extra = @{ envelope = $e }
                      Layers = $spec.Layers; CaseKeys = $spec.CaseKeys })
        }
    }

    if ($Level -eq 'Full') {
        $m.Add(@{ Endpoint = 'AreaMarkers'; Variant = 'z2'; Path = '/api/Search/AreaMarkers?zoomLevel=2'; Extra = @{}; CaseKeys = @('ingen-filter') })
        $m.Add(@{ Endpoint = 'AreaCounts';  Variant = 'z2'; Path = '/api/Search/AreaCounts?zoomLevel=2';  Extra = @{}; Runs = 1 })

        $m.Add(@{ Endpoint = 'Observation'; Variant = 'side1-stor'
                  Path = '/api/Search/Observation'
                  Extra = @{ pageNumber = 1; resultsPerPage = 100 } })
    }

    # Tallene i filterpanelet. Med alle gruppene åpne er spørrestrengen den samme som
    # frontend sender. Egendefinerte områder slås opp og bufres ved første kall, så med
    # -Layer fasett er oppslaget med i den kalde tiden for en-gruppe.
    $m.Add(@{ Endpoint = 'FacetCounts'; Variant = 'en-gruppe'
              Path = '/api/Search/FacetCounts?dimensions=behavior'; Extra = @{} })
    $m.Add(@{ Endpoint = 'FacetCounts'; Variant = 'alle-grupper'
              Path = '/api/Search/FacetCounts?dimensions=basisOfRecord,behavior,category,institution,registrationStatus,taxonGroup' +
                     '&boolFilters=changedByAnnotation,sensitive,withImages&includeAreas=true'
              Extra = @{} })

    # Statistikkfanen. Artslista holdes i minnet i ti minutter per filter, så bare første
    # kall av side 1 teller artene; side 2 er «Last inn flere», som skal komme fra minnet.
    $m.Add(@{ Endpoint = 'StatisticsOverview'; Variant = 'alle'
              Path = '/api/Statistics/Overview'; Extra = @{} })
    $m.Add(@{ Endpoint = 'StatisticsSpecies'; Variant = 'side1'
              Path = '/api/Statistics/Species?skip=0&take=15'; Extra = @{}; Runs = 1 })
    $m.Add(@{ Endpoint = 'StatisticsSpecies'; Variant = 'side2'
              Path = '/api/Statistics/Species?skip=15&take=15'; Extra = @{}; Runs = 1 })

    return $m
}
