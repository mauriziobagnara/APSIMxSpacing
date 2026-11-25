namespace Spacing.Core.Domain;

/// <summary>
/// Una singola applicazione di fertilizzante nel calendario colturale.
/// Consente la fertilizzazione frazionata con trigger flessibili.
///
/// Trigger disponibili:
///   "Sowing"          → alla semina (stesso giorno, evento Sowing del crop)
///   "DaysAfterSowing" → N giorni dopo la semina (es. DAS=35 = copertura mais a V6)
///   "Date"            → v0.09.09: a una data di calendario (d-mmm), con la coltura in campo
///   "Stage"           → v0.09.09: al raggiungimento di uno stadio fenologico APSIM
///                       (es. Wheat "FlagLeafAppearance"), con la coltura in campo
///
/// v0.09.09: AmountKgNHa è sempre espresso in kg N/ha; la quantità di prodotto passata a
/// Fertiliser.Apply è AmountKgNHa / frazione di N del tipo (risorsa APSIM Fertiliser:
/// UreaN 1, NH4NO3N 1, UAN_N 0.5, DAP 0.18, ...). DepthMm è la profondità di applicazione.
///
/// Esempi comuni Pianura Padana:
///   Mais:      80 kg N alla semina + 80 kg N a 35 DAS (V6)
///   Frumento:  60 kg N alla semina + 60 kg N alla levata (~DAS=100) + 40 kg N spigatura
///   Sorgo:     60 kg N alla semina + 60 kg N a 40 DAS
/// </summary>
public class FertiliserApplication
{
    /// <summary>
    /// Tipo di trigger:
    ///   "Sowing"          : applica alla semina
    ///   "DaysAfterSowing" : applica N giorni dopo la semina (usa DaysAfterSowing)
    /// </summary>
    public string Trigger { get; set; } = "Sowing";

    /// <summary>
    /// Giorni dopo la semina per l'applicazione (usato solo con Trigger="DaysAfterSowing").
    /// Es. 35 = mais a V6, 100 = frumento alla levata.
    /// </summary>
    public int DaysAfterSowing { get; set; } = 0;

    /// <summary>v0.09.09: data di calendario "d-mmm" (usato solo con Trigger="Date").</summary>
    public string Date { get; set; } = null;

    /// <summary>v0.09.09: nome dello stadio fenologico APSIM (usato solo con Trigger="Stage").</summary>
    public string Stage { get; set; } = null;

    /// <summary>Dose di azoto (kg N/ha).</summary>
    public double AmountKgNHa { get; set; }

    /// <summary>Tipo fertilizzante APSIM (risorsa Fertiliser, es. "UreaN", "NH4NO3N", "UAN_N", "DAP").</summary>
    public string FertType { get; set; } = "UreaN";

    /// <summary>v0.09.09: profondità di applicazione (mm); 0 = superficie.</summary>
    public double DepthMm { get; set; } = 0.0;
}

/// <summary>
/// v0.09.09 — Apporto organico (letame, liquame, compost, residui) come residuo superficiale
/// APSIM. Trigger: "Sowing" (giorno della semina, prima della lavorazione), "DaysAfterSowing",
/// "Date" (d-mmm) o "DaysAfterPreviousHarvest" (giorni dalla fine della coltura precedente o
/// dall'inizio della simulazione). Gli eventi non legati alla semina possono cadere nel
/// periodo di maggese che precede la coltura o durante la coltura.
/// </summary>
public class OrganicApplication
{
    public string Trigger { get; set; } = "Sowing";
    public int Days { get; set; } = 0;
    public string Date { get; set; } = null;
    /// <summary>N apportato (kg N/ha).</summary>
    public double AmountKgNHa { get; set; }
    /// <summary>Tipo di residuo APSIM (risorsa SurfaceOrganicMatter, es. manure, cm, fym, RuminantDung_PastureFed).</summary>
    public string ResidueType { get; set; } = null;
    /// <summary>C:N del materiale (default AgronomicAssumptions.DefaultOrganicCNRatio).</summary>
    public double? CNRatio { get; set; } = null;
}

