using System;
using System.Collections.Generic;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

// VB7 M6 phase 2: class modules (`.cls` files) and instances.
//
// A class module is a module whose header is `VERSION 1.0 CLASS` and
// which names itself with `Attribute VB_Name = "MyClass"`. Its module
// level `Dim` / `Public` / `Private` variables are instance fields
// (one slot per instance, not shared), its Subs / Functions /
// Properties are instance members, and its `Event` declarations are
// instance events raised with `RaiseEvent` inside a method.
//
// Load order: a class module must be loaded (its interpreter
// constructed) before any module that uses it is constructed, because
// `Dim x As MyClass` resolves the class name in PrePass. In the test
// harness that means `Run(classCode)` before `Run(mainCode)`.
//
// Deliberate limits (VB6 differs):
// - `Class_Terminate` is never called: there is no deterministic
//   destruction / reference counting in this interpreter.
// - `Const` declared at class-module level is not visible inside the
//   class's methods (the same pre-existing limit as module-level Const
//   inside Subs in standard modules: procedures capture their
//   environment in PrePass, before top-level statements run).
// - Arrays of class instances as fields are not supported, and a field
//   cannot be `As New` of a class whose definition is not loaded yet
//   (the name is resolved when the instance is created).
// - A `WithEvents` variable cannot be declared `As New` (as in VB6).

// One field of a class: a module-level variable declaration in the
// class module, recorded by PrePass instead of being allocated in the
// shared root environment.
public sealed class VBClassFieldDef
{
    public required string Name;
    // `Public` in a class module is a public member; `Dim` / `Private`
    // is a private field (VB6: Dim in a class module is private).
    public required bool IsPublic;
    public required Vb6Value.ValueType Type;
    public VBUserTypeDefinition? UserType;
    // Set when the field is declared `As <ClassName>`: resolved to a
    // VBClassDefinition when an instance is created.
    public string? ClassTypeName;
    // `Dim x As New <Class>`: the field is auto-created with the instance.
    public bool IsNew;
    public bool IsArray;
    public List<(int Lower, int Upper)>? Dimensions;
}

// A registered class module: its name, its PrePass (procedures,
// properties, events), its fields, and the interfaces it implements.
public sealed class VBClassDefinition
{
    public required string Name { get; init; }
    // The interpreter that owns this class (its PrePass holds the
    // procedure bodies); instance methods are invoked through it.
    public required BasicInterpreter Owner { get; init; }
    public required PrePass PrePass { get; init; }
    public List<VBClassFieldDef> Fields { get; } = new();
    // Names from `Implements <Interface>` (interface = another class).
    public List<string> Implements { get; } = new();

    private bool implementsValidated;

    public VBProcedure? FindProcedure(string name, VBProcedureKind kind)
    {
        if (PrePass.Procedures.TryGetValue(name, out var proc) && proc.Kind == kind)
            return proc;
        return null;
    }

    public bool TryGetPropertyGet(string name, out VBProcedure proc) =>
        PrePass.PropertyGets.TryGetValue(name, out proc!);

    public bool TryGetPropertyLet(string name, out VBProcedure proc) =>
        PrePass.PropertyLets.TryGetValue(name, out proc!);

    public bool TryGetPropertySet(string name, out VBProcedure proc) =>
        PrePass.PropertySets.TryGetValue(name, out proc!);

