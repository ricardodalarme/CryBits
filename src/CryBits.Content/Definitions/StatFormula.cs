using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// Evaluates the small integer formulas a derived stat uses.
/// </summary>
/// <remarks>
/// <para>
/// A formula is an expression over integer literals, stat keys and <c>level</c>, with unary minus and the
/// operators <c>+</c>, <c>-</c>, <c>*</c>, <c>/</c> and <c>%</c>, in the usual precedence order with
/// parentheses. Evaluation is integer-only, saturates at the <see cref="int"/> bounds and refuses a
/// division or remainder by zero. There are no loops, calls or side effects.
/// </para>
/// <para>
/// A content formula is checked when content is compiled, so a published snapshot never holds an
/// expression that cannot be evaluated.
/// </para>
/// </remarks>
public static class StatFormula
{
    /// <summary>The longest formula accepted, in characters.</summary>
    public const int MaxLength = 200;

    /// <summary>The largest number of identifiers one formula can name.</summary>
    public const int MaxIdentifiers = 16;

    /// <summary>Checks a formula and collects the identifiers it reads.</summary>
    /// <param name="formula">The formula text.</param>
    /// <param name="identifiers">The identifiers in the formula, in first-seen order.</param>
    /// <param name="error">A readable problem when the formula is invalid.</param>
    /// <returns><see langword="true"/> when the formula is syntactically valid.</returns>
    public static bool TryValidate(
        string formula,
        out ImmutableArray<string> identifiers,
        out string? error)
    {
        identifiers = ImmutableArray<string>.Empty;
        error = null;
        if (string.IsNullOrWhiteSpace(formula))
        {
            error = "The formula is empty.";
            return false;
        }

        if (formula.Length > MaxLength)
        {
            error = $"The formula is longer than {MaxLength} characters.";
            return false;
        }

        var parser = new Parser(formula);
        if (!parser.TryParseExpression(out var names, out error))
        {
            return false;
        }

        parser.SkipWhitespace();
        if (!parser.AtEnd)
        {
            error = $"The formula has unexpected text at position {parser.Position}.";
            return false;
        }

        identifiers = [.. names];
        if (identifiers.Length > MaxIdentifiers)
        {
            error = $"The formula names more than {MaxIdentifiers} values.";
            return false;
        }

        return true;
    }

    /// <summary>Evaluates a formula against a lookup of values.</summary>
    /// <param name="formula">The formula text.</param>
    /// <param name="values">The value of each identifier.</param>
    /// <param name="result">The evaluated value when the formula succeeded.</param>
    /// <returns><see langword="true"/> when the formula is valid and every identifier is defined.</returns>
    public static bool TryEvaluate(string formula, IReadOnlyDictionary<string, int> values, out int result)
    {
        result = 0;
        if (!TryValidate(formula, out var identifiers, out _))
        {
            return false;
        }

        foreach (var identifier in identifiers)
        {
            if (!values.ContainsKey(identifier))
            {
                return false;
            }
        }

        var parser = new Parser(formula);
        if (!parser.TryParseValue(values, out result))
        {
            return false;
        }

        return true;
    }

    private sealed class Parser(string text)
    {
        private int _index;

        public int Position => _index;

        public bool AtEnd => _index >= text.Length;

        public void SkipWhitespace()
        {
            while (_index < text.Length && char.IsWhiteSpace(text[_index]))
            {
                _index++;
            }
        }

        public bool TryParseExpression(out List<string> names, out string? error)
        {
            names = [];
            error = null;
            return TryAdd(out _, out _, names, ref error);
        }

        public bool TryParseValue(IReadOnlyDictionary<string, int> values, out int result)
        {
            result = 0;
            if (!TryAddValues(values, out result, out _))
            {
                return false;
            }

            SkipWhitespace();
            return AtEnd;
        }

        private bool TryAdd(out int value, out string? error, List<string> names, ref string? reported)
        {
            value = 0;
            error = null;
            if (!TryMultiply(out value, out error, names, ref reported))
            {
                return false;
            }

            while (true)
            {
                SkipWhitespace();
                if (AtEnd || (text[_index] != '+' && text[_index] != '-'))
                {
                    return true;
                }

                var op = text[_index++];
                if (!TryMultiply(out var right, out error, names, ref reported))
                {
                    return false;
                }

                value = op == '+' ? SaturatingAdd(value, right) : SaturatingSubtract(value, right);
            }
        }

        private bool TryAddValues(IReadOnlyDictionary<string, int> values, out int value, out string? error)
        {
            value = 0;
            error = null;
            if (!TryMultiplyValues(values, out value, out error))
            {
                return false;
            }

            while (true)
            {
                SkipWhitespace();
                if (AtEnd || (text[_index] != '+' && text[_index] != '-'))
                {
                    return true;
                }

                var op = text[_index++];
                if (!TryMultiplyValues(values, out var right, out error))
                {
                    return false;
                }

                value = op == '+' ? SaturatingAdd(value, right) : SaturatingSubtract(value, right);
            }
        }

        private bool TryMultiply(out int value, out string? error, List<string> names, ref string? reported)
        {
            value = 0;
            error = null;
            if (!TryUnary(out value, out error, names, ref reported))
            {
                return false;
            }

            while (true)
            {
                SkipWhitespace();
                if (AtEnd || (text[_index] != '*' && text[_index] != '/' && text[_index] != '%'))
                {
                    return true;
                }

                var op = text[_index++];
                if (!TryUnary(out var right, out error, names, ref reported))
                {
                    return false;
                }

                if (op == '*')
                {
                    value = SaturatingMultiply(value, right);
                }
                else
                {
                    if (right == 0)
                    {
                        error = "The formula divides by zero.";
                        reported ??= error;
                        return false;
                    }

                    value = op == '/' ? value / right : value % right;
                }
            }
        }

