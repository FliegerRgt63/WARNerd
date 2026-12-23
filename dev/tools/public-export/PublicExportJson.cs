using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

/// <summary>Contract-level error with a fixed sanitized message and process exit code.</summary>
internal sealed class ExportException : Exception
{
    public readonly string Code;
    public readonly int ExitCode;
    public readonly string Diagnostic;

    public ExportException(string code, int exitCode, string message, string diagnostic)
        : base(message)
    {
        Code = code;
        ExitCode = exitCode;
        Diagnostic = diagnostic ?? "";
    }
}

internal static class ExportErrors
{
    public const string ContractSchemaInvalid = "CONTRACT_SCHEMA_INVALID";
    public const string ContractVersionUnsupported = "CONTRACT_VERSION_UNSUPPORTED";
    public const string AudienceForbiddenCode = "AUDIENCE_FORBIDDEN";
    public const string PolicyFailClosed = "POLICY_FAIL_CLOSED";
    public const string IntegritySizeMismatch = "INTEGRITY_SIZE_MISMATCH";
    public const string IntegrityHashMismatch = "INTEGRITY_HASH_MISMATCH";
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";

    public const int ExitSchema = 2;
    public const int ExitPolicy = 3;
    public const int ExitIntegrity = 4;
    public const int ExitTooLarge = 5;

    public static ExportException Schema(string diagnostic)
    {
        return new ExportException(ContractSchemaInvalid, ExitSchema, "输入结构或参数无效", diagnostic);
    }

    public static ExportException Policy(string diagnostic)
    {
        return new ExportException(PolicyFailClosed, ExitPolicy, "公开策略校验失败", diagnostic);
    }

    public static ExportException VersionUnsupported(string diagnostic)
    {
        return new ExportException(ContractVersionUnsupported, ExitSchema, "契约版本不受支持", diagnostic);
    }

    public static ExportException AudienceDenied(string diagnostic)
    {
        return new ExportException(AudienceForbiddenCode, ExitPolicy, "受众范围非法", diagnostic);
    }

    public static ExportException TooLarge(string diagnostic)
    {
        return new ExportException(PayloadTooLarge, ExitTooLarge, "公开产物超过体积上限", diagnostic);
    }

    public static ExportException SizeMismatch(string diagnostic)
    {
        return new ExportException(IntegritySizeMismatch, ExitIntegrity, "产物大小校验失败", diagnostic);
    }

    public static ExportException HashMismatch(string diagnostic)
    {
        return new ExportException(IntegrityHashMismatch, ExitIntegrity, "产物哈希校验失败", diagnostic);
    }
}

internal static class PublicExportConstants
{
    public const string SchemaVersion = "1.0.0";
    public const string Audience = "public";
    public const string PolicyVersion = "public-visibility-policy-v1";
    public const int HardManifestBytes = 1024 * 1024;
    public const int HardCodecMapBytes = 4 * 1024 * 1024;
    public const int HardUnitsBytes = 32 * 1024 * 1024;
    public const long MaxUnitCode = 16777215L;
    public const string DefaultDatasetVersion = "public-dataset-001";

    public static readonly string[] SlotOrder = {
        "Logistic", "Infantry", "Tanks", "Recons", "Art", "DCA", "Helis", "Planes", "Defense"
    };

    public static readonly string[] CoreAmmoParameterKeys = {
        "PhysicalDamages", "SuppressDamages", "Idling", "Moving",
        "MinimumRangeGRU", "MaximumRangeGRU",
        "MinimumRangeHelicopterGRU", "MaximumRangeHelicopterGRU",
        "MinimumRangeAirplaneGRU", "MaximumRangeAirplaneGRU",
        "MinimumRangeProjectileGRU", "MaximumRangeProjectileGRU",
        "TimeBetweenTwoShots", "TimeBetweenTwoSalvos", "AimingTime",
        "MaxSuccessiveHitCount", "ShotsCountPerSalvo",
        "RadiusSplashPhysicalDamagesGRU", "ProjectileSpeedGRU", "SupplyCost"
    };

    public static readonly string[] SplashAmmoParameterKeys = {
        "RadiusSplashSuppressDamagesGRU", "DispersionAtMinRangeGRU", "DispersionAtMaxRangeGRU"
    };

    public static readonly string[] AmmoParameterKeys = BuildAmmoKeys();

    static string[] BuildAmmoKeys()
    {
        var list = new List<string>();
        list.AddRange(CoreAmmoParameterKeys);
        list.AddRange(SplashAmmoParameterKeys);
        return list.ToArray();
    }

