using System;
using System.Collections.Generic;
using System.Linq;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

// VB7 M2 phase 3a: user-defined types (`Type ... End Type`).
//
// A type definition is registered in the PrePass (see PrePass.UserTypes).
// A value is a reference type holding one Vb6Value per field, stored in a
// Vb6Value through the existing CSharpProxyObject slot, so Vb6Value's
// equality / hash semantics for existing types are untouched. Fields are
// scalar only in this part: an array field or a field of another
// user-defined type is a compile error (see PrePass.VisitTypeStmt).
public sealed class VBUserTypeDefinition
{
    public required string Name { get; init; }

    public List<(string Name, Vb6Value.ValueType FieldType)> Fields { get; } = new();

    public VBUserType CreateInstance() => new(this);
}

public sealed class VBUserType : ICSharpProxy
{
    public VBUserTypeDefinition Definition { get; }

    // Case-insensitive like VB6 identifiers; insertion-ordered.
    public Dictionary<string, Vb6Value> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);

    public VBUserType(VBUserTypeDefinition definition)
    {
        Definition = definition;
        foreach (var (name, fieldType) in definition.Fields)
            Fields[name] = new Vb6Value(fieldType);
    }

    private VBUserType(VBUserTypeDefinition definition, Dictionary<string, Vb6Value> fields)
    {
        Definition = definition;
        Fields = fields;
    }

    // A whole-UDT assignment (`p2 = p1`) copies the fields, as in VB6, so
    // later writes to one variable do not affect the other.
    public VBUserType Clone()
    {
        var copy = new Dictionary<string, Vb6Value>(Fields, StringComparer.OrdinalIgnoreCase);
        foreach (var key in copy.Keys.ToList())
            if (copy[key].Value is VBUserType nested)
                copy[key] = new Vb6Value(nested.Clone());
        return new VBUserType(Definition, copy);
    }

    public bool TryGetField(string name, out Vb6Value value) => Fields.TryGetValue(name, out value);

    public void SetField(string name, Vb6Value value)
    {
        var fieldType = Definition.Fields
            .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).FieldType;
        Fields[name] = fieldType != null ? Coerce(value, fieldType) : value;
    }

    // VB6 coerces an assigned value to the field's declared type.
    // VB7 M6 phase 2: also used for class-instance fields (VBClassInstance).
    internal static Vb6Value Coerce(Vb6Value value, Vb6Value.ValueType fieldType)
    {
        if (value.Type == fieldType || value.IsNull)
            return value;
        if (fieldType == Vb6Value.ValueType.Integer)
        {
            if (value.Type == Vb6Value.ValueType.Double)
                return new Vb6Value(Convert.ToInt32((double)value.Value!));
            if (value.Type == Vb6Value.ValueType.Single)
                return new Vb6Value(Convert.ToInt32((float)value.Value!));
            if (value.Type == Vb6Value.ValueType.String && int.TryParse((string)value.Value!, out var parsed))
                return new Vb6Value(parsed);
            if (value.Type == Vb6Value.ValueType.Boolean)
                return new Vb6Value((bool)value.Value! ? 1 : 0);
        }
        if (fieldType == Vb6Value.ValueType.Single)
        {
            if (value.Type == Vb6Value.ValueType.Integer)
                return new Vb6Value((float)(int)value.Value!);
            if (value.Type == Vb6Value.ValueType.Double)
                return new Vb6Value((float)(double)value.Value!);
        }
        if (fieldType == Vb6Value.ValueType.Double)
        {
            if (value.Type == Vb6Value.ValueType.Integer)
                return new Vb6Value((double)(int)value.Value!);
            if (value.Type == Vb6Value.ValueType.Single)
                return new Vb6Value((double)(float)value.Value!);
        }
        if (fieldType == Vb6Value.ValueType.String)
            return new Vb6Value(value.Value?.ToString() ?? "");
        if (fieldType == Vb6Value.ValueType.Boolean)
        {
            if (value.Type == Vb6Value.ValueType.Integer)
                return new Vb6Value((int)value.Value! != 0);
            if (value.Type == Vb6Value.ValueType.String && bool.TryParse((string)value.Value!, out var parsed))
                return new Vb6Value(parsed);
        }
        return value;
    }

    // User-defined types have no methods; a method call on one is an error.
    public void Call(string method, List<Vb6Value> args) =>
        throw new NotImplementedException($"User-defined type '{Definition.Name}' has no method '{method}'");
}
