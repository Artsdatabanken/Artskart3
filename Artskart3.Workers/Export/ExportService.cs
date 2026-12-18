using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Application.Validation;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Persistence.QueryBuilders;
using Artskart3.Infrastructure.Services;
using Artskart3.Workers.Configuration;
using MiniExcelLibs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using AreaType = Artskart3.Core.Domain.Enums.AreaType;
using BasisOfRecord = Artskart3.Core.Domain.Entities.BasisOfRecord;
using Behavior = Artskart3.Core.Domain.Entities.Behavior;
using Category = Artskart3.Core.Domain.Entities.Category;
using Geometry = NetTopologySuite.Geometries.Geometry;
using Location = Artskart3.Core.Domain.Entities.Location;

namespace Artskart3.Workers.Export;

/// <summary>
/// Kjører CSV- og Excel-eksport: leser observasjoner i batcher og bygger begge formatene samtidig.
///
/// Begge formatene skrives strømmende, slik at minnebruken er flat uansett hvor
/// stor eksporten er: CSV-en går rett til blob storage, mens Excel-filen bygges
/// på lokal disk før den lastes opp. Databasen leses kun én gang — MiniExcel
/// trekker rader fra <c>StreamRowsAsync</c>, som skriver CSV-linjen for hver rad
/// den gir fra seg.
///
/// KOLONNER SOM IKKE LIGGER PÅ OBSERVASJONEN
/// Rapportsettet trenger takson, artsgruppe, kategori, funntype, aktivitet,
/// organisasjon, populærnavn, kommune, fylke, verneområde og geometri. De
/// oppslagene som er små nok lastes én gang per jobb i
/// <see cref="BuildLookupsAsync"/> — Taxon er den største med 180 087 rader — mens
/// kommune, fylke, verneområde og geometri henger på lokaliteten og hentes per
/// batch i <see cref="LoadBatchAsync"/>. Begge styres av
/// <see cref="ExportColumnRegistry.GetRequirements"/>, så en eksport som ikke har
/// bedt om geometri drar den ikke gjennom nettverket.
///
/// CSV OG EXCEL ER IKKE HELT LIKE
/// Excel tar 32 767 tegn i en celle. Geometrier går over den grensen — største
/// målte er 693 600 tegn — og to rader har en AssociatedReferences som også gjør
/// det. CSV-en får alltid den fulle verdien; Excel-utgaven av raden forenkles, og
/// kolonnen «Geometri forenklet» sier hva som skjedde. Se
/// <see cref="ExcelCellFitter"/>.
/// </summary>
public class ExportService
{
    private readonly IArtsKartDbContext _context;
    private readonly IBlobStorageService _blobStorage;
    private readonly CsvWriterService _csvWriter;
    private readonly ExportColumnRegistry _columnRegistry;
    private readonly CsvExportOptions _options;
    private readonly ILogger<ExportService> _logger;
    private readonly ITaxonHierarchyService _taxonHierarchy;
    private readonly ICadastralUnitService _cadastralUnits;
    private readonly ICustomAreaService _customAreas;

    public ExportService(
        IArtsKartDbContext context,
        IBlobStorageService blobStorage,
        CsvWriterService csvWriter,
        ExportColumnRegistry columnRegistry,
        IOptions<CsvExportOptions> options,
        ILogger<ExportService> logger,
        ITaxonHierarchyService taxonHierarchy,
        ICadastralUnitService cadastralUnits,
        ICustomAreaService customAreas)
    {
        _context = context;
        _blobStorage = blobStorage;
        _csvWriter = csvWriter;
        _columnRegistry = columnRegistry;
        _options = options.Value;
        _logger = logger;
        _taxonHierarchy = taxonHierarchy;
        _cadastralUnits = cadastralUnits;
        _customAreas = customAreas;
    }

