using Godot;

namespace DeepWater.Game;

/// <summary>
/// Input actions, registered in code so they live in version control as readable C#
/// rather than as serialized events in project.godot. Rebinding UI can come later.
/// </summary>
public static class Controls
{
    public const string Forward = "move_forward", Back = "move_back", Left = "move_left", Right = "move_right";
    public const string Sprint = "sprint", Jump = "jump", Interact = "interact";
    public const string Horn = "horn", Pew = "horn_pew";
    public const string TimeFaster = "time_faster", TimeSlower = "time_slower";
    public const string Midships = "helm_midships", Autopilot = "helm_autopilot";
    public const string ThrusterPort = "thruster_port", ThrusterStarboard = "thruster_starboard";
    public const string QuickSave = "quick_save", QuickLoad = "quick_load";
    public const string ComfortCycle = "comfort_cycle", Help = "toggle_help", ReleaseMouse = "release_mouse";
    public const string Zoom = "zoom", DebugReadout = "debug_readout", RetroCycle = "retro_cycle", WeatherCycle = "weather_cycle";

    public static void Register()
    {
        Add(Forward, Key.W); Add(Back, Key.S); Add(Left, Key.A); Add(Right, Key.D);
        Add(Sprint, Key.Shift); Add(Jump, Key.Space); Add(Interact, Key.E);
        Add(Horn, Key.H);
        Add(Pew, Key.J);
        Add(TimeFaster, Key.Bracketright); Add(TimeSlower, Key.Bracketleft);
        Add(Midships, Key.Space); Add(Autopilot, Key.P);
        Add(ThrusterPort, Key.Z); Add(ThrusterStarboard, Key.X);
        Add(QuickSave, Key.F5); Add(QuickLoad, Key.F9);
        Add(ComfortCycle, Key.F6); Add(Help, Key.F1); Add(ReleaseMouse, Key.Escape);
        Add(DebugReadout, Key.F2); Add(RetroCycle, Key.F7); Add(WeatherCycle, Key.F8);
        AddMouse(Zoom, MouseButton.Right);
    }

    private static void AddMouse(string action, MouseButton button)
    {
        if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        InputMap.ActionAddEvent(action, new InputEventMouseButton { ButtonIndex = button });
    }

    private static void Add(string action, Key key)
    {
        if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
    }
}
