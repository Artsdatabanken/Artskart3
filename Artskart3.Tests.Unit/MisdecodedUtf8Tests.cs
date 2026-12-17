using Artskart3.Core.Application.Import.Helpers;
using Artskart3.Core.Application.Import.Models;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

public class MisdecodedUtf8Tests
{
    // Sekvensene som er funnet i ObservationDetails.
    [Theory]
    [InlineData("Ã¦", "æ")]
    [InlineData("Ã¸", "ø")]
    [InlineData("Ã¥", "å")]
    [InlineData("Ã†", "Æ")]
    [InlineData("Ã˜", "Ø")]
    [InlineData("Ã…", "Å")]
    [InlineData("Ã©", "é")]
    [InlineData("Ã¶", "ö")]
    [InlineData("Ã¼", "ü")]
    [InlineData("Ã±", "ñ")]
    [InlineData("Î¼", "μ")]
    [InlineData("Â»", "»")]
    [InlineData("Ã ", "à")]
    [InlineData("Â ", " ")]
    [InlineData("â€“", "–")]
    [InlineData("â\u0080\u0093", "–")]
    [InlineData("â€™", "’")]
    public void Retter_enkeltsekvens(string feil, string riktig)
    {
        MisdecodedUtf8.Repair(feil).Should().Be(riktig);
    }

    [Fact]
    public void Retter_inne_i_tekst()
    {
        MisdecodedUtf8.Repair("KjÃ¸rbo, Ã…sane").Should().Be("Kjørbo, Åsane");
    }

    [Fact]
    public void Retter_tekst_med_både_riktige_og_feilkodede_tegn()
    {
        MisdecodedUtf8.Repair("Sør for BlÃ¥fjell").Should().Be("Sør for Blåfjell");
    }

    [Fact]
    public void Retter_dobbel_feilkoding()
    {
        MisdecodedUtf8.Repair("TrÃ\u0083Â¸en").Should().Be("Trøen");
        MisdecodedUtf8.Repair("KÃ\u0083Â¡lmÃ\u0083Â¡n").Should().Be("Kálmán");
    }

    [Fact]
    public void Slår_sammen_kombinerende_aksent_til_ett_tegn()
    {
        MisdecodedUtf8.Repair("SkraÌ\u008Ahammaren").Should().Be("Skråhammaren");
    }

    // Ville gitt arabiske tegn, latinsk utvidet, «Š» eller sjeldne kombinerende tegn.
    [Theory]
    [InlineData("Ø\u009Dstre Brandfjell")]
    [InlineData("STORE EKKERØ\u009DY")]
    [InlineData("BÄ\u0087verfjord, MÅ\u0099re og Romsdal")]
    [InlineData("AUSTRÅ\u008FTT")]
    [InlineData("Â\u0080")]
    [InlineData("litr\u009Bsj\u009Ben")]
    [InlineData("Kom inn fra SØ• Activity")]
    [InlineData("GRØNN MOSE PÅ STEIN")]
    [InlineData("frÌ´n Skakgans")]
    [InlineData("(BouchÌ©), 1835")]
    public void Lar_usannsynlige_sekvenser_stå(string tekst)
    {
        MisdecodedUtf8.Repair(tekst).Should().BeSameAs(tekst);
    }

    [Theory]
    [InlineData("Åse Ølen Ærø")]
    [InlineData("São Tomé")]
    [InlineData("à la carte – «sitat»")]
    [InlineData("10 µm, 5 °C")]
    [InlineData("HalvorÃ")]
    [InlineData("F�rde")]
    [InlineData("")]
    public void Lar_riktig_tekst_stå(string tekst)
    {
        MisdecodedUtf8.Repair(tekst).Should().BeSameAs(tekst);
    }

    [Fact]
    public void Null_blir_null()
    {
        MisdecodedUtf8.Repair(null).Should().BeNull();
    }

    [Fact]
    public void Retter_fritekst_men_ikke_identitet_eller_oppslagsfelt()
    {
        const string feil = "BjÃ¸rn";
        var record = new CacheRecord
        {
            Id = feil,
            OccurrenceID = feil,
            CatalogNumber = feil,
            ScientificName = feil,
            StateProvince = feil,
            Collector = feil,
            IdentifiedBy = feil,
            Locality = feil,
            Habitat = feil,
            Notes = feil,
            DynamicProperties = "{\"FieldNotes\":\"" + feil + "\"}",
        };

        MisdecodedUtf8.RepairFreeText(record);

        record.Collector.Should().Be("Bjørn");
        record.IdentifiedBy.Should().Be("Bjørn");
        record.Locality.Should().Be("Bjørn");
        record.Habitat.Should().Be("Bjørn");
        record.Notes.Should().Be("Bjørn");
        record.DynamicProperties.Should().Be("{\"FieldNotes\":\"Bjørn\"}");

        record.Id.Should().Be(feil);
        record.OccurrenceID.Should().Be(feil);
        record.CatalogNumber.Should().Be(feil);
        record.ScientificName.Should().Be(feil);
        record.StateProvince.Should().Be(feil);
    }
}