    public async Task ProcessJobAsync(CsvExportJob job, CancellationToken cancellationToken)
    {
        await EnsureBlobStorageConnectionAsync(cancellationToken);

        var columns = JsonSerializer.Deserialize<List<string>>(job.SelectedColumns) ?? [];
        var filter = JsonSerializer.Deserialize<ObservationSearchFilterDto>(job.FilterJson)
                     ?? new ObservationSearchFilterDto();

        // Filteret valideres her OGSÅ, selv om ExportController validerer før jobben
        // legges inn. Jobben er lagret JSON, og den kan være lagret før reglene ble
        // strengere — eller av et lagret filter laget da. ObservationQueryBuilder
        // smalner RegistrationStatusId til byte med en unchecked cast, så 258 ville
        // blitt 2 og CSV-en inneholdt «ikke påvist» uten at noen hadde bedt om det.
        // Bedre en jobb som feiler med en begrunnelse enn en fil med feil innhold.
        if (ObservationFilterValidator.GetError(filter) is { } filterError)
        {
            _logger.LogWarning(
                "Eksportjobb {JobId} har et ugyldig filter og kjøres ikke: {Feil}", job.Id, filterError);
            throw new InvalidOperationException($"Ugyldig filter: {filterError}");
        }

        if (await ObservationFilterValidator.GetCustomAreaSizeErrorAsync(filter, _customAreas, cancellationToken) is { } sizeError)
        {
            _logger.LogWarning("Eksportjobb {JobId} har et for stort egendefinert område: {Feil}", job.Id, sizeError);
            throw new InvalidOperationException($"Ugyldig filter: {sizeError}");
        }

        columns = _columnRegistry.NormalizeColumnNames(columns);

        if (columns.Count == 0)
        {
            columns = _columnRegistry.GetDefaultColumnNames();
        }

        var requirements = ExportColumnRegistry.GetRequirements(columns);
        var context = new ExportRowContext
        {
            Lookups = await BuildLookupsAsync(requirements, cancellationToken)
        };

        var storedListIds = new List<int>();
        var query = await BuildQueryAsync(filter, requirements.Detail, storedListIds, cancellationToken);
        // Hver batch leser de lagrede lokasjonslistene på nytt, og en lang eksport kan vare
        // lenger enn ryddingen lar ubrukte lister ligge. Merkes ved start og jevnlig underveis.
        await LocationListStore.MarkUsedAsync(_context, storedListIds, cancellationToken);
        var listsMarkedUsed = Stopwatch.StartNew();

        // Tell totalt antall rader og lagre på jobben med én gang
        var totalRows = await query.CountAsync(cancellationToken);
        await _context.Set<CsvExportJob>()
            .Where(j => j.Id == job.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.TotalRows, totalRows),
                cancellationToken);

        var fileSlug = SanitizeBlobName(job.Name);
        var csvBlobPath = $"exports/{job.Id}-{fileSlug}.csv";
        var excelBlobPath = $"exports/{job.Id}-{fileSlug}.xlsx";

        // Kolonne-visningsnavn (brukes av både CSV og Excel).
        // Excel-arket bruker overskriftene som nøkler, så de må være unike.
        var columnMap = _columnRegistry.GetAllColumns().ToDictionary(c => c.Name, c => c.DisplayName);
        var displayNames = MakeUniqueHeaders(columns.Select(c => columnMap.GetValueOrDefault(c, c)));

        // Excel bygges på lokal disk og lastes opp når den er ferdig. En xlsx er et
        // zip-arkiv, og zip-skriveren trenger en strøm den kan spole i — det har vi
        // ikke mot blob storage. Workers-containeren trenger derfor romslig flyktig
        // lagring, se CONTAINERS.md.
        var tempExcelPath = Path.Combine(
            Path.GetTempPath(), $"artskart-eksport-{job.Id}-{Guid.NewGuid():N}.xlsx");

        var totalProcessed = 0;
        var cancelledByUser = false;
        long csvByteCount;

