using Godot;

namespace DeepWater.Game;

/// <summary>
/// Haddock, the ship's cat. Orange tabby, BadZoo cat seed 7 (born "Marmalade", renamed on joining).
/// Gameplay value: none. Morale value: considerable.
///
/// Behaviour: strolls the main-deck walkways, loafs, sleeps in inconvenient places, and now and then
/// comes to sit directly in front of you and look up. Doesn't save: cats are never where you left them.
/// </summary>
public partial class Haddock : Node3D, IInteractable
{
    private enum Mood { Loafing, Strolling, Pestering, Returning }

    // From the GLB's clip extras (BadZoo RIG.md: move the root at `speed` to keep feet planted).
    private const float WalkClipSpeed = 0.227f, TrotClipSpeed = 0.876f;

    private static readonly string[] PetResponses =
    {
        "Haddock tolerates this.",
        "Haddock purrs like a small diesel.",
        "Haddock regards you with mild contempt.",
        "Haddock headbutts your hand. Promotion pending.",
        "Haddock has been fed. Haddock claims otherwise.",
        "Haddock is busy. Haddock is always busy.",
    };

    private GltfActor _actor = null!;
    private PlayerController _player = null!;
    private readonly List<Vector3> _loop = ShipLayout.DeckLoop();
    private readonly RandomNumberGenerator _rng = new();
    private Mood _mood = Mood.Loafing;
    private float _timer = 5;
    private int _waypoint;
    private int _direction = 1;
    private int _legsLeft;
    private Vector3 _target;
    private float _pesterCooldown = 20;
    private string _loafClip = "Sit";

    public Vector3 InteractPosition => GlobalPosition + new Vector3(0, 0.25f, 0);
    public float InteractRange => 1.6f;
    public string Prompt => "E  Pet Haddock";

    public void Bind(PlayerController player) => _player = player;

    public override void _Ready()
    {
        Name = "Haddock";
        _actor = GltfActor.Load("res://assets/generated/animals/haddock.glb", "Model");
        AddChild(_actor);
        _rng.Randomize();
        _waypoint = 0;
        Position = _loop[_waypoint];
        _actor.Play("Sit");
        Interactables.Add(this);
    }

    public override void _ExitTree() => Interactables.Remove(this);

    public void Interact(PlayerController player)
    {
        Notifications.Post(PetResponses[_rng.RandiRange(0, PetResponses.Length - 1)]);
        _actor.Play(_rng.Randf() < 0.3f ? "Roar" : "Sit", 0.2f); // the "Roar" is, at this size, a meow
        _mood = Mood.Loafing;
        _loafClip = "Sit";
        _timer = 6;
        _actor.FaceTowards(player.GlobalPosition - GlobalPosition, 1, 100);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _timer -= dt;
        _pesterCooldown -= dt;

        switch (_mood)
        {
            case Mood.Loafing:
                if (_actor.CurrentClip == "Roar" && _actor.Animator?.IsPlaying() == false) _actor.Play(_loafClip);
                if (_timer <= 0) StartStroll();
                else if (_loafClip != "Sleep") ConsiderPestering();
                break;

            case Mood.Strolling:
                if (MoveTo(_loop[_waypoint], TrotClipSpeed, "Trot", dt))
                {
                    if (--_legsLeft <= 0) Loaf();
                    else _waypoint = Mod(_waypoint + _direction, _loop.Count);
                }
                ConsiderPestering();
                break;

            case Mood.Pestering:
                // Sit right where you'll trip over it, facing you. Follow if you walk off.
                var spot = _player.GlobalPosition - _player.GlobalBasis.Z * 0.8f;
                spot.Y = ShipLayout.MainDeck;
                if (spot.DistanceTo(Position) > 1.6f && _timer > 0)
                {
                    MoveTo(spot, WalkClipSpeed * 2.5f, "Walk", dt);
                }
                else
                {
                    _actor.Play("Sit");
                    _actor.FaceTowards(_player.GlobalPosition - GlobalPosition, dt);
                }
                if (_timer <= 0 || !PlayerOnDeckNear(12)) { _mood = Mood.Returning; _target = _loop[_waypoint]; }
                break;

            case Mood.Returning:
                if (MoveTo(_target, TrotClipSpeed, "Trot", dt)) Loaf();
                break;
        }
    }

    private void StartStroll()
    {
        _mood = Mood.Strolling;
        _legsLeft = _rng.RandiRange(1, 5);
        if (_rng.Randf() < 0.3f) _direction = -_direction;
        _waypoint = Mod(_waypoint + _direction, _loop.Count);
    }

    private void Loaf()
    {
        _mood = Mood.Loafing;
        float roll = _rng.Randf();
        (_loafClip, _timer) = roll switch
        {
            < 0.45f => ("Sit", _rng.RandfRange(10, 40)),
            < 0.8f => ("Sleep", _rng.RandfRange(40, 150)),
            _ => ("Eat", _rng.RandfRange(6, 15)), // sniffing a lashing rod with great interest
        };
        _actor.Play(_loafClip, 0.5f);
    }

    private void ConsiderPestering()
    {
        if (_pesterCooldown > 0 || !PlayerOnDeckNear(8)) return;
        _pesterCooldown = _rng.RandfRange(25, 60);
        if (_rng.Randf() > 0.5f || !ClearPathTo(_player.GlobalPosition)) return;
        _mood = Mood.Pestering;
        _timer = _rng.RandfRange(20, 60);
    }

    private bool PlayerOnDeckNear(float range) =>
        Mathf.Abs(_player.GlobalPosition.Y - ShipLayout.MainDeck) < 1.0f && _player.GlobalPosition.DistanceTo(GlobalPosition) < range;

    private bool ClearPathTo(Vector3 to)
    {
        var from = GlobalPosition + Vector3.Up * 0.25f;
        var query = PhysicsRayQueryParameters3D.Create(from, to + Vector3.Up * 0.25f);
        query.Exclude = new Godot.Collections.Array<Rid> { _player.GetRid() };
        return GetWorld3D().DirectSpaceState.IntersectRay(query).Count == 0;
    }

    /// <summary>Moves towards a point at a speed matched to the clip. Returns true on arrival.</summary>
    private bool MoveTo(Vector3 target, float speed, string clip, float dt)
    {
        var to = target - Position;
        to.Y = 0;
        float dist = to.Length();
        if (dist < 0.15f) return true;
        float clipSpeed = clip == "Walk" ? WalkClipSpeed : TrotClipSpeed;
        _actor.Play(clip, 0.3f, speed / clipSpeed);
        _actor.FaceTowards(to, dt, 6);
        Position += to / dist * Mathf.Min(dist, speed * dt);
        return false;
    }

    private static int Mod(int a, int n) => ((a % n) + n) % n;
}
