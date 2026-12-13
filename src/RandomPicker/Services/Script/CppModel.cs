using System.Globalization;

namespace RandomPicker.Services.Script;

public sealed class ScriptSyntaxException(string message) : Exception(message) { }

public sealed class ScriptRunResult
{
    public List<string> Outputs { get; } = new();
    public List<string> Logs { get; } = new();
}

internal sealed class BreakSignal : Exception { }
internal sealed class ContinueSignal : Exception { }
internal sealed class ReturnSignal(Value value) : Exception
{
    public Value Value { get; } = value;
}

internal enum ValueKind { Void, Int, Double, Bool, Char, String, Array }

internal sealed class ValueArray
{
    public List<Value> Items { get; } = new();
    public int Count => Items.Count;
}

internal sealed class Value
{
    public ValueKind Kind { get; }
    public object? Data { get; }

    private Value(ValueKind kind, object? data)
    {
        Kind = kind;
        Data = data;
    }

    public static readonly Value Void = new(ValueKind.Void, null);
    public static Value Int(long v) => new(ValueKind.Int, v);
    public static Value Num(double v) => new(ValueKind.Double, v);
    public static Value Str(string s) => new(ValueKind.String, s);
    public static Value Chr(char c) => new(ValueKind.Char, c);
    public static Value Bool(bool b) => new(ValueKind.Bool, b);
    public static Value Arr(ValueArray a) => new(ValueKind.Array, a);

    public ValueArray AsArray() => Data as ValueArray ?? new ValueArray();

    public long AsInt() => Kind switch
    {
        ValueKind.Int => (long)Data!,
        ValueKind.Double => (long)Math.Truncate((double)Data!),
        ValueKind.Bool => (bool)Data! ? 1 : 0,
        ValueKind.Char => (char)Data!,
        ValueKind.String => ParseIntish((string)Data!),
        ValueKind.Array => AsArray().Count,
        _ => 0
    };

    public double AsDouble() => Kind switch
    {
        ValueKind.Int => (long)Data!,
        ValueKind.Double => (double)Data!,
        ValueKind.Bool => (bool)Data! ? 1 : 0,
        ValueKind.Char => (char)Data!,
        ValueKind.String => double.TryParse((string)Data!, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
            ? d : ParseIntish((string)Data!),
        _ => 0
    };

    public bool AsBool() => Kind switch
    {
        ValueKind.Bool => (bool)Data!,
        ValueKind.Char => (char)Data! != '\0',
        ValueKind.Int => (long)Data! != 0,
        ValueKind.Double => Math.Abs((double)Data!) > 1e-12,
        ValueKind.String => !string.IsNullOrEmpty((string)Data!),
        ValueKind.Array => AsArray().Count > 0,
        _ => false
    };

    public string AsString() => Kind switch
    {
        ValueKind.String => (string)Data!,
        ValueKind.Char => ((char)Data!).ToString(),
        ValueKind.Int => ((long)Data!).ToString(CultureInfo.InvariantCulture),
        ValueKind.Double => ((double)Data!).ToString("0.##########", CultureInfo.InvariantCulture),
        ValueKind.Bool => (bool)Data! ? "true" : "false",
        ValueKind.Array => "[" + string.Join(", ", AsArray().Items.Select(x => x.AsString())) + "]",
        _ => ""
    };

    private static long ParseIntish(string s)
    {
        if (long.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v)) return v;
        if (s.Length == 1) return s[0];
        return 0;
    }
}

internal enum TokenKind { Identifier, Number, String, Char, Symbol, End }

internal readonly record struct Token(TokenKind Kind, string Text, int Line);

internal sealed class Lexer
{
    private static readonly string[] MultiSymbols =
    [
        "<<=", ">>=", "++", "--", "->", "&&", "||", "==", "!=", "<=", ">=",
        "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", ">>", "::"
    ];

    private readonly string _source;
    private int _index;
    private int _line = 1;

    public Lexer(string source) => _source = source;

