using System;
using System.Collections.Generic;
using Antlr4.Runtime.Tree;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

public class PrePass : VB6BaseVisitor<object?>
{
    private readonly ExecutionEnvironment rootEnv;
    private readonly ExecutionState state;
    // VB7 M6 phase 2: class definitions shared by the interpreters of one
    // run (see ModuleExecutionContext.ClassRegistry).
    private readonly VBClassRegistry classRegistry;
    public Dictionary<string, (VB6Parser.SubStmtContext, ExecutionEnvironment)> subs = new();
    // VB7 M2 phase 3b: user-defined Sub/Function procedures with their
    // parameter lists, by name (case-insensitive, as in VB6). Property
    // procedures are NOT in this dictionary: a property's Get, Let, and
    // Set share one name, so they live only in the per-kind dictionaries
    // below and are looked up by the call site that needs each kind.
    public Dictionary<string, VBProcedure> Procedures { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, VBProcedure> Functions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, VBProcedure> PropertyGets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, VBProcedure> PropertyLets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, VBProcedure> PropertySets { get; } = new(StringComparer.OrdinalIgnoreCase);

    // VB7 M6 phase 1: `Event` declarations, by name (case-insensitive).
    // An event has parameters but no body; see VisitEventStmt.
    public Dictionary<string, VBProcedure> Events { get; } = new(StringComparer.OrdinalIgnoreCase);
    // VB7 M6 phase 1: `Dim WithEvents <var> As <type>` variables, in
    // declaration order. The source type name is recorded but not
    // resolved — there is no class model yet, so the variable is only a
    // handle whose name routes RaiseEvent to `<var>_<EventName>` handlers.
    // (name, source type name or null when there is no As clause).
    public List<(string VarName, string? SourceType)> WithEventsVariables { get; } = new();

    // VB7 M6 phase 2: class-module detection and contents. A module is a
    // class module when its header is `VERSION 1.0 CLASS`; its name comes
    // from `Attribute VB_Name`. Its module-level variables are recorded
    // as instance fields (not allocated in the root environment), its
    // `Implements` statements are recorded, and a module-level
    // `Dim x As New <Class>` is recorded for instantiation when the
    // module executes (BasicInterpreter.Execute, which can await
    // Class_Initialize — PrePass cannot).
    public bool IsClassModule { get; private set; }
    public string? ClassName { get; private set; }
    public List<VBClassFieldDef> ClassFields { get; } = new();
    public List<string> ImplementedInterfaces { get; } = new();
    public List<(string VarName, string ClassName)> AutoNewVariables { get; } = new();

    public bool TryGetClassDefinition(string name, out VBClassDefinition definition) =>
        classRegistry.TryGet(name, out definition);

    // VB7 M6 phase 2: is this name a class type? Besides the registry,
    // a class module may refer to its own type (`Private m_Child As
    // Node` inside Node itself) — the class registers only after its own
    // PrePass, so its own name counts here too. Used for type resolution
    // only; the definition itself is looked up in the registry at
    // instantiation time, when it exists.
    public bool IsClassTypeName(string name) =>
        classRegistry.TryGet(name, out _) ||
        (IsClassModule && ClassName != null && string.Equals(name, ClassName, StringComparison.OrdinalIgnoreCase));
    public List<VB6Parser.BlockContext> topLevelBlocks = new();
    public bool RequireVariableDefinitions { get; private set; }
    public int ArrayBase { get; private set; } = 0;
    // VB7 M2: true after `Option Compare Text` in the module.
    public bool TextCompare { get; private set; }

    // VB7 M2 phase 3a: Enum type names and user-defined type definitions,
    // registered before the module body is visited, so a Dim can use a Type
    // or Enum declared later in the module, and so Subs (whose env is
    // cloned when visited) see the enum constants.
    public Dictionary<string, VBUserTypeDefinition> UserTypes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> EnumTypes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsEnumType(string name) =>
        EnumTypes.Contains(name) || (name.LastIndexOf('.') is var dot and >= 0 && EnumTypes.Contains(name[(dot + 1)..]));

    public bool TryGetUserType(string name, out VBUserTypeDefinition definition)
    {
        if (UserTypes.TryGetValue(name, out definition!))
            return true;
        if (name.LastIndexOf('.') is var dot and >= 0 && UserTypes.TryGetValue(name[(dot + 1)..], out definition!))
            return true;
        definition = null!;
        return false;
    }

    // True when the As clause names an Enum or a user-defined type.
    // `type` is the value type for enums (Integer, already array-wrapped
    // when isArray); `userType` is set for UDTs (never an array — arrays
    // of UDTs are not supported and throw here). Returns false for base
    // types and for unknown complex types (the caller then falls back to
    // its existing handling, which throws for unknown complex types).
    public bool TryResolveDeclaredType(VB6Parser.AsTypeClauseContext? asTypeClause, bool isArray,
        out Vb6Value.ValueType type, out VBUserTypeDefinition? userType)
    {
        type = Vb6Value.ValueType.EmptyVariant;
        userType = null;
        var complexType = asTypeClause?.type().complexType();
        if (complexType == null)
            return false;
        var name = complexType.GetText();
        if (IsEnumType(name))
        {
            type = Vb6Value.ValueType.Integer;
            if (isArray)
                type = new Vb6Value.ValueType(type, true);
            return true;
        }
        if (TryGetUserType(name, out var definition))
        {
            if (isArray)
                throw new NotImplementedException("Arrays of user-defined types are not supported");
            userType = definition;
            return true;
        }
        return false;
    }

    public PrePass(ExecutionEnvironment rootEnv, ExecutionState state, VBClassRegistry classRegistry)
    {
        this.rootEnv = rootEnv;
        this.state = state;
        this.classRegistry = classRegistry;
    }

    // VB7 M6 phase 2: `VERSION 1.0 CLASS` marks a class module (a .cls
    // file). Standard modules and forms have no CLASS keyword here.
    public override object? VisitModuleHeader(VB6Parser.ModuleHeaderContext context)
    {
        if (context.CLASS() != null)
            IsClassModule = true;
        return default;
    }

    public override object? VisitModuleBlock(VB6Parser.ModuleBlockContext context)
    {
        topLevelBlocks.Add(context.block());
        Visit(context.block());
        return default;
    }

    // VB7 M2 phase 3a: register Enum/Type declarations before visiting
    // the module body. Enum and Type are moduleBodyElements of their own
    // (not part of a moduleBlock), so they must be collected from the
    // whole module body; this also lets declarations appear after their
    // first use, and lets Subs (whose env is cloned when visited) see the
    // enum constants.
    public override object? VisitModuleBody(VB6Parser.ModuleBodyContext context)
    {
        CollectDeclarations(context);
        return base.VisitModuleBody(context);
    }

    // Walk the module-level tree (but not into Sub/Function bodies, where
    // Enum/Type are not allowed) and register Enum/Type declarations.
    // Called again by the normal visit; the Visit* methods below are
    // idempotent, so the second pass is a no-op.
    private void CollectDeclarations(IParseTree node)
    {
        if (node is VB6Parser.SubStmtContext or VB6Parser.FunctionStmtContext
            or VB6Parser.PropertyGetStmtContext or VB6Parser.PropertyLetStmtContext or VB6Parser.PropertySetStmtContext)
            return;
        if (node is VB6Parser.EnumerationStmtContext enumStmt)
            VisitEnumerationStmt(enumStmt);
        else if (node is VB6Parser.TypeStmtContext typeStmt)
            VisitTypeStmt(typeStmt);
        for (var i = 0; i < node.ChildCount; i++)
            CollectDeclarations(node.GetChild(i));
    }

    public override object? VisitOptionBaseStmt(VB6Parser.OptionBaseStmtContext context)
    {
        ArrayBase = int.Parse(context.INTEGERLITERAL().GetText());
        return default;
    }

    public override object? VisitOptionCompareStmt(VB6Parser.OptionCompareStmtContext context)
    {
        // VB7 M2: `Option Compare Text` makes string comparisons
        // case-insensitive (=, <>, <, >, Select Case, and the default
        // compare of InStr/Replace/Split). Binary (the default) is ordinal.
        TextCompare = context.TEXT() != null;
        return default;
    }

    public override object? VisitOptionPrivateModuleStmt(VB6Parser.OptionPrivateModuleStmtContext context)
        => throw new NotImplementedException("Option private module not supported");

    public override object? VisitOptionExplicitStmt(VB6Parser.OptionExplicitStmtContext context)
    {
        RequireVariableDefinitions = true;
        return default;
    }

    // Parse the literal bounds of a Dim (`Dim a(5)`, `Dim a(1 To 5)`) or
    // a field declaration. Returns (isArray, dimensions); dimensions is
    // null for a dynamic array (`Dim a()`).
    private (bool IsArray, List<(int, int)>? Dimensions) ParseLiteralDimensions(VB6Parser.VariableSubStmtContext subStmt)
    {
        bool isArray = false;
        List<(int, int)>? dimensions = null;
        if (subStmt.LPAREN() != null && subStmt.RPAREN() != null) // array
        {
            isArray = true;
            if (subStmt.subscripts() != null)
            {
                dimensions = new List<(int, int)>();
                int arrayLowerBound;
                int arrayUpperBound;
                foreach (var dimension in subStmt.subscripts().subscript())
                {
                    var size = dimension.valueStmt();
                    if (size.Length == 2)
                    {
                        arrayLowerBound = int.Parse(size[0].GetText());
                        arrayUpperBound = int.Parse(size[1].GetText());
                    }
                    else if (size.Length == 1)
                    {
                        arrayLowerBound = ArrayBase;
                        arrayUpperBound = int.Parse(size[0].GetText());
                    }
                    else
                        throw new VBCompileErrorException("Either specify upper bound or lower and upper bound");
                    dimensions.Add((arrayLowerBound, arrayUpperBound));
                }
            }
        }
        return (isArray, dimensions);
    }

    // Resolve the As clause of one variable declaration into its final
    // value type. Handles Enum / UDT (via TryResolveDeclaredType), class
    // types (registered in the class registry — `type` is then
    // ClassInstance and `classTypeName` holds the name), and base types.
    // `isNew` is true for `As New <Class>`. Returns false when there is
    // no As clause (Variant, or a Variant array when isArray).
    private bool ResolveDeclaredType(VB6Parser.VariableSubStmtContext subStmt, bool isArray,
        out Vb6Value.ValueType type, out VBUserTypeDefinition? userType,
        out string? classTypeName, out bool isNew)
    {
        type = Vb6Value.ValueType.EmptyVariant;
        userType = null;
        classTypeName = null;
        isNew = false;
        var clause = subStmt.asTypeClause();
        if (clause == null)
        {
            if (isArray)
                type = new Vb6Value.ValueType(type, true);
            return false;
        }
        isNew = clause.NEW() != null;
        if (clause.fieldLength() != null)
            throw new NotImplementedException("fieldLength as type not implemented");
        if (TryResolveDeclaredType(clause, isArray, out var declaredType, out var resolvedUserType))
        {
            if (isNew)
                throw new VBCompileErrorException("As New requires a class type");
            type = declaredType;
            userType = resolvedUserType;
            return true;
        }
        if (clause.type().complexType() is { } complex)
        {
            var name = complex.GetText();
            if (IsClassTypeName(name))
            {
                if (isArray)
                    throw new NotImplementedException($"Arrays of class '{name}' are not supported");
                type = Vb6Value.ValueType.ClassInstance;
                classTypeName = name;
                return true;
            }
            throw new NotImplementedException("complex type as type not implemented");
        }
        if (isNew)
            throw new VBCompileErrorException("As New requires a class type");
        type = MapBaseType(clause.type().baseType());
        if (isArray)
            type = new Vb6Value.ValueType(type, true);
        return true;
    }

    public override object? VisitVariableStmt(VB6Parser.VariableStmtContext context)
    {
        // VB7 M6 phase 1: `Dim WithEvents x As <type>` (or `Public /
        // Private WithEvents x As <type>`) declares an event source. The
        // source type is recorded by name only — there is no class model
        // yet — and the variable gets a placeholder value so it exists in
        // the module environment. RaiseEvent dispatches to
        // `<var>_<EventName>` Subs (see StatementExecutor). A WithEvents
        // variable may not be an array.
        if (context.WITHEVENTS() != null)
        {
            foreach (var subStmt in context.variableListStmt().variableSubStmt())
            {
                if (subStmt.typeHint() != null)
                    throw new NotImplementedException("WithEvents type hints not implemented");
                if (subStmt.LPAREN() != null)
                    throw new NotImplementedException("WithEvents array variables are not supported");
                var name = subStmt.ambiguousIdentifier().GetText();
                string? sourceType = null;
                if (subStmt.asTypeClause() != null)
                {
                    var clause = subStmt.asTypeClause();
                    // VB7 M6 phase 2: a WithEvents variable cannot be
                    // declared As New (as in VB6).
                    if (clause.NEW() != null)
                        throw new VBCompileErrorException("WithEvents variable cannot be declared As New");
                    sourceType = clause.type().GetText();
                }
                if (!WithEventsVariables.Exists(v => string.Equals(v.VarName, name, StringComparison.OrdinalIgnoreCase)))
                    WithEventsVariables.Add((name, sourceType));
                if (!rootEnv.TryGetVariableLocation(name, out _))
                {
                    // VB7 M6 phase 2: a WithEvents variable of a class
                    // type starts as Nothing (a class instance); any
                    // other source type keeps the EmptyVariant
                    // placeholder (its type is not resolved).
                    var value = sourceType != null && IsClassTypeName(sourceType)
                        ? new Vb6Value(Vb6Value.ValueType.ClassInstance)
                        : new Vb6Value(Vb6Value.ValueType.EmptyVariant);
                    var location = state.Alloc(value);
                    rootEnv.DefineVariable(name, location);
                }
            }
            return default;
        }

        // VB7 M6 phase 2: in a class module, module-level variables are
        // instance fields, not shared module variables. They are recorded
        // here (one slot per instance, allocated when the instance is
        // created) and never allocated in the root environment. `Dim` /
        // `Private` is a private field; only `Public` is a public member.
        if (IsClassModule && (context.DIM() != null || context.visibility() != null))
        {
            foreach (var subStmt in context.variableListStmt().variableSubStmt())
            {
                if (subStmt.typeHint() != null)
                    throw new NotImplementedException("DIM type hints not implemented");
                var fieldName = subStmt.ambiguousIdentifier().GetText();
                if (ClassFields.Exists(f => string.Equals(f.Name, fieldName, StringComparison.OrdinalIgnoreCase)))
                    throw new VBCompileErrorException($"Duplicate field '{fieldName}' in class");
                var (isArray, dimensions) = ParseLiteralDimensions(subStmt);
                ResolveDeclaredType(subStmt, isArray, out var type, out var userType, out var classTypeName, out var isNew);
                ClassFields.Add(new VBClassFieldDef
                {
                    Name = fieldName,
                    IsPublic = context.visibility()?.PUBLIC() != null,
                    Type = type,
                    UserType = userType,
                    ClassTypeName = classTypeName,
                    IsNew = isNew,
                    IsArray = isArray,
                    Dimensions = dimensions,
                });
            }
            return default;
        }

        // VB7 M6 phase 1: module-level `Public x As ...` / `Private x As
        // ...` behave like `Dim` (visibility is ignored; the variable is
        // module-scoped either way). `Static` is still not supported at
        // module level.
        if (context.DIM() != null || context.visibility() != null)
        {
            foreach (var subStmt in context.variableListStmt().variableSubStmt())
            {
                if (subStmt.typeHint() != null)
                    throw new NotImplementedException("DIM type hints not implemented");
                var (isArray, dimensions) = ParseLiteralDimensions(subStmt);

                ResolveDeclaredType(subStmt, isArray, out var type, out var userType, out var classTypeName, out var isNew);

                Vb6Value value;
                if (userType != null)
                    value = new Vb6Value(userType.CreateInstance());
                else if (classTypeName != null)
                {
                    // VB7 M6 phase 2: `Dim x As <Class>` starts as
                    // Nothing; `Dim x As New <Class>` is instantiated
                    // when the module executes (see AutoNewVariables).
                    value = new Vb6Value(Vb6Value.ValueType.ClassInstance);
                    if (isNew)
                        AutoNewVariables.Add((subStmt.ambiguousIdentifier().GetText(), classTypeName));
                }
                else
                    value = dimensions != null ? new Vb6Value(type, dimensions) : new Vb6Value(type);
                // VB7 M2: an array declared with bounds (`Dim a(5)`) is
                // fixed-size; one declared without (`Dim a()`) is dynamic.
                if (value.Value is VBArray declaredArray)
                    declaredArray.IsFixedSize = dimensions != null;
                var location = state.Alloc(value);
                rootEnv.DefineVariable(subStmt.ambiguousIdentifier().GetText(), location);
            }
        }
        else
            throw new NotImplementedException("non dim variables not supported");

        return default;
    }
    public override object? VisitDeclareStmt(VB6Parser.DeclareStmtContext context)
        => throw new NotImplementedException("DECLARE not supported");

    // VB7 M2 phase 3a: Enum members are integer constants registered in
    // the root env at PrePass time (like Const, but visible everywhere,
    // including inside Subs). Values auto-increment from 0; an explicit
    // `= n` resets the sequence. Only integer literal expressions are
    // supported for values (decimal / &H hex / &O octal literals, unary
    // +/-, parentheses, +/-, references to earlier enum members);
    // anything else is a compile error. Public/Private visibility is
    // ignored.
    public override object? VisitEnumerationStmt(VB6Parser.EnumerationStmtContext context)
    {
        var enumName = context.ambiguousIdentifier().GetText();
        if (EnumTypes.Contains(enumName))
            return default;
        EnumTypes.Add(enumName);
        long next = 0;
        foreach (var constant in context.enumerationStmt_Constant())
        {
            var memberName = constant.ambiguousIdentifier().GetText();
            if (constant.valueStmt() != null)
                next = EvaluateEnumValue(constant.valueStmt().GetText());
            if (next is < int.MinValue or > int.MaxValue)
                throw new VBCompileErrorException($"Enum member '{memberName}' value {next} is out of range");
            var location = state.Alloc(new Vb6Value((int)next));
            rootEnv.DefineVariable(memberName, location);
            next++;
        }
        return default;
    }

    private long EvaluateEnumValue(string text)
    {
        var parser = new EnumValueParser(text, name =>
        {
            if (!rootEnv.TryGetVariableLocation(name, out var location))
                throw new VBCompileErrorException($"Enum member value refers to unknown name '{name}' (only integer literals and earlier enum members are supported)");
            var value = state[location];
            if (value.Type != Vb6Value.ValueType.Integer)
                throw new VBCompileErrorException($"Enum member value '{name}' is not an integer constant");
            return (int)value.Value!;
        });
        return parser.Parse();
    }

    // Tiny parser for Enum member value expressions: integer literals
    // (decimal, &H hex, &O octal), unary +/-, parentheses, +/-, and
    // references to already-registered integer constants.
    private sealed class EnumValueParser
    {
        private readonly string text;
        private readonly Func<string, int> resolveName;
        private int pos;

        public EnumValueParser(string text, Func<string, int> resolveName)
        {
            this.text = text;
            this.resolveName = resolveName;
        }

        public long Parse()
        {
            var value = ParseExpr();
            SkipWs();
            if (pos != text.Length)
                throw new VBCompileErrorException($"Invalid Enum member value '{text}'");
            return value;
        }

        private long ParseExpr()
        {
            var value = ParseTerm();
            while (true)
            {
                SkipWs();
                if (pos < text.Length && text[pos] == '+')
                {
                    pos++;
                    value += ParseTerm();
                }
                else if (pos < text.Length && text[pos] == '-')
                {
                    pos++;
                    value -= ParseTerm();
                }
                else
                    return value;
            }
        }

        private long ParseTerm()
        {
            SkipWs();
            if (pos < text.Length && text[pos] == '+')
            {
                pos++;
                return ParseTerm();
            }
            if (pos < text.Length && text[pos] == '-')
            {
                pos++;
                return -ParseTerm();
            }
            return ParsePrimary();
        }

        private long ParsePrimary()
        {
            SkipWs();
            if (pos < text.Length && text[pos] == '(')
            {
                pos++;
                var value = ParseExpr();
                SkipWs();
                if (pos >= text.Length || text[pos] != ')')
                    throw new VBCompileErrorException($"Invalid Enum member value '{text}' (missing ')')");
                pos++;
                return value;
            }
            if (pos < text.Length && text[pos] == '&')
            {
                pos++;
                if (pos < text.Length && (text[pos] == 'H' || text[pos] == 'h'))
                {
                    pos++;
                    var digits = ReadWhile(c => char.IsDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));
                    if (digits.Length == 0)
                        throw new VBCompileErrorException($"Invalid Enum member value '{text}'");
                    return Convert.ToInt64(digits, 16);
                }
                if (pos < text.Length && (text[pos] == 'O' || text[pos] == 'o'))
                {
                    pos++;
                    var digits = ReadWhile(c => c >= '0' && c <= '7');
                    if (digits.Length == 0)
                        throw new VBCompileErrorException($"Invalid Enum member value '{text}'");
                    return Convert.ToInt64(digits, 8);
                }
                throw new VBCompileErrorException($"Invalid Enum member value '{text}'");
            }
            if (pos < text.Length && char.IsDigit(text[pos]))
                return long.Parse(ReadWhile(char.IsDigit));
            if (pos < text.Length && (char.IsLetter(text[pos]) || text[pos] == '_'))
                return resolveName(ReadWhile(c => char.IsLetterOrDigit(c) || c == '_'));
            throw new VBCompileErrorException($"Invalid Enum member value '{text}'");
        }

        private string ReadWhile(Func<char, bool> predicate)
        {
            var start = pos;
            while (pos < text.Length && predicate(text[pos]))
                pos++;
            return text[start..pos];
        }

        private void SkipWs()
        {
            while (pos < text.Length && char.IsWhiteSpace(text[pos]))
                pos++;
        }
    }

