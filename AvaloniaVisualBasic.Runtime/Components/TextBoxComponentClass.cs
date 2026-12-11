using Avalonia.Controls;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using static AvaloniaVisualBasic.Runtime.Components.VBProperties;

namespace AvaloniaVisualBasic.Runtime.Components;

public class TextBoxComponentClass : ComponentBaseClass
{
    public TextBoxComponentClass() : base([TextProperty,
        MultiLineProperty,
        MaxLengthProperty,
        PasswordCharProperty,
        LockedProperty,
        TabStopProperty,
        TabIndexProperty], [ChangeEvent])
    {
    }

    public override string Name => "Text";
    public override string VBTypeName => "VB.TextBox";

    protected override Control InstantiateInternal(ComponentInstance instance)
    {
        // VB7 M3 phase 1: apply the design-time behaviour properties.
        // PasswordChar is a single char on the Avalonia control; the VB6
        // property is a string ("" = no masking).
        var passwordChar = instance.GetPropertyOrDefault(PasswordCharProperty);
        return new VBTextBox()
        {
            Text = instance.GetPropertyOrDefault(TextProperty),
            AcceptsReturn = instance.GetPropertyOrDefault(MultiLineProperty),
            MaxLength = instance.GetPropertyOrDefault(MaxLengthProperty),
            PasswordChar = string.IsNullOrEmpty(passwordChar) ? '\0' : passwordChar[0],
            IsReadOnly = instance.GetPropertyOrDefault(LockedProperty),
        };
    }

    public static readonly EventClass ChangeEvent = new EventClass("Change");

    public static ComponentBaseClass Instance { get; } = new TextBoxComponentClass();
}
