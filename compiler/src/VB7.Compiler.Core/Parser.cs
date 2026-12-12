using System.Globalization;
using Antlr4.Runtime;
using Antlr4.Runtime.Tree;

namespace VB7.Compiler;

/// <summary>
/// VB6 source -> AST, using the existing ANTLR grammar/parser from the
/// interpreter fork (linked, not copied; the fork stays untouched).
/// Only the roadmap phase-1 subset is accepted; anything else raises
/// CompileException naming the unsupported construct.
/// </summary>
public static class VbParser
{
    public static ModuleAst ParseModule(string source, string moduleName)
    {
        var lexer = new VB6Lexer(new AntlrInputStream(new StringReader(source)));
        var parser = new VB6Parser(new CommonTokenStream(lexer));
        var errors = new List<string>();
        lexer.RemoveErrorListeners();
        parser.RemoveErrorListeners();
        var listener = new ErrorCollector(errors);
        lexer.AddErrorListener(listener);
        parser.AddErrorListener(listener);
        var tree = parser.startRule();
        if (errors.Count > 0)
            throw new CompileException("VB6 parse errors:\n" + string.Join("\n", errors));
        return new Builder(moduleName).Build(tree);
    }

    private sealed class ErrorCollector(List<string> errors)
        : BaseErrorListener, IAntlrErrorListener<int>
    {
        void IAntlrErrorListener<int>.SyntaxError(TextWriter output, IRecognizer recognizer, int offendingSymbol,
            int line, int charPositionInLine, string msg, RecognitionException e)
            => errors.Add($"line {line}:{charPositionInLine} {msg}");

        public override void SyntaxError(TextWriter output, IRecognizer recognizer, IToken offendingSymbol,
            int line, int charPositionInLine, string msg, RecognitionException e)
            => errors.Add($"line {line}:{charPositionInLine} {msg}");
    }

    // ---- tree helpers --------------------------------------------------
    private static string Rule(IParseTree node) =>
        node.GetType().Name.Replace("Context", "");

    private static IEnumerable<IParseTree> Kids(IParseTree node)
    {
        for (var i = 0; i < node.ChildCount; i++)
            yield return node.GetChild(i);
    }

    private static IEnumerable<ParserRuleContext> RuleKids(IParseTree node) =>
        Kids(node).OfType<ParserRuleContext>();

    private static IEnumerable<ParserRuleContext> Descendants(IParseTree node)
    {
        foreach (var kid in RuleKids(node))
        {
            yield return kid;
            foreach (var d in Descendants(kid)) yield return d;
        }
    }

    private static bool HasToken(IParseTree node, string text) =>
        Kids(node).OfType<ITerminalNode>()
            .Any(t => string.Equals(t.GetText(), text, StringComparison.OrdinalIgnoreCase));

    private static string Ident(ParserRuleContext node) =>
        node.GetText().Trim('[', ']');

    private sealed class Builder(string moduleName)
    {
        private readonly List<FieldDecl> _fields = new();
        private readonly List<ConstDecl> _consts = new();
        private readonly List<EnumDecl> _enums = new();
        private readonly List<TypeDecl> _types = new();
        private readonly List<ProcDecl> _procs = new();

        public ModuleAst Build(ParserRuleContext tree)
        {
            foreach (var el in Descendants(tree).Where(n => Rule(n) == "ModuleBodyElement"))
            {
                var child = RuleKids(el).FirstOrDefault();
                if (child is null) continue;
                switch (Rule(child))
                {
                    case "SubStmt": _procs.Add(ParseProc(child, isFunction: false)); break;
                    case "FunctionStmt": _procs.Add(ParseProc(child, isFunction: true)); break;
                    case "EnumerationStmt": _enums.Add(ParseEnum(child)); break;
                    case "TypeStmt": _types.Add(ParseType(child)); break;
                    case "ModuleBlock": ParseModuleBlock(child); break;
                    case "ModuleOption": break; // Option Explicit/Base/Compare: accepted, defaults used
                    default:
                        throw new CompileException(
                            $"Unsupported module element '{Rule(child)}' in phase 1: {child.GetText()[..Math.Min(60, child.GetText().Length)]}");
                }
            }
            return new ModuleAst(moduleName, _fields, _consts, _enums, _types, _procs);
        }