    public List<Token> Tokenize()
    {
        var tokens = new List<Token>();
        while (_index < _source.Length)
        {
            char c = _source[_index];
            if (c == '\n') { _line++; _index++; continue; }
            if (char.IsWhiteSpace(c)) { _index++; continue; }

            if (c == '/' && Peek(1) == '/')
            {
                while (_index < _source.Length && _source[_index] != '\n') _index++;
                continue;
            }
            if (c == '/' && Peek(1) == '*')
            {
                _index += 2;
                while (_index + 1 < _source.Length && !(_source[_index] == '*' && _source[_index + 1] == '/'))
                {
                    if (_source[_index] == '\n') _line++;
                    _index++;
                }
                if (_index + 1 >= _source.Length)
                    throw new ScriptSyntaxException($"第 {_line} 行：块注释 /* 没有闭合");
                _index += 2;
                continue;
            }
            // 忽略 #include / #define 等预处理指令
            if (c == '#')
            {
                while (_index < _source.Length && _source[_index] != '\n') _index++;
                continue;
            }

            if (c is '"' or '\'')
            {
                int startLine = _line;
                char quote = c;
                _index++;
                var sb = new System.Text.StringBuilder();
                bool closed = false;
                while (_index < _source.Length)
                {
                    char ch = _source[_index++];
                    if (ch == quote) { closed = true; break; }
                    if (ch == '\n') { _line++; break; }
                    if (ch == '\\' && _index < _source.Length)
                    {
                        char e = _source[_index++];
                        sb.Append(e switch
                        {
                            'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0',
                            '\\' => '\\', '"' => '"', '\'' => '\'', _ => e
                        });
                    }
                    else sb.Append(ch);
                }
                if (!closed)
                    throw new ScriptSyntaxException($"第 {startLine} 行：字符串/字符字面量没有闭合");
                tokens.Add(new Token(quote == '"' ? TokenKind.String : TokenKind.Char, sb.ToString(), startLine));
                continue;
            }

            if (char.IsDigit(c))
            {
                int start = _index;
                if (c == '0' && Peek(1) is 'x' or 'X')
                {
                    _index += 2;
                    while (_index < _source.Length && Uri.IsHexDigit(_source[_index])) _index++;
                }
                else
                {
                    while (_index < _source.Length && char.IsDigit(_source[_index])) _index++;
                    if (_index < _source.Length && _source[_index] == '.')
                    {
                        _index++;
                        while (_index < _source.Length && char.IsDigit(_source[_index])) _index++;
                    }
                    if (_index < _source.Length && _source[_index] is 'e' or 'E')
                    {
                        _index++;
                        if (_index < _source.Length && _source[_index] is '+' or '-') _index++;
                        while (_index < _source.Length && char.IsDigit(_source[_index])) _index++;
                    }
                }
                tokens.Add(new Token(TokenKind.Number, _source[start.._index], _line));
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int start = _index;
                while (_index < _source.Length && (char.IsLetterOrDigit(_source[_index]) || _source[_index] == '_')) _index++;
                tokens.Add(new Token(TokenKind.Identifier, _source[start.._index], _line));
                continue;
            }

            string? multi = MultiSymbols.FirstOrDefault(s => IsMatch(s));
            if (multi is not null)
            {
                tokens.Add(new Token(TokenKind.Symbol, multi, _line));
                _index += multi.Length;
                continue;
            }
            if ("+-*/%=<>!&|^~?:;,.()[]{}".Contains(c))
            {
                tokens.Add(new Token(TokenKind.Symbol, c.ToString(), _line));
                _index++;
                continue;
            }
            throw new ScriptSyntaxException($"第 {_line} 行：无法识别的字符 '{c}'");
        }
        tokens.Add(new Token(TokenKind.End, "", _line));
        return tokens;
    }

    private char Peek(int offset) =>
        _index + offset < _source.Length ? _source[_index + offset] : '\0';

    private bool IsMatch(string s)
    {
        if (_index + s.Length > _source.Length) return false;
        for (int i = 0; i < s.Length; i++)
            if (_source[_index + i] != s[i]) return false;
        return true;
    }
}

internal sealed class ScriptHost
{
    private readonly IReadOnlyList<string> _pool;
    private readonly Random _random;

    public int Number { get; }
    public int PoolSize => _pool.Count;
    public List<string> Outputs { get; } = new();
    public List<string> Logs { get; } = new();

    public ScriptHost(IReadOnlyList<string> pool, int number, Random? random = null)
    {
        _pool = pool;
        Number = number;
        _random = random ?? Random.Shared;
    }

    public int Rand() => _random.Next(0, 32768);
    public int Rand(int low, int high)
    {
        if (high < low) (low, high) = (high, low);
        return _random.Next(low, high + 1);
    }

    public string PoolAt(long index)
    {
        if (index < 0 || index >= _pool.Count)
            throw new ScriptSyntaxException($"poolAt({index}) 越界，抽取池只有 {_pool.Count} 个学号");
        return _pool[(int)index];
    }

    public void Output(Value v) => Outputs.Add(v.AsString());
    public void Log(Value v) => Logs.Add(v.AsString());
}
