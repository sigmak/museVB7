using System;
using Avalonia.Controls;
using AvaloniaVisualBasic.Runtime.Components;

namespace AvaloniaVisualBasic.Runtime.BuiltinControls;

public class VBComboBox : ComboBox
{
    protected override Type StyleKeyOverride => typeof(ComboBox);

    static VBComboBox()
    {
        AttachedEvents.AttachClick<VBComboBox>();
    }
}