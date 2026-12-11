using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using Classic.Avalonia.Theme;
using static AvaloniaVisualBasic.Runtime.Components.VBProperties;

namespace AvaloniaVisualBasic.Runtime.Components;

public class PictureBoxComponentClass : ComponentBaseClass
{
    public PictureBoxComponentClass() : base([AlignProperty,
    AppearanceProperty, AutoRedrawProperty, AutoSizeProperty,
    BackColorProperty, BorderStyleProperty,
    CausesValidationProperty, EnabledProperty,
    FillColorProperty, FillStyleProperty,
    FontProperty, ForeColorProperty,
    MousePointerProperty, ToolTipTextProperty, PictureProperty,
    ScaleWidthProperty, ScaleHeightProperty, CurrentXProperty, CurrentYProperty,
    ], [ClickEvent])
    {
    }

    public override string Name => "Picture";
    public override string VBTypeName => "VB.PictureBox";

    protected override Control InstantiateInternal(ComponentInstance instance)
    {
        var pictureBox = new VBPictureBox()
        {
            [AttachedProperties.BackColorProperty] = instance.GetPropertyOrDefault(BackColorProperty),
            [AttachedProperties.ForeColorProperty] = instance.GetPropertyOrDefault(ForeColorProperty),
            [AttachedProperties.FontProperty] = instance.GetPropertyOrDefault(FontProperty),
            FlowDirection = instance.GetPropertyOrDefault(RightToLeftProperty) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            AutoSize = instance.GetPropertyOrDefault(AutoSizeProperty),
            FillColor = instance.GetPropertyOrDefault(FillColorProperty),
            FillStyle = instance.GetPropertyOrDefault(FillStyleProperty),
        };
        // `new Cursor(...)` needs the platform cursor factory, which does
        // not exist in headless runs (tests: no Application). Skip the
        // cursor there; the control still instantiates. (Other component
        // classes have the same headless limitation; see the phase-1
        // notes.)
        if (Application.Current != null)
            pictureBox.Cursor = new Cursor(instance.GetPropertyOrDefault(MousePointerProperty));
        // VB7 M3 phase 2: a design-time picture. .frm files store pictures
        // as .frx references, which the deserializer skips; a plain file
        // path that exists is loaded, anything else is ignored so a stale
        // path never breaks form loading.
        var picture = instance.GetPropertyOrDefault(PictureProperty);
        if (!string.IsNullOrEmpty(picture) && System.IO.File.Exists(picture))
            pictureBox.SetPicture(picture);
        return pictureBox;
    }

    public static ComponentBaseClass Instance { get; } = new PictureBoxComponentClass();
}