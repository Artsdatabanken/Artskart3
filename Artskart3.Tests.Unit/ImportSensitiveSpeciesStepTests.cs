using System.Text.Json;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Sensitivity;
using Artskart3.Core.Application.Import.Steps;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Import;
using FluentAssertions;
using NetTopologySuite.Geometries;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Maskeringssteget. Her ligger lekkasjerisikoen: glipper ett felt, er den eksakte
/// posisjonen til et rovfuglreir i indeksen. Testene dekker hvert felt steget rører.
/// </summary>
public class ImportSensitiveSpeciesStepTests
{
    private const int Hubro = 4612;

    private static readonly GeometryFactory Fabrikk =
        new(new PrecisionModel(PrecisionModels.Floating), CoordinateSystems.Etrs89UtmZone33N);

    private sealed class FastRegel(SpeciesSensitivity? regel) : ISensitiveSpeciesRules
    {
        public SpeciesSensitivity? Match(IReadOnlyCollection<int> scientificNameIds) => regel;
    }

    /// <summary>Gir alltid ruten 716000–720000 / 7706000–7710000, senter 718000/7708000.</summary>
    private sealed class FastRutenett : IMaskingGridService
    {
        public List<(int East, int North, int Km)> Oppslag { get; } = [];

        public MaskingCell GetCell(int east, int north, int cellSizeKm)
        {
            Oppslag.Add((east, north, cellSizeKm));

            var s = cellSizeKm * 1000;
            var omriss = Fabrikk.CreatePolygon(Fabrikk.CreateLinearRing(
            [
                new Coordinate(716000, 7706000), new Coordinate(716000 + s, 7706000),
                new Coordinate(716000 + s, 7706000 + s), new Coordinate(716000, 7706000 + s),
                new Coordinate(716000, 7706000)
            ]));

            return new MaskingCell(omriss, 716000 + (s / 2), 7706000 + (s / 2),
                MaskingGridService.HalveDiagonalen(cellSizeKm), FromGridTable: true);
        }
    }

    /// <summary>Gir ett område, og husker hvilket punkt det ble spurt om.</summary>
    private sealed class FastGeografi : IGeographyService
    {
        public List<(int East, int North)> Oppslag { get; } = [];

        public IReadOnlyList<AreaGeometry> GetAreasForCoordinate(int east, int north)
        {
            Oppslag.Add((east, north));

            return [new AreaGeometry(42, "3301", "Maskert kommune", 1, true, true, null,
                Fabrikk.CreatePoint(new Coordinate(east, north)))];
        }

        /// <summary>
        /// Maskeringssteget slår aldri opp fra omriss — det bygger sitt eget punkt i
        /// midten av maskeringsruta. Kalles denne, er det en endring i steget som skal
        /// avgjøres, ikke noe testdobbelen skal svare på.
        /// </summary>
        public IReadOnlyList<AreaGeometry> GetAreasForGeometry(Geometry geometri) =>
            throw new NotSupportedException(
                "ImportSensitiveSpeciesStep skal ikke slå opp områder fra omriss.");

        public bool CloseToNorway(int east, int north) => true;

        public bool TryValidateFootprint(
            string? footprintWkt, string? footprintSrs, int decimals, out FootprintGeometry? result)
        {
            result = null;

            return false;
        }

        public bool TryGetMunicipalityCentroid(string? municipality, string? county, out CentroidHit? result)
        {
            result = null;

            return false;
        }
    }

    private static SpeciesSensitivity HubroRegel(int cellSize = 4, params AccessCategory[] kategorier) =>
        new(Hubro, "Bubo bubo", cellSize,
            kategorier.Length > 0 ? kategorier : [AccessCategory.A]);

    private static ImportedObservation Funn()
    {
        var funn = new ImportedObservation
        {
            NodeId = 59,
            East = 717046,
            North = 7707047,
            Latitude = 69.4,
            Longitude = 29.3,
            CoordinatePrecisionInMeters = 10,
            Locality = "Reiret i fjellveggen",
            Notes = "Hekkende par observert",
            Habitat = "Bratt fjellside",
            GeoreferenceRemarks = "GPS på reirkanten",
            DateTimeCollectedStr = "1993 7 26",
            EventTime = "14:30",
            DateTimeCollected = new DateTime(1993, 7, 26),
            DatetimeIdentified = new DateTime(1993, 7, 26),
            Location = new ImportedLocation
            {
                LookupId = "59_717046_7707047_10",
                NodeId = 59,
                East = 717046,
                North = 7707047,
                Geometry = Fabrikk.CreatePoint(new Coordinate(717046, 7707047))
            }
        };

        return funn;
    }

