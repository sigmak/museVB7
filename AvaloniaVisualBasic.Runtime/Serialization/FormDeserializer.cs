using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Media;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;
using AvaloniaVisualBasic.Runtime.Components;
using AvaloniaVisualBasic.Runtime.ProjectElements;

namespace AvaloniaVisualBasic.Runtime.Serialization;

public class FormDeserializer
{
    private static ComponentBaseClass[] AllSupportedComponents =
    [
        CheckBoxComponentClass.Instance,
        ComboBoxComponentClass.Instance,
        CommandButtonComponentClass.Instance,
        DataGridComponentClass.Instance,
        FormComponentClass.Instance,
        FrameComponentClass.Instance,
        HScrollBarComponentClass.Instance,
        LabelComponentClass.Instance,
        ListBoxComponentClass.Instance,
        MenuComponentClass.Instance,
        OptionButtonComponentClass.Instance,
        PictureBoxComponentClass.Instance,
        ShapeComponentClass.Instance,
        TextBoxComponentClass.Instance,
        TimerComponentClass.Instance,
        VScrollBarComponentClass.Instance,
    ];

    private static Dictionary<string, ComponentBaseClass> componentsByTypeNames;

    static FormDeserializer()
    {
        componentsByTypeNames = new();
        foreach (var component in AllSupportedComponents)
        {
            componentsByTypeNames[component.VBTypeName] = component;
        }
        // VB7 M3 phase 3: real VB6 .frm files declare the grid as
        // MSDataGridLib.DataGrid, not VB.DataGrid.
        componentsByTypeNames["MSDataGridLib.DataGrid"] = DataGridComponentClass.Instance;
    }

