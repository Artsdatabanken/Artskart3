using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Artskart3.Infrastructure.Migrations;

/// <summary>
/// Gjør IX_OEI_AreaListView dekkende for listview-search: fire include-kolonner til,
/// fra tre til sju.
///
/// HVORFOR
/// Listevisningen kjører én gren per områdevalg, og spørringen filtrerer på sju kolonner.
/// Med bare TaxonGroupId, CategoryId og HiddenByAnnotation i indeksen måtte OrderTaxonId,
/// InstitutionOrgId, BasisOfRecordId og CoordinatePrecisionInMeters slås opp, og
/// no-row-goal sendte hver gren til columnstore i stedet. Det er riktig for ETT område,
/// men skalerer ikke med antall. Målt 26.11.2026, tre runder hver vei:
///
///   reise:alt-paa-en-gang  side1   1 984-2 207 ms  →   98-101 ms   (60 skanninger → 30 seeks)
///   reise:alt-paa-en-gang  side50  1 975-2 152 ms  →  103-105 ms
///   reise:kartlegging      side1   1 209-1 302 ms  →   89- 93 ms
///   reise:marin            side1        81- 82 ms  →   25    ms
///
/// Femten kontrollcase i samme lag flate (0,87-1,11×). Indeksen vokser 1 693 → 2 207 MB.
///
/// ALT ELLER INGENTING
/// En variant uten CoordinatePrecisionInMeters ble målt til 2 049-2 258 ms — identisk med
/// å ikke gjøre endringen. Uten den er indeksen ikke dekkende, og hele gevinsten faller
/// bort. De tre andre kolonnene alene er altså ikke verdt noe.
///
/// PRISEN ER AKSEPTERT, OG TVANG VAR IKKE SVARET
/// Med koordinatpresisjon dekker indeksen også kartets tellinger, og da kan optimizeren
/// velge den framfor columnstore: reise:marin AreaCounts 5 → 104 ms. Over matrisen blir
/// LocationCount 1,10× og AreaCounts 1,07×.
///
/// Å tvinge tellingene til columnstore uansett filter ble prøvd og forkastet: full suite
/// 26.11.2026 ga 1 702 regresjoner mot 85 forbedringer, LocationCount 2,54×. Betingelsen
/// i WithColumnstoreHintAsync står derfor som før.
///
/// Samlet: 117 case over 200 ms tregere, 109 over 200 ms raskere, netto -5,9 s over
/// 11 656 målinger. Gevinsten er konsentrert i få svært tunge søk, kostnaden spredt over
/// kartoppslag — tyngst Locations/oslo og -trondheim.
///
/// RÅ SQL, IKKE CreateIndex
/// Modellen har IsCreatedOnline(), og ONLINE = ON er Enterprise-funksjonalitet. Den
/// genererte migrasjonen feilet på Standard med «Online index operations can only be
/// performed in Enterprise edition» (feil 1712) — samme felle som
/// 20261117134744_AddListViewIndexes gikk i. Edition-sjekken er den samme som
/// 20261111112235_PageCompressIndexes bruker.
///
/// DROP_EXISTING i stedet for DROP + CREATE: indeksen bygges én gang, og tabellen står
/// ikke uten den i mellomtiden. Målt byggetid 480-526 s på 134,7 millioner rader, DOP 1.
/// </summary>
public partial class CoverListViewSearchFilters : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(Rebuild(
            "[TaxonGroupId], [CategoryId], [HiddenByAnnotation], " +
            "[OrderTaxonId], [InstitutionOrgId], [BasisOfRecordId], [CoordinatePrecisionInMeters]"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(Rebuild("[TaxonGroupId], [CategoryId], [HiddenByAnnotation]"));

    private static string Rebuild(string includes) => $"""
        SET NOCOUNT ON;

        DECLARE @online NVARCHAR(100) =
            CASE WHEN CAST(SERVERPROPERTY('EngineEdition') AS int) IN (3, 5, 8)
                 THEN N', ONLINE = ON' ELSE N'' END;

        DECLARE @sql NVARCHAR(MAX) = N'
            CREATE NONCLUSTERED INDEX [IX_OEI_AreaListView]
            ON [ObservationEntityIndex] ([EntityTypeId], [EntityId], [DateTimeCollected] DESC, [ObservationId] DESC)
            INCLUDE ({includes})
            WITH (DROP_EXISTING = ON, DATA_COMPRESSION = PAGE' + @online + N');';

        EXEC sp_executesql @sql;
        """;
}