        private void ParseModuleBlock(ParserRuleContext block)
        {
            foreach (var stmt in ParseBlock(block))
            {
                switch (stmt)
                {
                    case DimStmt dim: _fields.AddRange(dim.Decls); break;
                    case ConstStmt c: _consts.AddRange(c.Decls); break;
                    default:
                        throw new CompileException(
                            $"Only Dim/Const are allowed at module level in phase 1, got {stmt.GetType().Name}");
                }
            }
        }

        private EnumDecl ParseEnum(ParserRuleContext node)
        {
            var name = Ident(RuleKids(node).First(n => Rule(n) == "AmbiguousIdentifier"));
            var members = new List<(string, Expr?)>();
            foreach (var m in RuleKids(node).Where(n => Rule(n) == "EnumerationStmt_Constant"))
            {
                var mName = Ident(RuleKids(m).First(n => Rule(n) == "AmbiguousIdentifier"));
                var val = RuleKids(m).FirstOrDefault(n => Rule(n).StartsWith("Vs"));
                members.Add((mName, val is null ? null : ParseExpr(val)));
            }
            return new EnumDecl(name, members);
        }

        private TypeDecl ParseType(ParserRuleContext node)
        {
            var name = Ident(RuleKids(node).First(n => Rule(n) == "AmbiguousIdentifier"));
            var fields = new List<(string, VbType, List<(Expr?, Expr)>?)>();
            foreach (var el in RuleKids(node).Where(n => Rule(n) == "TypeStmt_Element"))
            {
                var fName = Ident(RuleKids(el).First(n => Rule(n) == "AmbiguousIdentifier"));
                var bounds = ParseBounds(el);
                fields.Add((fName, ParseAsType(el) ?? VbType.Variant, bounds));
            }
            return new TypeDecl(name, fields);
        }

        private ProcDecl ParseProc(ParserRuleContext node, bool isFunction)
        {
            var name = Ident(RuleKids(node).First(n => Rule(n) == "AmbiguousIdentifier"));
            var isPublic = !HasToken(node, "Private");
            var returnType = isFunction ? ParseAsType(node) ?? VbType.Variant : VbType.Void;
            var parms = new List<ParamDecl>();
            var argList = RuleKids(node).FirstOrDefault(n => Rule(n) == "ArgList");
            if (argList is not null)
                foreach (var arg in RuleKids(argList).Where(n => Rule(n) == "Arg"))
                    parms.Add(ParseParam(arg));
            var block = RuleKids(node).FirstOrDefault(n => Rule(n) == "Block");
            var body = block is null ? new List<Stmt>() : ParseBlock(block);
            return new ProcDecl(name, isFunction, returnType, parms, body, isPublic);
        }

        private ParamDecl ParseParam(ParserRuleContext arg)
        {
            var name = Ident(RuleKids(arg).First(n => Rule(n) == "AmbiguousIdentifier"));
            var optional = HasToken(arg, "Optional");
            var paramArray = HasToken(arg, "ParamArray");
            // VB6 default is ByRef; ParamArray is always ByVal-ish.
            var byRef = !paramArray && !HasToken(arg, "ByVal");
            var isArray = HasToken(arg, "(");
            var type = ParseAsType(arg) ?? VbType.Variant;
            Expr? def = null;
            var defNode = RuleKids(arg).FirstOrDefault(n => Rule(n) == "ArgDefaultValue");
            if (defNode is not null)
                def = ParseExpr(RuleKids(defNode).First(n => Rule(n).StartsWith("Vs")));
            return new ParamDecl(name, type, byRef, optional, def, paramArray, isArray);
        }

