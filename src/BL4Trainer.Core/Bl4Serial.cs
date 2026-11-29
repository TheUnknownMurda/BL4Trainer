using System.Numerics;

namespace BL4Trainer.Core;

/// <summary>Référence de pièce dans un code d'objet : {index} (pièce du type) ou {catégorie:index} (pièce partagée).</summary>
public readonly record struct PartRef(int Index, int? Category = null)
{
    public override string ToString() => Category is { } c ? $"{{{c}:{Index}}}" : $"{{{Index}}}";
}

public enum TokenKind { Separator, Comma, VarInt, VarBit, Part, PartValue, PartList }

/// <summary>Jeton d'un code d'objet, avec son encodage exact (pour un aller-retour à l'identique).</summary>
public sealed record SerialToken(TokenKind Kind, int Value = 0, int Value2 = 0, IReadOnlyList<SerialToken>? Items = null)
{
    public bool IsNumber => Kind is TokenKind.VarInt or TokenKind.VarBit;

    public override string ToString() => Kind switch
    {
        TokenKind.Separator => "|",
        TokenKind.Comma => ",",
        TokenKind.VarInt => Value.ToString(),
        TokenKind.VarBit => Value.ToString(),
        TokenKind.Part => $"{{{Value}}}",
        TokenKind.PartValue => $"{{{Value}:{Value2}}}",
        TokenKind.PartList => $"{{{Value}:[{string.Join(' ', Items ?? [])}]}}",
        _ => "?",
    };
}

public sealed class DecodedSerial
{
    public List<SerialToken> Tokens { get; } = [];
    /// <summary>Vrai si tout le flux a été compris (aucune donnée inconnue).</summary>
    public bool Complete { get; set; }

    IEnumerable<SerialToken> Numbers => Tokens.TakeWhile(t => t.Kind is not (TokenKind.Part or TokenKind.PartValue or TokenKind.PartList)).Where(t => t.IsNumber);

    /// <summary>En-tête d'un objet : type, 0, 1, niveau | 2, graine ||</summary>
    public int TypeIndex => Numbers.FirstOrDefault()?.Value ?? -1;
    public int Level => Numbers.ElementAtOrDefault(3)?.Value ?? 0;

    /// <summary>Pièces simples et partagées (les listes, propres aux non-armes, sont ignorées ici).</summary>
    public List<PartRef> Parts => Tokens
        .Where(t => t.Kind is TokenKind.Part or TokenKind.PartValue)
        .Select(t => t.Kind == TokenKind.Part ? new PartRef(t.Value) : new PartRef(t.Value2, t.Value))
        .ToList();

    public override string ToString() => string.Join(' ', Tokens);
}

/// <summary>
/// Codes d'objets de Borderlands 4 (« @Ug… ») :
/// « @U » + Base85 (alphabet maison) d'un flux de bits lu bit de poids faible en premier.
/// Le flux commence par 0010000, puis des jetons : 00 « | », 01 « , », 100 VARINT, 110 VARBIT, 101 pièce.
/// VARINT = blocs de 4 bits + 1 bit de continuation ; VARBIT = longueur sur 5 bits puis la valeur.
/// Pièce = VARINT index puis 010 ({index}), 1 + VARINT + 000 ({index:valeur}) ou 001 + jetons + 00 ({index:[…]}).
/// Fin : 00 puis des zéros jusqu'à l'octet. Vérifié à l'identique sur 97 objets de vraies sauvegardes.
/// </summary>
public static class Bl4Serial
{
    const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz!#$%&()*+-;<=>?@^_`{/}~";
    static readonly bool[] Magic = [false, false, true, false, false, false, false];

    // ---------------------------------------------------------------- Base85

