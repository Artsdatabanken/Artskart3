namespace Artskart3.Workers.Taxonomy;

/// <summary>
/// Hangfire-inngangen til taksonomispeilingen. Tynn med vilje; arbeidet ligger i
/// <see cref="TaxonomyRefreshService"/>.
///
/// IKKE REGISTRERT SOM TILBAKEVENDENDE JOBB, og det er fortsatt riktig: mot riggen skal
/// speilingen peke på den FROSNE Raven-kopien, ikke den i drift — Artskart 2s egen import
/// SKRIVER til RavenDB. Denne jobben er derfor den manuelle inngangen.
///
/// I DRIFT KJEDES SPEILINGEN I STEDET, som første steg i <c>ImportJob</c>, styrt av
/// <c>Taxonomy:RefreshBeforeImport</c>. Da ligger den før importen i samme kjede, og
/// nodene med endrede taksoner markeres for omkjøring i samme slengen — se
/// <c>ImportJob.SpeilTaksonomien</c>. Denne jobben markerer INGENTING; den speiler bare.
///
/// MIDLERTIDIG. Hele denne mappen skal slettes når harvest-delen flytter dokumentene
/// til SQL Server. Da er det én mappe og én jobbregistrering som forsvinner.
/// </summary>
public class TaxonomyRefreshJob
{
    private readonly TaxonomyRefreshService _tjeneste;
    private readonly ILogger<TaxonomyRefreshJob> _logger;

    public TaxonomyRefreshJob(TaxonomyRefreshService tjeneste, ILogger<TaxonomyRefreshJob> logger)
    {
        _tjeneste = tjeneste;
        _logger = logger;
    }

    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var resultat = await _tjeneste.RefreshAsync(cancellationToken);

        _logger.LogInformation(
            "Taksonomien speilet fra {Kilde}: {Taksoner} taksoner, {Navn} navn",
            resultat.Source, resultat.Taxa, resultat.Names);
    }
}
