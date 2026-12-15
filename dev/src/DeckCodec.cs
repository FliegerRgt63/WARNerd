using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

public class DeckCodeCard
{
    public int Vet;
    public int UnitCode;
    public int TransportCode;
}

public class DeckCodeData
{
    public bool Modded;
    public int DivisionCode;
    public int NumberCards;
    public int XpBits;
    public int UnitBits;
    public List<DeckCodeCard> Cards = new List<DeckCodeCard>();
}

/// <summary>WARNO 卡组码：base64 → 位流；单位/运输 code = DeckSerializer id + 1，师 id 不偏移。</summary>
public static class DeckCodec
{
    const int FieldLenBits = 5;
    const int CodeVersion = 3;

    static Dictionary<string, int> unitNameToId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    static Dictionary<int, string> unitIdToName = new Dictionary<int, string>();
    static Dictionary<string, int> divNameToId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    static Dictionary<int, string> divIdToName = new Dictionary<int, string>();
    static string loadedDir;

    public static string LastError;

    public static bool Ensure(string versionDir)
    {
        if (loadedDir == versionDir && unitNameToId.Count > 0) return true;
        loadedDir = versionDir;
        unitNameToId.Clear(); unitIdToName.Clear(); divNameToId.Clear(); divIdToName.Clear();
        try
        {
            string text = SnapshotStore.ReadDeckText(versionDir, "Decks/DeckSerializer.ndf");
            if (string.IsNullOrEmpty(text)) { LastError = "找不到 DeckSerializer.ndf：" + versionDir; return false; }
            int di = text.IndexOf("DivisionIds", StringComparison.Ordinal);
            int ui = text.IndexOf("UnitIds", StringComparison.Ordinal);
            if (di < 0 || ui < 0 || ui <= di) { LastError = "DeckSerializer 结构异常"; return false; }
            ParseMap(text.Substring(di, ui - di), "Descriptor_Deck_Division_", divIdToName, divNameToId);
            ParseMap(text.Substring(ui), "Descriptor_Unit_", unitIdToName, unitNameToId);
            if (unitIdToName.Count == 0) { LastError = "UnitIds 为空"; return false; }
            return true;
        }
        catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; return false; }
    }

    static void ParseMap(string section, string prefix, Dictionary<int, string> byId, Dictionary<string, int> byName)
    {
        foreach (Match m in Regex.Matches(section, @"\(\s*([^,)]+?)\s*,\s*(\d+)\s*\)"))
        {
            string path = m.Groups[1].Value.Trim();
            int id;
            if (!int.TryParse(m.Groups[2].Value, out id)) continue;
            string name = path.TrimEnd('/').Split('/')[path.TrimEnd('/').Split('/').Length - 1];
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) name = name.Substring(prefix.Length);
            byId[id] = name;
            byName[name] = id;
        }
    }

    public static string UnitName(int codeId)
    {
        if (codeId <= 0) return null;
        string n;
        return unitIdToName.TryGetValue(codeId - 1, out n) ? n : null;
    }
    public static string DivisionName(int codeId)
    {
        string n;
        return divIdToName.TryGetValue(codeId, out n) ? n : null;
    }
    public static int UnitCode(string unitName)
    {
        int id;
        return !string.IsNullOrEmpty(unitName) && unitNameToId.TryGetValue(unitName, out id) ? id + 1 : -1;
    }
    public static int DivisionCode(string divName)
    {
        int id;
        return !string.IsNullOrEmpty(divName) && divNameToId.TryGetValue(divName, out id) ? id : -1;
    }

    public static string Encode(Slot[] slots, DivisionItem div, out string error)
    {
        error = null;
        if (div == null) { error = "没有师团"; return null; }
        if (!Ensure(DivisionCatalog.VersionDir)) { error = LastError; return null; }
        int dc = DivisionCode(div.Descriptor);
        if (dc < 0) dc = DivisionCode(div.Id);
        if (dc < 0) { error = "DeckSerializer 里找不到师团：" + div.Id; return null; }

        List<DeckCodeCard> cards = new List<DeckCodeCard>();
        foreach (Slot s in slots)
        {
            foreach (Card c in s.Cards)
            {
                int uc = UnitCode(c.UnitId);
                if (uc < 0) { error = "卡组码表找不到单位：" + c.UnitId; return null; }
                int tc = 0;
                if (!string.IsNullOrEmpty(c.TransportId))
                {
                    tc = UnitCode(c.TransportId);
                    if (tc < 0) { error = "卡组码表找不到运输：" + c.TransportId; return null; }
                }
                DeckCodeCard cc = new DeckCodeCard();
                cc.Vet = c.Vet;
                cc.UnitCode = uc;
                cc.TransportCode = tc;
                cards.Add(cc);
            }
        }
        if (cards.Count == 0) { error = "空卡组，无法导出"; return null; }
        return EncodeCards(cards, dc, out error);
    }

    public static string EncodeCards(List<DeckCodeCard> cards, int dc, out string error)
    {
        error = null;
        if (cards == null || cards.Count == 0) { error = "空卡组，无法导出"; return null; }
        int maxVet = 0, maxUnit = 0;
        foreach (DeckCodeCard c in cards)
        {
            if (c.Vet > maxVet) maxVet = c.Vet;
            if (c.UnitCode > maxUnit) maxUnit = c.UnitCode;
            if (c.TransportCode > maxUnit) maxUnit = c.TransportCode;
        }
        int xpBits = Math.Max(1, BitLen(maxVet));
        int unitBits = Math.Max(12, BitLen(maxUnit));
        BitWriter w = new BitWriter();
        w.Field(CodeVersion);
        // modded=false 在样例里是 len=1 + 0（不是 len=0）
        w.Fixed(1, FieldLenBits);
        w.Fixed(0, 1);
        w.Field(dc);
        w.Field(cards.Count);
        w.Fixed(xpBits, FieldLenBits);
        w.Fixed(unitBits, FieldLenBits);
        foreach (DeckCodeCard c in cards)
        {
            w.Fixed(c.Vet, xpBits);
            w.Fixed(c.UnitCode, unitBits);
            w.Fixed(c.TransportCode, unitBits);
        }
        // 样例尾部：4 个 0 + 终止 1（之后的 padding 解码时忽略）
        w.Fixed(0, 4);
        w.Fixed(1, 1);
        return Convert.ToBase64String(w.ToBytes());
    }

    public static DeckCodeData Decode(string code)
    {
        LastError = null;
        if (string.IsNullOrEmpty(code)) { LastError = "卡组码为空"; return null; }
        try
        {
            string s = code.Trim().Replace("\r", "").Replace("\n", "").Replace(" ", "");
            byte[] data = Convert.FromBase64String(s);
            BitReader r = new BitReader(data);
            DeckCodeData d = new DeckCodeData();
            int eugen = r.Field();       // 卡组码版本
            if (eugen != CodeVersion) { LastError = "不支持的卡组码版本：" + eugen; return null; }
            d.Modded = r.Field() != 0;
            d.DivisionCode = r.Field();
            d.NumberCards = r.Field();
            d.XpBits = r.Fixed(FieldLenBits);
            d.UnitBits = r.Fixed(FieldLenBits);
            if (d.NumberCards < 0 || d.NumberCards > 200) { LastError = "卡数异常：" + d.NumberCards; return null; }
            if (d.XpBits < 1 || d.XpBits > 8 || d.UnitBits < 1 || d.UnitBits > 24) { LastError = "位宽异常"; return null; }
            for (int i = 0; i < d.NumberCards; i++)
            {
                DeckCodeCard c = new DeckCodeCard();
                c.Vet = r.Fixed(d.XpBits);
                c.UnitCode = r.Fixed(d.UnitBits);
                c.TransportCode = r.Fixed(d.UnitBits);
                d.Cards.Add(c);
            }
            return d;
        }
        catch (Exception ex) { LastError = "卡组码解析失败：" + ex.Message; return null; }
    }

    static int BitLen(int v)
    {
        int n = 0;
        while (v > 0) { n++; v >>= 1; }
        return n;
    }

    class BitWriter
    {
        readonly List<bool> bits = new List<bool>();
        public void Fixed(int v, int n)
        {
            for (int i = n - 1; i >= 0; i--) bits.Add(((v >> i) & 1) != 0);
        }
        public void Field(int v)
        {
            int n = BitLen(v);
            Fixed(n, FieldLenBits);
            if (n > 0) Fixed(v, n);
        }
        public byte[] ToBytes()
        {
            // 实测样例按 16-bit 边界补齐（176 base64 → 130 字节）
            int bytes = ((bits.Count + 15) / 16) * 2;
            byte[] b = new byte[bytes];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) b[i / 8] |= (byte)(1 << (7 - (i % 8)));
            return b;
        }
    }

    class BitReader
    {
        readonly string s;
        int pos;
        public BitReader(byte[] data)
        {
            StringBuilder sb = new StringBuilder(data.Length * 8);
            foreach (byte b in data) for (int i = 7; i >= 0; i--) sb.Append(((b >> i) & 1) != 0 ? '1' : '0');
            s = sb.ToString();
        }
        public int Fixed(int n)
        {
            if (pos + n > s.Length) throw new Exception("位流不足");
            int v = 0;
            for (int i = 0; i < n; i++) v = (v << 1) | (s[pos + i] == '1' ? 1 : 0);
            pos += n;
            return v;
        }
        public int Field()
        {
            int n = Fixed(FieldLenBits);
            return n == 0 ? 0 : Fixed(n);
        }
    }
}
