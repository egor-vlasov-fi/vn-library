using System.Text;

namespace VNLibrary.Core.Steam;

public sealed class VdfException(string message) : Exception(message);

/// <summary>A node of Valve's text KeyValues format: either a string value or a set of children.</summary>
public sealed class VdfNode
{
    public string Key { get; }
    public string? Value { get; }
    public List<VdfNode> Children { get; } = new();

    public VdfNode(string key, string? value = null) { Key = key; Value = value; }

    public bool IsObject => Value is null;

    /// <summary>Case-insensitive child lookup (Steam is inconsistent about key casing). The last duplicate wins.</summary>
    public VdfNode? this[string key]
    {
        get
        {
            for (int i = Children.Count - 1; i >= 0; i--)
                if (string.Equals(Children[i].Key, key, StringComparison.OrdinalIgnoreCase))
                    return Children[i];
            return null;
        }
    }

    public string? GetString(string key) => this[key]?.Value;
}

/// <summary>Tolerant parser for text VDF/ACF files (libraryfolders.vdf, appmanifest_*.acf).</summary>
public static class VdfParser
{
    public static VdfNode ParseFile(string path)
    {
        // Read-only, and tolerate Steam holding the file open for writing.
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Parses a document and returns a synthetic root whose children are the top-level keys.</summary>
    public static VdfNode Parse(string text)
    {
        var tokenizer = new Tokenizer(text);
        var root = new VdfNode("");
        var stack = new Stack<VdfNode>();
        stack.Push(root);

        while (true)
        {
            var tok = tokenizer.Next();
            if (tok.Kind == TokKind.End) break;
            if (tok.Kind == TokKind.Close)
            {
                if (stack.Count == 1) throw new VdfException($"Unexpected '}}' at line {tok.Line}.");
                stack.Pop();
                continue;
            }
            if (tok.Kind == TokKind.Open) throw new VdfException($"Unexpected '{{' without a key at line {tok.Line}.");

            var key = tok.Text;
            var next = tokenizer.Next();
            if (next.Kind == TokKind.Conditional) next = tokenizer.Next();
            switch (next.Kind)
            {
                case TokKind.String:
                    stack.Peek().Children.Add(new VdfNode(key, next.Text));
                    tokenizer.SkipConditional();
                    break;
                case TokKind.Open:
                    var node = new VdfNode(key);
                    stack.Peek().Children.Add(node);
                    stack.Push(node);
                    break;
                case TokKind.End:
                    throw new VdfException($"Unexpected end of file after key \"{key}\".");
                default:
                    throw new VdfException($"Unexpected '}}' after key \"{key}\" at line {next.Line}.");
            }
        }
        if (stack.Count != 1) throw new VdfException("Unexpected end of file: missing '}'.");
        return root;
    }

    private enum TokKind { String, Open, Close, Conditional, End }
    private readonly record struct Token(TokKind Kind, string Text, int Line);

    private sealed class Tokenizer(string s)
    {
        private int _i;
        private int _line = 1;

        public void SkipConditional()
        {
            int save = _i, saveLine = _line;
            var t = Next();
            if (t.Kind != TokKind.Conditional) { _i = save; _line = saveLine; }
        }

        public Token Next()
        {
            SkipTrivia();
            if (_i >= s.Length) return new Token(TokKind.End, "", _line);
            char c = s[_i];
            if (c == '{') { _i++; return new Token(TokKind.Open, "{", _line); }
            if (c == '}') { _i++; return new Token(TokKind.Close, "}", _line); }
            if (c == '[')
            {
                int end = s.IndexOf(']', _i);
                if (end < 0) throw new VdfException($"Unterminated conditional at line {_line}.");
                _i = end + 1;
                return new Token(TokKind.Conditional, "", _line);
            }
            if (c == '"') return ReadQuoted();
            return ReadBare();
        }

        private void SkipTrivia()
        {
            while (_i < s.Length)
            {
                char c = s[_i];
                if (c == '\n') { _line++; _i++; }
                else if (char.IsWhiteSpace(c) || c == '﻿') _i++;
                else if (c == '/' && _i + 1 < s.Length && s[_i + 1] == '/')
                {
                    while (_i < s.Length && s[_i] != '\n') _i++;
                }
                else break;
            }
        }

        private Token ReadQuoted()
        {
            int startLine = _line;
            _i++; // opening quote
            var sb = new StringBuilder();
            while (true)
            {
                if (_i >= s.Length) throw new VdfException($"Unterminated string starting at line {startLine}.");
                char c = s[_i++];
                if (c == '"') break;
                if (c == '\n') _line++;
                if (c == '\\' && _i < s.Length)
                {
                    char e = s[_i++];
                    sb.Append(e switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '\\' => '\\', '"' => '"', _ => e });
                    if (e is not ('n' or 't' or 'r' or '\\' or '"')) sb.Insert(sb.Length - 1, '\\');
                    continue;
                }
                sb.Append(c);
            }
            return new Token(TokKind.String, sb.ToString(), startLine);
        }

        private Token ReadBare()
        {
            int start = _i;
            while (_i < s.Length && !char.IsWhiteSpace(s[_i]) && s[_i] is not ('{' or '}' or '"')) _i++;
            return new Token(TokKind.String, s[start.._i], _line);
        }
    }
}