        // ---- types -----------------------------------------------------
        private VbType? ParseAsType(ParserRuleContext node)
        {
            var clause = RuleKids(node).FirstOrDefault(n => Rule(n) == "AsTypeClause");
            if (clause is null) return null;
            if (HasToken(clause, "New"))
                throw new CompileException("'As New' is not supported in phase 1 (classes come later)");
            var typeNode = RuleKids(clause).FirstOrDefault(n => Rule(n) == "Type");
            var text = (typeNode?.GetText() ?? clause.GetText()).Trim();
            var isArray = text.EndsWith("()");
            if (isArray) text = text[..^2];
            return MapType(text) with { IsArray = isArray };
        }

        private VbType MapType(string text) => text.ToLowerInvariant() switch
        {
            "boolean" => VbType.Boolean,
            "byte" => VbType.Byte,
            "integer" => VbType.Integer,
            "long" => VbType.Long,
            "single" => VbType.Single,
            "double" => VbType.Double,
            "string" => VbType.String,
            "date" => VbType.Date,
            "currency" => new VbType(VbTypeKind.Currency),
            "variant" => VbType.Variant,
            "object" => new VbType(VbTypeKind.Object),
            _ => _enums.Any(e => string.Equals(e.Name, text, StringComparison.OrdinalIgnoreCase))
                    ? new VbType(VbTypeKind.EnumType, text)
                 : _types.Any(t => string.Equals(t.Name, text, StringComparison.OrdinalIgnoreCase))
                    ? new VbType(VbTypeKind.UserType, text)
                    : new VbType(VbTypeKind.UserType, text), // resolved later; error if unknown
        };

        private List<(Expr? Lower, Expr Upper)>? ParseBounds(ParserRuleContext node)
        {
            var subs = Descendants(node).FirstOrDefault(n => Rule(n) == "Subscripts");
            if (subs is null) return null;
            var bounds = new List<(Expr?, Expr)>();
            foreach (var sub in RuleKids(subs).Where(n => Rule(n) == "Subscript"))
            {
                var exprs = RuleKids(sub).Where(n => Rule(n).StartsWith("Vs")).ToList();
                if (exprs.Count == 2) bounds.Add((ParseExpr(exprs[0]), ParseExpr(exprs[1])));
                else if (exprs.Count == 1) bounds.Add((null, ParseExpr(exprs[0])));
                else throw new CompileException($"Bad array subscript: {sub.GetText()}");
            }
            return bounds;
        }

        private FieldDecl ParseVariableSub(ParserRuleContext sub, bool isPublic)
        {
            var name = Ident(RuleKids(sub).First(n => Rule(n) == "AmbiguousIdentifier"));
            var bounds = ParseBounds(sub);
            var type = ParseAsType(sub) ?? VbType.Variant;
            if (HasToken(sub, "(") && bounds is null)
                bounds = new List<(Expr?, Expr)>(); // Dim a() dynamic
            return new FieldDecl(name, type, bounds, isPublic);
        }

        // ---- statements --------------------------------------------------
        private List<Stmt> ParseBlock(ParserRuleContext block)
        {
            var stmts = new List<Stmt>();
            foreach (var bs in Descendants(block).Where(n => Rule(n) == "BlockStmt"))
            {
                // Only direct BlockStmt children of this block level:
                // nested blocks are handled by their own statement parsers.
                if (!IsDirectBlockStmt(block, bs)) continue;
                var child = RuleKids(bs).FirstOrDefault();
                if (child is not null) stmts.Add(ParseStmt(child));
            }
            return stmts;
        }

        private static bool IsDirectBlockStmt(ParserRuleContext block, ParserRuleContext bs)
        {
            // Walk: block -> blockStmt, or moduleBlock -> block -> blockStmt.
            // A BlockStmt nested inside If/For/etc. has a Block between.
            var parent = bs.Parent;
            return parent == block || (parent is not null && Rule(parent) == "Block" && parent.Parent == block)
                   || Rule(block) == "ModuleBlock";
        }

        private List<Stmt> ParseInnerBlock(ParserRuleContext node)
        {
            var block = RuleKids(node).FirstOrDefault(n => Rule(n) == "Block");
            return block is null ? new List<Stmt>() : ParseBlock(block);
        }

