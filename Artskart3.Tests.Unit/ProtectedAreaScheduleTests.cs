extern alias workers;

using FluentAssertions;
using ProtectedAreaSchedule = workers::Artskart3.Workers.Areas.ProtectedAreaSchedule;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Oppstartssjekken for verneområdene. Den avgjør om jobben skal kjøres med en gang
/// eller om den nattlige kjøringen er nok, og den er eneste grunn til at en helt ny base
/// ikke står uten verneområder til natten etter.
/// </summary>
public class ProtectedAreaScheduleTests
{
    private static readonly DateTime Nå = new(2026, 10, 30, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan EttDøgn = TimeSpan.FromDays(1);

    private static bool Trenger(DateTime? sisteKjøring, string? tilstand = "Succeeded") =>
        ProtectedAreaSchedule.TrengerKjøringNå(sisteKjøring, tilstand, Nå, EttDøgn);

    /// <summary>Første oppstart: jobben har aldri kjørt, og da skal den kjøre nå.</summary>
    [Fact]
    public void Kjører_naar_jobben_aldri_har_kjoert()
    {
        Trenger(null, null).Should().BeTrue();
    }

    [Fact]
    public void Venter_naar_forrige_kjoering_er_fersk()
    {
        Trenger(Nå.AddHours(-3)).Should().BeFalse();
    }

    /// <summary>
    /// Nedetid over natten. Workeren starter opp igjen etter mer enn ett døgn, og da er
    /// den nattlige kjøringen gått tapt.
    /// </summary>
    [Fact]
    public void Kjører_naar_forrige_kjoering_er_eldre_enn_intervallet()
    {
        Trenger(Nå.AddDays(-1).AddMinutes(-1)).Should().BeTrue();
    }

    /// <summary>Grensen er inklusiv: nøyaktig ett døgn er for gammelt.</summary>
    [Fact]
    public void Kjører_paa_noeyaktig_intervallet()
    {
        Trenger(Nå.AddDays(-1)).Should().BeTrue();
    }

    /// <summary>
    /// En kjøring som ikke ble fullført etterlater dataene like gamle som før, uansett
    /// hvor nylig den startet.
    /// </summary>
    [Theory]
    [InlineData("Failed")]
    [InlineData("Deleted")]
    public void Kjører_naar_forrige_kjoering_ikke_ble_fullfoert(string tilstand)
    {
        Trenger(Nå.AddHours(-3), tilstand).Should().BeTrue();
    }

    /// <summary>
    /// EN PÅGÅENDE KJØRING SKAL IKKE DUBLERES. Starter workeren opp mens en annen
    /// instans holder på, ville en ny kjøring skrevet i de samme radene samtidig.
    /// </summary>
    [Fact]
    public void Venter_naar_en_kjoering_er_i_gang()
    {
        Trenger(Nå.AddMinutes(-1), "Processing").Should().BeFalse();
    }

    /// <summary>
    /// ... men en «Processing» som er eldre enn intervallet er en kjøring som døde med
    /// prosessen, ikke en som pågår.
    /// </summary>
    [Fact]
    public void Kjører_naar_en_paagaaende_kjoering_er_for_gammel()
    {
        Trenger(Nå.AddDays(-2), "Processing").Should().BeTrue();
    }
}
