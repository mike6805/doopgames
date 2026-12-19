using DoopGames.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DoopGames.Editor.Scripting;

/// <summary>
/// "Eject to Script": copies a built-in component's source into the project as a script the user owns,
/// renamed so it doesn't clash with the original. The engine ships the source of its ejectable components
/// as embedded resources (DoopGames.Source.*.cs).
/// </summary>
public static class ComponentEjector
{
    private const string ResourcePrefix = "DoopGames.Source.";
    private static Dictionary<string, (SyntaxTree tree, ClassDeclarationSyntax cls)>? _classes;

    /// <summary>Built-in component types whose source is available.</summary>
    public static bool CanEject(Type type) => type.Assembly == typeof(Component).Assembly && FindClass(type) != null;

    /// <summary>A free class name for the ejected copy: "MyPlatformerController", then "MyPlatformerController2"...</summary>
    public static string SuggestName(Type type, Func<string, bool> taken)
    {
        var name = "My" + type.Name;
        if (!taken(name)) return name;
        for (int i = 2; ; i++) if (!taken(name + i)) return name + i;
    }

    /// <summary>The source of a new script holding a renamed copy of <paramref name="type"/>.</summary>
    public static string MakeScript(Type type, string newName)
    {
        var found = FindClass(type) ?? throw new InvalidOperationException($"{type.Name} can't be ejected.");
        var (tree, cls) = found;
        var root = (CompilationUnitSyntax)tree.GetRoot();

        // Rename the class (and anything inside it that names the class, like GetComponent<PlatformerController>()).
        var renamed = cls.ReplaceTokens(
            cls.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == type.Name),
            (t, _) => SyntaxFactory.Identifier(t.LeadingTrivia, newName, t.TrailingTrivia));
        renamed = ((ClassDeclarationSyntax)renamed).WithIdentifier(
            SyntaxFactory.Identifier(cls.Identifier.LeadingTrivia, newName, cls.Identifier.TrailingTrivia));

        // Drop [AddComponentMenu]: scripts are listed under "Scripts" in Add Component automatically.
        var lists = new List<AttributeListSyntax>();
        foreach (var list in renamed.AttributeLists)
        {
            var kept = list.Attributes.Where(a => !a.Name.ToString().StartsWith("AddComponentMenu")).ToList();
            if (kept.Count > 0) lists.Add(list.WithAttributes(SyntaxFactory.SeparatedList(kept)));
        }
        renamed = renamed.WithAttributeLists(SyntaxFactory.List(lists));

        var usings = root.Usings.Select(u => u.ToString().Trim())
            .Where(u => !ScriptCompiler.GlobalUsings.Any(g => u == $"using {g};"))
            .ToList();
        var header = $"""
            // Ejected from doopGames' built-in "{SerializedMember.Nicify(type.Name)}" ({type.FullName}).
            // It's your script now: change anything. Saving recompiles it, and objects using it keep their settings.

            """;
        // Keep the class's own comments (its <summary>), not file comments that happen to sit above it.
        var leading = cls.GetLeadingTrivia().ToFullString().Replace("\r\n", "\n");
        int gap = leading.LastIndexOf("\n\n", StringComparison.Ordinal);
        if (gap >= 0) leading = leading[(gap + 2)..];
        var body = leading + renamed.WithoutLeadingTrivia().ToFullString().Replace("\r\n", "\n").TrimEnd();
        // The engine's code uses nullable annotations (Thing?); turn them on for this file only.
        return header + "\n#nullable enable\n\n" + (usings.Count > 0 ? string.Join("\n", usings) + "\n\n" : "") + body + "\n";
    }

    private static (SyntaxTree tree, ClassDeclarationSyntax cls)? FindClass(Type type)
    {
        _classes ??= LoadSources();
        return _classes.TryGetValue(type.FullName ?? type.Name, out var found) ? found : null;
    }

    /// <summary>Parses every embedded source file and indexes its classes by full name.</summary>
    private static Dictionary<string, (SyntaxTree, ClassDeclarationSyntax)> LoadSources()
    {
        var result = new Dictionary<string, (SyntaxTree, ClassDeclarationSyntax)>();
        var asm = typeof(Component).Assembly;
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix) && n.EndsWith(".cs")))
        {
            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            var tree = CSharpSyntaxTree.ParseText(reader.ReadToEnd());
            var root = tree.GetCompilationUnitRoot();
            var ns = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString();
            foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (cls.Parent is ClassDeclarationSyntax) continue; // nested
                result[ns != null ? $"{ns}.{cls.Identifier.ValueText}" : cls.Identifier.ValueText] = (tree, cls);
            }
        }
        return result;
    }
}
