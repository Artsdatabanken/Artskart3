using Artskart3.Core.Application.Import.Helpers;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Sensitivity;
using Artskart3.Core.Domain.Enums;
using NetTopologySuite.Geometries;

namespace Artskart3.Core.Application.Import.Steps;

/// <summary>
/// Maskerer sensitive funn. Port av Artskart 2s <c>ImportCheckSensitiveSpecies</c>.
/// Fase 8, plan 4.10.
///
/// REKKEFØLGEN I KJEDEN ER IKKE FRI. Steget må kjøre
///
/// - ETTER <c>ImportGeometryStep</c>, som setter koordinaten og lokaliteten,
/// - ETTER <c>ImportMediaStep</c>, fordi mediefiler skal tømmes og de ikke finnes før
///   det steget har kjørt — Artskart 2 har det omvendt og tømmer en liste som ennå er
///   tom, og det er målt til å ikke ha utslag (0 mediefiler på 750 maskerte poster),
///   men her er det gjort i riktig rekkefølge,
/// - FØR <c>ImportStatusForRegionStep</c>, fordi Svalbard-vurderingen skal se den
///   MASKERTE posisjonen.
///
/// LOKALITETEN BYTTES UT, IKKE BARE KOORDINATEN. En maskert observasjon får en egen
/// lokalitetsrad med <c>NodeId = 0</c>, nøkkel
/// <c>{node}_{maskertØst}_{maskertNord}_{rutestørrelse}_sensitiv</c> og områdene regnet
/// om fra det maskerte punktet. Uten det siste lekker den eksakte posisjonen ut gjennom
/// områdefilteret selv om koordinatene er grovnet — områdetellingene leser
/// <c>ObservationEntityIndex</c>, som er bygget av lokalitetens områder. Målt i Artskart
/// 2: 530 slike lokaliteter for 750 maskerte poster, altså én per rute.
///
/// SKJUL ER OGSÅ MASKERING. <see cref="SensitivityAction.Skjul"/> høres ut som en annen
/// operasjon, men Artskart 2 utfører den som maskering med en 50 km-rute. Kildens egen
/// begrunnelse står i <c>ImportCheckSensitiveSpecies</c>: «It was decided that hidden
/// observations should be placed in 50 km cells, which is hidden enough but still
/// searchable». Se <see cref="EffektivRutestørrelse"/>.
/// </summary>
public class ImportSensitiveSpeciesStep : IImportStep
{
    /// <summary>Teksten Artskart 2 setter som lokalitetsnavn på maskerte funn.</summary>
    private const string SkjultLokalitet = "Locality data withheld";

    /// <summary>Merknaden Artskart 2 setter på maskerte funn.</summary>
    private const string SkjultMerknad = "Sensitive observation, some data is hidden or masked";

    /// <summary>
    /// Rutestørrelsen alt maskeres med når ingenting hever den. Artskart 2s
    /// <c>var cellSize = 4</c>.
    /// </summary>
    private const int StandardRutestørrelse = 4;

    /// <summary>
    /// Rutestørrelsen funn som skal skjules maskeres med. Ingen tabell dekker 50 km, så
    /// ruten beregnes — <see cref="MaskingGridService"/> går over til det beregnede
    /// gitteret over 16 km, slik Artskart 2 gjør.
    /// </summary>
    private const int SkjultRutestørrelse = 50;

    private static Point Origo => new(new Coordinate(0, 0)) { SRID = CoordinateSystems.Etrs89UtmZone33N };

    /// <summary>
    /// Formatet bestemmelsesdatoen bevares med i <c>MaskedProperties</c>.
    ///
    /// NORSK FORMAT, OG DET ER ARTSKART 2s. Der er linja
    /// <c>MaskedProperties.Add("DateTimeIdentified", obs.DatetimeIdentified.ToString())</c>
    /// — uten format og uten kultur — og <c>Program.cs</c> setter tråden til nb-NO. Det
    /// gir «01.02.2002 00:00:00». Et første utkast her brukte ISO 8601 («O»), som er den
    /// bedre strengen, og da avvek alle 742 maskerte poster i gullsettet på nettopp dette
    /// feltet.
    ///
    /// Kulturen er oppgitt eksplisitt og ikke tatt fra tråden, slik at importen gir samme
    /// svar uansett hva den kjører under.
    /// </summary>
    private const string BevartDatoformat = "dd.MM.yyyy HH:mm:ss";

