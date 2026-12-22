using DoopGames;
using Microsoft.Xna.Framework;

namespace DoopGames.Tests;

public sealed class LifecycleRecorder : Component
{
    public static readonly List<string> Calls = new();
    public string Label = "";
    public override void Awake() => Calls.Add(Label + ":Awake");
    public override void OnEnable() => Calls.Add(Label + ":OnEnable");
    public override void Start() => Calls.Add(Label + ":Start");
    public override void Update() => Calls.Add(Label + ":Update");
    public override void OnDisable() => Calls.Add(Label + ":OnDisable");
    public override void OnDestroy() => Calls.Add(Label + ":OnDestroy");
}

public sealed class Everything : Component
{
    public int Number = 7;
    public float Speed { get; set; } = 1.5f;
    public string Text = "hi";
    public bool Flag;
    public Vector2 Point = new(1, 2);
    public Color Tint = Color.Red;
    public RigidbodyType Kind = RigidbodyType.Kinematic;
    public GameObject? Target;
    public Rigidbody2D? Body;
    public List<int> Numbers = new() { 1, 2, 3 };
    public Vector2[] Path = { new(0, 0), new(5, 5) };
    [DontSerialize] public int NotSaved = 99;
}

public sealed class CollisionRecorder : Component
{
    public readonly List<string> Events = new();
    public Vector2 LastNormal;
    public override void OnCollisionEnter(Collision c) { Events.Add("enter:" + c.GameObject.Name); LastNormal = c.Normal; }
    public override void OnCollisionExit(Collision c) => Events.Add("exit:" + c.GameObject.Name);
    public override void OnTriggerEnter(Collider2D other) => Events.Add("trigger:" + other.GameObject.Name);
    public override void OnTriggerExit(Collider2D other) => Events.Add("untrigger:" + other.GameObject.Name);
}

public sealed class Thrower : Component
{
    public override void Update() => throw new InvalidOperationException("boom");
}

public sealed class SpawnOnStart : Component
{
    public GameObject? Template;
    public GameObject? Spawned;
    public override void Start() { if (Template != null) Spawned = Instantiate(Template, new Vector2(500, 0)); }
}

internal static class TestSetup
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Init()
    {
        DoopGames.Serialization.ComponentTypes.Register(typeof(TestSetup).Assembly);
        // Give OpenAL a silent output device, so audio code really runs on machines without sound hardware (CI).
        // OpenAL reads the native environment, which .NET's SetEnvironmentVariable doesn't change on Linux/macOS.
        if (Environment.GetEnvironmentVariable("ALSOFT_DRIVERS") == null)
        {
            Environment.SetEnvironmentVariable("ALSOFT_DRIVERS", "null");
            if (!OperatingSystem.IsWindows()) setenv("ALSOFT_DRIVERS", "null", 1);
        }
    }

    [System.Runtime.InteropServices.DllImport("libc", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
    private static extern int setenv(string name, string value, int overwrite);
}
