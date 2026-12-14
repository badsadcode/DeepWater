using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeepWater.Sim;

/// <summary>Where the player stands, in ship-local coordinates. Halfway along the deck in the rain counts.</summary>
public sealed record PlayerSave(double X, double Y, double Z, double Yaw, double Pitch, bool AtHelm);

public sealed record ContainerSave(string Id, string Destination, double WeightTonnes, bool Reefer, bool HighCube, int Bay, int Row, int Tier);

public sealed record CargoSave(int Bays, int Rows, int HoldTiers, int DeckTiers, IReadOnlyList<ContainerSave> Containers)
{
    public static CargoSave From(CargoPlan plan) => new(plan.Bays, plan.Rows, plan.HoldTiers, plan.DeckTiers,
        plan.All().Select(x => new ContainerSave(x.Box.Id, x.Box.Destination, x.Box.WeightTonnes, x.Box.Reefer, x.Box.HighCube,
            x.Slot.Bay, x.Slot.Row, x.Slot.Tier)).ToList());

    public CargoPlan ToPlan()
    {
        var plan = new CargoPlan(Bays, Rows, HoldTiers, DeckTiers);
        foreach (var c in Containers.OrderBy(c => c.Tier))
        {
            var slot = plan.Place(new Box(c.Id, c.Destination, c.WeightTonnes, c.Reefer, c.HighCube), c.Bay, c.Row);
            if (slot.Tier != c.Tier) throw new InvalidDataException($"Box {c.Id} expected at tier {c.Tier}, landed on {slot.Tier}: gap in stack");
        }
        return plan;
    }
}

public sealed record VoyageSave
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public string RouteId { get; init; } = "";
    public DateTime ShipTime { get; init; }
    public double TimeRate { get; init; } = 1;
    public LatLon Origin { get; init; }
    public required ShipState Ship { get; init; }
    public required PlayerSave Player { get; init; }
    public required CargoSave Cargo { get; init; }
    public double WindFrom { get; init; }
    public double WindSpeed { get; init; }
    public ulong SeaSeed { get; init; }
    /// <summary>Boxes lost overboard this voyage (they're already gone from the cargo plan; this is the tally).</summary>
    public int ContainersLost { get; init; }
}

public static class SaveSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        // Inf/NaN can legitimately appear in derived values; don't let them corrupt a save.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string ToJson(VoyageSave save) => JsonSerializer.Serialize(save, Options);

    public static VoyageSave FromJson(string json)
    {
        var save = JsonSerializer.Deserialize<VoyageSave>(json, Options) ?? throw new InvalidDataException("Empty save");
        if (save.Version > VoyageSave.CurrentVersion)
            throw new InvalidDataException($"Save version {save.Version} is newer than this build ({VoyageSave.CurrentVersion})");
        return save;
    }
}
