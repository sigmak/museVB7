using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;
using static AvaloniaVisualBasic.Runtime.Components.VBProperties;

namespace AvaloniaVisualBasic.Runtime.Components;

// VB7 M3 phase 3: VB6 DataGrid (MSDataGridLib.DataGrid) as a runtime
// control. DataSource is not a design-time property (it is an object
// reference set from code), and the Columns collection is auto-generated
// from the bound data, so neither appears here; Row/Col/Text are the
// current-cell surface, bound in AvaloniaInteroperability.
public class DataGridComponentClass : ComponentBaseClass
{
    public DataGridComponentClass() : base([EnabledProperty,
        FontProperty,
        ForeColorProperty,
        BackColorProperty,
        TextProperty,
        RowProperty,
        ColProperty,
        MousePointerProperty,
        RightToLeftProperty,
        TabStopProperty,
        TabIndexProperty], [ClickEvent])
    {
    }

    public override string Name => "DataGrid";
    public override string VBTypeName => "VB.DataGrid";

    protected override Control InstantiateInternal(ComponentInstance instance)
    {
        var grid = new VBDataGrid()
        {
            [AttachedProperties.BackColorProperty] = instance.GetPropertyOrDefault(BackColorProperty),
            [AttachedProperties.ForeColorProperty] = instance.GetPropertyOrDefault(ForeColorProperty),
            [AttachedProperties.FontProperty] = instance.GetPropertyOrDefault(FontProperty),
            FlowDirection = instance.GetPropertyOrDefault(RightToLeftProperty) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        // `new Cursor(...)` needs the platform cursor factory, which does
        // not exist in headless runs (tests: no Application). Skip the
        // cursor there; the control still instantiates. (Other component
        // classes have the same headless limitation; see the phase-1
        // notes.)
        if (Application.Current != null)
            grid.Cursor = new Cursor(instance.GetPropertyOrDefault(MousePointerProperty));
        return grid;
    }

    static DataGridComponentClass()
    {
        BackColorProperty.OverrideDefault<DataGridComponentClass>(VBColor.FromSystemColor(VbSystemColor.Window));
    }

    public static ComponentBaseClass Instance { get; } = new DataGridComponentClass();
}
