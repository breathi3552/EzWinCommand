using System.Text.Json;
using System.Text.RegularExpressions;

namespace EzWin.Desktop.Renderer;

public static class StatePathResolver
{
    private static readonly Regex StateTemplateRegex = new(@"\$state(\.[a-zA-Z0-9_]+)+", RegexOptions.Compiled);

    public static object? ResolveValue(string path, JsonElement state)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        // Check if this is a condition expression (e.g. contains comparison/logic operators, or negation prefix)
        if (IsConditionExpression(path))
        {
            return EvaluateCondition(state, path);
        }

        return ResolveRawPath(path, state);
    }

    public static object? ResolveRawPath(string path, JsonElement state)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var normalizedPath = path.Trim();
        if (!normalizedPath.StartsWith("$state"))
        {
            return path;
        }

        var segments = normalizedPath.Split('.', StringSplitOptions.RemoveEmptyEntries);
        // segments[0] is "$state"
        var current = state;

        for (int i = 1; i < segments.Length; i++)
        {
            var propName = segments[i];
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(propName, out var next))
            {
                current = next;
            }
            else
            {
                return null;
            }
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.TryGetInt64(out var l) ? l : current.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => current
        };
    }

    public static bool EvaluateCondition(JsonElement? state, string? expression, bool defaultValue = true)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return defaultValue;
        }

        var expr = expression.Trim();
        if (expr.Length == 0)
        {
            return defaultValue;
        }

        return EvaluateOrExpression(expr, state ?? default);
    }

    private static bool IsConditionExpression(string expr)
    {
        if (string.IsNullOrWhiteSpace(expr)) return false;
        var trimmed = expr.Trim();
        if (trimmed.StartsWith("!")) return true;
        if (trimmed.Contains("==") || trimmed.Contains("!=") ||
            trimmed.Contains(">=") || trimmed.Contains("<=") ||
            trimmed.Contains("&&") || trimmed.Contains("||"))
        {
            return true;
        }
        if (trimmed.Contains('>') || trimmed.Contains('<'))
        {
            return true;
        }
        return false;
    }

    private static bool EvaluateOrExpression(string expr, JsonElement state)
    {
        var terms = SplitTopLevel(expr, "||");
        if (terms.Count > 1)
        {
            foreach (var term in terms)
            {
                if (EvaluateAndExpression(term, state))
                {
                    return true;
                }
            }
            return false;
        }

        return EvaluateAndExpression(expr, state);
    }

    private static bool EvaluateAndExpression(string expr, JsonElement state)
    {
        var terms = SplitTopLevel(expr, "&&");
        if (terms.Count > 1)
        {
            foreach (var term in terms)
            {
                if (!EvaluateUnaryOrBinary(term, state))
                {
                    return false;
                }
            }
            return true;
        }

        return EvaluateUnaryOrBinary(expr, state);
    }

    private static bool EvaluateUnaryOrBinary(string expr, JsonElement state)
    {
        var trimmed = expr.Trim();
        if (trimmed.Length == 0) return true;

        if (trimmed.StartsWith("(") && trimmed.EndsWith(")") && IsEnclosedByParens(trimmed))
        {
            return EvaluateOrExpression(trimmed.Substring(1, trimmed.Length - 2), state);
        }

        if (trimmed.StartsWith("!"))
        {
            var inner = trimmed.Substring(1).Trim();
            // Handle negated expression
            return !EvaluateUnaryOrBinary(inner, state);
        }

        // Check for binary comparison operators in order of multi-char first
        string[] ops = { "==", "!=", ">=", "<=", ">", "<" };
        foreach (var op in ops)
        {
            var opIndex = FindOperatorIndex(trimmed, op);
            if (opIndex >= 0)
            {
                var leftRaw = trimmed.Substring(0, opIndex).Trim();
                var rightRaw = trimmed.Substring(opIndex + op.Length).Trim();

                var leftVal = EvaluateOperand(leftRaw, state);
                var rightVal = EvaluateOperand(rightRaw, state);

                return CompareValues(leftVal, rightVal, op);
            }
        }

        // Single operand: truthiness check
        var singleVal = EvaluateOperand(trimmed, state);
        return IsTruthy(singleVal);
    }

    private static int FindOperatorIndex(string expr, string op)
    {
        bool inSingleQuote = false;
        bool inDoubleQuote = false;
        int parenDepth = 0;

        for (int i = 0; i <= expr.Length - op.Length; i++)
        {
            char c = expr[i];
            if (c == '\'' && !inDoubleQuote)
            {
                inSingleQuote = !inSingleQuote;
                continue;
            }
            if (c == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
                continue;
            }
            if (inSingleQuote || inDoubleQuote)
            {
                continue;
            }

            if (c == '(') parenDepth++;
            else if (c == ')') parenDepth--;

            if (parenDepth == 0 && expr.Substring(i, op.Length) == op)
            {
                // Ensure '>' or '<' is not part of '>=' or '<='
                if ((op == ">" || op == "<") && i + 1 < expr.Length && expr[i + 1] == '=')
                {
                    continue;
                }
                // Ensure '!' is not part of '!='
                if (op == "!" && i + 1 < expr.Length && expr[i + 1] == '=')
                {
                    continue;
                }
                return i;
            }
        }
        return -1;
    }

    private static List<string> SplitTopLevel(string expr, string delimiter)
    {
        var result = new List<string>();
        bool inSingleQuote = false;
        bool inDoubleQuote = false;
        int parenDepth = 0;
        int lastIndex = 0;

        for (int i = 0; i <= expr.Length - delimiter.Length; i++)
        {
            char c = expr[i];
            if (c == '\'' && !inDoubleQuote)
            {
                inSingleQuote = !inSingleQuote;
                continue;
            }
            if (c == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
                continue;
            }
            if (inSingleQuote || inDoubleQuote)
            {
                continue;
            }

            if (c == '(') parenDepth++;
            else if (c == ')') parenDepth--;

            if (parenDepth == 0 && expr.Substring(i, delimiter.Length) == delimiter)
            {
                result.Add(expr.Substring(lastIndex, i - lastIndex).Trim());
                lastIndex = i + delimiter.Length;
                i += delimiter.Length - 1;
            }
        }

        if (lastIndex < expr.Length)
        {
            result.Add(expr.Substring(lastIndex).Trim());
        }

        return result;
    }

    private static bool IsEnclosedByParens(string expr)
    {
        if (!expr.StartsWith("(") || !expr.EndsWith(")")) return false;
        int depth = 0;
        for (int i = 0; i < expr.Length - 1; i++)
        {
            if (expr[i] == '(') depth++;
            else if (expr[i] == ')') depth--;
            if (depth == 0) return false;
        }
        return true;
    }

    private static object? EvaluateOperand(string operand, JsonElement state)
    {
        var trimmed = operand.Trim();
        if (trimmed.Length == 0) return null;

        // String literals
        if ((trimmed.StartsWith("'") && trimmed.EndsWith("'")) ||
            (trimmed.StartsWith("\"") && trimmed.EndsWith("\"")))
        {
            return trimmed.Substring(1, trimmed.Length - 2);
        }

        // Null literal
        if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Boolean literals
        if (bool.TryParse(trimmed, out var boolVal))
        {
            return boolVal;
        }

        // Numeric literals
        if (long.TryParse(trimmed, out var longVal))
        {
            return longVal;
        }
        if (double.TryParse(trimmed, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var dblVal))
        {
            return dblVal;
        }

        // State path resolution: handle $state.xxx or shorthand xxx
        var path = trimmed.StartsWith("$state") ? trimmed : $"$state.{trimmed}";
        return ResolveRawPath(path, state);
    }

    private static bool CompareValues(object? left, object? right, string op)
    {
        if (op == "==")
        {
            return AreEqual(left, right);
        }
        if (op == "!=")
        {
            return !AreEqual(left, right);
        }

        // Numeric comparisons
        if (TryConvertToDouble(left, out var dLeft) && TryConvertToDouble(right, out var dRight))
        {
            return op switch
            {
                ">" => dLeft > dRight,
                "<" => dLeft < dRight,
                ">=" => dLeft >= dRight,
                "<=" => dLeft <= dRight,
                _ => false
            };
        }

        // Fallback string comparisons for relational operators
        var sLeft = left?.ToString() ?? string.Empty;
        var sRight = right?.ToString() ?? string.Empty;
        var cmp = string.Compare(sLeft, sRight, StringComparison.Ordinal);

        return op switch
        {
            ">" => cmp > 0,
            "<" => cmp < 0,
            ">=" => cmp >= 0,
            "<=" => cmp <= 0,
            _ => false
        };
    }

    private static bool AreEqual(object? left, object? right)
    {
        if (left == null && right == null) return true;
        if (left == null || right == null) return false;

        if (TryConvertToDouble(left, out var dLeft) && TryConvertToDouble(right, out var dRight))
        {
            return Math.Abs(dLeft - dRight) < 1e-9;
        }

        if (left is bool bLeft && (right is bool || bool.TryParse(right.ToString(), out _)))
        {
            if (right is bool bRight) return bLeft == bRight;
            if (bool.TryParse(right.ToString(), out var parsedRightBool)) return bLeft == parsedRightBool;
        }

        return string.Equals(left.ToString(), right.ToString(), StringComparison.Ordinal);
    }

    private static bool TryConvertToDouble(object? val, out double result)
    {
        result = 0.0;
        if (val == null || val is bool) return false;

        if (val is double d) { result = d; return true; }
        if (val is float f) { result = f; return true; }
        if (val is int i) { result = i; return true; }
        if (val is long l) { result = l; return true; }
        if (val is decimal dec) { result = (double)dec; return true; }

        return double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out result);
    }

    private static bool IsTruthy(object? val)
    {
        if (val == null) return false;
        if (val is bool b) return b;
        if (val is string s)
        {
            return !string.IsNullOrWhiteSpace(s) && !string.Equals(s, "false", StringComparison.OrdinalIgnoreCase) && s != "0";
        }
        if (TryConvertToDouble(val, out var num))
        {
            return Math.Abs(num) > 1e-9;
        }
        if (val is JsonElement elem)
        {
            return elem.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => false,
                JsonValueKind.Undefined => false,
                JsonValueKind.Number => elem.TryGetDouble(out var d) && Math.Abs(d) > 1e-9,
                JsonValueKind.String => !string.IsNullOrWhiteSpace(elem.GetString()) && elem.GetString() != "false" && elem.GetString() != "0",
                JsonValueKind.Array => elem.GetArrayLength() > 0,
                JsonValueKind.Object => true,
                _ => true
            };
        }
        return true;
    }

    public static string ResolveTemplate(string template, JsonElement state)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains("$state"))
        {
            return template;
        }

        return StateTemplateRegex.Replace(template, match =>
        {
            var val = ResolveValue(match.Value, state);
            return val?.ToString() ?? string.Empty;
        });
    }

    public static string ResolveString(string? templateOrPath, JsonElement state)
    {
        if (string.IsNullOrEmpty(templateOrPath))
        {
            return string.Empty;
        }

        if (templateOrPath.StartsWith("$state.") && !templateOrPath.Contains(' '))
        {
            var val = ResolveValue(templateOrPath, state);
            return val?.ToString() ?? string.Empty;
        }

        return ResolveTemplate(templateOrPath, state);
    }

    public static string? ResolveResourceUrl(string? source, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        var trimmed = source.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        var cleanBase = (baseUrl ?? string.Empty).TrimEnd('/');
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (trimmed.StartsWith("/api/v3/resources/", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrEmpty(cleanBase) ? trimmed : $"{cleanBase}{trimmed}";
        }

        if (trimmed.StartsWith("api/v3/resources/", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrEmpty(cleanBase) ? $"/{trimmed}" : $"{cleanBase}/{trimmed}";
        }

        // Direct hash or relative resource
        return string.IsNullOrEmpty(cleanBase)
            ? $"/api/v3/resources/{trimmed}"
            : $"{cleanBase}/api/v3/resources/{trimmed}";
    }
}