        private Stmt ParseStmt(ParserRuleContext node)
        {
            switch (Rule(node))
            {
                case "VariableStmt":
                {
                    if (HasToken(node, "WithEvents"))
                        throw new CompileException("WithEvents is not supported in phase 1");
                    var isPublic = HasToken(node, "Public") || HasToken(node, "Global");
                    var decls = Descendants(node)
                        .Where(n => Rule(n) == "VariableSubStmt")
                        .Select(s => ParseVariableSub(s, isPublic)).ToList();
                    return new DimStmt(decls);
                }
                case "ConstStmt":
                {
                    var isPublic = HasToken(node, "Public") || HasToken(node, "Global");
                    var decls = RuleKids(node).Where(n => Rule(n) == "ConstSubStmt").Select(c =>
                    {
                        var cName = Ident(RuleKids(c).First(n => Rule(n) == "AmbiguousIdentifier"));
                        var val = ParseExpr(RuleKids(c).First(n => Rule(n).StartsWith("Vs")));
                        return new ConstDecl(cName, ParseAsType(c), val, isPublic);
                    }).ToList();
                    return new ConstStmt(decls);
                }
                case "LetStmt":
                {
                    var target = ParseExpr(RuleKids(node).First(n => Rule(n) == "ImplicitCallStmt_InStmt"));
                    var value = ParseExpr(RuleKids(node).First(n => Rule(n).StartsWith("Vs")));
                    if (HasToken(node, "+=")) value = new BinaryExpr("+", target, value);
                    if (HasToken(node, "-=")) value = new BinaryExpr("-", target, value);
                    return new AssignStmt(target, value);
                }
                case "BlockIfThenElse":
                case "InlineIfThenElse":
                    return ParseIf(node);
                case "SelectCaseStmt":
                    return ParseSelect(node);
                case "ForNextStmt":
                {
                    var varNode = RuleKids(node).First(n => Rule(n) == "ICS_S_VariableOrProcedureCall");
                    var varName = Ident(RuleKids(varNode).First(n => Rule(n) == "AmbiguousIdentifier"));
                    var exprs = RuleKids(node).Where(n => Rule(n).StartsWith("Vs")).ToList();
                    return new ForStmt(varName, ParseExpr(exprs[0]), ParseExpr(exprs[1]),
                        exprs.Count > 2 ? ParseExpr(exprs[2]) : null, ParseInnerBlock(node));
                }
                case "DoBlockLoop":
                case "DoWhileBlockLoop":
                case "DoBlockWhileLoop":
                {
                    var cond = RuleKids(node).FirstOrDefault(n => Rule(n).StartsWith("Vs"));
                    var until = HasToken(node, "Until");
                    var isPre = Rule(node) == "DoWhileBlockLoop" ||
                                Kids(node).TakeWhile(k => Rule(k) != "Block")
                                    .Any(k => k.GetText().Equals("While", StringComparison.OrdinalIgnoreCase)
                                           || k.GetText().Equals("Until", StringComparison.OrdinalIgnoreCase));
                    return new DoStmt(
                        isPre && cond is not null ? ParseExpr(cond) : null, until,
                        !isPre && cond is not null ? ParseExpr(cond) : null, until,
                        ParseInnerBlock(node));
                }
                case "WhileWendStmt":
                {
                    var cond = RuleKids(node).First(n => Rule(n).StartsWith("Vs"));
                    return new WhileStmt(ParseExpr(cond), ParseInnerBlock(node));
                }
                case "ExitStmt":
                {
                    var text = node.GetText();
                    var what = text.Contains("For") ? "For"
                        : text.Contains("Do") ? "Do"
                        : text.Contains("Function") ? "Function"
                        : text.Contains("Sub") ? "Sub"
                        : throw new CompileException($"Unsupported Exit: {text}");
                    return new ExitStmt(what);
                }
                case "RedimStmt":
                {
                    var sub = RuleKids(node).First(n => Rule(n) == "RedimSubStmt");
                    var target = ParseExpr(RuleKids(sub).First(n => Rule(n) == "ImplicitCallStmt_InStmt"));
                    if (target is not NameExpr nameExpr)
                        throw new CompileException("ReDim target must be an array variable in phase 1");
                    var bounds = ParseBounds(sub) ?? throw new CompileException("ReDim needs bounds");
                    return new ReDimStmt(nameExpr.Name, bounds, HasToken(node, "Preserve"));
                }
                case "ExplicitCallStmt":
                {
                    var inner = RuleKids(node).First();
                    var name = Ident(RuleKids(inner).First(n => Rule(n) == "AmbiguousIdentifier"));
                    var args = ParseArgs(inner);
                    return new CallStmt(new CallExpr(new NameExpr(name), args));
                }
                case "ImplicitCallStmt_InBlock":
                    return ParseImplicitCall(node);
                case "EndStmt":
                    return new EndStmt();
                case "AttributeStmt":
                    return new DimStmt(new List<FieldDecl>()); // no-op
                default:
                    throw new CompileException(
                        $"Unsupported statement '{Rule(node)}' in phase 1: {node.GetText()[..Math.Min(60, node.GetText().Length)]}");
            }
        }

