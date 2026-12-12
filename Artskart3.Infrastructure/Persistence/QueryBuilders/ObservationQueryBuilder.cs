using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using AreaType = Artskart3.Core.Domain.Enums.AreaType;

namespace Artskart3.Infrastructure.Persistence.QueryBuilders;

/// <summary>
/// Bygger opp IQueryable-filtre for observasjoner basert på ObservationSearchFilterDto.
/// Delt mellom søk-endepunktet og CSV-eksporten.
/// </summary>
public static class ObservationQueryBuilder
{
    /// <summary>
    /// Filteret på skjulte funn. Predikatet er en konstant, ikke en parameter, fordi den
    /// filtrerte indeksen bare kan brukes når optimizeren ser verdien.
    /// </summary>
    public static IQueryable<Observation> ApplyHiddenFilter(
        IQueryable<Observation> query, HiddenObservationFilter filter) =>
        filter.RequiredHiddenValue() switch
        {
            true => query.Where(o => o.HiddenByAnnotation),
            false => query.Where(o => !o.HiddenByAnnotation),
            null => query,
        };

    /// <summary>Samme filter på indekstabellen.</summary>
    public static IQueryable<ObservationEntityIndex> ApplyHiddenFilter(
        IQueryable<ObservationEntityIndex> query, HiddenObservationFilter filter) =>
        filter.RequiredHiddenValue() switch
        {
            true => query.Where(idx => idx.HiddenByAnnotation),
            false => query.Where(idx => !idx.HiddenByAnnotation),
            null => query,
        };

    public static IQueryable<Observation> ApplyDatasetFilter(
        IQueryable<Observation> query, IObservationFilter filter)
    {
        if (filter.DatasetOrgIds is not { Length: > 0 } datasetOrgIds)
            return query;

        return filter.ExcludeDatasets
            ? query.Where(o => !o.DatasetOrgId.HasValue || !datasetOrgIds.Contains(o.DatasetOrgId.Value))
            : query.Where(o => o.DatasetOrgId.HasValue && datasetOrgIds.Contains(o.DatasetOrgId.Value));
    }

    /// <summary>Samme filter på indekstabellen.</summary>
    public static IQueryable<ObservationEntityIndex> ApplyDatasetFilter(
        IQueryable<ObservationEntityIndex> query, IObservationFilter filter)
    {
        if (filter.DatasetOrgIds is not { Length: > 0 } datasetOrgIds)
            return query;

        return filter.ExcludeDatasets
            ? query.Where(idx => !idx.DatasetOrgId.HasValue || !datasetOrgIds.Contains(idx.DatasetOrgId.Value))
            : query.Where(idx => idx.DatasetOrgId.HasValue && datasetOrgIds.Contains(idx.DatasetOrgId.Value));
    }

    /// <summary>
    /// Asynkron fordi matrikkelenhetene og det egendefinerte området i filteret slås
    /// opp til lokasjoner før spørringen bygges. Det egendefinerte området deles som i
    /// søket, se <see cref="CustomAreaFilters"/>.
    /// </summary>
    public static Task<IQueryable<Observation>> ApplyFiltersAsync(
        IArtsKartDbContext context,
        ITaxonHierarchyService taxonHierarchy,
        ICadastralUnitService cadastralUnits,
        ICustomAreaService customAreas,
        IQueryable<Observation> query,
        ObservationSearchFilterDto filter,
        CancellationToken cancellationToken) =>
        ApplyFiltersAsync(context, taxonHierarchy, cadastralUnits, customAreas, query, filter, storedListIds: null, cancellationToken);

