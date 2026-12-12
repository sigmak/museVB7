using VB7.Compiler;

// vb7c — VB7 command-line compiler (roadmap phase 2: compiler completion)
// usage: vb7c <input.bas|.cls|.frm|.vbp> <output-dir>
if (args.Length < 2)
{
    Console.Error.WriteLine("usage: vb7c <input.bas|.cls|.frm|.vbp> <output-dir>");
    return 2;
}

var inputPath = Path.GetFullPath(args[0]);
var outDir = Path.GetFullPath(args[1]);
Directory.CreateDirectory(outDir);

try
{
    var (inputs, assemblyName) = await LoadInputs(inputPath);
    var result = VbCompiler.CompileProject(inputs, assemblyName);
    var csPath = Path.Combine(outDir, assemblyName + ".cs");
    var dllPath = Path.Combine(outDir, assemblyName + ".dll");
    await File.WriteAllTextAsync(csPath, result.GeneratedCSharp);
    await File.WriteAllBytesAsync(dllPath, result.Dll);
    await File.WriteAllTextAsync(
        Path.Combine(outDir, assemblyName + ".runtimeconfig.json"),
        VbCompiler.RuntimeConfigJson());
    var runtimeDest = Path.Combine(outDir, "VB7.Runtime.dll");
    File.Copy(typeof(VB7.VB).Assembly.Location, runtimeDest, overwrite: true);

    Console.WriteLine($"generated: {csPath}");
    Console.WriteLine($"compiled:  {dllPath}  {result.Dll.Length:N0} bytes");
    Console.WriteLine($"runtime:   {runtimeDest}  {new FileInfo(runtimeDest).Length:N0} bytes");
    Console.WriteLine($"run:       dotnet {dllPath}");
    return 0;
}
catch (CompileException ex)
{
    Console.Error.WriteLine("vb7c: " + ex.Message);
    return 1;
}

static async Task<(List<ModuleInput> Inputs, string AssemblyName)> LoadInputs(
    string inputPath)
{
    var ext = Path.GetExtension(inputPath).ToLowerInvariant();
    if (ext != ".vbp")
    {
        var kind = ext switch
        {
            ".cls" => ModuleKind.Class,
            ".frm" => ModuleKind.Form,
            _ => ModuleKind.Standard,
        };
        var name = Path.GetFileNameWithoutExtension(inputPath);
        var source = await File.ReadAllTextAsync(inputPath);
        return (new List<ModuleInput> { new(source, name, kind) }, name);
    }

    // .vbp project file: Form=Form1.frm / Module=Mod1; Mod1.bas /
    // Class=Class1; Class1.cls / Name="Project1" / Startup="Form1"
    var projectDir = Path.GetDirectoryName(inputPath)!;
    var inputs = new List<ModuleInput>();
    var assemblyName = Path.GetFileNameWithoutExtension(inputPath);
    foreach (var rawLine in await File.ReadAllLinesAsync(inputPath))
    {
        var line = rawLine.Trim();
        var eq = line.IndexOf('=');
        if (eq < 0) continue;
        var key = line[..eq].Trim();
        var value = line[(eq + 1)..].Trim().Trim('"');
        switch (key.ToLowerInvariant())
        {
            case "name":
                assemblyName = value;
                break;
            case "form":
            {
                var path = ResolveProjectFile(projectDir, value);
                inputs.Add(new ModuleInput(
                    await File.ReadAllTextAsync(path),
                    Path.GetFileNameWithoutExtension(path),
                    ModuleKind.Form));
                break;
            }
            case "module":
            case "class":
            {
                var parts = value.Split(';');
                var moduleName = parts[0].Trim();
                var fileName = parts.Length > 1 ? parts[1].Trim() : moduleName;
                var path = ResolveProjectFile(projectDir, fileName);
                inputs.Add(new ModuleInput(
                    await File.ReadAllTextAsync(path),
                    moduleName,
                    key.Equals("class", StringComparison.OrdinalIgnoreCase)
                        ? ModuleKind.Class
                        : ModuleKind.Standard));
                break;
            }
        }
    }
    if (inputs.Count == 0)
        throw new CompileException($"No Form/Module/Class entries in {inputPath}");
    return (inputs, assemblyName);
}

static string ResolveProjectFile(string projectDir, string value)
{
    var path = Path.IsPathRooted(value) ? value : Path.Combine(projectDir, value);
    path = path.Replace('\\', Path.DirectorySeparatorChar);
    if (!File.Exists(path))
        throw new CompileException($"Project file not found: {value}");
    return path;
}
