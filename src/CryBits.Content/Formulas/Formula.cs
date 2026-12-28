using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Content.Formulas;

/// <summary>
/// A compiled, immutable, integer-only gameplay expression.
/// </summary>
/// <remarks>
/// <para>
/// Supports whole numbers, arithmetic (<c>+</c>, <c>-</c>, <c>*</c>, <c>/</c>, <c>%</c>), unary minus
/// and logical negation (<c>!</c>, <c>not</c>), comparisons (<c>==</c>, <c>!=</c>, <c>&lt;</c>,
/// <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c>), short-circuiting logic (<c>&amp;&amp;</c>/<c>and</c>,
/// <c>||</c>/<c>or</c>), parentheses, dotted identifiers (<c>strength</c>, <c>target.defense</c>,
/// <c>var.boss_kills</c>, <c>world.donations</c>), and built-in functions:
/// <c>min</c>, <c>max</c>, <c>clamp</c>, <c>abs</c>, <c>if</c>, and <c>random</c>.
/// </para>
/// <para>
/// Arithmetic uses saturating 64-bit signed integers with division truncating toward zero. Dividing or
/// taking a remainder by zero yields <c>0</c> and sets <see cref="FormulaEvaluation.DividedByZero"/>
/// rather than throwing. Formulas have no loops, bounded depth and node count, and evaluate
/// deterministically across platforms.
/// </para>
/// </remarks>
public sealed class Formula
{
    /// <summary>The maximum formula length in characters.</summary>
    public const int MaxLength = 512;

    /// <summary>The maximum nesting depth of expressions and calls.</summary>
    public const int MaxDepth = 32;

    /// <summary>The maximum number of AST nodes in one formula.</summary>
    public const int MaxNodes = 128;

    /// <summary>The maximum number of distinct identifiers in one formula.</summary>
    public const int MaxIdentifiers = 32;

    private readonly ExprNode _root;

    private Formula(string source, ExprNode root, ImmutableArray<string> identifiers)
    {
        Source = source;
        _root = root;
        Identifiers = identifiers;
    }

    /// <summary>The original authored expression text.</summary>
    public string Source { get; }

    /// <summary>The distinct identifiers referenced by this formula, in first-seen order.</summary>
    public ImmutableArray<string> Identifiers { get; }

    /// <summary>Compiles a formula string, returning a positioned error when invalid.</summary>
    /// <param name="source">The formula text.</param>
    /// <param name="formula">The compiled formula when parsing succeeds.</param>
    /// <param name="error">The error describing what went wrong and where when parsing fails.</param>
    /// <returns><see langword="true"/> when the formula is valid.</returns>
    public static bool TryParse(string? source, [MaybeNullWhen(false)] out Formula formula, out FormulaError? error)
    {
        formula = null;
        error = null;

        if (string.IsNullOrWhiteSpace(source))
        {
            error = new FormulaError("formula.empty", "The formula is empty.", 0, 0);
            return false;
        }

        if (source.Length > MaxLength)
        {
            error = new FormulaError(
                "formula.too_long",
                $"The formula is longer than {MaxLength} characters.",
                MaxLength,
                source.Length - MaxLength
            );
            return false;
        }

        var parser = new Parser(source);
        if (!parser.TryParse(out var root, out var identifiers, out error))
        {
            return false;
        }

        formula = new Formula(source, root!, identifiers);
        return true;
    }

    /// <summary>Compiles a formula string or throws <see cref="FormatException"/> when invalid.</summary>
    /// <param name="source">The formula text.</param>
    /// <returns>The compiled formula.</returns>
    /// <exception cref="FormatException">The formula has a syntax or limit error.</exception>
    public static Formula Parse(string source) =>
        TryParse(source, out var formula, out var error)
            ? formula
            : throw new FormatException($"{error!.Value.Message} (at position {error.Value.Position})");

    /// <summary>Evaluates this formula against the given context.</summary>
    /// <param name="context">The identifier resolver and optional seeded random source.</param>
    /// <returns>The whole-number result and whether any division by zero occurred.</returns>
    public FormulaEvaluation Evaluate(in FormulaContext context)
    {
        var dividedByZero = false;
        var value = EvaluateNode(_root, in context, ref dividedByZero);
        return new FormulaEvaluation(value, dividedByZero);
    }