    // VB7 M6 phase 1: `Event Name(arg As Type, ...)` registers the event
    // with its parameter list so RaiseEvent can check the argument count
    // and bind handler arguments. Visibility (Public/Private) is
    // ignored. The event has no body and cannot be invoked as a
    // procedure. Limits: events are module-scoped — a handler must be a
    // `<WithEventsVar>_<EventName>` Sub in the same module, and the
    // WithEvents variable's source type is not checked (no class model
    // yet, so an event cannot be raised on a real object instance).
    public override object? VisitEventStmt(VB6Parser.EventStmtContext context)
    {
        var procedure = new VBProcedure
        {
            Name = context.ambiguousIdentifier().GetText(),
            Kind = VBProcedureKind.Event,
            Parameters = VBProcedureSignature.ParseParameters(context.argList(), this),
            Body = null,
            IsPublic = IsPublicVisibility(context.visibility()),
            CapturedEnv = rootEnv.Clone(),
        };
        Events[procedure.Name] = procedure;
        return default;
    }

    // VB7 M6 phase 1: `Attribute VB_Name = "..."` header lines (real VB6
    // .frm/.bas files) carry no runtime meaning for the interpreter, so
    // they are accepted and ignored — here and in StatementExecutor, so
    // they are harmless wherever they appear.
    // VB7 M6 phase 2: in a class module the VB_Name attribute is the
    // class name (the name `Dim x As <Class>` and `New <Class>` resolve).
    public override object? VisitAttributeStmt(VB6Parser.AttributeStmtContext context)
    {
        if (context.implicitCallStmt_InStmt() is { } nameCall
            && string.Equals(nameCall.GetText(), "VB_Name", StringComparison.OrdinalIgnoreCase)
            && context.literal().Length > 0)
        {
            var literal = context.literal(0).GetText();
            if (literal.Length >= 2 && literal[0] == '"' && literal[^1] == '"')
                ClassName = literal.Substring(1, literal.Length - 2);
        }
        return default;
    }