    static byte[]? FromBase85(string s)
    {
        var bytes = new List<byte>(s.Length);
        for (int i = 0; i < s.Length; i += 5)
        {
            int n = Math.Min(5, s.Length - i);
            ulong v = 0;
            for (int k = 0; k < 5; k++)
            {
                int c = k < n ? Alphabet.IndexOf(s[i + k]) : 84;
                if (c < 0) return null;
                v = v * 85 + (ulong)c;
            }
            v &= 0xFFFFFFFF;
            int take = n == 5 ? 4 : n - 1;
            for (int k = 0; k < take; k++) bytes.Add((byte)(v >> (24 - 8 * k)));
        }
        return [.. bytes];
    }

    static string ToBase85(byte[] data)
    {
        var sb = new System.Text.StringBuilder();
        Span<char> chars = stackalloc char[5];
        for (int i = 0; i < data.Length; i += 4)
        {
            int n = Math.Min(4, data.Length - i);
            ulong v = 0;
            for (int k = 0; k < 4; k++) v = (v << 8) | (k < n ? data[i + k] : (byte)0);
            for (int k = 4; k >= 0; k--) { chars[k] = Alphabet[(int)(v % 85)]; v /= 85; }
            sb.Append(chars[..(n + 1)]);
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- bits

    sealed class Reader(bool[] bits)
    {
        int _pos;
        public int Left => bits.Length - _pos;
        public bool RestIsZero() { for (int i = _pos; i < bits.Length; i++) if (bits[i]) return false; return true; }
        public bool Bit() => _pos < bits.Length ? bits[_pos++] : throw new EndOfStreamException();
        public string Code(int n) { var c = new char[n]; for (int i = 0; i < n; i++) c[i] = Bit() ? '1' : '0'; return new string(c); }
        public int Num(int n) { int v = 0; for (int i = 0; i < n; i++) if (Bit()) v |= 1 << i; return v; }
        public int VarInt()
        {
            int v = 0;
            for (int shift = 0; shift < 32; shift += 4)
            {
                v |= Num(4) << shift;
                if (!Bit()) break;
            }
            return v;
        }
        public int VarBit() { int n = Num(5); return n == 0 ? 0 : Num(n); }
    }

    sealed class Writer
    {
        readonly List<bool> _bits = [];
        public void Code(string code) { foreach (var c in code) _bits.Add(c == '1'); }
        public void Num(int v, int n) { for (int i = 0; i < n; i++) _bits.Add(((v >> i) & 1) != 0); }
        public void VarInt(int v)
        {
            do
            {
                Num(v & 0xF, 4);
                v >>>= 4;
                _bits.Add(v != 0);
            } while (v != 0);
        }
        public void VarBit(int v) { int n = 32 - BitOperations.LeadingZeroCount((uint)v); Num(n, 5); Num(v, n); }

        public byte[] ToBytes()
        {
            var bytes = new byte[(_bits.Count + 7) / 8];
            for (int i = 0; i < _bits.Count; i++) if (_bits[i]) bytes[i / 8] |= (byte)(1 << (i % 8));
            return bytes;
        }
    }

    /// <summary>Nombre d'en-tête : VARBIT seulement s'il est strictement plus court que VARINT (comme le jeu).</summary>
    public static SerialToken Number(int v)
    {
        int bitLen = Math.Max(1, 32 - BitOperations.LeadingZeroCount((uint)v));
        int varint = 5 * ((bitLen + 3) / 4), varbit = 5 + (v == 0 ? 0 : bitLen);
        return new SerialToken(varbit < varint ? TokenKind.VarBit : TokenKind.VarInt, v);
    }

    // ---------------------------------------------------------------- API

    public static DecodedSerial? TryDecode(string serial)
    {
        if (serial.Length < 4 || !serial.StartsWith("@U", StringComparison.Ordinal)) return null;
        var data = FromBase85(serial[2..]);
        if (data is null) return null;
        var bits = new bool[data.Length * 8];
        for (int i = 0; i < bits.Length; i++) bits[i] = ((data[i / 8] >> (i % 8)) & 1) != 0;
        var r = new Reader(bits);
        var result = new DecodedSerial();
        try
        {
            for (int i = 0; i < Magic.Length; i++) if (r.Bit() != Magic[i]) return null;
            while (r.Left > 0)
            {
                if (r.RestIsZero()) { result.Complete = true; break; }
                var token = ReadToken(r, topLevel: true);
                if (token is null) break;
                result.Tokens.Add(token);
            }
        }
        catch (EndOfStreamException) { }
        return result;
    }

    static SerialToken? ReadToken(Reader r, bool topLevel)
    {
        string t = r.Code(2);
        if (t == "00") return new SerialToken(TokenKind.Separator);
        if (t == "01") return new SerialToken(TokenKind.Comma);
        t += r.Code(1);
        switch (t)
        {
            case "100": return new SerialToken(TokenKind.VarInt, r.VarInt());
            case "110": return new SerialToken(TokenKind.VarBit, r.VarBit());
            case "101" when topLevel:
            {
                int index = r.VarInt();
                if (r.Bit())
                {
                    int value = r.VarInt();
                    return r.Code(3) == "000" ? new SerialToken(TokenKind.PartValue, index, value) : null;
                }
                string sub = r.Code(2);
                if (sub == "10") return new SerialToken(TokenKind.Part, index);
                if (sub != "01") return null;
                var items = new List<SerialToken>();
                while (true)
                {
                    var item = ReadToken(r, topLevel: false);
                    if (item is null) return null;
                    if (item.Kind == TokenKind.Separator) break;
                    items.Add(item);
                }
                return new SerialToken(TokenKind.PartList, index, Items: items);
            }
            default: return null;   // chaîne ou jeton inconnu
        }
    }

    public static string Encode(IEnumerable<SerialToken> tokens)
    {
        var w = new Writer();
        w.Code("0010000");
        foreach (var t in tokens) Write(w, t);
        w.Code("00");
        return "@U" + ToBase85(w.ToBytes());
    }

    static void Write(Writer w, SerialToken t)
    {
        switch (t.Kind)
        {
            case TokenKind.Separator: w.Code("00"); break;
            case TokenKind.Comma: w.Code("01"); break;
            case TokenKind.VarInt: w.Code("100"); w.VarInt(t.Value); break;
            case TokenKind.VarBit: w.Code("110"); w.VarBit(t.Value); break;
            case TokenKind.Part: w.Code("101"); w.VarInt(t.Value); w.Code("010"); break;
            case TokenKind.PartValue: w.Code("101"); w.VarInt(t.Value); w.Code("1"); w.VarInt(t.Value2); w.Code("000"); break;
            case TokenKind.PartList:
                w.Code("101");
                w.VarInt(t.Value);
                w.Code("001");
                foreach (var item in t.Items ?? []) Write(w, item);
                w.Code("00");
                break;
        }
    }

    /// <summary>Code d'une arme : « type, 0, 1, niveau | 2, graine || pièces ».</summary>
    public static string EncodeWeapon(int typeIndex, int level, int seed, IReadOnlyList<PartRef> parts)
    {
        var sep = new SerialToken(TokenKind.Separator);
        var comma = new SerialToken(TokenKind.Comma);
        var tokens = new List<SerialToken>
        {
            Number(typeIndex), comma, Number(0), comma, Number(1), comma, Number(level), sep,
            Number(2), comma, Number(seed), sep, sep,
        };
        tokens.AddRange(parts.Select(p => p.Category is { } c
            ? new SerialToken(TokenKind.PartValue, c, p.Index)
            : new SerialToken(TokenKind.Part, p.Index)));
        return Encode(tokens);
    }

    /// <summary>Même objet, autre niveau (n'importe quel objet entièrement compris). Null sinon.</summary>
    public static string? WithLevel(string serial, int level)
    {
        if (TryDecode(serial) is not { Complete: true } d) return null;
        int numberIndex = 0;
        for (int i = 0; i < d.Tokens.Count; i++)
        {
            var t = d.Tokens[i];
            if (t.Kind is TokenKind.Part or TokenKind.PartValue or TokenKind.PartList) break;
            if (!t.IsNumber) continue;
            if (numberIndex++ == 3)
            {
                d.Tokens[i] = Number(level);
                return Encode(d.Tokens);
            }
        }
        return null;
    }
}
