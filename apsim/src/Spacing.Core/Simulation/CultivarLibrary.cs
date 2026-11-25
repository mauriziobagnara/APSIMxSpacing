using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;

namespace Spacing.Core.Simulation;

/// <summary>
/// Reads cultivar definitions from the crop resource files embedded in Models.dll
/// (Models.Resources.{Crop}.json), so that a calibration cultivar ("{Crop}_cal") can start
/// from the commands of its base cultivar (e.g. Hartog, B_110, Generic_MG1).
/// Added in v0.09.06.
/// </summary>
public static class CultivarLibrary
{
    private static readonly ConcurrentDictionary<string, JObject> Resources =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the Command lines of <paramref name="cultivar"/> for <paramref name="cropName"/>.
    /// The cultivar is matched by name or by alias (case-insensitive).
    /// Throws <see cref="InvalidDataException"/> if the crop resource or the cultivar is not found:
    /// a silent fallback would reproduce the pre-0.09.06 behaviour (model defaults instead of the cultivar).
    /// </summary>
    public static IReadOnlyList<string> GetCommands(string cropName, string cultivar)
    {
        if (string.IsNullOrWhiteSpace(cultivar))
            throw new InvalidDataException($"No base cultivar specified for {cropName}.");

        var root = Resources.GetOrAdd(cropName, LoadResource);
        var node = FindCultivar(root, cultivar)
            ?? throw new InvalidDataException(
                $"Cultivar '{cultivar}' not found in the APSIM resource for {cropName}; " +
                "the calibration cultivar cannot be built on top of it.");

        return node["Command"] is JArray commands
            ? commands.Select(c => (string)c).Where(c => !string.IsNullOrWhiteSpace(c)).ToList()
            : new List<string>();
    }

    /// <summary>
    /// v0.09.10: true if <paramref name="cultivar"/> (name or alias) exists in the APSIM resource
    /// of <paramref name="cropName"/>. Used to reject unknown cultivars when the request is read.
    /// </summary>
    public static bool Exists(string cropName, string cultivar) =>
        !string.IsNullOrWhiteSpace(cultivar) && FindCultivar(Resources.GetOrAdd(cropName, LoadResource), cultivar) != null;

    private static JObject LoadResource(string cropName)
    {
        var assembly = typeof(Models.Core.Simulations).Assembly;
        var name = $"Models.Resources.{cropName}.json";
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"APSIM resource '{name}' not found in {assembly.GetName().Name}.");
        using var reader = new StreamReader(stream);
        return JObject.Parse(reader.ReadToEnd());
    }

    private static JObject FindCultivar(JToken node, string cultivar)
    {
        if (node is JObject obj)
        {
            var type = (string)obj["$type"] ?? "";
            if (type.StartsWith("Models.PMF.Cultivar", StringComparison.Ordinal) && Matches(obj, cultivar))
                return obj;
            if (obj["Children"] is JArray children)
                foreach (var child in children)
                {
                    var hit = FindCultivar(child, cultivar);
                    if (hit != null) return hit;
                }
        }
        return null;
    }

    private static bool Matches(JObject cultivarNode, string cultivar)
    {
        if (string.Equals((string)cultivarNode["Name"], cultivar, StringComparison.OrdinalIgnoreCase))
            return true;
        return cultivarNode["Children"] is JArray children && children.OfType<JObject>().Any(c =>
            ((string)c["$type"] ?? "").Contains("Alias", StringComparison.Ordinal) &&
            string.Equals((string)c["Name"], cultivar, StringComparison.OrdinalIgnoreCase));
    }
}
