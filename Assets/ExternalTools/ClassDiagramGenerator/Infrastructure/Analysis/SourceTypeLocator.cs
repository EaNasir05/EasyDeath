using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ClassDiagramGenerator.Infrastructure.Analysis
{
    /// <summary>A type declared in a source file, named the way reflection names it.</summary>
    public sealed class DeclaredType
    {
        /// <summary>"Game.Shop+Receipt", "Game.Repository`1": what Assembly.GetType expects.</summary>
        public string MetadataName;
        public string Name;
        public string Namespace;
        public string Keyword;
        public int Line;
        public string Summary;
    }

    /// <summary>
    /// Finds which types a C# file declares, and where. Only the declarations are read (namespaces, nesting,
    /// generic arity): members and links come from the compiled types, so this never has to understand code.
    /// Comments, strings and preprocessor lines are skipped so they cannot fool it.
    /// </summary>
    public static class SourceTypeLocator
    {
        private enum TokenKind { Identifier, Symbol }

        private readonly struct Token
        {
            public readonly TokenKind Kind;
            public readonly string Text;
            public readonly int Line;
            public readonly string Doc;

            public Token(TokenKind kind, string text, int line, string doc)
            {
                Kind = kind;
                Text = text;
                Line = line;
                Doc = doc;
            }

            public bool Is(string text) => Text == text;
        }

        private enum ScopeKind { Namespace, Type, Block }

        private sealed class Scope
        {
            public ScopeKind Kind;
            public string Name; // namespace name, or the type's metadata segment ("Repository`1")
        }

        private static readonly HashSet<string> TypeKeywords = new() { "class", "struct", "interface", "enum", "record" };

        // A declaration keyword right after one of these is a generic constraint ("where T : class"), not a type.
        private static readonly HashSet<string> ConstraintLeaders = new() { ":", ",", "<", "(", "." };

        private static readonly Regex XmlTag = new(@"<[^>]+>", RegexOptions.Compiled);

        public static List<DeclaredType> Locate(string source)
        {
            var result = new List<DeclaredType>();
            if (string.IsNullOrEmpty(source))
                return result;

            var tokens = Tokenize(source);
            var scopes = new List<Scope>();
            string fileNamespace = string.Empty;

            string pendingNamespace = null;
            DeclaredType pendingType = null;
            string pendingSegment = null;

            for (int i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];

                if (token.Kind == TokenKind.Identifier && token.Is("namespace"))
                {
                    pendingNamespace = ReadQualifiedName(tokens, ref i);
                    continue;
                }

                if (token.Kind == TokenKind.Identifier && TypeKeywords.Contains(token.Text) && CanDeclareType(scopes))
                {
                    var previous = i > 0 ? tokens[i - 1] : default;
                    if (previous.Text != null && ConstraintLeaders.Contains(previous.Text))
                        continue;

                    int next = i + 1;
                    string keyword = token.Text;

                    if (keyword == "record")
                    {
                        // "record Foo", "record class Foo", "record struct Foo"; anything else is a member named record.
                        if (next < tokens.Count && (tokens[next].Is("class") || tokens[next].Is("struct")))
                            next++;
                    }

                    if (next >= tokens.Count || tokens[next].Kind != TokenKind.Identifier || tokens[next].Is("where"))
                        continue;

                    string name = tokens[next].Text;
                    int arity = 0;
                    int after = next + 1;

                    if (after < tokens.Count && tokens[after].Is("<"))
                        arity = ReadArity(tokens, ref after);

                    pendingType = new DeclaredType
                    {
                        Name = name,
                        Keyword = keyword,
                        Line = token.Line,
                        Summary = CleanSummary(FirstDoc(tokens, i))
                    };
                    pendingSegment = arity > 0 ? $"{name}`{arity}" : name;
                    i = after - 1;
                    continue;
                }

                if (token.Kind != TokenKind.Symbol)
                    continue;

                if (token.Is("{"))
                {
                    if (pendingType != null)
                    {
                        Complete(pendingType, pendingSegment, scopes, fileNamespace, result);
                        scopes.Add(new Scope { Kind = ScopeKind.Type, Name = pendingSegment });
                        pendingType = null;
                    }
                    else if (pendingNamespace != null)
                    {
                        scopes.Add(new Scope { Kind = ScopeKind.Namespace, Name = pendingNamespace });
                        pendingNamespace = null;
                    }
                    else
                    {
                        scopes.Add(new Scope { Kind = ScopeKind.Block });
                    }
                }
                else if (token.Is("}"))
                {
                    if (scopes.Count > 0)
                        scopes.RemoveAt(scopes.Count - 1);
                }
                else if (token.Is(";"))
                {
                    if (pendingType != null)
                    {
                        // Positional record without a body: "public record Score(int Value);"
                        Complete(pendingType, pendingSegment, scopes, fileNamespace, result);
                        pendingType = null;
                    }
                    else if (pendingNamespace != null)
                    {
                        // File-scoped namespace: "namespace Game.Core;"
                        fileNamespace = pendingNamespace;
                        pendingNamespace = null;
                    }
                }
            }

            return result;
        }

        private static bool CanDeclareType(List<Scope> scopes)
        {
            // Types live in namespaces and other types, never inside a method body or an initializer.
            return scopes.Count == 0 || scopes[scopes.Count - 1].Kind != ScopeKind.Block;
        }

        private static void Complete(DeclaredType type, string segment, List<Scope> scopes, string fileNamespace, List<DeclaredType> result)
        {
            var namespaces = new List<string>();
            if (fileNamespace.Length > 0)
                namespaces.Add(fileNamespace);

            var outerTypes = new List<string>();
            foreach (var scope in scopes)
            {
                if (scope.Kind == ScopeKind.Namespace)
                    namespaces.Add(scope.Name);
                else if (scope.Kind == ScopeKind.Type)
                    outerTypes.Add(scope.Name);
            }

            type.Namespace = string.Join(".", namespaces);
            outerTypes.Add(segment);
            string typePath = string.Join("+", outerTypes);
            type.MetadataName = type.Namespace.Length > 0 ? $"{type.Namespace}.{typePath}" : typePath;
            result.Add(type);
        }

        private static string ReadQualifiedName(List<Token> tokens, ref int index)
        {
            var sb = new StringBuilder();
            int i = index + 1;

            while (i < tokens.Count && tokens[i].Kind == TokenKind.Identifier)
            {
                sb.Append(tokens[i].Text);
                if (i + 1 < tokens.Count && tokens[i + 1].Is("."))
                {
                    sb.Append('.');
                    i += 2;
                }
                else
                {
                    i++;
                    break;
                }
            }

            index = i - 1;
            return sb.ToString();
        }

        /// <summary>Counts the type parameters of "&lt;T, U&gt;", leaving <paramref name="index"/> after the closing "&gt;".</summary>
        private static int ReadArity(List<Token> tokens, ref int index)
        {
            int depth = 0;
            int commas = 0;

            for (; index < tokens.Count; index++)
            {
                string text = tokens[index].Text;
                if (text == "<")
                {
                    depth++;
                }
                else if (text == ">")
                {
                    depth--;
                    if (depth == 0)
                    {
                        index++;
                        return commas + 1;
                    }
                }
                else if (text == "," && depth == 1)
                {
                    commas++;
                }
                else if (text == "{" || text == ";")
                {
                    break;
                }
            }

            return commas + 1;
        }

        /// <summary>The doc comment above a declaration, skipping the attributes and modifiers before the keyword.</summary>
        private static string FirstDoc(List<Token> tokens, int keywordIndex)
        {
            string doc = tokens[keywordIndex].Doc;
            for (int i = keywordIndex - 1; i >= 0; i--)
            {
                string text = tokens[i].Text;
                if (text == ";" || text == "{" || text == "}")
                    break;

                if (!string.IsNullOrEmpty(tokens[i].Doc))
                    doc = tokens[i].Doc;
            }

            return doc;
        }

        private static string CleanSummary(string doc)
        {
            if (string.IsNullOrWhiteSpace(doc))
                return string.Empty;

            string text = doc;
            int start = text.IndexOf("<summary>", StringComparison.Ordinal);
            int end = text.IndexOf("</summary>", StringComparison.Ordinal);
            if (start >= 0 && end > start)
                text = text.Substring(start + 9, end - start - 9);

            text = XmlTag.Replace(text, string.Empty);
            return Regex.Replace(text, @"\s+", " ").Trim();
        }

        // ---------- Tokenizer ----------

        private static List<Token> Tokenize(string source)
        {
            var tokens = new List<Token>();
            var doc = new StringBuilder();
            int line = 1;
            int i = 0;
            int length = source.Length;
            bool lineStart = true;

            while (i < length)
            {
                char c = source[i];

                if (c == '\n')
                {
                    line++;
                    i++;
                    lineStart = true;
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                // Preprocessor line (#if, #region...): ignored, the code on both sides is read as is.
                if (c == '#' && lineStart)
                {
                    while (i < length && source[i] != '\n')
                        i++;
                    continue;
                }

                lineStart = false;

                if (c == '/' && i + 1 < length && source[i + 1] == '/')
                {
                    bool isDoc = i + 2 < length && source[i + 2] == '/';
                    int start = i + (isDoc ? 3 : 2);
                    while (i < length && source[i] != '\n')
                        i++;

                    if (isDoc)
                        doc.Append(source, start, i - start).Append(' ');
                    continue;
                }

                if (c == '/' && i + 1 < length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i < length && !(source[i] == '*' && i + 1 < length && source[i + 1] == '/'))
                    {
                        if (source[i] == '\n')
                            line++;
                        i++;
                    }
                    i += 2;
                    continue;
                }

                if (c == '"' || ((c == '@' || c == '$') && i + 1 < length && (source[i + 1] == '"' || source[i + 1] == '@' || source[i + 1] == '$')))
                {
                    i = SkipString(source, i, ref line);
                    continue;
                }

                if (c == '\'')
                {
                    i = SkipCharLiteral(source, i);
                    continue;
                }

                if (char.IsLetter(c) || c == '_' || c == '@')
                {
                    int start = c == '@' ? i + 1 : i;
                    i = start;
                    while (i < length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;

                    tokens.Add(new Token(TokenKind.Identifier, source.Substring(start, i - start), line, TakeDoc(doc)));
                    continue;
                }

                if (char.IsDigit(c))
                {
                    while (i < length && (char.IsLetterOrDigit(source[i]) || source[i] == '.' || source[i] == '_'))
                        i++;
                    continue;
                }

                tokens.Add(new Token(TokenKind.Symbol, c.ToString(), line, c == '[' ? TakeDoc(doc) : ClearDoc(doc, c)));
                i++;
            }

            return tokens;
        }

        private static string TakeDoc(StringBuilder doc)
        {
            if (doc.Length == 0)
                return null;

            string text = doc.ToString();
            doc.Clear();
            return text;
        }

        private static string ClearDoc(StringBuilder doc, char symbol)
        {
            // A doc comment only belongs to the next declaration; any other code in between drops it.
            if (symbol == ';' || symbol == '{' || symbol == '}')
                doc.Clear();
            return null;
        }

        /// <summary>Skips a string literal ("...", @"...", $"...", $@"..."), interpolation holes included.</summary>
        private static int SkipString(string source, int i, ref int line)
        {
            bool verbatim = false;
            bool interpolated = false;

            while (i < source.Length && source[i] != '"')
            {
                if (source[i] == '@')
                    verbatim = true;
                else if (source[i] == '$')
                    interpolated = true;
                i++;
            }

            i++; // opening quote

            while (i < source.Length)
            {
                char c = source[i];

                if (c == '\n')
                    line++;

                if (!verbatim && c == '\\')
                {
                    i += 2;
                    continue;
                }

                if (c == '"')
                {
                    if (verbatim && i + 1 < source.Length && source[i + 1] == '"')
                    {
                        i += 2;
                        continue;
                    }

                    return i + 1;
                }

                if (interpolated && c == '{')
                {
                    if (i + 1 < source.Length && source[i + 1] == '{')
                    {
                        i += 2;
                        continue;
                    }

                    i = SkipInterpolationHole(source, i + 1, ref line);
                    continue;
                }

                i++;
            }

            return i;
        }

        private static int SkipInterpolationHole(string source, int i, ref int line)
        {
            int depth = 1;
            while (i < source.Length && depth > 0)
            {
                char c = source[i];
                if (c == '\n')
                    line++;

                if (c == '"' || ((c == '@' || c == '$') && i + 1 < source.Length && source[i + 1] == '"'))
                {
                    i = SkipString(source, i, ref line);
                    continue;
                }

                if (c == '\'')
                {
                    i = SkipCharLiteral(source, i);
                    continue;
                }

                if (c == '{')
                    depth++;
                else if (c == '}')
                    depth--;

                i++;
            }

            return i;
        }

        private static int SkipCharLiteral(string source, int i)
        {
            i++; // opening quote
            while (i < source.Length && source[i] != '\'' && source[i] != '\n')
                i += source[i] == '\\' ? 2 : 1;
            return i + 1;
        }
    }
}