    // VB7 M6 phase 2: `Implements <Interface>` in a class module records
    // the interface; the implementing members (`<Interface>_<Member>`)
    // are checked when the class is first instantiated (see
    // VBClassDefinition.ValidateImplements). In a standard module
    // Implements is invalid VB6; PrePass leaves it for StatementExecutor,
    // which throws NotImplementedException when the module executes.
    public override object? VisitImplementsStmt(VB6Parser.ImplementsStmtContext context)
    {
        if (IsClassModule)
        {
            var interfaceName = context.ambiguousIdentifier().GetText();
            if (!ImplementedInterfaces.Exists(i => string.Equals(i, interfaceName, StringComparison.OrdinalIgnoreCase)))
                ImplementedInterfaces.Add(interfaceName);
        }
        return default;
    }

    // VB7 M6 phase 2: members without a visibility keyword default to
    // Public in VB6; only Private is non-public. (In standard modules
    // visibility is ignored, as before.)
    private static bool IsPublicVisibility(VB6Parser.VisibilityContext? visibility) =>
        visibility == null || visibility.PRIVATE() == null;

    public override object? VisitMacroIfThenElseStmt(VB6Parser.MacroIfThenElseStmtContext context)
        => throw new NotImplementedException("macro if then else not supported");

    public override object? VisitPropertyGetStmt(VB6Parser.PropertyGetStmtContext context)
    {
        // VB7 M2 phase 3b: module-level Property Get (see BasicInterpreter
        // for the subset that is supported and its limits).
        if (context.typeHint() != null)
            throw new NotImplementedException("Property type hints not implemented");
        var (returnType, returnUserType, returnClassTypeName) = VBProcedureSignature.ParseReturnType(context.asTypeClause(), this);
        var procedure = new VBProcedure
        {
            Name = context.ambiguousIdentifier().GetText(),
            Kind = VBProcedureKind.PropertyGet,
            Parameters = VBProcedureSignature.ParseParameters(context.argList(), this),
            ReturnType = returnType,
            ReturnUserType = returnUserType,
            ReturnClassTypeName = returnClassTypeName,
            IsPublic = IsPublicVisibility(context.visibility()),
            Body = context.block(),
            CapturedEnv = rootEnv.Clone(),
        };
        PropertyGets[procedure.Name] = procedure;
        return default;
    }