    /// <summary>
    /// Som over, og legger ID-ene til de lagrede lokasjonslistene spørringen leser i
    /// <paramref name="storedListIds"/>. En spørring som kjøres lenger enn listene lever,
    /// som eksporten, må merke dem som brukt, se <see cref="LocationListStore.MarkUsedAsync"/>.
    /// </summary>
    public static async Task<IQueryable<Observation>> ApplyFiltersAsync(
        IArtsKartDbContext context,
        ITaxonHierarchyService taxonHierarchy,
        ICadastralUnitService cadastralUnits,
        ICustomAreaService customAreas,
        IQueryable<Observation> query,
        ObservationSearchFilterDto filter,
        ICollection<int>? storedListIds,
        CancellationToken cancellationToken)
    {
        filter = await CustomAreaFilters.SplitAsync(filter, customAreas, cancellationToken);
        var locations = await LocationSelection.ResolveAsync(filter, cadastralUnits, customAreas, cancellationToken);
        var customAreaLocationIds = await CustomAreaFilters.ResolveLocationIdsAsync(filter, customAreas, cancellationToken);
        if (storedListIds != null)
        {
            foreach (var list in new[] { locations?.CadastralLocationIds, customAreaLocationIds })
            {
                if (list != null && LocationListStore.StoredListId(list) is { } listId) storedListIds.Add(listId);
            }
        }

        if (filter.CategoryIds is { Length: > 0 })
        {
            var alienSpeciesCategories = await AlienSpeciesCategoryLookup.LoadAsync(context, cancellationToken);
            query = ApplyCategoryFilter(context, query, filter.CategoryIds, alienSpeciesCategories.ContainsKey);
        }

        query = ApplyDirectFilters(query, filter);
        query = ApplyTaxonFilter(context, taxonHierarchy, query, filter);
        query = ApplyIdentifierFilters(context, query, filter);
        query = ApplyAreaFilters(context, query, filter, locations);
        query = WhereInCustomArea(context, query, customAreaLocationIds);
        query = ApplyRangeFilters(query, filter);

        return query;
    }

    /// <summary>
    /// Bare observasjonene på lokasjonene i det egendefinerte området. AND-es med resten
    /// av filteret. Null betyr at filteret ikke har noe egendefinert område.
    /// </summary>
    public static IQueryable<Observation> WhereInCustomArea(
        IArtsKartDbContext context, IQueryable<Observation> query, int[]? customAreaLocationIds) =>
        customAreaLocationIds == null ? query : LocationListStore.WhereAtLocations(context, query, customAreaLocationIds);

    private static IQueryable<Observation> ApplyTaxonFilter(
        IArtsKartDbContext context,
        ITaxonHierarchyService taxonHierarchy,
        IQueryable<Observation> query,
        ObservationSearchFilterDto filter)
    {
        if (filter.TaxonIds?.Any() != true)
            return query;

        if (!filter.IncludeDescendantTaxa)
        {
            var taxonIds = filter.TaxonIds;
            return query.Where(o => taxonIds.Contains(o.TaxonId));
        }

        // Samme normalisering som i SearchRepository: eksporten må filtrere identisk
        // med søket. Etterkommere som allerede er dekket av et annet valgt takson
        // fjernes — deres UNION-gren ville bare gjentatt rader grenen over ga.
        IQueryable<int>? combinedQuery = null;
        foreach (var taxonId in taxonHierarchy.RemoveRedundantDescendants(filter.TaxonIds)!)
        {
            var subquery = GetObservationIdsByTaxonHierarchy(context, taxonHierarchy, taxonId);
            combinedQuery = combinedQuery == null ? subquery : combinedQuery.Union(subquery);
        }

        return query.Where(o => combinedQuery!.Contains(o.Id));
    }

