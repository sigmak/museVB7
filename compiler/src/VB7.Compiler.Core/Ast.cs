namespace VB7.Compiler;

// AST for the VB6 subset of roadmap phase 1 (language core).
// The parser (Parser.cs) builds this from the ANTLR parse tree;
// semantic analysis + code generation (CodeGen.cs) consume it.
// Anything outside the subset is a compile error, never a silent
// mis-generation.

public enum VbTypeKind
{
    Variant, Boolean, Byte, Integer, Long, Single, Double,
    String, Date, Currency, Object, UserType, EnumType, Void,
}

public sealed record VbType(VbTypeKind Kind, string? Name = null, bool IsArray = false)
{
    public static readonly VbType Variant = new(VbTypeKind.Variant);
    public static readonly VbType Boolean = new(VbTypeKind.Boolean);
    public static readonly VbType Byte = new(VbTypeKind.Byte);
    public static readonly VbType Integer = new(VbTypeKind.Integer);
    public static readonly VbType Long = new(VbTypeKind.Long);
    public static readonly VbType Single = new(VbTypeKind.Single);
    public static readonly VbType Double = new(VbTypeKind.Double);
    public static readonly VbType String = new(VbTypeKind.String);
    public static readonly VbType Date = new(VbTypeKind.Date);
    public static readonly VbType Void = new(VbTypeKind.Void);

    public bool IsNumeric => Kind is VbTypeKind.Byte or VbTypeKind.Integer
        or VbTypeKind.Long or VbTypeKind.Single or VbTypeKind.Double
        or VbTypeKind.Currency;
}

public sealed record ModuleAst(
    string Name,
    List<FieldDecl> Fields,
    List<ConstDecl> Consts,
    List<EnumDecl> Enums,
    List<TypeDecl> Types,
    List<ProcDecl> Procs);

public sealed record FieldDecl(string Name, VbType Type, List<(Expr? Lower, Expr Upper)>? Bounds, bool IsPublic);
public sealed record ConstDecl(string Name, VbType? Type, Expr Value, bool IsPublic);
public sealed record EnumDecl(string Name, List<(string Name, Expr? Value)> Members);
public sealed record TypeDecl(string Name, List<(string Name, VbType Type, List<(Expr? Lower, Expr Upper)>? Bounds)> Fields);

public sealed record ParamDecl(
    string Name, VbType Type, bool ByRef, bool Optional,
    Expr? Default, bool ParamArray, bool IsArray);

public sealed record ProcDecl(
    string Name, bool IsFunction, VbType ReturnType,
    List<ParamDecl> Params, List<Stmt> Body, bool IsPublic);

// ---- statements -------------------------------------------------------
public abstract record Stmt;
public sealed record DimStmt(List<FieldDecl> Decls) : Stmt;
public sealed record AssignStmt(Expr Target, Expr Value) : Stmt;
public sealed record CallStmt(Expr Call) : Stmt;
public sealed record IfStmt(List<(Expr Cond, List<Stmt> Body)> Branches, List<Stmt>? Else) : Stmt;
public sealed record SelectStmt(Expr Value, List<CaseClause> Cases) : Stmt;
public sealed record CaseClause(List<CaseCond>? Conds, List<Stmt> Body); // null Conds = Case Else
public abstract record CaseCond;
public sealed record CaseValue(Expr Value) : CaseCond;
public sealed record CaseRange(Expr From, Expr To) : CaseCond;
public sealed record CaseIs(string Op, Expr Value) : CaseCond;
public sealed record ForStmt(string Var, Expr From, Expr To, Expr? Step, List<Stmt> Body) : Stmt;
public sealed record DoStmt(Expr? PreCond, bool PreUntil, Expr? PostCond, bool PostUntil, List<Stmt> Body) : Stmt;
public sealed record WhileStmt(Expr Cond, List<Stmt> Body) : Stmt;
public sealed record ExitStmt(string What) : Stmt; // For/Do/Sub/Function
public sealed record ReDimStmt(string Name, List<(Expr? Lower, Expr Upper)> Bounds, bool Preserve) : Stmt;
public sealed record ConstStmt(List<ConstDecl> Decls) : Stmt;
public sealed record DebugPrintStmt(List<Expr> Args) : Stmt;
public sealed record EndStmt : Stmt;

// ---- expressions ------------------------------------------------------
public abstract record Expr;
public sealed record LiteralExpr(object? Value, VbType Type, string Raw) : Expr;
public sealed record NameExpr(string Name) : Expr;
public sealed record MemberExpr(Expr Target, string Name) : Expr;
public sealed record CallExpr(Expr Target, List<CallArg> Args) : Expr;
public sealed record CallArg(Expr? Value, bool ForceByVal);
public sealed record BinaryExpr(string Op, Expr Left, Expr Right) : Expr;
public sealed record UnaryExpr(string Op, Expr Operand) : Expr;

public sealed class CompileException(string message) : Exception(message);
