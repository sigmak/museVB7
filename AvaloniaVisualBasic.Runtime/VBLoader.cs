using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using AvaloniaVisualBasic.Runtime.Components;
using AvaloniaVisualBasic.Runtime.Interpreter;
using AvaloniaVisualBasic.Runtime.ProjectElements;

namespace AvaloniaVisualBasic.Runtime;

public class VBLoader
{
    public static Control SpawnComponents(FormDefinition element,
        ModuleExecutionContext executionContext,
        ExecutionEnvironment environment)
    {
        var canvas = new Canvas()
        {
            ClipToBounds = true
        };
        var menu = new Menu();
        DockPanel.SetDock(menu, Avalonia.Controls.Dock.Top);
        // VB7 M3 phase 2: top-level menus go into the menu bar; submenu
        // items are instantiated as part of their parent (from
        // SubItemsProperty) and must not also appear at the top level.
        var menuSubItems = new HashSet<ComponentInstance>();
        foreach (var component in element.Components)
        {
            if (component.BaseClass is MenuComponentClass
                && component.GetPropertyOrDefault(MenuComponentClass.SubItemsProperty) is { } subItems)
            {
                foreach (var subItem in subItems)
                    menuSubItems.Add(subItem);
            }
        }

        foreach (var component in element.Components)
        {
            if (component.BaseClass is FormComponentClass)
                continue;

            if (component.BaseClass is MenuComponentClass)
            {
                if (menuSubItems.Contains(component))
                    continue;
                var menuItem = component.BaseClass.Instantiate(component);
                menu.Items.Add(menuItem);
                if (component.GetPropertyOrDefault(VBProperties.NameProperty) is { } menuName)
                    executionContext.AllocVariable(environment, menuName, new Vb6Value(menuItem));
                // VB7 M3 phase 2: submenu items are variables too
                // (`mnuExit.Caption`), like any other control.
                if (menuItem is MenuItem topItem)
                    AllocMenuItemVariables(topItem, executionContext, environment);
                continue;
            }

            var instance = component.BaseClass.Instantiate(component);
            Canvas.SetLeft(instance, component.GetPropertyOrDefault(VBProperties.LeftProperty));
            Canvas.SetTop(instance, component.GetPropertyOrDefault(VBProperties.TopProperty));
            instance.Width = component.GetPropertyOrDefault(VBProperties.WidthProperty);
            instance.Height = component.GetPropertyOrDefault(VBProperties.HeightProperty);
            instance.IsVisible = component.GetPropertyOrDefault(VBProperties.VisibleProperty);
            canvas.Children.Add(instance);
            if (component.GetPropertyOrDefault(VBProperties.NameProperty) is { } name)
                executionContext.AllocVariable(environment, name, new Vb6Value(instance));
        }

        var dockPanel = new DockPanel();
        // VB7 M3 phase 2: a form without menus gets no (empty) menu bar.
        if (menu.Items.Count > 0)
            dockPanel.Children.Add(menu);
        dockPanel.Children.Add(canvas);
        return dockPanel;
    }

    // Allocates a variable for each submenu item (recursively), so VB6
    // code can read/write them (`mnuExit.Caption = "..."`).
    private static void AllocMenuItemVariables(MenuItem item,
        ModuleExecutionContext executionContext, ExecutionEnvironment environment)
    {
        foreach (var child in item.Items)
        {
            if (child is not MenuItem childItem)
                continue;
            if (BuiltinControls.VBProps.GetName(childItem) is { } name)
                executionContext.AllocVariable(environment, name, new Vb6Value(childItem));
            AllocMenuItemVariables(childItem, executionContext, environment);
        }
    }

    public static Task RunForm(FormDefinition element, CancellationToken token, out VBFormRuntime window)
    {
        var form = element.Components.FirstOrDefault(x => x.BaseClass == FormComponentClass.Instance);
        if (form == null)
            throw new Exception("No form found");

        window = ((FormComponentClass)form.BaseClass).InstantiateWindow(form);
        if (form.GetPropertyOrDefault(VBProperties.NameProperty) is { } formName)
        {
            window.Context.ExecutionContext.AllocVariable(window.Context.RootEnv, formName, new Vb6Value(window));
            window.Context.ExecutionContext.AllocVariable(window.Context.RootEnv, "Me", new Vb6Value(window));
        }

        window.Content = SpawnComponents(element, window.Context.ExecutionContext, window.Context.RootEnv);
        window.Context.SetCode(code: element.Code);
        window.Show();
#if DEBUG
        window.AttachDevTools();
#endif

        var tcs = new TaskCompletionSource();

        token.Register((state, _) =>
        {
            (state as Window)!.Close();
        }, window);

        window.Tag = tcs;
        window.Closed += OnWindowClosed;

        return tcs.Task;
    }

    private static void OnWindowClosed(object? sender, EventArgs e)
    {
        var window = (sender as Window)!;
        var completionSource = window.Tag as TaskCompletionSource;
        completionSource?.SetResult();
        window.Closed -= OnWindowClosed;
    }
}