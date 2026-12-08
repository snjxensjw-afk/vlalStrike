using System.Text;
using System.Text.Json;

namespace VlalStrike.Server;

/// <summary>
/// Map whitelists taken from the client's Resources/others/SceneManager.json.
/// A room is only allowed on a map that the game itself lists for that mode.
/// </summary>
public sealed class MapRules
{
    private static readonly string[] DefaultTdm =
    {
        "Bust", "Office", "Rast", "Nauts", "Tecaza", "Bust 2x2", "Pool", "Villa",
        "Skyline", "Turbine", "Compact", "Upload", "Bust 2", "Apache", "Harage",
        "Storage", "Casta"
    };

    private static readonly string[] DefaultZombie =
    {
        "Battleforce", "Playground", "Bust", "Office", "Nauts", "Turbine"
    };

    public IReadOnlyList<string> Tdm { get; }
    public IReadOnlyList<string> Zombie { get; }

    private readonly HashSet<string> _tdmSet;
    private readonly HashSet<string> _zombieSet;

    private MapRules(IReadOnlyList<string> tdm, IReadOnlyList<string> zombie)
    {
        Tdm = tdm;
        Zombie = zombie;
        _tdmSet = new HashSet<string>(tdm, StringComparer.OrdinalIgnoreCase);
        _zombieSet = new HashSet<string>(zombie, StringComparer.OrdinalIgnoreCase);
    }

    public static MapRules Default => new(DefaultTdm, DefaultZombie);

    public static MapRules Load(string path)
    {
        try
        {
            string? text = null;
            string origin = "";
            if (File.Exists(path))
            {
                text = File.ReadAllText(path);
                origin = path;
            }
            else
            {
                // modes.json is packed into the assembly, so a host without a
                // maps folder still gets the real whitelist, not a guess.
                byte[]? embedded = EmbeddedContent.ReadAllBytes("modes.json");
                if (embedded != null)
                {
                    text = Encoding.UTF8.GetString(embedded);
                    origin = "embedded modes.json";
                }
            }

            if (text == null)
            {
                Console.WriteLine("modes file not found and no embedded modes.json, using built-in whitelist: " + path);
                return Default;
            }

            using JsonDocument doc = JsonDocument.Parse(text);
            List<string> tdm = ReadList(doc.RootElement, "tdm", DefaultTdm);
            List<string> zombie = ReadList(doc.RootElement, "zombie", DefaultZombie);
            MapRules rules = new(tdm, zombie);
            Console.WriteLine($"map whitelist: tdm={tdm.Count} zombie={zombie.Count} ({origin})");
            return rules;
        }
        catch (Exception ex)
        {
            Console.WriteLine("modes file error, using built-in whitelist: " + ex.Message);
            return Default;
        }
    }

    private static List<string> ReadList(JsonElement root, string name, string[] fallback)
    {
        if (root.TryGetProperty(name, out JsonElement element) && element.ValueKind == JsonValueKind.Array)
        {
            List<string> list = new();
            foreach (JsonElement item in element.EnumerateArray())
            {
                string? value = item.GetString();
                if (!string.IsNullOrWhiteSpace(value)) list.Add(value.Trim());
            }
            if (list.Count > 0) return list;
        }
        return fallback.ToList();
    }

    /// <summary>
    /// Keep only whitelist entries whose map actually loaded, so a host with a
    /// partial map set still gets working rooms instead of "no whitelisted map".
    /// </summary>
    public MapRules FilteredTo(Dictionary<string, MapData> maps)
    {
        List<string> tdm = new(Tdm.Count);
        List<string> zombie = new(Zombie.Count);
        foreach (string name in Tdm)
        {
            if (maps.TryGetValue(name, out MapData? map) && map.Variant == "default") tdm.Add(name);
        }
        foreach (string name in Zombie)
        {
            if (maps.TryGetValue(name + "#zombie", out MapData? map) && map.IsZombie) zombie.Add(name);
        }

        int skippedTdm = Tdm.Count - tdm.Count;
        int skippedZombie = Zombie.Count - zombie.Count;
        if (skippedTdm + skippedZombie > 0)
        {
            Console.WriteLine($"map whitelist: skipped {skippedTdm} tdm and {skippedZombie} zombie maps that are not available");
        }

        // Fail closed: if a mode has no loaded map from its explicit whitelist,
        // keep that mode unavailable instead of silently allowing arbitrary maps.
        if (tdm.Count == 0)
            Console.WriteLine("map whitelist: TDM disabled because no whitelisted TDM map is loaded");
        if (zombie.Count == 0)
            Console.WriteLine("map whitelist: Zombie disabled because no whitelisted Zombie map is loaded");

        return new MapRules(tdm, zombie);
    }

    public bool Allows(GameMode mode, string mapName)
    {
        if (string.IsNullOrWhiteSpace(mapName)) return false;
        return mode == GameMode.Zombie ? _zombieSet.Contains(mapName) : _tdmSet.Contains(mapName);
    }

    public IReadOnlyList<string> For(GameMode mode) => mode == GameMode.Zombie ? Zombie : Tdm;
}