    public static IQueryable<int> GetObservationIdsByTaxonHierarchy(
        IArtsKartDbContext context,
        ITaxonHierarchyService taxonHierarchy,
        int taxonId)
    {
        var rankId = taxonHierarchy.GetTaxonRankId(taxonId);
        var h = context.Set<ObservationTaxonHierarchy>();

        return rankId switch
        {
            1  => h.Where(x => x.KingdomTaxonId == taxonId).Select(x => x.ObservationId),
            2  => h.Where(x => x.SubkingdomTaxonId == taxonId).Select(x => x.ObservationId),
            3  => h.Where(x => x.PhylumTaxonId == taxonId).Select(x => x.ObservationId),
            4  => h.Where(x => x.SubphylumTaxonId == taxonId).Select(x => x.ObservationId),
            5  => h.Where(x => x.SuperclassTaxonId == taxonId).Select(x => x.ObservationId),
            6  => h.Where(x => x.ClassTaxonId == taxonId).Select(x => x.ObservationId),
            7  => h.Where(x => x.SubclassTaxonId == taxonId).Select(x => x.ObservationId),
            8  => h.Where(x => x.InfraclassTaxonId == taxonId).Select(x => x.ObservationId),
            9  => h.Where(x => x.CohortTaxonId == taxonId).Select(x => x.ObservationId),
            10 => h.Where(x => x.SuperorderTaxonId == taxonId).Select(x => x.ObservationId),
            11 => h.Where(x => x.OrderTaxonId == taxonId).Select(x => x.ObservationId),
            12 => h.Where(x => x.SuborderTaxonId == taxonId).Select(x => x.ObservationId),
            13 => h.Where(x => x.InfraorderTaxonId == taxonId).Select(x => x.ObservationId),
            14 => h.Where(x => x.SuperfamilyTaxonId == taxonId).Select(x => x.ObservationId),
            15 => h.Where(x => x.FamilyTaxonId == taxonId).Select(x => x.ObservationId),
            16 => h.Where(x => x.SubfamilyTaxonId == taxonId).Select(x => x.ObservationId),
            17 => h.Where(x => x.TribeTaxonId == taxonId).Select(x => x.ObservationId),
            18 => h.Where(x => x.SubtribeTaxonId == taxonId).Select(x => x.ObservationId),
            19 => h.Where(x => x.GenusTaxonId == taxonId).Select(x => x.ObservationId),
            20 => h.Where(x => x.SubgenusTaxonId == taxonId).Select(x => x.ObservationId),
            21 => h.Where(x => x.SectionTaxonId == taxonId).Select(x => x.ObservationId),
            22 => h.Where(x => x.SpeciesTaxonId == taxonId).Select(x => x.ObservationId),
            23 => h.Where(x => x.SubspeciesTaxonId == taxonId).Select(x => x.ObservationId),
            24 => h.Where(x => x.VarietyTaxonId == taxonId).Select(x => x.ObservationId),
            25 => h.Where(x => x.FormTaxonId == taxonId).Select(x => x.ObservationId),
            26 => h.Where(x => x.NotSetTaxonId == taxonId).Select(x => x.ObservationId),
            _  => h.Where(x => x.ObservationId == -1).Select(x => x.ObservationId) // ukjent rang, tomt resultat
        };
    }

    private static IQueryable<Observation> ApplyIdentifierFilters(
        IArtsKartDbContext context,
        IQueryable<Observation> query,
        ObservationSearchFilterDto filter)
    {
        query = ApplyDatasetFilter(query, filter);

        if (filter.ProjectOrgIds?.Any() == true)
        {
            var projectOrgIds = filter.ProjectOrgIds;
            query = query.Where(o => context.Set<ObservationProject>()
                .Any(d => d.ObservationId == o.Id && projectOrgIds.Contains(d.ProjectOrgId)));
        }

        if (filter.ObservationIds?.Any() == true)
        {
            var observationIds = filter.ObservationIds;
            query = query.Where(o => observationIds.Contains(o.Id));
        }

        return query;
    }