    public override object? VisitPropertySetStmt(VB6Parser.PropertySetStmtContext context)
    {
        // VB7 M2 phase 3b: module-level Property Set.
        var procedure = new VBProcedure
        {
            Name = context.ambiguousIdentifier().GetText(),
            Kind = VBProcedureKind.PropertySet,
            Parameters = VBProcedureSignature.ParseParameters(context.argList(), this),
            IsPublic = IsPublicVisibility(context.visibility()),
            Body = context.block(),
            CapturedEnv = rootEnv.Clone(),
        };
        PropertySets[procedure.Name] = procedure;
        return default;
    }

    public override object? VisitPropertyLetStmt(VB6Parser.PropertyLetStmtContext context)
    {
        // VB7 M2 phase 3b: module-level Property Let.
        var procedure = new VBProcedure
        {
            Name = context.ambiguousIdentifier().GetText(),
            Kind = VBProcedureKind.PropertyLet,
            Parameters = VBProcedureSignature.ParseParameters(context.argList(), this),
            IsPublic = IsPublicVisibility(context.visibility()),
            Body = context.block(),
            CapturedEnv = rootEnv.Clone(),
        };
        PropertyLets[procedure.Name] = procedure;
        return default;
    }

    // VB7 M2 phase 3a: register a user-defined type. Fields are scalar
    // only: an array field or a field of another user-defined type is not
    // supported in this part. A field with no As clause is a Variant.
    // `String * n` (fixed-length string) is stored as a plain String.
    public override object? VisitTypeStmt(VB6Parser.TypeStmtContext context)
    {
        var typeName = context.ambiguousIdentifier().GetText();
        if (UserTypes.ContainsKey(typeName))
            return default;
        var definition = new VBUserTypeDefinition { Name = typeName };
        foreach (var element in context.typeStmt_Element())
        {
            var fieldName = element.ambiguousIdentifier().GetText();
            if (element.LPAREN() != null)
                throw new NotImplementedException($"User-defined type '{typeName}': array field '{fieldName}' is not supported");
            var fieldType = Vb6Value.ValueType.EmptyVariant;
            if (element.asTypeClause() != null)
            {
                var clause = element.asTypeClause();
                if (clause.type().complexType() != null)
                    throw new NotImplementedException($"User-defined type '{typeName}': field '{fieldName}' of a user-defined type is not supported");
                if (clause.fieldLength() != null && clause.type().baseType()?.STRING() == null)
                    throw new NotImplementedException($"User-defined type '{typeName}': fixed length is only supported for String fields");
                fieldType = MapBaseType(clause.type().baseType());
            }
            definition.Fields.Add((fieldName, fieldType));
        }
        UserTypes[typeName] = definition;
        return default;
    }

