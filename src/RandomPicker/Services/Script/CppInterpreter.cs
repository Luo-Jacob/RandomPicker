using System.Globalization;

namespace RandomPicker.Services.Script;

/* ------------------------------- AST ---------------------------------- */

internal abstract record Stmt;
internal sealed record BlockStmt(List<Stmt> Statements) : Stmt;
internal sealed record VarDeclarator(string Name, List<Expr>? Dimensions, Expr? Initializer);
internal sealed record DeclStmt(string Type, List<VarDeclarator> Variables) : Stmt;
internal sealed record ExprStmt(Expr Expression) : Stmt;
internal sealed record IfStmt(Expr Condition, Stmt Then, Stmt? Else) : Stmt;
internal sealed record ForStmt(Stmt? Init, Expr? Condition, Stmt? Step, Stmt Body) : Stmt;
internal sealed record WhileStmt(Expr Condition, Stmt Body) : Stmt;
internal sealed record DoWhileStmt(Stmt Body, Expr Condition) : Stmt;
internal sealed record BreakStmt : Stmt;
internal sealed record ContinueStmt : Stmt;
internal sealed record ReturnStmt(Expr? Value) : Stmt;
internal sealed record FuncDeclStmt(string Name, List<string> Parameters, BlockStmt Body) : Stmt;
internal sealed record CoutStmt(List<Expr> Parts) : Stmt;

internal abstract record Expr;
internal sealed record LiteralExpr(Value Value) : Expr;
internal sealed record VarExpr(string Name) : Expr;
internal sealed record BinaryExpr(string Operator, Expr Left, Expr Right) : Expr;
internal sealed record UnaryExpr(string Operator, Expr Operand) : Expr;
internal sealed record PostfixExpr(string Operator, Expr Operand) : Expr;
internal sealed record AssignExpr(string Operator, Expr Target, Expr Value) : Expr;
internal sealed record TernaryExpr(Expr Condition, Expr WhenTrue, Expr WhenFalse) : Expr;
internal sealed record CallExpr(Expr Target, List<Expr> Arguments) : Expr;
internal sealed record MemberCallExpr(Expr Target, string Member, List<Expr> Arguments) : Expr;
internal sealed record MemberExpr(Expr Target, string Member) : Expr;
internal sealed record IndexExpr(Expr Target, Expr Index) : Expr;
internal sealed record InitListExpr(List<Expr> Items) : Expr;

/* ------------------------------ Parser -------------------------------- */

internal sealed class Parser
{
    private static readonly HashSet<string> TypeWords = new(StringComparer.Ordinal)
    {
        "int", "long", "short", "char", "bool", "double", "float", "string",
        "void", "unsigned", "signed", "const", "auto"
    };

    private static readonly HashSet<string> AssignOps = new(StringComparer.Ordinal)
    {
        "=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>="
    };

    private readonly List<Token> _tokens;
    private int _pos;

    public Parser(List<Token> tokens) => _tokens = tokens;

    private Token Current => _tokens[_pos];
    private Token Peek(int offset = 1) => _tokens[Math.Min(_pos + offset, _tokens.Count - 1)];
    private Token Previous => _tokens[Math.Max(_pos - 1, 0)];
    private bool IsSymbol(string text) => Current.Kind == TokenKind.Symbol && Current.Text == text;
    private bool IsWord(string text) => Current.Kind == TokenKind.Identifier && Current.Text == text;
    private bool Match(string text) { if (!IsSymbol(text)) return false; _pos++; return true; }
    private bool MatchWord(string word) { if (!IsWord(word)) return false; _pos++; return true; }
    private bool IsTypeStart() => Current.Kind == TokenKind.Identifier && TypeWords.Contains(Current.Text);

    private Token ExpectSymbol(string text)
    {
        if (!IsSymbol(text)) throw Error($"期望符号 '{text}'");
        return _tokens[_pos++];
    }

    private Token ExpectIdentifier()
    {
        if (Current.Kind != TokenKind.Identifier) throw Error("期望标识符");
        return _tokens[_pos++];
    }

    private ScriptSyntaxException Error(string message) =>
        new($"第 {Current.Line} 行：{message}，实际遇到 '{Current.Text}'");

    private void SkipTypeWords()
    {
        while (IsTypeStart()) _pos++;
    }

    private void SkipToSemicolon()
    {
        while (Current.Kind != TokenKind.End && !Match(";")) _pos++;
    }