    /// <summary>
    /// Rødlistekategorier leses fra Observation.CategoryId, fremmedartskategorier fra
    /// den materialiserte kolonnen i indekstabellen. En gammel fremmedartskategori i
    /// Observation.CategoryId teller ikke.
    /// </summary>
    internal static IQueryable<Observation> ApplyCategoryFilter(
        IArtsKartDbContext context,
        IQueryable<Observation> query,
        int[]? categoryIds,
        Func<int, bool> isAlienSpeciesCategory)
    {
        if (categoryIds is not { Length: > 0 })
            return query;

        var alienSpeciesCategoryIds = categoryIds.Where(isAlienSpeciesCategory).Distinct().ToArray();
        var observationCategoryIds = categoryIds.Except(alienSpeciesCategoryIds).ToArray();
        if (alienSpeciesCategoryIds.Length == 0)
            return query.Where(o => o.CategoryId.HasValue && observationCategoryIds.Contains(o.CategoryId.Value));

        // Taksonfilteret endrer ikke svaret, siden indekstabellen bare har kategorien når
        // taksonet har en gjeldende vurdering. Men det er søkbart på Observation, så
        // optimizeren slipper å slå opp hver observasjon i indekstabellen.
        var alienSpeciesTaxonIds = context.Set<TaxonAssessment>()
            .Where(a => !a.IsDeleted && a.IsEffective && alienSpeciesCategoryIds.Contains(a.CategoryId))
            .Select(a => a.TaxonId);
        if (observationCategoryIds.Length == 0)
            query = query.Where(o => alienSpeciesTaxonIds.Contains(o.TaxonId));

        return WithAlienSpeciesCategory(context, query)
            .Where(row =>
                (row.Observation.CategoryId.HasValue && observationCategoryIds.Contains(row.Observation.CategoryId.Value)) ||
                (alienSpeciesTaxonIds.Contains(row.Observation.TaxonId) &&
                 row.CategoryId > 0 && alienSpeciesCategoryIds.Contains(row.CategoryId.Value)))
            .Select(row => row.Observation);
    }

    internal sealed class ObservationWithAlienSpeciesCategory
    {
        public required Observation Observation { get; init; }
        public int? CategoryId { get; init; }
    }

    internal static IQueryable<ObservationWithAlienSpeciesCategory> WithAlienSpeciesCategory(
        IArtsKartDbContext context, IQueryable<Observation> observations)
    {
        var index = context.Set<ObservationEntityIndex>();
        var assessments = context.Set<TaxonAssessment>()
            .Where(a => a.IsEffective && !a.IsDeleted && a.CategoryType.Name == "Fremmedart");

        return from observation in observations
               let indexed = index.Where(i => i.ObservationId == observation.Id)
                   .Max(i => (int?)(i.AlienSpeciesCategoryId ?? 0))
               let svalbard = observation.Location != null && observation.Location.Areas.Any(a =>
                   a.IsCurrent && !a.IsDeleted &&
                   (a.AreaTypeId == (int)AreaType.SvalbardBjørnøyaAndJanMayen ||
                    (a.AreaTypeId == (int)AreaType.County && a.Fid == "21")))
               select new ObservationWithAlienSpeciesCategory
               {
                   Observation = observation,
                   CategoryId = indexed ?? assessments
                       .Where(a => a.TaxonId == observation.TaxonId && (a.Area == "N" || (svalbard && a.Area == "S")))
                       .OrderByDescending(a => a.Area)
                       .Select(a => (int?)a.CategoryId)
                       .FirstOrDefault()
               };
    }