        try
        {
            await using (var csvBlobStream = await _blobStorage.OpenWriteAsync(csvBlobPath, cancellationToken))
            {
                // CountingStream holder styr på filstørrelsen — vi har ingen
                // MemoryStream å lese Length fra når CSV-en streames.
                var countingStream = new CountingStream(csvBlobStream);
                var writer = new StreamWriter(
                    countingStream, new UTF8Encoding(true), bufferSize: 8192, leaveOpen: true);

                // CSV: header
                await _csvWriter.WriteHeaderAsync(writer, displayNames);

                // Ett gjennomløp av databasen mater begge formatene: MiniExcel trekker
                // rader herfra, og hver rad skriver sin egen CSV-linje på veien ut.
                async IAsyncEnumerable<IDictionary<string, object?>> StreamRowsAsync(
                    [EnumeratorCancellation] CancellationToken ct)
                {
                    var batchSize = _options.Worker.BatchSize;
                    var delayMs = _options.Worker.InterBatchDelayMs;
                    var lastId = 0;

                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();

                        // Sjekk om jobben er kansellert av brukeren
                        var currentStatus = await _context.Set<CsvExportJob>()
                            .Where(j => j.Id == job.Id)
                            .Select(j => j.Status)
                            .FirstAsync(ct);

                        if (currentStatus == CsvExportStatus.Cancelled)
                        {
                            cancelledByUser = true;
                            yield break;
                        }

                        if (listsMarkedUsed.Elapsed >= ListKeepAliveInterval)
                        {
                            await LocationListStore.MarkUsedAsync(_context, storedListIds, ct);
                            listsMarkedUsed.Restart();
                        }

                        // Hent neste batch med keyset-paginering
                        var batch = await query
                            .Where(o => o.Id > lastId)
                            .OrderBy(o => o.Id)
                            .Take(batchSize)
                            .ToListAsync(ct);

                        if (batch.Count == 0)
                            yield break;

                        context.Batch = await LoadBatchAsync(batch, requirements, ct);

                        foreach (var observation in batch)
                        {
                            var values = columns
                                .Select(c => ExportColumnRegistry.GetValue(observation, c, context))
                                .ToList();

                            // CSV skrives først, med de fulle verdiene. Excel-raden
                            // bygges etterpå og kan avvike der en celle er for lang.
                            await _csvWriter.WriteRowAsync(writer, values);

                            var row = new Dictionary<string, object?>(displayNames.Count);
                            for (var col = 0; col < displayNames.Count; col++)
                            {
                                row[displayNames[col]] = FormatExcelValue(values[col]);
                            }

                            ApplyExcelCellLimits(row, columns, displayNames, values, context, observation);

                            yield return row;
                        }

                        totalProcessed += batch.Count;
                        lastId = batch[^1].Id;

                        await _context.Set<CsvExportJob>()
                            .Where(j => j.Id == job.Id)
                            .ExecuteUpdateAsync(s => s
                                .SetProperty(j => j.RowsProcessed, totalProcessed),
                                ct);

                        if (delayMs > 0)
                            await Task.Delay(delayMs, ct);
                    }
                }

                await MiniExcel.SaveAsAsync(
                    tempExcelPath,
                    StreamRowsAsync(cancellationToken),
                    printHeader: true,
                    sheetName: "Observasjoner",
                    cancellationToken: cancellationToken);

                // Writeren må tømmes før blob-strømmen committes ved dispose
                await writer.DisposeAsync();
                csvByteCount = countingStream.BytesWritten;
            }

            if (cancelledByUser)
            {
                _logger.LogInformation("Eksportjobb {JobId} ble kansellert", job.Id);
                await DeleteBlobQuietlyAsync(csvBlobPath);
                return;
            }

            // Last opp Excel fra temp-filen
            string? savedExcelPath = null;
            try
            {
                await using var excelFile = File.OpenRead(tempExcelPath);
                await _blobStorage.UploadAsync(excelBlobPath, excelFile, cancellationToken);
                savedExcelPath = excelBlobPath;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Kunne ikke laste opp Excel for jobb {JobId}, CSV er tilgjengelig", job.Id);
            }