    public VBClassFieldDef? FindField(string name)
    {
        foreach (var field in Fields)
        {
            if (string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
                return field;
        }
        return null;
    }

    // Does this class (or one of its interfaces) declare a member with
    // this name? Used for the interface-dispatch fallback: a call
    // `obj.Method()` where `Method` is an interface member dispatches to
    // the implementing member `<Interface>_Method`.
    public string ResolveMemberName(string name, VBClassRegistry registry)
    {
        if (HasOwnMember(name))
            return name;
        foreach (var interfaceName in Implements)
        {
            if (!registry.TryGet(interfaceName, out var iface))
                continue;
            if (iface.HasOwnMember(name))
                return interfaceName + "_" + name;
        }
        return name;
    }

    // Any field, procedure, or property with this name (ignoring
    // visibility: the caller decides whether a private member is
    // reachable from where it is accessed).
    public bool HasOwnMember(string name)
    {
        if (FindField(name) != null)
            return true;
        if (PrePass.Procedures.ContainsKey(name))
            return true;
        return PrePass.PropertyGets.ContainsKey(name)
            || PrePass.PropertyLets.ContainsKey(name)
            || PrePass.PropertySets.ContainsKey(name);
    }

    // Is this member reachable from outside the class? Public members
    // always are; a private member is reachable only from a method of
    // this same class (`allowPrivate`).
    public static bool IsReachable(bool isPublic, bool allowPrivate) =>
        isPublic || allowPrivate;

    // VB6: a class declaring `Implements I` must provide every member of
    // I as `<I>_<Member>`. Checked once, at the first instantiation of
    // the class (the interface may be loaded after the implementing
    // class, so the check cannot run at registration time). Interface
    // members are every Sub / Function / Property of the interface
    // class except Class_Initialize / Class_Terminate; public data
    // members of an interface class are ignored (VB6 interfaces have no
    // public data members).
    public void ValidateImplements(VBClassRegistry registry)
    {
        if (implementsValidated)
            return;
        implementsValidated = true;
        foreach (var interfaceName in Implements)
        {
            if (!registry.TryGet(interfaceName, out var iface))
                throw new VBCompileErrorException($"Class '{Name}' implements unknown interface '{interfaceName}'");
            foreach (var (memberName, kind) in iface.InterfaceMembers())
            {
                var implName = interfaceName + "_" + memberName;
                var found = kind switch
                {
                    VBProcedureKind.Sub or VBProcedureKind.Function =>
                        PrePass.Procedures.TryGetValue(implName, out var impl) && impl.Kind == kind,
                    VBProcedureKind.PropertyGet => PrePass.PropertyGets.ContainsKey(implName),
                    VBProcedureKind.PropertyLet => PrePass.PropertyLets.ContainsKey(implName),
                    VBProcedureKind.PropertySet => PrePass.PropertySets.ContainsKey(implName),
                    _ => false,
                };
                if (!found)
                    throw new VBCompileErrorException(
                        $"Class '{Name}' must implement '{implName}' (member '{memberName}' of interface '{interfaceName}')");
            }
        }
    }

    // (member name, kind) for every interface member of this class.
    public IEnumerable<(string Name, VBProcedureKind Kind)> InterfaceMembers()
    {
        foreach (var (name, proc) in PrePass.Procedures)
        {
            if (proc.Kind is VBProcedureKind.Sub or VBProcedureKind.Function
                && !IsClassLifecycle(name))
                yield return (name, proc.Kind);
        }
        foreach (var name in PrePass.PropertyGets.Keys)
        {
            if (!IsClassLifecycle(name))
                yield return (name, VBProcedureKind.PropertyGet);
        }
        foreach (var name in PrePass.PropertyLets.Keys)
        {
            if (!IsClassLifecycle(name))
                yield return (name, VBProcedureKind.PropertyLet);
        }
        foreach (var name in PrePass.PropertySets.Keys)
        {
            if (!IsClassLifecycle(name))
                yield return (name, VBProcedureKind.PropertySet);
        }
    }

    private static bool IsClassLifecycle(string name) =>
        string.Equals(name, "Class_Initialize", StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, "Class_Terminate", StringComparison.OrdinalIgnoreCase);
}

// One instance of a VB6 class: its definition, one state slot per field
// (allocated in the owning interpreter's ExecutionState), and the
// WithEvents subscriptions that route its RaiseEvent calls to handlers
// in client modules.
public sealed class VBClassInstance
{
    public VBClassDefinition Definition { get; }
    // The state that owns this instance's field slots (the owning
    // interpreter's ExecutionContext.State).
    public ExecutionState State { get; }

    // Field name -> location in State (case-insensitive, like VB6).
    public Dictionary<string, int> FieldLocations { get; } = new(StringComparer.OrdinalIgnoreCase);

    // (client interpreter, WithEvents variable name) pairs subscribed to
    // this instance's events. A client subscribes by assigning the
    // instance to a `Dim WithEvents x As <Class>` variable.
    private readonly List<(BasicInterpreter Client, string VarName)> subscriptions = new();

    public VBClassInstance(VBClassDefinition definition, ExecutionState state)
    {
        Definition = definition;
        State = state;
    }

    public Vb6Value GetField(string name)
    {
        if (!FieldLocations.TryGetValue(name, out var location))
            throw new VBMethodOrDataMemberNotFoundException(name, Vb6Value.ValueType.ClassInstance);
        return State[location];
    }

    public void SetField(string name, Vb6Value value)
    {
        if (!FieldLocations.TryGetValue(name, out var location))
            throw new VBMethodOrDataMemberNotFoundException(name, Vb6Value.ValueType.ClassInstance);
        var field = Definition.FindField(name);
        if (field?.UserType == null && field != null)
            value = CoerceFieldValue(value, field.Type);
        State[location] = value;
    }

    // VB6 coerces an assigned value to the field's declared type (same
    // rules as UDT fields).
    private static Vb6Value CoerceFieldValue(Vb6Value value, Vb6Value.ValueType fieldType)
    {
        if (fieldType == Vb6Value.ValueType.ClassInstance)
            return value;
        return VBUserType.Coerce(value, fieldType);
    }

    public void Subscribe(BasicInterpreter client, string varName)
    {
        foreach (var (existingClient, existingVar) in subscriptions)
        {
            if (ReferenceEquals(existingClient, client)
                && string.Equals(existingVar, varName, StringComparison.OrdinalIgnoreCase))
                return;
        }
        subscriptions.Add((client, varName));
    }

    public void Unsubscribe(BasicInterpreter client, string varName)
    {
        subscriptions.RemoveAll(s => ReferenceEquals(s.Client, client)
            && string.Equals(s.VarName, varName, StringComparison.OrdinalIgnoreCase));
    }

    public List<(BasicInterpreter Client, string VarName)> SubscriptionsSnapshot() => new(subscriptions);
}

// Class definitions shared by the interpreters of one run: a class
// module registers itself here when it is constructed, and modules that
// use the class resolve its name here in PrePass. Lives on
// ModuleExecutionContext, which the interpreters of a run already share.
public sealed class VBClassRegistry
{
    private readonly Dictionary<string, VBClassDefinition> classes = new(StringComparer.OrdinalIgnoreCase);

    // A later registration of the same name replaces the earlier one
    // (re-loading a class module).
    public void Register(VBClassDefinition definition) => classes[definition.Name] = definition;

    public bool TryGet(string name, out VBClassDefinition definition)
    {
        if (classes.TryGetValue(name, out definition!))
            return true;
        // `Project.MyClass` resolves by its last segment, like Enum and
        // UDT names do in PrePass.
        if (name.LastIndexOf('.') is var dot and >= 0 && classes.TryGetValue(name[(dot + 1)..], out definition!))
            return true;
        definition = null!;
        return false;
    }
}