/// <summary>
/// v0.09.09 — Operazione di lavorazione indipendente dalla semina. Type = conventional,
/// minimum o no-till (valori predefiniti di AgronomicAssumptions), sostituibili singolarmente.
/// Trigger come OrganicApplication.
/// </summary>
public class TillageOperation
{
    public string Type { get; set; } = "conventional";
    public string Trigger { get; set; } = "Sowing";
    public int Days { get; set; } = 0;
    public string Date { get; set; } = null;
    public double? IncorporationFraction { get; set; } = null;
    public double? DepthMm { get; set; } = null;
    public double? CnReduction { get; set; } = null;
    public double? CnRain { get; set; } = null;
}

/// <summary>
/// v0.09.09 — Residuo superficiale iniziale (SurfaceOrganicMatter all'inizio della simulazione).
/// I valori predefiniti sono quelli fissi fino alla v0.09.08.
/// </summary>
public class InitialSurfaceResidue
{
    public string Name { get; set; } = "wheat_stubble";
    public string Type { get; set; } = "wheat";
    public double MassKgHa { get; set; } = 500.0;
    public double StandingFraction { get; set; } = 0.0;
    public double CPRatio { get; set; } = 0.0;
    public double CNRatio { get; set; } = 80.0;
}

/// <summary>
/// Pratica gestionale applicata a una coltura in rotazione.
/// </summary>
public class ManagementPractice
{
    /// <summary>Tipo di lavorazione: "conventional", "minimum", "no-till"</summary>
    public string TillageType { get; set; } = "conventional";

    /// <summary>Dose azoto minerale, kg N/ha. 0 = nessuna fertilizzazione.</summary>
    public double NitrogenMineralKgHa { get; set; } = 0.0;

    /// <summary>Dose azoto organico (letame/compost), kg N/ha.</summary>
    public double NitrogenOrganicKgHa { get; set; } = 0.0;

    /// <summary>v0.09.09: tipo di fertilizzante della dose di fondo alla semina (default UreaN).</summary>
    public string BasalFertiliserType { get; set; } = "UreaN";

    /// <summary>v0.09.09: profondità (mm) della dose di fondo alla semina.</summary>
    public double BasalFertiliserDepthMm { get; set; } = 0.0;

    /// <summary>
    /// v0.09.09: apporti organici aggiuntivi. NitrogenOrganicKgHa resta l'apporto alla semina e
    /// si somma alla lista, salvo che la lista contenga già un apporto con trigger "Sowing".
    /// </summary>
    public List<OrganicApplication> OrganicApplications { get; set; } = null;

    /// <summary>
    /// v0.09.09: operazioni di lavorazione. Null = una lavorazione TillageType il giorno della
    /// semina (comportamento fino alla v0.09.08); lista vuota = nessuna lavorazione.
    /// </summary>
    public List<TillageOperation> TillageOperations { get; set; } = null;

    // ---- v0.09.07: rappresentazione di lavorazione e apporto organico ----
    // Valori nulli = assunzioni predefinite di AgronomicAssumptions (documentate lì).

    /// <summary>Tipo di residuo APSIM per l'apporto organico (default "manure").</summary>
    public string OrganicResidueType { get; set; } = null;

    /// <summary>C:N del materiale organico apportato (default 15, letame bovino maturo).</summary>
    public double? OrganicCNRatio { get; set; } = null;

    /// <summary>Frazione dei residui superficiali incorporata dalla lavorazione (0-1).</summary>
    public double? TillageIncorporationFraction { get; set; } = null;

    /// <summary>Profondità di incorporazione dei residui (mm).</summary>
    public double? TillageDepthMm { get; set; } = null;

    /// <summary>Riduzione del CN2 (runoff) dopo la lavorazione.</summary>
    public double? TillageCnReduction { get; set; } = null;

    /// <summary>Pioggia cumulata (mm) necessaria per annullare la riduzione del CN2.</summary>
    public double? TillageCnRain { get; set; } = null;

