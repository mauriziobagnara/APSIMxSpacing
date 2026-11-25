using Spacing.Core.Domain;

namespace Spacing.Core.Adapters;

/// <summary>
/// Converte un SoilProfile (da richiesta, run spec rSpacing o API Spacing DB) nel frammento
/// JSON APSIM che rappresenta il modello Soil con i suoi sottomodelli.
///
/// Struttura derivata da Sorghum.apsimx (APSIM Next Generation):
///   Soil
///     Physical (con SoilCrop per ogni coltura)
///     WaterBalance (Models.WaterModel.WaterBalance, ResourceName="WaterBalance")
///     Nutrient    (Models.Soils.Nutrients.Nutrient,  ResourceName="Nutrient")
///     Organic
///     Chemical
///     Water       (contenuto idrico iniziale, con Thickness)
///     CERESSoilTemperature
///     Solute NO3  (con Thickness)
///     Solute NH4  (con Thickness)
///     Solute Urea (con Thickness)
///
/// v0.09.07: tutti i parametri sono letti dal profilo in input. Fino alla v0.09.06 AirDry, KS,
/// SWCON, SoilCNRatio, FBiom, FInert, FOM, KL/XF e i parametri WaterBalance erano costanti nel
/// codice, anche quando la richiesta (o la run spec rSpacing) li conteneva. I valori
/// predefiniti storici sono ora usati SOLO per i parametri assenti; l'elenco dei parametri
/// completati con un valore predefinito è disponibile in <see cref="DefaultsApplied"/>.
/// </summary>
public class SoilAdapter
{
    private static readonly string Fmt = "R";
    private static readonly System.Globalization.CultureInfo Inv =
        System.Globalization.CultureInfo.InvariantCulture;

    /// <summary>Parametri completati con un valore predefinito nell'ultima conversione.</summary>
    public IReadOnlyList<string> DefaultsApplied => _defaults;
    private readonly List<string> _defaults = new();

    /// <summary>
    /// Genera il frammento JSON APSIM per un SoilProfile.
    /// cropNames: nomi delle colture nella rotazione, usati per generare i
    /// nodi SoilCrop figli di Physical (LL, KL, XF).
    /// </summary>
    public string ToApsimJson(SoilProfile profile, IEnumerable<string> cropNames = null)
    {
        _defaults.Clear();
        var layers = profile.Layers ?? throw new InvalidDataException("soil_profile senza strati.");
        int n = layers.Count;
        if (n == 0) throw new InvalidDataException("soil_profile.Layers deve contenere almeno uno strato.");

        var thick  = layers.Select(l => (l.DepthBottom - l.DepthTop) * 10.0).ToArray();
        if (thick.Any(t => t <= 0))
            throw new InvalidDataException("soil_profile: ogni strato deve avere DepthBottom > DepthTop (cm).");
        var thickJ = ValJson(thick);

        var crops  = (cropNames ?? Enumerable.Empty<string>()).ToList();
        if (crops.Count == 0) crops.Add("Sorghum");  // default

        // ---- Valori per strato: input se presente, altrimenti predefinito registrato ----
        var airDry  = Layered(layers, l => l.AirDry,      l => l.LL15 * 0.5,      "AirDry = 0.5 × LL15");
        var swcon   = Layered(layers, l => l.SWCON,       _ => 0.3,               "SWCON = 0.3");
        var soilCN  = Layered(layers, l => l.SoilCNRatio, _ => 12.5,              "SoilCNRatio = 12.5");
        var fbiom   = Layered(layers, l => l.FBiom,       EstimateFBiom,          "FBiom = 0.05/0.02/0.01 per profondità");
        var finert  = Layered(layers, l => l.FInert,      EstimateFInert,         "FInert = 0.45/0.60/0.90 per profondità");
        var fom     = Layered(layers, l => l.FOM,         l => 260.0 * Math.Exp(-0.02 * layers.IndexOf(l) * (l.DepthBottom - l.DepthTop)),
                                                                                  "FOM = 260·exp(-0.02·i·spessore) kg/ha");
        var urea    = Layered(layers, l => l.Urea,        _ => 0.0,               "Urea iniziale = 0");
        var sw      = Layered(layers, l => l.SW,          l => l.DUL,             "SW iniziale = DUL");
        double[] ks = layers.All(l => l.KS.HasValue) ? layers.Select(l => l.KS.Value).ToArray() : null;
        if (ks == null)
        {
            if (layers.Any(l => l.KS.HasValue))
                throw new InvalidDataException("soil_profile: KS deve essere indicato per tutti gli strati oppure per nessuno.");
            Note("KS non definita (null)");
        }

        // ---- Unità N iniziale (APSIM Solute.UnitsEnum: 0 = ppm, 1 = kgha) ----
        var nUnits = (profile.InitialNUnits ?? "kgha").Trim().ToLowerInvariant() switch
        {
            "ppm"  => 0,
            "kgha" or "kg/ha" or "kg_ha" => 1,
            var u  => throw new InvalidDataException($"soil_profile.InitialNUnits non valido: '{u}' (usare 'kgha' o 'ppm').")
        };

        Validate(layers, airDry, sw);

        var w = profile.Water ?? new SoilWaterParameters();

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"$type\": \"Models.Soils.Soil, Models\",");
        sb.AppendLine($"  \"SoilType\": \"{Esc(profile.SoilType)}\",");
        sb.AppendLine($"  \"DataSource\": \"{Esc(profile.DataSource)}\",");
        sb.AppendLine("  \"Name\": \"Soil\",");
        sb.AppendLine("  \"Children\": [");