    public List<Stmt> ParseProgram()
    {
        var result = new List<Stmt>();
        while (Current.Kind != TokenKind.End)
        {
            if (Match(";")) continue;
            if (TryParseFunction(out var function))
            {
                if (function is not null) result.Add(function);
                continue;
            }
            result.Add(ParseStatement());
        }
        return result;
    }

    /// <summary>识别 "类型 函数名(参数) { ... }"，并跳过前置声明。</summary>
    private bool TryParseFunction(out Stmt? declaration)
    {
        declaration = null;
        int saved = _pos;
        if (!IsTypeStart()) return false;
        SkipTypeWords();
        if (Current.Kind != TokenKind.Identifier || !IsSymbolAt(_pos + 1, "("))
        {
            _pos = saved;
            return false;
        }

        // 先扫描到 ')'，确认这是一条函数声明而不是变量初始化
        int depth = 0;
        while (Current.Kind != TokenKind.End)
        {
            if (IsSymbol("(")) depth++;
            else if (IsSymbol(")"))
            {
                depth--;
                if (depth == 0) { _pos++; break; }
            }
            _pos++;
        }
        if (Current.Kind == TokenKind.End) { _pos = saved; return false; }
        if (IsSymbol(";")) { _pos++; return true; }

        _pos = saved;
        SkipTypeWords();
        string name = ExpectIdentifier().Text;
        ExpectSymbol("(");
        var parameters = new List<string>();
        if (!IsSymbol(")"))
        {
            do
            {
                SkipTypeWords();
                string parameter = ExpectIdentifier().Text;
                while (Match("[")) { ExpectSymbol("]"); }
                parameters.Add(parameter);
                if (!Match(",")) break;
            } while (true);
        }
        ExpectSymbol(")");
        declaration = new FuncDeclStmt(name, parameters, ParseBlock());
        return true;
    }

    private bool IsSymbolAt(int index, string text)
    {
        var t = _tokens[Math.Min(index, _tokens.Count - 1)];
        return t.Kind == TokenKind.Symbol && t.Text == text;
    }

    private BlockStmt ParseBlock()
    {
        ExpectSymbol("{");
        var statements = new List<Stmt>();
        while (!IsSymbol("}") && Current.Kind != TokenKind.End)
            statements.Add(ParseStatement());
        ExpectSymbol("}");
        return new BlockStmt(statements);
    }

    private Stmt ParseStatement()
    {
        if (IsSymbol("{")) return ParseBlock();
        if (Match(";")) return new BlockStmt([]);

        if (MatchWord("if"))
        {
            ExpectSymbol("(");
            var condition = ParseExpression();
            ExpectSymbol(")");
            var then = ParseStatement();
            var otherwise = MatchWord("else") ? ParseStatement() : null;
            return new IfStmt(condition, then, otherwise);
        }
        if (MatchWord("for"))
        {
            ExpectSymbol("(");
            Stmt? init = null;
            if (!IsSymbol(";"))
                init = IsTypeStart() ? ParseDeclaration() : new ExprStmt(ParseExpressionAndSemicolon());
            else _pos++;

            Expr? condition = IsSymbol(";") ? null : ParseExpression();
            ExpectSymbol(";");
            Stmt? step = IsSymbol(")") ? null : new ExprStmt(ParseExpression());
            ExpectSymbol(")");
            return new ForStmt(init, condition, step, ParseStatement());
        }
        if (MatchWord("while"))
        {
            ExpectSymbol("(");
            var condition = ParseExpression();
            ExpectSymbol(")");
            return new WhileStmt(condition, ParseStatement());
        }
        if (MatchWord("do"))
        {
            var body = ParseStatement();
            ExpectWord("while");
            ExpectSymbol("(");
            var condition = ParseExpression();
            ExpectSymbol(")");
            ExpectSymbol(";");
            return new DoWhileStmt(body, condition);
        }
        if (MatchWord("break")) { ExpectSymbol(";"); return new BreakStmt(); }
        if (MatchWord("continue")) { ExpectSymbol(";"); return new ContinueStmt(); }
        if (MatchWord("return"))
        {
            Expr? value = IsSymbol(";") ? null : ParseExpression();
            ExpectSymbol(";");
            return new ReturnStmt(value);
        }
        if (IsWord("using") || IsWord("typedef") || IsWord("namespace"))
        {
            SkipToSemicolon();
            return new BlockStmt([]);
        }
        if (IsWord("cout"))
        {
            _pos++;
            var parts = new List<Expr>();
            while (Match("<<")) parts.Add(ParseAdditive());
            ExpectSymbol(";");
            return new CoutStmt(parts);
        }
        if (IsWord("printf"))
        {
            _pos++;
            ExpectSymbol("(");
            var parts = new List<Expr>();
            if (!IsSymbol(")"))
            {
                do { parts.Add(ParseAssignment()); } while (Match(","));
            }
            ExpectSymbol(")");
            ExpectSymbol(";");
            return new CoutStmt(parts);
        }
        if (IsTypeStart() && Peek().Kind == TokenKind.Identifier)
            return ParseDeclaration();

        var expression = ParseExpression();
        ExpectSymbol(";");
        return new ExprStmt(expression);
    }