    /// <summary>Data di semina fissa (non usata; v0.09.10: vedi FixedSowingDate).</summary>
    public DateOnly? SowingDate { get; set; } = null;

    /// <summary>
    /// v0.09.10: data di semina fissa "d-mmm": la coltura è seminata in quel giorno (il primo
    /// utile dopo la fine della coltura precedente), senza finestra né condizioni.
    /// </summary>
    public string FixedSowingDate { get; set; } = null;

    /// <summary>v0.09.10: condizioni di suolo e meteo per la semina nella finestra (null = nessuna).</summary>
    public SowingRule SowingRule { get; set; } = null;

    /// <summary>v0.09.10: irrigazioni a calendario (date/stadi/giorni e dose in mm).</summary>
    public List<IrrigationEvent> IrrigationSchedule { get; set; } = null;

    /// <summary>Cultivar APSIM da usare per questa coltura.</summary>
    public string Cultivar { get; set; } = null;

    /// <summary>Densità di semina, piante/m².</summary>
    public double SowingDensity { get; set; } = 10.0;

    /// <summary>Profondità di semina, mm.</summary>
    public double SowingDepth { get; set; } = 30.0;

    /// <summary>Sesto di impianto, mm.</summary>
    public double RowSpacing { get; set; } = 750.0;

    // ---- Irrigazione regolata ----
    // Quando AutoIrrigate = true, RotationBuilder aggiunge un Manager che monitora
    // il contenuto idrico del suolo e applica irrigazione al bisogno.

    /// <summary>Irrigazione regolata abilitata.</summary>
    public bool AutoIrrigate { get; set; } = false;

    /// <summary>
    /// Soglia di intervento: applica irrigazione quando PAW/PAWC scende sotto questa frazione.
    /// Tipici valori italiani: mais 0.45 (stressante), 0.55 (moderata), 0.65 (piena).
    /// </summary>
    public double IrrigationThreshold { get; set; } = 0.50;

    /// <summary>
    /// Obiettivo di ricarica: riempi il suolo fino a questa frazione di PAWC.
    /// Di solito = 0.90 (ricarica quasi completa) o 0.75 (risparmio idrico).
    /// </summary>
    public double IrrigationTarget { get; set; } = 0.85;

    /// <summary>
    /// Dose massima per intervento (mm). Es. 40mm per aspersione, 25mm per goccia.
    /// Se il deficit è maggiore, vengono programmati più interventi nei giorni successivi.
    /// </summary>
    public double MaxIrrigationMm { get; set; } = 40.0;

    /// <summary>
    /// Inizio finestra stagionale di irrigazione (formato APSIM "d-mmm").
    /// Null = usa gli stessi estremi della finestra di semina.
    /// Es. mais: "1-may", frumento: non irrigato.
    /// </summary>
    public string IrrigationWindowStart { get; set; } = null;

    /// <summary>Fine finestra stagionale di irrigazione (formato APSIM "d-mmm").</summary>
    public string IrrigationWindowEnd { get; set; } = null;

    // ---- Finestra di semina (opzionale) ----
    // Se null, RotationBuilder usa i default per coltura (es. Maize → "1-apr" / "1-jun").
    // Formato APSIM: "d-mmm" — es. "15-apr", "30-may".

    /// <summary>Inizio finestra di semina (formato APSIM "d-mmm"). Null = default coltura.</summary>
    public string SowingWindowStart { get; set; } = null;

    /// <summary>Fine finestra di semina (formato APSIM "d-mmm"). Null = default coltura.</summary>
    public string SowingWindowEnd { get; set; } = null;

    // ---- Fertilizzazione frazionata ----
    // Lista di applicazioni separate nel tempo (null = singola dose alla semina).
    // Ogni applicazione specifica evento APSIM, dose e tipo.
    // Es.: { Event="Sowing", Amount=80, Type="UreaN" }
    //       { Event="Tillering", Amount=40, Type="UreaN" }

