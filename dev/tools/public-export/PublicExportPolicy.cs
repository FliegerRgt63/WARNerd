using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

internal static class PublicPolicyLoader
{
    const int MaxJsonBytes = 16 * 1024 * 1024;
    const int MaxCsvBytes = 4 * 1024 * 1024;

    public static PolicyData Load(string policyDir)
    {
        if (String.IsNullOrEmpty(policyDir) || !Directory.Exists(policyDir))
            throw ExportErrors.Policy("policy-dir");
        string jsonPath = Path.Combine(policyDir, "released-divisions.json");
        string zhPath = Path.Combine(policyDir, "division-names.csv");
        string enPath = Path.Combine(policyDir, "division-en-names.csv");
        byte[] jb = SafeIO.ReadBounded(jsonPath, MaxJsonBytes, "policy-json-read", true);
        byte[] zb = SafeIO.ReadBounded(zhPath, MaxCsvBytes, "policy-zh-read", true);
        byte[] eb = SafeIO.ReadBounded(enPath, MaxCsvBytes, "policy-en-read", true);

        string jt, zt, et;
        try
        {
            jt = TextAndHash.DecodeStrict(jb, true, true);
            zt = TextAndHash.DecodeStrict(zb, true, true);
            et = TextAndHash.DecodeStrict(eb, true, true);
        }
        catch (Exception)
        {
            throw ExportErrors.Policy("policy-text");
        }

        var p = new PolicyData();
        p.JsonBytes = jb;
        p.ZhBytes = zb;
        p.EnBytes = eb;
        p.JsonSha = TextAndHash.Sha256Hex(jb);
        p.ZhSha = TextAndHash.Sha256Hex(zb);
        p.EnSha = TextAndHash.Sha256Hex(eb);

        try
        {
            var root = JsonCodec.AsObject(JsonCodec.Parse(jt));
            if (root.Count != 6
                || !root.ContainsKey("schemaVersion") || !root.ContainsKey("policyVersion")
                || !root.ContainsKey("releasedDlcCount") || !root.ContainsKey("releasedDivisionCount")
                || !root.ContainsKey("releasedDlcs") || !root.ContainsKey("releasedDivisions"))
                throw new JsonParseException("policy-top");
            if (JsonCodec.AsString(root["schemaVersion"]) != PublicExportConstants.PolicyVersion
                || JsonCodec.AsString(root["policyVersion"]) != PublicExportConstants.PolicyVersion)
                throw new JsonParseException("policy-version");
            int dlcCount = RequireInt(root["releasedDlcCount"], "dlc-count");
            int divisionCount = RequireInt(root["releasedDivisionCount"], "division-count");
            if (dlcCount != 16 || divisionCount != 79) throw new JsonParseException("policy-count");
            List<object> dlcs = JsonCodec.AsArray(root["releasedDlcs"]);
            List<object> divisions = JsonCodec.AsArray(root["releasedDivisions"]);
            if (dlcs.Count != 16 || divisions.Count != 79) throw new JsonParseException("policy-array-count");

            foreach (object item in dlcs)
            {
                var d = JsonCodec.AsObject(item);
                if (d.Count != 3 || !d.ContainsKey("id") || !d.ContainsKey("zh") || !d.ContainsKey("en"))
                    throw new JsonParseException("dlc-schema");
                string id = CleanText(JsonCodec.AsString(d["id"]), "dlc-id");
                string zh = CleanText(JsonCodec.AsString(d["zh"]), "dlc-zh");
                string en = CleanText(JsonCodec.AsString(d["en"]), "dlc-en");
                if (!Regex.IsMatch(id, "^[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant)
                    || p.DlcIds.Contains(id)) throw new JsonParseException("dlc-id-value");
                p.DlcIds.Add(id);
                p.Dlcs.Add(new DlcPolicy { Id = id, Zh = zh, En = en });
            }
            foreach (object item in divisions)
            {
                var d = JsonCodec.AsObject(item);
                if (d.Count != 2 || !d.ContainsKey("id") || !d.ContainsKey("dlc"))
                    throw new JsonParseException("division-schema");
                string id = CleanText(JsonCodec.AsString(d["id"]), "division-id");
                string dlc = CleanText(JsonCodec.AsString(d["dlc"]), "division-dlc");
                if (!Regex.IsMatch(id, "^[A-Za-z0-9_]+$", RegexOptions.CultureInvariant)
                    || p.DivisionIds.Contains(id) || !p.DlcIds.Contains(dlc))
                    throw new JsonParseException("division-id-value");
                p.DivisionIds.Add(id);
                p.DivisionDlc[id] = dlc;
                p.Divisions.Add(new DivisionPolicy { Id = id, DlcId = dlc });
            }

            p.ZhNames = ParseNamesCsv(zt, "internal,zh", p.DivisionIds, true);
            p.EnOverrides = ParseNamesCsv(et, "internal,english", p.DivisionIds, false);
            if (p.ZhNames.Count != 79) throw new JsonParseException("zh-coverage");
        }
        catch (ExportException) { throw; }
        catch (JsonParseException ex)
        {
            throw ExportErrors.Policy("policy-json-" + ex.Message);
        }
        catch (Exception ex)
        {
            throw ExportErrors.Policy("policy-schema-" + ex.GetType().Name);
        }
        return p;
    }

    static int RequireInt(object value, string diag)
    {
        if (!(value is double)) throw new JsonParseException(diag);
        double d = (double)value;
        if (Double.IsNaN(d) || Double.IsInfinity(d) || d != Math.Truncate(d)
            || d < Int32.MinValue || d > Int32.MaxValue) throw new JsonParseException(diag);
        return (int)d;
    }

    static string CleanText(string value, string diag)
    {
        if (String.IsNullOrWhiteSpace(value)) throw new JsonParseException(diag);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < ' ' || c == 0x7F) throw new JsonParseException(diag);
        }
        return value;
    }

    static Dictionary<string, string> ParseNamesCsv(string text, string header, HashSet<string> whitelist, bool requireAll)
    {
        string[] lines = text.Split(new char[] { '\n' }, StringSplitOptions.None);
        int count = lines.Length;
        if (count > 0 && lines[count - 1].Length == 0) count--;
        if (count < 1 || lines[0] != header) throw new JsonParseException("csv-header");
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < count; i++)
        {
            string line = lines[i];
            if (line.Length == 0) throw new JsonParseException("csv-blank");
            string[] parts = line.Split(',');
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
                throw new JsonParseException("csv-columns");
            string id = parts[0];
            string value = CleanText(parts[1], "csv-value");
            if (!Regex.IsMatch(id, "^[A-Za-z0-9_]+$", RegexOptions.CultureInvariant)
                || !whitelist.Contains(id) || map.ContainsKey(id))
                throw new JsonParseException("csv-key");
            map[id] = value;
        }
        if (requireAll && map.Count != whitelist.Count) throw new JsonParseException("csv-coverage");
        return map;
    }
}
