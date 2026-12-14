using DeepWater.Game.Instruments;
using DeepWater.Sim;
using Godot;

namespace DeepWater.Game;

/// <summary>
/// First-person crew member. Lives in ship-local space: the deck under the capsule never moves,
/// so walking is steady however the sea behaves. At the helm, the movement keys steer the ship instead.
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    public const float WalkSpeed = 2.6f, SprintSpeed = 5.0f, Gravity = 9.81f, JumpSpeed = 3.6f;
    public const float EyeHeight = 1.65f;
    public const float Fov = 72, ZoomFov = 24;

    /// <summary>0 = camera follows the deck (horizon moves), 1 = camera holds the horizon level (deck moves). Comfort option.</summary>
    public float HorizonLock { get; set; }

    public float MouseSensitivity { get; set; } = 0.0025f;

    private bool _atHelm;

    public bool AtHelm
    {
        get => _atHelm;
        set
        {
            if (_atHelm == value) return;
            _atHelm = value;
            if (value) _ship.Clock.DropToNormal("Took the helm");
        }
    }

    public IInteractable? Focus { get; private set; }

    /// <summary>The screen the player is leaning in to read, if any. Walking stops; the helm still works.</summary>
    public InstrumentScreen? Examining { get; private set; }
    private InstrumentScreen? _lastExamined;
    private float _examineBlend;   // 0 = own eyes, 1 = square on to the screen

    public Camera3D Camera { get; private set; } = null!;
    private Node3D _head = null!;
    private Node3D _stabiliser = null!;
    private ShipController _ship = null!;
    private float _pitch;

    public void Bind(ShipController ship) => _ship = ship;

    public override void _Ready()
    {
        Name = "Player";
        FloorMaxAngle = Mathf.DegToRad(46);
        FloorSnapLength = 0.4f;
        AddChild(new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = 0.3f, Height = 1.8f },
            Position = new Vector3(0, 0.9f, 0),
        });
        _head = new Node3D { Name = "Head", Position = new Vector3(0, EyeHeight, 0) };
        _stabiliser = new Node3D { Name = "Stabiliser" };
        Camera = new Camera3D { Name = "Camera", Current = true, Near = 0.05f, Far = 60000, Fov = Fov };
        AddChild(_head);
        _head.AddChild(_stabiliser);
        _stabiliser.AddChild(Camera);
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    /// <summary>
    /// Input for the player. Main forwards events here: the 3D world lives inside the retro SubViewport,
    /// and it's clearer to route input explicitly than to rely on viewport propagation.
    /// </summary>
    public void HandleInput(InputEvent e)
    {
        if (Examining is not null)
        {
            if (e.IsActionPressed(Controls.ReleaseMouse)) { StopExamining(); return; }
            if (e is InputEventMouseButton) Examining.Display.HandleInput(e);
            if (e is InputEventMouseMotion) return; // head stays put while reading a screen
        }

        if (e is InputEventMouseMotion motion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            float sensitivity = MouseSensitivity * Camera.Fov / Fov; // slower look while zoomed
            RotateY(-motion.Relative.X * sensitivity);
            _pitch = Mathf.Clamp(_pitch - motion.Relative.Y * sensitivity, -1.45f, 1.45f);
            _head.Rotation = new Vector3(_pitch, 0, 0);
        }
        else if (e is InputEventMouseButton { Pressed: true } && Input.MouseMode != Input.MouseModeEnum.Captured)
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
        else if (e.IsActionPressed(Controls.ReleaseMouse))
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
        }
    }

    /// <summary>Lean in to read a screen (or straighten up if already reading it).</summary>
    public void Examine(InstrumentScreen screen)
    {
        if (Examining == screen) { StopExamining(); return; }
        Examining = screen;
        _lastExamined = screen;
    }

    public void StopExamining() => Examining = null;

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var velocity = Velocity;
        if (!IsOnFloor()) velocity.Y -= Gravity * dt;

        if (AtHelm)
        {
            Steer(dt);
            // Plant the feet behind the wheel.
            var target = ShipLayout.HelmPosition + new Vector3(0, 0, 0.75f);
            velocity.X = (target.X - Position.X) * 4;
            velocity.Z = (target.Z - Position.Z) * 4;
        }
        else if (Examining is not null)
        {
            velocity.X = Mathf.MoveToward(velocity.X, 0, 20 * dt);
            velocity.Z = Mathf.MoveToward(velocity.Z, 0, 20 * dt);
        }
        else if (_swept > 0)
        {
            // Off your feet: you go where the water goes until it lets you get up again.
            _swept -= dt;
            var (_, flow) = _ship.DeckWaterAt(Position);
            velocity.X = Mathf.MoveToward(velocity.X, flow.X * 0.85f, 12 * dt);
            velocity.Z = Mathf.MoveToward(velocity.Z, flow.Y * 0.85f, 12 * dt);
        }
        else
        {
            var input = Input.GetVector(Controls.Left, Controls.Right, Controls.Forward, Controls.Back);
            var dir = (Transform.Basis * new Vector3(input.X, 0, input.Y)).Normalized();
            float speed = Input.IsActionPressed(Controls.Sprint) ? SprintSpeed : WalkSpeed;
            velocity.X = Mathf.MoveToward(velocity.X, dir.X * speed, speed * 8 * dt);
            velocity.Z = Mathf.MoveToward(velocity.Z, dir.Z * speed, speed * 8 * dt);
            if (IsOnFloor() && Input.IsActionJustPressed(Controls.Jump)) velocity.Y = JumpSpeed;
            Wade(ref velocity, dt);
        }

        Velocity = velocity;
        MoveAndSlide();

        // Safety net while the ship is a greybox: anyone who falls overboard is fished out onto the bridge.
        if (Position.Y < -2) Position = ShipLayout.HelmPosition + new Vector3(0, 0.2f, 2);
    }

    private float _swept;

    /// <summary>
    /// Green water on deck: knee-deep water drags you along with it, and a fast, deep sheet takes your
    /// feet away for a couple of seconds. The rails keep you aboard; your dignity is on its own.
    /// </summary>
    private void Wade(ref Vector3 velocity, float dt)
    {
        var (depth, flow) = _ship.DeckWaterAt(Position);
        if (depth < 0.05f) return;
        var water = new Vector3(flow.X, 0, flow.Y);
        float pull = Mathf.Clamp(depth * 2.5f, 0, 1) * (1 - Mathf.Exp(-14 * dt));
        velocity.X += (water.X - velocity.X) * pull;
        velocity.Z += (water.Z - velocity.Z) * pull;
        if (depth > 0.35f && water.Length() > 2.5f)
        {
            _swept = 1.8f;
            Notifications.Post("Knocked off your feet by green water. Keep off the foredeck in this. The bosun would like a word.");
        }
    }

    public override void _Process(double delta)
    {
        // Comfort: counter-rotate the camera by part of the ship's pitch and roll to steady the horizon.
        // attitude = yaw · tilt; the sea's "up" seen from the deck is tilt⁻¹ · up.
        var attitude = _ship.Pose.Basis;
        var yaw = new Basis(Vector3.Up, (float)-_ship.State.Heading);
        var tilt = (yaw.Inverse() * attitude).GetRotationQuaternion();
        var level = Quaternion.Identity.Slerp(tilt.Inverse(), HorizonLock);
        var head = _head.GlobalBasis.GetRotationQuaternion();
        _stabiliser.Quaternion = head.Inverse() * level * head;

        // Own eyes first, so focus is found from where the player really stands.
        Camera.Transform = Transform3D.Identity;
        var eye = Camera.GlobalPosition;
        var look = -Camera.GlobalBasis.Z;
        if (Examining is not null)
        {
            Focus = null;
            if (Input.IsActionJustPressed(Controls.Interact)) StopExamining();
        }
        else
        {
            Focus = Interactables.Find(eye, look);
            if (Focus is not null && Input.IsActionJustPressed(Controls.Interact)) Focus.Interact(this);
            else if (AtHelm && Input.IsActionJustPressed(Controls.Interact)) AtHelm = false;
        }

        // Lean in towards (or back from) the screen being read.
        float dt = (float)delta;
        _examineBlend = Mathf.MoveToward(_examineBlend, Examining is null ? 0 : 1, dt * 3.5f);
        if (_examineBlend > 0 && _lastExamined is not null)
        {
            float t = Mathf.SmoothStep(0, 1, _examineBlend);
            Camera.GlobalTransform = Camera.GlobalTransform.InterpolateWith(_lastExamined.ViewPose, t);
        }

        // Right mouse: binoculars-lite.
        bool zoom = Input.IsActionPressed(Controls.Zoom) && Examining is null;
        Camera.Fov = Mathf.Lerp(Camera.Fov, zoom ? ZoomFov : Fov, 1 - Mathf.Exp(-12 * dt));
    }

    /// <summary>
    /// Helm controls: A/D turn the wheel (or nudge the autopilot), W/S step the telegraph,
    /// Space = midships, P = autopilot on the current heading, Z/X = bow thruster.
    /// </summary>
    private void Steer(float dt)
    {
        var s = _ship.State;
        float wheel = Input.GetAxis(Controls.Left, Controls.Right);
        if (s.AutopilotOn)
        {
            if (Input.IsActionJustPressed(Controls.Left)) s.AutopilotHeading = SeaFrame.WrapHeading(s.AutopilotHeading - SeaFrame.Rad(1));
            if (Input.IsActionJustPressed(Controls.Right)) s.AutopilotHeading = SeaFrame.WrapHeading(s.AutopilotHeading + SeaFrame.Rad(1));
        }
        else
        {
            s.RudderOrder = Math.Clamp(s.RudderOrder + wheel * SeaFrame.Rad(18) * dt, -SeaFrame.Rad(35), SeaFrame.Rad(35));
            if (Input.IsActionJustPressed(Controls.Midships)) s.RudderOrder = 0;
        }
        if (Input.IsActionJustPressed(Controls.Forward)) s.Telegraph = Telegraph.Step(s.Telegraph, +1);
        if (Input.IsActionJustPressed(Controls.Back)) s.Telegraph = Telegraph.Step(s.Telegraph, -1);
        if (Input.IsActionJustPressed(Controls.Autopilot))
        {
            s.AutopilotOn = !s.AutopilotOn;
            s.AutopilotHeading = s.Heading;
            if (!s.AutopilotOn) s.RudderOrder = s.Rudder; // take over the wheel where the autopilot left it
        }
        s.BowThruster = Input.GetAxis(Controls.ThrusterPort, Controls.ThrusterStarboard);
    }

    public PlayerSave ToSave() => new(Position.X, Position.Y, Position.Z, Rotation.Y, _pitch, AtHelm);

    public void LoadFrom(PlayerSave save)
    {
        Position = new Vector3((float)save.X, (float)save.Y, (float)save.Z);
        Rotation = new Vector3(0, (float)save.Yaw, 0);
        _pitch = (float)save.Pitch;
        _head.Rotation = new Vector3(_pitch, 0, 0);
        Velocity = Vector3.Zero;
        _atHelm = save.AtHelm;
        Examining = null;
        _examineBlend = 0;
    }
}
