namespace Artskart3.Workers.Areas;

/// <summary>
/// Når verneområdene skal hentes. Egen klasse fordi avgjørelsen skal kunne testes —
/// selve registreringen i Program.cs kan den ikke.
///
/// NATTLIG, MEN MED ETTERSLEPP. En ren cron-jobb gir ingenting første gang workeren
/// starter: Hangfire regner ut neste kjøring fra opprettelsestidspunktet, så en helt ny
/// base ville stått uten verneområder til natten etter. Det samme gjelder etter en
/// lengre nedetid. Derfor sjekkes alderen på forrige kjøring ved oppstart, og er den
/// ukjent eller for gammel, legges jobben i kø med en gang.
/// </summary>
public static class ProtectedAreaSchedule
{
    /// <summary>Hangfire-id-en. Også nøkkelen vi leser forrige kjøring fra.</summary>
    public const string RecurringJobId = "protected-area-refresh";

    /// <summary>
    /// 00:30. Referansedata skal oppdateres før harvest (01:00) og etter
    /// columnstore-vedlikeholdet (00:00) — se plan 4.6. Hentingen tar 83 sekunder, så
    /// margin er det nok av.
    /// </summary>
    public const string DefaultCron = "30 0 * * *";

    /// <summary>
    /// Om jobben skal kjøres med en gang i stedet for å vente på neste nattlige
    /// kjøring.
    ///
    /// Tilstanden kommer fra Hangfire selv, ikke fra <c>Area.SyncDateTime</c>:
    /// SyncDateTime flyttes bare når et område FAKTISK er endret, og en kjøring der
    /// ingenting hadde endret seg ville derfor sett ut som ingen kjøring i det hele
    /// tatt.
    /// </summary>
    /// <param name="sisteKjøring">
    /// <c>LastExecution</c> fra Hangfire, eller null hvis jobben aldri har kjørt.
    /// </param>
    /// <param name="sisteTilstand">
    /// <c>LastJobState</c> fra Hangfire. <c>Failed</c> og <c>Deleted</c> betyr at
    /// kjøringen ikke ble fullført, og da er dataene like gamle som før den startet.
    ///
    /// <c>Processing</c> teller som fullført her, og det er bevisst: kjører det en
    /// kjøring i en annen workerinstans nå, skal ikke oppstarten vår legge til en
    /// parallell en som skriver i de samme radene.
    /// </param>
    /// <param name="nå">Tidspunktet alderen måles mot. Parameter for å holde testene klokkeuavhengige.</param>
    /// <param name="intervall">Hvor gammel forrige kjøring får være.</param>
    public static bool TrengerKjøringNå(
        DateTime? sisteKjøring, string? sisteTilstand, DateTime nå, TimeSpan intervall)
    {
        if (sisteKjøring is null) return true;

        if (string.Equals(sisteTilstand, "Failed", StringComparison.Ordinal)
            || string.Equals(sisteTilstand, "Deleted", StringComparison.Ordinal))
        {
            return true;
        }

        return nå - sisteKjøring.Value >= intervall;
    }
}