    private static (ImportRecordResult Svar, ImportedObservation Funn, ImportContext Kontekst,
        FastRutenett Rutenett, FastGeografi Geografi)
        Kjør(SpeciesSensitivity? regel, bool datasettSensitivt = false,
            ImportedObservation? funn = null)
    {
        var rutenett = new FastRutenett();
        var geografi = new FastGeografi();
        var steg = new ImportSensitiveSpeciesStep(
            new FastRegel(regel), rutenett, geografi, new ProjNetCoordinateTransformer());

        var observasjon = funn ?? Funn();
        var kontekst = new ImportContext
        {
            IsDatasetSensitive = datasettSensitivt,
            AllScientificNameIds = [Hubro]
        };

        var svar = steg.ValidateAndImport(new CacheRecord(), observasjon, kontekst);

        return (svar, observasjon, kontekst, rutenett, geografi);
    }

    [Fact]
    public void Usensitivt_funn_roeres_ikke()
    {
        var (svar, funn, _, rutenett, _) = Kjør(regel: null);

        svar.ValidationCode.Should().Be(RecordValidationCode.Ok);
        funn.Sensitivity.Action.Should().Be(SensitivityAction.IkkeSensitiv);
        funn.East.Should().Be(717046);
        funn.Locality.Should().Be("Reiret i fjellveggen");
        funn.SensitiveData.Should().BeNull();
        funn.HasTag(Tag.Sensitive).Should().BeFalse();
        rutenett.Oppslag.Should().BeEmpty("usensitive funn skal ikke slaa opp en rute");
    }

    /// <summary>Originalen skal ligge i SensitiveData, uendret.</summary>
    [Fact]
    public void Originalen_bevares_i_sensitive_data()
    {
        var (_, funn, _, _, _) = Kjør(HubroRegel());

        funn.SensitiveData.Should().NotBeNull();
        funn.SensitiveData!.East.Should().Be(717046);
        funn.SensitiveData.North.Should().Be(7707047);
        funn.SensitiveData.Latitude.Should().Be(69.4);
        funn.SensitiveData.Longitude.Should().Be(29.3);
        funn.SensitiveData.CoordinatePrecisionInMeters.Should().Be(10);
        funn.SensitiveData.Locality.Should().Be("Reiret i fjellveggen");
        funn.SensitiveData.Notes.Should().Be("Hekkende par observert");
        funn.SensitiveData.DateTimeCollected.Should().Be(new DateTime(1993, 7, 26));
        funn.SensitiveData.Geometry.Should().NotBeNull("lokalitetens opprinnelige geometri");
    }

    [Fact]
    public void Koordinaten_grovnes_til_rutens_senter()
    {
        var (svar, funn, _, rutenett, _) = Kjør(HubroRegel(cellSize: 4));

        funn.East.Should().Be(718000);
        funn.North.Should().Be(7708000);
        rutenett.Oppslag.Should().ContainSingle()
            .Which.Should().Be((717046, 7707047, 4), "oppslaget skal bruke den OPPRINNELIGE posisjonen");
        svar.ValidationCode.Should().Be(RecordValidationCode.SensitiveSpecies);
        svar.NotificationCode.Should().Be(RecordNotificationCode.RecordShouldBeMasked);
    }

    [Fact]
    public void Presisjonen_blir_halve_diagonalen()
    {
        var (_, funn, _, _, _) = Kjør(HubroRegel(cellSize: 4));

        funn.CoordinatePrecisionInMeters.Should().Be(2828);
    }

    /// <summary>
    /// Oppgir kilden en dårligere presisjon enn ruten, beholdes den — ruten gjør ikke et
    /// grovt funn mer presist.
    /// </summary>
    [Fact]
    public void Daarligere_kildepresisjon_beholdes()
    {
        var funn = Funn();
        funn.CoordinatePrecisionInMeters = 50000;

        var (_, resultat, _, _, _) = Kjør(HubroRegel(cellSize: 4), funn: funn);

        resultat.CoordinatePrecisionInMeters.Should().Be(50000);
    }

    [Fact]
    public void Datoene_grovnes_til_den_foerste_i_maaneden()
    {
        var (_, funn, kontekst, _, _) = Kjør(HubroRegel());

        funn.DateTimeCollected.Should().Be(new DateTime(1993, 7, 1));
        funn.DatetimeIdentified.Should().Be(new DateTime(1993, 7, 1),
            "Artskart 3 grovner bestemmelsesdatoen ALLTID, ogsaa naar den avviker fra innsamlingsdatoen");
        kontekst.MaskedProperties.Should().ContainKey("DateTimeIdentified");
    }

