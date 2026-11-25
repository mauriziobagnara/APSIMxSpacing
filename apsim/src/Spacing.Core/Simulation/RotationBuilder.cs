using Newtonsoft.Json;
using Spacing.Core.Adapters;
using Spacing.Core.Domain;

namespace Spacing.Core.Simulation;

/// <summary>
/// Costruisce il file .apsimx JSON per una SimulationUnit.
///
/// I Manager scripts usano la stessa struttura dei file APSIM originali:
///   - $type: "Models.Manager, Models"  (NON Models.Management.Manager)
///   - class Script : Model  dentro namespace Models {}
///   - Parameters array per i valori configurabili
///   - [Link(ByName=true)] per linkare la coltura giusta in rotazioni multi-crop
/// </summary>
public class RotationBuilder
{
    private readonly SoilAdapter _soilAdapter;
    private readonly string _outputDir;

    public RotationBuilder(SoilAdapter soilAdapter, string outputDir)
    {
        _soilAdapter = soilAdapter;
        _outputDir = outputDir;
        Directory.CreateDirectory(_outputDir);
    }

    /// <summary>
    /// Genera il file .apsimx per una SimulationUnit e restituisce il percorso assoluto.
    /// cultivarOverrides: dizionario "CropName" -> (parametro APSIM -> valore)
    ///   es. { "Sorghum": { "Phenology.TTEndJuvToFI.Target.FixedValue", 400.0 } }
    /// </summary>
    public string BuildApsimxFile(SimulationUnit unit, string weatherMetPath,
        Dictionary<string, Dictionary<string, double>> cultivarOverrides = null)
    {
        var startDate = new DateTime(unit.StartYear, 1, 1);
        var endDate   = new DateTime(unit.EndYear,   12, 31);

        var cropNames    = unit.Rotation.PlantNames();   // v0.09.10: anche consociate, senza ripetizioni
        var soilJson     = _soilAdapter.ToApsimJson(unit.SoilProfile, cropNames);
        var zoneChildren = BuildZoneChildren(unit.Rotation, soilJson, cultivarOverrides);

        // JsonConvert serializza il path con escaping corretto per backslash Windows
        var metPathJson = JsonConvert.ToString(weatherMetPath);

        var json =
            "{\n" +
            "  \"$type\": \"Models.Core.Simulations, Models\",\n" +
            "  \"Version\": 168,\n" +
            $"  \"Name\": \"Spacing_{EscapeId(unit.Id)}\",\n" +
            "  \"Children\": [\n" +
            "    {\n" +
            "      \"$type\": \"Models.Storage.DataStore, Models\",\n" +
            "      \"Name\": \"DataStore\",\n" +
            "      \"useFirebird\": false,\n" +
            "      \"CustomFileName\": null,\n" +
            "      \"Children\": [],\n" +
            "      \"Enabled\": true,\n" +
            "      \"ReadOnly\": false\n" +
            "    },\n" +
            "    {\n" +
            "      \"$type\": \"Models.Core.Simulation, Models\",\n" +
            $"      \"Name\": \"{EscapeId(unit.Id)}\",\n" +
            "      \"Children\": [\n" +
            "        {\n" +
            "          \"$type\": \"Models.Clock, Models\",\n" +
            "          \"Name\": \"Clock\",\n" +
            $"          \"Start\": \"{startDate:yyyy-MM-dd}T00:00:00\",\n" +
            $"          \"End\": \"{endDate:yyyy-MM-dd}T00:00:00\"\n" +
            "        },\n" +
            "        {\n" +
            "          \"$type\": \"Models.Summary, Models\",\n" +
            "          \"Name\": \"Summary\",\n" +
            "          \"Verbosity\": 100\n" +
            "        },\n" +
            "        {\n" +
            "          \"$type\": \"Models.Climate.Weather, Models\",\n" +
            "          \"Name\": \"Weather\",\n" +
            $"          \"FileName\": {metPathJson}\n" +
            "        },\n" +
            // SoilArbitrator: richiesto da APSIM NG per la gestione water/N uptake delle piante.
            // Senza di esso il plant node non può interagire con il suolo → crescita bloccata.
            "        {\n" +
            "          \"$type\": \"Models.Soils.Arbitrator.SoilArbitrator, Models\",\n" +
            "          \"Name\": \"SoilArbitrator\",\n" +
            "          \"Children\": [],\n" +
            "          \"Enabled\": true,\n" +
            "          \"ReadOnly\": false\n" +
            "        },\n" +
            "        {\n" +
            "          \"$type\": \"Models.MicroClimate, Models\",\n" +
            "          \"Name\": \"MicroClimate\",\n" +
            "          \"a_interception\": 0.0,\n" +
            "          \"b_interception\": 1.0,\n" +
            "          \"c_interception\": 0.0,\n" +
            "          \"d_interception\": 0.0,\n" +
            "          \"SoilHeatFluxFraction\": 0.4,\n" +
            "          \"NightInterceptionFraction\": 0.5,\n" +
            "          \"ReferenceHeight\": 2.0\n" +
            "        },\n" +
            "        {\n" +
            "          \"$type\": \"Models.Core.Zone, Models\",\n" +
            "          \"Name\": \"Field\",\n" +
            "          \"Area\": 1.0,\n" +
            "          \"Children\": [\n" +
            "            " + zoneChildren + "\n" +
            "          ]\n" +
            "        }\n" +
            "      ]\n" +
            "    }\n" +
            "  ]\n" +
            "}";

        var fileName = $"spacing_{EscapeId(unit.Id)}.apsimx";
        var filePath = Path.Combine(_outputDir, fileName);
        File.WriteAllText(filePath, json);
        return filePath;
    }

    // -------------------------------------------------------------------------
    // Children della Zone
    //
    // v0.09.10: una coltura può comparire più volte nella sequenza (es. Wheat–Maize–Wheat) e
    // ogni slot può avere colture consociate. I nodi Plant sono uno per modello APSIM; tutta la
    // gestione per slot (semina, fertilizzazione, irrigazione, lavorazioni, apporti organici,
    // terminazione, asportazione residui) è eseguita dal Manager Rotation, che sa quale slot
    // occupa il campo. Fino alla v0.09.09 fertilizzazione e irrigazione erano Manager separati
    // per coltura (Fertilise_*, Irrigate_*), legati al nome della coltura e quindi ambigui con
    // colture ripetute.
    // -------------------------------------------------------------------------

    private string BuildZoneChildren(CropRotation rotation, string soilJson,
        Dictionary<string, Dictionary<string, double>> cultivarOverrides = null)
    {
        var parts = new List<string>
        {
            soilJson,
            BuildSurfaceOrganicMatterNode(rotation.InitialResidue ?? new InitialSurfaceResidue()),
            BuildIrrigationNode(),
            BuildFertiliserNode()
        };

        var members = BuildMembers(rotation, cultivarOverrides, out var cultivarNodes);
        foreach (var plant in rotation.PlantNames())
        {
            cultivarNodes.TryGetValue(plant, out var nodes);
            parts.Add(BuildPlantNode(plant, nodes ?? new List<(string, string, Dictionary<string, double>)>()));
        }

        parts.Add(BuildRotationManager(rotation, members));
        parts.Add(BuildReport(rotation));

        return string.Join(",\n            ", parts);
    }

    /// <summary>v0.09.10: una coltura seminata in uno slot (principale o consociata).</summary>
    private sealed record SlotMember(int Slot, string Plant, string Cultivar, double Population, double Depth,
        double RowSpacing, bool Main, int PerennialYears, string PerennialHarvestDate,
        string TermTrigger, int TermDays, string TermDate, string TermStage);

