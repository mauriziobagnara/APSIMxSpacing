namespace Spacing.Core.Domain;

/// <summary>
/// Strato di suolo con proprietà fisiche, idrologiche e chimiche.
/// Unità di misura: SI standard compatibili con APSIM.
///
/// v0.09.07: tutti i parametri del suolo usati nel modello APSIM sono input. I campi
/// nullable (AirDry, KS, SWCON, SoilCNRatio, FBiom, FInert, FOM, Urea, SW) usano un valore
/// predefinito SOLO se assenti nella richiesta; i valori predefiniti applicati sono elencati
/// in un avviso su stderr e nel manifest (SoilAdapter.DefaultsApplied).
/// </summary>
public class SoilLayer
{
    public double DepthTop { get; set; }     // cm
    public double DepthBottom { get; set; }  // cm

    // Texture (informativa: non usata dal modello APSIM generato)
    public double Sand { get; set; }         // %
    public double Silt { get; set; }         // %
    public double Clay { get; set; }         // %

    // Proprietà idrologiche (valori volumetrici)
    public double DUL { get; set; }          // Drained Upper Limit (field capacity), m³/m³
    public double LL15 { get; set; }         // Lower Limit at 15 bar (wilting point), m³/m³
    public double SAT { get; set; }          // Saturazione, m³/m³
    public double? SW { get; set; }          // Contenuto idrico iniziale, m³/m³ (assente = DUL)
    public double? AirDry { get; set; }      // Air-dry, m³/m³ (assente = 0.5 × LL15)
    public double? KS { get; set; }          // Conducibilità satura, mm/d (assente = non definita)
    public double? SWCON { get; set; }       // Coefficiente di drenaggio WaterBalance, /d (assente = 0.3)

    // Proprietà chimiche e organiche
    public double OC { get; set; }           // Carbonio organico, %
    public double BD { get; set; }           // Bulk density, g/cm³
    public double PH { get; set; }           // pH in acqua
    public double? SoilCNRatio { get; set; } // C:N della sostanza organica (assente = 12.5)
    public double? FBiom { get; set; }       // Frazione biomassa microbica (assente = 0.05/0.02/0.01 per profondità)
    public double? FInert { get; set; }      // Frazione inerte (assente = 0.45/0.60/0.90 per profondità)
    public double? FOM { get; set; }         // FOM iniziale, kg/ha (assente = 260·exp(-0.02·i·spessore))

    // Azoto (unità da SoilProfile.InitialNUnits, default kg/ha da v0.09.07)
    public double NO3 { get; set; } = 1.0;
    public double NH4 { get; set; } = 0.1;
    public double? Urea { get; set; }        // assente = 0
}

/// <summary>Parametri SoilCrop (figlio di Physical) per una coltura: un valore per strato.</summary>
public class SoilCropParameters
{
    public double[] LL { get; set; }         // m³/m³ (assente = LL15)
    public double[] KL { get; set; }         // /d (assente = 0.07 → 0.04 con la profondità)
    public double[] XF { get; set; }         // 0-1 (assente = 1)
}

/// <summary>
/// Parametri del modello WaterBalance a livello di profilo (v0.09.07). Ogni campo nullo
/// usa il valore predefinito storico di SoilAdapter.
/// </summary>
public class SoilWaterParameters
{
    public string SummerDate { get; set; }   // "1-Jun"
    public double? SummerU { get; set; }     // 6.0
    public double? SummerCona { get; set; }  // 3.5
    public string WinterDate { get; set; }   // "1-Oct"
    public double? WinterU { get; set; }     // 2.0
    public double? WinterCona { get; set; }  // 2.5
    public double? DiffusConst { get; set; } // 40
    public double? DiffusSlope { get; set; } // 16
    public double? Salb { get; set; }        // 0.13
    public double? CN2Bare { get; set; }     // 73
    public double? CNRed { get; set; }       // 20
    public double? CNCov { get; set; }       // 0.8
    public double? FOMCNRatio { get; set; }  // 50 (C:N della FOM iniziale)
}

/// <summary>
/// Profilo suolo completo associato a una cella.
/// Una cella può avere più profili (variabilità spaziale sub-cella).
/// L'unità di simulazione è GridCell × SoilProfile.
/// </summary>
public class SoilProfile
{
    public string ProfileId { get; set; }
    public string CellId { get; set; }
    public string SoilType { get; set; }
    public string DataSource { get; set; }  // Es. "ISRIC SoilGrids", "ARPAE", "experimental"

    /// <summary>Peso per aggregazione risultati a scala cella (0-1, somma = 1 per cella).</summary>
    public double AreaFraction { get; set; } = 1.0;

    /// <summary>
    /// Unità dei valori iniziali NO3/NH4/Urea degli strati: "kgha" (kg N/ha per strato,
    /// default da v0.09.07) oppure "ppm" (default fino a v0.09.06).
    /// Nel JSON della richiesta: soil_profile.InitialNUnits (oppure initial_n_units).
    /// </summary>
    [Newtonsoft.Json.JsonProperty("InitialNUnits")]
    public string InitialNUnits { get; set; } = "kgha";

    [Newtonsoft.Json.JsonProperty("initial_n_units")]
    private string InitialNUnitsSnake { set => InitialNUnits = value; }

    /// <summary>Parametri SoilCrop per coltura (chiave = nome coltura APSIM).</summary>
    public Dictionary<string, SoilCropParameters> CropParameters { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Parametri del modello WaterBalance (opzionali).</summary>
    public SoilWaterParameters Water { get; set; } = new();

    public List<SoilLayer> Layers { get; set; } = new();
}