    [Fact]
    public void Lokalitetsnavn_og_merknad_erstattes()
    {
        var (_, funn, _, _, _) = Kjør(HubroRegel());

        funn.Locality.Should().Be("Locality data withheld");
        funn.Notes.Should().Be("Sensitive observation, some data is hidden or masked");
    }

    [Fact]
    public void Funnet_merkes_sensitivt()
    {
        var (_, funn, _, _, _) = Kjør(HubroRegel());

        funn.HasTag(Tag.Sensitive).Should().BeTrue();
    }

    /// <summary>
    /// Lokaliteten byttes ut: egen rad med NodeId 0, nøkkel av det MASKERTE punktet, og
    /// geometri som er hele ruten.
    /// </summary>
    [Fact]
    public void Lokaliteten_byttes_med_en_maskert()
    {
        var (_, funn, kontekst, _, _) = Kjør(HubroRegel(cellSize: 4));

        funn.Location.Should().NotBeNull();
        funn.Location!.LookupId.Should().Be("59_718000_7708000_4_sensitiv");
        funn.Location.NodeId.Should().Be(0);
        funn.Location.LocationId.Should().BeNull();
        funn.Location.Locality.Should().Be("Locality data withheld");
        funn.Location.East.Should().Be(718000);
        funn.Location.Geometry.Should().BeOfType<Polygon>("geometrien er hele ruten, ikke punktet");
        funn.Location.Geometry!.Area.Should().Be(16_000_000, "4 km i kvadrat");
        kontekst.Location.Should().BeSameAs(funn.Location);
    }

    /// <summary>
    /// DET VIKTIGSTE LEDDET. Områdene må regnes fra det maskerte punktet — ellers lekker
    /// den eksakte posisjonen ut gjennom områdefilteret selv om koordinatene er grovnet.
    /// </summary>
    [Fact]
    public void Omraadene_regnes_fra_det_maskerte_punktet()
    {
        var (_, funn, _, _, geografi) = Kjør(HubroRegel(cellSize: 4));

        geografi.Oppslag.Should().ContainSingle()
            .Which.Should().Be((718000, 7708000), "ikke (717046, 7707047)");
        funn.Location!.Areas.Should().ContainSingle()
            .Which.Fid.Should().Be("3301");
    }

    [Fact]
    public void Felter_som_baerer_posisjon_eller_dato_toemmes()
    {
        var (_, funn, kontekst, _, _) = Kjør(HubroRegel());

        funn.Habitat.Should().BeNull();
        funn.GeoreferenceRemarks.Should().BeNull();
        funn.DateTimeCollectedStr.Should().BeNull();
        funn.EventTime.Should().BeNull();

        kontekst.MaskedProperties.Should().ContainKeys(
            "Habitat", "GeoreferenceRemarks", "DateTimeCollectedStr", "EventTime");
        kontekst.MaskedProperties["DateTimeCollectedStr"].Should().Be("1993 7 26");
    }

    [Fact]
    public void Dynamiske_egenskaper_med_posisjon_toemmes()
    {
        var rutenett = new FastRutenett();
        var steg = new ImportSensitiveSpeciesStep(
            new FastRegel(HubroRegel()), rutenett, new FastGeografi(),
            new ProjNetCoordinateTransformer());

        var kontekst = new ImportContext { AllScientificNameIds = [Hubro] };
        kontekst.DynamicProperties["VerbatimLatitude"] = "69 24 00 N";
        kontekst.DynamicProperties["FootprintWKT"] = "POINT (29.3 69.4)";
        kontekst.DynamicProperties["IndividualCount"] = "2";

        steg.ValidateAndImport(new CacheRecord(), Funn(), kontekst);

        // NØKKELEN SKAL VÆRE BORTE, ikke stå med null: serialiseringen skriver
        // "VerbatimLatitude": null for en nøkkel som finnes, og Artskart 2 har den ikke.
        kontekst.DynamicProperties.Should().NotContainKey("VerbatimLatitude");
        kontekst.DynamicProperties.Should().NotContainKey("FootprintWKT");
        kontekst.DynamicProperties["IndividualCount"].Should().Be("2",
            "antall individer avslører ingen posisjon");

        kontekst.MaskedProperties["VerbatimLatitude"].Should().Be("69 24 00 N");
        kontekst.MaskedProperties["FootprintWKT"].Should().Be("POINT (29.3 69.4)");
    }

