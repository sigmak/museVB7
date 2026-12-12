using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace VB7.Compiler;

public sealed record CompileResult(byte[] Dll, string GeneratedCSharp, string AssemblyName);

/// <summary>One source file of a project compile (.bas/.cls/.frm).</summary>
public sealed record ModuleInput(string Source, string ModuleName, ModuleKind KindHint);

/// <summary>
/// VB6 source -> AST -> C# -> Roslyn -> framework-dependent dll.
/// The output references VB7.Runtime.dll and the shared .NET runtime,
/// so it stays small (the PascalABC.NET deployment model).
/// </summary>
public static class VbCompiler
{
    public static CompileResult Compile(string source, string moduleName, string assemblyName) =>
        CompileProject(
            new[] { new ModuleInput(source, moduleName, ModuleKind.Standard) },
            assemblyName);

    /// <summary>
    /// Project-unit compile: several .bas/.cls/.frm modules into one
    /// small framework-dependent dll. Forms compile against headless
    /// VBControl stubs in phase 2 (real WinForms in phase 3).
    /// </summary>
    public static CompileResult CompileProject(
        IReadOnlyList<ModuleInput> inputs, string assemblyName)
    {
        var asts = inputs
            .Select(i => VbParser.ParseModule(i.Source, i.ModuleName, i.KindHint))
            .ToList();
        var csharp = new CodeGen(asts).Generate();

        var tree = CSharpSyntaxTree.ParseText(csharp, path: assemblyName + ".cs");
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(VB).Assembly.Location));

        var hasMain = asts.Any(ast => ast.Kind == ModuleKind.Standard &&
            ast.Procs.Any(p => !p.IsFunction &&
                string.Equals(p.Name, "Main", StringComparison.OrdinalIgnoreCase)));
        var compilation = CSharpCompilation.Create(
            assemblyName,
            new[] { tree },
            references,
            new CSharpCompilationOptions(
                hasMain ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release,
                mainTypeName: hasMain ? "Program" : null));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            var errors = result.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.ToString());
            throw new CompileException(
                "Generated C# failed to compile:\n" + string.Join("\n", errors) +
                "\n--- generated C# ---\n" + csharp);
        }
        return new CompileResult(stream.ToArray(), csharp, assemblyName);
    }

    public static string RuntimeConfigJson() => """
        {
          "runtimeOptions": {
            "tfm": "net10.0",
            "framework": { "name": "Microsoft.NETCore.App", "version": "10.0.0" }
          }
        }
        """;
}
