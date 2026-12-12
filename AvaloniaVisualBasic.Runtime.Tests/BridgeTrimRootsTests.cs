using AvaloniaVisualBasic.Runtime.Utils;

namespace AvaloniaVisualBasic.Runtime.Tests;

// VB7 M7 phase 2: BridgeTrimRoots — the pure logic behind the IDE
// automatically adding DotNet bridge types to the Standalone AOT
// trimmer root descriptor during Make Project.
public class BridgeTrimRootsTests
{
    private const string Descriptor = """
        <!-- curated roots -->
        <linker>
          <assembly fullname="System.Private.CoreLib">
            <type fullname="System.String" preserve="all" />
            <type fullname="System.Collections.Generic.List`1" preserve="all" />
          </assembly>
          <assembly fullname="System.IO.FileSystem">
            <type fullname="System.IO.File" preserve="all" />
          </assembly>
        </linker>
        """;

    [Test]
    public void Scan_CallAndNew_FindsTypeNames()
    {
        var code = """
            Private Sub Form_Load()
                Dim text As String
                text = DotNet.Call("System.IO.File", "ReadAllText", "C:\temp\a.txt")
                Set list = DotNet.New("System.Collections.Generic.List`1[System.String]")
            End Sub
            """;
        Assert.That(BridgeTrimRoots.ScanTypeNames([code]), Is.EqualTo(new[]
        {
            "System.Collections.Generic.List`1",
            "System.IO.File",
            "System.String",
        }));
    }

    [Test]
    public void Scan_CallGeneric_FindsTypeAndTypeArguments()
    {
        var code = """arr = DotNet.CallGeneric("System.Linq.Enumerable", "ToArray", "System.String,System.Collections.Generic.List`1[System.Int32]", list)""";
        Assert.That(BridgeTrimRoots.ScanTypeNames([code]), Is.EqualTo(new[]
        {
            "System.Collections.Generic.List`1",
            "System.Int32",
            "System.Linq.Enumerable",
            "System.String",
        }));
    }

    [Test]
    public void Scan_StatementFormAndJsonDeserialize()
    {
        var code = """
            Call DotNet.Call("System.Environment", "TickCount")
            DotNet.Call "System.Math", "Sqrt", 2
            arr = DotNet.JsonDeserialize(json, "System.Collections.Generic.Dictionary`2[System.String,System.Int32]")
            """;
        Assert.That(BridgeTrimRoots.ScanTypeNames([code]), Is.EqualTo(new[]
        {
            "System.Collections.Generic.Dictionary`2",
            "System.Environment",
            "System.Int32",
            "System.Math",
            "System.String",
        }));
    }

    [Test]
    public void Scan_IgnoresCommentsAndNonSystemTypes()
    {
        var code = """
            ' DotNet.Call("System.Net.Mail.SmtpClient", "Send")
            Rem DotNet.New("System.Xml.XmlDocument")
            x = DotNet.Call("MyApp.Helper", "Run")
            y = "DotNet.Call(""System.Data.DataTable"", ""New"")"
            """;
        // The lookalike inside a string literal is a known scanner
        // limit only when it also parses as a call site; here the
        // doubled quotes keep it one literal, and no real call site
        // with a System.* literal exists.
        Assert.That(BridgeTrimRoots.ScanTypeNames([code]), Is.Empty);
    }

    [Test]
    public void Scan_LineContinuationAndCaseInsensitivity()
    {
        var code = "x = dotnet.call( _\n    \"System.Guid\", \"NewGuid\")";
        Assert.That(BridgeTrimRoots.ScanTypeNames([code]),
            Is.EqualTo(new[] { "System.Guid" }));
    }

    [Test]
    public void Scan_NoBridgeUse_ReturnsEmpty()
    {
        Assert.That(BridgeTrimRoots.ScanTypeNames(
            ["Private Sub Form_Load()\n    MsgBox \"hi\"\nEnd Sub"]), Is.Empty);
    }

    [Test]
    public void Merge_AddsMissingTypeUnderExistingAssembly()
    {
        var result = BridgeTrimRoots.MergeDescriptor(Descriptor,
            ["System.String", "System.IO.Directory"],
            _ => "System.IO.FileSystem");
        Assert.That(result.Added, Is.EqualTo(new[] { "System.IO.Directory" }));
        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(BridgeTrimRoots.ParseRootedTypes(result.Xml),
            Does.Contain("System.IO.Directory"));
        Assert.That(result.Xml, Does.Contain("<!-- curated roots -->"));
    }

    [Test]
    public void Merge_AddsNewAssemblyElementForNewType()
    {
        // The M7 phase 2 demonstration case: a type that is not in the
        // curated descriptor gains an entry, under its own assembly.
        var result = BridgeTrimRoots.MergeDescriptor(Descriptor,
            ["System.Net.Mail.MailAddress"],
            BridgeTrimRoots.ResolveAssemblyName);
        Assert.That(result.Added, Is.EqualTo(new[] { "System.Net.Mail.MailAddress" }));
        Assert.That(result.Xml, Does.Contain("<assembly fullname=\"System.Net.Mail\">"));
        Assert.That(result.Xml, Does.Contain(
            "<type fullname=\"System.Net.Mail.MailAddress\" preserve=\"all\" />"));
    }

    [Test]
    public void Merge_NothingMissing_ReturnsOriginalXml()
    {
        var result = BridgeTrimRoots.MergeDescriptor(Descriptor,
            ["System.String", "System.IO.File"],
            _ => "System.Private.CoreLib");
        Assert.That(result.Added, Is.Empty);
        Assert.That(result.Xml, Is.EqualTo(Descriptor));
    }

    [Test]
    public void Merge_UnresolvableType_IsReportedNotAdded()
    {
        var result = BridgeTrimRoots.MergeDescriptor(Descriptor,
            ["System.NoSuch.Namespace.Type"],
            _ => null);
        Assert.That(result.Added, Is.Empty);
        Assert.That(result.Unresolved,
            Is.EqualTo(new[] { "System.NoSuch.Namespace.Type" }));
        Assert.That(result.Xml, Is.EqualTo(Descriptor));
    }

    [Test]
    public void ResolveAssemblyName_KnownTypes()
    {
        Assert.That(BridgeTrimRoots.ResolveAssemblyName("System.String"),
            Is.EqualTo("System.Private.CoreLib"));
        // Defined in CoreLib on .NET 10 (System.IO.FileSystem only
        // forwards it); the defining assembly is what we report.
        Assert.That(BridgeTrimRoots.ResolveAssemblyName("System.IO.File"),
            Is.EqualTo("System.Private.CoreLib"));
        Assert.That(BridgeTrimRoots.ResolveAssemblyName("System.Net.Mail.MailAddress"),
            Is.EqualTo("System.Net.Mail"));
        Assert.That(BridgeTrimRoots.ResolveAssemblyName(
                "System.Collections.Generic.List`1"),
            Is.EqualTo("System.Private.CoreLib"));
    }

    [Test]
    public void ExpandTypeName_GenericArrayAndQualified()
    {
        Assert.That(BridgeTrimRoots.ExpandTypeName(
                "System.Collections.Generic.Dictionary`2[System.String,System.Int32[]]"),
            Is.EqualTo(new[]
            {
                "System.Collections.Generic.Dictionary`2",
                "System.String",
                "System.Int32",
            }));
        Assert.That(BridgeTrimRoots.ExpandTypeName("System.String, System.Private.CoreLib"),
            Is.EqualTo(new[] { "System.String" }));
    }
}
