using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using AvaloniaEdit.Utils;
using AvaloniaVisualBasic.Events;
using AvaloniaVisualBasic.Forms.ViewModels;
using AvaloniaVisualBasic.IDE;
using AvaloniaVisualBasic.Runtime.ProjectElements;
using AvaloniaVisualBasic.Runtime.Serialization;
using AvaloniaVisualBasic.Runtime.Utils;
using Classic.CommonControls.Dialogs;

namespace AvaloniaVisualBasic.Projects;

public class ProjectService : IProjectService
{
    private readonly Func<NewProjectViewModel> newProjectVm;
    private readonly IWindowManager windowManager;
    private readonly IEventBus eventBus;
    private readonly IProjectManager projectManager;

    public ProjectService(Func<NewProjectViewModel> newProjectVm,
        IWindowManager windowManager,
        IEventBus eventBus,
        IProjectManager projectManager)
    {
        this.newProjectVm = newProjectVm;
        this.windowManager = windowManager;
        this.eventBus = eventBus;
        this.projectManager = projectManager;
    }

    private async Task<IProjectTemplate?> ChooseNewProject()
    {
        var vm = newProjectVm();
        if (!await windowManager.ShowDialog(vm) || vm.SelectedTemplate == null)
            return null;

        return vm.SelectedTemplate.Template;
    }

    public async Task CreateNewProject()
    {
        var template = await ChooseNewProject();
        if (template == null)
            return;

        var name = $"Project{projectManager.LoadedProjects.Count + 1}";

        projectManager.NewProject(template, name);
    }

    public async Task CreateNewProject(IProjectTemplate template)
    {
        if (template.Supported == false)
        {
            await windowManager.MessageBox("Your Avalonia Visual Basic version doesn't support " + template.Name, "Avalonia Visual Basic", MessageBoxButtons.Ok, MessageBoxIcon.Information);
            return;
        }

        var name = $"Project{projectManager.LoadedProjects.Count + 1}";

        projectManager.NewProject(template, name);
    }

    public async Task UnloadAllProjects()
    {
        if (projectManager.LoadedProjects.Count == 0)
            return;

        var changedFilesVm = new SaveChangesViewModel();
        foreach (var loadedProject in projectManager.LoadedProjects)
        {
            changedFilesVm.Add(loadedProject);
            foreach (var form in loadedProject.Forms)
                changedFilesVm.Add(form);
        }
        changedFilesVm.SelectedFiles.AddRange(changedFilesVm.ChangedFiles);
        if (!await windowManager.ShowDialog(changedFilesVm))
            throw new OperationCanceledException();

        if (changedFilesVm.SaveChanges)
        {
            foreach (var selected in changedFilesVm.SelectedFiles.Where(f => f.Form != null))
                await SaveForm(selected.Form!, false);

            foreach (var selected in changedFilesVm.SelectedFiles.Where(f => f.Project != null))
                await SaveOnlyProject(selected.Project!, false);
        }

        projectManager.UnloadAllProjects();
    }

    public async Task UnloadProject(ProjectDefinition project)
    {
        var changedFilesVm = new SaveChangesViewModel();
        changedFilesVm.Add(project);
        foreach (var form in project.Forms)
            changedFilesVm.Add(form);

        changedFilesVm.SelectedFiles.AddRange(changedFilesVm.ChangedFiles);
        if (!await windowManager.ShowDialog(changedFilesVm))
            throw new OperationCanceledException();

        if (changedFilesVm.SaveChanges)
        {
            foreach (var selected in changedFilesVm.SelectedFiles.Where(f => f.Form != null))
                await SaveForm(selected.Form!, false);

            foreach (var selected in changedFilesVm.SelectedFiles.Where(f => f.Project != null))
                await SaveOnlyProject(selected.Project!, false);
        }

        projectManager.UnloadProject(project);
    }

