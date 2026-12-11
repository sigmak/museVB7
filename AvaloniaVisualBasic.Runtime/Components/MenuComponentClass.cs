using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AvaloniaVisualBasic.Runtime.BuiltinControls;
using static AvaloniaVisualBasic.Runtime.Components.VBProperties;

namespace AvaloniaVisualBasic.Runtime.Components;

public class MenuComponentClass : ComponentBaseClass
{
    // VB7 M3 phase 2: menus have a Click event (VB6 `Sub mnuX_Click()`),
    // fired when the user picks the item.
    public MenuComponentClass() : base([CaptionProperty, EnabledProperty, CheckedProperty, WindowListProperty],
        [ClickEvent])
    {
    }

    public override string Name => "Menu";
    public override string VBTypeName => "VB.Menu";

    protected override Control InstantiateInternal(ComponentInstance instance)
    {
        var caption = instance.GetPropertyOrDefault(CaptionProperty) ?? "";
        // VB7 M3 phase 2: in VB6 a menu item whose caption is "-" is a
        // separator line, not a clickable item.
        if (caption == "-")
            return new Separator();

        var item = new MenuItem()
        {
            Header = caption,
            IsEnabled = instance.GetPropertyOrDefault(EnabledProperty),
            IsChecked = instance.GetPropertyOrDefault(CheckedProperty),
            ToggleType = instance.GetPropertyOrDefault(CheckedProperty) ? MenuItemToggleType.CheckBox : MenuItemToggleType.None,
            IsVisible = instance.GetPropertyOrDefault(VisibleProperty)
        };
        // VB7 M3 phase 2: MenuItem.Click is a routed event on the Avalonia
        // MenuItem itself (there is no VB subclass to attach a class
        // handler to), so the handler is attached per instance here.
        // It dispatches to the VB6 `<name>_Click` handler on the form's
        // execution root. Menu items are only *visual* children once the
        // menu is realised (layout); before the form is shown — and in
        // headless runs — the visual parent is null, but the logical
        // tree is set as soon as the item is added to Items, so look
        // there first and fall back to the visual tree (the pattern
        // other controls use in RuntimeExtensions.ExecuteSub).
        item.Click += (_, _) =>
        {
            if (VBProps.GetName(item) is not { } name)
                return;
            var root = item.FindLogicalAncestorOfType<IModuleExecutionRoot>()
                ?? item.FindAncestorOfType<IModuleExecutionRoot>();
            root?.ExecuteSub(name + "_Click");
        };
        foreach (var subItem in instance.GetPropertyOrDefault(SubItemsProperty) ?? new List<ComponentInstance>())
            item.Items.Add(subItem.BaseClass.Instantiate(subItem));
        return item;
    }

    public static PropertyClass<List<ComponentInstance>?> SubItemsProperty = new PropertyClass<List<ComponentInstance>?>("SubItems", "", PropertyCategory.Internal);

    public static ComponentBaseClass Instance { get; } = new MenuComponentClass();
}