    private static readonly System.Globalization.CultureInfo BevartKultur =
        System.Globalization.CultureInfo.GetCultureInfo("nb-NO");

    /// <summary>
    /// De dynamiske egenskapene som bærer posisjon eller dato ordrett, og som derfor må
    /// tømmes. Artskart 2s liste, i samme rekkefølge.
    /// </summary>
    private static readonly string[] PosisjonsEgenskaper =
    [
        "VerbatimLatitude", "VerbatimLongitude", "VerbatimCoordinates",
        "DecimalLatitude", "DecimalLongitude", "FootprintWKT",
        "VerbatimLocality", "LocationRemarks", "Island", "GeoreferenceSources",
        "CoordinatePrecision", "EventDate", "EventTime"
    ];

    private readonly ISensitiveSpeciesRules _regler;
    private readonly IMaskingGridService _rutenett;
    private readonly IGeographyService _geografi;
    private readonly ICoordinateTransformer _transformator;

    public ImportSensitiveSpeciesStep(
        ISensitiveSpeciesRules regler,
        IMaskingGridService rutenett,
        IGeographyService geografi,
        ICoordinateTransformer transformator)
    {
        _regler = regler;
        _rutenett = rutenett;
        _geografi = geografi;
        _transformator = transformator;
    }

    public ImportStepType StepType => ImportStepType.Post;

    public ImportRecordResult ValidateAndImport(
        CacheRecord record, ImportedObservation observation, ImportContext context)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(context);

        var regel = _regler.Match(context.AllScientificNameIds ?? []);
        var dom = SensitivityEvaluator.Evaluate(observation, regel, context.IsDatasetSensitive);

        observation.Sensitivity = dom;

        if (!dom.KreverRedigering) return ImportRecordResult.Ok();

        Maskér(observation, context, EffektivRutestørrelse(dom, regel));

