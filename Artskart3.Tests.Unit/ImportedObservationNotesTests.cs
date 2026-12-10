using Artskart3.Core.Application.Import.Models;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Kuttet i <see cref="ImportedObservation.AppendNotes"/> er en felles endring i begge
/// motorene, gjort fordi node 40 ikke lot seg importere: en post fikk en advarsel føyd på
/// en <c>Notes</c> som alt var nær grensen, og <c>ObservationDetails.Notes</c> er
/// <c>NVARCHAR(3500)</c> i begge indeksbasene. Artskart 2 har samme kutt i
/// <c>Observation.AppendNotes</c>.
/// </summary>
public class ImportedObservationNotesTests
{
    private const int Grense = ImportedObservation.NotesMaksLengde;

    [Fact]
    public void Kort_tekst_foeyes_paa_uendret()
    {
        var observasjon = new ImportedObservation { Notes = "Funnet i 1952. " };

        observasjon.AppendNotes("Mangler år DateCollected");

        observasjon.Notes.Should().Be("Funnet i 1952. Mangler år DateCollected");
    }

    [Fact]
    public void Tom_tekst_endrer_ingenting()
    {
        var observasjon = new ImportedObservation { Notes = "Uendret" };

        observasjon.AppendNotes(null);
        observasjon.AppendNotes(string.Empty);

        observasjon.Notes.Should().Be("Uendret");
    }

    [Fact]
    public void Resultatet_overstiger_aldri_grensen()
    {
        var observasjon = new ImportedObservation { Notes = new string('a', Grense - 5) };

        observasjon.AppendNotes(new string('b', 100));

        observasjon.Notes.Should().HaveLength(Grense);
        observasjon.Notes.Should().EndWith("...", "DotLeft markerer at noe ble kuttet");
    }

    /// <summary>
    /// Hvor kuttet står har ingen betydning for resultatet, og det er verdt å feste:
    /// når strengen først er kuttet er den <c>P + "..."</c> der <c>P</c> er de 3 497
    /// første tegnene, og et nytt tillegg kutter til <c>P + "..."</c> igjen. Derfor kan
    /// de to motorene plassere kuttet uavhengig av hverandre uten å divergere.
    /// </summary>
    [Fact]
    public void Kutt_etter_hvert_tillegg_gir_samme_som_kutt_til_slutt()
    {
        var etterHvert = new ImportedObservation { Notes = new string('a', Grense - 10) };
        etterHvert.AppendNotes(new string('b', 50));
        etterHvert.AppendNotes(new string('c', 50));

        var tilSlutt = new ImportedObservation();
        tilSlutt.AppendNotes(new string('a', Grense - 10) + new string('b', 50) + new string('c', 50));

        etterHvert.Notes.Should().Be(tilSlutt.Notes);
        etterHvert.Notes.Should().HaveLength(Grense);
    }

    /// <summary>
    /// Mange tillegg etter at grensen er nådd skal ikke endre verdien videre. Uten dette
    /// kunne en post med et titalls advarsler fått «...» stablet oppå hverandre.
    /// </summary>
    [Fact]
    public void Gjentatte_tillegg_er_stabile_etter_grensen()
    {
        var observasjon = new ImportedObservation { Notes = new string('a', Grense) };

        observasjon.AppendNotes("ett");
        var etterFoerste = observasjon.Notes;

        observasjon.AppendNotes("to");
        observasjon.AppendNotes("tre");

        observasjon.Notes.Should().Be(etterFoerste);
        observasjon.Notes.Should().HaveLength(Grense);
    }

    [Fact]
    public void Foerste_tillegg_paa_tom_notes_virker()
    {
        var observasjon = new ImportedObservation();

        observasjon.AppendNotes("Behavior: 'ukjent'. ");

        observasjon.Notes.Should().Be("Behavior: 'ukjent'. ");
    }
}
