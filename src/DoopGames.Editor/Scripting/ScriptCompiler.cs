using System.Reflection;
using System.Runtime.Loader;
using DoopGames.Runtime;
using DoopGames.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace DoopGames.Editor.Scripting;

public readonly record struct ScriptError(string File, int Line, int Column, string Message, bool IsWarning);

public sealed class CompileResult
{
    public bool Success { get; init; }
    public byte[]? Assembly { get; init; }
    public byte[]? Pdb { get; init; }
    public IReadOnlyList<ScriptError> Errors { get; init; } = Array.Empty<ScriptError>();
    public int FileCount { get; init; }
}

/// <summary>
/// Compiles a project's Scripts/*.cs with Roslyn. Scripts get a set of global usings so beginners
/// don't need any <c>using</c> lines: System, System.Linq, Microsoft.Xna.Framework(+Input), DoopGames, DoopGames.Behaviours.
/// </summary>
public static class ScriptCompiler
{
    public static readonly string[] GlobalUsings =
    {
        "System", "System.Collections.Generic", "System.Linq",
        "Microsoft.Xna.Framework", "Microsoft.Xna.Framework.Input", "Microsoft.Xna.Framework.Graphics",
        "DoopGames", "DoopGames.Behaviours", "DoopGames.Audio",
    };

    private static IReadOnlyList<MetadataReference>? _references;

    /// <summary>The .NET framework plus MonoGame, Aether and the Doop engine.</summary>
    public static IReadOnlyList<MetadataReference> References => _references ??= BuildReferences();

    private static IReadOnlyList<MetadataReference> BuildReferences()
    {
        var tpa = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        // What games can use: the engine and the libraries it ships with games (all present in the player too).
        var allowed = new[]
        {
            "MonoGame.Framework", "Aether.Physics2D", typeof(Component).Assembly.GetName().Name!,
            "FontStashSharp.Base", "FontStashSharp.MonoGame",
        };
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return tpa.Where(p =>
            {
                var name = Path.GetFileNameWithoutExtension(p);
                return allowed.Contains(name) || (Path.GetDirectoryName(p) == runtimeDir && IsFrameworkAssembly(name));
            })
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
    }

    /// <summary>
    /// True for .NET's own libraries. In a published (self-contained) editor the framework shares a folder with the
    /// editor's libraries (ImGui, Roslyn), which games must not reference: the player doesn't ship them.
    /// </summary>
    private static bool IsFrameworkAssembly(string name) =>
        name is "mscorlib" or "netstandard" or "System" or "WindowsBase" or "Microsoft.CSharp" or "Microsoft.VisualBasic"
        || name.StartsWith("System.", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.VisualBasic.", StringComparison.Ordinal);

    public static CompileResult Compile(string scriptsDirectory, string assemblyName = DoopProject.ScriptsAssemblyName)
    {
        var files = Directory.Exists(scriptsDirectory)
            ? Directory.GetFiles(scriptsDirectory, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")).ToArray()
            : Array.Empty<string>();
        var sources = files.Select(f => (path: f, text: ReadShared(f))).ToList();
        return Compile(sources, assemblyName);
    }

    public static CompileResult Compile(IReadOnlyList<(string path, string text)> sources, string assemblyName = DoopProject.ScriptsAssemblyName)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = new List<SyntaxTree>
        {
            CSharpSyntaxTree.ParseText(SourceText.From(string.Join("\n", GlobalUsings.Select(u => $"global using {u};")), System.Text.Encoding.UTF8), parse, "GlobalUsings.g.cs"),
        };
        foreach (var (path, text) in sources)
            trees.Add(CSharpSyntaxTree.ParseText(SourceText.From(text, System.Text.Encoding.UTF8), parse, path));

        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Debug,
            nullableContextOptions: NullableContextOptions.Disable,
            allowUnsafe: false);
        var compilation = CSharpCompilation.Create(assemblyName, trees, References, options);

        using var dll = new MemoryStream();
        using var pdb = new MemoryStream();
        var result = compilation.Emit(dll, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));

