using Artskart3.Core.Application.Services;
using Artskart3.Core.Domain.Entities;
using FluentAssertions;
using NetTopologySuite.Geometries;

namespace Artskart3.Tests.Unit;

/// <summary>
/// Tester kolonneregisteret: hvilke kolonner som er med som standard, hva de
/// valgte kolonnene krever at eksporten henter, og hvilken verdi hver kolonne
/// gir for en observasjon.
/// </summary>
public class ExportColumnRegistryTests
{
    private static readonly GeometryFactory GeometryFactory = new(new PrecisionModel(), 25833);

    [Fact]
    public void DefaultColumns_ErRapportsettetIBestiltRekkefolge()
    {
        // Rekkefølgen er filens kolonnerekkefølge, siden klienten sender tom
        // kolonneliste. Endres listen utilsiktet, flytter kolonnene seg i
        // eksportfilene uten at noen har bedt om det.
        string[] forventet =
        [
            "Status", "PopularName", "ScientificName", "ScientificNameId", "Author",
            "ExternalTaxonId", "Family", "Order", "Phylum", "ScientificNameRank",
            "TaxonGroup", "DateTimeCollected", "DatetimeIdentified", "DateLastModified",
            "Detail.EventTime", "Category", "BasisOfRecord", "Detail.IndividualCount",
            "Detail.Notes", "Detail.Habitat", "Detail.Sex", "Detail.CollectingMethod",
            "Behavior", "Detail.Collector", "Detail.IdentifiedBy", "Validated",
            "Detail.Locality", "Longitude", "Latitude", "East", "North",
            "Geometry", "GeometryNote", "CoordinatePrecisionInMeters",
            "Detail.MaximumElevationInMeters", "Detail.MinimumElevationInMeters",
            "Detail.VerbatimDepth", "Detail.GeoreferenceRemarks",
            "Municipality", "County", "RestrictedArea",
            "PublisherName", "PublisherId", "DatasetName", "DatasetId",
            "CollectionCode", "CatalogNumber", "Detail.OtherCatalogNumbers",
            "OccurrenceId", "InstitutionCode", "NodeId", "Detail.FieldNumber",
            "Detail.RecordNumber", "Introduced", "QualityIssue",
            "UncertainIdentification", "HasErrors", "HasMediaFiles", "Annotation",
            "Sensitive", "Detail.MeasurementMethod", "Detail.Preparations",
            "Detail.RelatedResourceId", "Detail.RelationshipOfResource",
            "Detail.DynamicProperties", "DetailsUrl", "GbifUrl", "SourceUrl"
        ];

        new ExportColumnRegistry().GetDefaultColumnNames().Should().Equal(forventet);
    }