    /// <summary>
    /// Membri di ogni slot e cultivar da creare. Per ogni modello Plant, ogni combinazione
    /// distinta (cultivar di base, override) produce un nodo Cultivar: il primo si chiama
    /// "{Crop}_cal" (come fino alla v0.09.09), i successivi "{Crop}_cal2", "{Crop}_cal3", ...
    /// Gli override di calibrazione (cultivarOverrides, per nome di coltura) si applicano a tutti
    /// gli slot della coltura.
    /// </summary>
    private static List<SlotMember> BuildMembers(CropRotation rotation,
        Dictionary<string, Dictionary<string, double>> cultivarOverrides,
        out Dictionary<string, List<(string calName, string baseCultivar, Dictionary<string, double> overrides)>> cultivarNodes)
    {
        var nodes = new Dictionary<string, List<(string, string, Dictionary<string, double>)>>(StringComparer.OrdinalIgnoreCase);
        var inv = System.Globalization.CultureInfo.InvariantCulture;

        string Resolve(string plant, string cultivar, Dictionary<string, double> own)
        {
            // v0.09.10: il cultivar di base deve esistere nella risorsa APSIM della coltura
            // (prima un nome errato emergeva solo durante la simulazione, con codice di uscita 2)
            var requested = cultivar ?? DefaultCultivar(plant);
            if (!CultivarLibrary.Exists(plant, requested))
                throw new InvalidDataException($"{plant}: cultivar '{requested}' non definito nella risorsa APSIM della coltura.");
            var effective = new Dictionary<string, double>(own ?? new(), StringComparer.OrdinalIgnoreCase);
            if (cultivarOverrides != null && cultivarOverrides.TryGetValue(plant, out var cal) && cal != null)
                foreach (var kv in cal) effective[kv.Key] = kv.Value;
            var baseCultivar = cultivar ?? DefaultCultivar(plant);
            if (effective.Count == 0) return baseCultivar;
            if (!nodes.TryGetValue(plant, out var list)) nodes[plant] = list = new();
            string Key(string b, Dictionary<string, double> o) =>
                b + "|" + string.Join(";", o.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Key}={k.Value.ToString("R", inv)}"));
            var key = Key(baseCultivar, effective);
            foreach (var (name, b, o) in list)
                if (Key(b, o) == key) return name;
            var calName = list.Count == 0 ? $"{plant}_cal" : $"{plant}_cal{list.Count + 1}";
            list.Add((calName, baseCultivar, effective));
            return calName;
        }

        var members = new List<SlotMember>();
        for (int s = 0; s < rotation.Crops.Count; s++)
        {
            var c = rotation.Crops[s];
            var m = c.Management;
            int years = 0; string perDate = "";
            if (c.Perennial != null)
            {
                if (c.Perennial.Years < 1) throw new InvalidDataException($"{c.CropName}: perennial.years deve essere >= 1.");
                years = c.Perennial.Years;
                if (string.IsNullOrWhiteSpace(c.Perennial.HarvestDate))
                    throw new InvalidDataException($"{c.CropName}: perennial.harvest_date è obbligatoria (data d-mmm della raccolta annuale).");
                perDate = AgronomicAssumptions.NormaliseDayMonth(c.Perennial.HarvestDate, $"{c.CropName}: perennial.harvest_date");
                if (ApsimResources.YieldOrgan(c.CropName) == null)
                    throw new InvalidDataException($"{c.CropName}: il modello APSIM non ha un organo raccolto (Grain o organo riproduttivo).");
            }
            string tTrig = "", tDate = "", tStage = ""; int tDays = 0;
            if (c.Termination != null)
            {
                if (c.Perennial != null) throw new InvalidDataException($"{c.CropName}: termination e perennial non possono essere usati insieme.");
                tTrig = NormaliseTrigger(c.Termination.Trigger, c.CropName, "termination", "Date", "DaysAfterSowing", "Stage");
                if (tTrig == "Date") tDate = AgronomicAssumptions.NormaliseDayMonth(c.Termination.Date, $"{c.CropName}: termination.date");
                if (tTrig == "Stage") tStage = NormaliseStage(c.CropName, c.Termination.Stage);
                if (tTrig == "DaysAfterSowing")
                {
                    if (c.Termination.Days < 1) throw new InvalidDataException($"{c.CropName}: termination.days deve essere >= 1.");
                    tDays = c.Termination.Days;
                }
            }
            members.Add(new SlotMember(s, c.CropName, Resolve(c.CropName, m.Cultivar, c.ParameterOverrides),
                m.SowingDensity, m.SowingDepth, m.RowSpacing, true, years, perDate, tTrig, tDays, tDate, tStage));
            if (c.Intercrop == null) continue;
            foreach (var ic in c.Intercrop)
            {
                if (string.IsNullOrWhiteSpace(ic.CropName))
                    throw new InvalidDataException($"{c.CropName}: coltura consociata senza nome.");
                if (string.Equals(ic.CropName, c.CropName, StringComparison.OrdinalIgnoreCase) ||
                    c.Intercrop.Count(o => string.Equals(o.CropName, ic.CropName, StringComparison.OrdinalIgnoreCase)) > 1)
                    throw new InvalidDataException($"{c.CropName}: la consociazione contiene due volte {ic.CropName}; ogni modello può essere in campo una sola volta.");
                if (ic.SowingDensity <= 0 || ic.SowingDepth <= 0 || ic.RowSpacing <= 0)
                    throw new InvalidDataException($"{c.CropName}: consociata {ic.CropName} con densità, profondità o interfila non positive.");
                members.Add(new SlotMember(s, ic.CropName, Resolve(ic.CropName, ic.Cultivar, ic.ParameterOverrides),
                    ic.SowingDensity, ic.SowingDepth, ic.RowSpacing, false, years, perDate, tTrig, tDays, tDate, tStage));
            }
        }
        cultivarNodes = nodes;
        return members;
    }

    // -------------------------------------------------------------------------
    // Nodi infrastruttura
    // -------------------------------------------------------------------------

    private static string BuildPlantNode(string cropName,
        List<(string calName, string baseCultivar, Dictionary<string, double> overrides)> cultivars)
    {
        string childrenJson = "[]";

        if (cultivars.Count > 0)
        {
            // v0.09.06: il cultivar "_cal" parte dai comandi del cultivar di base (es. Hartog,
            // B_110, Generic_MG1) letti dal file risorsa APSIM; gli override seguono e, essendo
            // applicati dopo, sostituiscono il valore di base dello stesso parametro.
            //
            // Formato APSIM Cultivar Command: "[SubModello].percorso.al.parametro = valore",
            // es. "[Phenology].Juvenile.Target.FixedValue = 250". Le chiavi degli override
            // ("SubModello.percorso") sono spezzate al primo punto per ottenere il formato con [].
            // v0.09.10: più nodi Cultivar per la stessa coltura quando gli slot usano cultivar o
            // override diversi.
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var nodes = cultivars.Select(cv =>
            {
                var baseCommands = CultivarLibrary.GetCommands(cropName, cv.baseCultivar);
                var commands = cv.overrides
                    .Select(kv =>
                    {
                        var dot = kv.Key.IndexOf('.');
                        var apsimPath = dot > 0
                            ? $"[{kv.Key[..dot]}].{kv.Key[(dot + 1)..]}"
                            : $"[{kv.Key}]";
                        return JsonConvert.ToString(
                            $"{apsimPath} = {kv.Value.ToString("G6", inv)}");
                    })
                    .ToList();
                commands = baseCommands.Select(c => JsonConvert.ToString(c)).Concat(commands).ToList();
                var cmdArray = "[" + string.Join(", ", commands) + "]";
                return
                    "  {\n" +
                    "    \"$type\": \"Models.PMF.Cultivar, Models\",\n" +
                    $"    \"Name\": \"{cv.calName}\",\n" +
                    "    \"ResourceName\": null,\n" +
                    $"    \"Command\": {cmdArray},\n" +
                    "    \"Children\": [],\n" +
                    "    \"Enabled\": true,\n" +
                    "    \"ReadOnly\": false\n" +
                    "  }";
            });
            childrenJson = "[\n" + string.Join(",\n", nodes) + "\n]";
        }

        return
            "{\n" +
            "  \"$type\": \"Models.PMF.Plant, Models\",\n" +
            $"  \"Name\": \"{cropName}\",\n" +
            $"  \"ResourceName\": \"{cropName}\",\n" +
            $"  \"Children\": {childrenJson}\n" +
            "}";
    }

    private static string BuildIrrigationNode() =>
        "{\n" +
        "  \"$type\": \"Models.Irrigation, Models\",\n" +
        "  \"Name\": \"Irrigation\",\n" +
        "  \"Children\": []\n" +
        "}";

    private static string BuildFertiliserNode() =>
        "{\n" +
        "  \"$type\": \"Models.Fertiliser, Models\",\n" +
        "  \"Name\": \"Fertiliser\",\n" +
        "  \"ResourceName\": \"Fertiliser\",\n" +
        "  \"Children\": []\n" +
        "}";

    // v0.09.09: residuo superficiale iniziale dalla richiesta (surface_residue); i valori
    // predefiniti (wheat_stubble, wheat, 500 kg/ha, C:N 80) sono quelli fissi fino alla v0.09.08.
    private static string BuildSurfaceOrganicMatterNode(InitialSurfaceResidue r)
    {
        ValidateInitialResidue(r);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string F(double v) => v.ToString("0.0###############", inv);
        return
        "{\n" +
        "  \"$type\": \"Models.Surface.SurfaceOrganicMatter, Models\",\n" +
        "  \"Name\": \"SurfaceOrganicMatter\",\n" +
        "  \"ResourceName\": \"SurfaceOrganicMatter\",\n" +
        $"  \"InitialResidueName\": {JsonConvert.ToString(r.Name)},\n" +
        $"  \"InitialResidueType\": {JsonConvert.ToString(r.Type)},\n" +
        $"  \"InitialResidueMass\": {F(r.MassKgHa)},\n" +
        $"  \"InitialStandingFraction\": {F(r.StandingFraction)},\n" +
        $"  \"InitialCPR\": {F(r.CPRatio)},\n" +
        $"  \"InitialCNR\": {F(r.CNRatio)},\n" +
        "  \"Children\": []\n" +
        "}";
    }

    private static void ValidateInitialResidue(InitialSurfaceResidue r)
    {
        if (string.IsNullOrWhiteSpace(r.Name))
            throw new InvalidDataException("surface_residue.name mancante.");
        if (!ApsimResources.ResidueTypes().Contains(r.Type))
            throw new InvalidDataException(
                $"surface_residue.type '{r.Type}' non definito in APSIM SurfaceOrganicMatter. Disponibili: {string.Join(", ", ApsimResources.ResidueTypes())}.");
        if (r.MassKgHa < 0 || r.StandingFraction < 0 || r.StandingFraction > 1 || r.CPRatio < 0 || r.CNRatio <= 0)
            throw new InvalidDataException(
                $"surface_residue non valido: mass_kg_ha >= 0, standing_fraction 0-1, cp_ratio >= 0, cn_ratio > 0 (ricevuto mass={r.MassKgHa}, standing={r.StandingFraction}, cp={r.CPRatio}, cn={r.CNRatio}).");
    }