        var errors = result.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error || (d.Severity == DiagnosticSeverity.Warning && d.WarningLevel <= 1))
            .Select(d =>
            {
                var span = d.Location.GetLineSpan();
                return new ScriptError(Path.GetFileName(span.Path), span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1,
                    d.GetMessage(), d.Severity != DiagnosticSeverity.Error);
            }).ToList();

        return new CompileResult
        {
            Success = result.Success,
            Assembly = result.Success ? dll.ToArray() : null,
            Pdb = result.Success ? pdb.ToArray() : null,
            Errors = errors,
            FileCount = sources.Count,
        };
    }

    private static string ReadShared(string path)
    {
        // Editors often still hold the file open when the watcher fires.
        for (int i = 0; ; i++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);
                return reader.ReadToEnd();
            }
            catch (IOException) when (i < 5) { Thread.Sleep(50); }
        }
    }
}

/// <summary>
/// Watches the project's Scripts folder, recompiles on change and swaps the new assembly in
/// (each version in its own collectible load context so old versions can be unloaded).
/// </summary>
public sealed class ScriptManager : IDisposable
{
    private readonly DoopProject _project;
    private FileSystemWatcher? _watcher;
    private volatile bool _changed;
    private DateTime _changedAt;
    private AssemblyLoadContext? _context;
    private int _generation;

