using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Fyller Validated, QualityIssue og GbifId.
///
/// Målt på Artskart3IndexProdLikeTestMigrations (61 052 216 rader):
///
///   Validated     fra taggen 3        3 550 778 rader
///   QualityIssue  fra taggen 8        2 062 022 rader
///   GbifId        parset fra Notes    4 726 043 rader
///
/// Alle tre kjøres batchvis med vannmerke per batch, etter mønsteret i
/// BackfillObservationEntityIndexLocationIdAndMonth — ikke det eldre i
/// BackfillObservationDenormalisedFilterColumns, der vannmerket bare skrives når
/// hele løkken er ferdig.
///
/// GBIF-NØKKELEN PARSES UT AV Notes, OG DET ER DEN ENESTE KILDEN VI HAR
/// Gamle Artskart skriver lenken inn i notatfeltet ved høsting:
///
///     DarwinCoreProxyMap.cs
///     (gotGi &amp;&amp; !IsNullOrWhiteSpace(gbifId)
///         ? "http://www.gbif.org/occurrence/" + gbifId : string.Empty)
///
/// Det gir 4 726 044 rader med lenken i Notes. 4 726 043 av dem parser til et
/// positivt tall; den siste har gbifId 0, som ikke er en gyldig GBIF-nøkkel og
/// derfor utelates av «x.GbifId &gt; 0».
///
/// LENKEN STÅR IKKE ALLTID SIST I FELTET. 671 245 av radene har tekst etter
/// nøkkelen, med eller uten mellomrom foran («…/1099418438Mangler koordinat»).
/// Derfor PATINDEX på første ikke-siffer og ikke en enklere avkorting — en
/// SUBSTRING til slutten av feltet ville gitt NULL for de 671 245.
///
/// Resten av tabellen, 56,3 millioner rader, har ingen gbifId noe sted. Den
/// mangelen kan ikke rettes her; se kommentaren på Observation.GbifId.
///
/// suppressTransaction på de batchede stegene: de tar minutter, og i én
/// transaksjon ville en timeout rullet tilbake alt og migrasjonen aldri
/// konvergert. Hver batch committer for seg, så et avbrudd koster bare den
/// batchen som var i gang.
///
/// INGEN STATISTIKKOPPDATERING. Ingen indeks dekker de nye kolonnene, og
/// UPDATE STATISTICS oppdaterer bare statistikk som finnes fra før — på
/// Observation betyr det en full skann av alle indeksene, uten å gi de nye
/// kolonnene noe. SQL Server lager kolonnestatistikken selv første gang noe
/// filtrerer på dem, så lenge AUTO_CREATE_STATISTICS er på (standard).
/// </summary>
public partial class BackfillObservationExportColumns : Migration
{
    private const string BackfillScript = "Artskart3.Infrastructure.Scripts.BackfillObservationExportColumns.sql";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(ReadScript(BackfillScript), suppressTransaction: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Kolonnene slippes av AddObservationExportColumns.Down. Vannmerkene må
        // bort, ellers hopper en ny Up over arbeidet mot tomme kolonner.
        migrationBuilder.Sql(@"
IF OBJECT_ID('dbo.BackfillProgress') IS NOT NULL
    DELETE FROM dbo.BackfillProgress
    WHERE Section IN ('I1_ObservationValidatedAndQuality', 'I2_ObservationGbifId');
");
    }

    private static string ReadScript(string resource)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException(
                $"Fant ikke den innebygde ressursen '{resource}'. " +
                "Er EmbeddedResource-oppføringen for skriptet fjernet fra csproj-en?");

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