        // ---- 1. Physical ------------------------------------------------
        var soilCrops = string.Join(",\n", crops.Select(c => BuildSoilCrop(c, layers, airDry, profile)));

        sb.AppendLine("    {");
        sb.AppendLine("      \"$type\": \"Models.Soils.Physical, Models\",");
        sb.AppendLine("      \"Name\": \"Physical\",");
        sb.AppendLine($"      \"Thickness\": {thickJ},");
        sb.AppendLine($"      \"BD\": {ValJson(layers.Select(l => l.BD))},");
        sb.AppendLine($"      \"AirDry\": {ValJson(airDry)},");
        sb.AppendLine($"      \"LL15\": {ValJson(layers.Select(l => l.LL15))},");
        sb.AppendLine($"      \"DUL\": {ValJson(layers.Select(l => l.DUL))},");
        sb.AppendLine($"      \"SAT\": {ValJson(layers.Select(l => l.SAT))},");
        sb.AppendLine($"      \"KS\": {(ks == null ? "null" : ValJson(ks))},");
        sb.AppendLine("      \"Children\": [");
        sb.AppendLine(soilCrops);
        sb.AppendLine("      ],");
        sb.AppendLine("      \"Enabled\": true,");
        sb.AppendLine("      \"ReadOnly\": false");
        sb.AppendLine("    },");

