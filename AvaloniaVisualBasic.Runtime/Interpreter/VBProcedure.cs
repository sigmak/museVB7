using System;
using System.Collections.Generic;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

// VB7 M2 phase 3b: a user-defined Sub, Function, or Property procedure
// registered by PrePass, with its declared parameter list.
public enum VBProcedureKind
{
    Sub,
    Function,
    PropertyGet,
    PropertyLet,
    PropertySet,
    // VB7 M6 phase 1: an `Event` declaration. It has parameters but no
    // body; it is raised with RaiseEvent and handled by
    // `<WithEventsVar>_<EventName>` Subs. It lives in PrePass.Events,
    // not in Procedures, so it can never be invoked as a procedure.
    Event,
}

public sealed class VBParameter
{
    public required string Name;
    // VB6 passes ByRef unless ByVal is declared, so the default is ByRef.
    public bool ByRef = true;
    public bool IsOptional;
    public bool IsParamArray;
    public bool IsArray;
    public Vb6Value.ValueType Type = Vb6Value.ValueType.EmptyVariant;
    public VBUserTypeDefinition? UserType;
    // VB7 M6 phase 2: set when the parameter is declared `As <ClassName>`
    // (Type is then ClassInstance, defaulting to Nothing).
    public string? ClassTypeName;
    // `Optional x = <default>`: the default expression, evaluated in the
    // caller's environment when the argument is omitted.
    public VB6Parser.ValueStmtContext? DefaultValueExpr;
}

public sealed class VBProcedure
{
    public required string Name;
    public required VBProcedureKind Kind;
    public required List<VBParameter> Parameters;
    // Return type for Function / Property Get (null = Variant, the VB6
    // default when there is no As clause). For a UDT return,
    // ReturnUserType is set instead of ReturnType.
    public Vb6Value.ValueType? ReturnType;
    public VBUserTypeDefinition? ReturnUserType;
    // VB7 M6 phase 2: set when the return type is a class
    // (`Function Make() As MyClass`); the return variable then starts as
    // Nothing. Like ReturnUserType, it is set instead of ReturnType.
    public string? ReturnClassTypeName;
    // VB7 M6 phase 2: `Private Sub` / `Private Function` / `Private
    // Property` in a class module is only callable from inside the class;
    // members without a visibility keyword default to Public in VB6.
    // Ignored in standard modules (visibility was already ignored there).
    public bool IsPublic = true;
    public required VB6Parser.BlockContext? Body;
    public required ExecutionEnvironment CapturedEnv;
}

// One evaluated call argument. Besides the value, a ByRef-capable target
// is recorded when the argument is a plain variable (its location in the
// caller's environment, so the callee can alias it) or an array element
// (the array plus indices, written back when the callee returns). Any
// other expression has no target and behaves as ByVal, as in VB6.
public sealed class CallArg
{
    public required Vb6Value Value;
    public int? VariableLocation;
    public (VBArray Array, List<int> Indices)? ArrayElement;

    public static CallArg FromValue(Vb6Value value) => new() { Value = value };
}

public static class VBProcedureSignature
{
    // Parse a declaration's argList into parameters. Type resolution
    // reuses PrePass (Enum -> Integer, UDT -> definition, base types).
    public static List<VBParameter> ParseParameters(VB6Parser.ArgListContext? argList, PrePass prePass)
    {
        var parameters = new List<VBParameter>();
        if (argList == null)
            return parameters;
        foreach (var arg in argList.arg())
        {
            if (arg.typeHint() != null)
                throw new NotImplementedException("Parameter type hints not implemented");
            var param = new VBParameter
            {
                Name = arg.ambiguousIdentifier().GetText(),
                ByRef = arg.BYVAL() == null, // VB6 default is ByRef
                IsOptional = arg.OPTIONAL() != null,
                IsParamArray = arg.PARAMARRAY() != null,
                IsArray = arg.LPAREN() != null,
            };
            if (arg.argDefaultValue() != null)
                param.DefaultValueExpr = arg.argDefaultValue().valueStmt();
            if (arg.asTypeClause() != null)
            {
                if (prePass.TryResolveDeclaredType(arg.asTypeClause(), param.IsArray, out var declaredType, out var userType))
                {
                    param.Type = declaredType;
                    param.UserType = userType;
                }
                // VB7 M6 phase 2: a parameter declared `As <ClassName>`.
                else if (arg.asTypeClause().type().complexType() is { } paramComplex
                    && prePass.IsClassTypeName(paramComplex.GetText()))
                {
                    if (param.IsArray)
                        throw new NotImplementedException($"Parameter '{param.Name}': arrays of class instances are not supported");
                    param.Type = Vb6Value.ValueType.ClassInstance;
                    param.ClassTypeName = paramComplex.GetText();
                }
                else if (arg.asTypeClause().type().complexType() != null)
                    throw new NotImplementedException($"Parameter '{param.Name}': complex type as type not implemented");
                else
                {
                    var baseType = PrePass.MapBaseType(arg.asTypeClause().type().baseType());
                    param.Type = param.IsArray ? new Vb6Value.ValueType(baseType, true) : baseType;
                }
            }
            else if (param.IsArray)
                param.Type = new Vb6Value.ValueType(Vb6Value.ValueType.EmptyVariant, true);
            parameters.Add(param);
        }
        // ParamArray must be the last parameter (VB6).
        for (var i = 0; i < parameters.Count - 1; i++)
        {
            if (parameters[i].IsParamArray)
                throw new VBCompileErrorException($"ParamArray parameter '{parameters[i].Name}' must be the last parameter");
        }
        return parameters;
    }

    // Parse a Function / Property Get As clause into its return type.
    // Returns (null, null, null) when there is no As clause (Variant).
    // VB7 M6 phase 2: a class return type comes back as ReturnClassType.
    public static (Vb6Value.ValueType? ReturnType, VBUserTypeDefinition? ReturnUserType, string? ReturnClassTypeName) ParseReturnType(
        VB6Parser.AsTypeClauseContext? asTypeClause, PrePass prePass)
    {
        if (asTypeClause == null)
            return (null, null, null);
        if (prePass.TryResolveDeclaredType(asTypeClause, false, out var declaredType, out var userType))
            return (declaredType, userType, null);
        if (asTypeClause.type().complexType() is { } complex
            && prePass.IsClassTypeName(complex.GetText()))
            return (Vb6Value.ValueType.ClassInstance, null, complex.GetText());
        if (asTypeClause.type().complexType() != null)
            throw new NotImplementedException("complex type as return type not implemented");
        return (PrePass.MapBaseType(asTypeClause.type().baseType()), null, null);
    }
}