    public FormDefinition? Deserialize(ProjectDefinition owner, string source, IDeserializeErrorSink errorSink)
    {
        var vb = new VbFrmFormatDeserializer();
        var (rootComponent, code) = vb.Deserialize(source);

        if (rootComponent.Type != FormComponentClass.Instance.VBTypeName)
        {
            errorSink.LogError($"This is not a valid form file");
            return null;
        }

        var form = new FormDefinition(owner, "");
        var components = new List<ComponentInstance>();

        ComponentInstance? LoadRecur(VBSerializedComponent serializedComponent)
        {
            if (!componentsByTypeNames.TryGetValue(serializedComponent.Type, out var componentClass))
            {
                errorSink.LogError($"Class {serializedComponent.Type} of control {serializedComponent.Name} was not a loaded control class.");
                return null;
            }

            var instance = new ComponentInstance(componentClass, serializedComponent.Name);
            components.Add(instance);

            foreach (var serializedProperty in serializedComponent.Properties)
            {
                var propertyName = serializedProperty.Key;
                if (propertyName == "ClientTop")
                    propertyName = "Top";
                if (propertyName == "ClientLeft")
                    propertyName = "Left";
                if (propertyName == "ClientWidth")
                    propertyName = "Width";
                if (propertyName == "ClientHeight")
                    propertyName = "Height";
                if (propertyName == "ScaleHeight" || propertyName == "ScaleWidth")
                    continue;
                if (!componentClass.PropertiesByName.TryGetValue(propertyName, out var propertyClass))
                {
                    errorSink.LogError($"The property name {serializedProperty.Key} in {serializedComponent.Name} is invalid.");
                    continue;
                }

                var val = serializedProperty.Value;
                // VB7 M3 phase 2: binary properties (Picture, Icon, ...)
                // live in the companion .frx file, which is not loaded.
                // Skip them (with a note) instead of storing a reference
                // string the control could never use.
                if (val is string stringVal && VbFrmFormatDeserializer.IsFrxReference(stringVal))
                {
                    errorSink.LogError($"Property {serializedProperty.Key} in {serializedComponent.Name} is stored in the .frx file and was not loaded.");
                    continue;
                }
                void InvalidValue() => errorSink.LogError($"Property {serializedProperty.Key} in {serializedComponent.Name} had an invalid value.");
                if (propertyClass.PropertyType == typeof(string))
                {
                    if (val is not string)
                    {
                        InvalidValue();
                        continue;
                    }
                    instance.SetUntypedProperty(propertyClass, val);
                }
                else if (propertyClass.PropertyType == typeof(bool))
                {
                    if (val is not int i)
                    {
                        InvalidValue();
                        continue;
                    }
                    instance.SetUntypedProperty(propertyClass, i == -1);
                }
                else if (propertyClass.PropertyType == typeof(int))
                {
                    if (val is not int)
                    {
                        InvalidValue();
                        continue;
                    }
                    instance.SetUntypedProperty(propertyClass, val);
                }
                else if (propertyClass.PropertyType == typeof(float))
                {
                    if (val is int i)
                        instance.SetUntypedProperty(propertyClass, (float)i);
                    else if (val is float f)
                        instance.SetUntypedProperty(propertyClass, (float)f);
                    else
                        InvalidValue();
                }
                else if (propertyClass.PropertyType == typeof(double))
                {
                    var multiply = propertyClass == VBProperties.LeftProperty ||
                                   propertyClass == VBProperties.TopProperty ||
                                   propertyClass == VBProperties.WidthProperty ||
                                   propertyClass == VBProperties.HeightProperty
                        ? 1.0 / VBScaleModeExtensions.PixelToTwips
                        : 1;
                    if (val is int i)
                        instance.SetUntypedProperty(propertyClass, multiply * (double)i);
                    else if (val is float f)
                        instance.SetUntypedProperty(propertyClass, multiply * (double)f);
                    else if (val is double d)
                        instance.SetUntypedProperty(propertyClass, multiply * (double)d);
                    else
                        InvalidValue();
                }
                else if (propertyClass.PropertyType.IsEnum)
                {
                    if (val is int i)
                        instance.SetUntypedProperty(propertyClass, Enum.ToObject(propertyClass.PropertyType, i));
                    else
                        InvalidValue();
                }
                else if (propertyClass.PropertyType == typeof(VBColor))
                {
                    if (val is not VBColor color)
                    {
                        InvalidValue();
                        continue;
                    }
                    instance.SetUntypedProperty(propertyClass, color);
                }
                else if (propertyClass.PropertyType == typeof(VBFont))
                {
                    if (val is not Dictionary<string, object> fontProps ||
                        !fontProps.TryGetValue("Name", out var fontName) ||
                        !fontProps.TryGetValue("Size", out var fontSize) ||
                        !fontProps.TryGetValue("Weight", out var fontWeight) ||
                        !fontProps.TryGetValue("Italic", out var italic))
                    {
                        InvalidValue();
                        continue;
                    }

                    var font = new VBFont(
                        new FontFamily((string)fontName == "MS Sans Serif"? $"fonts:App#{fontName}" : (string)fontName),
                        (int)fontSize,
                        (FontWeight)fontWeight,
                        (int)italic != 0 ? FontStyle.Italic : FontStyle.Normal);
                    instance.SetUntypedProperty(propertyClass, font);
                }
            }

            // VB7 M3 phase 2: a menu's nested components in the .frm file
            // are its submenu items. Record them in SubItemsProperty (the
            // same list the menu editor maintains) so the runtime can build
            // the menu tree; the flat component list still contains every
            // item, and VBLoader skips the ones listed here.
            var menuChildren = new List<ComponentInstance>();
            foreach (var nested in serializedComponent.SubComponents)
            {
                var child = LoadRecur(nested);
                if (child != null && ReferenceEquals(componentClass, MenuComponentClass.Instance)
                    && ReferenceEquals(child.BaseClass, MenuComponentClass.Instance))
                    menuChildren.Add(child);
            }

            if (menuChildren.Count > 0)
                instance.SetProperty(MenuComponentClass.SubItemsProperty, menuChildren);
            return instance;
        }

        LoadRecur(rootComponent);

        form.UpdateCode(code);
        form.UpdateComponents(components);
        return form;
    }
}