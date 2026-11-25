using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;

namespace Spacing.Core.Simulation;

/// <summary>
/// v0.09.09 — Reads definitions from the resource files embedded in Models.dll, so that
/// request values (fertiliser types, residue types, phenological stage names) are validated
/// against the APSIM model actually used, before the simulation starts.
/// </summary>
public static class ApsimResources
{
    private static readonly ConcurrentDictionary<string, JObject> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static JObject Load(string name) => Cache.GetOrAdd(name, n =>
    {
        var assembly = typeof(Models.Core.Simulations).Assembly;
        var resource = $"Models.Resources.{n}.json";
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"APSIM resource '{resource}' not found.");
        using var reader = new StreamReader(stream);
        return JObject.Parse(reader.ReadToEnd());
    });

    private static IEnumerable<JObject> Walk(JToken node)
    {
        if (node is not JObject o) yield break;
        yield return o;
        if (o["Children"] is JArray children)
            foreach (var c in children)
                foreach (var d in Walk(c)) yield return d;
    }

    private static readonly string[] NitrogenSolutes = { "NO3", "NH4", "Urea" };

    /// <summary>Fertiliser types defined in the APSIM Fertiliser resource.</summary>
    public static IReadOnlyList<string> FertiliserTypes() =>
        Walk(Load("Fertiliser")).Where(n => ((string)n["$type"] ?? "").Contains("FertiliserType"))
                                .Select(n => (string)n["Name"]).ToList();

    /// <summary>
    /// Fraction of the applied product that is mineral N (sum of NO3, NH4 and Urea solute
    /// fractions), e.g. UreaN = 1, UAN_N = 0.5, DAP = 0.18. Throws for unknown types and for
    /// types that contain no N (e.g. RockP), which cannot carry an N dose.
    /// </summary>
    public static double FertiliserNFraction(string type)
    {
        var node = Walk(Load("Fertiliser")).FirstOrDefault(n =>
            ((string)n["$type"] ?? "").Contains("FertiliserType") &&
            string.Equals((string)n["Name"], type, StringComparison.Ordinal))
            ?? throw new InvalidDataException(
                $"Fertiliser type '{type}' is not defined in APSIM. Available: {string.Join(", ", FertiliserTypes())}.");
        double fraction = 0;
        for (int i = 1; i <= 6; i++)
            if (NitrogenSolutes.Contains((string)node[$"Solute{i}Name"]))
                fraction += (double?)node[$"Solute{i}Fraction"] ?? 0;
        if (fraction <= 0)
            throw new InvalidDataException($"Fertiliser type '{type}' contains no mineral N and cannot be used for an N dose.");
        return fraction;
    }

    /// <summary>N fraction of every N-bearing fertiliser type (used to report applied N).</summary>
    public static IReadOnlyDictionary<string, double> FertiliserNFractions()
    {
        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var t in FertiliserTypes())
        {
            try { map[t] = FertiliserNFraction(t); } catch (InvalidDataException) { }
        }
        return map;
    }

    private static List<JObject> ResidueTypeNodes() =>
        Walk(Load("SurfaceOrganicMatter"))
            .Where(n => ((string)n["$type"] ?? "").Contains("ResidueTypes"))
            .SelectMany(n => (n["ResidueType"] as JArray ?? new JArray()).OfType<JObject>())
            .ToList();

    /// <summary>Residue types defined in the APSIM SurfaceOrganicMatter resource.</summary>
    public static IReadOnlyList<string> ResidueTypes() =>
        ResidueTypeNodes().Select(n => (string)n["fom_type"]).Distinct().ToList();

    /// <summary>
    /// Carbon fraction of the applied mass for a residue type (fraction_C, inherited through
    /// derived_from when the type itself does not set it; e.g. manure 0.08, wheat 0.4).
    /// </summary>
    public static double ResidueCarbonFraction(string type)
    {
        var nodes = ResidueTypeNodes();
        string current = type;
        for (int guard = 0; guard < 10 && current != null; guard++)
        {
            var node = nodes.FirstOrDefault(n => string.Equals((string)n["fom_type"], current, StringComparison.Ordinal))
                ?? throw new InvalidDataException(
                    $"Residue type '{type}' is not defined in APSIM SurfaceOrganicMatter. Available: {string.Join(", ", ResidueTypes())}.");
            var fc = (double?)node["fraction_C"] ?? 0;
            if (fc > 0) return fc;
            current = (string)node["derived_from"];
        }
        throw new InvalidDataException($"Residue type '{type}' has no carbon fraction in APSIM.");
    }

    /// <summary>
    /// v0.09.10: names of the direct children of the crop's Plant model (organs and other
    /// sub-models), used to build only report variables that exist for the crop.
    /// </summary>
    public static IReadOnlyList<string> PlantChildNames(string cropName)
    {
        var plant = Walk(Load(cropName)).FirstOrDefault(n => ((string)n["$type"] ?? "").StartsWith("Models.PMF.Plant", StringComparison.Ordinal))
            ?? throw new InvalidDataException($"No APSIM plant model found for '{cropName}'.");
        return (plant["Children"] as JArray ?? new JArray()).OfType<JObject>().Select(c => (string)c["Name"]).ToList();
    }

    /// <summary>
    /// v0.09.10: harvested organ of a crop: "Grain" when present, otherwise the first
    /// reproductive organ (e.g. Grapevine "Berry"); null when the model has none.
    /// </summary>
    public static string YieldOrgan(string cropName)
    {
        var plant = Walk(Load(cropName)).First(n => ((string)n["$type"] ?? "").StartsWith("Models.PMF.Plant", StringComparison.Ordinal));
        var children = (plant["Children"] as JArray ?? new JArray()).OfType<JObject>().ToList();
        if (children.Any(c => (string)c["Name"] == "Grain")) return "Grain";
        return children.FirstOrDefault(c => ((string)c["$type"] ?? "").Contains("ReproductiveOrgan"))?["Name"]?.ToString();
    }

    /// <summary>
    /// Phenological stage names usable with Phenology.Beyond(): start stages of the phases
    /// that are direct children of the crop's Phenology model (e.g. Wheat: Emergence, DoubleRidge,
    /// FlagLeafAppearance, Anthesis, ...).
    /// </summary>
    public static IReadOnlyList<string> StageNames(string cropName)
    {
        var plant = Walk(Load(cropName)).FirstOrDefault(n => ((string)n["$type"] ?? "").StartsWith("Models.PMF.Plant", StringComparison.Ordinal))
            ?? throw new InvalidDataException($"No APSIM plant model found for '{cropName}'.");
        var phenology = Walk(plant).FirstOrDefault(n => ((string)n["$type"] ?? "").StartsWith("Models.PMF.Phen.Phenology", StringComparison.Ordinal));
        if (phenology?["Children"] is not JArray children) return Array.Empty<string>();
        return children.OfType<JObject>()
            .Where(c => c["Start"] is JValue { Type: JTokenType.String })
            .Select(c => (string)c["Start"]).Distinct().ToList();
    }
}
