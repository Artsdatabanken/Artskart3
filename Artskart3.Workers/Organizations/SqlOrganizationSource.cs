using Microsoft.Data.SqlClient;

namespace Artskart3.Workers.Organizations;

/// <summary>Én organisasjon fra kilderegisteret.</summary>
public sealed class OrganizationDocument
{
    public int Id { get; init; }

    public int? ParentId { get; init; }

    public string? ExternalId { get; init; }

    public string? Code { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public int OrganizationTypeId { get; init; }

    public DateTime DateCreated { get; init; }

    public DateTime DateModified { get; init; }
}

/// <summary>Én organisasjonstype fra kilderegisteret.</summary>
public sealed class OrganizationTypeDocument
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;
}

/// <summary>Hvor organisasjonene kommer fra.</summary>
public interface IOrganizationSource
{
    /// <summary>Hvor dataene kom fra, til bokføring.</summary>
    string Describe();

    /// <summary>Antall organisasjoner kilden har. Leses først, så framdriften kan logges.</summary>
    /// <param name="cancellationToken">Avbryter oppslaget.</param>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Organisasjonstypene. Leses i sin helhet — det er tre rader.
    /// </summary>
    /// <param name="cancellationToken">Avbryter lesingen.</param>
    Task<IReadOnlyList<OrganizationTypeDocument>> ReadTypesAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Organisasjonene i id-rekkefølge, i bunter.
    /// </summary>
    /// <param name="etterId">Les organisasjoner med høyere Id enn denne. 0 for å begynne forfra.</param>
    /// <param name="antall">Høyeste antall i bunten.</param>
    /// <param name="cancellationToken">Avbryter lesingen.</param>
    Task<IReadOnlyList<OrganizationDocument>> ReadBatchAsync(
        int etterId, int antall, CancellationToken cancellationToken = default);
}

/// <summary>
/// Leser organisasjonsregisteret fra en eksisterende Artskart 3-indeks.
///
/// <c>SourceDatasetId</c> LESES IKKE. Kolonnen finnes i Artskart 3s entitet, men ikke i
/// kildetabellen — den er lagt til etter at kilden ble tatt. Den er nullbar og blir
/// stående tom, på samme måte som <c>ZoomLevel</c> var omvendt for områdene.
///
/// <c>ObservationCount</c> LESES HELLER IKKE. Den er et resultat av importen i vår base,
/// ikke en egenskap ved organisasjonen.
///
/// LESES I BUNTER PÅ Id, ikke med OFFSET. En stabil nøkkel gjør at en avbrutt kjøring kan
/// fortsette, og unngår at samme rad leses to ganger hvis kilden endrer seg underveis.
/// </summary>
public sealed class SqlOrganizationSource(
    string connectionString,
    ILogger<SqlOrganizationSource> logger) : IOrganizationSource
{
    private const string Kolonner = """
        Id, ParentId, ExternalId, Code, Name, Description,
        OrganizationTypeId, DateCreated, DateModified
        """;

    public string Describe()
    {
        var bygger = new SqlConnectionStringBuilder(connectionString);

        return $"SQL {bygger.DataSource} database {bygger.InitialCatalog}";
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        await using var tilkobling = new SqlConnection(connectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand(
            "SELECT COUNT(*) FROM dbo.Organization;", tilkobling);

        return Convert.ToInt32(await kommando.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<OrganizationTypeDocument>> ReadTypesAsync(
        CancellationToken cancellationToken = default)
    {
        await using var tilkobling = new SqlConnection(connectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand(
            "SELECT Id, Name, Description FROM dbo.OrganizationType ORDER BY Id;", tilkobling);

        await using var leser = await kommando.ExecuteReaderAsync(cancellationToken);

        var typer = new List<OrganizationTypeDocument>();

        while (await leser.ReadAsync(cancellationToken))
        {
            typer.Add(new OrganizationTypeDocument
            {
                Id = leser.GetInt32(0),
                Name = leser.IsDBNull(1) ? string.Empty : leser.GetString(1),
                Description = leser.IsDBNull(2) ? string.Empty : leser.GetString(2)
            });
        }

        return typer;
    }

    public async Task<IReadOnlyList<OrganizationDocument>> ReadBatchAsync(
        int etterId, int antall, CancellationToken cancellationToken = default)
    {
        await using var tilkobling = new SqlConnection(connectionString);
        await tilkobling.OpenAsync(cancellationToken);

        await using var kommando = new SqlCommand($"""
            SELECT TOP (@antall) {Kolonner}
            FROM dbo.Organization
            WHERE Id > @etter
            ORDER BY Id;
            """, tilkobling);

        kommando.Parameters.AddWithValue("@antall", antall);
        kommando.Parameters.AddWithValue("@etter", etterId);

        await using var leser = await kommando.ExecuteReaderAsync(cancellationToken);

        var organisasjoner = new List<OrganizationDocument>();

        while (await leser.ReadAsync(cancellationToken))
        {
            organisasjoner.Add(new OrganizationDocument
            {
                Id = leser.GetInt32(0),
                ParentId = leser.IsDBNull(1) ? null : leser.GetInt32(1),
                ExternalId = leser.IsDBNull(2) ? null : leser.GetString(2),
                Code = leser.IsDBNull(3) ? null : leser.GetString(3),
                Name = leser.IsDBNull(4) ? string.Empty : leser.GetString(4),
                Description = leser.IsDBNull(5) ? null : leser.GetString(5),
                OrganizationTypeId = leser.GetInt32(6),
                DateCreated = leser.GetDateTime(7),
                DateModified = leser.GetDateTime(8)
            });
        }

        if (organisasjoner.Count > 0)
        {
            logger.LogDebug(
                "Leste {Antall} organisasjoner etter Id {Etter}.",
                organisasjoner.Count, etterId);
        }

        return organisasjoner;
    }
}