    private Expr ParseExpressionAndSemicolon()
    {
        var expression = ParseExpression();
        ExpectSymbol(";");
        return expression;
    }

    private void ExpectWord(string word)
    {
        if (!MatchWord(word)) throw Error($"期望 '{word}'");
    }

    private DeclStmt ParseDeclaration()
    {
        SkipTypeWords();
        string type = Previous.Text;
        var variables = new List<VarDeclarator>();
        do
        {
            string name = ExpectIdentifier().Text;
            List<Expr>? dimensions = null;
            while (Match("["))
            {
                dimensions ??= [];
                if (!IsSymbol("]")) dimensions.Add(ParseExpression());
                ExpectSymbol("]");
            }
            Expr? initializer = Match("=") ? ParseAssignment() : null;
            variables.Add(new VarDeclarator(name, dimensions, initializer));
        } while (Match(","));
        ExpectSymbol(";");
        return new DeclStmt(type, variables);
    }

    private Expr ParseExpression() => ParseAssignment();

    private Expr ParseAssignment()
    {
        var left = ParseTernary();
        if (Current.Kind == TokenKind.Symbol && AssignOps.Contains(Current.Text))
        {
            string op = Current.Text;
            _pos++;
            return new AssignExpr(op, left, ParseAssignment());
        }
        return left;
    }

    private Expr ParseTernary()
    {
        var condition = ParseLogicalOr();
        if (!Match("?")) return condition;
        var whenTrue = ParseAssignment();
        ExpectSymbol(":");
        var whenFalse = ParseAssignment();
        return new TernaryExpr(condition, whenTrue, whenFalse);
    }

    private Expr ParseLogicalOr() => ParseBinary(ParseLogicalAnd, "||");
    private Expr ParseLogicalAnd() => ParseBinary(ParseBitwiseOr, "&&");
    private Expr ParseBitwiseOr() => ParseBinary(ParseBitwiseXor, "|");
    private Expr ParseBitwiseXor() => ParseBinary(ParseBitwiseAnd, "^");
    private Expr ParseBitwiseAnd() => ParseBinary(ParseEquality, "&");
    private Expr ParseEquality() => ParseBinary(ParseRelational, "==", "!=");
    private Expr ParseRelational() => ParseBinary(ParseShift, "<", ">", "<=", ">=");
    private Expr ParseShift() => ParseBinary(ParseAdditive, "<<", ">>");
    private Expr ParseAdditive() => ParseBinary(ParseMultiplicative, "+", "-");
    private Expr ParseMultiplicative() => ParseBinary(ParseUnary, "*", "/", "%");

    private Expr ParseBinary(Func<Expr> next, params string[] operators)
    {
        var left = next();
        while (Current.Kind == TokenKind.Symbol && operators.Contains(Current.Text))
        {
            string op = Current.Text;
            _pos++;
            left = new BinaryExpr(op, left, next());
        }
        return left;
    }

    private Expr ParseUnary()
    {
        if (Current.Kind == TokenKind.Symbol && Current.Text is "++" or "--" or "!" or "-" or "+" or "~" or "*" or "&")
        {
            string op = Current.Text;
            _pos++;
            return new UnaryExpr(op, ParseUnary());
        }
        return ParsePostfix();
    }