    private static IQueryable<Observation> ApplyDirectFilters(
        IQueryable<Observation> query,
        ObservationSearchFilterDto filter)
    {
        if (filter.TaxonGroupIds?.Any() == true)
            query = query.Where(o => filter.TaxonGroupIds.Contains(o.TaxonGroupId));

        // Atferd — denormalisert kolonne. Verdiene filtreres til tinyint-området
        // FØR castet: C# caster unchecked, så (byte)257 ville blitt 1.
        if (filter.BehaviorIds?.Any() == true)
        {
            var behaviorIds = filter.BehaviorIds
                .Where(id => id is >= byte.MinValue and <= byte.MaxValue)
                .Select(id => (byte)id)
                .ToList();

            query = behaviorIds.Count == 0
                ? query.Where(o => false)
                : query.Where(o => o.BehaviorId.HasValue && behaviorIds.Contains(o.BehaviorId.Value));
        }

        if (filter.BasisOfRecordIds?.Any() == true)
            query = query.Where(o => filter.BasisOfRecordIds.Contains(o.BasisOfRecordId));

        // Registreringsstatus er nå en denormalisert kolonne, ikke utledet av
        // tagger. Verdiene er uendret og speiler SearchRepository én-til-én:
        //   1 = funnet, 2 = ikke registrert (Absent), 3 = ikke gjenfunnet
        // Kolonnen fylles av samme CASE som ObservationEntityIndex bruker.
        //
        // At 1 tidligere var et NEGATIVT vilkår er nettopp poenget med kolonnen:
        // manglet filteret i eksporten, fikk man med de radene brukeren hadde
        // filtrert bort. Nå er alle tre likestilte likhetspredikater.
        if (filter.RegistrationStatusId.HasValue)
        {
            var registrationStatusId = (byte)filter.RegistrationStatusId.Value;
            query = query.Where(o => o.RegistrationStatusId == registrationStatusId);
        }

        if (filter.WithImages.HasValue)
        {
            var withImages = filter.WithImages.Value;
            query = query.Where(o => o.HasMediaFiles == withImages);
        }

        // Annotering og sensitivitet — denormaliserte kolonner i stedet for
        // Tags.Any(). Den SELEKTIVE halvdelen var den trege: listevisningen
        // sorterer på dato og tar TOP 10, så semi-joinen måtte probe
        // ObservationTags for hver rad nedover datoindeksen til ti treff hadde
        // samlet seg — 1,5 millioner rader for annotering, 6,3 for sensitivitet.
        // De filtrerte indeksene i AddObservationAnnotationAndSensitiveColumns
        // betjener kolonnene; negasjonen går som før på datoindeksen.
        if (filter.ChangedByAnnotation.HasValue)
        {
            var changedByAnnotation = filter.ChangedByAnnotation.Value;
            query = query.Where(o => o.ChangedByAnnotation == changedByAnnotation);
        }

        query = ApplyHiddenFilter(query, filter.HiddenObservations);

        if (filter.Sensitive.HasValue)
        {
            var sensitive = filter.Sensitive.Value;
            query = query.Where(o => o.Sensitive == sensitive);
        }

        if (filter.UncertainIdentification.HasValue)
        {
            var uncertainIdentification = filter.UncertainIdentification.Value;
            query = query.Where(o => o.UncertainIdentification == uncertainIdentification);
        }

        if (filter.Introduced.HasValue)
        {
            var introduced = filter.Introduced.Value;
            query = query.Where(o => o.Introduced == introduced);
        }

        return query;
    }

    private static IQueryable<Observation> ApplyAreaFilters(
        IArtsKartDbContext context,
        IQueryable<Observation> query,
        ObservationSearchFilterDto filter,
        LocationSelection? locations)
    {
        // Områdefiltre (OR — observasjon i minst ett av områdene). Fylker, kommuner,
        // verneområder og havområder via ObservationEntityIndex-tabellen, matrikkelenheter
        // og historiske områder via lokasjonene som ligger innenfor dem.
        // Speiler logikken i SearchRepository slik at CSV-eksporten filtrerer identisk med søk.
        query = WhereInAreasOrLocations(context, query, SelectedAreaIndexRows(context, filter), locations);

        // Institusjonsfilteret er flyttet ut av OR-blokken over, til den
        // denormaliserte kolonnen.
        //
        // SEMANTIKK: institusjon AND-es med områdefiltrene, men flere valgte
        // institusjoner OR-es seg imellom — Contains blir IN (A, B). Velger man
        // Oslo pluss NHM og NINA, betyr det «i Oslo, og fra enten NHM eller NINA».
        // Samme regel gjelder i SearchRepository, både for observasjonssøk og
        // områdetellinger.
        //
        // MERK — DETTE ER EN OPPFØRSELSENDRING. Institusjon lå tidligere som ett
        // av leddene i den samme OR-en, så «Oslo ELLER NHM» ga treff på alt i Oslo
        // pluss alt fra NHM. Søket (SearchRepository.ApplyCommonFilters) har alltid
        // behandlet institusjon som et eget AND-vilkår, altså «i Oslo OG fra NHM».
        // Kommentaren over hevdet at eksporten speilet søket; det gjorde den ikke.
        //
        // Semantikken kunne ikke bevares uansett: institusjon ligger nå i en kolonne
        // på Observation, ikke som rader i indekstabellen, og de radene fjernes i
        // oppryddingssteget. Valget står derfor mellom AND og å beholde en
        // avvikende OR — og AND er det eksporten hele tiden var ment å gjøre.
        if (filter.OrganizationIds?.Any() == true)
        {
            var orgIds = filter.OrganizationIds;
            query = query.Where(o => o.InstitutionOrgId.HasValue && orgIds.Contains(o.InstitutionOrgId.Value));
        }

        return query;
    }