        return ImportRecordResult.Sensitive(dom.NotificationCode, dom.Reason);
    }

    /// <summary>
    /// Rutestørrelsen funnet faktisk maskeres med. Port av linjene i Artskart 2s
    /// <c>ImportCheckSensitiveSpecies.ValidateAndImportRecord</c>, og de er ikke det man
    /// ville skrevet.
    ///
    /// REGELENS RUTESTØRRELSE BRUKES BARE NÅR REGELEN IKKE GJELDER. Artskart 2 starter på
    /// 4 km og hever den bare i grenen <c>NotificationCode == DatasetShouldBeMasked</c> —
    /// altså når artsregelen traff taksonet men ble satt ut av spill av hekkevinduet
    /// eller atferdskravet, og det er datasettet som utløser maskeringen. Gjelder regelen
    /// (<c>RecordShouldBeMasked</c>), maskeres funnet med 4 km uansett om regelen sier 8
    /// eller 16. Kommentaren over grenen sier det motsatte av hva koden gjør: «Use cell
    /// size from matched rule only if taxon-level sensitivity applies».
    ///
    /// Dette er gjenskapt med vilje, for at gullsettene skal stemme rad for rad. Målt i
    /// medium-settet: 137 funn av 8 og 16 km-arter med hekkeatferd — kongeørn, hubro,
    /// jaktfalk, fiskeørn, brunbjørn, jerv, vandrefalk, gaupe — maskeres av Artskart 2
    /// med 4 km, og alle 749 maskerte der har presisjon 2 828 m. Se punkt 27 i
    /// bugdokumentet; retting hører hos fagansvarlig, ikke her.
    /// </summary>
    private static int EffektivRutestørrelse(SensitivityVerdict dom, SpeciesSensitivity? regel)
    {
        if (dom.Action == SensitivityAction.Skjul) return SkjultRutestørrelse;

        if (dom.FromDataset && regel is not null)
        {
            return Math.Max(StandardRutestørrelse, regel.CellSize);
        }

        return StandardRutestørrelse;
    }

    private void Maskér(
        ImportedObservation observation, ImportContext context, int rutestørrelse)
    {
        FlyttOriginalenTilSensitiveData(observation);

        var manglerKoordinat = GeoPoint.IsNullPosition(observation.Longitude, observation.Latitude);

        if (manglerKoordinat)
        {
            NullstillPosisjon(observation);

            // OGSÅ UTEN KOORDINAT FÅR FUNNET EN SENSITIV LOKALITET, som i Artskart 2.
            // Ellers blir det stående på nodens vanlige lokalitet for funn uten
            // koordinat, og den bærer lokalitetsteksten til funnet som opprettet den.
            ByttLokalitet(observation, context, Origo, rutestørrelse, medOmråder: false);
        }
        else
        {
            var rute = _rutenett.GetCell(observation.East, observation.North, rutestørrelse);

            GrovnePosisjon(observation, rute, rutestørrelse);
            ByttLokalitet(observation, context, rute.Polygon, rutestørrelse, medOmråder: true);
        }

        TømFelterSomBærerPosisjonEllerDato(observation, context);

        observation.AddTag(Tag.Sensitive);

        if (observation.MediaFiles.Count > 0)
        {
            // Mediefiler kan være sensitive i seg selv — et bilde av reiret viser hvor
            // det er. Antallet lagres, ikke filene: Artskart 2 serialiserer hele lista
            // inn i MaskedProperties, og det er den eksakte posisjonen i et annet format.
            context.MaskedProperties["MediaFileCount"] =
                observation.MediaFiles.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            observation.MediaFiles.Clear();
        }

        if (context.MaskedProperties.Count > 0 && observation.SensitiveData is not null)
        {
            observation.SensitiveData.MaskedProperties = SerialiserSortert(context.MaskedProperties);
        }

        // ETTER serialiseringen, slik Artskart 2 gjør det — da havner de ikke i
        // MaskedProperties.
        FjernSporEtterOriginalen(context);
    }

    /// <summary>
    /// Originalen flyttes til <c>SensitiveData</c> FØR noe grovnes, og datoen grovnes til
    /// den 1. i måneden.
    /// </summary>
    private static void FlyttOriginalenTilSensitiveData(ImportedObservation observation)
    {
        observation.SensitiveData = new ImportedSensitiveData
        {
            Latitude = observation.Latitude,
            Longitude = observation.Longitude,
            CoordinatePrecisionInMeters = observation.CoordinatePrecisionInMeters,
            East = observation.East,
            North = observation.North,
            Locality = observation.Locality,
            Notes = observation.Notes,
            DateTimeCollected = observation.DateTimeCollected,
            Geometry = observation.Location?.Geometry
        };

        observation.DateTimeCollected = DenFørsteIMåneden(observation.DateTimeCollected);
        observation.Locality = SkjultLokalitet;
        observation.Notes = SkjultMerknad;
    }

    /// <summary>
    /// Koordinaten byttes med rutens senterpunkt — i begge koordinatsystemer.
    ///
    /// LAT/LON MÅ REGNES OM, IKKE BARE ØST/NORD. Begge par lagres på observasjonen, og
    /// lar man lat/lon stå, ligger den eksakte posisjonen igjen i to kolonner mens
    /// UTM-paret er grovnet. Artskart 2 regner om senterpunktet med
    /// <c>GetCenterOfSquareInDatum4326</c>, og det gjøres her med samme transformasjon og
    /// samme avrunding som <c>ImportGeometryStep</c> bruker for ekte koordinater.
    /// </summary>
    private void GrovnePosisjon(
        ImportedObservation observation, MaskingCell rute, int rutestørrelse)
    {
        observation.East = rute.CentreEast;
        observation.North = rute.CentreNorth;

        var latLon = _transformator.Transform(
            new GeoPoint(rute.CentreEast, rute.CentreNorth, CoordinateSystems.Etrs89UtmZone33N),
            CoordinateSystems.Wgs84LatLon);

        observation.Longitude = ImportValueHelper.SetDigitsForLatLon(latLon.X);
        observation.Latitude = ImportValueHelper.SetDigitsForLatLon(latLon.Y);

        // PRESISJONEN ER DEN DÅRLIGSTE AV DE TO. Oppgir kilden en usikkerhet som er
        // større enn ruten, beholdes den — ruten gjør ikke et grovt funn mer presist.
        observation.CoordinatePrecisionInMeters = Math.Max(
            rute.PrecisionInMeters,
            observation.CoordinatePrecisionInMeters ?? rute.PrecisionInMeters);

        _ = rutestørrelse;
    }

    private static void NullstillPosisjon(ImportedObservation observation)
    {
        observation.East = 0;
        observation.North = 0;
        observation.Latitude = 0;
        observation.Longitude = 0;
    }

    /// <summary>
    /// Bytter lokaliteten med en maskert. Nøkkelen bygges av det MASKERTE punktet og
    /// rutestørrelsen, så alle funn i samme rute på samme node deler én rad.
    /// </summary>
    private void ByttLokalitet(
        ImportedObservation observation, ImportContext context,
        Geometry geometri, int rutestørrelse, bool medOmråder)
    {
        // RUTESTØRRELSEN STÅR I PRESISJONSLEDDET, ikke presisjonen. Artskart 2s egen
        // begrunnelse: «Use CellSize instead of precision to have same lookupId for the
        // different grids with given cell size» — presisjonen er hevet til postens egen
        // der den er dårligere, og da ville to funn i samme rute fått to lokaliteter.
        //
        // KILDENS LocationID ER IKKE MED, heller ikke på node 1010. Artskart 2 sender en
        // tom proxy inn i GenerateIdForSensitiveObservation, så nøkkelen er alltid
        // punktet og ruten.
        var nøkkel = ImportedLocation.LagNøkkel(
            observation.NodeId, observation.East, observation.North,
            rutestørrelse, locationId: null) + "_sensitiv";

        var lokalitet = new ImportedLocation
        {
            LookupId = nøkkel,

            // NodeId 0 og LocationId null er Artskart 2s verdier for sensitive
            // lokaliteter. Node 0 i Location-tabellen er nettopp disse radene.
            NodeId = 0,
            LocationId = null,

            East = observation.East,
            North = observation.North,
            Latitude = observation.Latitude,
            Longitude = observation.Longitude,
            CoordinatePrecision = observation.CoordinatePrecisionInMeters,
            Locality = SkjultLokalitet,

            // Geometrien er HELE RUTEN, ikke senterpunktet. Det er maskeringens
            // utstrekning, og det er den Artskart 2 lagrer. Uten koordinat: origo.
            Geometry = geometri
        };

        // OMRÅDENE REGNES OM FRA DET MASKERTE PUNKTET. Dette er leddet som hindrer at
        // den eksakte posisjonen lekker gjennom områdefilteret.
        if (medOmråder)
        {
            foreach (var område in _geografi.GetAreasForCoordinate(observation.East, observation.North))
            {
                lokalitet.Areas.Add(new LocationArea(
                    område.Id, område.AreaTypeId, område.Fid, område.Name));
            }
        }

        observation.Location = lokalitet;
        context.Location = lokalitet;
    }

    /// <summary>
    /// Felt som bærer posisjonen eller den eksakte datoen i et annet format. Originalen
    /// legges i <c>MaskedProperties</c> før feltet tømmes.
    /// </summary>
    private static void TømFelterSomBærerPosisjonEllerDato(
        ImportedObservation observation, ImportContext context)
    {
        Flytt(context, "Habitat", observation.Habitat, () => observation.Habitat = null);
        Flytt(context, "GeoreferenceRemarks", observation.GeoreferenceRemarks,
            () => observation.GeoreferenceRemarks = null);
        Flytt(context, "DateTimeCollectedStr", observation.DateTimeCollectedStr,
            () => observation.DateTimeCollectedStr = null);
        Flytt(context, "EventTime", observation.EventTime, () => observation.EventTime = null);

        if (observation.AssociatedReferences.Count > 0)
        {
            context.MaskedProperties["AssociatedReferences"] =
                string.Join('|', observation.AssociatedReferences);

            observation.AssociatedReferences.Clear();
        }

        // BESTEMMELSESDATOEN GROVNES ALLTID. Artskart 2 gjør det bare når den er samme
        // dag som innsamlingsdatoen, og da slipper 25 av 750 poster unna med eksakt dato
        // — se plan 4.10.2, der beslutningen er at de 25 skal rettes, ikke gjenskapes.
        if (observation.DatetimeIdentified.HasValue)
        {
            context.MaskedProperties["DateTimeIdentified"] =
                observation.DatetimeIdentified.Value.ToString(BevartDatoformat, BevartKultur);

            observation.DatetimeIdentified = DenFørsteIMåneden(observation.DatetimeIdentified);
        }

        // NØKKELEN FJERNES, DEN SETTES IKKE TIL null. Serialiseringen i
        // `ImportRecordProcessor` skriver `"VerbatimLatitude": null` for en nøkkel som
        // står med null, mens Artskart 2s `RemoveDynamicProperty` tar den helt ut. Og
        // tomme verdier flyttes også: Artskart 2 ser bare på om nøkkelen finnes.
        foreach (var navn in PosisjonsEgenskaper)
        {
            if (!context.DynamicProperties.TryGetValue(navn, out var verdi)) continue;

            context.MaskedProperties.TryAdd(navn, verdi);
            context.RemoveDynamicProperty(navn);
        }
    }

    /// <summary>
    /// Sporene etter originalen som IKKE skal bevares noe sted.
    ///
    /// DISSE LEKKER DEN EKSAKTE POSISJONEN OG DATOEN. <c>ImportGeometryStep</c> legger
    /// kildens koordinat under <c>_original_</c> når den tolker om verdien, og
    /// <c>ImportSimplePropertiesStep</c> legger inn dag, måned og år hver for seg. Begge
    /// er den maskerte posten til overs — dagen alene gjenskaper datoen maskeringen
    /// nettopp grovnet bort.
    ///
    /// DE LAGRES IKKE I <c>MaskedProperties</c>. Artskart 2 fjerner dem ETTER at
    /// <c>MaskedProperties</c> er serialisert, så de havner aldri der, og det er bevart:
    /// originalkoordinaten ligger allerede i <c>SensitiveObservationData</c>, og dag og
    /// måned følger av den opprinnelige datoen i samme rad.
    /// </summary>
    private static void FjernSporEtterOriginalen(ImportContext context)
    {
        context.RemoveDynamicProperty(ImportContext.OriginalValuePrefix + "Latitude");
        context.RemoveDynamicProperty(ImportContext.OriginalValuePrefix + "Longitude");
        context.RemoveDynamicProperty(
            ImportContext.OriginalValuePrefix + "CoordinatePrecisionInMeters");

        context.RemoveDynamicProperty("Day");
        context.RemoveDynamicProperty("Month");
        context.RemoveDynamicProperty("Year");
    }

    private static void Flytt(ImportContext context, string navn, string? verdi, Action tøm)
    {
        if (string.IsNullOrWhiteSpace(verdi)) return;

        context.MaskedProperties[navn] = verdi;
        tøm();
    }

    /// <summary>Datoen grovnet til den 1. i måneden. Artskart 2s <c>RedactedDate</c>.</summary>
    private static DateTime? DenFørsteIMåneden(DateTime? dato) =>
        dato is null ? null : new DateTime(dato.Value.Year, dato.Value.Month, 1);

    /// <summary>
    /// <c>MaskedProperties</c> som JSON, sortert på nøkkel slik Artskart 2 gjør — ellers
    /// ville to like maskeringer gitt ulike strenger og sett ut som en endring. Samme
    /// sortering og tegnrømming som <c>DynamicProperties</c>, se
    /// <see cref="DynamicPropertyJson"/>.
    /// </summary>
    private static string? SerialiserSortert(IReadOnlyDictionary<string, string?> egenskaper) =>
        DynamicPropertyJson.Serialiser(
            egenskaper.Where(x => x.Value is not null).ToDictionary(x => x.Key, x => x.Value));
}