        private Stmt ParseImplicitCall(ParserRuleContext node)
        {
            var inner = RuleKids(node).First();
            if (Rule(inner) == "ICS_B_MemberProcedureCall")
            {
                // Debug.Print ... is the phase-1 member call.
                var text = inner.GetText();
                if (text.StartsWith("Debug.Print", StringComparison.OrdinalIgnoreCase) ||
                    text.StartsWith("Debug .Print", StringComparison.OrdinalIgnoreCase))
                {
                    var args = ParseArgs(inner);
                    return new DebugPrintStmt(args.Select(a => a.Value!).ToList());
                }
                throw new CompileException($"Unsupported member call in phase 1: {text[..Math.Min(60, text.Length)]}");
            }
            var name = Ident(RuleKids(inner).First(n => Rule(n) == "CertainIdentifier"));
            return new CallStmt(new CallExpr(new NameExpr(name), ParseArgs(inner)));
        }

        private Stmt ParseIf(ParserRuleContext node)
        {
            var branches = new List<(Expr, List<Stmt>)>();
            List<Stmt>? elseBody = null;
            if (Rule(node) == "InlineIfThenElse" || RuleKids(node).Any(n => Rule(n) == "BlockStmt"))
            {
                var cond = ParseExpr(RuleKids(node).First(n => Rule(n) == "IfConditionStmt")
                    .Pipe(c => RuleKids(c).First(n => Rule(n).StartsWith("Vs"))));
                var stmts = RuleKids(node).Where(n => Rule(n) == "BlockStmt").ToList();
                branches.Add((cond, new List<Stmt> { ParseStmt(RuleKids(stmts[0]).First()) }));
                if (stmts.Count > 1)
                    elseBody = new List<Stmt> { ParseStmt(RuleKids(stmts[1]).First()) };
                return new IfStmt(branches, elseBody);
            }
            foreach (var part in RuleKids(node))
            {
                switch (Rule(part))
                {
                    case "IfBlockStmt":
                    case "IfElseIfBlockStmt":
                    {
                        var condNode = RuleKids(part).First(n => Rule(n) == "IfConditionStmt");
                        var cond = ParseExpr(RuleKids(condNode).First(n => Rule(n).StartsWith("Vs")));
                        branches.Add((cond, ParseInnerBlock(part)));
                        break;
                    }
                    case "IfElseBlockStmt":
                        elseBody = ParseInnerBlock(part);
                        break;
                }
            }
            return new IfStmt(branches, elseBody);
        }