    /// <summary>
    /// Applicazioni di fertilizzante aggiuntive rispetto alla dose alla semina.
    /// Null = solo applicazione alla semina con NitrogenMineralKgHa.
    /// </summary>
    public List<FertiliserApplication> SplitFertiliser { get; set; } = null;

    public override string ToString() =>
        $"{TillageType} | N={NitrogenMineralKgHa + NitrogenOrganicKgHa}kgN/ha | cult={Cultivar ?? "default"}";
}

/// <summary>
/// v0.09.10 — Condizioni per la semina nella finestra. Un criterio con valore 0 non è applicato.
///   MinEswMm      : acqua estraibile (SW − LL15) minima nei primi EswDepthMm mm (0 = tutto il profilo)
///   MinRainMm     : pioggia cumulata minima negli ultimi RainDays giorni (oggi incluso)
///   MinSoilTempC  : temperatura media minima dello strato superficiale del suolo negli ultimi
///                   TempDays giorni (modello CERESSoilTemperature)
///   SowAtWindowEnd: semina comunque l'ultimo giorno della finestra se le condizioni non sono
///                   state soddisfatte (altrimenti la semina slitta alla finestra dell'anno dopo)
/// </summary>
public class SowingRule
{
    public double MinEswMm { get; set; } = 0;
    public double EswDepthMm { get; set; } = 0;
    public double MinRainMm { get; set; } = 0;
    public int RainDays { get; set; } = 3;
    public double MinSoilTempC { get; set; } = 0;
    public int TempDays { get; set; } = 3;
    public bool SowAtWindowEnd { get; set; } = false;

    public bool IsActive => MinEswMm > 0 || MinRainMm > 0 || MinSoilTempC > 0;
}

/// <summary>
/// v0.09.10 — Irrigazione a calendario. Trigger: Sowing, DaysAfterSowing, Date, Stage,
/// DaysAfterPreviousHarvest (stessa stagione delle altre operazioni di rotazione).
/// </summary>
public class IrrigationEvent
{
    public string Trigger { get; set; } = "Date";
    public int Days { get; set; } = 0;
    public string Date { get; set; } = null;
    public string Stage { get; set; } = null;
    public double AmountMm { get; set; }
}

/// <summary>
/// v0.09.10 — Coltura consociata seminata insieme alla coltura principale dello stesso slot.
/// Ogni coltura termina per conto proprio (raccolta, fallimento, ...); lo slot finisce quando
/// sono terminate tutte.
/// </summary>
public class IntercropMember
{
    public string CropName { get; set; }
    public string Cultivar { get; set; } = null;
    public double SowingDensity { get; set; } = 10.0;
    public double SowingDepth { get; set; } = 30.0;
    public double RowSpacing { get; set; } = 750.0;
    public Dictionary<string, double> ParameterOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// v0.09.10 — Terminazione di una coltura di copertura (cover crop): la coltura è chiusa con
/// EndCrop senza raccolta (la biomassa resta nel campo come residuo; EndReason = terminated).
/// Trigger: Date, DaysAfterSowing o Stage. Le righe "terminated" non entrano nelle rese medie.
/// </summary>
public class CropTermination
{
    public string Trigger { get; set; } = "Date";
    public int Days { get; set; } = 0;
    public string Date { get; set; } = null;
    public string Stage { get; set; } = null;
}

/// <summary>
/// v0.09.10 — Coltura poliennale: resta in campo Years anni dalla semina. La raccolta annuale
/// avviene alla data HarvestDate (d-mmm) o, se assente, quando il modello è pronto per la
/// raccolta; la raccolta non chiude la coltura (EndReason = harvested), la chiusura dopo Years
/// anni ha EndReason = perennial_end.
/// </summary>
public class PerennialSpec
{
    public int Years { get; set; } = 3;
    public string HarvestDate { get; set; } = null;
}

/// <summary>
/// v0.09.10 — Asportazione o bruciatura dei residui superficiali subito dopo la fine della
/// coltura: rimuove Fraction della massa di residui presente in superficie (tutti i pool).
/// APSIM non distingue la bruciatura dall'asportazione: il C e l'N rimossi escono dal sistema.
/// </summary>
public class ResidueRemoval
{
    public double Fraction { get; set; }
    public string Method { get; set; } = "removal";
}

/// <summary>
/// v0.09.10 — Variabili di output configurabili dalla richiesta. Le variabili aggiuntive usano
/// la sintassi del Report APSIM (es. "[Wheat].Grain.N * 10 as Wheat_GrainN_kgha").
/// </summary>
public class ReportSpec
{
    public List<string> HarvestVariables { get; set; } = new();
    public List<string> DailyVariables { get; set; } = new();
    /// <summary>Variabili giornaliere predefinite da escludere (per alias o espressione).</summary>
    public List<string> DailyExclude { get; set; } = new();
    /// <summary>Evento del report giornaliero (default [Clock].EndOfDay).</summary>
    public string DailyEvent { get; set; } = null;
}

/// <summary>
/// Singola coltura nella rotazione, con le sue pratiche gestionali.
/// </summary>
public class RotationCrop
{
    /// <summary>v0.09.10: colture consociate seminate con questa.</summary>
    public List<IntercropMember> Intercrop { get; set; } = null;

