using Godot;

namespace DeepWater.Game;

/// <summary>
/// Wraps a generated GLB (BadCharacters or BadZoo): instantiates it, finds its AnimationPlayer,
/// wires up the LOD meshes and plays clips by name. Both generators share the conventions this relies on:
/// metres, +Y up, facing +Z, feet on y = 0, clips named in plain English (Idle, Walk, Sit…).
/// </summary>
public partial class GltfActor : Node3D
{
    public AnimationPlayer? Animator { get; private set; }
    public Node3D Model { get; private set; } = null!;
    public string CurrentClip { get; private set; } = "";

    /// <summary>Clips that should loop. Generated GLBs mark this in glTF extras, which Godot doesn't import; we list them.</summary>
    private static readonly HashSet<string> Looping = new()
    {
        "Idle", "Walk", "Run", "Trot", "Gallop", "Eat", "Sit", "Sleep", "Talk", "Drink", "Wave", "Hammer", "Weld",
        "SitIdle", "SitType", "SitEat", "SitDrink", "LadderUp", "LadderDown", "RaiseAnchor", "Swim",
    };

    public static GltfActor Load(string path, string name)
    {
        var actor = new GltfActor { Name = name };
        var scene = GD.Load<PackedScene>(path);
        if (scene is null)
        {
            GD.PushWarning($"{path} not found or not imported yet: run tools/assets/generate.sh, then open the project in the editor once.");
            actor.Model = new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.25f, Height = 1.7f }, Position = new Vector3(0, 0.85f, 0) };
            actor.AddChild(actor.Model);
            return actor;
        }
        actor.Model = scene.Instantiate<Node3D>();
        actor.AddChild(actor.Model);
        actor.Animator = actor.Model.FindChildren("*", "AnimationPlayer", true, false).OfType<AnimationPlayer>().FirstOrDefault();
        SetUpLods(actor.Model);
        if (actor.Animator is not null)
            foreach (var clip in actor.Animator.GetAnimationList())
                if (Looping.Contains(clip)) actor.Animator.GetAnimation(clip).LoopMode = Animation.LoopModeEnum.Linear;
        return actor;
    }

    /// <summary>BadCharacters exports Name_LOD0/1/2 meshes on one skeleton: show one at a time by distance.</summary>
    private static void SetUpLods(Node root)
    {
        foreach (var mesh in root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            string n = mesh.Name;
            if (n.EndsWith("_LOD0")) mesh.VisibilityRangeEnd = 18;
            else if (n.EndsWith("_LOD1")) { mesh.VisibilityRangeBegin = 18; mesh.VisibilityRangeEnd = 55; }
            else if (n.EndsWith("_LOD2")) mesh.VisibilityRangeBegin = 55;
            PointSample(mesh);
        }
    }

    /// <summary>Crunchy, point-sampled textures to match the low-res look (the imported materials are shared, so this is once per model).</summary>
    private static void PointSample(MeshInstance3D mesh)
    {
        if (mesh.Mesh is null) return;
        for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
            if (mesh.Mesh.SurfaceGetMaterial(i) is BaseMaterial3D m) m.TextureFilter = BaseMaterial3D.TextureFilterEnum.NearestWithMipmaps;
    }

    public bool Has(string clip) => Animator?.HasAnimation(clip) == true;

    /// <summary>Cross-fades to a clip. Speed scales playback (match it to how fast the actor really moves).</summary>
    public void Play(string clip, float blend = 0.3f, float speed = 1)
    {
        if (Animator is null || !Has(clip)) return;
        Animator.SpeedScale = speed;
        if (CurrentClip == clip) return;
        CurrentClip = clip;
        Animator.Play(clip, blend);
    }

    /// <summary>Turns smoothly to face a ship-local direction (models face +Z).</summary>
    public void FaceTowards(Vector3 direction, float dt, float turnRate = 4)
    {
        direction.Y = 0;
        if (direction.LengthSquared() < 1e-6f) return;
        float target = Mathf.Atan2(direction.X, direction.Z);
        Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, target, Mathf.Min(1, turnRate * dt)), 0);
    }
}
