using Godot;

namespace DeepWater.Game;

/// <summary>
/// A BadCharacters crew member with a simple job: stand at a station doing something, or patrol a
/// route and stop now and then to work. Proper schedules (watches, meals, sleep) come later.
/// </summary>
public partial class CrewMember : Node3D, IInteractable
{
    public const float WalkSpeed = 1.25f; // BadCharacters' Walk clip is tuned for an ordinary walking pace

    private GltfActor _actor = null!;
    private readonly string _path;
    private readonly string _displayName;
    private readonly string[] _lines;
    private readonly string _workClip;
    private readonly List<Vector3> _patrol;
    private readonly RandomNumberGenerator _rng = new();
    private int _next;
    private float _pause;
    private bool _arrived = true; // at a patrol point (as opposed to stopped mid-walk for a chat)

    public Vector3 InteractPosition => GlobalPosition + new Vector3(0, 1.5f, 0);
    public float InteractRange => 2.2f;
    public string Prompt => $"E  Talk to {_displayName}";

    /// <summary>When this says so, the crew member has gone inside (deck work stops in heavy weather) and isn't drawn.</summary>
    public Func<bool>? OffDeck { get; set; }

    /// <param name="patrol">One point = stand there. Several = walk between them, working at each.</param>
    public CrewMember(string path, string displayName, string workClip, IEnumerable<Vector3> patrol, float facing, params string[] lines)
    {
        _path = path;
        _displayName = displayName;
        _workClip = workClip;
        _patrol = patrol.ToList();
        _lines = lines;
        Name = displayName.Replace(" ", "");
        Position = _patrol[0];
        Rotation = new Vector3(0, facing, 0);
    }

    public override void _Ready()
    {
        _actor = GltfActor.Load(_path, "Model");
        AddChild(_actor);
        _rng.Randomize();
        _actor.Play(_workClip);
        _pause = _rng.RandfRange(5, 20);
        Interactables.Add(this);
    }

    public override void _ExitTree() => Interactables.Remove(this);

    public void Interact(PlayerController player)
    {
        Notifications.Post($"{_displayName}: “{_lines[_rng.RandiRange(0, _lines.Length - 1)]}”");
        _actor.Play("Talk", 0.3f);
        _pause = Mathf.Max(_pause, 4);
        _actor.FaceTowards(player.GlobalPosition - GlobalPosition, 1, 100);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        bool away = OffDeck?.Invoke() == true;
        if (away == Visible)
        {
            Visible = !away;
            if (away) Interactables.Remove(this);
            else Interactables.Add(this);
        }
        if (away) return;
        if (_patrol.Count < 2)
        {
            // Station keeper: back to work once the chat is over.
            _pause -= dt;
            if (_pause <= 0 && _actor.CurrentClip == "Talk") _actor.Play(_workClip, 0.4f);
            return;
        }
        if (_pause > 0)
        {
            _pause -= dt;
            if (_pause <= 0 && _arrived)
            {
                _next = (_next + 1) % _patrol.Count;
                _arrived = false;
            }
            return;
        }
        var to = _patrol[_next] - Position;
        to.Y = 0;
        float dist = to.Length();
        if (dist < 0.2f)
        {
            _arrived = true;
            _pause = _rng.RandfRange(8, 25);
            _actor.Play(_workClip, 0.4f);
            return;
        }
        _actor.Play("Walk", 0.3f);
        _actor.FaceTowards(to, dt);
        Position += to / dist * Mathf.Min(dist, WalkSpeed * dt);
    }
}