    private Expr ParsePostfix()
    {
        var expression = ParsePrimary();
        while (true)
        {
            if (Match("["))
            {
                var index = ParseExpression();
                ExpectSymbol("]");
                expression = new IndexExpr(expression, index);
                continue;
            }
            if (Match("("))
            {
                expression = new CallExpr(expression, ParseArguments());
                continue;
            }
            if (Match(".") || Match("->"))
            {
                string member = ExpectIdentifier().Text;
                expression = Match("(")
                    ? new MemberCallExpr(expression, member, ParseArguments())
                    : new MemberExpr(expression, member);
                continue;
            }
            if (Current.Kind == TokenKind.Symbol && Current.Text is "++" or "--")
            {
                string op = Current.Text;
                _pos++;
                expression = new PostfixExpr(op, expression);
                continue;
            }
            break;
        }
        return expression;
    }

    private List<Expr> ParseArguments()
    {
        var arguments = new List<Expr>();
        if (!IsSymbol(")"))
        {
            do { arguments.Add(ParseAssignment()); } while (Match(","));
        }
        ExpectSymbol(")");
        return arguments;
    }

    private Expr ParsePrimary()
    {
        if (Match("{"))
        {
            var items = new List<Expr>();
            if (!IsSymbol("}"))
            {
                do { items.Add(ParseAssignment()); } while (Match(","));
            }
            ExpectSymbol("}");
            return new InitListExpr(items);
        }
        if (Match("("))
        {
            var inner = ParseExpression();
            ExpectSymbol(")");
            return inner;
        }
        if (Current.Kind == TokenKind.Number)
        {
            string text = Current.Text;
            _pos++;
            return new LiteralExpr(ParseNumber(text));
        }
        if (Current.Kind == TokenKind.String)
        {
            string text = Current.Text;
            _pos++;
            return new LiteralExpr(Value.Str(text));
        }
        if (Current.Kind == TokenKind.Char)
        {
            string text = Current.Text;
            _pos++;
            return new LiteralExpr(text.Length == 1 ? Value.Chr(text[0]) : Value.Str(text));
        }
        if (Current.Kind == TokenKind.Identifier)
        {
            if (MatchWord("true")) return new LiteralExpr(Value.Bool(true));
            if (MatchWord("false")) return new LiteralExpr(Value.Bool(false));
            if (MatchWord("NULL") || MatchWord("nullptr")) return new LiteralExpr(Value.Int(0));
            string name = ExpectIdentifier().Text;
            while (Match("::")) name = ExpectIdentifier().Text;
            return new VarExpr(name);
        }
        throw Error("表达式不完整");
    }

    private static Value ParseNumber(string text)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return Value.Int(Convert.ToInt64(text[2..], 16));
        if (text.Contains('.') || text.Contains('e') || text.Contains('E'))
            return Value.Num(double.Parse(text, CultureInfo.InvariantCulture));
        return Value.Int(long.Parse(text, CultureInfo.InvariantCulture));
    }
}

/* ----------------------------- Interpreter ----------------------------- */

internal sealed class Interpreter
{
    private const int MaxSteps = 2_000_000;

    private readonly ScriptHost _host;
    private readonly Dictionary<string, FuncDeclStmt> _functions = new(StringComparer.Ordinal);
    private readonly List<Dictionary<string, Value>> _scopes = [new Dictionary<string, Value>()];
    private int _steps;

    public Interpreter(ScriptHost host) => _host = host;

    public void Run(List<Stmt> statements)
    {
        foreach (var statement in statements)
            if (statement is FuncDeclStmt function) _functions[function.Name] = function;

        foreach (var statement in statements)
            if (statement is not FuncDeclStmt) Execute(statement);
    }

    private void Tick()
    {
        if (++_steps > MaxSteps)
            throw new ScriptSyntaxException("脚本执行步数超过上限，可能存在死循环");
    }

    private Value Get(string name)
    {
        for (int i = _scopes.Count - 1; i >= 0; i--)
            if (_scopes[i].TryGetValue(name, out var value)) return value;
        throw new ScriptSyntaxException($"未定义的变量：{name}");
    }

    private void Set(string name, Value value)
    {
        for (int i = _scopes.Count - 1; i >= 0; i--)
            if (_scopes[i].ContainsKey(name)) { _scopes[i][name] = value; return; }
        throw new ScriptSyntaxException($"未定义的变量：{name}");
    }

    private void Declare(string name, Value value) => _scopes[^1][name] = value;

    private static Value DefaultValue(string type) => type switch
    {
        var t when t.Contains("string") => Value.Str(""),
        var t when t.Contains("bool") => Value.Bool(false),
        var t when t.Contains("double") || t.Contains("float") => Value.Num(0),
        _ => Value.Int(0)
    };