    /// <summary>v0.09.10: terminazione come coltura di copertura (null = coltura da granella).</summary>
    public CropTermination Termination { get; set; } = null;

    /// <summary>v0.09.10: coltura poliennale (null = annuale).</summary>
    public PerennialSpec Perennial { get; set; } = null;

    /// <summary>v0.09.10: asportazione/bruciatura dei residui dopo la fine della coltura.</summary>
    public ResidueRemoval ResidueRemoval { get; set; } = null;

    /// <summary>Fixed APSIM cultivar/model overrides supplied by rSpacing. Keys omit the leading brackets, e.g. Phenology.Juvenile.Target.FixedValue.</summary>
    public Dictionary<string, double> ParameterOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Nome del modello APSIM (es. "Sorghum", "Wheat", "Maize", "Grapevine").</summary>
    public string CropName { get; set; }

    /// <summary>Durata in anni nella rotazione (di solito 1, per le arboree può essere >1).</summary>
    public int Years { get; set; } = 1;

    public ManagementPractice Management { get; set; } = new();
}

/// <summary>
/// Sequenza di colture in rotazione con le pratiche associate.
/// Usata sia dal Tool1 (rotazioni predefinite) sia dal Tool2 (composte dall'agricoltore).
/// </summary>
public class CropRotation
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }

    /// <summary>Sequenza delle colture nell'ordine di rotazione.</summary>
    public List<RotationCrop> Crops { get; set; } = new();

    /// <summary>Numero di cicli di rotazione da simulare.</summary>
    public int Cycles { get; set; } = 5;

    /// <summary>v0.09.09: residuo superficiale all'inizio della simulazione.</summary>
    public InitialSurfaceResidue InitialResidue { get; set; } = new();

    /// <summary>v0.09.08: giorni massimi in campo prima della chiusura forzata (EndReason = max_days).</summary>
    public int MaxCropDays { get; set; } = 400;

    /// <summary>v0.09.08: giorni consecutivi senza avanzamento fenologico prima della chiusura
    /// (EndReason = stalled); 0 disattiva il controllo.</summary>
    public int StallDays { get; set; } = 150;

    /// <summary>v0.09.10: variabili di output configurabili.</summary>
    public ReportSpec Report { get; set; } = new();

    /// <summary>
    /// v0.09.10: nomi dei modelli Plant usati dalla rotazione (colture principali e consociate),
    /// senza ripetizioni, nell'ordine di prima comparsa. Una coltura può comparire più volte
    /// nella sequenza (es. Wheat–Maize–Wheat): i nodi Plant sono uno per modello.
    /// </summary>
    public List<string> PlantNames() =>
        Crops.SelectMany(c => new[] { c.CropName }.Concat(c.Intercrop?.Select(i => i.CropName) ?? Enumerable.Empty<string>()))
             .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public override string ToString() =>
        $"{Name}: {string.Join(" → ", Crops.Select(c => c.CropName))} × {Cycles} cicli";
}

