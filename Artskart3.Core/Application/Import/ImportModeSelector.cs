namespace Artskart3.Core.Application.Import;

/// <summary>
/// Hva som skal skje med én node denne kjøringen: skal den kjøres, skal den leses helt
/// eller fra et vannmerke, og skal slettemerkede poster hoppes over.
/// </summary>
/// <param name="Kjør">
/// Usann når kilden er deaktivert eller slettet. Da skal <c>ImportState</c> heller ikke
/// røres — en node importen ikke kjørte har ingen nytt utfall å lagre.
/// </param>
/// <param name="ChangedAfter">
/// Vannmerket for inkrementell lesing, eller <c>null</c> for full lesing.
/// </param>
/// <param name="HoppOverSlettede">
/// Om <c>CacheEntityStatus.NotDeleted</c> skal brukes. Se
/// <see cref="ImportModeSelector"/> for hvorfor den aldri settes på en inkrementell
/// lesing.
/// </param>
/// <param name="Begrunnelse">
/// Én linje til loggen. Den finnes fordi valget er usynlig i ettertid ellers: en node som
/// leste 40 000 poster i stedet for 2 millioner ser ut som en tom node, og forskjellen
/// mellom «inkrementelt fra i går» og «full import som hoppet over slettede» er ikke
/// mulig å lese ut av radtallet alene.
/// </param>
/// <param name="StolPåHash">
/// Om uendrede poster kan hoppes over. Tilsvarer at Artskart 2 IKKE kjører
/// <c>ReprocessNoHash</c> — se <see cref="ImportModeSelector"/>.
///
/// USANN FOR REINDEX OG RETRYTAXONS. Begge finnes nettopp for å tolke postene om, og
/// hashen er uendret når det bare er tolkningen som er ny. Ble den trodd der, ville en
/// reindeks hoppet over alt og sett ut som en kjøring som gikk fint på to minutter.
/// </param>
/// <param name="Gjenopptakbar">
/// Om kjøringen leser, skriver og sletter gjenopptaksmerket i <c>ImportProgress</c>.
///
/// USANN FOR MANUELLE KJØRINGER. Merket lagrer ikke <c>ChangedAfter</c> eller
/// slettemodus, så det er bare gyldig for kjøringer som velger dem likt hver gang, slik
/// nattjobben gjør fra <c>ImportState</c>. En manuell kjøring med egen
/// <c>ChangedAfter</c> som stoppes og gjenopptas av nattjobben, ville hoppet over radene
/// mellom de to vannmerkene.
/// </param>
public sealed record ImportModeDecision(
    bool Kjør,
    DateTime? ChangedAfter,
    bool HoppOverSlettede,
    string Begrunnelse,
    bool StolPåHash = true,
    bool Gjenopptakbar = true);

/// <summary>
/// Velger lesemodus for en node. Plan 4.7.2.
///
/// DETTE ER AVGJØRELSEN SOM BESTEMMER OM EN NATTLIG KJØRING TAR MINUTTER ELLER TIMER,
/// og den er skilt ut som ren funksjon nettopp derfor — den er testbar uten database,
/// uten cache og uten klokke.
///
/// SLETTEFLAGGET ER UTLEDET, IKKE KONFIGURERT. Det var opprinnelig
/// <c>ImportOptions.SkipDeletedRecords</c>, satt for hånd. Med driftsmodellen «full
/// førstekjøring, deretter nattlig inkrementell» måtte noen da huske å skru det av etter
/// den første kjøringen, og glemte man det, ble sletting aldri utført — stille, og uten
/// at noe radtall så galt ut. Nå følger det av tilstanden.
///
/// «ALDRI FULLFØRT» ER TESTEN, IKKE «NODEN ER TOM». En tom node ville vært det
/// nærliggende vilkåret, men det slår feil på gjenopptakelse: en avbrutt førstekjøring
/// har alt skrevet rader, så andre halvdel ville lest slettemerkede poster der første
/// halvdel hoppet over dem. <c>TrackDateOfLastRecordProcessed is null</c> betyr «har
/// aldri kommet til ende», og den står uendret gjennom et avbrudd.
/// </summary>
public static class ImportModeSelector
{
    /// <summary>
    /// Avgjør modus for noden.
    /// </summary>
    /// <param name="tilstand">
    /// Raden fra <c>ImportState</c>, eller <c>null</c> om noden ikke har noen. Null
    /// behandles som en node som aldri er kjørt.
    /// </param>
    /// <param name="tvungetHoppOverSlettede">
    /// <c>ImportOptions.SkipDeletedRecords</c>. Beholdt for paritetsriggen, som
    /// importerer hver node én gang inn i en base uten rader for den. Den slår BARE inn
    /// på en full lesing — på en inkrementell ville den stanset all sletting.
    /// </param>
    public static ImportModeDecision Velg(ImportNodeState? tilstand, bool tvungetHoppOverSlettede)
    {
        var valg = Utled(tilstand);

        // OVERSTYRINGEN GJELDER BARE FULLE LESINGER, og det er ikke en bekvemmelighet:
        // slo den inn på en inkrementell kjøring, ville sletting stanset helt uten at
        // noe radtall avslørte det.
        if (valg is { Kjør: true, ChangedAfter: null, HoppOverSlettede: false }
            && tvungetHoppOverSlettede)
        {
            return valg with
            {
                HoppOverSlettede = true,
                Begrunnelse = valg.Begrunnelse + ", slettemerkede hoppes over (SkipDeletedRecords)"
            };
        }

        return valg;
    }