    /// <summary>
    /// SPORENE ETTER ORIGINALEN SKAL IKKE LIGGE IGJEN. <c>ImportGeometryStep</c> legger
    /// kildens koordinat under <c>_original_</c>, og <c>ImportSimplePropertiesStep</c>
    /// legger dag, måned og år hver for seg — dagen alene gjenskaper datoen maskeringen
    /// grovnet bort. Ingen av dem skal havne i <c>MaskedProperties</c> heller;
    /// originalen ligger i <c>SensitiveObservationData</c>.
    /// </summary>
    [Fact]
    public void Sporene_etter_originalen_fjernes_helt()
    {
        var kontekst = new ImportContext { AllScientificNameIds = [Hubro] };
        kontekst.DynamicProperties[ImportContext.OriginalValuePrefix + "Latitude"] = "69.4";
        kontekst.DynamicProperties[ImportContext.OriginalValuePrefix + "Longitude"] = "29.3";
        kontekst.DynamicProperties[ImportContext.OriginalValuePrefix + "CoordinatePrecisionInMeters"] = "10";
        kontekst.DynamicProperties["Day"] = "26";
        kontekst.DynamicProperties["Month"] = "7";
        kontekst.DynamicProperties["Year"] = "1993";
        kontekst.DynamicProperties["IndividualCount"] = "2";

        var steg = new ImportSensitiveSpeciesStep(
            new FastRegel(HubroRegel()), new FastRutenett(), new FastGeografi(),
            new ProjNetCoordinateTransformer());

        steg.ValidateAndImport(new CacheRecord(), Funn(), kontekst);

        foreach (var navn in new[]
        {
            ImportContext.OriginalValuePrefix + "Latitude",
            ImportContext.OriginalValuePrefix + "Longitude",
            ImportContext.OriginalValuePrefix + "CoordinatePrecisionInMeters",
            "Day", "Month", "Year"
        })
        {
            kontekst.DynamicProperties.Should().NotContainKey(navn);
            kontekst.MaskedProperties.Should().NotContainKey(navn);
        }

        kontekst.DynamicProperties["IndividualCount"].Should().Be("2");
    }

    /// <summary>
    /// Kildereferanser kan navngi stedet. Artskart 2 flytter dem til
    /// <c>MaskedProperties</c> og tømmer lista.
    /// </summary>
    [Fact]
    public void Kildereferanser_flyttes_og_toemmes()
    {
        var funn = Funn();
        funn.AddAssociatedReference("Rapport om reiret i Kvænangen");

        var (_, resultat, kontekst, _, _) = Kjør(HubroRegel(), funn: funn);

        resultat.AssociatedReferences.Should().BeEmpty();
        kontekst.MaskedProperties["AssociatedReferences"]
            .Should().Be("Rapport om reiret i Kvænangen");
    }

    /// <summary>
    /// Mediefiler kan avsløre posisjonen i seg selv. De tømmes, og bare antallet lagres
    /// — Artskart 2 serialiserer hele lista, og den bærer URL-er og beskrivelser.
    /// </summary>
    [Fact]
    public void Mediefiler_toemmes_og_bare_antallet_lagres()
    {
        var funn = Funn();
        funn.MediaFiles.Add(new ImportedMediaFile());
        funn.MediaFiles.Add(new ImportedMediaFile());

        var (_, resultat, kontekst, _, _) = Kjør(HubroRegel(), funn: funn);

        resultat.MediaFiles.Should().BeEmpty();
        kontekst.MaskedProperties["MediaFileCount"].Should().Be("2");
        kontekst.MaskedProperties.Should().NotContainKey("MediaFiles");
    }