/// <summary>
/// v0.09.07 — Assunzioni agronomiche per la rappresentazione in APSIM della lavorazione del
/// terreno e dell'apporto organico. Ogni valore può essere sostituito per coltura nella
/// richiesta (management.tillage_* e management.organic_*).
///
/// Lavorazione (eseguita il giorno della semina, prima della semina, dopo l'eventuale apporto
/// organico): incorporazione dei residui superficiali con SurfaceOrganicMatter.Incorporate e
/// riduzione temporanea del CN2 del runoff con WaterBalance.Tillage.
///   conventional : aratura + preparazione del letto di semina — 90 % dei residui a 250 mm,
///                  CN2 −20 fino a 100 mm di pioggia cumulata
///   minimum      : lavorazione ridotta (discatura/ripuntatura superficiale) — 50 % a 120 mm,
///                  CN2 −10 fino a 75 mm di pioggia cumulata
///   no-till      : semina diretta — nessuna incorporazione, nessuna modifica del CN2
/// Limite: APSIM rappresenta l'effetto della lavorazione su residui e runoff; non rappresenta
/// la stimolazione della mineralizzazione della sostanza organica dovuta alla lavorazione.
///
/// Apporto organico (management.nitrogen_organic_kg_ha > 0): letame bovino distribuito il giorno
/// della semina, prima della lavorazione, come residuo superficiale APSIM di tipo "manure"
/// (frazione di C = 0.08 della massa apportata, definita nella risorsa SurfaceOrganicMatter):
///   massa (kg/ha) = N × C:N / 0.08, con C:N = 15  → es. 25 kg N/ha ≈ 4.7 t/ha di letame.
/// Con no-till il letame resta in superficie; con le altre lavorazioni viene incorporato.
///
/// v0.09.09 — le stesse assunzioni valgono per gli eventi con tempistica propria:
///   • ManagementPractice.TillageOperations: lavorazioni con trigger Sowing, DaysAfterSowing,
///     Date (d-mmm) o DaysAfterPreviousHarvest (es. aratura autunnale prima di una coltura
///     primaverile); sostituiscono la lavorazione unica alla semina (lista vuota = nessuna);
///   • ManagementPractice.OrganicApplications: apporti organici con gli stessi trigger e con
///     qualsiasi tipo di residuo della risorsa APSIM SurfaceOrganicMatter; la massa usa la
///     frazione di C del tipo (ApsimResources.ResidueCarbonFraction).
/// Nello stesso giorno gli apporti organici precedono le lavorazioni.
/// </summary>
public static class AgronomicAssumptions
{
    public const string DefaultOrganicResidueType = "manure";
    public const double DefaultOrganicCNRatio = 15.0;
    /// <summary>Frazione di C della massa per il tipo APSIM "manure" (risorsa SurfaceOrganicMatter).
    /// v0.09.09: solo documentale; il calcolo usa ApsimResources.ResidueCarbonFraction.</summary>
    public const double ManureCarbonFraction = 0.08;

    public record Tillage(double IncorporationFraction, double DepthMm, double CnReduction, double CnRain);

    public static Tillage DefaultTillage(string tillageType) =>
        (tillageType ?? "conventional").Trim().ToLowerInvariant() switch
        {
            "conventional"                  => new Tillage(0.90, 250, 20, 100),
            "minimum" or "reduced"          => new Tillage(0.50, 120, 10, 75),
            "no-till" or "notill" or "none" => new Tillage(0.0, 0, 0, 0),
            var t => throw new InvalidDataException(
                $"tillage_type non riconosciuto: '{t}' (usare conventional, minimum, no-till)")
        };

