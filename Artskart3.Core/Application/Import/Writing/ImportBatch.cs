using Artskart3.Core.Application.Import.Models;
using NetTopologySuite.Geometries;

namespace Artskart3.Core.Application.Import.Writing;

/// <summary>
/// Postene som er tolket og venter på å bli skrevet. Ren minnestruktur uten
/// EF-sporing.
///
/// HVORFOR SÅ STORE BUNTER: columnstore-indeksen krever minst 102 400 rader i én
/// setning for å komprimere en radgruppe. Artskart 2 kaller <c>SaveChanges()</c> hver
/// 100. post, og det ville gitt delta-store-rader resten av livet. Terskelen er
/// foreslått til 250 000 i planen (4.4), konfigurerbart.
///
/// LOKALITETER DELES PÅ TVERS AV OBSERVASJONER, og det er grunnen til at de ligger som
/// en egen samling her i stedet for én per observasjon: en bunt på 250 000 poster fra
/// samme node har langt færre distinkte lokaliteter, og hver av dem skal bli én rad.
/// </summary>
public class ImportBatch
{
    private readonly List<ImportedObservation> _observations = [];

    /// <summary>
    /// Lokalitetene i bunten som ikke alt finnes i basen, nøklet på
    /// <see cref="ImportedLocation.LookupId"/>.
    /// </summary>
    private readonly Dictionary<string, ImportedLocation> _locations = new(StringComparer.Ordinal);

    public IReadOnlyList<ImportedObservation> Observations => _observations;

    /// <summary>
    /// Lokalitetene som må skrives. En lokalitet som alt er kjent — fordi
    /// <see cref="LocationIdCache"/> svarte — står ikke her: observasjonen har fått
    /// <c>LocationId</c> direkte.
    /// </summary>
    public IReadOnlyCollection<ImportedLocation> Locations => _locations.Values;

