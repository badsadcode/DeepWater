using Godot;

namespace DeepWater.Game;

/// <summary>Something the player can use by looking at it and pressing E.</summary>
public interface IInteractable
{
    Vector3 InteractPosition { get; }
    float InteractRange { get; }
    string Prompt { get; }
    void Interact(PlayerController player);
}

/// <summary>All interactables currently aboard. Tiny on purpose: there are tens of these, not thousands.</summary>
public static class Interactables
{
    private static readonly List<IInteractable> All = new();

    public static void Add(IInteractable item) => All.Add(item);

    public static void Remove(IInteractable item) => All.Remove(item);

    /// <summary>The closest interactable in reach that the player is roughly looking at.</summary>
    public static IInteractable? Find(Vector3 eye, Vector3 lookDir)
    {
        IInteractable? best = null;
        float bestScore = float.MaxValue;
        foreach (var item in All)
        {
            var to = item.InteractPosition - eye;
            float dist = to.Length();
            if (dist > item.InteractRange) continue;
            float facing = dist < 0.01f ? 1 : to.Normalized().Dot(lookDir);
            if (facing < 0.55f) continue;
            float score = dist * (2 - facing);
            if (score < bestScore) { bestScore = score; best = item; }
        }
        return best;
    }
}

/// <summary>The helm stand. Interact to take the wheel; interact again to step away.</summary>
public partial class HelmStation : Node3D, IInteractable
{
    public Vector3 InteractPosition => ShipLayout.HelmPosition + new Vector3(0, 1.1f, 0);
    public float InteractRange => 1.8f;
    public string Prompt => _player?.AtHelm == true ? "E  Step away from the helm" : "E  Take the helm";

    private PlayerController? _player;

    public override void _EnterTree() => Interactables.Add(this);

    public override void _ExitTree() => Interactables.Remove(this);

    public void Interact(PlayerController player)
    {
        _player = player;
        player.AtHelm = !player.AtHelm;
    }
}