        // ---- 2. WaterBalance (SWCON model) --------------------------------
        sb.AppendLine("    {");
        sb.AppendLine("      \"$type\": \"Models.WaterModel.WaterBalance, Models\",");
        sb.AppendLine("      \"Name\": \"SoilWater\",");
        sb.AppendLine("      \"ResourceName\": \"WaterBalance\",");
        sb.AppendLine($"      \"SummerDate\": \"{Esc(w.SummerDate ?? DefaultText("SummerDate = 1-Jun", "1-Jun"))}\",");
        sb.AppendLine($"      \"SummerU\": {Num(w.SummerU, 6.0, "SummerU = 6")},");
        sb.AppendLine($"      \"SummerCona\": {Num(w.SummerCona, 3.5, "SummerCona = 3.5")},");
        sb.AppendLine($"      \"WinterDate\": \"{Esc(w.WinterDate ?? DefaultText("WinterDate = 1-Oct", "1-Oct"))}\",");
        sb.AppendLine($"      \"WinterU\": {Num(w.WinterU, 2.0, "WinterU = 2")},");
        sb.AppendLine($"      \"WinterCona\": {Num(w.WinterCona, 2.5, "WinterCona = 2.5")},");
        sb.AppendLine($"      \"DiffusConst\": {Num(w.DiffusConst, 40.0, "DiffusConst = 40")},");
        sb.AppendLine($"      \"DiffusSlope\": {Num(w.DiffusSlope, 16.0, "DiffusSlope = 16")},");
        sb.AppendLine($"      \"Salb\": {Num(w.Salb, 0.13, "Salb = 0.13")},");
        sb.AppendLine($"      \"CN2Bare\": {Num(w.CN2Bare, 73.0, "CN2Bare = 73")},");
        sb.AppendLine($"      \"CNRed\": {Num(w.CNRed, 20.0, "CNRed = 20")},");
        sb.AppendLine($"      \"CNCov\": {Num(w.CNCov, 0.8, "CNCov = 0.8")},");
        sb.AppendLine("      \"PSIDul\": -100.0,");
        sb.AppendLine($"      \"Thickness\": {thickJ},");
        sb.AppendLine($"      \"SWCON\": {ValJson(swcon)},");
        sb.AppendLine("      \"Children\": [],");
        sb.AppendLine("      \"Enabled\": true,");
        sb.AppendLine("      \"ReadOnly\": false");
        sb.AppendLine("    },");

        // ---- 3. Nutrient (ciclo azoto/carbonio) ----------------------------
        sb.AppendLine("    {");
        sb.AppendLine("      \"$type\": \"Models.Soils.Nutrients.Nutrient, Models\",");
        sb.AppendLine("      \"Name\": \"Nutrient\",");
        sb.AppendLine("      \"ResourceName\": \"Nutrient\",");
        sb.AppendLine("      \"Children\": [],");
        sb.AppendLine("      \"Enabled\": true,");
        sb.AppendLine("      \"ReadOnly\": false");
        sb.AppendLine("    },");

        // ---- 4. Organic ----------------------------------------------------
        sb.AppendLine("    {");
        sb.AppendLine("      \"$type\": \"Models.Soils.Organic, Models\",");
        sb.AppendLine("      \"Name\": \"Organic\",");
        sb.AppendLine($"      \"FOMCNRatio\": {Num(w.FOMCNRatio, 50.0, "FOMCNRatio = 50")},");
        sb.AppendLine($"      \"Thickness\": {thickJ},");
        sb.AppendLine($"      \"Carbon\": {ValJson(layers.Select(l => l.OC))},");
        sb.AppendLine($"      \"SoilCNRatio\": {ValJson(soilCN)},");
        sb.AppendLine($"      \"FBiom\": {ValJson(fbiom)},");
        sb.AppendLine($"      \"FInert\": {ValJson(finert)},");
        sb.AppendLine($"      \"FOM\": {ValJson(fom)},");
        sb.AppendLine("      \"Children\": [],");
        sb.AppendLine("      \"Enabled\": true,");
        sb.AppendLine("      \"ReadOnly\": false");
        sb.AppendLine("    },");

        // ---- 5. Chemical ---------------------------------------------------
        sb.AppendLine("    {");
        sb.AppendLine("      \"$type\": \"Models.Soils.Chemical, Models\",");
        sb.AppendLine("      \"Name\": \"Chemical\",");
        sb.AppendLine($"      \"Thickness\": {thickJ},");
        sb.AppendLine($"      \"PH\": {ValJson(layers.Select(l => l.PH))},");
        sb.AppendLine("      \"PHUnits\": 0,");
        sb.AppendLine("      \"Children\": [],");
        sb.AppendLine("      \"Enabled\": true,");
        sb.AppendLine("      \"ReadOnly\": false");
        sb.AppendLine("    },");