    public ScriptManager(DoopProject project)
    {
        _project = project;
        Directory.CreateDirectory(project.ScriptsDirectory);
        try
        {
            _watcher = new FileSystemWatcher(project.ScriptsDirectory, "*.cs")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
            };
            FileSystemEventHandler onChange = (_, _) => { _changed = true; _changedAt = DateTime.UtcNow; };
            _watcher.Changed += onChange;
            _watcher.Created += onChange;
            _watcher.Deleted += onChange;
            _watcher.Renamed += (_, _) => { _changed = true; _changedAt = DateTime.UtcNow; };
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Can't watch the Scripts folder for changes ({ex.Message}). Use Scripts > Recompile.");
        }
    }

    public Assembly? Current { get; private set; }
    public IReadOnlyList<ScriptError> Errors { get; private set; } = Array.Empty<ScriptError>();
    public bool HasErrors => Errors.Any(e => !e.IsWarning);
    public DateTime LastCompile { get; private set; }
    public bool PendingChanges => _changed;

    /// <summary>Called right before the old assembly is swapped out (save the scene!).</summary>
    public event Action? Reloading;
    /// <summary>Called after the new assembly is registered (reload the scene!).</summary>
    public event Action? Reloaded;

    /// <summary>Recompiles if files changed (debounced). Returns true if scripts were reloaded.</summary>
    public bool Poll(bool allowed)
    {
        if (!_changed || !allowed || (DateTime.UtcNow - _changedAt).TotalMilliseconds < 300) return false;
        _changed = false;
        return Recompile();
    }

    public bool Recompile()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        CompileResult result;
        try { result = ScriptCompiler.Compile(_project.ScriptsDirectory); }
        catch (Exception ex)
        {
            Log.Exception(ex, "Script compiler crashed");
            return false;
        }
        LastCompile = DateTime.Now;
        Errors = result.Errors;
        foreach (var e in result.Errors)
            Log.Write(e.IsWarning ? LogLevel.Warning : LogLevel.Error, $"{e.File}({e.Line},{e.Column}): {e.Message}");

        if (!result.Success)
        {
            Log.Error($"Scripts have errors - the last working version is still in use. ({result.Errors.Count(e => !e.IsWarning)} error(s))");
            return false;
        }

        Reloading?.Invoke();
        if (Current != null) ComponentTypes.Unregister(Current);
        _context?.Unload();
        _context = null;
        Current = null;

        if (result.FileCount > 0)
        {
            _context = new AssemblyLoadContext($"DoopScripts#{++_generation}", isCollectible: true);
            Current = _context.LoadFromStream(new MemoryStream(result.Assembly!), new MemoryStream(result.Pdb!));
            ComponentTypes.Register(Current);
            try
            {
                Directory.CreateDirectory(_project.LibraryDirectory);
                File.WriteAllBytes(_project.ScriptsAssemblyPath, result.Assembly!);
            }
            catch (IOException ex) { Log.Warn($"Couldn't write {_project.ScriptsAssemblyPath}: {ex.Message}"); }
        }
        else if (File.Exists(_project.ScriptsAssemblyPath))
        {
            File.Delete(_project.ScriptsAssemblyPath);
        }

        int count = Current?.GetTypes().Count(ComponentTypes.IsUsable) ?? 0;
        Log.Info($"Scripts compiled in {sw.ElapsedMilliseconds} ms: {result.FileCount} file(s), {count} component(s).");
        Reloaded?.Invoke();
        return true;
    }

    /// <summary>Writes a new script from a template and returns its path.</summary>
    public string CreateScript(string className, string? folder = null)
    {
        className = new string(className.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        if (className.Length == 0 || char.IsDigit(className[0])) className = "My" + className;
        var dir = folder ?? _project.ScriptsDirectory;
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, className + ".cs");
        int n = 2;
        while (File.Exists(path)) path = Path.Combine(dir, $"{className}{n++}.cs");
        var name = Path.GetFileNameWithoutExtension(path);
        File.WriteAllText(path, ScriptTemplate(name));
        return path;
    }

    public static string ScriptTemplate(string className) => $$"""
        // {{className}}: a component you can attach to any GameObject (Inspector > Add Component > Scripts).
        // Save this file and the editor recompiles it automatically.

        public class {{className}} : Component
        {
            // Public fields and properties show up in the Inspector and are saved with the scene.
            public float Speed = 100f;

            // Called once, before the first Update.
            public override void Start()
            {
            }

            // Called every frame.
            public override void Update()
            {
                // Example: move right while the D key is held.
                // if (Input.IsDown(Keys.D)) Transform.Translate(new Vector2(Speed * Time.DeltaTime, 0));
            }
        }
        """;

    /// <summary>
    /// Writes a .csproj next to the scripts so VS Code / Rider / Visual Studio give IntelliSense.
    /// It's only for your IDE; the editor compiles scripts itself.
    /// </summary>
    public void WriteIdeProject()
    {
        var engineDir = AppContext.BaseDirectory;
        string Hint(string file) => Path.Combine(engineDir, file);
        var usings = string.Join("\n", ScriptCompiler.GlobalUsings.Select(u => $"    <Using Include=\"{u}\" />"));
        var csproj = $"""
            <!-- Generated by the doopGames editor for IDE IntelliSense. Safe to delete; it is recreated on open. -->
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <AssemblyName>{DoopProject.ScriptsAssemblyName}</AssemblyName>
                <Nullable>disable</Nullable>
                <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="Scripts/**/*.cs" />
              </ItemGroup>
              <ItemGroup>
            {usings}
              </ItemGroup>
              <ItemGroup>
                <Reference Include="DoopGames.Engine"><HintPath>{Hint("DoopGames.Engine.dll")}</HintPath></Reference>
                <Reference Include="MonoGame.Framework"><HintPath>{Hint("MonoGame.Framework.dll")}</HintPath></Reference>
                <Reference Include="Aether.Physics2D"><HintPath>{Hint("Aether.Physics2D.dll")}</HintPath></Reference>
              </ItemGroup>
            </Project>
            """;
        try
        {
            var safeName = new string(_project.Name.Where(char.IsLetterOrDigit).ToArray());
            File.WriteAllText(Path.Combine(_project.Directory, (safeName.Length > 0 ? safeName : "Game") + ".Scripts.csproj"), csproj);
        }
        catch (IOException ex) { Log.Warn($"Couldn't write IDE project: {ex.Message}"); }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        if (Current != null) ComponentTypes.Unregister(Current);
        _context?.Unload();
    }
}