    /// <summary>Parametri di lavorazione effettivi: default per tipo + eventuali valori della richiesta.</summary>
    public static Tillage ResolveTillage(ManagementPractice m) =>
        ResolveTillage(m.TillageType, m.TillageIncorporationFraction, m.TillageDepthMm, m.TillageCnReduction, m.TillageCnRain);

    /// <summary>v0.09.09: parametri effettivi di un'operazione di lavorazione.</summary>
    public static Tillage ResolveTillage(TillageOperation op) =>
        ResolveTillage(op.Type, op.IncorporationFraction, op.DepthMm, op.CnReduction, op.CnRain);

    public static Tillage ResolveTillage(string type, double? fraction, double? depthMm, double? cnReduction, double? cnRain)
    {
        var d = DefaultTillage(type);
        var t = new Tillage(
            fraction ?? d.IncorporationFraction,
            depthMm ?? d.DepthMm,
            cnReduction ?? d.CnReduction,
            cnRain ?? d.CnRain);
        if (t.IncorporationFraction < 0 || t.IncorporationFraction > 1 || t.DepthMm < 0 || t.CnReduction < 0 || t.CnRain < 0)
            throw new InvalidDataException($"Parametri di lavorazione non validi: {t}");
        if (t.IncorporationFraction > 0 && t.DepthMm <= 0)
            throw new InvalidDataException("tillage_depth_mm deve essere > 0 se la frazione incorporata è > 0.");
        return t;
    }

    /// <summary>v0.09.09: trigger delle operazioni di rotazione (apporti organici, lavorazioni).</summary>
    public static readonly string[] OperationTriggers = { "Sowing", "DaysAfterSowing", "Date", "DaysAfterPreviousHarvest" };

    public static string NormaliseOperationTrigger(string trigger, string crop)
    {
        var t = (trigger ?? "Sowing").Trim();
        var match = OperationTriggers.FirstOrDefault(x => x.Equals(t, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new InvalidDataException(
            $"{crop}: trigger di operazione non supportato '{trigger}' (usare {string.Join(", ", OperationTriggers)}).");
    }

    /// <summary>v0.09.09: giorni e data effettivi di un'operazione, validati secondo il trigger.</summary>
    public static (int days, string date) OperationTiming(string trigger, int days, string date, string crop)
    {
        switch (trigger)
        {
            case "Date":
                return (0, NormaliseDayMonth(date, $"{crop}: date"));
            case "DaysAfterSowing":
            case "DaysAfterPreviousHarvest":
                if (days < 0) throw new InvalidDataException($"{crop}: days negativo per il trigger {trigger}.");
                return (days, "");
            default:
                return (0, "");
        }
    }

    /// <summary>v0.09.09: valida una data "d-mmm" (formato APSIM, es. "1-mar") e la restituisce normalizzata.</summary>
    public static string NormaliseDayMonth(string value, string context)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !DateTime.TryParseExact(value.Trim() + "-2000", new[] { "d-MMM-yyyy", "dd-MMM-yyyy" },
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d))
            throw new InvalidDataException($"{context}: data '{value}' non valida (formato d-mmm, es. 1-mar).");
        return d.ToString("d-MMM", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();
    }

    /// <summary>
    /// Massa (kg/ha) di materiale organico che apporta organicN con il C:N indicato:
    /// massa = N × C:N / frazione di C del tipo di residuo.
    /// v0.09.09: la frazione di C è letta dalla risorsa APSIM SurfaceOrganicMatter per qualsiasi
    /// tipo di residuo (fraction_C, ereditata tramite derived_from; es. manure 0.08, cm 0.08,
    /// wheat 0.4). Fino alla v0.09.08 era supportato solo "manure".
    /// </summary>
    public static double OrganicMass(double organicN, double cnRatio, string residueType)
    {
        if (cnRatio <= 0) throw new InvalidDataException("organic_cn_ratio deve essere > 0.");
        var carbonFraction = Spacing.Core.Simulation.ApsimResources.ResidueCarbonFraction(residueType);
        return organicN * cnRatio / carbonFraction;
    }
}
