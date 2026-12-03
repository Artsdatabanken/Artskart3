namespace Artskart3.Core.Application.DTOs;

/// <summary>
/// Omrisset av et verneområde, for å tegne det i kartet når det er valgt i filteret.
/// </summary>
public class RestrictedAreaOutlineDto
{
    /// <summary>
    /// Samme ID som i restrictedAreaIds i søkefilteret, f.eks. «Naturbase VV00001870».
    /// </summary>
    public string Fid { get; set; } = null!;

    /// <summary>
    /// POLYGON eller MULTIPOLYGON i UTM sone 33, forenklet med 1 m toleranse.
    /// </summary>
    public string WktPolygon { get; set; } = null!;

    /// <summary>
    /// Omsluttende rektangel for området.
    /// </summary>
    public MapExtentDto Extent { get; set; } = null!;
}
