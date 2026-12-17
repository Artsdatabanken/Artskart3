using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Domain.Enums;
using FluentAssertions;

namespace Artskart3.Tests.Unit;

public class ObservationFilterTypesTests
{
    [Fact]
    public void Of_WithoutFilter_IsNone()
    {
        ObservationFilterTypes.Of(null).Should().Be(ObservationFilterTypes.None);
    }

    [Fact]
    public void Of_WithOnlyDefaults_IsNone()
    {
        ObservationFilterTypes.Of(new ObservationSearchFilterDto()).Should().Be(ObservationFilterTypes.None);
        ObservationFilterTypes.Of(new LocationSearchFilterDto()).Should().Be(ObservationFilterTypes.None);
    }

    [Fact]
    public void Of_WithEmptyLists_IsNone()
    {
        var filter = new ObservationSearchFilterDto { TaxonIds = [], CountyIds = [], Period = new PeriodDto { Months = [] } };

        ObservationFilterTypes.Of(filter).Should().Be(ObservationFilterTypes.None);
    }

    [Fact]
    public void Of_ListsTheTypesSortedWithoutValues()
    {
        var filter = new ObservationSearchFilterDto
        {
            TaxonIds = [31133],
            CountyIds = ["50"],
            Period = new PeriodDto { From = 2015 },
        };

        ObservationFilterTypes.Of(filter).Should().Be("county,period,taxon");
    }

    [Fact]
    public void Of_CountsMonthsSeparatelyFromThePeriodRange()
    {
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { Period = new PeriodDto { Months = [5] } })
            .Should().Be("months");
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { Period = new PeriodDto { To = 2020, Months = [5] } })
            .Should().Be("months,period");
    }

    [Fact]
    public void Of_CountsExcludedDescendantsOnlyWithTaxa()
    {
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { IncludeDescendantTaxa = false })
            .Should().Be(ObservationFilterTypes.None);
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { IncludeDescendantTaxa = false, TaxonIds = [1] })
            .Should().Be("excludeDescendantTaxa,taxon");
    }

    [Fact]
    public void Of_CountsExcludedDatasetsOnlyWithDatasets()
    {
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { ExcludeDatasets = true })
            .Should().Be(ObservationFilterTypes.None);
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { ExcludeDatasets = true, DatasetOrgIds = [1] })
            .Should().Be("dataset,excludeDatasets");
    }

    [Fact]
    public void Of_CountsBothValuesOfAYesNoFilter()
    {
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { WithImages = true }).Should().Be("withImages");
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { WithImages = false }).Should().Be("withImages");
    }

    [Fact]
    public void Of_CountsHiddenObservationsOnlyWhenNotExcluded()
    {
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { HiddenObservations = HiddenObservationFilter.Include })
            .Should().Be("hiddenObservations");
        ObservationFilterTypes.Of(new ObservationSearchFilterDto { HiddenObservations = HiddenObservationFilter.Only })
            .Should().Be("hiddenObservations");
    }

    public static TheoryData<string> FilterProperties =>
        new(typeof(IObservationFilter).GetProperties().Select(property => property.Name));

    /// <summary>
    /// Feiler når et nytt felt i IObservationFilter mangler i ObservationFilterTypes. Kall med bare
    /// det feltet ville ellers blitt telt som <see cref="ObservationFilterTypes.None"/>.
    /// </summary>
    [Theory]
    [MemberData(nameof(FilterProperties))]
    public void Of_GivesEveryFilterPropertyItsOwnType(string property)
    {
        var filter = new ObservationSearchFilterDto();
        if (property == nameof(IObservationFilter.IncludeDescendantTaxa)) filter.TaxonIds = [1];
        if (property == nameof(IObservationFilter.ExcludeDatasets)) filter.DatasetOrgIds = [1];
        var without = ObservationFilterTypes.Of(filter);

        var dtoProperty = typeof(ObservationSearchFilterDto).GetProperty(property)!;
        dtoProperty.SetValue(filter, ValueThatIsNotTheDefault(dtoProperty.PropertyType, dtoProperty.GetValue(filter)));

        ObservationFilterTypes.Of(filter).Should().NotBe(without, $"{property} trenger en type i ObservationFilterTypes");
    }

    private static object ValueThatIsNotTheDefault(Type type, object? defaultValue) => type switch
    {
        _ when type == typeof(int[]) => new[] { 1 },
        _ when type == typeof(string[]) => new[] { "1" },
        _ when type == typeof(string) => "POLYGON((0 0,1 0,1 1,0 0))",
        _ when type == typeof(int?) => 1,
        _ when type == typeof(bool?) => true,
        _ when defaultValue is bool value => !value,
        _ when type == typeof(HiddenObservationFilter) => HiddenObservationFilter.Include,
        _ when type == typeof(PeriodDto) => new PeriodDto { From = 2000 },
        _ when type == typeof(CoordinatePrecisionDto) => new CoordinatePrecisionDto { To = 100 },
        _ => throw new InvalidOperationException($"Testen mangler en verdi for {type.Name}."),
    };

    [Fact]
    public void Of_WithEveryFilterSet_ListsAllTypesWithinTheColumnLength()
    {
        var filter = new ObservationSearchFilterDto
        {
            TaxonGroupIds = [1],
            TaxonIds = [1],
            IncludeDescendantTaxa = false,
            CategoryIds = [1],
            OrganizationIds = [1],
            MunicipalityIds = ["0301"],
            CountyIds = ["03"],
            RestrictedAreaIds = ["1"],
            OceanAreaIds = ["1"],
            CadastralUnitIds = ["0301-1/1"],
            HistoricalAreaIds = [1],
            CustomAreaWkt = "POLYGON((0 0,1 0,1 1,0 0))",
            BehaviorIds = [1],
            BasisOfRecordIds = [1],
            RegistrationStatusId = 1,
            CoordinatePrecision = new CoordinatePrecisionDto { To = 100 },
            Period = new PeriodDto { From = 2000, Months = [1] },
            DatasetOrgIds = [1],
            ExcludeDatasets = true,
            ProjectOrgIds = [1],
            ObservationIds = [1],
            WithImages = true,
            ChangedByAnnotation = true,
            HiddenObservations = HiddenObservationFilter.Only,
            Sensitive = true,
            UncertainIdentification = true,
            Introduced = true,
        };

        var filterTypes = ObservationFilterTypes.Of(filter);

        filterTypes.Should().Be(string.Join(',', ObservationFilterTypes.All));
        filterTypes.Length.Should().BeLessThanOrEqualTo(ObservationFilterTypes.MaxLength);
    }
}