    public async Task OpenProject()
    {
        if (OperatingSystem.IsBrowser())
        {
            await windowManager.MessageBox("Opening projects is not supported in browser.", icon: MessageBoxIcon.Information);
            throw new OperationCanceledException();
        }

        await UnloadAllProjects();

        var files = await windowManager.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Project",
            FileTypeFilter =
            [
                new("Project Files") { Patterns = ["*.vbp"] },
                new("All Files") { Patterns = ["*.*"] }
            ],
            AllowMultiple = false
        });

        if (files == null || files.Count != 1)
            throw new OperationCanceledException();

        await OpenProject(files[0]);
    }

    private async Task OpenProject(string projectPath)
    {
        if (projectManager.LoadedProjects.Any(p => p.AbsolutePath != null && Path.GetFullPath(projectPath) == Path.GetFullPath(p.AbsolutePath)))
        {
            await windowManager.MessageBox($"Project {Path.GetFileName(projectPath)} is already opened.", icon: MessageBoxIcon.Information);
            throw new OperationCanceledException();
        }
        var projectDeserializer = new ProjectDeserializer();
        var formDeserializer = new FormDeserializer();
        var errorSink = new DeserializeErrorSink();

        var serializedProject = projectDeserializer.Deserialize(await File.ReadAllTextAsync(projectPath), errorSink);

        var project = new ProjectDefinition(serializedProject.ProjectType, serializedProject.Name ?? "Project1");
        project.AbsolutePath = projectPath;

        foreach (var formPath  in serializedProject.RelativeFormPaths)
        {
            var formAbsolutePath = Path.Join(Path.GetDirectoryName(projectPath)!, formPath);
            var form = formDeserializer.Deserialize(project, await File.ReadAllTextAsync(formAbsolutePath), errorSink);
            if (form != null)
            {
                form.AbsolutePath = formAbsolutePath;
                project.AddForm(form);
            }
        }

        if (serializedProject.StartupFormName != null)
            project.StartupForm = project.Forms.FirstOrDefault(x => x.Name == serializedProject.StartupFormName);

        projectManager.AddProject(project);

        if (errorSink.Errors.Count > 0)
        {
            await windowManager.MessageBox(
                "Couldn't properly deserialize the project:\n" + string.Join("\n", errorSink.Errors),
                icon: MessageBoxIcon.Warning);
        }
    }

    private class DeserializeErrorSink : IDeserializeErrorSink
    {
        private List<string> errors = new();

        public void LogError(string error)
        {
            errors.Add(error);
        }

        public IReadOnlyList<string> Errors => errors;
    }

    public async Task SaveForm(FormDefinition form, bool saveAs)
    {
        eventBus.Publish(new ApplyAllUnsavedChangesEvent());
        var formPath = form.AbsolutePath;
        if (formPath == null || saveAs)
        {
            formPath = await windowManager.SaveFilePickerAsync(new FilePickerSaveOptions()
            {
                DefaultExtension = "frm",
                SuggestedFileName = form.Name + ".frm",
                FileTypeChoices = [new("Form Files") { Patterns = ["*.frm"] }, new("All Files") { Patterns = ["*.*"] }]
            });
            if (formPath == null)
                throw new OperationCanceledException();
        }
        SerializeFormToFile(form, formPath);
    }

    public async Task MakeProject()
    {
        if (projectManager.StartupProject == null)
        {
            await windowManager.MessageBox("No startup project found.", icon: MessageBoxIcon.Information);
            return;
        }

        await MakeProject(projectManager.StartupProject);
    }

    public async Task EditProjectProperties(ProjectDefinition project)
    {
        var vm = new ProjectPropertiesViewModel(project);
        if (!await windowManager.ShowDialog(vm))
            return;

        vm.Apply(project);
    }

    public async Task EditProjectReferences(ProjectDefinition project)
    {
        var vm = new ReferencesViewModel(project);
        await windowManager.ShowDialog(vm);
    }

    public async Task EditProjectComponents(ProjectDefinition project)
    {
        var vm = new ComponentsViewModel(project);
        await windowManager.ShowDialog(vm);
    }

    public async Task MakeProject(ProjectDefinition projectDefinition)
    {
        try
        {
            await MakeProjectInternal(projectDefinition);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            await windowManager.MessageBox("Fatal error while making the project:\n" + e.Message, icon: MessageBoxIcon.Information);
            throw;
        }
    }

    private async Task MakeProjectInternal(ProjectDefinition projectDefinition)
    {
        if (OperatingSystem.IsBrowser())
        {
            await windowManager.MessageBox("Can't make project in a browser!", icon: MessageBoxIcon.Information);
            throw new OperationCanceledException();
        }

        var exePath = await windowManager.SaveFilePickerAsync(new FilePickerSaveOptions()
        {
            DefaultExtension = OperatingSystem.IsWindows() ? "exe" : "",
            SuggestedFileName = projectDefinition.Name + (OperatingSystem.IsWindows() ? ".exe" : ""),
            FileTypeChoices = OperatingSystem.IsWindows() ? [new("Windows EXE") { Patterns = ["*.exe"] }] : [new("All Files") { Patterns = ["*.*"] }]
        });

        if (exePath == null)
            throw new OperationCanceledException();

        // VB7: locate the standalone runtime without requiring the user to
        // copy folders around. Search upward from the IDE's own folder and
        // the working directory for standalone/ or bin/standalone/ (covers
        // running from bin/, from VS Debug output, or from the repo root).
        var standaloneExeName = OperatingSystem.IsWindows()
            ? "AvaloniaVisualBasic.Standalone.exe"
            : "AvaloniaVisualBasic.Standalone";
        var standaloneDir = FindStandaloneDir(standaloneExeName);
        string InStandalone(string name) =>
            standaloneDir != null ? Path.Join(standaloneDir, name) : Path.Join("standalone", name);

        List<FileInfo[]> requiredNativeFiles;

        if (OperatingSystem.IsWindows())
        {
            requiredNativeFiles =
            [
                [new FileInfo(InStandalone("av_libglesv2.dll")), new FileInfo("av_libglesv2.dll")],
                [new FileInfo(InStandalone("AvaloniaVisualBasic.Standalone.exe"))],
                [new FileInfo(InStandalone("libHarfBuzzSharp.dll")), new FileInfo("libHarfBuzzSharp.dll")],
                [new FileInfo(InStandalone("libSkiaSharp.dll")), new FileInfo("libSkiaSharp.dll")]
            ];
        }
        else if (OperatingSystem.IsMacOS())
        {
            requiredNativeFiles =
            [
                [new FileInfo(InStandalone("libAvaloniaNative.dylib")), new FileInfo("libAvaloniaNative.dylib")],
                [new FileInfo(InStandalone("AvaloniaVisualBasic.Standalone"))],
                [new FileInfo(InStandalone("libHarfBuzzSharp.dylib")), new FileInfo("libHarfBuzzSharp.dylib")],
                [new FileInfo(InStandalone("libSkiaSharp.dylib")), new FileInfo("libSkiaSharp.dylib")]
            ];
        }
        else if (OperatingSystem.IsLinux())
        {
            requiredNativeFiles =
            [
                [new FileInfo(InStandalone("AvaloniaVisualBasic.Standalone"))],
                [new FileInfo(InStandalone("libHarfBuzzSharp.so")), new FileInfo("libHarfBuzzSharp.so")],
                [new FileInfo(InStandalone("libSkiaSharp.so")), new FileInfo("libSkiaSharp.so")]
            ];
        }
        else
        {
            await windowManager.MessageBox("Your OS is not supported yet, but it can be, search in the code for this message to find how to add support for this platform!", icon: MessageBoxIcon.Information);
            throw new OperationCanceledException();
        }

        if (requiredNativeFiles.Any(files => files.All(f => !f.Exists)))
        {
            // VB7: the standalone runtime has not been published yet
            // (bin/standalone does not exist). Offer to build it now
            // instead of sending the user to a command prompt.
            var descriptorForBuild = FindStandaloneDescriptor();
            var standaloneProjectDir = descriptorForBuild != null
                ? Path.GetDirectoryName(descriptorForBuild)
                : null;
            if (standaloneProjectDir == null)
            {
                await windowManager.MessageBox("To Make Project, you need to build standalone runtime first. See the readme for help.", icon: MessageBoxIcon.Information);
                throw new OperationCanceledException();
            }

            var answer = await windowManager.MessageBox(
                "The standalone runtime has not been built yet, so there is no bin/standalone folder.\n\n"
                + "Build it now? This takes a few minutes, and only happens once.",
                buttons: MessageBoxButtons.YesNo,
                icon: MessageBoxIcon.Information);
            if (answer != MessageBoxResult.Yes)
                throw new OperationCanceledException();

            var repoDir = Path.GetDirectoryName(standaloneProjectDir)!;
            var outputDir = Path.Join(repoDir, "bin", "standalone");
            var csprojForBuild = Path.Join(standaloneProjectDir, "AvaloniaVisualBasic.Standalone.csproj");
            var (buildExitCode, buildOutput) = await RepublishStandalone(csprojForBuild, outputDir);
            if (buildExitCode != 0)
            {
                var tail = buildOutput.Length > 3000 ? buildOutput[^3000..] : buildOutput;
                await windowManager.MessageBox(
                    "Building the standalone runtime failed, so Make was cancelled.\n\n" + tail,
                    icon: MessageBoxIcon.Warning);
                throw new OperationCanceledException();
            }

            // Re-resolve against the freshly published runtime.
            standaloneDir = FindStandaloneDir(standaloneExeName);
            requiredNativeFiles = requiredNativeFiles
                .Select(files => files
                    .Select(f => new FileInfo(InStandalone(f.Name)))
                    .ToArray())
                .ToList();
            if (requiredNativeFiles.Any(files => files.All(f => !f.Exists)))
            {
                await windowManager.MessageBox("To Make Project, you need to build standalone runtime first. See the readme for help.", icon: MessageBoxIcon.Information);
                throw new OperationCanceledException();
            }
        }

        // VB7 M7 phase 2: if the project reaches System.* types through
        // the DotNet bridge that are not rooted in the Standalone AOT
        // trimmer descriptor, add them and republish the runtime
        // automatically — the user should not edit that XML by hand.
        eventBus.Publish(new ApplyAllUnsavedChangesEvent());
        await EnsureBridgeTypesRooted(projectDefinition, requiredNativeFiles);

        var exeDir = Path.GetDirectoryName(exePath);
        var exeFileName = Path.GetFileNameWithoutExtension(exePath);

        var tempPath = Path.GetTempFileName();
        File.Delete(tempPath);
        Directory.CreateDirectory(tempPath);
        eventBus.Publish(new ApplyAllUnsavedChangesEvent());

        var originalAbsolutePath = projectDefinition.AbsolutePath;
        var originalFormPaths = projectDefinition.Forms.Select(x => (x, x.AbsolutePath)).ToList();

        foreach (var form in projectDefinition.Forms)
            SerializeFormToFile(form, Path.Join(tempPath, Path.ChangeExtension(form.Name, "frm")));
        SerializeOnlyProjectToFile(projectDefinition, Path.Join(tempPath, Path.ChangeExtension(exeFileName, "vbp")));

        // vvv this is a bad design. TODO a better way to handle paths
        projectDefinition.AbsolutePath = originalAbsolutePath;
        foreach (var (form, original) in originalFormPaths)
            form.AbsolutePath = original;

        // This is not a .dll file, but it will look better :wink: :wink:
        ZipFile.CreateFromDirectory(tempPath, Path.ChangeExtension(exePath, "dll")!);
        Directory.Delete(tempPath, true);

        foreach (var standaloneFile in requiredNativeFiles.Select(f => f.FirstOrDefault(x => x.Exists)))
        {
            if (standaloneFile == null)
                throw new Exception($"Required files doesn't exist, even tho it existed few lines above");
            var fileName = standaloneFile.Name;
            if (fileName.StartsWith("AvaloniaVisualBasic.Standalone"))
                fileName = Path.GetFileName(exePath);
            standaloneFile.CopyTo(Path.Join(exeDir, fileName), true);
        }
    }

    // VB7 M7 phase 2: scan the project's VB6 code for DotNet bridge
    // type names; any System.* type not yet rooted in the Standalone
    // ILLink.Descriptors.xml is added there and the standalone runtime
    // is republished, so the made exe does not raise Err 429 for it.
    // No bridge types / all already rooted: Make proceeds untouched.
    // VB7: find the folder containing the standalone runtime exe, searching
    // upward from the IDE base directory and the working directory. Checks
    // <dir>/standalone and <dir>/bin/standalone at each level, so Make works
    // from bin/, from VS Debug output (AvaloniaVisualBasic.Desktop/bin/Debug/
    // net10.0), and from the repo root without copying folders.
    private static string? FindStandaloneDir(string standaloneExeName)
    {
        var envDir = Environment.GetEnvironmentVariable("VB7_STANDALONE_DIR");
        if (!string.IsNullOrEmpty(envDir) && File.Exists(Path.Join(envDir, standaloneExeName)))
            return envDir;

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (var depth = 0; dir != null && depth < 8; depth++, dir = dir.Parent)
            {
                foreach (var candidate in new[]
                         {
                             Path.Join(dir.FullName, "standalone"),
                             Path.Join(dir.FullName, "bin", "standalone")
                         })
                {
                    if (File.Exists(Path.Join(candidate, standaloneExeName)))
                        return candidate;
                }
            }
        }

        return null;
    }

    private async Task EnsureBridgeTypesRooted(
        ProjectDefinition projectDefinition,
        List<FileInfo[]> requiredNativeFiles)
    {
        var typeNames = BridgeTrimRoots.ScanTypeNames(
            projectDefinition.Forms.Select(f => f.Code));
        if (typeNames.Count == 0)
            return;

        var descriptorPath = FindStandaloneDescriptor();
        if (descriptorPath == null)
        {
            await windowManager.MessageBox(
                "This project uses .NET types through the DotNet bridge:\n"
                + string.Join("\n", typeNames)
                + "\n\nThe IDE could not find AvaloniaVisualBasic.Standalone/ILLink.Descriptors.xml "
                + "near the IDE folder, so it cannot check whether those types are preserved "
                + "in the standalone runtime. Run the IDE from the repository bin/ folder "
                + "(with the source tree beside it), or set VB7_STANDALONE_PROJECT_DIR to the "
                + "AvaloniaVisualBasic.Standalone project folder, then Make again.",
                icon: MessageBoxIcon.Warning);
            throw new OperationCanceledException();
        }

        var originalXml = await File.ReadAllTextAsync(descriptorPath);
        var merge = BridgeTrimRoots.MergeDescriptor(
            originalXml, typeNames, BridgeTrimRoots.ResolveAssemblyName);

        if (merge.Unresolved.Count > 0)
        {
            await windowManager.MessageBox(
                "The IDE could not work out which .NET assembly defines these bridge types:\n"
                + string.Join("\n", merge.Unresolved)
                + "\n\nCheck the type names in the code, then Make again.",
                icon: MessageBoxIcon.Warning);
            throw new OperationCanceledException();
        }
        if (merge.Added.Count == 0)
            return;

        var answer = await windowManager.MessageBox(
            "This project uses .NET types that are not yet preserved in the standalone runtime:\n"
            + string.Join("\n", merge.Added)
            + "\n\nAdd them and rebuild the standalone runtime now? "
            + "This takes a few minutes, and only happens when a project uses a new type.",
            buttons: MessageBoxButtons.YesNo,
            icon: MessageBoxIcon.Information);
        if (answer != MessageBoxResult.Yes)
            throw new OperationCanceledException();

        var standaloneExe = requiredNativeFiles
            .Select(files => files.FirstOrDefault(f => f.Exists))
            .First(f => f != null && f.Name.StartsWith("AvaloniaVisualBasic.Standalone"))!;
        var standaloneDir = standaloneExe.Directory!.FullName;
        var projectDir = Path.GetDirectoryName(descriptorPath)!;
        var csprojPath = Path.Join(projectDir, "AvaloniaVisualBasic.Standalone.csproj");

        await File.WriteAllTextAsync(descriptorPath, merge.Xml);
        var (exitCode, output) = await RepublishStandalone(csprojPath, standaloneDir);
        if (exitCode != 0)
        {
            // Roll the descriptor back: leaving the types rooted while
            // the published runtime does not contain them would make
            // the next Make skip the rebuild and ship a broken exe.
            await File.WriteAllTextAsync(descriptorPath, originalXml);
            var tail = output.Length > 3000 ? output[^3000..] : output;
            await windowManager.MessageBox(
                "Rebuilding the standalone runtime failed, so Make was cancelled. "
                + "The descriptor was left unchanged.\n\n" + tail,
                icon: MessageBoxIcon.Warning);
            throw new OperationCanceledException();
        }
    }

    // The descriptor source lives in the AvaloniaVisualBasic.Standalone
    // project folder. The IDE normally runs from <repo>/bin/, so search
    // upward from the IDE base directory and the working directory for
    // a sibling AvaloniaVisualBasic.Standalone folder. The
    // VB7_STANDALONE_PROJECT_DIR environment variable overrides this.
    private static string? FindStandaloneDescriptor()
    {
        var overrideDir = Environment.GetEnvironmentVariable("VB7_STANDALONE_PROJECT_DIR");
        if (!string.IsNullOrEmpty(overrideDir))
        {
            var overridePath = Path.Join(overrideDir, "ILLink.Descriptors.xml");
            if (File.Exists(overridePath))
                return overridePath;
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (var level = 0; dir != null && level < 8; level++, dir = dir.Parent)
            {
                var candidate = Path.Join(dir.FullName,
                    "AvaloniaVisualBasic.Standalone", "ILLink.Descriptors.xml");
                if (File.Exists(candidate))
                    return candidate;
                if (dir.Name == "AvaloniaVisualBasic.Standalone")
                {
                    candidate = Path.Join(dir.FullName, "ILLink.Descriptors.xml");
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
        }
        return null;
    }

    private static async Task<(int ExitCode, string Output)> RepublishStandalone(
        string csprojPath, string standaloneDir)
    {
        var rid = RuntimeInformation.RuntimeIdentifier;
        var startInfo = new ProcessStartInfo
        {
            FileName = FindDotNet(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("publish");
        startInfo.ArgumentList.Add(csprojPath);
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("Release");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("net10.0");
        startInfo.ArgumentList.Add("-r");
        startInfo.ArgumentList.Add(rid);
        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add(standaloneDir);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start dotnet publish.");
        var output = new StringBuilder();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        output.Append(await stdoutTask);
        output.Append(await stderrTask);
        return (process.ExitCode, output.ToString());
    }

    private static string FindDotNet()
    {
        if (OperatingSystem.IsWindows())
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var candidate = Path.Join(programFiles, "dotnet", "dotnet.exe");
            if (File.Exists(candidate))
                return candidate;
        }
        return "dotnet";
    }

    public async Task SaveProject(ProjectDefinition project, bool saveAs)
    {
        eventBus.Publish(new ApplyAllUnsavedChangesEvent());
        foreach (var form in project.Forms)
        {
            await SaveForm(form, false);
        }

        await SaveOnlyProject(project, saveAs);
    }

    private async Task SaveOnlyProject(ProjectDefinition project, bool saveAs)
    {
        var projectPath = project.AbsolutePath;
        if (projectPath == null || saveAs)
        {
            projectPath = await windowManager.SaveFilePickerAsync(new FilePickerSaveOptions()
            {
                DefaultExtension = "vbp",
                SuggestedFileName = project.Name + ".vbp",
                FileTypeChoices = [new("Project Files") { Patterns = ["*.vbp"] }, new("All Files") { Patterns = ["*.*"] }]
            });
            if (projectPath == null)
                throw new OperationCanceledException();
        }
        SerializeOnlyProjectToFile(project, projectPath);
    }

    public async Task SaveAllProjects(bool saveAs)
    {
        foreach (var project in projectManager.LoadedProjects)
        {
            await SaveProject(project, saveAs);
        }
    }

    private void SerializeFormToFile(FormDefinition form, string formPath)
    {
        form.AbsolutePath = formPath;
        var serializer = new FormSerializer();
        var serialized = serializer.Serialize(form);

        File.WriteAllText(formPath, serialized);
    }

    private void SerializeOnlyProjectToFile(ProjectDefinition definition, string projectPath)
    {
        definition.AbsolutePath = projectPath;

        var serializer = new ProjectSerializer();
        var serialized = serializer.Serialize(definition, projectPath);

        File.WriteAllText(projectPath, serialized);
    }
}