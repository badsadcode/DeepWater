using Godot;

namespace DeepWater.Game;

/// <summary>
/// Parent of everything that is NOT the ship: sea, sky lights, other vessels, ports.
/// The ship (and the player on it) stays at the scene origin and never moves; this node applies
/// the inverse of the ship's pose to the rest of the world. Walking stays rock-steady relative to
/// the deck while the horizon heaves beyond the railings, and float precision never depends on how
/// far from Rotterdam we are. See docs/ARCHITECTURE.md.
/// </summary>
public partial class WorldAnchor : Node3D
{
    private ShipController _ship = null!;

    public void Bind(ShipController ship) => _ship = ship;

    public override void _Ready()
    {
        Name = "World";
        ProcessPriority = -50;
    }

    public override void _Process(double delta)
    {
        Transform = _ship.Pose.AffineInverse();
    }

    /// <summary>Places a sea-frame position (double, metres) relative to the ship, in anchor-local coordinates.</summary>
    public Vector3 SeaToLocal(double east, double up, double north) =>
        GodotSea.ToGodot(east - _ship.State.East, up, north - _ship.State.North);
}