    /// <summary>Evaluates this formula and clamps the result to a 32-bit signed integer.</summary>
    /// <param name="context">The identifier resolver and optional seeded random source.</param>
    /// <returns>The evaluated result clamped to <see cref="int"/>.</returns>
    public int EvaluateInt32(in FormulaContext context) => Evaluate(in context).AsInt32();

    /// <summary>
    /// Evaluates this formula across a range of levels so editor tools can plot a level curve.
    /// </summary>
    /// <param name="minLevel">The first level to sample (at least 1).</param>
    /// <param name="maxLevel">The last level to sample (at least <paramref name="minLevel"/>).</param>
    /// <param name="resolverForLevel">Builds an identifier resolver for a given level.</param>
    /// <returns>One <see cref="FormulaSamplePoint"/> per level in ascending order.</returns>
    public ImmutableArray<FormulaSamplePoint> SampleCurve(
        int minLevel,
        int maxLevel,
        Func<int, FormulaValueResolver> resolverForLevel
    )
    {
        ArgumentNullException.ThrowIfNull(resolverForLevel);
        if (minLevel < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(minLevel), minLevel, "Minimum level must be at least 1.");
        }

        if (maxLevel < minLevel)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxLevel),
                maxLevel,
                "Maximum level must be >= minimum level."
            );
        }

        var count = maxLevel - minLevel + 1;
        var builder = ImmutableArray.CreateBuilder<FormulaSamplePoint>(count);
        for (var level = minLevel; level <= maxLevel; level++)
        {
            var context = new FormulaContext(resolverForLevel(level));
            var eval = Evaluate(in context);
            builder.Add(new FormulaSamplePoint(level, eval.Value, eval.DividedByZero));
        }

        return builder.MoveToImmutable();
    }

    private static long EvaluateNode(ExprNode node, in FormulaContext context, ref bool dividedByZero)
    {
        switch (node)
        {
            case LiteralNode lit:
                return lit.Value;

            case IdentifierNode id:
                return context.Resolve(id.Name.AsSpan());

            case UnaryNode unary:
            {
                var operand = EvaluateNode(unary.Operand, in context, ref dividedByZero);
                return unary.Op switch
                {
                    UnaryOp.Negate => SaturatingNegate(operand),
                    UnaryOp.Not => operand == 0 ? 1L : 0L,
                    _ => operand,
                };
            }

            case BinaryNode bin:
            {
                var left = EvaluateNode(bin.Left, in context, ref dividedByZero);
                if (bin.Op == BinaryOp.And)
                {
                    if (left == 0)
                    {
                        return 0L;
                    }

                    return EvaluateNode(bin.Right, in context, ref dividedByZero) != 0 ? 1L : 0L;
                }

                if (bin.Op == BinaryOp.Or)
                {
                    if (left != 0)
                    {
                        return 1L;
                    }

                    return EvaluateNode(bin.Right, in context, ref dividedByZero) != 0 ? 1L : 0L;
                }

                var right = EvaluateNode(bin.Right, in context, ref dividedByZero);
                return bin.Op switch
                {
                    BinaryOp.Add => SaturatingAdd(left, right),
                    BinaryOp.Subtract => SaturatingSubtract(left, right),
                    BinaryOp.Multiply => SaturatingMultiply(left, right),
                    BinaryOp.Divide => SafeDivide(left, right, ref dividedByZero),
                    BinaryOp.Modulo => SafeModulo(left, right, ref dividedByZero),
                    BinaryOp.Equal => left == right ? 1L : 0L,
                    BinaryOp.NotEqual => left != right ? 1L : 0L,
                    BinaryOp.Less => left < right ? 1L : 0L,
                    BinaryOp.LessOrEqual => left <= right ? 1L : 0L,
                    BinaryOp.Greater => left > right ? 1L : 0L,
                    BinaryOp.GreaterOrEqual => left >= right ? 1L : 0L,
                    _ => 0L,
                };
            }

            case CallNode call:
                return EvaluateCall(call, in context, ref dividedByZero);

            default:
                return 0L;
        }
    }

    private static long EvaluateCall(CallNode call, in FormulaContext context, ref bool dividedByZero)
    {
        switch (call.Function)
        {
            case FormulaFunction.If:
            {
                var cond = EvaluateNode(call.Arguments[0], in context, ref dividedByZero);
                return cond != 0
                    ? EvaluateNode(call.Arguments[1], in context, ref dividedByZero)
                    : EvaluateNode(call.Arguments[2], in context, ref dividedByZero);
            }

            case FormulaFunction.Abs:
            {
                var v = EvaluateNode(call.Arguments[0], in context, ref dividedByZero);
                return v < 0 ? SaturatingNegate(v) : v;
            }

            case FormulaFunction.Min:
            {
                var best = EvaluateNode(call.Arguments[0], in context, ref dividedByZero);
                for (var i = 1; i < call.Arguments.Length; i++)
                {
                    var next = EvaluateNode(call.Arguments[i], in context, ref dividedByZero);
                    if (next < best)
                    {
                        best = next;
                    }
                }

                return best;
            }

            case FormulaFunction.Max:
            {
                var best = EvaluateNode(call.Arguments[0], in context, ref dividedByZero);
                for (var i = 1; i < call.Arguments.Length; i++)
                {
                    var next = EvaluateNode(call.Arguments[i], in context, ref dividedByZero);
                    if (next > best)
                    {
                        best = next;
                    }
                }

                return best;
            }

            case FormulaFunction.Clamp:
            {
                var value = EvaluateNode(call.Arguments[0], in context, ref dividedByZero);
                var lo = EvaluateNode(call.Arguments[1], in context, ref dividedByZero);
                var hi = EvaluateNode(call.Arguments[2], in context, ref dividedByZero);
                if (lo > hi)
                {
                    (lo, hi) = (hi, lo);
                }

                return value < lo ? lo
                    : value > hi ? hi
                    : value;
            }

            case FormulaFunction.Random:
            {
                var min = EvaluateNode(call.Arguments[0], in context, ref dividedByZero);
                var max = EvaluateNode(call.Arguments[1], in context, ref dividedByZero);
                return context.NextRandom(min, max);
            }

            default:
                return 0L;
        }
    }

    private static long SaturatingNegate(long value) => value == long.MinValue ? long.MaxValue : -value;

    private static long SaturatingAdd(long left, long right)
    {
        var result = (Int128)left + right;
        if (result > long.MaxValue)
        {
            return long.MaxValue;
        }

        if (result < long.MinValue)
        {
            return long.MinValue;
        }

        return (long)result;
    }

    private static long SaturatingSubtract(long left, long right)
    {
        var result = (Int128)left - right;
        if (result > long.MaxValue)
        {
            return long.MaxValue;
        }

        if (result < long.MinValue)
        {
            return long.MinValue;
        }

        return (long)result;
    }

    private static long SaturatingMultiply(long left, long right)
    {
        var result = (Int128)left * right;
        if (result > long.MaxValue)
        {
            return long.MaxValue;
        }

        if (result < long.MinValue)
        {
            return long.MinValue;
        }

        return (long)result;
    }

    private static long SafeDivide(long left, long right, ref bool dividedByZero)
    {
        if (right == 0)
        {
            dividedByZero = true;
            return 0L;
        }

        if (left == long.MinValue && right == -1)
        {
            return long.MaxValue;
        }

        return left / right;
    }

    private static long SafeModulo(long left, long right, ref bool dividedByZero)
    {
        if (right == 0)
        {
            dividedByZero = true;
            return 0L;
        }

        if (left == long.MinValue && right == -1)
        {
            return 0L;
        }

        return left % right;
    }

    private enum UnaryOp
    {
        Negate,
        Not,
    }

    private enum BinaryOp
    {
        Add,
        Subtract,
        Multiply,
        Divide,
        Modulo,
        Equal,
        NotEqual,
        Less,
        LessOrEqual,
        Greater,
        GreaterOrEqual,
        And,
        Or,
    }

    private enum FormulaFunction
    {
        Min,
        Max,
        Clamp,
        Abs,
        If,
        Random,
    }

    private abstract class ExprNode;

    private sealed class LiteralNode(long value) : ExprNode
    {
        public long Value { get; } = value;
    }

    private sealed class IdentifierNode(string name) : ExprNode
    {
        public string Name { get; } = name;
    }

    private sealed class UnaryNode(UnaryOp op, ExprNode operand) : ExprNode
    {
        public UnaryOp Op { get; } = op;
        public ExprNode Operand { get; } = operand;
    }

    private sealed class BinaryNode(BinaryOp op, ExprNode left, ExprNode right) : ExprNode
    {
        public BinaryOp Op { get; } = op;
        public ExprNode Left { get; } = left;
        public ExprNode Right { get; } = right;
    }

    private sealed class CallNode(FormulaFunction function, ImmutableArray<ExprNode> arguments) : ExprNode
    {
        public FormulaFunction Function { get; } = function;
        public ImmutableArray<ExprNode> Arguments { get; } = arguments;
    }

    private sealed class Parser(string text)
    {
        private readonly List<string> _identifiers = [];
        private int _index;
        private int _nodes;
        private int _depth;
        private FormulaError? _error;

        public bool TryParse(out ExprNode? root, out ImmutableArray<string> identifiers, out FormulaError? error)
        {
            root = ParseOr();
            if (root is null)
            {
                identifiers = [];
                error = _error;
                return false;
            }

            SkipWhitespace();
            if (_index < text.Length)
            {
                Fail("formula.unexpected_token", $"Unexpected text '{text[_index]}' at position {_index}.", _index, 1);
                root = null;
                identifiers = [];
                error = _error;
                return false;
            }

            if (_identifiers.Count > MaxIdentifiers)
            {
                Fail(
                    "formula.too_many_identifiers",
                    $"The formula names more than {MaxIdentifiers} values.",
                    0,
                    text.Length
                );
                root = null;
                identifiers = [];
                error = _error;
                return false;
            }

            identifiers = [.. _identifiers];
            error = null;
            return true;
        }

        private bool EnterDepth(int pos)
        {
            _depth++;
            if (_depth > MaxDepth)
            {
                Fail("formula.too_deep", $"The formula exceeds the maximum nesting depth of {MaxDepth}.", pos, 1);
                return false;
            }

            return true;
        }

        private void ExitDepth() => _depth--;

        private bool CountNode(int pos)
        {
            _nodes++;
            if (_nodes > MaxNodes)
            {
                Fail("formula.too_complex", $"The formula exceeds the maximum of {MaxNodes} operations.", pos, 1);
                return false;
            }

            return true;
        }

        private void Fail(string code, string message, int position, int length) =>
            _error ??= new FormulaError(code, message, position, Math.Max(0, length));

        private void SkipWhitespace()
        {
            while (_index < text.Length && char.IsWhiteSpace(text[_index]))
            {
                _index++;
            }
        }

        private bool MatchKeyword(string keyword)
        {
            SkipWhitespace();
            if (_index + keyword.Length > text.Length)
            {
                return false;
            }

            if (!text.AsSpan(_index, keyword.Length).Equals(keyword.AsSpan(), StringComparison.Ordinal))
            {
                return false;
            }

            var end = _index + keyword.Length;
            if (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_' || text[end] == '.'))
            {
                return false;
            }

            _index = end;
            return true;
        }

        private ExprNode? ParseOr()
        {
            var left = ParseAnd();
            if (left is null)
            {
                return null;
            }

            while (true)
            {
                SkipWhitespace();
                var opPos = _index;
                if (MatchTwo('|', '|') || MatchKeyword("or"))
                {
                    if (!CountNode(opPos))
                    {
                        return null;
                    }

                    var right = ParseAnd();
                    if (right is null)
                    {
                        return null;
                    }

                    left = new BinaryNode(BinaryOp.Or, left, right);
                }
                else
                {
                    return left;
                }
            }
        }

        private ExprNode? ParseAnd()
        {
            var left = ParseComparison();
            if (left is null)
            {
                return null;
            }

            while (true)
            {
                SkipWhitespace();
                var opPos = _index;
                if (MatchTwo('&', '&') || MatchKeyword("and"))
                {
                    if (!CountNode(opPos))
                    {
                        return null;
                    }

                    var right = ParseComparison();
                    if (right is null)
                    {
                        return null;
                    }

                    left = new BinaryNode(BinaryOp.And, left, right);
                }
                else
                {
                    return left;
                }
            }
        }

        private ExprNode? ParseComparison()
        {
            var left = ParseAdditive();
            if (left is null)
            {
                return null;
            }

            while (true)
            {
                SkipWhitespace();
                var opPos = _index;
                BinaryOp? op = null;
                if (MatchTwo('=', '='))
                {
                    op = BinaryOp.Equal;
                }
                else if (MatchTwo('!', '='))
                {
                    op = BinaryOp.NotEqual;
                }
                else if (MatchTwo('<', '='))
                {
                    op = BinaryOp.LessOrEqual;
                }
                else if (MatchTwo('>', '='))
                {
                    op = BinaryOp.GreaterOrEqual;
                }
                else if (_index < text.Length && text[_index] == '<')
                {
                    _index++;
                    op = BinaryOp.Less;
                }
                else if (_index < text.Length && text[_index] == '>')
                {
                    _index++;
                    op = BinaryOp.Greater;
                }

                if (op is null)
                {
                    return left;
                }

                if (!CountNode(opPos))
                {
                    return null;
                }

                var right = ParseAdditive();
                if (right is null)
                {
                    return null;
                }

                left = new BinaryNode(op.Value, left, right);
            }
        }

        private ExprNode? ParseAdditive()
        {
            var left = ParseMultiplicative();
            if (left is null)
            {
                return null;
            }

            while (true)
            {
                SkipWhitespace();
                if (_index >= text.Length || (text[_index] != '+' && text[_index] != '-'))
                {
                    return left;
                }

                var opPos = _index;
                var op = text[_index++] == '+' ? BinaryOp.Add : BinaryOp.Subtract;
                if (!CountNode(opPos))
                {
                    return null;
                }

                var right = ParseMultiplicative();
                if (right is null)
                {
                    return null;
                }

                left = new BinaryNode(op, left, right);
            }
        }

        private ExprNode? ParseMultiplicative()
        {
            var left = ParseUnary();
            if (left is null)
            {
                return null;
            }

            while (true)
            {
                SkipWhitespace();
                if (_index >= text.Length || (text[_index] != '*' && text[_index] != '/' && text[_index] != '%'))
                {
                    return left;
                }

                var opPos = _index;
                var op = text[_index++] switch
                {
                    '*' => BinaryOp.Multiply,
                    '/' => BinaryOp.Divide,
                    _ => BinaryOp.Modulo,
                };
                if (!CountNode(opPos))
                {
                    return null;
                }

                var right = ParseUnary();
                if (right is null)
                {
                    return null;
                }

                left = new BinaryNode(op, left, right);
            }
        }

        private ExprNode? ParseUnary()
        {
            SkipWhitespace();
            var pos = _index;
            if (_index < text.Length && text[_index] == '-')
            {
                _index++;
                if (!EnterDepth(pos) || !CountNode(pos))
                {
                    return null;
                }

                var operand = ParseUnary();
                ExitDepth();
                return operand is null ? null : new UnaryNode(UnaryOp.Negate, operand);
            }

            if (_index < text.Length && text[_index] == '+')
            {
                _index++;
                if (!EnterDepth(pos))
                {
                    return null;
                }

                var operand = ParseUnary();
                ExitDepth();
                return operand;
            }

            if (
                (_index < text.Length && text[_index] == '!' && (_index + 1 >= text.Length || text[_index + 1] != '='))
                || MatchKeyword("not")
            )
            {
                if (_index == pos)
                {
                    _index++;
                }

                if (!EnterDepth(pos) || !CountNode(pos))
                {
                    return null;
                }

                var operand = ParseUnary();
                ExitDepth();
                return operand is null ? null : new UnaryNode(UnaryOp.Not, operand);
            }

            return ParsePrimary();
        }

        private ExprNode? ParsePrimary()
        {
            SkipWhitespace();
            if (_index >= text.Length)
            {
                Fail("formula.expected_value", "The formula ends where a value was expected.", _index, 0);
                return null;
            }

            var pos = _index;

            if (text[_index] == '(')
            {
                _index++;
                if (!EnterDepth(pos))
                {
                    return null;
                }

                var inner = ParseOr();
                ExitDepth();
                if (inner is null)
                {
                    return null;
                }

                SkipWhitespace();
                if (_index >= text.Length || text[_index] != ')')
                {
                    Fail("formula.missing_paren", "Missing closing ')'.", pos, 1);
                    return null;
                }

                _index++;
                return inner;
            }

            if (char.IsAsciiDigit(text[_index]))
            {
                var start = _index;
                while (_index < text.Length && char.IsAsciiDigit(text[_index]))
                {
                    _index++;
                }

                if (!long.TryParse(text.AsSpan(start, _index - start), out var value))
                {
                    Fail("formula.integer_overflow", "The integer literal is too large.", start, _index - start);
                    return null;
                }

                if (!CountNode(start))
                {
                    return null;
                }

                return new LiteralNode(value);
            }

            if (char.IsAsciiLetterLower(text[_index]) || text[_index] == '_')
            {
                return ParseIdentifierOrCall();
            }

            Fail("formula.unexpected_char", $"Unexpected character '{text[_index]}' at position {_index}.", _index, 1);
            return null;
        }

        private ExprNode? ParseIdentifierOrCall()
        {
            var start = _index;
            while (
                _index < text.Length
                && (char.IsAsciiLetterLower(text[_index]) || char.IsAsciiDigit(text[_index]) || text[_index] == '_')
            )
            {
                _index++;
            }

            // Dotted segments (e.g. target.defense, var.boss_kills)
            while (_index < text.Length && text[_index] == '.')
            {
                var dotPos = _index;
                _index++;
                if (
                    _index >= text.Length
                    || !(
                        char.IsAsciiLetterLower(text[_index]) || char.IsAsciiDigit(text[_index]) || text[_index] == '_'
                    )
                )
                {
                    Fail("formula.invalid_identifier", "Expected an identifier segment after '.'.", dotPos, 1);
                    return null;
                }

                while (
                    _index < text.Length
                    && (char.IsAsciiLetterLower(text[_index]) || char.IsAsciiDigit(text[_index]) || text[_index] == '_')
                )
                {
                    _index++;
                }
            }

            var name = text[start.._index];
            SkipWhitespace();

            if (_index < text.Length && text[_index] == '(')
            {
                return ParseCall(name, start);
            }

            if (name is "true")
            {
                return CountNode(start) ? new LiteralNode(1L) : null;
            }

            if (name is "false")
            {
                return CountNode(start) ? new LiteralNode(0L) : null;
            }

            if (!_identifiers.Contains(name))
            {
                _identifiers.Add(name);
            }

            return CountNode(start) ? new IdentifierNode(name) : null;
        }

        private CallNode? ParseCall(string name, int nameStart)
        {
            FormulaFunction? function = name switch
            {
                "min" => FormulaFunction.Min,
                "max" => FormulaFunction.Max,
                "clamp" => FormulaFunction.Clamp,
                "abs" => FormulaFunction.Abs,
                "if" => FormulaFunction.If,
                "random" => FormulaFunction.Random,
                _ => null,
            };

            if (function is null)
            {
                Fail("formula.unknown_function", $"Unknown function '{name}'.", nameStart, name.Length);
                return null;
            }

            if (!EnterDepth(nameStart) || !CountNode(nameStart))
            {
                return null;
            }

            _index++; // '('
            var args = ImmutableArray.CreateBuilder<ExprNode>();
            SkipWhitespace();
            if (_index < text.Length && text[_index] == ')')
            {
                _index++;
                ExitDepth();
                Fail("formula.wrong_arity", $"Function '{name}' requires arguments.", nameStart, name.Length);
                return null;
            }

            while (true)
            {
                var arg = ParseOr();
                if (arg is null)
                {
                    ExitDepth();
                    return null;
                }

                args.Add(arg);
                SkipWhitespace();
                if (_index < text.Length && text[_index] == ',')
                {
                    _index++;
                    continue;
                }

                if (_index < text.Length && text[_index] == ')')
                {
                    _index++;
                    break;
                }

                ExitDepth();
                Fail("formula.missing_paren", $"Expected ',' or ')' in call to '{name}'.", _index, 1);
                return null;
            }

            ExitDepth();

            var validArity = function.Value switch
            {
                FormulaFunction.Abs => args.Count == 1,
                FormulaFunction.Random => args.Count == 2,
                FormulaFunction.Min or FormulaFunction.Max => args.Count >= 2,
                FormulaFunction.Clamp or FormulaFunction.If => args.Count == 3,
                _ => false,
            };

            if (!validArity)
            {
                var expected = function.Value switch
                {
                    FormulaFunction.Abs => "1 argument",
                    FormulaFunction.Random => "2 arguments",
                    FormulaFunction.Min or FormulaFunction.Max => "at least 2 arguments",
                    _ => "3 arguments",
                };
                Fail(
                    "formula.wrong_arity",
                    $"Function '{name}' expects {expected}, got {args.Count}.",
                    nameStart,
                    name.Length
                );
                return null;
            }

            return new CallNode(function.Value, args.ToImmutable());
        }

        private bool MatchTwo(char first, char second)
        {
            if (_index + 1 < text.Length && text[_index] == first && text[_index + 1] == second)
            {
                _index += 2;
                return true;
            }

            return false;
        }
    }
}

/// <summary>One point on a level curve produced by <see cref="Formula.SampleCurve"/>.</summary>
/// <param name="Level">The sampled character level.</param>
/// <param name="Value">The evaluated formula value at that level.</param>
/// <param name="DividedByZero">Whether evaluation encountered a division by zero.</param>
public readonly record struct FormulaSamplePoint(int Level, long Value, bool DividedByZero);