    /// <summary>
    /// Identitetene som er slettet i cachen og skal fjernes fra index.
    ///
    /// EN MENGDE OG IKKE EN LISTE: cachen kan ha flere slettemerkede rader for samme
    /// identitet, og den samme <c>DELETE</c> skal ikke stå to ganger i staging.
    /// </summary>
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);

    /// <summary>Identitetene runden skal slette.</summary>
    public IReadOnlyCollection<string> Deleted => _deleted;

    /// <summary>Antall observasjoner i bunten.</summary>
    public int Count => _observations.Count;

    /// <summary>
    /// Hvor mye runden bærer i alt — observasjoner pluss slettinger.
    ///
    /// SLETTINGER MÅ TELLE MED, både for buntgrensen og for om runden skal publiseres.
    /// Node 231 har 2 052 523 slettemerkede poster mot 39 489 levende: uten dem i
    /// tellingen ville hele slettemengden samlet seg i minnet til noden var ferdig, og
    /// en runde med bare slettinger ville blitt hoppet over som «tom».
    /// </summary>
    public int TotalCount => _observations.Count + _deleted.Count;

    /// <summary>
    /// Legger posten i bunten.
    ///
    /// LOKALITETEN SLÅS OPP I BUFFERET FØRST. Treffer den, settes
    /// <c>LocationId</c> og lokaliteten trenger ikke skrives igjen. Ellers legges den i
    /// <see cref="Locations"/> — og bare én gang per <c>LookupId</c>, uansett hvor mange
    /// poster i bunten som deler den.
    /// </summary>
    public void Add(ImportedObservation observation, LocationIdCache? locationIds = null)
    {
        ArgumentNullException.ThrowIfNull(observation);

        _observations.Add(observation);

        var location = observation.Location;

        if (location is null || string.IsNullOrEmpty(location.LookupId)) return;

        if (locationIds is not null && locationIds.TryGet(location.LookupId, out var kjentId))
        {
            observation.LocationId = kjentId;

            return;
        }

        if (!_locations.TryGetValue(location.LookupId, out var stående)
            || Foretrekkes(location, stående))
        {
            _locations[location.LookupId] = location;
        }
    }

    /// <summary>
    /// Skal kandidaten overta lokalitetsraden fra den stående?
    ///
    /// NØKKELEN ER GROVERE ENN DATAENE. En lokalitet nøkles på node, øst, nord og
    /// presisjon — øst og nord som hele meter — så poster som ligger centimetere fra
    /// hverandre deler én rad. Men raden bærer <c>Locality</c>, <c>LocationId</c>,
    /// lat/lon, <c>Geometry</c> og <c>Areas</c>, som ikke følger av nøkkelen og kan være
    /// ulike på de postene. Uten en regel her avgjør rekkefølgen, og rekkefølgen er ikke
    /// en egenskap ved dataene: den avhenger av cache-lesingen og av <c>BatchSize</c>. En
    /// reimport kunne bytte navn, id og omriss på en lokalitet uten at kilden hadde
    /// endret seg. Målt på gullsett medium: 251 lokaliteter med ulik id, 101 med ulikt
    /// navn, 11 med ulikt omriss.
    ///
    /// OMRISSET SOM VINNER BESTEMMER OGSÅ OMRÅDENE. <c>ImportGeometryStep</c> slår opp
    /// områdene fra omrisset når kilden har et, så to poster med samme nøkkel og ulike
    /// omriss har ulike områdelister — og lokaliteten får listen fra den raden som
    /// vinner her, ikke en union av dem. Det er ikke nødvendigvis riktig svar, men det er
    /// det samme svaret hver gang, og det er egenskapen denne regelen finnes for. Å
    /// flette områdelistene er et eget spørsmål.
    ///
    /// REGELEN ER «MEST INFORMASJON VINNER», og rekkefølgen avgjør aldri. Kriteriene
    /// under er ordnet, og første som skiller avgjør.
    ///
    /// ÉN POST VINNER ALT, feltene flettes ikke. Kildene er selvmotsigende — målt: et
    /// <c>footprintWKT</c>-punkt og postens egne lat/lon kan ligge 0,9 m fra hverandre —
    /// og en fletting ville kombinert motsetninger fra flere poster i én rad. Raden skal
    /// beskrive ett sted slik én kilde beskrev det.
    /// </summary>
    private static bool Foretrekkes(ImportedLocation kandidat, ImportedLocation stående)
    {
        // 1. Omriss slår punkt. Et omriss bærer utstrekning et punkt ikke har.
        var kandidatOmriss = ErOmriss(kandidat.Geometry);

        if (kandidatOmriss != ErOmriss(stående.Geometry)) return kandidatOmriss;

        // 2. Blant omriss: flest hjørner. Flere hjørner er aldri mindre informasjon —
        // 471 hjørner kan forenkles til 32, men de 439 kan ikke gjenskapes.
        //
        // IKKE STØRST AREAL, og det er en systematisk feil, ikke en tilfeldig. Når et
        // omriss forenkles kuttes hjørnene UTOVER, så tilnærmingen omslutter originalen
        // og får større areal. En arealregel ville derfor foretrukket det GROVESTE
        // omrisset hver gang.
        //
        // Målt på lokalitet 39_260821_6642812_257, der kilden har to omriss: 32 hjørner
        // over 37 602 m² og 471 hjørner over 35 802 m² — og 99 % av det detaljerte
        // arealet ligger inne i det grove. Alle 11 slike lokaliteter på gullsett medium
        // har over 99 % overlapp, så omrissene beskriver samme sted i ulik oppløsning.
        if (kandidatOmriss)
        {
            var kandidatHjørner = kandidat.Geometry!.NumPoints;
            var ståendeHjørner = stående.Geometry!.NumPoints;

            if (kandidatHjørner != ståendeHjørner) return kandidatHjørner > ståendeHjørner;
        }

        // 3. og 4. Har verdien framfor å mangle den. Utløses sjelden — navnløse poster
        // konkurrerer med navngitte i 7 lokaliteter på gullsett medium, og for
        // LocationId i ingen — men en regel som kan velge tomt når kilden har en verdi
        // er feil uansett hvor sjelden den slår til.
        var kandidatNavn = !string.IsNullOrWhiteSpace(kandidat.Locality);

        if (kandidatNavn != !string.IsNullOrWhiteSpace(stående.Locality)) return kandidatNavn;

        var kandidatId = !string.IsNullOrWhiteSpace(kandidat.LocationId);

        if (kandidatId != !string.IsNullOrWhiteSpace(stående.LocationId)) return kandidatId;

        // 5. Verdiene selv, i fast rekkefølge. Her finnes ingen faglig riktig vinner —
        // «Store Heggsjøen» og «Lille Heggsjøen» er to steder i samme meterrute, og
        // kilden sier ikke hvilket raden skal hete. Kriteriet er bare til for at
        // utfallet skal være forutsigbart.
        //
        // SAMMENLIGNES PÅ VERDI, IKKE PÅ ProxyId. Det er et krav, ikke en preferanse:
        // Artskart 2 avgjør det samme i `StoreLocation` mot raden som alt står i basen,
        // og den raden har ingen ProxyId. Et tie-break på postens identitet kunne derfor
        // ikke reproduseres der, og de to løsningene ville fortsatt valgt ulikt. Alt her
        // kan leses av lokalitetsraden alene.
        var navn = string.CompareOrdinal(kandidat.Locality, stående.Locality);

        if (navn != 0) return navn < 0;

        var id = string.CompareOrdinal(kandidat.LocationId, stående.LocationId);

        if (id != 0) return id < 0;

        var bredde = Nullable.Compare(kandidat.Latitude, stående.Latitude);

        if (bredde != 0) return bredde < 0;

        return Nullable.Compare(kandidat.Longitude, stående.Longitude) < 0;
    }

    private static bool ErOmriss(Geometry? geometri) =>
        geometri is not null && geometri.NumPoints > 1;


    /// <summary>
    /// Fjerner postene med de oppgitte identitetene, og lokalitetene ingen gjenværende
    /// post bruker. Returnerer hvor mange poster som gikk ut.
    ///
    /// KALLES NÅR DATABASEN IKKE KAN SKILLE TO IDENTITETER. Se
    /// <see cref="DuplicateIdentityException"/> for hvorfor det kan skje med poster som
    /// ikke er dubletter.
    ///
    /// SAMMENLIGNINGEN ER ORDINAL, MED VILJE. Kollisjonen finnes bare i databasens
    /// kollasjon — `æ` og `ae` er samme verdi i `SQL_Latin1_General_CP1_CI_AS` — og
    /// identitetene kommer tilbake derfra i byteform. Var sammenligningen her
    /// kollasjonslik, ville den tatt med seg BEGGE postene i paret.
    ///
    /// BARNA FØLGER MED AV SEG SELV. Alle de elleve staging-tabellene som bærer
    /// <c>ProxyId</c> projiseres fra <see cref="Observations"/>, så en post som er ute
    /// av lista har ingen rader noe sted. Det er grunnen til at fjerningen hører her og
    /// ikke i SQL: der måtte elleve tabeller ryddes hver for seg, og barneradene kan
    /// ikke skilles på <c>ProxyId</c> under den kollasjonen som skapte kollisjonen.
    /// </summary>
    public int Fjern(IReadOnlyCollection<string> proxyIds)
    {
        ArgumentNullException.ThrowIfNull(proxyIds);

        if (proxyIds.Count == 0) return 0;

        var skalUt = new HashSet<string>(proxyIds, StringComparer.Ordinal);

        var fjernet = _observations.RemoveAll(
            x => x.ProxyId is not null && skalUt.Contains(x.ProxyId));

        if (fjernet == 0) return 0;

        // Lokaliteter deles på tvers av poster, så en kan bare slippes når ingen
        // gjenværende post bruker den. Uten dette ble en foreldreløs rad skrevet til
        // Location.
        var ibruk = _observations
            .Select(x => x.Location?.LookupId)
            .Where(x => !string.IsNullOrEmpty(x))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var lookupId in _locations.Keys.Where(x => !ibruk.Contains(x)).ToList())
        {
            _locations.Remove(lookupId);
        }

        return fjernet;
    }
    /// <summary>
    /// Merker en identitet for sletting. Posten er slettet i cachen, og raden skal ut
    /// av index.
    /// </summary>
    public void AddDeleted(string proxyId)
    {
        if (!string.IsNullOrEmpty(proxyId)) _deleted.Add(proxyId);
    }

    public void Clear()
    {
        _observations.Clear();
        _locations.Clear();
        _deleted.Clear();
    }
}
