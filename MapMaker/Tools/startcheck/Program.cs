// Loads the finished mod outside the game and starts everything that doesn't need Unity, to find files that aren't in it.
//   startcheck <MapMaker.dll> <game folder>
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

string dll = Path.GetFullPath(args[0]), loader = Path.Combine(args[1], "MelonLoader");
AssemblyLoadContext.Default.Resolving += (context, name) =>
    new[] { "net6", "Il2CppAssemblies" }.Select(f => Path.Combine(loader, f, name.Name + ".dll")).Where(File.Exists).Select(context.LoadFromAssemblyPath).FirstOrDefault();
Assembly mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
int done = 0, bad = 0;
foreach (Type type in mod.GetTypes().Where(t => t.Namespace is "MapMaker.Data" or "MapMaker.Editor" or "MapMaker.Net" && !t.ContainsGenericParameters && t.Name != "EditorWindow" && t.DeclaringType?.Name != "EditorWindow"))
    try { RuntimeHelpers.RunClassConstructor(type.TypeHandle); done++; }
    catch (Exception ex) { bad++; Exception why = ex; while (why.InnerException != null) why = why.InnerException; Console.WriteLine($"{type.FullName}: {why.Message}"); }
// Read when somebody opens the editor: without the files these lists would be empty.
foreach (string list in new[] { "Rooms", "Starts", "Spots" })
    try
    {
        var made = (System.Collections.ICollection)mod.GetType("MapMaker.Data.Presets").GetProperty(list).GetValue(null);
        if (made.Count < 2) { bad++; Console.WriteLine($"Presets.{list}: {made.Count} in the mod"); }
    }
    catch (Exception ex) { bad++; Console.WriteLine($"Presets.{list}: {(ex.InnerException ?? ex).Message}"); }
Console.WriteLine($"{done} started, {bad} to look at");
return bad == 0 ? 0 : 1;