    /// <summary>JSON-en sorteres på nøkkel, ellers ser to like maskeringer ulike ut.</summary>
    [Fact]
    public void Maskerte_egenskaper_serialiseres_sortert()
    {
        var (_, funn, _, _, _) = Kjør(HubroRegel());

        funn.SensitiveData!.MaskedProperties.Should().NotBeNullOrEmpty();

        var nøkler = JsonSerializer.Deserialize<Dictionary<string, string>>(
            funn.SensitiveData.MaskedProperties!)!.Keys.ToList();

        nøkler.Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    /// <summary>
    /// «Skjul» maskerer med 50 km. Posten beholdes og blir søkbar, men i en rute på
    /// 2 500 km² — Artskart 2s valg, og begrunnelsen står i kilden: «hidden enough but
    /// still searchable».
    /// </summary>
    [Fact]
    public void Skjul_maskerer_med_femti_kilometers_rute()
    {
        var regel = new SpeciesSensitivity(Hubro, "Bubo scandiacus", 0, [AccessCategory.C]);

        var (svar, funn, _, rutenett, _) = Kjør(regel);

        svar.ValidationCode.Should().Be(RecordValidationCode.SensitiveSpecies);
        svar.NotificationCode.Should().Be(RecordNotificationCode.RecordShouldBeHidden);
        funn.HasTag(Tag.Sensitive).Should().BeTrue();

        rutenett.Oppslag.Should().ContainSingle()
            .Which.Item3.Should().Be(50, "skjul utføres som maskering med 50 km-rute");

        funn.CoordinatePrecisionInMeters.Should().Be(35355, "halve diagonalen i en 50 km-rute");
    }

    /// <summary>
    /// Et sensitivt datasett uten artsregel har ingen rutestørrelse. Da grovnes det til
    /// 4 km, den minste tabellen.
    /// </summary>
    [Fact]
    public void Sensitivt_datasett_uten_regel_grovnes_til_4_km()
    {
        var (svar, funn, _, rutenett, _) = Kjør(regel: null, datasettSensitivt: true);

        svar.NotificationCode.Should().Be(RecordNotificationCode.DatasetShouldBeMasked);
        rutenett.Oppslag.Should().ContainSingle().Which.Km.Should().Be(4);
        funn.East.Should().Be(718000);
    }

    /// <summary>
    /// REGELENS RUTESTØRRELSE BRUKES IKKE NÅR REGELEN GJELDER. Hubro er en 16 km-art, men
    /// Artskart 2 maskerer med 4 km når det er artsregelen som utløser maskeringen —
    /// <c>cellSize</c> heves bare i datasettgrenen. Gjenskapt med vilje; se punkt 27 i
    /// bugdokumentet.
    /// </summary>
    [Fact]
    public void Regelens_rutestorrelse_brukes_ikke_nar_regelen_gjelder()
    {
        var (svar, funn, _, rutenett, _) = Kjør(HubroRegel(cellSize: 16));

        svar.NotificationCode.Should().Be(RecordNotificationCode.RecordShouldBeMasked);
        rutenett.Oppslag.Should().ContainSingle().Which.Km.Should().Be(4);
        funn.CoordinatePrecisionInMeters.Should().Be(2828, "halve diagonalen i en 4 km-rute");
    }

    /// <summary>
    /// ... OG BRUKES NÅR DEN IKKE GJELDER. Regelen traff taksonet, men atferdskravet slo
    /// den ut, så det er datasettet som maskerer. Da tar Artskart 2
    /// <c>Math.Max(4, regelens rutestørrelse)</c> — altså 16 for hubro, fra en regel som
    /// nettopp ble funnet uanvendelig.
    /// </summary>
    [Fact]
    public void Regelens_rutestorrelse_brukes_nar_datasettet_maskerer()
    {
        var regel = new SpeciesSensitivity(
            Hubro, "Bubo bubo", 16, [AccessCategory.A],
            Behaviors: [SensitiveBehavior.Reproductive]);

        var funn = Funn();
        funn.BehaviorIds.Add((int)SensitiveBehavior.Dead);

        var (svar, _, _, rutenett, _) = Kjør(regel, datasettSensitivt: true, funn: funn);

        svar.NotificationCode.Should().Be(RecordNotificationCode.DatasetShouldBeMasked);
        rutenett.Oppslag.Should().ContainSingle().Which.Km.Should().Be(16);
    }

    /// <summary>
    /// LAT/LON SKAL FØLGE DET MASKERTE PUNKTET. Står de igjen på originalen, ligger den
    /// eksakte posisjonen i indeksen i to kolonner mens UTM-paret er grovnet.
    /// </summary>
    [Fact]
    public void Breddegrad_og_lengdegrad_regnes_om_fra_rutesenteret()
    {
        var (_, funn, _, _, _) = Kjør(HubroRegel());

        funn.East.Should().Be(718000);
        funn.North.Should().Be(7708000);

        funn.Latitude.Should().NotBe(69.4, "originalen skal ikke ligge igjen");
        funn.Longitude.Should().NotBe(29.3, "originalen skal ikke ligge igjen");

        // Rutesenteret 718000/7708000 omregnet til WGS84, med samme avrunding som
        // ImportGeometryStep bruker for ekte koordinater. MERK at lengdegraden flytter
        // seg mye: fikstur-funnets lat/lon (69,4/29,3) svarer ikke til dets eget
        // UTM-par, og det er nettopp poenget — det er UTM-paret som gjelder.
        funn.Latitude.Should().BeApproximately(69.392209, 0.0001);
        funn.Longitude.Should().BeApproximately(20.556356, 0.0001);

        funn.SensitiveData!.Latitude.Should().Be(69.4, "originalen bevares");
        funn.SensitiveData.Longitude.Should().Be(29.3);
    }

    /// <summary>
    /// Mangler funnet koordinat, nullstilles posisjonen uten rutenettoppslag — det
    /// finnes ingen rute å snappe til.
    /// </summary>
    [Fact]
    public void Funn_uten_koordinat_nullstilles()
    {
        var funn = Funn();
        funn.Latitude = 0;
        funn.Longitude = 0;

        var (_, resultat, _, rutenett, _) = Kjør(HubroRegel(), funn: funn);

        resultat.East.Should().Be(0);
        resultat.North.Should().Be(0);
        resultat.Latitude.Should().Be(0);
        rutenett.Oppslag.Should().BeEmpty();
        resultat.SensitiveData!.East.Should().Be(717046, "originalen bevares likevel");
    }

    /// <summary>
    /// Uten koordinat skal funnet likevel bort fra nodens vanlige lokalitet: den deles med
    /// usensitive funn og bærer lokalitetsteksten til funnet som opprettet den.
    /// </summary>
    [Fact]
    public void Funn_uten_koordinat_faar_en_sensitiv_lokalitet()
    {
        var funn = Funn();
        funn.Latitude = 0;
        funn.Longitude = 0;

        var (_, resultat, kontekst, _, geografi) = Kjør(HubroRegel(cellSize: 4), funn: funn);

        resultat.Location!.LookupId.Should().Be("59_0_0_4_sensitiv");
        resultat.Location.NodeId.Should().Be(0);
        resultat.Location.LocationId.Should().BeNull();
        resultat.Location.Locality.Should().Be("Locality data withheld");
        resultat.Location.East.Should().Be(0);
        resultat.Location.North.Should().Be(0);
        resultat.Location.Geometry.Should().BeOfType<Point>()
            .Which.Coordinate.Should().Be(new Coordinate(0, 0));
        resultat.Location.Areas.Should().BeEmpty("origo ligger ikke i noe område");
        geografi.Oppslag.Should().BeEmpty();
        kontekst.Location.Should().BeSameAs(resultat.Location);
    }

    [Fact]
    public void Funn_uten_koordinat_paa_samme_node_deler_sensitiv_lokalitet()
    {
        var første = Funn();
        første.Latitude = 0;
        første.Longitude = 0;

        var andre = Funn();
        andre.Latitude = 0;
        andre.Longitude = 0;
        andre.East = 123456;
        andre.North = 6543210;

        var a = Kjør(HubroRegel(), funn: første).Funn.Location!.LookupId;
        var b = Kjør(HubroRegel(), funn: andre).Funn.Location!.LookupId;

        a.Should().Be(b);
    }

    /// <summary>
    /// Node 1010 bygger vanlige nøkler av kildens LocationID. Den sensitive nøkkelen gjør
    /// ikke det: Artskart 2 bruker alltid punktet og ruten.
    /// </summary>
    [Fact]
    public void Sensitiv_noekkel_paa_node_1010_bruker_punktet_ikke_kildens_lokalitet()
    {
        var funn = Funn();
        funn.NodeId = 1010;

        var steg = new ImportSensitiveSpeciesStep(
            new FastRegel(HubroRegel(cellSize: 4)), new FastRutenett(), new FastGeografi(),
            new ProjNetCoordinateTransformer());

        steg.ValidateAndImport(
            new CacheRecord { LocationID = "lokalitet-fra-kilden" }, funn,
            new ImportContext { AllScientificNameIds = [Hubro] });

        funn.Location!.LookupId.Should().Be("1010_718000_7708000_4_sensitiv");
    }

    [Fact]
    public void Avgjoerelsen_settes_paa_observasjonen()
    {
        var (_, funn, _, _, _) = Kjør(HubroRegel(cellSize: 8));

        funn.Sensitivity.Action.Should().Be(SensitivityAction.Masker);
        funn.Sensitivity.CellSizeKm.Should().Be(8);
        funn.Sensitivity.Reason.Should().Be("Bubo bubo");
    }
}