    /// <summary>
    /// Observasjoner som har en av indeksradene eller ligger på en av lokasjonene. Null
    /// betyr at den delen ikke er med i filteret, og uten noen av dem filtreres ingenting.
    ///
    /// Matrikkelenhetenes lokasjonsliste sendes som én JSON-parameter (OPENJSON) og blir
    /// en join. Som én parameter per ID, som er EF sin standard for korte lister, blir den
    /// et restfilter med hundrevis av sammenligninger per rad.
    ///
    /// Med begge delene slås observasjons-ID-ene sammen med UNION ALL, ikke OR. Med OR
    /// kan ingen av sidene drive spørringen, se SearchRepository.ApplyAreaFilterToEntityIndex.
    /// </summary>
    public static IQueryable<Observation> WhereInAreasOrLocations(
        IArtsKartDbContext context,
        IQueryable<Observation> query,
        IQueryable<ObservationEntityIndex>? areaIndexRows,
        LocationSelection? locations)
    {
        if (locations == null)
        {
            return areaIndexRows == null ? query : query.Where(o => areaIndexRows.Any(idx => idx.ObservationId == o.Id));
        }

        if (areaIndexRows == null)
        {
            return locations.Apply(context, query);
        }

        var observationIds = areaIndexRows.Select(idx => idx.ObservationId)
            .Concat(locations.Apply(context, context.Set<Observation>()).Select(o => o.Id));
        return query.Where(o => observationIds.Contains(o.Id));
    }

    /// <summary>
    /// Indeksradene for fylkene, kommunene, verneområdene og havområdene i filteret,
    /// eller null når ingen er valgt. Alle entiteter bruker int EntityId — string-Fid-er
    /// konverteres til int før spørring.
    /// </summary>
    private static IQueryable<ObservationEntityIndex>? SelectedAreaIndexRows(
        IArtsKartDbContext context,
        ObservationSearchFilterDto filter)
    {
        var hasMunicipality = filter.MunicipalityIds?.Any() == true;
        var hasCounty = filter.CountyIds?.Any() == true;
        var hasRestricted = filter.RestrictedAreaIds?.Any() == true;
        var hasOcean = filter.OceanAreaIds?.Any() == true;

        if (!hasMunicipality && !hasCounty && !hasRestricted && !hasOcean) return null;

        var municipalityIds = ConvertFidsToInt(filter.MunicipalityIds);
        var countyIds = ConvertFidsToInt(filter.CountyIds);
        var restrictedIds = ConvertRestrictedAreaFidsToInt(filter.RestrictedAreaIds);
        var oceanIds = ConvertFidsToInt(filter.OceanAreaIds);

        return context.Set<ObservationEntityIndex>().Where(idx =>
            (idx.EntityTypeId == (int)ObservationIndexEntityType.Municipality && municipalityIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.County && countyIds.Contains(idx.EntityId)) ||
            // Svalbard/Bjørnøya/Jan Mayen slås opp med fylkes-IDene, som i
            // SearchRepository. Grenen manglet her, så et fylkesvalg på
            // Svalbard ga treff på kartet og en tom CSV.
            //
            // MERK EN FORSKJELL FRA SearchRepository: der er ID-ene
            // forhåndsfiltrert til dem som faktisk finnes som
            // Svalbard-områder, slik at grenen forsvinner helt for et
            // vanlig fylke. Det er en ren ytelsesforskjell — målt 2 mot
            // 719 ms på største fylke — og RESULTATET er identisk, siden
            // en fylkes-ID uansett ikke finnes som Svalbard-område.
            //
            // Filtreringen krever IAreaHierarchyService, som denne
            // byggeren ikke har. Eksport er en bakgrunnsjobb, så den
            // kostnaden er tålt framfor å tre tjenesten gjennom to
            // ExportService-konstruktører.
            (idx.EntityTypeId == (int)ObservationIndexEntityType.SvalbardBjørnøyaAndJanMayen && countyIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.RestrictedArea && restrictedIds.Contains(idx.EntityId)) ||
            (idx.EntityTypeId == (int)ObservationIndexEntityType.OceanArea && oceanIds.Contains(idx.EntityId)));
    }