        // ---- 6. Water (contenuto idrico iniziale) --------------------------
        sb.AppendLine("    {");
        sb.AppendLine("      \"$type\": \"Models.Soils.Water, Models\",");
        sb.AppendLine("      \"Name\": \"Water\",");
        sb.AppendLine($"      \"Thickness\": {thickJ},");
        sb.AppendLine($"      \"InitialValues\": {ValJson(sw)},");
        sb.AppendLine("      \"RelativeTo\": null,");
        sb.AppendLine("      \"FilledFromTop\": false,");
        sb.AppendLine("      \"Children\": [],");
        sb.AppendLine("      \"Enabled\": true,");
        sb.AppendLine("      \"ReadOnly\": false");
        sb.AppendLine("    },");

        // ---- 7. Temperatura suolo -----------------------------------------
        sb.AppendLine("    {");
        sb.AppendLine("      \"$type\": \"Models.Soils.CERESSoilTemperature, Models\",");
        sb.AppendLine("      \"Name\": \"Temperature\",");
        sb.AppendLine("      \"Children\": [],");
        sb.AppendLine("      \"Enabled\": true,");
        sb.AppendLine("      \"ReadOnly\": false");
        sb.AppendLine("    },");

        // ---- 8-10. Soluti NO3, NH4, Urea ------------------------------------
        sb.AppendLine(SoluteJson("NO3", thickJ, layers.Select(l => l.NO3), nUnits) + ",");
        sb.AppendLine(SoluteJson("NH4", thickJ, layers.Select(l => l.NH4), nUnits) + ",");
        sb.AppendLine(SoluteJson("Urea", thickJ, urea, nUnits));

        sb.AppendLine("  ],");
        sb.AppendLine("  \"Enabled\": true,");
        sb.AppendLine("  \"ReadOnly\": false");
        sb.Append("}");