    private static ImportModeDecision Utled(ImportNodeState? tilstand)
    {
        var modus = tilstand?.UpdateMode ?? ImportUpdateMode.Ordinary;

        switch (modus)
        {
            case ImportUpdateMode.Disabled:
            case ImportUpdateMode.Deleted:
                return new ImportModeDecision(false, null, false,
                    $"hoppet over: UpdateMode = {modus}");

            // SATT AV MASKINEN, RYDDET AV ET MENNESKE. Fem feil på rad deaktiverte
            // kilden, og en ny kjøring ville bare blitt feil nummer seks. Den skal
            // logges tydelig hver natt, for ellers forsvinner en død datakilde i
            // stillhet.
            case ImportUpdateMode.ErrorDisabled:
                return new ImportModeDecision(false, null, false,
                    $"hoppet over: deaktivert etter {tilstand?.FailCount ?? 0} feil. "
                    + "Rydd arsaken og sett UpdateMode = Ordinary");

            // FULL REIMPORT MED SLETTING. Slettemerkede poster MÅ leses her: det er
            // nettopp de som skal fjerne rader fra index.
            case ImportUpdateMode.ReIndex:
                return new ImportModeDecision(true, null, false,
                    "full reimport: UpdateMode = ReIndex, slettemerkede poster leses, "
                    + "uendrede poster tolkes om", StolPåHash: false);

            // TAKSONOMIEN SKAL SLÅS OPP PÅ NYTT. Artskart 3 har ingen egen sti for det
            // ennå, så noden leses helt. Det gir riktig resultat og er bare dyrere enn
            // nødvendig.
            case ImportUpdateMode.RetryTaxons:
                return new ImportModeDecision(true, null, false,
                    "full lesing: UpdateMode = RetryTaxons (ingen egen taksonomisti enna), "
                    + "uendrede poster tolkes om", StolPåHash: false);
        }

        var vannmerke = tilstand?.TrackDateOfLastRecordProcessed;

        if (vannmerke is null)
        {
            // FØRSTE IMPORT. Ingen rader i index for noden kan være utdaterte, så en
            // slettemerket post kan verken skape eller slette noe — og de er 98 % av
            // arbeidet på de store nodene. Node 317 gikk fra anslåtte 38 timer til
            // 24 minutter. ForskjellerAK2OgAK3.md kap. 7g.
            return new ImportModeDecision(true, null, true,
                "forste import: full lesing, slettemerkede poster hoppes over");
        }

        // INKREMENTELT, OG SLETTEMERKEDE MÅ MED. Her er det motsatt av over: uten dem
        // utføres sletting aldri, og index beholder poster kilden har fjernet.
        return new ImportModeDecision(true, vannmerke, false,
            $"inkrementelt fra {vannmerke:O}, slettemerkede poster leses");
    }
}