            // Oppdater jobben som ferdig
            var now = DateTime.UtcNow;
            var expiresAt = now.AddDays(_options.Worker.ExpiresAtDays);
            await _context.Set<CsvExportJob>()
                .Where(j => j.Id == job.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.RowsProcessed, totalProcessed)
                    .SetProperty(j => j.TotalRows, totalProcessed)
                    .SetProperty(j => j.BlobPath, csvBlobPath)
                    .SetProperty(j => j.ExcelBlobPath, savedExcelPath)
                    .SetProperty(j => j.FileSize, csvByteCount)
                    .SetProperty(j => j.Status, CsvExportStatus.Complete)
                    .SetProperty(j => j.CompletedAt, now)
                    .SetProperty(j => j.ExpiresAt, expiresAt),
                    CancellationToken.None);

            _logger.LogInformation("Eksportjobb {JobId} fullført. {Rows} rader eksportert", job.Id, totalProcessed);
        }
        catch
        {
            // CSV-en streames, så en avbrutt eksport etterlater en halvskrevet blob.
            // Den må bort, ellers kan brukeren laste ned en ufullstendig fil.
            await DeleteBlobQuietlyAsync(csvBlobPath);
            throw;
        }
        finally
        {
            DeleteTempFileQuietly(tempExcelPath);
        }
    }

    private async Task DeleteBlobQuietlyAsync(string blobPath)
    {
        try
        {
            await _blobStorage.DeleteBlobAsync(blobPath, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Kunne ikke slette ufullstendig blob {BlobPath}", blobPath);
        }
    }

    private void DeleteTempFileQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Kunne ikke slette midlertidig Excel-fil {Path}", path);
        }
    }

    /// <summary>
    /// Radene sendes til Excel som oppslag på kolonneoverskrift, så to kolonner kan
    /// ikke dele visningsnavn. Duplikater nummereres.
    /// </summary>
    private static List<string> MakeUniqueHeaders(IEnumerable<string> names)
    {
        var seen = new Dictionary<string, int>();
        var result = new List<string>();

        foreach (var name in names)
        {
            if (seen.TryGetValue(name, out var count))
            {
                seen[name] = ++count;
                result.Add($"{name} ({count})");
            }
            else
            {
                seen[name] = 1;
                result.Add(name);
            }
        }

        return result;
    }

    // Før 1. mars 1900 viser Excel datoer feil eller ikke i det hele tatt, og ToOADate kaster for år under 100.
    private static readonly DateTime EarliestExcelDate = new(1900, 3, 1);

    /// <summary>
    /// MiniExcel skriver primitive typer med riktig celletype (tall som tall, datoer
    /// som datoer). Alt annet sendes som tekst.
    /// </summary>
    private static object? FormatExcelValue(object? value)
    {
        return value switch
        {
            null => null,
            DateTime date when date < EarliestExcelDate =>
                date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            string or int or long or double or float or decimal or bool or DateTime => value,
            _ => value.ToString()
        };
    }

    // Godt innenfor de to timene ryddingen lar en ubrukt liste ligge.
    private static readonly TimeSpan ListKeepAliveInterval = TimeSpan.FromMinutes(10);

    private async Task<IQueryable<Observation>> BuildQueryAsync(
        ObservationSearchFilterDto? filter, bool includeDetail, ICollection<int> storedListIds, CancellationToken cancellationToken)
    {
        var query = _context.Set<Observation>().AsNoTracking();

        if (includeDetail)
        {
            query = query.Include(o => o.ObservationDetail);
        }

        if (filter != null)
        {
            query = await ObservationQueryBuilder.ApplyFiltersAsync(
                _context, _taxonHierarchy, _cadastralUnits, _customAreas, query, filter, storedListIds, cancellationToken);
        }

        return query;
    }

    /// <summary>
    /// Laster oppslagstabellene én gang per jobb — bare de kolonnene faktisk ber om.
    ///
    /// Taxon er den store: 180 087 rader. Alternativet er en join per batch, altså
    /// rundt 12 200 joiner for en full eksport, så én innlasting er klart billigere.
    /// Projeksjonen tar bare de fem feltene eksporten bruker; hele entiteten ville
    /// dratt med seg hierarkistrengene og seks tellekolonner per rad.
    ///
    /// SLETTEDE RADER TAS MED, I MOTSETNING TIL ELLERS I LØSNINGEN
    /// Oppslagene er rene ID-til-navn-tabeller, og en observasjon som peker på et
    /// soft-deleted takson eller en nedlagt organisasjon peker fortsatt på DET
    /// navnet. Et tomt felt ville skjult opplysningen i stedet for å gjengi den.
    /// Unntaket er populærnavn: der kan flere rader peke på samme takson, og et
    /// slettet navn skal ikke kunne vinne oppslaget.
    /// </summary>
    private async Task<ExportLookups> BuildLookupsAsync(
        ExportDataRequirements requirements, CancellationToken cancellationToken)
    {
        var organizations = new Dictionary<int, ExportOrganization>();
        if (requirements.Organization)
        {
            organizations = await _context.Set<Organization>()
                .AsNoTracking()
                .Select(o => new { o.Id, o.Name, o.Code, o.ExternalId })
                .ToDictionaryAsync(
                    o => o.Id,
                    o => new ExportOrganization(o.Name, o.Code, o.ExternalId),
                    cancellationToken);
        }

        var taxa = new Dictionary<int, ExportTaxon>();
        if (requirements.Taxon)
        {
            taxa = await _context.Set<Taxon>()
                .AsNoTracking()
                .Select(t => new
                {
                    t.Id,
                    t.ExternalTaxonId,
                    t.ValidScientificNameId,
                    t.ValidScientificName,
                    t.ValidScientificNameAuthorship,
                    t.TaxonRankId,
                    t.ParentTaxonId
                })
                .ToDictionaryAsync(
                    t => t.Id,
                    t => ExportTaxon.Create(
                        t.Id,
                        t.ExternalTaxonId,
                        t.ValidScientificNameId,
                        t.ValidScientificName,
                        t.ValidScientificNameAuthorship,
                        t.TaxonRankId,
                        t.ParentTaxonId),
                    cancellationToken);
        }

        var taxonGroups = new Dictionary<int, string>();
        if (requirements.TaxonGroup)
        {
            taxonGroups = await _context.Set<TaxonGroup>()
                .AsNoTracking()
                .ToDictionaryAsync(g => g.Id, g => g.Name, cancellationToken);
        }

        var categoryCodes = new Dictionary<int, string>();
        var categoryNames = new Dictionary<int, string>();
        if (requirements.Category)
        {
            var categories = await _context.Set<Category>()
                .AsNoTracking()
                .Select(c => new { c.Id, c.Code, c.Name })
                .ToListAsync(cancellationToken);

            categoryCodes = categories.ToDictionary(c => c.Id, c => c.Code);
            categoryNames = categories.ToDictionary(c => c.Id, c => c.Name);
        }

        var basisOfRecords = new Dictionary<int, string>();
        if (requirements.BasisOfRecord)
        {
            basisOfRecords = await _context.Set<BasisOfRecord>()
                .AsNoTracking()
                .ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        }

        var behaviors = new Dictionary<int, string>();
        if (requirements.Behavior)
        {
            behaviors = await _context.Set<Behavior>()
                .AsNoTracking()
                .ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        }

        var popularNames = new Dictionary<int, string>();
        if (requirements.PopularName)
        {
            // Preferred vinner, og blant like vinner den som sist ble lagt inn
            // (høyeste Id). 153 taksa har mer enn ett Preferred-navn på bokmål, så
            // uten en bestemt vinner ville eksporten variert mellom kjøringer.
            //
            // Rekkefølgen her gjør jobben: Preferred usortert sist, så Id stigende,
            // og hver rad overskriver den forrige for samme takson. Siste skriving
            // er dermed den foretrukne med høyeste Id.
            var rows = await _context.Set<TaxonPopularName>()
                .AsNoTracking()
                .Where(p => p.TaxonId != null
                            && p.Language == ExportColumnRegistry.PopularNameLanguage
                            && !p.IsDeleted)
                .OrderBy(p => p.Preferred)
                .ThenBy(p => p.Id)
                .Select(p => new { TaxonId = p.TaxonId!.Value, p.Name })
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                popularNames[row.TaxonId] = row.Name;
            }
        }

        return new ExportLookups
        {
            Organizations = organizations,
            Taxa = taxa,
            TaxonGroupNames = taxonGroups,
            CategoryCodes = categoryCodes,
            CategoryNames = categoryNames,
            BasisOfRecordNames = basisOfRecords,
            BehaviorNames = behaviors,
            PopularNames = popularNames,
            Ancestors = requirements.Ancestors ? new TaxonAncestorNames(taxa) : null,
            WebAppBaseUrl = _options.WebAppBaseUrl
        };
    }

    /// <summary>
    /// Henter kommune, fylke, verneområde og geometri for lokalitetene i én batch.
    ///
    /// PER BATCH OG IKKE PER RAD. Områdene ligger på LocationAreas, og et oppslag
    /// per observasjon ville blitt ett rundtur per rad. Her er det to spørringer
    /// per batch, uansett batchstørrelse — samme grep som oppsummeringen
    /// i SearchRepository bruker.
    ///
    /// Observasjoner uten lokalitet finnes: 722 048 av 61 052 216 har LocationId
    /// NULL. De får tomme celler, ikke en feil.
    /// </summary>
    private async Task<ExportBatch> LoadBatchAsync(
        List<Observation> batch, ExportDataRequirements requirements, CancellationToken cancellationToken)
    {
        if (!requirements.LocationAreas && !requirements.Geometry)
        {
            return ExportBatch.Empty;
        }

        var locationIds = batch
            .Where(o => o.LocationId.HasValue)
            .Select(o => o.LocationId!.Value)
            .Distinct()
            .ToArray();

        if (locationIds.Length == 0)
        {
            return ExportBatch.Empty;
        }

        var municipalities = new Dictionary<int, List<string>>();
        var counties = new Dictionary<int, List<string>>();
        var restrictedAreas = new Dictionary<int, List<string>>();

        if (requirements.LocationAreas)
        {
            var rows = await _context.Set<Location>()
                .AsNoTracking()
                .Where(l => locationIds.Contains(l.Id))
                .SelectMany(l => l.Areas
                    .Where(a => a.IsCurrent
                                && (a.AreaTypeId == (int)AreaType.Municipality
                                    || a.AreaTypeId == (int)AreaType.County
                                    || a.AreaTypeId == (int)AreaType.RestrictedArea))
                    .Select(a => new AreaRow(l.Id, a.Id, a.Name, a.AreaTypeId)))
                .ToListAsync(cancellationToken);

            // DistinctBy på AreaId: et område kan ha flere versjoner, og IsCurrent
            // alene har vist seg å slippe gjennom duplikater — samme grep som
            // oppsummeringen i SearchRepository gjør.
            foreach (var group in rows.GroupBy(r => r.LocationId))
            {
                var distinct = group.DistinctBy(r => r.AreaId).ToList();

                municipalities[group.Key] = Names(distinct, AreaType.Municipality);
                counties[group.Key] = Names(distinct, AreaType.County);
                restrictedAreas[group.Key] = Names(distinct, AreaType.RestrictedArea);
            }
        }

        var geometries = new Dictionary<int, Geometry?>();
        if (requirements.Geometry)
        {
            var rows = await _context.Set<Location>()
                .AsNoTracking()
                .Where(l => locationIds.Contains(l.Id) && l.Geometry != null)
                .Select(l => new { l.Id, l.Geometry })
                .ToListAsync(cancellationToken);

            geometries = rows.ToDictionary(r => r.Id, r => r.Geometry);
        }

        var locations = new Dictionary<int, ExportLocationData>(locationIds.Length);
        foreach (var locationId in locationIds)
        {
            locations[locationId] = ExportLocationData.Create(
                Join(municipalities.GetValueOrDefault(locationId)),
                Join(counties.GetValueOrDefault(locationId)),
                Join(restrictedAreas.GetValueOrDefault(locationId)),
                geometries.GetValueOrDefault(locationId));
        }

        return new ExportBatch { Locations = locations };

        static List<string> Names(IEnumerable<AreaRow> rows, AreaType areaType) => rows
            .Where(r => r.AreaTypeId == (int)areaType)
            .Select(r => r.Name)
            .OrderBy(n => n, StringComparer.CurrentCulture)
            .ToList();

        static string? Join(List<string>? names) =>
            names is { Count: > 0 } ? string.Join(", ", names) : null;
    }

    private sealed record AreaRow(int LocationId, int AreaId, string Name, int AreaTypeId);

    /// <summary>
    /// Retter opp cellene som er for lange for Excel. CSV-en er alt skrevet med de
    /// fulle verdiene, så dette gjelder kun xlsx-utgaven av raden.
    /// </summary>
    private static void ApplyExcelCellLimits(
        Dictionary<string, object?> row,
        List<string> columns,
        List<string> displayNames,
        List<object?> values,
        ExportRowContext context,
        Observation observation)
    {
        for (var col = 0; col < columns.Count; col++)
        {
            if (values[col] is not string text || text.Length <= ExportColumnRegistry.ExcelMaxCellLength)
            {
                continue;
            }

            if (columns[col] == ExportColumnRegistry.GeometryColumn)
            {
                var location = observation.LocationId is { } locationId
                    ? context.Batch.Locations.GetValueOrDefault(locationId)
                    : null;

                row[displayNames[col]] = location?.ExcelGeometryWkt ?? "";

                var noteIndex = columns.IndexOf(ExportColumnRegistry.GeometryNoteColumn);
                if (noteIndex >= 0)
                {
                    row[displayNames[noteIndex]] = location?.ExcelGeometryNote;
                }
            }
            else
            {
                row[displayNames[col]] = ExcelCellFitter.Truncate(text);
            }
        }
    }

    private static string SanitizeBlobName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "eksport";

        // Behold kun bokstaver, sifre, bindestrek og understrek
        var sanitized = new string(name
            .Replace(' ', '-')
            .Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_')
            .ToArray());

        return string.IsNullOrEmpty(sanitized) ? "eksport" : sanitized;
    }

    private async Task EnsureBlobStorageConnectionAsync(CancellationToken cancellationToken)
    {
        const int maxAttempts = 3;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(1));
                await _blobStorage.CheckConnectionAsync(timeoutCts.Token);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Blob storage tilkoblingsforsøk {Attempt}/{MaxAttempts} feilet", attempt, maxAttempts);

                if (attempt == maxAttempts)
                    throw new InvalidOperationException(
                        $"Kunne ikke koble til blob storage etter {maxAttempts} forsøk. Eksportjobben avbrytes.", ex);

                await Task.Delay(1000, cancellationToken);
            }
        }
    }
}
