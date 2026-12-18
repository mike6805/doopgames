using System.Reflection;
using DoopGames.Serialization;

namespace DoopGames.Runtime;

/// <summary>Loads a project's compiled scripts (Library/DoopScripts.dll) so their components can be used.</summary>
public static class ScriptAssemblies
{
    public static Assembly? LoadForProject(DoopProject project)
    {
        var path = project.ScriptsAssemblyPath;
        if (!File.Exists(path)) return null;
        try
        {
            var asm = Assembly.Load(File.ReadAllBytes(path));
            ComponentTypes.Register(asm);
            return asm;
        }
        catch (Exception ex)
        {
            Log.Exception(ex, "Loading project scripts");
            return null;
        }
    }
}
