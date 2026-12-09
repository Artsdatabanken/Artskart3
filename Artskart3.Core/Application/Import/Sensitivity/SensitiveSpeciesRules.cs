namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Miljødirektoratets liste over sensitive arter, slik Artskart 2 har den i
/// <c>SensitiveSpeciesRules.GetRules()</c> — 27 regler, portert verdi for verdi.
///
/// DEN YTRE NØKKELEN I ARTSKART 2 BRUKES IKKE TIL OPPSLAG. Reglene ligger der i en
/// <c>Dictionary&lt;int, SpeciesSensitivity&gt;</c> med nøkler 1003–1030 (1005 mangler),
/// men matchingen er `FirstOrDefault` over verdiene mot postens navne-id-er. Nøkkelen er
/// altså bare en listeplassering, og den er beholdt som kommentar for sporbarhet.
///
/// RUTESTØRRELSE 0 BETYR SKJUL HELT, ikke «ingen maskering» — se
/// <see cref="SpeciesSensitivity.CellSize"/>. To arter har det: snøugle og dverggås.
///
/// ATFERDSLISTENE ER KORTERE ENN DE SER UT I ARTSKART 2. Der står `Feeding` og
/// `Stationary` kommentert ut i hver enkelt regel. Bare de aktive verdiene er portert.
/// </summary>
public sealed class SensitiveSpeciesRules : ISensitiveSpeciesRules
{
    /// <summary>Hekking og mulig hekking — atferdslisten nesten alle reglene deler.</summary>
    private static readonly SensitiveBehavior[] Hekking =
        [SensitiveBehavior.Reproductive, SensitiveBehavior.PossibleReproductive];

    private static readonly SpeciesSensitivity[] Regler =
    [
        // 1003 Ulv
        new(48025, "Canis lupus", 16, [AccessCategory.A, AccessCategory.C], Behaviors: Hekking),
        // 1004 Snøugle — rutestørrelse ikke oppgitt i dokumentet, altså skjul
        new(4614, "Bubo scandiacus", 0, [AccessCategory.C], Behaviors: Hekking),
        // 1006 Dverggås — rutestørrelse ikke oppgitt i dokumentet, altså skjul
        new(3478, "Anser erythropus", 0, [AccessCategory.C], Behaviors: Hekking),
        // 1007 Brunbjørn
        new(48039, "Ursus arctos", 16, [AccessCategory.A, AccessCategory.C], Behaviors: Hekking),
        // 1008 Jaktfalk
        new(3910, "Falco rusticolus", 16, [AccessCategory.A, AccessCategory.C], Behaviors: Hekking),
        // 1009 Hubro
        new(4612, "Bubo bubo", 16, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1010 Slagugle
        new(4626, "Strix uralensis", 16, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1011 Kongeørn
        new(3859, "Aquila chrysaetos", 16, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1012 Fiskeørn
        new(3918, "Pandion haliaetus", 16, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1013 Jerv
        new(48072, "Gulo gulo", 16, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1014 Fjellrev
        new(48032, "Vulpes lagopus", 8, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1015 Gaupe
        new(48020, "Lynx lynx", 8, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1016 Vandrefalk
        new(3907, "Falco peregrinus", 8, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1017 Hønsehauk
        new(3853, "Accipiter gentilis", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1018 Sivhauk
        new(3878, "Circus aeruginosus", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1019 Lappugle
        new(4624, "Strix nebulosa", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1020 Myrhauk
        new(3880, "Circus cyaneus", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1021 Havørn
        new(3887, "Haliaeetus albicilla", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1022 Lerkefalk
        new(3911, "Falco subbuteo", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1023 Lappfiskand
        new(3521, "Mergellus albellus", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1024 Vepsevåk
        new(3899, "Pernis apivorus", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1025 Vierspurv — hekkesesong juni–juli, ingen atferdsbetingelse
        new(4205, "Emberiza rustica", 4, [AccessCategory.A, AccessCategory.B],
            new BreedingWindow(6, 1, 7, 31)),
        // 1026 Hortulan — hekkesesong mai–juni, ingen atferdsbetingelse
        new(4200, "Emberiza hortulana", 4, [AccessCategory.A, AccessCategory.B],
            new BreedingWindow(5, 1, 6, 30)),
        // 1027 Dobbeltbekkasin
        new(3756, "Gallinago media", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1028 Brushane
        new(156989, "Philomachus pugnax", 4, [AccessCategory.A, AccessCategory.B], Behaviors: Hekking),
        // 1029 Sædgås — bare kategori A
        new(3479, "Anser fabalis", 4, [AccessCategory.A], Behaviors: Hekking),
        // 1030 Huldrestry — ingen atferdsbetingelse
        new(71197, "Erioderma pedicellatum", 4, [AccessCategory.A, AccessCategory.B])
    ];

    /// <summary>Reglene, i listerekkefølge. Eksponert for test og for seeding.</summary>
    public static IReadOnlyList<SpeciesSensitivity> Alle => Regler;

    /// <summary>
    /// FØRSTE TREFF VINNER, og rekkefølgen er lista over.
    ///
    /// Artskart 2 gjør `FirstOrDefault` over en `Dictionary`, der oppregningsrekkefølgen
    /// ikke er garantert av noen kontrakt. Her er den en eksplisitt array i samme
    /// rekkefølge som nøklene 1003–1030, så utfallet er definert.
    ///
    /// Det betyr noe bare hvis to regler kan treffe samme post — altså hvis én regel
    /// ligger på et takson som er stamfar til et annet regeltakson. Ingen av de 27 gjør
    /// det i dag, men regelen her er nå forutsigbar om lista utvides.
    /// </summary>
    public SpeciesSensitivity? Match(IReadOnlyCollection<int> scientificNameIds)
    {
        ArgumentNullException.ThrowIfNull(scientificNameIds);

        foreach (var regel in Regler)
        {
            if (scientificNameIds.Contains(regel.ScientificNameId)) return regel;
        }

        return null;
    }
}