    /// <summary>
    /// v0.09.09 — Validazione completa della gestione prima della simulazione (chiamata da
    /// Spacing.Tool2 alla lettura della richiesta, per uscire con codice 3 e un messaggio chiaro).
    /// v0.09.10: anche slot, consociazioni, colture di copertura e poliennali, regole di semina,
    /// irrigazioni a calendario e variabili di output.
    /// </summary>
    public static void Validate(CropRotation rotation)
    {
        ValidateInitialResidue(rotation.InitialResidue ?? new InitialSurfaceResidue());
        if (rotation.Crops == null || rotation.Crops.Count == 0)
            throw new InvalidDataException("La rotazione non contiene colture.");
        _ = BuildMembers(rotation, null, out _);
        _ = BuildRotationOperations(rotation);
        for (int s = 0; s < rotation.Crops.Count; s++) _ = SlotSowing(rotation.Crops[s]);
        foreach (var c in rotation.Crops)
        {
            if (c.ResidueRemoval != null)
                _ = NormaliseResidueRemoval(c);
            if (c.Management.AutoIrrigate)
                _ = IrrigationWindow(c);
        }
        ValidateReportSpec(rotation.Report);
    }

    private static string NormaliseTrigger(string trigger, string crop, string what, params string[] allowed)
    {
        var t = (trigger ?? "").Trim();
        var match = allowed.FirstOrDefault(a => a.Equals(t, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new InvalidDataException(
            $"{crop}: trigger di {what} non supportato '{trigger}' (usare {string.Join(", ", allowed)}).");
    }

    /// <summary>v0.09.09: nome dello stadio validato sulle fasi del modello APSIM della coltura.</summary>
    private static string NormaliseStage(string cropName, string stage)
    {
        var names = ApsimResources.StageNames(cropName);
        var match = names.FirstOrDefault(n => string.Equals(n, stage?.Trim(), StringComparison.OrdinalIgnoreCase));
        return match ?? throw new InvalidDataException(
            $"{cropName}: stadio fenologico '{stage}' non definito nel modello APSIM. Disponibili: {string.Join(", ", names)}.");
    }

    private static (double fraction, string method) NormaliseResidueRemoval(RotationCrop c)
    {
        var r = c.ResidueRemoval;
        if (r == null) return (0, "");
        if (r.Fraction < 0 || r.Fraction > 1)
            throw new InvalidDataException($"{c.CropName}: residue_removal.fraction deve essere tra 0 e 1.");
        var method = NormaliseTrigger(r.Method ?? "removal", c.CropName, "asportazione residui (method)", "removal", "burn");
        return (r.Fraction, method);
    }

    private static (string start, string end) IrrigationWindow(RotationCrop c)
    {
        var m = c.Management;
        var w = (m.IrrigationWindowStart, m.IrrigationWindowEnd) switch
        {
            ({ } s, { } e) => (s, e),
            _              => SowingWindow(c.CropName)
        };
        if (m.IrrigationThreshold < 0 || m.IrrigationThreshold > 1 || m.IrrigationTarget < 0 || m.IrrigationTarget > 1 || m.MaxIrrigationMm < 0)
            throw new InvalidDataException($"{c.CropName}: parametri di irrigazione automatica non validi.");
        return w;
    }

    /// <summary>
    /// v0.09.10: finestra di semina dello slot e regola. Con FixedSowingDate la finestra è il
    /// solo giorno indicato e le condizioni non si applicano.
    /// </summary>
    private static (string start, string end, SowingRule rule) SlotSowing(RotationCrop c)
    {
        var m = c.Management;
        if (!string.IsNullOrWhiteSpace(m.FixedSowingDate))
        {
            var d = AgronomicAssumptions.NormaliseDayMonth(m.FixedSowingDate, $"{c.CropName}: sowing_date");
            return (d, d, null);
        }
        var (s, e) = (m.SowingWindowStart, m.SowingWindowEnd) switch
        {
            ({ } a, { } b) => (a, b),
            _              => SowingWindow(c.CropName)
        };
        var r = m.SowingRule;
        if (r != null)
        {
            if (r.MinEswMm < 0 || r.EswDepthMm < 0 || r.MinRainMm < 0 || r.RainDays < 1 || r.RainDays > 60 ||
                r.TempDays < 1 || r.TempDays > 60)
                throw new InvalidDataException($"{c.CropName}: sowing_rule non valida (valori >= 0; rain_days e temp_days tra 1 e 60).");
        }
        return (s, e, r);
    }

    // -------------------------------------------------------------------------
    // Operazioni di rotazione (v0.09.09; v0.09.10 anche fertilizzazioni e irrigazioni)
    //
    // Ogni operazione appartiene a uno slot della sequenza e viene eseguita dal Manager Rotation
    // al verificarsi del suo trigger:
    //   Sowing                   : il giorno della semina (organico e lavorazione prima della
    //                              semina; fertilizzazione e irrigazione subito dopo)
    //   DaysAfterSowing          : N giorni dopo la semina (coltura in campo)
    //   Date                     : alla data d-mmm, dalla fine della coltura precedente
    //                              (o dall'inizio della simulazione) alla fine dello slot
    //   DaysAfterPreviousHarvest : N giorni dopo la fine dello slot precedente
    //   Stage                    : quando la coltura principale dello slot raggiunge lo stadio
    //                              (fertilizzazione e irrigazione); applicato il giorno dopo
    // Nello stesso giorno l'ordine è: apporti organici, lavorazioni, fertilizzazioni, irrigazioni.
    // Un'operazione non eseguita entro la fine dello slot è segnalata nel Summary (Warning).
    // v0.09.10: anche le fertilizzazioni Date/Stage seguono questa stagione (in v0.09.09 una
    // fertilizzazione Date richiedeva la coltura in campo).
    // -------------------------------------------------------------------------

    private sealed record RotationOperation(int Slot, string Kind, string Trigger, int Days, string Date, string Stage,
        double N, double Mass, string Type, double F, double D, double CnRed, double CnRain, double Amount, double NFrac);

    private static readonly string[] FertiliserTriggers = { "Sowing", "DaysAfterSowing", "Date", "Stage", "DaysAfterPreviousHarvest" };

    private static List<RotationOperation> BuildRotationOperations(CropRotation rotation)
    {
        var ops = new List<RotationOperation>();
        var crops = rotation.Crops;
        // 1. apporti organici
        for (int i = 0; i < crops.Count; i++)
        {
            var c = crops[i];
            var m = c.Management;
            bool listHasSowing = m.OrganicApplications?.Any(a => AgronomicAssumptions.NormaliseOperationTrigger(a.Trigger, c.CropName) == "Sowing" && a.AmountKgNHa > 0) ?? false;
            var apps = new List<OrganicApplication>();
            if (m.NitrogenOrganicKgHa > 0 && !listHasSowing)
                apps.Add(new OrganicApplication { Trigger = "Sowing", AmountKgNHa = m.NitrogenOrganicKgHa });
            if (m.OrganicApplications != null) apps.AddRange(m.OrganicApplications);
            foreach (var a in apps)
            {
                if (a.AmountKgNHa < 0)
                    throw new InvalidDataException($"{c.CropName}: apporto organico con amount_kg_n_ha negativo.");
                if (a.AmountKgNHa == 0) continue;
                var trig = AgronomicAssumptions.NormaliseOperationTrigger(a.Trigger, c.CropName);
                var (days, date) = AgronomicAssumptions.OperationTiming(trig, a.Days, a.Date, c.CropName);
                var type = a.ResidueType ?? m.OrganicResidueType ?? AgronomicAssumptions.DefaultOrganicResidueType;
                var cn = a.CNRatio ?? m.OrganicCNRatio ?? AgronomicAssumptions.DefaultOrganicCNRatio;
                var mass = AgronomicAssumptions.OrganicMass(a.AmountKgNHa, cn, type);
                ops.Add(new RotationOperation(i, "organic", trig, days, date, "", a.AmountKgNHa, mass, type, 0, 0, 0, 0, 0, 0));
            }
        }
        // 2. lavorazioni
        for (int i = 0; i < crops.Count; i++)
        {
            var c = crops[i];
            var m = c.Management;
            if (m.TillageOperations == null)
            {
                var t = AgronomicAssumptions.ResolveTillage(m);
                ops.Add(new RotationOperation(i, "tillage", "Sowing", 0, "", "", 0, 0, m.TillageType ?? "conventional",
                    t.IncorporationFraction, t.DepthMm, t.CnReduction, t.CnRain, 0, 0));
                continue;
            }
            foreach (var op in m.TillageOperations)
            {
                var t = AgronomicAssumptions.ResolveTillage(op);
                var trig = AgronomicAssumptions.NormaliseOperationTrigger(op.Trigger, c.CropName);
                var (days, date) = AgronomicAssumptions.OperationTiming(trig, op.Days, op.Date, c.CropName);
                ops.Add(new RotationOperation(i, "tillage", trig, days, date, "", 0, 0, op.Type ?? "conventional",
                    t.IncorporationFraction, t.DepthMm, t.CnReduction, t.CnRain, 0, 0));
            }
        }
        // 3. fertilizzazioni minerali
        // v0.09.06: NitrogenMineralKgHa è la dose di fondo alla semina e si somma alle applicazioni
        // frazionate, salvo che queste contengano già un trigger "Sowing" (evita il doppio conteggio).
        // v0.09.09: dose in kg N/ha, Fertiliser.Apply riceve la quantità di prodotto (N / frazione N).
        for (int i = 0; i < crops.Count; i++)
        {
            var c = crops[i];
            var m = c.Management;
            var apps = new List<FertiliserApplication>();
            bool splitHasSowing = m.SplitFertiliser?.Any(a => string.Equals(a.Trigger, "Sowing", StringComparison.OrdinalIgnoreCase) && a.AmountKgNHa > 0) ?? false;
            if (m.NitrogenMineralKgHa > 0 && !splitHasSowing)
                apps.Add(new() { Trigger = "Sowing", AmountKgNHa = m.NitrogenMineralKgHa,
                                 FertType = m.BasalFertiliserType ?? "UreaN", DepthMm = m.BasalFertiliserDepthMm });
            if (m.SplitFertiliser != null) apps.AddRange(m.SplitFertiliser);
            foreach (var app in apps)
            {
                if (app.AmountKgNHa < 0)
                    throw new InvalidDataException($"{c.CropName}: dose di fertilizzante negativa.");
                if (app.DepthMm < 0)
                    throw new InvalidDataException($"{c.CropName}: profondità di fertilizzazione negativa.");
                if (app.AmountKgNHa == 0) continue;
                var trig = NormaliseTrigger(app.Trigger, c.CropName, "fertilizzazione", FertiliserTriggers);
                var ftype = app.FertType ?? "UreaN";
                var nFrac = ApsimResources.FertiliserNFraction(ftype);
                int days = 0; string date = "", stage = "";
                if (trig == "DaysAfterSowing" || trig == "DaysAfterPreviousHarvest")
                {
                    if (app.DaysAfterSowing < 0) throw new InvalidDataException($"{c.CropName}: days_after_sowing negativo.");
                    days = app.DaysAfterSowing;
                }
                if (trig == "Date") date = AgronomicAssumptions.NormaliseDayMonth(app.Date, $"{c.CropName}: fertilizzazione, date");
                if (trig == "Stage") stage = NormaliseStage(c.CropName, app.Stage);
                ops.Add(new RotationOperation(i, "fertiliser", trig, days, date, stage, app.AmountKgNHa, 0, ftype,
                    0, app.DepthMm, 0, 0, app.AmountKgNHa / nFrac, nFrac));
            }
        }
        // 4. irrigazioni a calendario (v0.09.10)
        for (int i = 0; i < crops.Count; i++)
        {
            var c = crops[i];
            if (c.Management.IrrigationSchedule == null) continue;
            foreach (var ev in c.Management.IrrigationSchedule)
            {
                if (ev.AmountMm <= 0) throw new InvalidDataException($"{c.CropName}: irrigation_schedule con amount_mm <= 0.");
                var trig = NormaliseTrigger(ev.Trigger, c.CropName, "irrigazione", FertiliserTriggers);
                int days = 0; string date = "", stage = "";
                if (trig == "DaysAfterSowing" || trig == "DaysAfterPreviousHarvest")
                {
                    if (ev.Days < 0) throw new InvalidDataException($"{c.CropName}: irrigation_schedule con days negativo.");
                    days = ev.Days;
                }
                if (trig == "Date") date = AgronomicAssumptions.NormaliseDayMonth(ev.Date, $"{c.CropName}: irrigazione, date");
                if (trig == "Stage") stage = NormaliseStage(c.CropName, ev.Stage);
                ops.Add(new RotationOperation(i, "irrigation", trig, days, date, stage, 0, 0, "", 0, 0, 0, 0, ev.AmountMm, 0));
            }
        }
        return ops;
    }

    // -------------------------------------------------------------------------
    // Manager di rotazione — v0.09.06, esteso in v0.09.07–v0.09.10
    //
    // Le colture (slot) sono seminate nell'ordine della richiesta, una alla volta, alla prima
    // data utile della finestra di semina dopo la fine dello slot precedente; la sequenza si
    // ripete per Cycles cicli. v0.09.10:
    //   • una coltura può comparire in più slot; ogni slot ha la sua gestione;
    //   • semina a data fissa, o nella finestra con condizioni di acqua estraibile, pioggia
    //     cumulata e temperatura del suolo (con eventuale semina forzata a fine finestra);
    //   • consociazioni: le colture consociate sono seminate con la principale e terminano
    //     ciascuna per conto proprio; lo slot finisce quando sono terminate tutte;
    //   • colture di copertura: chiuse con EndCrop (senza raccolta) alla data, ai giorni dalla
    //     semina o allo stadio indicati (EndReason = terminated);
    //   • colture poliennali: restano in campo Years anni con una raccolta all'anno;
    //   • asportazione/bruciatura dei residui alla fine dello slot;
    //   • fertilizzazioni, irrigazione automatica e irrigazioni a calendario eseguite qui.
    // Fine di una coltura (v0.09.08), un evento CropEnded per ogni fine:
    //   harvested : matura (o raccolta annuale di una poliennale)
    //   failed    : coltura già terminata da APSIM (es. gelo) → resa 0, la rotazione prosegue
    //   stalled   : Phenology.Stage fermo per StallDays giorni (solo annuali)
    //   max_days  : in campo da più di MaxCropDays giorni (solo annuali)
    //   terminated: coltura di copertura terminata;  perennial_end: fine del ciclo poliennale
    // -------------------------------------------------------------------------

    private const string RotationScriptTemplate = """
using APSIM.Shared.Utilities;
using Models.PMF;
using Models.Core;
using Models.Soils;
using Models.Interfaces;
using System;
using System.Linq;

namespace Models
{
    [Serializable]
    public class Script : Model
    {
        [Link] private Clock Clock;
        [Link] private Summary Summary;
        [Link] private Zone Zone;
        [Link] private Models.Climate.Weather Weather;
        [Link] private Fertiliser Fertiliser;
        [Link] private Irrigation Irrigation;
        [Link] private Models.Surface.SurfaceOrganicMatter SurfaceOM;
        [Link] private Models.WaterModel.WaterBalance SoilWater;
@@PLANTFIELDS@@

        [Description("Number of rotation cycles to simulate")]
        public int Cycles { get; set; }

        [Description("Maximum days a crop may occupy the field before a forced end")]
        public int MaxCropDays { get; set; }

        [Description("Consecutive days without phenological progress before a crop is ended as stalled")]
        public int StallDays { get; set; }

        // Nomi degli stadi fenologici, passati come parametri (separati da '|') e non come
        // stringhe nel codice: il convertitore di file APSIM (UpgradeToVersion186) rinomina le
        // stringhe "Flowering", "FlagLeaf", "Maturity", ... nel codice dei Manager che citano
        // Wheat, e cambierebbe gli stadi richiesti per le altre colture.
        [Description("Stage names of the stage-triggered operations, separated by |")]
        public string OpStages { get; set; }

        [Description("Stage names of the stage-triggered terminations, separated by |")]
        public string TermStages { get; set; }
        private string[] opStage;
        private string[] mTermStage;

        /// <summary>Raised once for every crop end (harvested, failed, stalled, max_days, terminated, perennial_end).</summary>
        public event EventHandler CropEnded;

@@DATA@@
        private Plant[] plants;
        private int slot = 0;
        private bool sown = false;
        private bool[] active;
        private DateTime[] lastHarvest;
        private double[] lastStage;
        private int[] daysWithoutProgress;
        private bool[] opDone;
        private DateTime seasonStart = DateTime.MinValue;
        private double[] rainHistory = new double[60];
        private double[] tempHistory = new double[60];
        private int historyDays = 0;
        private ISoilTemperature soilTemperature;
        private bool tempWarned = false;

        /// <summary>Main crop occupying the field (empty when fallow).</summary>
        public string CurrentCrop { get { return sown ? names[slot] : ""; } }
        /// <summary>Rotation slot (1-based) occupying the field, 0 when fallow.</summary>
        public int CurrentSlot { get { return sown ? slot + 1 : 0; } }
        /// <summary>Next crop to be sown (empty when the rotation is complete).</summary>
        public string NextCrop { get { return !sown && CompletedCycles < Cycles ? names[slot] : ""; } }
        /// <summary>Crop being harvested (valid during the CropEnded event).</summary>
        public string HarvestedCrop { get; private set; } = "";
        /// <summary>Rotation slot (1-based) of the crop being harvested (valid during the CropEnded event).</summary>
        public int HarvestedSlot { get; private set; }
        /// <summary>Sowing date of the current or last slot.</summary>
        public DateTime LastSowingDate { get; private set; }
        /// <summary>1 if the last crop did not end with a harvest, a termination or the end of a perennial cycle.</summary>
        public int ForcedEnd { get; private set; }
        /// <summary>Reason of the last crop end.</summary>
        public string EndReason { get; private set; } = "";
        /// <summary>Organic N applied today (kg N/ha).</summary>
        public double OrganicNToday { get; private set; }
        /// <summary>Fraction of surface residues incorporated by tillage today.</summary>
        public double TillageIncorporatedToday { get; private set; }
        /// <summary>Mineral N applied today with fertiliser (kg N/ha = product x N fraction of the type).</summary>
        public double MineralNToday { get; private set; }
        /// <summary>Surface residue removed or burnt today (kg/ha).</summary>
        public double ResidueRemovedToday { get; private set; }
        /// <summary>Completed rotation cycles.</summary>
        public int CompletedCycles { get; private set; }

        [EventSubscribe("StartOfSimulation")]
        private void OnStartOfSimulation(object sender, EventArgs e)
        {
            plants = new Plant[] { @@PLANTLIST@@ };
            slot = 0; sown = false; CompletedCycles = 0; HarvestedCrop = ""; ForcedEnd = 0;
            active = new bool[mPlant.Length];
            lastHarvest = new DateTime[mPlant.Length];
            lastStage = new double[mPlant.Length];
            daysWithoutProgress = new int[mPlant.Length];
            opDone = new bool[opSlot.Length]; seasonStart = DateTime.MinValue;
            opStage = (OpStages ?? "").Split('|');
            mTermStage = (TermStages ?? "").Split('|');
            if (opStage.Length != opSlot.Length || mTermStage.Length != mPlant.Length)
                throw new Exception("Rotation: stage parameters do not match the operations");
        }

        [EventSubscribe("StartOfDay")]
        private void OnStartOfDay(object sender, EventArgs e)
        {
            OrganicNToday = 0; TillageIncorporatedToday = 0; MineralNToday = 0; ResidueRemovedToday = 0;
        }

        [EventSubscribe("Fertilised")]
        private void OnFertilised(object sender, FertiliserApplicationType data)
        {
            int k = Array.IndexOf(fertTypes, data.FertiliserType);
            if (k >= 0) MineralNToday += data.Amount * fertFrac[k];
        }

        private Plant MainPlant(int s)
        {
            for (int m = 0; m < mPlant.Length; m++) if (mSlot[m] == s && mMain[m]) return plants[mPlant[m]];
            return null;
        }

        private bool AnyAlive()
        {
            for (int m = 0; m < mPlant.Length; m++) if (active[m] && plants[mPlant[m]].IsAlive) return true;
            return false;
        }

        /// <summary>Executes rotation operation i for the current slot.</summary>
        private void RunOperation(int i)
        {
            string when = opTrig[i] == "Sowing" ? "before" : "for";
            if (opKind[i] == "organic")
            {
                SurfaceOM.Add(opMass[i], opN[i], 0, opType[i], opType[i] + "_" + names[slot]);
                OrganicNToday += opN[i];
                Summary.WriteMessage(this, $"Rotation: organic N {opN[i]} kg N/ha as {opMass[i]:F0} kg/ha {opType[i]} {when} {names[slot]}", MessageType.Diagnostic);
            }
            else if (opKind[i] == "tillage")
            {
                if (opF[i] > 0)
                {
                    SurfaceOM.Incorporate(opF[i], opD[i]);
                    TillageIncorporatedToday = Math.Max(TillageIncorporatedToday, opF[i]);
                }
                if (opCnRed[i] > 0 && opCnRain[i] > 0)
                    SoilWater.Tillage(new Models.Soils.TillageType { Name = opType[i], f_incorp = opF[i], tillage_depth = opD[i], cn_red = (int)Math.Round(opCnRed[i]), cn_rain = (int)Math.Round(opCnRain[i]) });
                Summary.WriteMessage(this, $"Rotation: tillage {opType[i]} {when} {names[slot]} (incorporated {opF[i]:P0} to {opD[i]} mm, CN2 -{opCnRed[i]} for {opCnRain[i]} mm rain)", MessageType.Diagnostic);
            }
            else if (opKind[i] == "fertiliser")
            {
                Fertiliser.Apply(amount: opAmount[i], type: opType[i], depth: opD[i]);
                Summary.WriteMessage(this, $"Rotation: N {names[slot]} ({opTrig[i]} {opDate[i]}{opStage[i]}{(opDays[i] > 0 ? opDays[i].ToString() : "")}): {opN[i]:F1} kg N/ha as {opAmount[i]:F1} kg/ha {opType[i]} at {opD[i]} mm", MessageType.Diagnostic);
            }
            else if (opKind[i] == "irrigation")
            {
                Irrigation.Apply(opAmount[i]);
                Summary.WriteMessage(this, $"Rotation: scheduled irrigation {names[slot]} ({opTrig[i]} {opDate[i]}{opStage[i]}{(opDays[i] > 0 ? opDays[i].ToString() : "")}): {opAmount[i]:F1} mm", MessageType.Diagnostic);
            }
            opDone[i] = true;
        }

        private bool OperationDue(int i)
        {
            switch (opTrig[i])
            {
                case "Date":
                    // fertilizzazioni e irrigazioni a data: solo con la coltura in campo
                    if ((opKind[i] == "fertiliser" || opKind[i] == "irrigation") && !(sown && AnyAlive())) return false;
                    return DateUtilities.DatesEqual(opDate[i], Clock.Today);
                case "DaysAfterPreviousHarvest": return (Clock.Today - seasonStart).Days >= opDays[i];
                case "DaysAfterSowing": return sown && AnyAlive() && (Clock.Today - LastSowingDate).Days >= opDays[i];
                case "Stage":
                    if (!sown) return false;
                    var p = MainPlant(slot);
                    return p != null && p.IsAlive && p.Phenology.Beyond(opStage[i]);
            }
            return false;
        }

        private void AutoIrrigate()
        {
            if (!sIrr[slot] || !sown || !AnyAlive()) return;
            if (!DateUtilities.WithinDates(sIrrStart[slot], Clock.Today, sIrrEnd[slot])) return;
            var physical = Zone.FindDescendant<IPhysical>();
            var soilWater = Zone.FindDescendant<ISoilWater>();
            if (physical == null || soilWater == null) return;
            double[] sw = soilWater.SW;
            double[] thickness = soilWater.Thickness;
            double[] dul = physical.DUL;
            double[] ll15 = physical.LL15;
            double pawc = 0, paw = 0;
            int nLayers = Math.Min(sw.Length, Math.Min(dul.Length, Math.Min(ll15.Length, thickness.Length)));
            for (int i = 0; i < nLayers; i++)
            {
                pawc += thickness[i] * Math.Max(0, dul[i] - ll15[i]);
                paw  += thickness[i] * Math.Max(0, Math.Min(sw[i], dul[i]) - ll15[i]);
            }
            if (pawc <= 0) return;
            double fraction = paw / pawc;
            if (fraction < sThr[slot])
            {
                double amount = Math.Min(Math.Max(0, (sTarget[slot] - fraction) * pawc), sMaxMm[slot]);
                if (amount >= 1.0)
                {
                    Irrigation.Apply(amount);
                    Summary.WriteMessage(this, $"Irrigazione {names[slot]}: {amount:F1} mm (PAW {fraction:P0} → target {sTarget[slot]:P0})", MessageType.Diagnostic);
                }
            }
        }

        private double ExtractableWater(double depthMm)
        {
            var physical = Zone.FindDescendant<IPhysical>();
            var soilWater = Zone.FindDescendant<ISoilWater>();
            if (physical == null || soilWater == null) return 0;
            double esw = 0, top = 0;
            for (int i = 0; i < soilWater.SW.Length && i < physical.LL15.Length; i++)
            {
                double th = soilWater.Thickness[i];
                double used = depthMm > 0 ? Math.Max(0, Math.Min(th, depthMm - top)) : th;
                esw += Math.Max(0, soilWater.SW[i] - physical.LL15[i]) * used;
                top += th;
            }
            return esw;
        }

        private double HistoryMean(double[] h, int days, bool sum)
        {
            int n = Math.Min(days, Math.Min(historyDays, h.Length));
            if (n <= 0) return double.NaN;
            double t = 0;
            for (int k = 0; k < n; k++) t += h[k];
            return sum ? t : t / n;
        }

        private bool SowingConditions(out string why)
        {
            why = "";
            if (sEsw[slot] > 0)
            {
                double esw = ExtractableWater(sEswDepth[slot]);
                if (esw < sEsw[slot]) return false;
                why += $" ESW {esw:F0} mm";
            }
            if (sRain[slot] > 0)
            {
                // pioggia di oggi inclusa
                double rain = Weather.Rain + HistoryMean(rainHistory, sRainDays[slot] - 1, true);
                if (sRainDays[slot] == 1) rain = Weather.Rain;
                if (double.IsNaN(rain) || rain < sRain[slot]) return false;
                why += $" rain {rain:F0} mm/{sRainDays[slot]} d";
            }
            if (sTemp[slot] > 0)
            {
                if (soilTemperature == null)
                {
                    if (!tempWarned) Summary.WriteMessage(this, "Rotation: soil temperature model not found; the soil temperature sowing condition is ignored", MessageType.Warning);
                    tempWarned = true;
                }
                else
                {
                    double t = HistoryMean(tempHistory, sTempDays[slot], false);
                    if (double.IsNaN(t) || t < sTemp[slot]) return false;
                    why += $" soil temperature {t:F1} °C/{sTempDays[slot]} d";
                }
            }
            return true;
        }

        [EventSubscribe("DoManagement")]
        private void OnDoManagement(object sender, EventArgs e)
        {
            if (CompletedCycles >= Cycles) return;
            if (seasonStart == DateTime.MinValue) seasonStart = Clock.Today;
            // operazioni non legate alla semina (maggese che precede la coltura o coltura in campo)
            for (int i = 0; i < opSlot.Length; i++)
            {
                if (opSlot[i] != slot || opDone[i] || opTrig[i] == "Sowing") continue;
                if (OperationDue(i)) RunOperation(i);
            }
            AutoIrrigate();
            if (sown) return;
            if (!DateUtilities.WithinDates(sStart[slot], Clock.Today, sEnd[slot])) return;
            string why;
            bool ok = SowingConditions(out why);
            if (!ok && sAtEnd[slot] && DateUtilities.DatesEqual(sEnd[slot], Clock.Today))
            {
                ok = true;
                Summary.WriteMessage(this, $"Rotation: sowing conditions for {names[slot]} not met by the end of the window; sowing anyway", MessageType.Warning);
            }
            if (!ok) return;
            // operazioni alla semina: 1. apporti organici, 2. lavorazioni (prima della semina)
            for (int i = 0; i < opSlot.Length; i++)
                if (opSlot[i] == slot && !opDone[i] && opTrig[i] == "Sowing" && (opKind[i] == "organic" || opKind[i] == "tillage")) RunOperation(i);
            for (int m = 0; m < mPlant.Length; m++)
            {
                if (mSlot[m] != slot) continue;
                Summary.WriteMessage(this, $"Rotation: sowing {mName[m]}{(mMain[m] ? "" : " (intercrop)")} (slot {slot + 1}/{names.Length}, cycle {CompletedCycles + 1}) cultivar={mCult[m]} pop={mPop[m]}{why}", MessageType.Diagnostic);
                plants[mPlant[m]].Sow(cultivar: mCult[m], population: mPop[m], depth: mDepth[m], rowSpacing: mRows[m], ftn: mName[m] == "Sorghum" ? 3.0 : 0.0);
                active[m] = true; lastStage[m] = -1; daysWithoutProgress[m] = 0; lastHarvest[m] = Clock.Today;
            }
            sown = true;
            LastSowingDate = Clock.Today;
            ForcedEnd = 0; EndReason = "";
            // operazioni alla semina: 3. fertilizzazioni, 4. irrigazioni (dopo la semina)
            for (int i = 0; i < opSlot.Length; i++)
                if (opSlot[i] == slot && !opDone[i] && opTrig[i] == "Sowing" && (opKind[i] == "fertiliser" || opKind[i] == "irrigation")) RunOperation(i);
        }

        private bool TerminationDue(int m, Plant p)
        {
            switch (mTermTrig[m])
            {
                case "Date": return DateUtilities.DatesEqual(mTermDate[m], Clock.Today);
                case "DaysAfterSowing": return (Clock.Today - LastSowingDate).Days >= mTermDays[m];
                case "Stage": return p.Phenology.Beyond(mTermStage[m]);
            }
            return false;
        }

        private void EndMember(int m, string reason, bool endCrop)
        {
            Plant p = plants[mPlant[m]];
            ForcedEnd = reason == "harvested" || reason == "terminated" || reason == "perennial_end" ? 0 : 1;
            EndReason = reason;
            HarvestedCrop = mName[m];
            HarvestedSlot = slot + 1;
            CropEnded?.Invoke(this, EventArgs.Empty);   // Report: valori prima della rimozione della biomassa
            if (reason == "terminated")
            {
                if (p.IsAlive) p.EndCrop();   // biomassa al residuo, nessuna raccolta
            }
            else if (endCrop)
            {
                if (p.IsAlive) p.Harvest();
                if (p.IsAlive) p.EndCrop();
            }
            else
            {
                // raccolta annuale di una poliennale: si asporta l'organo raccolto (es. Grapevine
                // Berry) senza Plant.Harvest(), che porterebbe la fenologia allo stadio finale
                var organ = p.Children.OfType<Models.PMF.Interfaces.IHasDamageableBiomass>().FirstOrDefault(o => o.Name == mYieldOrgan[m]);
                if (organ != null) organ.RemoveBiomass(liveToRemove: 1, deadToRemove: 1);
                lastHarvest[m] = Clock.Today;
            }
            Summary.WriteMessage(this, $"Rotation: {mName[m]} ended ({reason})", MessageType.Diagnostic);
            HarvestedCrop = "";
            if (endCrop) active[m] = false;
        }

        [EventSubscribe("EndOfDay")]
        private void OnEndOfDay(object sender, EventArgs e)
        {
            // storia di pioggia e temperatura del suolo (regole di semina)
            for (int k = rainHistory.Length - 1; k > 0; k--) { rainHistory[k] = rainHistory[k - 1]; tempHistory[k] = tempHistory[k - 1]; }
            rainHistory[0] = Weather.Rain;
            if (soilTemperature == null && needSoilTemperature) soilTemperature = Zone.FindDescendant<ISoilTemperature>();
            tempHistory[0] = soilTemperature != null && soilTemperature.Value != null && soilTemperature.Value.Length > 0 ? soilTemperature.Value[0] : 0;
            historyDays++;

            if (!sown) return;
            for (int m = 0; m < mPlant.Length; m++)
            {
                if (!active[m]) continue;
                Plant p = plants[mPlant[m]];
                string reason = null; bool endCrop = true;
                if (!p.IsAlive) reason = "failed";
                else if (mTermTrig[m] != "" && TerminationDue(m, p)) reason = "terminated";
                else if (mYears[m] > 0)
                {
                    if (Clock.Today >= LastSowingDate.AddYears(mYears[m])) reason = "perennial_end";
                    else if ((Clock.Today - lastHarvest[m]).TotalDays > 30 && DateUtilities.DatesEqual(mHarvestDate[m], Clock.Today))
                    { reason = "harvested"; endCrop = false; }
                }
                else if (p.IsReadyForHarvesting) reason = "harvested";
                else
                {
                    double stage = p.Phenology.Stage;
                    if (stage > lastStage[m] + 1e-9) { lastStage[m] = stage; daysWithoutProgress[m] = 0; } else daysWithoutProgress[m]++;
                    if (StallDays > 0 && daysWithoutProgress[m] >= StallDays) reason = "stalled";
                    else if ((Clock.Today - LastSowingDate).TotalDays > MaxCropDays) reason = "max_days";
                }
                if (reason == null) continue;
                if (reason == "failed")
                    Summary.WriteMessage(this, $"Rotation: {mName[m]} was ended by the crop model before harvest (crop failure); no yield, rotation continues", MessageType.Warning);
                else if (reason == "stalled")
                    Summary.WriteMessage(this, $"Rotation: {mName[m]} made no phenological progress for {StallDays} days (stage {lastStage[m]:F2}); crop ended without maturity", MessageType.Warning);
                else if (reason == "max_days")
                    Summary.WriteMessage(this, $"Rotation: {mName[m]} not ready after {MaxCropDays} days; crop ended without maturity", MessageType.Warning);
                EndMember(m, reason, endCrop);
            }
            for (int m = 0; m < mPlant.Length; m++) if (active[m]) return;

            // fine dello slot
            if (sResF[slot] > 0)
            {
                double before = SurfaceOM.Wt;
                SurfaceOM.RemoveBiomass(0, sResF[slot], 0, 0);
                ResidueRemovedToday = before - SurfaceOM.Wt;
                Summary.WriteMessage(this, $"Rotation: residue {sResMethod[slot]} after {names[slot]}: {ResidueRemovedToday:F0} kg/ha ({sResF[slot]:P0} of the surface residue)", MessageType.Diagnostic);
            }
            for (int i = 0; i < opSlot.Length; i++)
            {
                if (opSlot[i] != slot) continue;
                if (!opDone[i]) Summary.WriteMessage(this, $"Rotation: {opKind[i]} operation ({opTrig[i]} {opDate[i]}{opStage[i]}{opDays[i]}) for {names[slot]} not executed before the crop ended", MessageType.Warning);
                opDone[i] = false;
            }
            sown = false;
            seasonStart = Clock.Today;
            slot++;
            if (slot >= names.Length) { slot = 0; CompletedCycles++; }
        }
    }
}
""";

    private static string BuildRotationManager(CropRotation rotation, List<SlotMember> members)
    {
        var inv   = System.Globalization.CultureInfo.InvariantCulture;
        var crops = rotation.Crops;

        string Lit(string v) => JsonConvert.ToString(v ?? "");          // literal C# string sicuro
        string Arr(IEnumerable<string> v) => "new string[] { " + string.Join(", ", v) + " }";
        string Num(IEnumerable<double> v) => "new double[] { " + string.Join(", ", v.Select(x => x.ToString("R", inv))) + " }";
        string Int(IEnumerable<int> v) => "new int[] { " + string.Join(", ", v.Select(x => x.ToString(inv))) + " }";
        string Bool(IEnumerable<bool> v) => "new bool[] { " + string.Join(", ", v.Select(x => x ? "true" : "false")) + " }";
        string F(string name, string value) => $"        private readonly {name} = {value};\n";

        var plantNames = rotation.PlantNames();
        var ops = BuildRotationOperations(rotation);
        var sowing = crops.Select(SlotSowing).ToList();
        var irrigation = crops.Select(c => c.Management.AutoIrrigate ? IrrigationWindow(c) : ("", "")).ToList();
        var residue = crops.Select(NormaliseResidueRemoval).ToList();
        var fertNFractions = ApsimResources.FertiliserNFractions();
        bool needSoilTemperature = sowing.Any(s => s.rule != null && s.rule.MinSoilTempC > 0);

        var data =
            // slot
            F("string[] names    ", Arr(crops.Select(c => Lit(c.CropName)))) +
            F("string[] sStart   ", Arr(sowing.Select(s => Lit(s.start)))) +
            F("string[] sEnd     ", Arr(sowing.Select(s => Lit(s.end)))) +
            F("double[] sEsw     ", Num(sowing.Select(s => s.rule?.MinEswMm ?? 0))) +
            F("double[] sEswDepth", Num(sowing.Select(s => s.rule?.EswDepthMm ?? 0))) +
            F("double[] sRain    ", Num(sowing.Select(s => s.rule?.MinRainMm ?? 0))) +
            F("int[]    sRainDays", Int(sowing.Select(s => s.rule?.RainDays ?? 1))) +
            F("double[] sTemp    ", Num(sowing.Select(s => s.rule?.MinSoilTempC ?? 0))) +
            F("int[]    sTempDays", Int(sowing.Select(s => s.rule?.TempDays ?? 1))) +
            F("bool[]   sAtEnd   ", Bool(sowing.Select(s => s.rule?.SowAtWindowEnd ?? false))) +
            F("bool[]   sIrr     ", Bool(crops.Select(c => c.Management.AutoIrrigate))) +
            F("double[] sThr     ", Num(crops.Select(c => c.Management.IrrigationThreshold))) +
            F("double[] sTarget  ", Num(crops.Select(c => c.Management.IrrigationTarget))) +
            F("double[] sMaxMm   ", Num(crops.Select(c => c.Management.MaxIrrigationMm))) +
            F("string[] sIrrStart", Arr(irrigation.Select(w => Lit(w.Item1)))) +
            F("string[] sIrrEnd  ", Arr(irrigation.Select(w => Lit(w.Item2)))) +
            F("double[] sResF    ", Num(residue.Select(r => r.fraction))) +
            F("string[] sResMethod", Arr(residue.Select(r => Lit(r.method)))) +
            // membri (colture seminate negli slot)
            F("int[]    mSlot    ", Int(members.Select(m => m.Slot))) +
            F("int[]    mPlant   ", Int(members.Select(m => plantNames.FindIndex(p => string.Equals(p, m.Plant, StringComparison.OrdinalIgnoreCase))))) +
            F("string[] mName    ", Arr(members.Select(m => Lit(m.Plant)))) +
            F("string[] mCult    ", Arr(members.Select(m => Lit(m.Cultivar)))) +
            F("double[] mPop     ", Num(members.Select(m => m.Population))) +
            F("double[] mDepth   ", Num(members.Select(m => m.Depth))) +
            F("double[] mRows    ", Num(members.Select(m => m.RowSpacing))) +
            F("bool[]   mMain    ", Bool(members.Select(m => m.Main))) +
            F("int[]    mYears   ", Int(members.Select(m => m.PerennialYears))) +
            F("string[] mHarvestDate", Arr(members.Select(m => Lit(m.PerennialHarvestDate)))) +
            F("string[] mYieldOrgan", Arr(members.Select(m => Lit(ApsimResources.YieldOrgan(m.Plant) ?? "")))) +
            F("string[] mTermTrig", Arr(members.Select(m => Lit(m.TermTrigger)))) +
            F("int[]    mTermDays", Int(members.Select(m => m.TermDays))) +
            F("string[] mTermDate", Arr(members.Select(m => Lit(m.TermDate)))) +

            // operazioni
            F("int[]    opSlot   ", Int(ops.Select(o => o.Slot))) +
            F("string[] opKind   ", Arr(ops.Select(o => Lit(o.Kind)))) +
            F("string[] opTrig   ", Arr(ops.Select(o => Lit(o.Trigger)))) +
            F("int[]    opDays   ", Int(ops.Select(o => o.Days))) +
            F("string[] opDate   ", Arr(ops.Select(o => Lit(o.Date)))) +

            F("double[] opN      ", Num(ops.Select(o => o.N))) +
            F("double[] opMass   ", Num(ops.Select(o => o.Mass))) +
            F("string[] opType   ", Arr(ops.Select(o => Lit(o.Type)))) +
            F("double[] opF      ", Num(ops.Select(o => o.F))) +
            F("double[] opD      ", Num(ops.Select(o => o.D))) +
            F("double[] opCnRed  ", Num(ops.Select(o => o.CnRed))) +
            F("double[] opCnRain ", Num(ops.Select(o => o.CnRain))) +
            F("double[] opAmount ", Num(ops.Select(o => o.Amount))) +
            // N minerale effettivamente applicato (prodotto × frazione di N del tipo)
            F("string[] fertTypes", Arr(fertNFractions.Keys.Select(Lit))) +
            F("double[] fertFrac ", Num(fertNFractions.Values)) +
            F("bool needSoilTemperature", needSoilTemperature ? "true" : "false");

        var code = RotationScriptTemplate
            .Replace("\r\n", "\n")
            .Replace("@@PLANTFIELDS@@", string.Join("\n", plantNames.Select(p => $"        [Link(ByName = true)] private Plant {p};")))
            .Replace("@@PLANTLIST@@", string.Join(", ", plantNames))
            .Replace("@@DATA@@", data.TrimEnd('\n'));

        var parameters = JsonConvert.SerializeObject(new[]
        {
            new { Key = "Cycles",      Value = Math.Max(1, rotation.Cycles).ToString(inv) },
            new { Key = "MaxCropDays", Value = Math.Max(1, rotation.MaxCropDays).ToString(inv) },
            new { Key = "StallDays",   Value = Math.Max(0, rotation.StallDays).ToString(inv) },
            new { Key = "OpStages",    Value = string.Join("|", ops.Select(o => o.Stage)) },
            new { Key = "TermStages",  Value = string.Join("|", members.Select(m => m.TermStage)) }
        }, Formatting.Indented).Replace("\n", "\n  ");

        return
            "{\n" +
            "  \"$type\": \"Models.Manager, Models\",\n" +
            "  \"Name\": \"Rotation\",\n" +
            $"  \"CodeArray\": {CodeToArrayJson(code)},\n" +
            $"  \"Parameters\": {parameters},\n" +
            "  \"Children\": []\n" +
            "}";
    }

    // -------------------------------------------------------------------------
    // Report
    // -------------------------------------------------------------------------

    private static string BuildReport(CropRotation rotation)
    {
        var vars = new List<string>
        {
            "[Clock].Today", "[Clock].Today.Year as Year",
            // v0.09.06: identificazione esplicita dell'evento di raccolta (una riga per raccolto)
            "[Rotation].Script.HarvestedCrop as HarvestedCrop",
            "[Rotation].Script.LastSowingDate as SowDate",
            "[Rotation].Script.ForcedEnd as ForcedEnd",
            "[Rotation].Script.EndReason as EndReason"   // v0.09.08
        };

        // v0.09.10: colonna dello slot della sequenza (colture ripetute) e colture consociate
        vars.Add("[Rotation].Script.HarvestedSlot as RotationSlot");
        foreach (var crop in rotation.PlantNames().Select(n => new { CropName = n }))
        {
            // v0.09.10: solo organi esistenti nel modello (es. Grapevine: resa = Berry)
            var organs = ApsimResources.PlantChildNames(crop.CropName);
            var yieldOrgan = ApsimResources.YieldOrgan(crop.CropName);
            if (yieldOrgan != null) vars.Add($"[{crop.CropName}].{yieldOrgan}.Wt * 10 as {crop.CropName}_GrainYield_kgha");
            if (organs.Contains("AboveGround")) vars.Add($"[{crop.CropName}].AboveGround.Wt * 10 as {crop.CropName}_Biomass_kgha");
            if (organs.Contains("Leaf")) vars.Add($"[{crop.CropName}].Leaf.LAI as {crop.CropName}_LAI");
        }

        // [NO3] cerca il Solute per nome nell'intera scope — più robusto di [Soil].NO3.kgha
        vars.Add("sum([NO3].kgha) as SoilNO3_kgha");
        // v0.09.10: variabili aggiuntive dalla richiesta (report.harvest_variables)
        vars.AddRange(rotation.Report?.HarvestVariables ?? new List<string>());

        var varArrayJson = JsonConvert.SerializeObject(vars, Formatting.Indented)
            .Replace("\n", "\n        ");
        // v0.09.08: una riga per ogni fine coltura (raccolta o fallimento), dal Manager Rotation.
        // Fino alla v0.09.07 il trigger era [Crop].Harvesting, che una coltura morta non genera.
        var harvestEvents = new[] { "[Rotation].Script.CropEnded" };
        var eventsJson  = JsonConvert.SerializeObject(harvestEvents, Formatting.Indented)
            .Replace("\n", "\n        ");

        return
            "{\n" +
            "  \"$type\": \"Models.Report, Models\",\n" +
            "  \"Name\": \"Report\",\n" +
            $"  \"VariableNames\": {varArrayJson},\n" +
            $"  \"EventNames\": {eventsJson},\n" +
            "  \"Children\": []\n" +
            "},\n" +
            BuildDailyReport(rotation);
    }

    /// <summary>
    /// Report giornaliero completo per analisi carbon farming e calcolo trade-off.
    /// Trigger: EndOfDay (ogni giorno della simulazione).
    ///
    /// Gruppi di variabili:
    ///   Meteo      : MaxT, MinT, Rain, Radn, Wind, VP, ET0 (PetTotal MicroClimate)
    ///   Coltura    : IsAlive, Stage, LAI, Biomassa, Radici, Granella, N_Biomassa
    ///   Acqua suolo: SW per strato, ESW, percolazione fondo, runoff, Es, Eo, LeachNO3
    ///   N suolo    : NO3 e NH4 per strato, N mineralizzato, N nitrificato
    ///   C suolo    : TotalC per strato (C organico dinamico)
    ///   GHG        : CO2-C da decomposizione (Catm), N2O-N (N2Oatm) per strato
    ///
    /// Il nome del modello WaterBalance è "SoilWater" (come in SoilAdapter).
    /// Il nome del modello Nutrient   è "Nutrient"  (come in SoilAdapter).
    /// Arrays per strato: APSIM crea automaticamente colonne (1),(2)...(N).
    /// </summary>
    private static string BuildDailyReport(CropRotation rotation)
    {
        var vars = new List<string>
        {
            // --- Identificatori temporali ---
            "[Clock].Today",
            "[Clock].Today.Year as Year",
            "[Clock].Today.DayOfYear as DOY",

            // --- Meteo ---
            "[Weather].MaxT as Tx",
            "[Weather].MinT as Tn",
            "[Weather].Rain as Rain_mm",
            "[Weather].Radn as Radn_MJm2",
            "[Weather].Wind as Wind_ms",
            "[Weather].VP as VP_hPa",
            // ET0: PetTotal di MicroClimate (Penman-Monteith sulla canopy + suolo)
            "[MicroClimate].PetTotal as ET0_mm",
            // Componenti evapotraspirazione reale dal WaterBalance
            "[SoilWater].Eo as PotEvapSoil_mm",
            "[SoilWater].Es as ActEvapSoil_mm",

            // --- Bilancio idrico ---
            "[SoilWater].Runoff as Runoff_mm",
            // Percolazione al fondo del profilo = Flux[ultimo strato]
            "[SoilWater].Drainage as Perc_mm",
            // Lisciviazione NO3 al fondo (kg N/ha/giorno)
            "[SoilWater].LeachNO3 as LeachNO3_kgNha",
            // Irrigazione applicata (mm/giorno). 0 se non irrigato.
            "[Irrigation].IrrigationApplied as Irrig_mm",

            // --- Acqua nel suolo ---
            // Per strato (mm): APSIM scrive colonne SWmm(1)..SWmm(N)
            "[SoilWater].SWmm as SWmm",
            // Totale profilo (mm): colonna scalare comoda per analisi
            "sum([SoilWater].SWmm) as SoilSWtot_mm",

            // --- N minerale nel suolo (per strato, kg N/ha) ---
            // [NO3] e [NH4] cercano i Solute per nome nell'intera scope
            "[NO3].kgha as NO3_kgha",
            "[NH4].kgha as NH4_kgha",

            // --- Ciclo N (somme giornaliere, kg N/ha) ---
            "sum([Nutrient].MineralisedN) as MinerN_kgNha",
            "sum([Nutrient].NitrifiedN)   as NitrN_kgNha",

            // --- Carbonio organico nel suolo (per strato, kg C/ha) ---
            "[Nutrient].TotalC as SoilC_kgCha",  // C organico totale per layer

            // --- GHG (giornalieri, per strato, kg/ha) ---
            // CO2-C da decomposizione (respirazione eterotrofa)
            "[Nutrient].Catm as CO2C_kgCha",
            // N2O-N da denitrificazione/nitrificazione
            "[Nutrient].N2Oatm as N2O_kgNha",

            // --- Somme GHG (profilo intero) ---
            "sum([Nutrient].Catm)   as CO2C_total_kgCha",
            "sum([Nutrient].N2Oatm) as N2O_total_kgNha",
            "sum([Nutrient].TotalC) as SoilCtot_kgCha",

            // --- Gestione (v0.09.06) ---
            // Coltura in campo ("" = maggese) e N applicato con fertilizzante nel giorno
            "[Rotation].Script.CurrentCrop as RotationCrop",
            "[Fertiliser].NitrogenApplied as FertN_kgNha",
            // v0.09.09: N minerale effettivo (FertN_kgNha è la quantità di prodotto: coincide
            // con l'N solo per i tipi con frazione di N = 1, es. UreaN)
            "[Rotation].Script.MineralNToday as FertMineralN_kgNha",
            // v0.09.07: apporto organico, lavorazione e residui superficiali
            "[Rotation].Script.OrganicNToday as OrgN_kgNha",
            "[Rotation].Script.TillageIncorporatedToday as TillageFincorp",
            "[SurfaceOrganicMatter].Wt as SurfaceOM_kgha"
        };

        // v0.09.10: residuo superficiale asportato o bruciato nel giorno
        vars.Add("[Rotation].Script.ResidueRemovedToday as ResidueRemoved_kgha");

        // --- Coltura (per ogni modello Plant della rotazione, consociate incluse) ---
        foreach (var crop in rotation.PlantNames().Select(n => new { CropName = n }))
        {
            vars.Add($"[{crop.CropName}].IsAlive as {crop.CropName}_IsAlive");
            vars.Add($"[{crop.CropName}].Phenology.Stage as {crop.CropName}_Stage");
            vars.Add($"[{crop.CropName}].Phenology.CurrentStageName as {crop.CropName}_StageName");
            var organs = ApsimResources.PlantChildNames(crop.CropName);   // v0.09.10
            var yieldOrgan = ApsimResources.YieldOrgan(crop.CropName);
            if (organs.Contains("Leaf")) vars.Add($"[{crop.CropName}].Leaf.LAI as {crop.CropName}_LAI");
            // Wt in g/m² → *10 = kg/ha
            if (organs.Contains("AboveGround")) vars.Add($"[{crop.CropName}].AboveGround.Wt * 10 as {crop.CropName}_Biomass_kgha");
            if (organs.Contains("Root")) vars.Add($"[{crop.CropName}].Root.Wt * 10 as {crop.CropName}_RootWt_kgha");
            if (yieldOrgan != null) vars.Add($"[{crop.CropName}].{yieldOrgan}.Wt * 10 as {crop.CropName}_GrainWt_kgha");
            // N nella biomassa aerea (g N/m² → *10 = kg N/ha)
            if (organs.Contains("AboveGround")) vars.Add($"[{crop.CropName}].AboveGround.N * 10 as {crop.CropName}_BiomassN_kgNha");
        }

        // v0.09.10: variabili escluse e aggiunte dalla richiesta, evento configurabile
        var spec = rotation.Report ?? new ReportSpec();
        if (spec.DailyExclude?.Count > 0)
            vars = vars.Where(v => !spec.DailyExclude.Any(x => string.Equals(x.Trim(), v.Trim(), StringComparison.OrdinalIgnoreCase) ||
                                                              string.Equals(x.Trim(), ReportAlias(v), StringComparison.OrdinalIgnoreCase))).ToList();
        vars.AddRange(spec.DailyVariables ?? new List<string>());

        var varArrayJson = JsonConvert.SerializeObject(vars, Formatting.Indented)
            .Replace("\n", "\n        ");

        var eventsJson = JsonConvert.SerializeObject(
            new[] { string.IsNullOrWhiteSpace(spec.DailyEvent) ? "[Clock].EndOfDay" : spec.DailyEvent.Trim() }, Formatting.Indented)
            .Replace("\n", "\n        ");

        return
            "{\n" +
            "  \"$type\": \"Models.Report, Models\",\n" +
            "  \"Name\": \"DailyReport\",\n" +
            $"  \"VariableNames\": {varArrayJson},\n" +
            $"  \"EventNames\": {eventsJson},\n" +
            "  \"Children\": []\n" +
            "}";
    }


    /// <summary>Alias di una variabile di Report ("expr as Alias" → Alias; altrimenti l'espressione).</summary>
    private static string ReportAlias(string v)
    {
        var i = v.LastIndexOf(" as ", StringComparison.OrdinalIgnoreCase);
        return i >= 0 ? v[(i + 4)..].Trim() : v.Trim();
    }

    /// <summary>v0.09.10: controllo delle variabili di output richieste (sintassi minima).</summary>
    private static void ValidateReportSpec(ReportSpec spec)
    {
        if (spec == null) return;
        foreach (var v in (spec.HarvestVariables ?? new()).Concat(spec.DailyVariables ?? new()))
        {
            if (string.IsNullOrWhiteSpace(v) || v.Contains('"') || v.Contains('\n'))
                throw new InvalidDataException($"report: variabile non valida '{v}'.");
        }
        foreach (var group in new[] { spec.HarvestVariables, spec.DailyVariables })
        {
            var dup = (group ?? new()).GroupBy(ReportAlias, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (dup.Count > 0) throw new InvalidDataException($"report: alias ripetuti {string.Join(", ", dup)}.");
        }
        if (spec.DailyEvent != null && !System.Text.RegularExpressions.Regex.IsMatch(spec.DailyEvent.Trim(), @"^\[[A-Za-z0-9_.]+\]\.[A-Za-z0-9_.]+$"))
            throw new InvalidDataException($"report.daily_event non valido '{spec.DailyEvent}' (es. [Clock].EndOfDay, [Clock].EndOfMonth).");
    }
    // -------------------------------------------------------------------------
    // Dati agronomici di default
    // -------------------------------------------------------------------------

    private static string DefaultCultivar(string cropName) => cropName switch
    {
        "Sorghum"   => "Buster",
        "Wheat"     => "Hartog",
        "Maize"     => "B_110",
        "Barley"    => "Grimmett",
        // v0.09.10: Baxters_Black e Cabernet_Sauvignon non esistono nelle risorse APSIM
        "Soybean"   => "Generic_MG1",
        "Grapevine" => "SauvignonBlanc",
        _           => cropName
    };

    // Finestre di semina nel formato d-mmm come usa APSIM (DateUtilities.WithinDates)
    private static (string start, string end) SowingWindow(string cropName) =>
        cropName switch
        {
            "Sorghum" => ("15-apr", "15-jun"),
            "Wheat"   => ("1-oct",  "30-nov"),
            "Maize"   => ("1-apr",  "1-jun"),
            "Barley"  => ("1-oct",  "15-nov"),
            "Soybean" => ("1-may",  "15-jun"),
            _         => ("1-apr",  "1-jun")
        };

    // Rende l'ID usabile come nome JSON (rimuove caratteri problematici)
    private static string EscapeId(string id) =>
        id.Replace(" ", "_").Replace(".", "_");

    /// <summary>
    /// Converte una stringa di codice C# in un JSON array di righe
    /// nel formato atteso da Manager.CodeArray.
    /// (Manager.Code è [JsonIgnore] — bisogna usare CodeArray.)
    /// </summary>
    private static string CodeToArrayJson(string code)
    {
        var lines = code.Split('\n');
        return JsonConvert.SerializeObject(lines, Formatting.Indented)
                          .Replace("\n", "\n  ");
    }
}
