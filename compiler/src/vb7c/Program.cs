using VB7.Compiler;

// vb7c — VB7 command-line compiler (roadmap phase 3A: WinForms forms)
// usage: vb7c <input.bas|.cls|.frm|.vbp> <output-dir> [--headless]
//
// A project with forms compiles to a win-x64 framework-dependent
// WinForms exe (apphost + dll + runtimeconfig + deps.json +
// VB7.Runtime.dll + VB7.WinForms.dll) — the PascalABC.NET model:
// small exe, shared .NET 10 Desktop Runtime. --headless keeps the
// phase-2 dll output with VBControl stubs (runs anywhere, used by
// the samples harness). .bas/.cls inputs always produce a dll.
var positional = args.Where(a => !a.StartsWith("--")).ToArray();
var headless = args.Contains("--headless");
if (positional.Length < 2)
{
    Console.Error.WriteLine(
        "usage: vb7c <input.bas|.cls|.frm|.vbp> <output-dir> [--headless]");
    return 2;
}

var inputPath = Path.GetFullPath(positional[0]);
var outDir = Path.GetFullPath(positional[1]);
Directory.CreateDirectory(outDir);

try
{
    var project = await LoadInputs(inputPath);
    var hasForms = project.Inputs.Any(i => i.KindHint == ModuleKind.Form);
    var winForms = hasForms && !headless;
    string? startupForm = null;
    if (winForms)
    {
        startupForm = project.StartupForm;
        if (startupForm is null && !project.StartupIsSubMain)
        {
            // No Startup= in the .vbp: first form wins (VB6 default
            // is the first form added to the project).
            var firstForm = project.Inputs.First(i => i.KindHint == ModuleKind.Form);
            startupForm = FrmParser.HasDesignerSection(firstForm.Source)
                ? FrmParser.Parse(firstForm.Source).Name
                : firstForm.ModuleName;
        }
    }

    var result = VbCompiler.CompileProject(project.Inputs, project.AssemblyName,
        new CompileOptions(winForms, startupForm));
    var csPath = Path.Combine(outDir, project.AssemblyName + ".cs");
    var dllPath = Path.Combine(outDir, project.AssemblyName + ".dll");
    await File.WriteAllTextAsync(csPath, result.GeneratedCSharp);
    await File.WriteAllBytesAsync(dllPath, result.Dll);
    await File.WriteAllTextAsync(
        Path.Combine(outDir, project.AssemblyName + ".runtimeconfig.json"),
        VbCompiler.RuntimeConfigJson(winForms));
    var runtimeDest = Path.Combine(outDir, "VB7.Runtime.dll");
    File.Copy(typeof(VB7.VB).Assembly.Location, runtimeDest, overwrite: true);

    Console.WriteLine($"generated: {csPath}");
    if (winForms)
    {
        var exePath = Path.Combine(outDir, project.AssemblyName + ".exe");
        var apphost = VbCompiler.CreateAppHost(project.AssemblyName + ".dll");
        await File.WriteAllBytesAsync(exePath, apphost);
        await File.WriteAllTextAsync(
            Path.Combine(outDir, project.AssemblyName + ".deps.json"),
            VbCompiler.DepsJson(project.AssemblyName));
        var winFormsDll = VbCompiler.FindWinFormsAssembly()
            ?? throw new CompileException("VB7.WinForms.dll not found");
        var winFormsDest = Path.Combine(outDir, "VB7.WinForms.dll");
        File.Copy(winFormsDll, winFormsDest, overwrite: true);

        Console.WriteLine($"compiled:  {exePath}  {apphost.Length:N0} bytes (apphost, win-x64)");
        Console.WriteLine($"           {dllPath}  {result.Dll.Length:N0} bytes");
        Console.WriteLine($"runtime:   {runtimeDest}  {new FileInfo(runtimeDest).Length:N0} bytes");
        Console.WriteLine($"           {winFormsDest}  {new FileInfo(winFormsDest).Length:N0} bytes");
        Console.WriteLine($"startup:   {(startupForm is null ? "Sub Main" : startupForm)}");
        Console.WriteLine("run:       on Windows with .NET 10 Desktop Runtime: " +
                          Path.GetFileName(exePath));
    }
    else
    {
        Console.WriteLine($"compiled:  {dllPath}  {result.Dll.Length:N0} bytes");
        Console.WriteLine($"runtime:   {runtimeDest}  {new FileInfo(runtimeDest).Length:N0} bytes");
        Console.WriteLine($"run:       dotnet {dllPath}");
    }
    return 0;
}
catch (CompileException ex)
{
    Console.Error.WriteLine("vb7c: " + ex.Message);
    return 1;
}

static async Task<ProjectInputs> LoadInputs(string inputPath)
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
        return new ProjectInputs(
            new List<ModuleInput> { new(source, name, kind) }, name,
            StartupForm: null, StartupIsSubMain: false);
    }

    // .vbp project file: Form=Form1.frm / Module=Mod1; Mod1.bas /
    // Class=Class1; Class1.cls / Name="Project1" / Startup="Form1"
    // (Startup="Sub Main" for Sub Main startup).
    var projectDir = Path.GetDirectoryName(inputPath)!;
    var inputs = new List<ModuleInput>();
    var assemblyName = Path.GetFileNameWithoutExtension(inputPath);
    string? startupForm = null;
    var startupIsSubMain = false;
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
            case "startup":
                if (value.Equals("Sub Main", StringComparison.OrdinalIgnoreCase))
                    startupIsSubMain = true;
                else
                    startupForm = value;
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
    return new ProjectInputs(inputs, assemblyName, startupForm, startupIsSubMain);
}

static string ResolveProjectFile(string projectDir, string value)
{
    var path = Path.IsPathRooted(value) ? value : Path.Combine(projectDir, value);
    path = path.Replace('\\', Path.DirectorySeparatorChar);
    if (!File.Exists(path))
        throw new CompileException($"Project file not found: {value}");
    return path;
}

sealed record ProjectInputs(List<ModuleInput> Inputs, string AssemblyName,
    string? StartupForm, bool StartupIsSubMain);