    public static bool IsSlot(string value)
    {
        if (String.IsNullOrEmpty(value)) return false;
        for (int i = 0; i < SlotOrder.Length; i++) if (SlotOrder[i] == value) return true;
        return false;
    }

    public static string SafeCoalition(string raw)
    {
        if (raw == null) return "UNKNOWN";
        string s = raw.Trim();
        if (s == "NATO") return "NATO";
        if (s == "PACT") return "PACT";
        return "UNKNOWN";
    }
}

internal static class TextAndHash
{
    public static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    public static string DecodeStrict(byte[] bytes, bool rejectBom, bool rejectCr)
    {
        if (bytes == null) throw new FormatException("missing-bytes");
        if (rejectBom && bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            throw new FormatException("bom");
        string text = StrictUtf8.GetString(bytes);
        if (rejectCr && text.IndexOf('\r') >= 0) throw new FormatException("cr");
        return text;
    }

    public static string Sha256Hex(byte[] bytes)
    {
        using (var sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(bytes);
            var sb = new StringBuilder(64);
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }

    public static bool IsSha256(string value)
    {
        if (value == null || value.Length != 64) return false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
        }
        return true;
    }
}

internal sealed class JsonParseException : Exception
{
    public JsonParseException(string diagnostic) : base(diagnostic) { }
}

/// <summary>Strict duplicate-key JSON parser used for public policy and cache input/output.</summary>
internal static class JsonCodec
{
    public static object Parse(string text)
    {
        if (text == null) throw new JsonParseException("null-text");
        int i = 0;
        SkipWs(text, ref i);
        object value = ParseValue(text, ref i, 0);
        SkipWs(text, ref i);
        if (i != text.Length) throw new JsonParseException("trailing-data");
        return value;
    }

    static void SkipWs(string s, ref int i)
    {
        while (i < s.Length)
        {
            char c = s[i];
            if (c == ' ' || c == '\t' || c == '\n' || c == '\r') i++;
            else break;
        }
    }

    static object ParseValue(string s, ref int i, int depth)
    {
        if (depth > 128) throw new JsonParseException("depth");
        if (i >= s.Length) throw new JsonParseException("eof");
        char c = s[i];
        if (c == '{') return ParseObject(s, ref i, depth + 1);
        if (c == '[') return ParseArray(s, ref i, depth + 1);
        if (c == '"') return ParseString(s, ref i);
        if (c == 't') { ExpectLiteral(s, ref i, "true"); return true; }
        if (c == 'f') { ExpectLiteral(s, ref i, "false"); return false; }
        if (c == 'n') { ExpectLiteral(s, ref i, "null"); return null; }
        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(s, ref i);
        throw new JsonParseException("value");
    }

    static void ExpectLiteral(string s, ref int i, string literal)
    {
        if (i + literal.Length > s.Length || String.CompareOrdinal(s, i, literal, 0, literal.Length) != 0)
            throw new JsonParseException("literal");
        i += literal.Length;
    }

    static Dictionary<string, object> ParseObject(string s, ref int i, int depth)
    {
        i++;
        var d = new Dictionary<string, object>(StringComparer.Ordinal);
        SkipWs(s, ref i);
        if (i < s.Length && s[i] == '}') { i++; return d; }
        while (true)
        {
            SkipWs(s, ref i);
            if (i >= s.Length || s[i] != '"') throw new JsonParseException("object-key");
            string key = ParseString(s, ref i);
            RejectDangerousKey(key);
            if (d.ContainsKey(key)) throw new JsonParseException("duplicate-key");
            SkipWs(s, ref i);
            if (i >= s.Length || s[i] != ':') throw new JsonParseException("colon");
            i++;
            SkipWs(s, ref i);
            object value = ParseValue(s, ref i, depth);
            d[key] = value;
            SkipWs(s, ref i);
            if (i >= s.Length) throw new JsonParseException("object-end");
            if (s[i] == ',') { i++; SkipWs(s, ref i); continue; }
            if (s[i] == '}') { i++; break; }
            throw new JsonParseException("object-separator");
        }
        return d;
    }

    static List<object> ParseArray(string s, ref int i, int depth)
    {
        i++;
        var list = new List<object>();
        SkipWs(s, ref i);
        if (i < s.Length && s[i] == ']') { i++; return list; }
        while (true)
        {
            object value = ParseValue(s, ref i, depth);
            list.Add(value);
            SkipWs(s, ref i);
            if (i >= s.Length) throw new JsonParseException("array-end");
            if (s[i] == ',') { i++; SkipWs(s, ref i); continue; }
            if (s[i] == ']') { i++; break; }
            throw new JsonParseException("array-separator");
        }
        return list;
    }

