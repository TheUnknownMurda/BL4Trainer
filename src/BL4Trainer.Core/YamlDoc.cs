using System.Globalization;
using YamlDotNet.Core;

namespace BL4Trainer.Core;

/// <summary>Une entrée « clé: valeur » ou un élément de liste « - ... » du YAML de sauvegarde.</summary>
public sealed class YNode
{
    public string? Key { get; internal set; }
    public bool IsSeqItem { get; init; }
    /// <summary>Ligne de la clé (ou du tiret pour un élément de liste).</summary>
    public int Line { get; init; }
    /// <summary>Colonne de la clé (ou du tiret pour un élément de liste).</summary>
    public int Column { get; init; }
    /// <summary>Valeur brute après « clé: » (ou valeur d'un élément de liste scalaire).</summary>
    public string Value { get; internal set; } = "";
    /// <summary>Fin du bloc (ligne exclue).</summary>
    public int End { get; internal set; }
    public YNode? Parent { get; init; }
    public List<YNode> Children { get; } = [];

    public IEnumerable<YNode> MapChildren => Children.Where(c => !c.IsSeqItem);
    public IEnumerable<YNode> Items => Children.Where(c => c.IsSeqItem);
    public YNode? Child(string key) => Children.FirstOrDefault(c => !c.IsSeqItem && c.Key == key);
}

/// <summary>
/// Éditeur YAML « chirurgical » pour les sauvegardes BL4 : seules les lignes touchées sont réécrites,
/// tout le reste du fichier reste identique à l'octet près (le jeu a son propre style YAML).
/// Chemins : segments séparés par « / », sélection d'élément de liste avec [champ=valeur] ou [index].
/// Exemple : state/experience/[type=Character]/level
/// </summary>
public sealed class YamlDoc
{
    readonly List<string> _lines;
    readonly bool _trailingNewline;

    public YNode Root { get; private set; }
    /// <summary>Lignes non vides qui ne sont ni une clé ni un élément de liste (0 attendu pour les sauvegardes BL4).</summary>
    public int UnparsedLines { get; private set; }
    public int LineCount => _lines.Count;

    public YamlDoc(string text)
    {
        _trailingNewline = text.EndsWith('\n');
        _lines = [.. (_trailingNewline ? text[..^1] : text).Split('\n')];
        Root = Parse();
    }

    public override string ToString() => string.Join('\n', _lines) + (_trailingNewline ? "\n" : "");

    // ---------------------------------------------------------------- lecture

    public YNode? Find(string path)
    {
        var cur = Root;
        if (path.Length == 0) return cur;
        foreach (var seg in path.Split('/'))
        {
            YNode? next;
            if (seg.Length >= 2 && seg[0] == '[' && seg[^1] == ']')
            {
                var sel = seg[1..^1];
                int eq = sel.IndexOf('=');
                if (eq < 0)
                    next = int.TryParse(sel, out var idx) ? cur.Items.ElementAtOrDefault(idx) : null;
                else
                {
                    var field = sel[..eq];
                    var want = sel[(eq + 1)..];
                    next = cur.Items.FirstOrDefault(it => it.Child(field) is { } f && Unquote(f.Value) == want);
                }
            }
            else next = cur.Child(seg);

            if (next is null) return null;
            cur = next;
        }
        return cur;
    }

    public string? GetString(string path) => Find(path) is { } n ? Unquote(n.Value) : null;