    // Shared base-type mapping for Type fields. Long and Byte have no
    // distinct Vb6Value type (VB6 Long is 32-bit, like our Integer).
    public static Vb6Value.ValueType MapBaseType(VB6Parser.BaseTypeContext? baseType)
    {
        if (baseType == null)
            throw new NotImplementedException("complex type as type not implemented");
        if (baseType.STRING() != null)
            return Vb6Value.ValueType.String;
        if (baseType.INTEGER() != null)
            return Vb6Value.ValueType.Integer;
        if (baseType.SINGLE() != null)
            return Vb6Value.ValueType.Single;
        if (baseType.DOUBLE() != null)
            return Vb6Value.ValueType.Double;
        if (baseType.BOOLEAN() != null)
            return Vb6Value.ValueType.Boolean;
        if (baseType.DATE() != null)
            return Vb6Value.ValueType.Date;
        if (baseType.LONG() != null)
            return Vb6Value.ValueType.Integer;
        if (baseType.BYTE() != null)
            return Vb6Value.ValueType.Integer;
        if (baseType.VARIANT() != null)
            return Vb6Value.ValueType.EmptyVariant;
        // VB7 M4 phase 1: `Dim x As Object` holds a .NET object from the
        // bridge (or any CSharpProxyObject); it starts as Nothing (null).
        if (baseType.OBJECT() != null)
            return Vb6Value.ValueType.CSharpProxyObject;
        throw new NotImplementedException("base type " + baseType.GetChild(0) + " not implemented");
    }

