namespace Artskart3.Core.Application.Import.Writing;

/// <summary>
/// To poster i samme runde har identiteter databasen ikke kan skille fra hverandre.
///
/// ---------------------------------------------------------------------------
/// DE ER IKKE NØDVENDIGVIS DUBLETTER
///
/// MÅLT PÅ NODE 106, 10. november 2026: katalognumrene `AM-334ae-2012` og
/// `AM-334æ-2012` er to forskjellige observasjoner. I `SQL_Latin1_General_CP1_CI_AS`
/// er `æ` en ekspansjon av `ae`, så kollasjonen regner identitetene som like. I
/// `Danish_Norwegian_CI_AS` — som produksjon og alle migrasjonsskapte baser bruker —
/// er de ulike, og da oppstår ikke kollisjonen i det hele tatt.
///
/// Det samme gjelder `ß`/`ss` og `œ`/`oe`.
///
/// ---------------------------------------------------------------------------
/// HVORFOR DEN ER EN EGEN TYPE OG IKKE BARE EN SqlException
///
/// Fordi kalleren skal kunne gjøre noe med den. En kollisjon skal ikke felle hele
/// nodeimporten: de øvrige postene i runden er uberørte og skal skrives.
/// <see cref="ImportBatch.Fjern"/> tar identitetene herfra ut av bunten, og runden
/// publiseres på nytt.
///
/// FORSKJELLEN SKAL IKKE FORSVINNE. <see cref="Description"/> bærer begge verdiene i
/// byteform, slik at paret kan rekonstrueres fra loggen. Det er den eneste grunnen til
/// at vi kan tillate oss å slippe en post: tapet er sporbart.
/// </summary>
public sealed class DuplicateIdentityException : Exception
{
    public DuplicateIdentityException(IReadOnlyList<string> losers, string description)
        : base(description)
    {
        Losers = losers;
        Description = description;
    }

    /// <summary>
    /// Identitetene som må ut av bunten for at runden skal kunne skrives, i den
    /// byteformen databasen leverte dem.
    ///
    /// SAMMENLIGNES ORDINALT. Kollisjonen finnes bare i kollasjonen, så en
    /// kollasjonslik sammenligning her ville fjernet begge postene i paret.
    /// </summary>
    public IReadOnlyList<string> Losers { get; }

    /// <summary>Hele kollisjonen i lesbar form, med begge verdiene i hex.</summary>
    public string Description { get; }
}