    private void Execute(Stmt statement)
    {
        Tick();
        switch (statement)
        {
            case BlockStmt block:
                _scopes.Add(new Dictionary<string, Value>());
                try { foreach (var s in block.Statements) Execute(s); }
                finally { _scopes.RemoveAt(_scopes.Count - 1); }
                break;

            case DeclStmt declaration:
                foreach (var variable in declaration.Variables)
                {
                    if (variable.Dimensions is not null)
                    {
                        int length = 0;
                        if (variable.Dimensions.Count > 0)
                            length = (int)Math.Clamp(Eval(variable.Dimensions[0]).AsInt(), 0, 100000);
                        var array = new ValueArray();
                        if (variable.Initializer is InitListExpr list)
                        {
                            foreach (var item in list.Items) array.Items.Add(Eval(item));
                            length = array.Count;
                        }
                        for (int i = array.Count; i < length; i++)
                            array.Items.Add(DefaultValue(declaration.Type));
                        Declare(variable.Name, Value.Arr(array));
                    }
                    else
                    {
                        Declare(variable.Name, variable.Initializer is null
                            ? DefaultValue(declaration.Type)
                            : Eval(variable.Initializer));
                    }
                }
                break;

            case ExprStmt expression:
                Eval(expression.Expression);
                break;

            case IfStmt branch:
                if (Eval(branch.Condition).AsBool()) Execute(branch.Then);
                else if (branch.Else is not null) Execute(branch.Else);
                break;

            case ForStmt loop:
                ExecuteLoop(loop);
                break;

            case WhileStmt loop:
                _scopes.Add(new Dictionary<string, Value>());
                try
                {
                    while (Eval(loop.Condition).AsBool())
                    {
                        bool stopped = RunLoopBody(loop.Body);
                        if (stopped) break;
                    }
                }
                catch (BreakSignal) { }
                finally { _scopes.RemoveAt(_scopes.Count - 1); }
                break;

            case DoWhileStmt loop:
                _scopes.Add(new Dictionary<string, Value>());
                try
                {
                    do
                    {
                        bool stopped = RunLoopBody(loop.Body);
                        if (stopped) break;
                    } while (Eval(loop.Condition).AsBool());
                }
                catch (BreakSignal) { }
                finally { _scopes.RemoveAt(_scopes.Count - 1); }
                break;

            case BreakStmt: throw new BreakSignal();
            case ContinueStmt: throw new ContinueSignal();
            case ReturnStmt result:
                throw new ReturnSignal(result.Value is null ? Value.Void : Eval(result.Value));
            case CoutStmt output:
                var text = new System.Text.StringBuilder();
                foreach (var part in output.Parts)
                {
                    if (part is VarExpr { Name: "endl" or "hex" or "dec" }) continue;
                    text.Append(Eval(part).AsString());
                }
                _host.Log(Value.Str(text.ToString()));
                break;
            case FuncDeclStmt: break;
        }
    }

    /// <summary>返回 true 表示遇到 break，需要结束整个循环。</summary>
    private bool RunLoopBody(Stmt body)
    {
        try { Execute(body); }
        catch (ContinueSignal) { return false; }
        catch (BreakSignal) { return true; }
        return false;
    }

    private void ExecuteLoop(ForStmt loop)
    {
        _scopes.Add(new Dictionary<string, Value>());
        try
        {
            if (loop.Init is not null) Execute(loop.Init);
            while (loop.Condition is null || Eval(loop.Condition).AsBool())
            {
                bool stopped = RunLoopBody(loop.Body);
                if (stopped) break;
                if (loop.Step is not null) Execute(loop.Step);
            }
        }
        catch (BreakSignal) { }
        finally { _scopes.RemoveAt(_scopes.Count - 1); }
    }