    /// <summary>
    /// Konverterer string-Fid-er til int ved å fjerne "_" (for historiske fylkes-Fid-er som "15_2017").
    /// </summary>
    private static int[] ConvertFidsToInt(string[]? fids)
    {
        if (fids == null || fids.Length == 0) return [];
        return fids
            .Select(fid => int.TryParse(fid.Replace("_", ""), out var id) ? id : (int?)null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToArray();
    }

    /// <summary>
    /// Konverterer verneområde-Fid-er til int ved å fjerne "Naturbase VV"-prefiks.
    /// </summary>
    private static int[] ConvertRestrictedAreaFidsToInt(string[]? fids)
    {
        if (fids == null || fids.Length == 0) return [];
        return fids
            .Select(fid => int.TryParse(fid.Replace("Naturbase VV", ""), out var id) ? id : (int?)null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToArray();
    }

    private static IQueryable<Observation> ApplyRangeFilters(
        IQueryable<Observation> query,
        ObservationSearchFilterDto filter)
    {
        if (filter.CoordinatePrecision?.From.HasValue == true)
            query = query.Where(o => o.CoordinatePrecisionInMeters >= filter.CoordinatePrecision.From.Value);

        if (filter.CoordinatePrecision?.To.HasValue == true)
            query = query.Where(o => o.CoordinatePrecisionInMeters <= filter.CoordinatePrecision.To.Value);

        // Samme datogrenser som søkestiene, via PeriodBounds. Formen under var
        // >= 01.01 og <= 31.12 23:59:59, og den siste er en av-med-ett-feil:
        // DateTimeCollected er datetime2(7), så en observasjon klokka 23:59:59,5
        // nyttårsaften falt utenfor et filter som eksplisitt inkluderte året — altså
        // med på kartet og i listen, men borte fra CSV-en for samme filter.
        if (filter.Period?.From.HasValue == true)
        {
            var fromDate = PeriodBounds.InclusiveLower(filter.Period.From.Value);
            query = query.Where(o => o.DateTimeCollected >= fromDate);
        }

        if (filter.Period?.To.HasValue == true)
        {
            var beforeDate = PeriodBounds.ExclusiveUpper(filter.Period.To.Value);
            query = query.Where(o => o.DateTimeCollected < beforeDate);
        }

        // MonthCollected, ikke DateTimeCollected.Value.Month, som i søkestiene.
        // Kolonnen er beregnet av databasen (datepart(month, DateTimeCollected)) og
        // kan ikke sprike fra datoen, men den har IX_Observation_MonthCollected —
        // DATEPART i predikatet er ikke sargbart og tvinger en skanning.
        //
        // Formen er ordrett den samme som listevisningens månedsgren i
        // SearchRepository, tomlisteguarden inkludert: samme filter skal gi samme
        // spørring, og en CSV som inneholder andre rader enn listen viste er den
        // verste varianten av en uenighet mellom to stier.
        if (filter.Period?.Months?.Any() == true)
        {
            var months = filter.Period.Months
                .Where(m => m is >= 1 and <= 12)
                .Distinct()
                .ToList();

            query = months.Count == 0
                ? query.Where(o => false)
                : query.Where(o => o.MonthCollected.HasValue && months.Contains(o.MonthCollected.Value));
        }

        return query;
    }
}