    public override object? VisitFunctionStmt(VB6Parser.FunctionStmtContext context)
    {
        // VB7 M2 phase 3b: register the Function with its parameter list
        // and return type; invocation is BasicInterpreter.InvokeProcedure.
        var (returnType, returnUserType, returnClassTypeName) = VBProcedureSignature.ParseReturnType(context.asTypeClause(), this);
        var procedure = new VBProcedure
        {
            Name = context.ambiguousIdentifier().GetText(),
            Kind = VBProcedureKind.Function,
            Parameters = VBProcedureSignature.ParseParameters(context.argList(), this),
            ReturnType = returnType,
            ReturnUserType = returnUserType,
            ReturnClassTypeName = returnClassTypeName,
            IsPublic = IsPublicVisibility(context.visibility()),
            Body = context.block(),
            CapturedEnv = rootEnv.Clone(),
        };
        Procedures[procedure.Name] = procedure;
        Functions[procedure.Name] = procedure;
        return default;
    }

    public override object? VisitSubStmt(VB6Parser.SubStmtContext context)
    {
        subs[context.ambiguousIdentifier().GetText()] = (context, rootEnv.Clone());
        // VB7 M2 phase 3b: also register the Sub as a procedure, so calls
        // bind its parameters (Functions and Properties go through the
        // same invocation path).
        var procedure = new VBProcedure
        {
            Name = context.ambiguousIdentifier().GetText(),
            Kind = VBProcedureKind.Sub,
            Parameters = VBProcedureSignature.ParseParameters(context.argList(), this),
            IsPublic = IsPublicVisibility(context.visibility()),
            Body = context.block(),
            CapturedEnv = rootEnv.Clone(),
        };
        Procedures[procedure.Name] = procedure;
        return default;
    }
}