        private Stmt ParseSelect(ParserRuleContext node)
        {
            var value = ParseExpr(RuleKids(node).First(n => Rule(n).StartsWith("Vs")));
            var cases = new List<CaseClause>();
            foreach (var sc in RuleKids(node).Where(n => Rule(n) == "SC_Case"))
            {
                var condNode = RuleKids(sc).First(n => Rule(n).StartsWith("CaseCond"));
                List<CaseCond>? conds = null;
                if (Rule(condNode) != "CaseCondElse")
                {
                    conds = new List<CaseCond>();
                    foreach (var ce in RuleKids(condNode))
                    {
                        var exprs = RuleKids(ce).Where(n => Rule(n).StartsWith("Vs")).ToList();
                        conds.Add(Rule(ce) switch
                        {
                            "CaseCondExprValue" => new CaseValue(ParseExpr(exprs[0])),
                            "CaseCondExprTo" => new CaseRange(ParseExpr(exprs[0]), ParseExpr(exprs[1])),
                            "CaseCondExprIs" => new CaseIs(
                                RuleKids(ce).First(n => Rule(n) == "ComparisonOperator").GetText(),
                                ParseExpr(exprs[0])),
                            _ => throw new CompileException($"Unsupported Case condition {Rule(ce)}"),
                        });
                    }
                }
                cases.Add(new CaseClause(conds, ParseInnerBlock(sc)));
            }
            return new SelectStmt(value, cases);
        }

        private List<CallArg> ParseArgs(ParserRuleContext node)
        {
            var argsCall = Descendants(node).FirstOrDefault(n => Rule(n) == "ArgsCall");
            if (argsCall is null) return new List<CallArg>();
            var args = new List<CallArg>();
            foreach (var arg in RuleKids(argsCall).Where(n => Rule(n) == "ArgCall"))
            {
                var expr = RuleKids(arg).FirstOrDefault(n => Rule(n).StartsWith("Vs"));
                args.Add(new CallArg(expr is null ? null : ParseExpr(expr), HasToken(arg, "ByVal")));
            }
            // Trailing omitted args produce empty slots in the grammar;
            // ArgCall count already reflects written arguments.
            return args;
        }

        // ---- expressions -------------------------------------------------
        private Expr ParseExpr(ParserRuleContext node)
        {
            switch (Rule(node))
            {
                case "VsLiteral":
                    return ParseLiteral(RuleKids(node).First());
                case "VsStruct":
                {
                    var inner = RuleKids(node).Where(n => Rule(n).StartsWith("Vs")).ToList();
                    if (inner.Count != 1)
                        throw new CompileException("Parenthesized list is not supported in phase 1");
                    return ParseExpr(inner[0]);
                }
                case "VsNegation":
                    return new UnaryExpr("-", ParseExpr(RuleKids(node).First(n => Rule(n).StartsWith("Vs"))));
                case "VsPlus":
                    return ParseExpr(RuleKids(node).First(n => Rule(n).StartsWith("Vs")));
                case "VsNot":
                    return new UnaryExpr("Not", ParseExpr(RuleKids(node).First(n => Rule(n).StartsWith("Vs"))));
                case "VsICS":
                    return ParseExpr(RuleKids(node).First());
                case "VsMid":
                {
                    var mid = RuleKids(node).First();
                    return new CallExpr(new NameExpr("Mid"), ParseArgs(mid));
                }
                case "ImplicitCallStmt_InStmt":
                    return ParseExpr(RuleKids(node).First());
                case "ICS_S_VariableOrProcedureCall":
                {
                    var name = Ident(RuleKids(node).First(n => Rule(n) == "AmbiguousIdentifier"));
                    return new NameExpr(name);
                }
                case "ICS_S_ProcedureOrArrayCall":
                {
                    var idNode = RuleKids(node).FirstOrDefault(n =>
                        Rule(n) is "AmbiguousIdentifier" or "BaseType");
                    var name = idNode is null
                        ? throw new CompileException($"Unsupported call form: {node.GetText()}")
                        : Ident(idNode);
                    return new CallExpr(new NameExpr(name), ParseArgs(node));
                }
                case "ICS_S_MembersCall":
                {
                    Expr? target = null;
                    foreach (var part in RuleKids(node))
                    {
                        if (Rule(part) == "ICS_S_MemberCall")
                        {
                            var inner = RuleKids(part).First();
                            var member = ParseExpr(inner);
                            target = member switch
                            {
                                NameExpr n => new MemberExpr(target!, n.Name),
                                CallExpr c when c.Target is NameExpr cn =>
                                    new CallExpr(new MemberExpr(target!, cn.Name), c.Args),
                                _ => throw new CompileException($"Unsupported member: {part.GetText()}"),
                            };
                        }
                        else
                        {
                            target = ParseExpr(part);
                        }
                    }
                    return target ?? throw new CompileException($"Bad member call: {node.GetText()}");
                }
                default:
                {
                    // Binary operators: VsPow, VsDiv, ... VsImp
                    var op = Rule(node) switch
                    {
                        "VsPow" => "^", "VsDiv" => HasToken(node, "\\") ? "\\" : "/", "VsMult" => "*",
                        "VsMod" => "Mod", "VsAdd" => "+", "VsMinus" => "-",
                        "VsAmp" => "&", "VsEq" => "=", "VsNeq" => "<>",
                        "VsLt" => "<", "VsGt" => ">", "VsLeq" => "<=",
                        "VsGeq" => ">=", "VsAnd" => "And", "VsOr" => "Or",
                        "VsXor" => "Xor", "VsEqv" => "Eqv", "VsImp" => "Imp",
                        "VsLike" => "Like", "VsIs" => "Is",
                        _ => throw new CompileException(
                            $"Unsupported expression '{Rule(node)}' in phase 1: {node.GetText()[..Math.Min(60, node.GetText().Length)]}"),
                    };
                    var operands = RuleKids(node).Where(n => Rule(n).StartsWith("Vs")).ToList();
                    if (operands.Count != 2)
                        throw new CompileException($"Bad binary expression: {node.GetText()}");
                    return new BinaryExpr(op, ParseExpr(operands[0]), ParseExpr(operands[1]));
                }
            }
        }

