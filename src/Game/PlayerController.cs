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
        Camera = new Camera3D { Name = "Camera", Current = true, Near = 0.05f, Far = 60000, Fov = 72 };
        AddChild(_head);
        _head.AddChild(_stabiliser);
        _stabiliser.AddChild(Camera);
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion motion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            RotateY(-motion.Relative.X * MouseSensitivity);
            _pitch = Mathf.Clamp(_pitch - motion.Relative.Y * MouseSensitivity, -1.45f, 1.45f);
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
        else
        {
            var input = Input.GetVector(Controls.Left, Controls.Right, Controls.Forward, Controls.Back);
            var dir = (Transform.Basis * new Vector3(input.X, 0, input.Y)).Normalized();
            float speed = Input.IsActionPressed(Controls.Sprint) ? SprintSpeed : WalkSpeed;
            velocity.X = Mathf.MoveToward(velocity.X, dir.X * speed, speed * 8 * dt);
            velocity.Z = Mathf.MoveToward(velocity.Z, dir.Z * speed, speed * 8 * dt);
            if (IsOnFloor() && Input.IsActionJustPressed(Controls.Jump)) velocity.Y = JumpSpeed;
        }

        Velocity = velocity;
        MoveAndSlide();

        // Safety net while the ship is a greybox: anyone who falls overboard is fished out onto the bridge.
        if (Position.Y < -2) Position = ShipLayout.HelmPosition + new Vector3(0, 0.2f, 2);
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

        var eye = Camera.GlobalPosition;
        var look = -Camera.GlobalBasis.Z;
        Focus = Interactables.Find(eye, look);
        if (Focus is not null && Input.IsActionJustPressed(Controls.Interact)) Focus.Interact(this);
        else if (AtHelm && Input.IsActionJustPressed(Controls.Interact)) AtHelm = false;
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
    }
}