    static string ParseString(string s, ref int i)
    {
        if (i >= s.Length || s[i] != '"') throw new JsonParseException("string-open");
        i++;
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            char c = s[i++];
            if (c == '"') return sb.ToString();
            if (c < ' ') throw new JsonParseException("string-control");
            if (c != '\\') { sb.Append(c); continue; }
            if (i >= s.Length) throw new JsonParseException("escape-eof");
            char e = s[i++];
            if (e == '"') sb.Append('"');
            else if (e == '\\') sb.Append('\\');
            else if (e == '/') sb.Append('/');
            else if (e == 'b') sb.Append('\b');
            else if (e == 'f') sb.Append('\f');
            else if (e == 'n') sb.Append('\n');
            else if (e == 'r') sb.Append('\r');
            else if (e == 't') sb.Append('\t');
            else if (e == 'u')
            {
                if (i + 4 > s.Length) throw new JsonParseException("unicode-eof");
                int code = 0;
                for (int k = 0; k < 4; k++)
                {
                    char h = s[i + k];
                    int v;
                    if (h >= '0' && h <= '9') v = h - '0';
                    else if (h >= 'a' && h <= 'f') v = h - 'a' + 10;
                    else if (h >= 'A' && h <= 'F') v = h - 'A' + 10;
                    else throw new JsonParseException("unicode-hex");
                    code = (code << 4) | v;
                }
                i += 4;
                sb.Append((char)code);
            }
            else throw new JsonParseException("escape");
        }
        throw new JsonParseException("string-eof");
    }

    static double ParseNumber(string s, ref int i)
    {
        int start = i;
        if (s[i] == '-') i++;
        if (i >= s.Length) throw new JsonParseException("number");
        if (s[i] == '0')
        {
            i++;
            if (i < s.Length && s[i] >= '0' && s[i] <= '9') throw new JsonParseException("leading-zero");
        }
        else if (s[i] >= '1' && s[i] <= '9')
        {
            i++;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
        }
        else throw new JsonParseException("number");
        if (i < s.Length && s[i] == '.')
        {
            i++;
            int digits = i;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            if (i == digits) throw new JsonParseException("fraction");
        }
        if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
        {
            i++;
            if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
            int digits = i;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            if (i == digits) throw new JsonParseException("exponent");
        }
        string token = s.Substring(start, i - start);
        double v;
        if (!Double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || Double.IsNaN(v) || Double.IsInfinity(v))
            throw new JsonParseException("number-range");
        return v;
    }

    static void RejectDangerousKey(string key)
    {
        if (key == "__proto__" || key == "constructor" || key == "prototype")
            throw new JsonParseException("prototype-key");
    }

    public static Dictionary<string, object> AsObject(object value)
    {
        var d = value as Dictionary<string, object>;
        if (d == null) throw new JsonParseException("object-type");
        return d;
    }

    public static List<object> AsArray(object value)
    {
        var a = value as List<object>;
        if (a == null) throw new JsonParseException("array-type");
        return a;
    }

    public static string AsString(object value)
    {
        var s = value as string;
        if (s == null) throw new JsonParseException("string-type");
        return s;
    }

    public static string OptString(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return null;
        return AsString(v);
    }

    public static double? OptNumber(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return null;
        if (!(v is double)) throw new JsonParseException("number-type");
        return (double)v;
    }

    public static double? OptStringNumber(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return null;
        string s = v as string;
        if (s == null) throw new JsonParseException("string-type");
        if (s.Length == 0) return null;
        double dbl;
        if (!Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out dbl) || Double.IsNaN(dbl) || Double.IsInfinity(dbl))
            throw new JsonParseException("number-format");
        return dbl;
    }

    public static int AsInt(double value, string diag)
    {
        if (Double.IsNaN(value) || Double.IsInfinity(value) || value != Math.Truncate(value) || value < Int32.MinValue || value > Int32.MaxValue)
            throw new JsonParseException(diag);
        return (int)value;
    }
}

/// <summary>Deterministic compact JSON writer with ordinal property insertion order and LF option.</summary>
internal sealed class JsonWriter
{
    sealed class Frame
    {
        public bool IsObject;
        public bool First = true;
        public bool ExpectingValue;
    }

    readonly StringBuilder sb = new StringBuilder(32768);
    readonly List<Frame> stack = new List<Frame>();
    bool rootWritten;