    private Value Eval(Expr expression)
    {
        Tick();
        switch (expression)
        {
            case LiteralExpr literal: return literal.Value;
            case VarExpr variable:
                if (variable.Name is "endl" or "hex" or "dec") return Value.Str("");
                return Get(variable.Name);
            case BinaryExpr binary: return EvalBinary(binary);
            case UnaryExpr unary: return EvalUnary(unary);
            case PostfixExpr postfix: return EvalPostfix(postfix);
            case AssignExpr assign: return EvalAssign(assign);
            case TernaryExpr ternary:
                return Eval(ternary.Condition).AsBool() ? Eval(ternary.WhenTrue) : Eval(ternary.WhenFalse);
            case IndexExpr index: return ReadIndex(index.Target, Eval(index.Index).AsInt());
            case CallExpr call: return EvalCall(call.Target, call.Arguments);
            case MemberCallExpr memberCall: return EvalMemberCall(memberCall);
            case MemberExpr member: return EvalMember(member.Target, member.Member);
            case InitListExpr list:
                var array = new ValueArray();
                foreach (var item in list.Items) array.Items.Add(Eval(item));
                return Value.Arr(array);
            default: throw new ScriptSyntaxException("不支持的表达式");
        }
    }

    private Value EvalBinary(BinaryExpr binary)
    {
        string op = binary.Operator;
        if (op == "&&") return Value.Bool(Eval(binary.Left).AsBool() && Eval(binary.Right).AsBool());
        if (op == "||") return Value.Bool(Eval(binary.Left).AsBool() || Eval(binary.Right).AsBool());

        var left = Eval(binary.Left);
        var right = Eval(binary.Right);

        if (op == "+")
        {
            if ((left.Kind is ValueKind.String or ValueKind.Char) || (right.Kind is ValueKind.String or ValueKind.Char))
                return Value.Str(left.AsString() + right.AsString());
        }

        if (op is "==" or "!=")
        {
            bool equal = (left.Kind is ValueKind.String or ValueKind.Char) && (right.Kind is ValueKind.String or ValueKind.Char)
                ? string.Equals(left.AsString(), right.AsString(), StringComparison.Ordinal)
                : Math.Abs(left.AsDouble() - right.AsDouble()) < 1e-12;
            return Value.Bool(op == "==" ? equal : !equal);
        }
        if (op is "<" or ">" or "<=" or ">=")
        {
            int compare = (left.Kind is ValueKind.String or ValueKind.Char) && (right.Kind is ValueKind.String or ValueKind.Char)
                ? string.CompareOrdinal(left.AsString(), right.AsString())
                : left.AsDouble().CompareTo(right.AsDouble());
            return Value.Bool(op switch
            {
                "<" => compare < 0, ">" => compare > 0,
                "<=" => compare <= 0, _ => compare >= 0
            });
        }

        if (op is "<<" or ">>" or "&" or "|" or "^")
        {
            long a = left.AsInt(), b = right.AsInt();
            return Value.Int(op switch
            {
                "<<" => a << (int)(b & 63),
                ">>" => a >> (int)(b & 63),
                "&" => a & b,
                "|" => a | b,
                _ => a ^ b
            });
        }

        bool floating = left.Kind == ValueKind.Double || right.Kind == ValueKind.Double;
        if (floating)
        {
            double a = left.AsDouble(), b = right.AsDouble();
            return Value.Num(op switch
            {
                "+" => a + b, "-" => a - b, "*" => a * b,
                "/" => b == 0 ? throw new ScriptSyntaxException("除零错误") : a / b,
                _ => throw new ScriptSyntaxException($"不支持的运算符 {op}")
            });
        }
        if (op == "%")
        {
            long b = right.AsInt();
            if (b == 0) throw new ScriptSyntaxException("取模运算除零");
            return Value.Int(left.AsInt() % b);
        }
        long x = left.AsInt(), y = right.AsInt();
        return Value.Int(op switch
        {
            "+" => x + y, "-" => x - y, "*" => x * y,
            "/" => y == 0 ? throw new ScriptSyntaxException("除零错误") : x / y,
            _ => throw new ScriptSyntaxException($"不支持的运算符 {op}")
        });
    }

    private Value EvalUnary(UnaryExpr unary)
    {
        switch (unary.Operator)
        {
            case "!": return Value.Bool(!Eval(unary.Operand).AsBool());
            case "~": return Value.Int(~Eval(unary.Operand).AsInt());
            case "-":
            case "+":
                var value = Eval(unary.Operand);
                return value.Kind == ValueKind.Double
                    ? Value.Num(unary.Operator == "-" ? -value.AsDouble() : value.AsDouble())
                    : Value.Int(unary.Operator == "-" ? -value.AsInt() : value.AsInt());
            case "++":
            case "--":
                Value old = ReadLValue(unary.Operand);
                Value next = Increment(old, unary.Operator == "++");
                WriteLValue(unary.Operand, next);
                return next;
            default: return Eval(unary.Operand);
        }
    }

