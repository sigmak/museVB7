using VB7.Compiler;

// vb7c — VB7 command-line compiler (roadmap phase 1: language core)
// usage: vb7c <input.bas> <output-dir>
if (args.Length < 2)
{
    Console.Error.WriteLine("usage: vb7c <input.bas> <output-dir>");
    return 2;
}

var inputPath = Path.GetFullPath(args[0]);
var outDir = Path.GetFullPath(args[1]);
Directory.CreateDirectory(outDir);

var moduleName = Path.GetFileNameWithoutExtension(inputPath);
var source = await File.ReadAllTextAsync(inputPath);

try
{
    var result = VbCompiler.Compile(source, moduleName, moduleName);
    var csPath = Path.Combine(outDir, moduleName + ".cs");
    var dllPath = Path.Combine(outDir, moduleName + ".dll");
    await File.WriteAllTextAsync(csPath, result.GeneratedCSharp);
    await File.WriteAllBytesAsync(dllPath, result.Dll);
    await File.WriteAllTextAsync(
        Path.Combine(outDir, moduleName + ".runtimeconfig.json"),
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