    [Fact]
    public void AlleKolonnenavn_ErUnike()
    {
        var names = new ExportColumnRegistry().GetAllColumns().Select(c => c.Name).ToList();

        names.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void AlleKolonner_HarVisningsnavn()
    {
        new ExportColumnRegistry().GetAllColumns()
            .Should().OnlyContain(c => !string.IsNullOrWhiteSpace(c.DisplayName));
    }

    [Fact]
    public void NormalizeColumnNames_GirKanoniskeNavnOgDropperUkjente()
    {
        new ExportColumnRegistry()
            .NormalizeColumnNames(["family", "GEOMETRY", "Id", "finnesikke"])
            .Should().Equal("Family", "Geometry", "Id");
    }

    [Fact]
    public void GetRequirements_HenterIngentingNarIngenKolonneSpor()
    {
        var krav = ExportColumnRegistry.GetRequirements(["Id", "OccurrenceId", "NodeId"]);

        krav.Should().BeEquivalentTo(new ExportDataRequirements(
            Detail: false, Taxon: false, TaxonGroup: false, Category: false,
            BasisOfRecord: false, Behavior: false, Organization: false,
            PopularName: false, Ancestors: false, LocationAreas: false, Geometry: false));
    }

    [Fact]
    public void GetRequirements_StandardsettetKreverAlt()
    {
        var krav = ExportColumnRegistry.GetRequirements(
            new ExportColumnRegistry().GetDefaultColumnNames());

        krav.Should().BeEquivalentTo(new ExportDataRequirements(
            Detail: true, Taxon: true, TaxonGroup: true, Category: true,
            BasisOfRecord: true, Behavior: true, Organization: true,
            PopularName: true, Ancestors: true, LocationAreas: true, Geometry: true));
    }

    [Fact]
    public void GetRequirements_GeometriKrevesAvGeometrikolonnen()
    {
        ExportColumnRegistry.GetRequirements(["Geometry"]).Geometry.Should().BeTrue();
    }

    [Fact]
    public void GetRequirements_MerknadenAleneHenterIkkeGeometri()
    {
        // Merknaden beskriver bare forenklingen av Geometri-cellen.
        ExportColumnRegistry.GetRequirements(["GeometryNote"]).Geometry.Should().BeFalse();
    }

    [Theory]
    [InlineData("Family")]
    [InlineData("Order")]
    [InlineData("Phylum")]
    public void GetRequirements_RangkolonneneKreverTaksonoppslaget(string kolonne)
    {
        var krav = ExportColumnRegistry.GetRequirements([kolonne]);

        krav.Ancestors.Should().BeTrue();
        krav.Taxon.Should().BeTrue();
    }

    [Theory]
    [InlineData("Detail.Notes")]
    [InlineData("SourceUrl")]
    [InlineData("ProjectName")]
    [InlineData("ProjectId")]
    public void GetRequirements_DetailKrevesOgsaAvKolonnerSomIkkeHeterDetail(string kolonne)
    {
        // SourceUrl, ProjectName og ProjectId leser fra ObservationDetail. Glemmes
        // de, blir cellene tomme uten at noe feiler.
        ExportColumnRegistry.GetRequirements([kolonne]).Detail.Should().BeTrue();
    }

    [Theory]
    [InlineData(1, "Funn")]
    [InlineData(2, "Ikke funnet")]
    [InlineData(3, "Ikke gjenfunnet")]
    [InlineData(9, "")]
    public void Status_OversettesTilNorsk(byte statusId, string forventet)
    {
        var observation = Observasjon(o => o.RegistrationStatusId = statusId);

        Verdi(observation, "Status").Should().Be(forventet);
    }

    [Theory]
    [InlineData(false, false, "")]
    [InlineData(false, true, "Endret")]
    [InlineData(true, false, "Skjult")]
    [InlineData(true, true, "Skjult og endret")]
    public void Annotering_SkillerMellomSkjultOgEndret(bool skjult, bool endret, string forventet)
    {
        var observation = Observasjon(o =>
        {
            o.HiddenByAnnotation = skjult;
            o.ChangedByAnnotation = endret;
        });

        Verdi(observation, "Annotation").Should().Be(forventet);
    }

    [Fact]
    public void Annotering_BrukerIkkeHasAnnotations()
    {
        // HasAnnotations er sann også for annoteringer som ikke endret noe. En rad
        // med bare den skal ikke stå som «Endret».
        var observation = Observasjon(o => o.HasAnnotations = true);

        Verdi(observation, "Annotation").Should().Be("");
        Verdi(observation, "HasAnnotations").Should().Be("Ja");
    }

    [Theory]
    [InlineData("Validated")]
    [InlineData("Introduced")]
    [InlineData("QualityIssue")]
    [InlineData("UncertainIdentification")]
    [InlineData("HasErrors")]
    [InlineData("HasMediaFiles")]
    [InlineData("Sensitive")]
    public void Flagg_SkrivesSomJaEllerNei(string kolonne)
    {
        Verdi(Observasjon(), kolonne).Should().Be("Nei");
    }

    [Fact]
    public void Takson_HentesFraOppslaget()
    {
        var observation = Observasjon(o => o.TaxonId = 7);
        var context = Kontekst(lookups => lookups with
        {
            Taxa = new Dictionary<int, ExportTaxon>
            {
                [7] = new(ExternalTaxonId: 4321, ValidScientificNameId: 99,
                    ValidScientificName: "Parus major", Authorship: "Linnaeus, 1758",
                    TaxonRankId: 22)
            }
        });

        ExportColumnRegistry.GetValue(observation, "ScientificName", context)
            .Should().Be("Parus major");
        ExportColumnRegistry.GetValue(observation, "Author", context)
            .Should().Be("Linnaeus, 1758");
        ExportColumnRegistry.GetValue(observation, "ScientificNameId", context)
            .Should().Be(99);
        ExportColumnRegistry.GetValue(observation, "ScientificNameRank", context)
            .Should().Be("Art");

        // TaxonID er NorTaxa sin ID, ikke vår interne.
        ExportColumnRegistry.GetValue(observation, "ExternalTaxonId", context)
            .Should().Be(4321);
        ExportColumnRegistry.GetValue(observation, "TaxonId", context)
            .Should().Be(7);
    }

    [Fact]
    public void TaksonUtenEksternId_FallerTilbakePaTaxonId()
    {
        // ExternalTaxonId er 0 for alle taksa til den blir fylt.
        var taxon = ExportTaxon.Create(taxonId: 87820, externalTaxonId: 0, validScientificNameId: 131371,
            validScientificName: "Lepisma saccharinum", authorship: null, taxonRankId: 22);

        taxon.ExternalTaxonId.Should().Be(87820);
    }

    [Fact]
    public void TaksonMedEksternId_BeholderDen()
    {
        var taxon = ExportTaxon.Create(taxonId: 7, externalTaxonId: 4321, validScientificNameId: 99,
            validScientificName: "Parus major", authorship: null, taxonRankId: 22);

        taxon.ExternalTaxonId.Should().Be(4321);
    }

    [Theory]
    [InlineData("<i>Lepisma saccharinum</i>", "Lepisma saccharinum")]
    [InlineData("<i>Pediculus humanus</i> <i>capitis</i>", "Pediculus humanus capitis")]
    [InlineData("Lepismatidae", "Lepismatidae")]
    [InlineData(null, null)]
    public void VitenskapeligNavn_FarIkkeHtmlTagger(string? lagret, string? forventet)
    {
        var taxon = ExportTaxon.Create(taxonId: 1, externalTaxonId: 0, validScientificNameId: 1,
            validScientificName: lagret, authorship: null, taxonRankId: 22);

        taxon.ValidScientificName.Should().Be(forventet);
    }

    [Fact]
    public void UkjentTakson_GirTommeCellerIStedetForFeil()
    {
        var observation = Observasjon(o => o.TaxonId = 404);

        Verdi(observation, "ScientificName").Should().BeNull();
        Verdi(observation, "ScientificNameRank").Should().BeNull();
    }

    [Fact]
    public void Organisasjon_SkillerDataleverandorFraDatasett()
    {
        var observation = Observasjon(o =>
        {
            o.InstitutionOrgId = 1;
            o.DatasetOrgId = 2;
        });

        var context = Kontekst(lookups => lookups with
        {
            Organizations = new Dictionary<int, ExportOrganization>
            {
                [1] = new("Birdlife Norge", "NOF", "Institutions/NOF"),
                [2] = new("so2-birds hos Norsk Ornitologisk Forening", "so2-birds",
                    "Collections/NOF/so2-birds")
            }
        });

        ExportColumnRegistry.GetValue(observation, "PublisherName", context)
            .Should().Be("Birdlife Norge");
        ExportColumnRegistry.GetValue(observation, "PublisherId", context)
            .Should().Be("Institutions/NOF");
        ExportColumnRegistry.GetValue(observation, "InstitutionCode", context)
            .Should().Be("NOF");

        ExportColumnRegistry.GetValue(observation, "DatasetName", context)
            .Should().Be("so2-birds hos Norsk Ornitologisk Forening");
        ExportColumnRegistry.GetValue(observation, "DatasetId", context)
            .Should().Be("Collections/NOF/so2-birds");
        ExportColumnRegistry.GetValue(observation, "CollectionCode", context)
            .Should().Be("so2-birds");
    }

    [Fact]
    public void Omrader_ErKommaseparerte()
    {
        var observation = Observasjon(o => o.LocationId = 50);
        var context = Kontekst();
        context.Batch = new ExportBatch
        {
            Locations = new Dictionary<int, ExportLocationData>
            {
                [50] = new("Bodø, Beiarn", "Nordland", "Saltfjellet, Junkerdal")
            }
        };

        ExportColumnRegistry.GetValue(observation, "Municipality", context)
            .Should().Be("Bodø, Beiarn");
        ExportColumnRegistry.GetValue(observation, "County", context).Should().Be("Nordland");
        ExportColumnRegistry.GetValue(observation, "RestrictedArea", context)
            .Should().Be("Saltfjellet, Junkerdal");
    }

    [Fact]
    public void ObservasjonUtenLokalitet_GirTommeOmradeOgGeometriceller()
    {
        var observation = Observasjon(o => o.LocationId = null);

        Verdi(observation, "Municipality").Should().BeNull();
        Verdi(observation, "County").Should().BeNull();
        Verdi(observation, "RestrictedArea").Should().BeNull();
        Verdi(observation, ExportColumnRegistry.GeometryColumn).Should().BeNull();
    }

    [Fact]
    public void Geometri_SkrivesSomWkt()
    {
        var observation = Observasjon(o => o.LocationId = 50);
        var context = Kontekst();
        context.Batch = new ExportBatch
        {
            Locations = new Dictionary<int, ExportLocationData>
            {
                [50] = ExportLocationData.Create(
                    null, null, null, GeometryFactory.CreatePoint(new Coordinate(500000, 7000000)))
            }
        };

        ExportColumnRegistry.GetValue(observation, ExportColumnRegistry.GeometryColumn, context)
            .Should().Be("POINT (500000 7000000)");
    }

    [Fact]
    public void GeometriMerknad_FyllesIkkeAvRegisteret()
    {
        // Merknaden gjelder bare Excel-utgaven av raden og settes av eksporten.
        Verdi(Observasjon(), ExportColumnRegistry.GeometryNoteColumn).Should().BeNull();
    }

    [Fact]
    public void Lenker_BrukerObservationIdOgGbifId()
    {
        var observation = Observasjon(o => o.GbifId = 260289152, id: 12345);

        var context = Kontekst(lookups => lookups with
        {
            WebAppBaseUrl = "https://artskart3.artsdatabanken.no"
        });

        ExportColumnRegistry.GetValue(observation, "DetailsUrl", context)
            .Should().Be("https://artskart3.artsdatabanken.no/?observationId=12345");
        ExportColumnRegistry.GetValue(observation, "GbifUrl", context)
            .Should().Be("https://www.gbif.org/occurrence/260289152");
    }

    [Fact]
    public void GbifLenke_ErTomNarNokkelenMangler()
    {
        // 56,3 av 61 millioner rader har ingen gbifId.
        Verdi(Observasjon(o => o.GbifId = null), "GbifUrl").Should().BeNull();
    }

    [Fact]
    public void DetailsUrl_TalerSkrastrekPaBasisUrl()
    {
        ExportColumnRegistry.DetailsUrl("https://artskart3.artsdatabanken.no/", 7)
            .Should().Be("https://artskart3.artsdatabanken.no/?observationId=7");
    }

    [Fact]
    public void Forfedre_GarOppoverIForeldrekjeden()
    {
        var ancestors = new TaxonAncestorNames(Hierarki());

        ancestors.Get(5).Should().Be(new TaxonAncestorNames.Names("Chordata", "Passeriformes", "Paridae"));
    }

    [Fact]
    public void Forfedre_TaksonetSelvTellerMed()
    {
        var ancestors = new TaxonAncestorNames(Hierarki());

        ancestors.Get(4).Family.Should().Be("Paridae");
        ancestors.Get(3).Should().Be(new TaxonAncestorNames.Names("Chordata", "Passeriformes", null));
    }

    [Fact]
    public void Forfedre_UkjentTaksonGirTommeNavn()
    {
        new TaxonAncestorNames(Hierarki()).Get(999).Should().Be(new TaxonAncestorNames.Names(null, null, null));
    }

    [Fact]
    public void Forfedre_SyklusIKjedenStopperVandringen()
    {
        var taxa = new Dictionary<int, ExportTaxon>
        {
            [1] = ExportTaxon.Create(1, 0, 1, "A", null, 15, parentTaxonId: 2),
            [2] = ExportTaxon.Create(2, 0, 2, "B", null, 11, parentTaxonId: 1)
        };

        new TaxonAncestorNames(taxa).Get(1).Should().Be(new TaxonAncestorNames.Names(null, "B", "A"));
    }

    [Fact]
    public void Forfedre_FarIkkeHtmlTagger()
    {
        var taxa = new Dictionary<int, ExportTaxon>
        {
            [1] = ExportTaxon.Create(1, 0, 1, "<i>Paridae</i>", null, 15)
        };

        new TaxonAncestorNames(taxa).Get(1).Family.Should().Be("Paridae");
    }

    [Fact]
    public void Forfedre_RekkeErPhylum()
    {
        // «Rekke» er phylum (rang 3), ikke klasse. Lett å bomme på.
        TaxonAncestorNames.PhylumRankId.Should().Be(3);
        TaxonAncestorNames.OrderRankId.Should().Be(11);
        TaxonAncestorNames.FamilyRankId.Should().Be(15);
    }

    private static object? Verdi(Observation observation, string kolonne) =>
        ExportColumnRegistry.GetValue(observation, kolonne, Kontekst());

    private static ExportRowContext Kontekst(Func<ExportLookups, ExportLookups>? endre = null)
    {
        var lookups = new ExportLookups { WebAppBaseUrl = "https://artskart3.artsdatabanken.no" };
        return new ExportRowContext { Lookups = endre?.Invoke(lookups) ?? lookups };
    }

    private static Observation Observasjon(Action<Observation>? endre = null, int id = 1)
    {
        var observation = new Observation
        {
            Id = id,
            TaxonId = 1,
            TaxonGroupId = 1,
            BasisOfRecordId = 1,
            RegistrationStatusId = 1,
            LocationId = 1,
            DateLastModified = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DateTimeRecordImported = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DateTimeRecordProcessed = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        endre?.Invoke(observation);
        return observation;
    }

    /// <summary>Chordata → Passeriformes → Paridae → Parus → Parus major.</summary>
    private static Dictionary<int, ExportTaxon> Hierarki() => new()
    {
        [1] = ExportTaxon.Create(1, 0, 1, "Chordata", null, TaxonAncestorNames.PhylumRankId),
        [3] = ExportTaxon.Create(3, 0, 3, "Passeriformes", null, TaxonAncestorNames.OrderRankId, parentTaxonId: 1),
        [4] = ExportTaxon.Create(4, 0, 4, "Paridae", null, TaxonAncestorNames.FamilyRankId, parentTaxonId: 3),
        [6] = ExportTaxon.Create(6, 0, 6, "Parus", null, 20, parentTaxonId: 4),
        [5] = ExportTaxon.Create(5, 0, 5, "Parus major", null, 22, parentTaxonId: 6)
    };
}