    private Value EvalPostfix(PostfixExpr postfix)
    {
        Value old = ReadLValue(postfix.Operand);
        WriteLValue(postfix.Operand, Increment(old, postfix.Operator == "++"));
        return old;
    }

    private static Value Increment(Value value, bool up) =>
        value.Kind == ValueKind.Double ? Value.Num(value.AsDouble() + (up ? 1 : -1))
                                       : Value.Int(value.AsInt() + (up ? 1 : -1));

    private Value EvalAssign(AssignExpr assign)
    {
        if (assign.Operator == "=")
        {
            var value = Eval(assign.Value);
            WriteLValue(assign.Target, value);
            return value;
        }
        var current = ReadLValue(assign.Target);
        var operand = Eval(assign.Value);
        string op = assign.Operator[..^1];
        Value result = op switch
        {
            "+" => Value.Int(current.AsInt() + operand.AsInt()),
            "-" => Value.Int(current.AsInt() - operand.AsInt()),
            "*" => Value.Int(current.AsInt() * operand.AsInt()),
            "/" => Value.Int(operand.AsInt() == 0 ? throw new ScriptSyntaxException("除零错误") : current.AsInt() / operand.AsInt()),
            "%" => Value.Int(operand.AsInt() == 0 ? throw new ScriptSyntaxException("取模除零") : current.AsInt() % operand.AsInt()),
            "<<" => Value.Int(current.AsInt() << (int)(operand.AsInt() & 63)),
            ">>" => Value.Int(current.AsInt() >> (int)(operand.AsInt() & 63)),
            "&" => Value.Int(current.AsInt() & operand.AsInt()),
            "|" => Value.Int(current.AsInt() | operand.AsInt()),
            "^" => Value.Int(current.AsInt() ^ operand.AsInt()),
            _ => throw new ScriptSyntaxException($"不支持的赋值运算符 {assign.Operator}")
        };
        WriteLValue(assign.Target, result);
        return result;
    }

    private Value ReadLValue(Expr target) => target switch
    {
        VarExpr variable => Get(variable.Name),
        IndexExpr index => ReadIndex(index.Target, Eval(index.Index).AsInt()),
        _ => throw new ScriptSyntaxException("赋值目标必须是变量或数组元素")
    };

    private void WriteLValue(Expr target, Value value)
    {
        switch (target)
        {
            case VarExpr variable:
                Set(variable.Name, value);
                break;
            case IndexExpr index:
                var container = Eval(index.Target);
                int position = (int)Eval(index.Index).AsInt();
                if (container.Kind == ValueKind.Array)
                {
                    var items = container.AsArray().Items;
                    if (position < 0 || position >= items.Count)
                        throw new ScriptSyntaxException($"数组下标 {position} 越界");
                    items[position] = value;
                }
                else throw new ScriptSyntaxException("字符串不可按索引修改");
                break;
            default:
                throw new ScriptSyntaxException("赋值目标必须是变量或数组元素");
        }
    }

    private Value ReadIndex(Expr target, long index)
    {
        var container = Eval(target);
        if (container.Kind == ValueKind.Array)
        {
            var items = container.AsArray().Items;
            if (index < 0 || index >= items.Count)
                throw new ScriptSyntaxException($"数组下标 {index} 越界");
            return items[(int)index];
        }
        if (container.Kind is ValueKind.String or ValueKind.Char)
        {
            string text = container.AsString();
            if (index < 0 || index >= text.Length)
                throw new ScriptSyntaxException($"字符串下标 {index} 越界");
            return Value.Chr(text[(int)index]);
        }
        throw new ScriptSyntaxException("该类型不支持下标访问");
    }