    Frame Top { get { return stack[stack.Count - 1]; } }

    void BeforeValue()
    {
        if (stack.Count == 0)
        {
            if (rootWritten) throw new InvalidOperationException("multiple-root");
            rootWritten = true;
            return;
        }
        Frame f = Top;
        if (f.IsObject)
        {
            if (!f.ExpectingValue) throw new InvalidOperationException("missing-name");
            f.ExpectingValue = false;
        }
        else
        {
            if (!f.First) sb.Append(',');
            f.First = false;
        }
    }

    public void BeginObject()
    {
        BeforeValue();
        sb.Append('{');
        stack.Add(new Frame { IsObject = true });
    }

    public void EndObject()
    {
        if (stack.Count == 0) throw new InvalidOperationException("object-stack");
        Frame f = Top;
        if (!f.IsObject || f.ExpectingValue) throw new InvalidOperationException("object-state");
        stack.RemoveAt(stack.Count - 1);
        sb.Append('}');
    }

    public void BeginArray()
    {
        BeforeValue();
        sb.Append('[');
        stack.Add(new Frame { IsObject = false });
    }

    public void EndArray()
    {
        if (stack.Count == 0) throw new InvalidOperationException("array-stack");
        Frame f = Top;
        if (f.IsObject) throw new InvalidOperationException("array-state");
        stack.RemoveAt(stack.Count - 1);
        sb.Append(']');
    }

    public void Name(string name)
    {
        if (stack.Count == 0) throw new InvalidOperationException("no-object");
        Frame f = Top;
        if (!f.IsObject || f.ExpectingValue) throw new InvalidOperationException("name-state");
        if (!f.First) sb.Append(',');
        f.First = false;
        AppendString(sb, name);
        sb.Append(':');
        f.ExpectingValue = true;
    }

    public void Null()
    {
        BeforeValue();
        sb.Append("null");
    }

    public void Value(string value)
    {
        if (value == null) { Null(); return; }
        BeforeValue();
        AppendString(sb, value);
    }

    public void Value(bool? value)
    {
        if (!value.HasValue) { Null(); return; }
        BeforeValue();
        sb.Append(value.Value ? "true" : "false");
    }

    public void ValueInt(long? value)
    {
        if (!value.HasValue) { Null(); return; }
        BeforeValue();
        sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
    }

    public void ValueNumber(double? value)
    {
        if (!value.HasValue) { Null(); return; }
        double v = value.Value;
        if (Double.IsNaN(v) || Double.IsInfinity(v)) throw new InvalidOperationException("nonfinite-number");
        BeforeValue();
        if (v == 0.0) { sb.Append('0'); return; }
        if (v == Math.Truncate(v) && Math.Abs(v) <= 9007199254740991.0)
        {
            sb.Append(((long)v).ToString(CultureInfo.InvariantCulture));
            return;
        }
        sb.Append(v.ToString("R", CultureInfo.InvariantCulture));
    }

    public byte[] ToBytesWithLf()
    {
        if (stack.Count != 0 || !rootWritten) throw new InvalidOperationException("incomplete-json");
        sb.Append('\n');
        return TextAndHash.StrictUtf8.GetBytes(sb.ToString());
    }

    static void AppendString(StringBuilder sb, string s)
    {
        sb.Append('"');
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '\b') sb.Append("\\b");
            else if (c == '\f') sb.Append("\\f");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else sb.Append(c);
        }
        sb.Append('"');
    }
}

/// <summary>Bounded file I/O helpers used on untrusted input and isolated publish staging.</summary>
internal static class SafeIO
{
    public static byte[] ReadBounded(string path, int maxBytes, string diagnostic, bool policyError)
    {
        try
        {
            if (!File.Exists(path)) throw new IOException("missing");
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long len = fs.Length;
                if (len < 0 || len > maxBytes) throw new IOException("too-large");
                byte[] data = new byte[(int)len];
                int offset = 0;
                while (offset < data.Length)
                {
                    int n = fs.Read(data, offset, data.Length - offset);
                    if (n <= 0) break;
                    offset += n;
                }
                if (offset != data.Length) throw new IOException("short-read");
                return data;
            }
        }
        catch (ExportException) { throw; }
        catch (Exception)
        {
            if (policyError) throw ExportErrors.Policy(diagnostic);
            throw ExportErrors.Schema(diagnostic);
        }
    }

    public static void WriteNewDurable(string path, byte[] bytes)
    {
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(true);
        }
    }

    public static string CombineChild(string dir, string child)
    {
        return Path.Combine(dir, child);
    }
}
