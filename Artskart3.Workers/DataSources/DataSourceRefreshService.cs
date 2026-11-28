using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Workers.DataSources;

/// <summary>
/// Speiler datakilderegisteret fra Artskart 2s dokumentlager inn i <c>dbo.DataSource</c>.
///
/// HVORFOR DET MÅ SPEILES HVER KJØRING OG IKKE ÉN GANG. Registeret eies av Artskart 2
/// gjennom overgangen og redigeres der — i Artskart 2s adminflate. En node som settes
/// sensitiv, får nye overstyringer eller merkes slettet mellom to netter skal behandles
/// riktig ved neste kjøring, ikke ved neste manuelle overføring.
///
/// REGISTERET FINNES BARE I RAVEN. Artskart 2s indeksdatabase har ingen
/// <c>DataSource</c>-tabell i det hele tatt — jeg sjekket <c>sys.tables</c> i gullbasen.
/// <c>DataSourceService</c> i Artskart 2 er et rent RavenDB-lag mot dokumenttypen
/// <c>SourceDataBase</c>.
///
/// UPSERT, ALDRI SLETTING. En node som forsvinner fra registeret blir stående.
/// <c>Observation.NodeId</c> har ingen fremmednøkkel hit, så en sletting ville ikke
/// feilet — den ville gjort postene til noden uforklarlige, uten at noe sa fra.
/// <c>IsDeleted</c> følger kildens flagg, og det er den <c>ActiveNodesAsync</c>
/// filtrerer på.
///
/// MIDLERTIDIG. Når Artskart 3 tar over, fjernes RavenDB og registeret lever i SQL
/// Server. Da slettes denne mappen.
/// </summary>
public sealed class DataSourceRefreshService(
    IDataSourceDocumentSource kilde,
    ArtskartDbContext db,
    ILogger<DataSourceRefreshService> logger)
{
    public async Task<DataSourceRefreshResult> RefreshAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Speiler datakildene fra {Kilde}", kilde.Describe());

        var dokumenter = await kilde.ReadAllAsync(cancellationToken);

        if (dokumenter.Count == 0)
        {
            // TOM KILDE ER EN FEIL, IKKE ET TOMT REGISTER. Svarer Raven med ingenting,
            // skal vi ikke konkludere med at det ikke finnes datakilder — importen ville
            // da logget «Ingen noder å importere» og sett ut som en rolig natt.
            throw new InvalidOperationException(
                $"Datakilderegisteret i {kilde.Describe()} er tomt. Importen ville kjort "
                + "ingenting; dette er en feil i tilkoblingen eller i oppslaget, ikke et "
                + "tomt register.");
        }

        var ider = dokumenter.Select(x => x.Id).ToArray();

        var eksisterende = await db.Set<DataSource>()
            .Where(x => ider.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        int nye = 0, endrede = 0;

        foreach (var dokument in dokumenter)
        {
            if (eksisterende.TryGetValue(dokument.Id, out var rad))
            {
                Kopier(dokument, rad);

                // Endringssporingen avgjør, ikke et feltoppgjør vi vedlikeholder selv.
                if (db.Entry(rad).State == EntityState.Modified) endrede++;
            }
            else
            {
                var ny = new DataSource { Id = dokument.Id };

                Kopier(dokument, ny);
                db.Set<DataSource>().Add(ny);

                nye++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        var medOverstyringer = dokumenter.Count(x => !string.IsNullOrWhiteSpace(x.ImportPropertyOverrides));
        var slettemerkede = dokumenter.Count(x => x.IsDeleted);

        // OVERSTYRINGENE LOGGES MED VILJE. De er feltet som må bli riktig: tolker
        // Artskart 2 en node med overstyringer annerledes enn oss, ser avviket ut som en
        // portfeil. Tallet gjør det synlig at de faktisk kom over.
        logger.LogInformation(
            "Datakildene er speilet: {Lest} lest, {Nye} nye, {Endrede} endret, "
            + "{Slettemerkede} slettemerkede, {MedOverstyringer} med ImportPropertyOverrides.",
            dokumenter.Count, nye, endrede, slettemerkede, medOverstyringer);

        return new DataSourceRefreshResult(
            kilde.Describe(), dokumenter.Count, nye, endrede, slettemerkede, medOverstyringer);
    }

    /// <summary>
    /// Feltene Artskart 2s dokument og vår entitet deler. Nitten navn, én til én —
    /// entiteten ble laget etter dokumentet.
    ///
    /// <c>SortableId</c> er IKKE med: den er en beregnet sorteringsnøkkel Artskart 2
    /// bruker i sin egen listevisning, og har ingen kolonne her.
    /// </summary>
    private static void Kopier(DataSourceDocument fra, DataSource til)
    {
        til.Name = fra.Name;
        til.RemoteDataSourceType = (RemoteDataSourceType)fra.RemoteDataSourceType;
        til.RecordsBatchSize = fra.RecordsBatchSize;
        til.RemoteDataSourceV = fra.RemoteDataSourceV;
        til.RemoteDataSourceAdress = fra.RemoteDataSourceAdress;
        til.GbifIptArchiveName = fra.GbifIptArchiveName;
        til.Notes = fra.Notes;
        til.IsEditedNameOrNotes = fra.IsEditedNameOrNotes;
        til.NonValidOccuranceIds = fra.NonValidOccuranceIds;
        til.GbifApiQuery = fra.GbifApiQuery;
        til.HarvestPropertyOverrides = fra.HarvestPropertyOverrides;
        til.ImportPropertyOverrides = fra.ImportPropertyOverrides;
        til.UpdateFrequencyInDays = fra.UpdateFrequencyInDays;
        til.GbifDataSetId = fra.GbifDataSetId;
        til.GbifDoi = fra.GbifDoi;
        til.GbifPublisherId = fra.GbifPublisherId;
        til.IsSensitive = fra.IsSensitive;
        til.IsDeleted = fra.IsDeleted;
    }
}

/// <param name="Source">Hvor dataene kom fra.</param>
/// <param name="Read">Dokumenter lest fra registeret.</param>
/// <param name="Added">Noder som ikke fantes i <c>DataSource</c> før.</param>
/// <param name="Changed">Noder der minst ett felt fikk en ny verdi.</param>
/// <param name="Deleted">Noder kilden har merket slettet. De blir stående, men kjøres ikke.</param>
/// <param name="WithOverrides">
/// Noder med <c>ImportPropertyOverrides</c>. Logges fordi det er feltet som må bli riktig.
/// </param>
public sealed record DataSourceRefreshResult(
    string Source,
    int Read,
    int Added,
    int Changed,
    int Deleted,
    int WithOverrides);