    private Value EvalCall(Expr target, List<Expr> arguments)
    {
        if (target is not VarExpr variable)
            throw new ScriptSyntaxException("不支持的调用方式");

        string name = variable.Name;
        var args = arguments.Select(Eval).ToArray();

        switch (name)
        {
            case "rand":
                return Value.Int(args.Length switch
                {
                    0 => _host.Rand(),
                    1 => _host.Rand(0, (int)args[0].AsInt()),
                    _ => _host.Rand((int)args[0].AsInt(), (int)args[1].AsInt())
                });
            case "number": return Value.Int(_host.Number);
            case "poolSize": return Value.Int(_host.PoolSize);
            case "poolAt": return Value.Str(_host.PoolAt(args.Length == 0 ? 0 : args[0].AsInt()));
            case "output":
                if (args.Length == 0) throw new ScriptSyntaxException("output() 需要传入一个学号");
                _host.Output(args[0]);
                return Value.Void;
            case "log":
                if (args.Length > 0) _host.Log(args[0]);
                return Value.Void;
            case "abs":
                return args.Length == 0 ? Value.Int(0)
                    : args[0].Kind == ValueKind.Double ? Value.Num(Math.Abs(args[0].AsDouble()))
                    : Value.Int(Math.Abs(args[0].AsInt()));
            case "min":
                return Value.Num(Math.Min(args[0].AsDouble(), args[1].AsDouble()));
            case "max":
                return Value.Num(Math.Max(args[0].AsDouble(), args[1].AsDouble()));
            case "sqrt": return Value.Num(Math.Sqrt(args[0].AsDouble()));
            case "floor": return Value.Num(Math.Floor(args[0].AsDouble()));
            case "ceil": return Value.Num(Math.Ceiling(args[0].AsDouble()));
            case "round": return Value.Num(Math.Round(args[0].AsDouble()));
            case "to_string": return Value.Str(args[0].AsString());
            case "stoi": return Value.Int(args[0].AsInt());
            case "size":
            case "strlen":
                return Value.Int(args.Length == 0 ? 0
                    : args[0].Kind == ValueKind.Array ? args[0].AsArray().Count
                    : args[0].AsString().Length);
            case "int": return Value.Int(args[0].AsInt());
            case "double": return Value.Num(args[0].AsDouble());
            case "bool": return Value.Bool(args[0].AsBool());
            case "string": return Value.Str(args[0].AsString());
        }

        if (!_functions.TryGetValue(name, out var function))
            throw new ScriptSyntaxException($"未定义的函数：{name}()");
        if (args.Length != function.Parameters.Count)
            throw new ScriptSyntaxException($"函数 {name}() 需要 {function.Parameters.Count} 个参数，实际传入 {args.Length} 个");

        _scopes.Add(new Dictionary<string, Value>());
        try
        {
            for (int i = 0; i < args.Length; i++) Declare(function.Parameters[i], args[i]);
            try { Execute(function.Body); }
            catch (ReturnSignal result) { return result.Value; }
            return Value.Void;
        }
        finally { _scopes.RemoveAt(_scopes.Count - 1); }
    }

    private Value EvalMemberCall(MemberCallExpr call)
    {
        var target = Eval(call.Target);
        string text = target.AsString();
        return call.Member switch
        {
            "size" or "length" => Value.Int(target.Kind == ValueKind.Array ? target.AsArray().Count : text.Length),
            "empty" => Value.Bool(text.Length == 0),
            "at" => Value.Chr(text[(int)Eval(call.Arguments[0]).AsInt()]),
            "substr" => Value.Str(text.Substring(
                (int)Eval(call.Arguments[0]).AsInt(),
                call.Arguments.Count > 1 ? (int)Eval(call.Arguments[1]).AsInt() : text.Length)),
            "compare" => Value.Int(string.CompareOrdinal(text, Eval(call.Arguments[0]).AsString())),
            _ => throw new ScriptSyntaxException($"不支持的成员方法 .{call.Member}()")
        };
    }

    private Value EvalMember(Expr target, string member)
    {
        var value = Eval(target);
        return member switch
        {
            "size" or "length" => Value.Int(value.Kind == ValueKind.Array ? value.AsArray().Count : value.AsString().Length),
            "empty" => Value.Bool(value.AsString().Length == 0),
            _ => throw new ScriptSyntaxException($"不支持的成员 .{member}")
        };
    }
}

/* -------------------------- Public facade ------------------------------ */

/// <summary>伪 C++ 脚本：编译一次，可多次执行。</summary>
public sealed class CppScript
{
    private readonly List<Stmt> _program;

    private CppScript(List<Stmt> program) => _program = program;

    public static CppScript Compile(string source)
    {
        var tokens = new Lexer(source).Tokenize();
        return new CppScript(new Parser(tokens).ParseProgram());
    }

    public ScriptRunResult Execute(IReadOnlyList<string> pool, int number)
    {
        var host = new ScriptHost(pool, number);
        new Interpreter(host).Run(_program);

        var result = new ScriptRunResult();
        result.Outputs.AddRange(host.Outputs);
        result.Logs.AddRange(host.Logs);
        return result;
    }
}
