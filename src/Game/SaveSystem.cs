using DeepWater.Sim;
using Godot;
using FileAccess = Godot.FileAccess;

namespace DeepWater.Game;

/// <summary>Quick save / quick load (F5 / F9). Save anywhere, resume exactly where you stood.</summary>
public partial class SaveSystem : Node
{
    public const string QuickSlot = "user://voyage_quick.json";

    private ShipController _ship = null!;
    private PlayerController _player = null!;
    private ShipBuilder _model = null!;

    public void Bind(ShipController ship, PlayerController player, ShipBuilder model)
    {
        _ship = ship;
        _player = player;
        _model = model;
    }

    public override void _Ready() => Name = "SaveSystem";

    public override void _Process(double delta)
    {
        if (Input.IsActionJustPressed(Controls.QuickSave)) Save(QuickSlot);
        if (Input.IsActionJustPressed(Controls.QuickLoad)) Load(QuickSlot);
    }

    public void Save(string path)
    {
        var json = SaveSerializer.ToJson(_ship.ToSave(_player.ToSave()));
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file is null)
        {
            Notifications.Post($"Could not save: {FileAccess.GetOpenError()}");
            return;
        }
        file.StoreString(json);
        Notifications.Post($"Saved: {_ship.Clock.Now:HH:mm}, {Geo.Ports[_ship.Route.From].Name} → {Geo.Ports[_ship.Route.To].Name}");
    }

    public void Load(string path)
    {
        if (!FileAccess.FileExists(path))
        {
            Notifications.Post("No saved voyage yet (F5 to save)");
            return;
        }
        try
        {
            var save = SaveSerializer.FromJson(FileAccess.GetFileAsString(path));
            _ship.LoadFrom(save);
            _player.LoadFrom(save.Player);
            _model.BuildCargo(_ship.Cargo);
            Notifications.Post($"Loaded: {_ship.Clock.Now:ddd HH:mm}");
        }
        catch (Exception e)
        {
            GD.PushError($"Load failed: {e}");
            Notifications.Post($"Could not load the voyage: {e.Message}");
        }
    }
}