        private bool TryMultiplyValues(IReadOnlyDictionary<string, int> values, out int value, out string? error)
        {
            value = 0;
            error = null;
            if (!TryUnaryValues(values, out value, out error))
            {
                return false;
            }

            while (true)
            {
                SkipWhitespace();
                if (AtEnd || (text[_index] != '*' && text[_index] != '/' && text[_index] != '%'))
                {
                    return true;
                }

                var op = text[_index++];
                if (!TryUnaryValues(values, out var right, out error))
                {
                    return false;
                }

                if (op == '*')
                {
                    value = SaturatingMultiply(value, right);
                }
                else
                {
                    if (right == 0)
                    {
                        error = "The formula divides by zero.";
                        return false;
                    }

                    value = op == '/' ? value / right : value % right;
                }
            }
        }

        private bool TryUnary(out int value, out string? error, List<string> names, ref string? reported)
        {
            value = 0;
            error = null;
            SkipWhitespace();
            if (_index < text.Length && text[_index] == '-')
            {
                _index++;
                if (!TryUnary(out var inner, out error, names, ref reported))
                {
                    return false;
                }

                value = SaturatingSubtract(0, inner);
                return true;
            }

            return TryPrimary(out value, out error, names, ref reported);
        }

        private bool TryUnaryValues(IReadOnlyDictionary<string, int> values, out int value, out string? error)
        {
            value = 0;
            error = null;
            SkipWhitespace();
            if (_index < text.Length && text[_index] == '-')
            {
                _index++;
                if (!TryUnaryValues(values, out var inner, out error))
                {
                    return false;
                }

                value = SaturatingSubtract(0, inner);
                return true;
            }

            return TryPrimaryValues(values, out value, out error);
        }

        private bool TryPrimary(out int value, out string? error, List<string> names, ref string? reported)
        {
            value = 0;
            error = null;
            SkipWhitespace();
            if (_index >= text.Length)
            {
                error = "The formula ends where a value was expected.";
                reported ??= error;
                return false;
            }

            if (text[_index] == '(')
            {
                _index++;
                if (!TryAdd(out value, out error, names, ref reported))
                {
                    return false;
                }

                SkipWhitespace();
                if (_index >= text.Length || text[_index] != ')')
                {
                    error = "The formula is missing a closing ')'.";
                    reported ??= error;
                    return false;
                }

                _index++;
                return true;
            }

            if (char.IsAsciiDigit(text[_index]))
            {
                var start = _index;
                while (_index < text.Length && char.IsAsciiDigit(text[_index]))
                {
                    _index++;
                }

                if (!int.TryParse(text.AsSpan(start, _index - start), out value))
                {
                    error = "The formula has an integer that is too large.";
                    reported ??= error;
                    return false;
                }

                return true;
            }

            if (char.IsAsciiLetterLower(text[_index]) || text[_index] == '_')
            {
                var start = _index;
                while (_index < text.Length
                    && (char.IsAsciiLetterLower(text[_index]) || char.IsAsciiDigit(text[_index]) || text[_index] == '_'))
                {
                    _index++;
                }

                var name = text[start.._index];
                if (!names.Contains(name))
                {
                    names.Add(name);
                }

                value = 0;
                return true;
            }

            error = $"The formula has an unexpected character '{text[_index]}' at position {_index}.";
            reported ??= error;
            return false;
        }

        private bool TryPrimaryValues(IReadOnlyDictionary<string, int> values, out int value, out string? error)
        {
            value = 0;
            error = null;
            SkipWhitespace();
            if (_index >= text.Length)
            {
                error = "The formula ends where a value was expected.";
                return false;
            }

            if (text[_index] == '(')
            {
                _index++;
                if (!TryAddValues(values, out value, out error))
                {
                    return false;
                }

                SkipWhitespace();
                if (_index >= text.Length || text[_index] != ')')
                {
                    error = "The formula is missing a closing ')'.";
                    return false;
                }

                _index++;
                return true;
            }

            if (char.IsAsciiDigit(text[_index]))
            {
                var start = _index;
                while (_index < text.Length && char.IsAsciiDigit(text[_index]))
                {
                    _index++;
                }

                if (!int.TryParse(text.AsSpan(start, _index - start), out value))
                {
                    error = "The formula has an integer that is too large.";
                    return false;
                }

                return true;
            }

            if (char.IsAsciiLetterLower(text[_index]) || text[_index] == '_')
            {
                var start = _index;
                while (_index < text.Length
                    && (char.IsAsciiLetterLower(text[_index]) || char.IsAsciiDigit(text[_index]) || text[_index] == '_'))
                {
                    _index++;
                }

                var name = text[start.._index];
                if (!values.TryGetValue(name, out value))
                {
                    error = $"The formula names '{name}', which has no value.";
                    return false;
                }

                return true;
            }

            error = $"The formula has an unexpected character '{text[_index]}' at position {_index}.";
            return false;
        }

        private static int SaturatingAdd(int left, int right)
        {
            var sum = (long)left + right;
            return sum > int.MaxValue ? int.MaxValue : sum < int.MinValue ? int.MinValue : (int)sum;
        }

        private static int SaturatingSubtract(int left, int right)
        {
            var difference = (long)left - right;
            return difference > int.MaxValue ? int.MaxValue : difference < int.MinValue ? int.MinValue : (int)difference;
        }

        private static int SaturatingMultiply(int left, int right)
        {
            var product = (long)left * right;
            return product > int.MaxValue ? int.MaxValue : product < int.MinValue ? int.MinValue : (int)product;
        }
    }
}