        private Expr ParseLiteral(ParserRuleContext node)
        {
            var text = node.GetText();
            switch (Rule(node))
            {
                case "Literal":
                    return ParseLiteralToken(text);
                default:
                    return ParseLiteralToken(text);
            }
        }

        private static Expr ParseLiteralToken(string text)
        {
            if (text.StartsWith('"'))
                return new LiteralExpr(text[1..^1].Replace("\"\"", "\""), VbType.String, text);
            if (text.Equals("True", StringComparison.OrdinalIgnoreCase))
                return new LiteralExpr(true, VbType.Boolean, text);
            if (text.Equals("False", StringComparison.OrdinalIgnoreCase))
                return new LiteralExpr(false, VbType.Boolean, text);
            if (text.Equals("Nothing", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("Null", StringComparison.OrdinalIgnoreCase))
                return new LiteralExpr(null, VbType.Variant, text);
            if (text.StartsWith('#') && text.EndsWith('#'))
            {
                var dt = DateTime.Parse(text[1..^1], CultureInfo.InvariantCulture);
                return new LiteralExpr(dt, VbType.Date, text);
            }
            if (text.StartsWith("&H", StringComparison.OrdinalIgnoreCase))
                return new LiteralExpr(Convert.ToInt32(text[2..], 16), VbType.Long, text);
            if (text.StartsWith("&O", StringComparison.OrdinalIgnoreCase))
                return new LiteralExpr(Convert.ToInt32(text[2..], 8), VbType.Long, text);
            var cleaned = text.TrimEnd('%', '&', '!', '#', '@');
            if (cleaned.Contains('.') || cleaned.Contains('E') || cleaned.Contains('e'))
                return new LiteralExpr(double.Parse(cleaned, CultureInfo.InvariantCulture), VbType.Double, text);
            if (long.TryParse(cleaned, out var l))
                return new LiteralExpr(l, l is >= short.MinValue and <= short.MaxValue ? VbType.Integer : VbType.Long, text);
            throw new CompileException($"Unsupported literal: {text}");
        }
    }
}

internal static class PipeExt
{
    public static TOut Pipe<TIn, TOut>(this TIn value, Func<TIn, TOut> f) => f(value);
}
