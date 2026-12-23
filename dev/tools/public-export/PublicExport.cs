using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed class ExportOptions
{
    public string Snapshot;
    public string Deckdata;
    public string PolicyDir;
    public string OutputDir;
    public string WeaponMetadata;
    public string DatasetVersion = PublicExportConstants.DefaultDatasetVersion;
    public string GeneratedAtUtc;
    public int MaxManifestBytes = PublicExportConstants.HardManifestBytes;
    public int MaxUnitsBytes = PublicExportConstants.HardUnitsBytes;
    public int MaxCodecMapBytes = PublicExportConstants.HardCodecMapBytes;
}

/// <summary>
/// Headless public-only exporter and bundle verifier for public-unit-db-export-v1.
/// All failures emit only a fixed sanitized JSON object on stderr.
/// </summary>
public static class PublicExportCli
{
    public static int Main(string[] args)
    {
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
        }
        catch (Exception) { }
        try
        {
            if (args == null || args.Length == 0)
            {
                WriteUsage();
                return 2;
            }
            if (args[0] == "--help" || args[0] == "-h")
            {
                WriteUsage();
                return 0;
            }
            string mode = "export";
            int start = 0;
            if (args[0] == "export" || args[0] == "verify")
            {
                mode = args[0];
                start = 1;
            }
            ExportResult result;
            if (mode == "export")
            {
                ExportOptions options = ParseExportOptions(args, start);
                result = RunExport(options);
            }
            else
            {
                string dir = ParseVerifyDir(args, start);
                result = PublicBundleVerifier.VerifyDirectory(dir);
            }
            WriteSuccess(result);
            return 0;
        }
        catch (ExportException ex)
        {
            WriteError(ex.Code, ex.Message);
            return ex.ExitCode;
        }
        catch (Exception)
        {
            // Never leak raw exception text, local paths, stacks or source identifiers.
            WriteError(ExportErrors.ContractSchemaInvalid, "输入结构或参数无效");
            return ExportErrors.ExitSchema;
        }
    }

    static ExportOptions ParseExportOptions(string[] args, int start)
    {
        var o = new ExportOptions();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = start; i < args.Length; i++)
        {
            string a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
                throw ExportErrors.Schema("argument");
            string v = args[++i];
            if (!seen.Add(a)) throw ExportErrors.Schema("option-duplicate");
            if (a == "--snapshot") o.Snapshot = RequireNonEmptyValue(v);
            else if (a == "--deckdata") o.Deckdata = RequireNonEmptyValue(v);
            else if (a == "--policy-dir") o.PolicyDir = RequireNonEmptyValue(v);
            else if (a == "--output-dir") o.OutputDir = RequireNonEmptyValue(v);
            else if (a == "--weapon-metadata") o.WeaponMetadata = RequireNonEmptyValue(v);
            else if (a == "--dataset-version") o.DatasetVersion = RequireNonEmptyValue(v);
            else if (a == "--generated-at-utc") o.GeneratedAtUtc = RequireNonEmptyValue(v);
            else if (a == "--max-manifest-bytes") o.MaxManifestBytes = ParseLimit(v, PublicExportConstants.HardManifestBytes, "max-manifest");
            else if (a == "--max-units-bytes") o.MaxUnitsBytes = ParseLimit(v, PublicExportConstants.HardUnitsBytes, "max-units");
            else if (a == "--max-codec-map-bytes") o.MaxCodecMapBytes = ParseLimit(v, PublicExportConstants.HardCodecMapBytes, "max-codec-map");
            else throw ExportErrors.Schema("unknown-option");
        }
        if (String.IsNullOrEmpty(o.Snapshot) || String.IsNullOrEmpty(o.Deckdata)
            || String.IsNullOrEmpty(o.PolicyDir) || String.IsNullOrEmpty(o.OutputDir))
            throw ExportErrors.Schema("required-option");
        if (String.IsNullOrEmpty(o.DatasetVersion)
            || !Regex.IsMatch(o.DatasetVersion, @"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant))
            throw ExportErrors.Schema("dataset-version");
        if (String.IsNullOrEmpty(o.GeneratedAtUtc))
            o.GeneratedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        else
        {
            DateTime parsed;
            if (!DateTime.TryParseExact(o.GeneratedAtUtc, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed))
                throw ExportErrors.Schema("generated-at");
            o.GeneratedAtUtc = parsed.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }
        return o;
    }

    static string ParseVerifyDir(string[] args, int start)
    {
        string dir = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = start; i < args.Length; i++)
        {
            string a = args[i];
            if (i + 1 >= args.Length) throw ExportErrors.Schema("verify-argument");
            string v = args[++i];
            if (a == "--dir" || a == "--output-dir")
            {
                if (!seen.Add("dir")) throw ExportErrors.Schema("verify-option-duplicate");
                dir = RequireNonEmptyValue(v);
            }
            else throw ExportErrors.Schema("verify-unknown-option");
        }
        if (String.IsNullOrEmpty(dir)) throw ExportErrors.Schema("verify-dir-required");
        return dir;
    }

    static string RequireNonEmptyValue(string value)
    {
        if (String.IsNullOrEmpty(value)) throw ExportErrors.Schema("option-empty");
        return value;
    }

    static int ParseLimit(string value, int hardLimit, string diag)
    {
        int n;
        if (!Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1 || n > hardLimit)
            throw ExportErrors.Schema(diag);
        return n;
    }

    static ExportResult RunExport(ExportOptions options)
    {
        PolicyData policy = PublicPolicyLoader.Load(options.PolicyDir);
        SnapshotData snapshot = PublicSnapshotLoader.Load(options.Snapshot);
        DeckData deck = PublicDeckLoader.Load(options.Deckdata, snapshot.Tokens);
        PublicModel model = PublicModelBuilder.Build(policy, snapshot, deck, options.DatasetVersion);
        if (!String.IsNullOrEmpty(options.WeaponMetadata))
            PublicWeaponMetadata.Apply(model, PublicWeaponMetadata.Load(options.WeaponMetadata));
        model.GeneratedAtUtc = options.GeneratedAtUtc;
        PublicModelValidator.Validate(model);

        byte[] units = PublicArtifactSerializer.SerializeUnits(model);
        byte[] codec = PublicArtifactSerializer.SerializeCodecMap(model);
        if (units.LongLength > options.MaxUnitsBytes) throw ExportErrors.TooLarge("units-limit");
        if (units.LongLength > PublicExportConstants.HardUnitsBytes) throw ExportErrors.TooLarge("units-hard-limit");
        if (codec.LongLength > options.MaxCodecMapBytes) throw ExportErrors.TooLarge("codec-map-limit");
        if (codec.LongLength > PublicExportConstants.HardCodecMapBytes) throw ExportErrors.TooLarge("codec-map-hard-limit");
        byte[] manifest = PublicArtifactSerializer.SerializeManifest(model, codec, units);
        if (manifest.LongLength > options.MaxManifestBytes) throw ExportErrors.TooLarge("manifest-limit");
        if (manifest.LongLength > PublicExportConstants.HardManifestBytes) throw ExportErrors.TooLarge("manifest-hard-limit");

        model.UnitsBytes = units;
        model.CodecMapBytes = codec;
        model.ManifestBytes = manifest;
        PublicModelValidator.ValidateSerializedArtifacts(model);

        PublishAtomically(options.OutputDir, model);
        ExportResult result = BuildResult(model);
        result.Mode = "export";
        return result;
    }

    static void PublishAtomically(string outputDir, PublicModel model)
    {
        string output = Path.GetFullPath(outputDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (String.IsNullOrEmpty(output)) throw ExportErrors.Schema("output-dir-empty");
        string parent = Path.GetDirectoryName(output);
        if (String.IsNullOrEmpty(parent)) throw ExportErrors.Schema("output-parent-empty");
        Directory.CreateDirectory(parent);
        bool existed = Directory.Exists(output);
        if (existed)
        {
            string[] items = Directory.GetFileSystemEntries(output);
            if (items.Length != 0) throw ExportErrors.Schema("output-dir-not-empty");
        }
        string staging = output + ".staging-" + Guid.NewGuid().ToString("N");
        bool moved = false;
        try
        {
            Directory.CreateDirectory(staging);
            SafeIO.WriteNewDurable(Path.Combine(staging, "units.json"), model.UnitsBytes);
            SafeIO.WriteNewDurable(Path.Combine(staging, "codec-map.json"), model.CodecMapBytes);
            SafeIO.WriteNewDurable(Path.Combine(staging, "manifest.json"), model.ManifestBytes);
            // Full independent read-back verification before any destination commit.
            PublicBundleVerifier.VerifyDirectory(staging);
            if (existed) Directory.Delete(output, false);
            Directory.Move(staging, output);
            moved = true;
            staging = null;
        }
        finally
        {
            if (!moved && staging != null)
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                catch (Exception) { }
            }
        }
    }

    static ExportResult BuildResult(PublicModel m)
    {
        var r = new ExportResult();
        r.DatasetVersion = m.DatasetVersion;
        r.GeneratedAtUtc = m.GeneratedAtUtc;
        r.DlcCount = m.Dlcs.Count;
        r.DivisionCount = m.Divisions.Count;
        r.UnitCount = m.Units.Count;
        int mounts = 0;
        foreach (UnitData u in m.Units) mounts += u.Weapons.Count;
        r.WeaponMountCount = mounts;
        r.AmmunitionCount = m.Ammunition.Count;
        r.MissileCount = m.Missiles.Count;
        r.ManifestSizeBytes = m.ManifestBytes.Length;
        r.CodecMapSizeBytes = m.CodecMapBytes.Length;
        r.UnitsSizeBytes = m.UnitsBytes.Length;
        r.ManifestSha256 = TextAndHash.Sha256Hex(m.ManifestBytes);
        r.CodecMapSha256 = TextAndHash.Sha256Hex(m.CodecMapBytes);
        r.UnitsSha256 = TextAndHash.Sha256Hex(m.UnitsBytes);
        return r;
    }

    static void WriteSuccess(ExportResult r)
    {
        var w = new JsonWriter();
        w.BeginObject();
        w.Name("ok"); w.Value(true);
        w.Name("mode"); w.Value(r.Mode);
        w.Name("datasetVersion"); w.Value(r.DatasetVersion);
        w.Name("generatedAtUtc"); w.Value(r.GeneratedAtUtc);
        w.Name("dlcCount"); w.ValueInt(r.DlcCount);
        w.Name("divisionCount"); w.ValueInt(r.DivisionCount);
        w.Name("unitCount"); w.ValueInt(r.UnitCount);
        w.Name("weaponMountCount"); w.ValueInt(r.WeaponMountCount);
        w.Name("ammunitionCount"); w.ValueInt(r.AmmunitionCount);
        w.Name("missileCount"); w.ValueInt(r.MissileCount);
        w.Name("manifestSizeBytes"); w.ValueInt(r.ManifestSizeBytes);
        w.Name("codecMapSizeBytes"); w.ValueInt(r.CodecMapSizeBytes);
        w.Name("unitsSizeBytes"); w.ValueInt(r.UnitsSizeBytes);
        w.Name("manifestSha256"); w.Value(r.ManifestSha256);
        w.Name("codecMapSha256"); w.Value(r.CodecMapSha256);
        w.Name("unitsSha256"); w.Value(r.UnitsSha256);
        w.EndObject();
        WriteRawBytes(Console.OpenStandardOutput(), w.ToBytesWithLf());
    }

    static void WriteError(string code, string message)
    {
        try
        {
            var w = new JsonWriter();
            w.BeginObject();
            w.Name("ok"); w.Value(false);
            w.Name("error"); w.BeginObject();
            w.Name("code"); w.Value(code);
            w.Name("message"); w.Value(message);
            w.EndObject();
            w.EndObject();
            WriteRawBytes(Console.OpenStandardError(), w.ToBytesWithLf());
        }
        catch (Exception) { }
    }

    static void WriteRawBytes(Stream stream, byte[] bytes)
    {
        using (Stream target = stream)
        {
            target.Write(bytes, 0, bytes.Length);
            target.Flush();
        }
    }

    static void WriteUsage()
    {
        string[] lines = {
            "PublicExport.exe export --snapshot <public-snapshot.json> --deckdata <public-deckdata.zip> --policy-dir <public-policy-dir> --output-dir <new-or-empty-dir> [--dataset-version <label>] [--generated-at-utc <YYYY-MM-DDTHH:mm:ssZ>]",
            "Optional: --weapon-metadata <public-weapon-meta.json> supplies authoritative public damage-family/decay fields when available.",
            "PublicExport.exe verify --dir <published-public-bundle-dir>",
            "Exit codes: 0 ok, 2 schema/arguments, 3 policy/audience, 4 integrity, 5 payload too large."
        };
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Length; i++) sb.Append(lines[i]).Append('\n');
        WriteRawBytes(Console.OpenStandardOutput(), TextAndHash.StrictUtf8.GetBytes(sb.ToString()));
    }
}