    public long? GetLong(string path) =>
        long.TryParse(GetString(path), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    // ---------------------------------------------------------------- écriture

    /// <summary>Remplace la valeur scalaire d'une entrée existante (le nombre de lignes ne change pas).</summary>
    public void SetValue(YNode node, string rawValue)
    {
        if (node.Key is null) throw new InvalidOperationException("Ce nœud n'a pas de clé.");
        if (node.Children.Count > 0) throw new InvalidOperationException($"« {node.Key} » contient des sous-éléments.");
        var line = _lines[node.Line];
        int colon = node.Column + node.Key.Length;
        _lines[node.Line] = line[..(colon + 1)] + " " + rawValue;
        node.Value = rawValue;
    }

    /// <summary>Définit une valeur ; crée la clé (et les parents simples manquants) si besoin.</summary>
    public void Set(string path, string rawValue)
    {
        if (Find(path) is { } node) { SetValue(node, rawValue); return; }
        int slash = path.LastIndexOf('/');
        var parent = slash < 0 ? Root : EnsureMap(path[..slash]);
        AppendChildren(parent, [$"{path[(slash + 1)..]}: {rawValue}"]);
    }

    /// <summary>Retourne le nœud au chemin donné, en créant les clés manquantes (pas les éléments de liste).</summary>
    public YNode EnsureMap(string path)
    {
        var cur = Root;
        var sofar = "";
        foreach (var seg in path.Split('/'))
        {
            sofar = sofar.Length == 0 ? seg : sofar + "/" + seg;
            var next = Find(sofar);
            if (next is null)
            {
                if (seg.StartsWith('[')) throw new InvalidOperationException($"Élément de liste introuvable : {sofar}");
                AppendChildren(cur, [seg + ": "]);
                next = Find(sofar) ?? throw new InvalidOperationException($"Création impossible : {sofar}");
            }
            cur = next;
        }
        return cur;
    }

    /// <summary>Ajoute des lignes à la fin du bloc d'un nœud, avec l'indentation de ses enfants.</summary>
    public void AppendChildren(YNode parent, IReadOnlyList<string> relativeLines)
    {
        if (parent != Root && parent.Children.Count == 0 && parent.Value.Trim().Length > 0)
            throw new InvalidOperationException($"« {parent.Key} » a déjà une valeur simple.");

        int indent = parent == Root ? 0
            : parent.MapChildren.FirstOrDefault() is { } first ? first.Column
            : parent.Column + 2;
        int at = parent == Root ? _lines.Count : parent.End;
        _lines.InsertRange(at, relativeLines.Select(l => new string(' ', indent) + l));
        Root = Parse();
    }

    /// <summary>Supprime une entrée et tout son bloc.</summary>
    public void Remove(YNode node)
    {
        if (node == Root) throw new InvalidOperationException("Impossible de supprimer la racine.");
        if (!node.IsSeqItem && node.Parent is { IsSeqItem: true } p && p.Line == node.Line)
            throw new InvalidOperationException("Impossible de supprimer la première clé d'un élément de liste.");
        _lines.RemoveRange(node.Line, node.End - node.Line);
        Root = Parse();
    }

    /// <summary>Renomme une clé (le nombre de lignes ne change pas).</summary>
    public void RenameKey(YNode node, string newKey)
    {
        if (node.Key is null) throw new InvalidOperationException("Ce nœud n'a pas de clé.");
        var line = _lines[node.Line];
        _lines[node.Line] = line[..node.Column] + newKey + line[(node.Column + node.Key.Length)..];
        node.Key = newKey;
    }

    // ---------------------------------------------------------------- utilitaires

    public static string Unquote(string raw)
    {
        var s = raw.Trim();
        if (s.Length >= 2 && s[0] == '\'' && s[^1] == '\'') return s[1..^1].Replace("''", "'");
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"') return s[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        return s;
    }

    public static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>Vérifie la syntaxe YAML complète (via YamlDotNet) sans rien réécrire.</summary>
    public static bool TryValidate(string text, out string? error)
    {
        try
        {
            var parser = new Parser(new StringReader(text));
            while (parser.MoveNext()) { }
            error = null;
            return true;
        }
        catch (YamlException ex)
        {
            error = $"ligne {ex.Start.Line}, colonne {ex.Start.Column} : {ex.InnerException?.Message ?? ex.Message}";
            return false;
        }
    }

    // ---------------------------------------------------------------- analyse

    YNode Parse()
    {
        var root = new YNode { Key = "", Line = -1, Column = -2, End = _lines.Count };
        var stack = new List<YNode> { root };
        int unparsed = 0;

        void Pop(int line, Func<YNode, bool> shouldPop)
        {
            while (stack.Count > 1 && shouldPop(stack[^1]))
            {
                stack[^1].End = line;
                stack.RemoveAt(stack.Count - 1);
            }
        }

        for (int i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i].TrimEnd('\r');
            int col = 0;
            while (col < line.Length && line[col] == ' ') col++;
            if (col == line.Length || line[col] == '#') continue;
            var content = line[col..];

            if (content == "-" || content.StartsWith("- ", StringComparison.Ordinal))
            {
                // Élément de liste : les listes BL4 sont « sans retrait » (tiret à la colonne de la clé parente).
                Pop(i, n => n.IsSeqItem ? n.Column >= col : n.Column > col);
                var parent = stack[^1];
                var item = new YNode { IsSeqItem = true, Line = i, Column = col, Parent = parent };
                parent.Children.Add(item);
                stack.Add(item);

                var rest = content.Length > 2 ? content[2..] : "";
                if (TrySplitKey(rest, out var k, out var v))
                {
                    var entry = new YNode { Key = k, Line = i, Column = col + 2, Value = v, Parent = item };
                    item.Children.Add(entry);
                    stack.Add(entry);
                }
                else item.Value = rest;
            }
            else if (TrySplitKey(content, out var k, out var v))
            {
                Pop(i, n => n.Column >= col);
                var parent = stack[^1];
                var entry = new YNode { Key = k, Line = i, Column = col, Value = v, Parent = parent };
                parent.Children.Add(entry);
                stack.Add(entry);
            }
            else unparsed++;
        }

        foreach (var n in stack) n.End = _lines.Count;
        UnparsedLines = unparsed;
        return root;
    }

    static bool TrySplitKey(string s, out string key, out string value)
    {
        key = value = "";
        if (s.Length == 0 || s[0] is '\'' or '"' or '[' or '{' or '!' or '&' or '*' or '#' or '|' or '>') return false;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != ':' || (i + 1 < s.Length && s[i + 1] != ' ')) continue;
            key = s[..i];
            value = i + 2 <= s.Length ? s[Math.Min(i + 2, s.Length)..] : "";
            return key.Length > 0;
        }
        return false;
    }
}