        return sb.ToString();
    }

    private static string SoluteJson(string name, string thickJ, IEnumerable<double> values, int units) =>
        "    {\n" +
        "      \"$type\": \"Models.Soils.Solute, Models\",\n" +
        $"      \"Name\": \"{name}\",\n" +
        $"      \"Thickness\": {thickJ},\n" +
        $"      \"InitialValues\": {ValJson(values)},\n" +
        $"      \"InitialValuesUnits\": {units},\n" +
        "      \"WaterTableConcentration\": 0.0,\n" +
        "      \"D0\": 0.0,\n" +
        "      \"Children\": [],\n" +
        "      \"Enabled\": true,\n" +
        "      \"ReadOnly\": false\n" +
        "    }";

    // ---- SoilCrop (figlio di Physical, per ogni coltura) ------------------

    private string BuildSoilCrop(string cropName, List<SoilLayer> layers, double[] airDry, SoilProfile profile)
    {
        int n = layers.Count;
        profile.CropParameters ??= new(StringComparer.OrdinalIgnoreCase);
        profile.CropParameters.TryGetValue(cropName, out var cp);

        double[] Pick(double[] given, string name, Func<int, double> fallback, string defaultText)
        {
            if (given != null)
            {
                if (given.Length != n)
                    throw new InvalidDataException($"soil_profile.CropParameters.{cropName}.{name}: {given.Length} valori per {n} strati.");
                return given;
            }
            Note($"{cropName} {defaultText}");
            return Enumerable.Range(0, n).Select(fallback).ToArray();
        }

        var ll = Pick(cp?.LL, "LL", i => layers[i].LL15, "LL = LL15");
        var kl = Pick(cp?.KL, "KL", i => KL(i, n), "KL = 0.07 → 0.04 con la profondità");
        var xf = Pick(cp?.XF, "XF", _ => 1.0, "XF = 1");

        for (int i = 0; i < n; i++)
        {
            if (ll[i] < airDry[i] - 1e-9 || ll[i] > layers[i].DUL + 1e-9)
                throw new InvalidDataException($"soil_profile: {cropName} LL strato {i + 1} = {ll[i]} fuori da [AirDry, DUL].");
            if (kl[i] < 0 || xf[i] < 0 || xf[i] > 1)
                throw new InvalidDataException($"soil_profile: {cropName} KL/XF strato {i + 1} non validi.");
        }

        return
            "        {\n" +
            "          \"$type\": \"Models.Soils.SoilCrop, Models\",\n" +
            $"          \"Name\": \"{cropName}Soil\",\n" +
            $"          \"LL\": {ValJson(ll)},\n" +
            $"          \"KL\": {ValJson(kl)},\n" +
            $"          \"XF\": {ValJson(xf)},\n" +
            "          \"Children\": [],\n" +
            "          \"Enabled\": true,\n" +
            "          \"ReadOnly\": false\n" +
            "        }";
    }

    // ---- Validazione ---------------------------------------------------------

    private static void Validate(List<SoilLayer> layers, double[] airDry, double[] sw)
    {
        for (int i = 0; i < layers.Count; i++)
        {
            var l = layers[i];
            string at = $"soil_profile strato {i + 1} ({l.DepthTop}-{l.DepthBottom} cm)";
            if (!(airDry[i] <= l.LL15 && l.LL15 <= l.DUL && l.DUL < l.SAT))
                throw new InvalidDataException($"{at}: richiesto AirDry <= LL15 <= DUL < SAT (AirDry={airDry[i]}, LL15={l.LL15}, DUL={l.DUL}, SAT={l.SAT}).");
            if (l.BD <= 0 || l.BD >= 2.65)
                throw new InvalidDataException($"{at}: BD fuori intervallo (0, 2.65): {l.BD}.");
            // Stesso vincolo verificato da APSIM: SAT <= porosità totale = 1 - BD/2.65
            double maxSat = 1.0 - l.BD / 2.65;
            if (l.SAT > maxSat + 1e-6)
                throw new InvalidDataException($"{at}: SAT = {l.SAT} supera la porosità 1 - BD/2.65 = {maxSat:F3} (BD = {l.BD}).");
            if (sw[i] < airDry[i] - 1e-9 || sw[i] > l.SAT + 1e-9)
                throw new InvalidDataException($"{at}: SW iniziale = {sw[i]} fuori da [AirDry, SAT].");
        }
    }

    // ---- Parametri derivati (valori predefiniti storici) --------------------

    private static double KL(int layerIndex, int totalLayers)
    {
        // Diminuisce con la profondita': 0.07 (sup) -> 0.04 (fondo)
        double frac = totalLayers > 1 ? (double)layerIndex / (totalLayers - 1) : 0.0;
        return 0.07 - frac * 0.03;
    }

    private static double EstimateFBiom(SoilLayer l) =>
        l.DepthTop < 15 ? 0.05 : l.DepthTop < 30 ? 0.02 : 0.01;

    private static double EstimateFInert(SoilLayer l) =>
        l.DepthTop < 15 ? 0.45 : l.DepthTop < 30 ? 0.60 : 0.90;

    // ---- Gestione valori predefiniti -----------------------------------------

    private double[] Layered(List<SoilLayer> layers, Func<SoilLayer, double?> given,
                             Func<SoilLayer, double> fallback, string defaultText)
    {
        if (layers.All(l => given(l).HasValue)) return layers.Select(l => given(l).Value).ToArray();
        if (layers.Any(l => given(l).HasValue))
            throw new InvalidDataException($"soil_profile: '{defaultText.Split(' ')[0]}' deve essere indicato per tutti gli strati oppure per nessuno.");
        Note(defaultText);
        return layers.Select(fallback).ToArray();
    }

    private double Default(string text, double value) { Note(text); return value; }
    private string DefaultText(string text, string value) { Note(text); return value; }

    private string Num(double? given, double fallback, string text) =>
        (given ?? Default(text, fallback)).ToString(Fmt, Inv);

    private void Note(string text)
    {
        if (!_defaults.Contains(text)) _defaults.Add(text);
    }

    // ---- Helpers JSON -------------------------------------------------------

    private static string ValJson(IEnumerable<double> values) =>
        "[\n        " +
        string.Join(",\n        ", values.Select(v => v.ToString(Fmt, Inv))) +
        "\n      ]";

    private static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
}
