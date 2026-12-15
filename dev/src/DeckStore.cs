using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using System.Windows.Forms;

public class DeckCardRecord
{
    public string Slot;
    public string UnitId;
    public string Unit;
    public int Vet;
    public string Transport;
    public int UnitPrice;
    public int TransportPrice;
}

public class DeckFileInfo
{
    public string Path;
    public string Name;
    public string DivisionName;
    public string Updated;
    public int Cards;
}

public class DeckFile
{
    public string Path;
    public string Name;
    public string Division;
    public string DivisionName;
    public string Updated;
    public List<DeckCardRecord> Cards = new List<DeckCardRecord>();
}

/// <summary>本地卡组库：data\decks\*.json；严格 schema + 原子替换，拒绝损坏文件。</summary>
public static class DeckStore
{
    public static string LastError;
    public static bool LastSelfTestOk;
    static string overrideDir;
    internal static bool TestFailWrite;
    internal static bool TestFailReplace;

    public static string Dir
    {
        get
        {
            string d = overrideDir ?? Path.Combine(Application.StartupPath, @"data\decks");
            if (!Directory.Exists(d)) Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string PathFor(string name)
    {
        return Path.Combine(Dir, SafeName(name) + ".json");
    }

    class DeckJson
    {
        public int schema { get; set; }
        public string name { get; set; }
        public string division { get; set; }
        public string divisionName { get; set; }
        public string updatedAt { get; set; }
        public List<CardJson> cards { get; set; }
    }

    class CardJson
    {
        public string slot { get; set; }
        public string unitId { get; set; }
        public string unit { get; set; }
        public int vet { get; set; }
        public string transport { get; set; }
        public int unitPrice { get; set; }
        public int transportPrice { get; set; }
    }

    public static string Save(string name, string division, string divisionName, List<DeckCardRecord> cards)
    {
        LastError = null;
        try
        {
            if (string.IsNullOrEmpty(name)) { LastError = "卡组名为空"; return null; }
            if (string.IsNullOrEmpty(division)) { LastError = "师团为空"; return null; }
            if (cards == null || cards.Count == 0) { LastError = "卡组没有卡"; return null; }
            DeckJson j = new DeckJson();
            j.schema = 1; j.name = name.Trim(); j.division = division; j.divisionName = divisionName ?? "";
            j.updatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            j.cards = new List<CardJson>();
            foreach (DeckCardRecord c in cards)
            {
                if (c == null || string.IsNullOrEmpty(c.Slot) || string.IsNullOrEmpty(c.Unit))
                { LastError = "卡组含空卡或空栏位"; return null; }
                if (c.Vet < 0 || c.Vet > 3) { LastError = "老练度越界：" + c.Vet; return null; }
                if (c.UnitPrice < 0 || c.TransportPrice < 0) { LastError = "价格为负"; return null; }
                CardJson x = new CardJson();
                x.slot = c.Slot; x.unitId = c.UnitId; x.unit = c.Unit; x.vet = c.Vet;
                x.transport = string.IsNullOrEmpty(c.Transport) ? null : c.Transport;
                x.unitPrice = c.UnitPrice; x.transportPrice = c.TransportPrice;
                j.cards.Add(x);
            }
            string json = new JavaScriptSerializer().Serialize(j);
            string path = PathFor(j.name);
            string dir = Path.GetDirectoryName(path);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string temp = Path.Combine(dir, Path.GetFileName(path) + ".tmp-" + Guid.NewGuid().ToString("N"));
            try
            {
                if (TestFailWrite) throw new IOException("injected temp write failure");
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    if (TestFailReplace) throw new IOException("injected atomic replace failure");
                    string bak = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    File.Replace(temp, path, bak, true);
                    try
                    {
                        foreach (string oldBak in Directory.GetFiles(dir, Path.GetFileName(path) + ".bak-*"))
                            if (!string.Equals(oldBak, bak, StringComparison.OrdinalIgnoreCase)) File.Delete(oldBak);
                    }
                    catch { /* 清理旧备份失败不影响已成功的主文件保存 */ }
                }
                else File.Move(temp, path);
                return path;
            }
            catch (Exception ex)
            {
                string tempNote = File.Exists(temp) ? temp : "(没有临时文件)";
                LastError = "写入失败，原文件保留：" + ex.GetType().Name + ": " + ex.Message + "（目标：" + path + "；临时文件：" + tempNote + "）";
                return null;
            }
        }
        catch (Exception ex)
        {
            LastError = "保存失败：" + ex.GetType().Name + ": " + ex.Message;
            return null;
        }
    }

    public static List<DeckFileInfo> List()
    {
        LastError = null;
        List<DeckFileInfo> list = new List<DeckFileInfo>();
        List<string> errors = new List<string>();
        try
        {
            if (!Directory.Exists(Dir)) return list;
            foreach (string f in Directory.GetFiles(Dir, "*.json"))
            {
                DeckFile df = Load(f);
                if (df == null)
                {
                    errors.Add(Path.GetFileName(f) + "：" + (LastError ?? "无效卡组"));
                    continue;
                }
                DeckFileInfo info = new DeckFileInfo();
                info.Path = f; info.Name = df.Name; info.DivisionName = df.DivisionName;
                info.Updated = df.Updated; info.Cards = df.Cards.Count;
                list.Add(info);
            }
            list.Sort(delegate(DeckFileInfo a, DeckFileInfo b) { return string.Compare(b.Updated, a.Updated, StringComparison.Ordinal); });
        }
        catch (Exception ex) { errors.Add("列出卡组失败：" + ex.Message); }
        if (errors.Count > 0) LastError = string.Join("；", errors.ToArray());
        return list;
    }

    public static DeckFile Load(string path)
    {
        LastError = null;
        try
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            DeckJson j = new JavaScriptSerializer().Deserialize<DeckJson>(text);
            if (j == null || j.schema != 1) throw new InvalidDataException("schema 不是 1");
            if (string.IsNullOrEmpty(j.name) || string.IsNullOrEmpty(j.division)) throw new InvalidDataException("缺 name/division");
            if (j.cards == null) throw new InvalidDataException("缺 cards");
            DeckFile f = new DeckFile();
            f.Path = path; f.Name = j.name; f.Division = j.division; f.DivisionName = j.divisionName ?? ""; f.Updated = j.updatedAt ?? "";
            foreach (CardJson c in j.cards)
            {
                if (c == null || string.IsNullOrEmpty(c.slot) || string.IsNullOrEmpty(c.unit)) throw new InvalidDataException("含空卡/空栏位");
                if (c.vet < 0 || c.vet > 3) throw new InvalidDataException("老练度越界：" + c.vet);
                if (c.unitPrice < 0 || c.transportPrice < 0) throw new InvalidDataException("价格为负");
                DeckCardRecord r = new DeckCardRecord();
                r.Slot = c.slot; r.UnitId = c.unitId; r.Unit = c.unit; r.Vet = c.vet; r.Transport = c.transport;
                r.UnitPrice = c.unitPrice; r.TransportPrice = c.transportPrice;
                f.Cards.Add(r);
            }
            return f;
        }
        catch (Exception ex)
        {
            LastError = "读取失败：" + ex.GetType().Name + ": " + ex.Message + "（" + path + "）";
            return null;
        }
    }

    public static string SelfTest()
    {
        LastError = null;
        LastSelfTestOk = false;
        string real = Dir;
        string temp = Path.Combine(Application.StartupPath, "data", "_selftest", Guid.NewGuid().ToString("N"));
        try
        {
            Dictionary<string, string> before = HashDir(real);
            Directory.CreateDirectory(temp);
            overrideDir = temp;
            List<DeckCardRecord> cards = new List<DeckCardRecord>();
            DeckCardRecord a = new DeckCardRecord();
            a.Slot = "Infantry"; a.Unit = "RIFLES"; a.Vet = 0; a.Transport = "M113"; a.UnitPrice = 50; a.TransportPrice = 15; cards.Add(a);
            DeckCardRecord b = new DeckCardRecord();
            b.Slot = "Tanks"; b.Unit = "TANKS"; b.Vet = 0; b.Transport = null; b.UnitPrice = 150; cards.Add(b);
            string n1 = "selftest_" + Guid.NewGuid().ToString("N");
            string p1 = Save(n1, "BEL_16e_Mecanisee_multi", "比利时第16装甲师", cards);
            if (p1 == null) throw new Exception("保存：" + LastError);
            DeckFile f1 = Load(p1);
            if (f1 == null || f1.Cards.Count != 2 || f1.Division != "BEL_16e_Mecanisee_multi") throw new Exception("读回失败：" + LastError);
            byte[] originalBytes = File.ReadAllBytes(p1);
            cards[0].Unit = "RIFLES_OVERWRITE";
            string p1b = Save(n1, "BEL_16e_Mecanisee_multi", "比利时第16装甲师", cards);
            if (p1b == null) throw new Exception("覆盖保存失败：" + LastError);
            string[] backups = Directory.GetFiles(temp, Path.GetFileName(p1) + ".bak-*");
            if (backups.Length == 0) throw new Exception("覆盖后没有备份");
            if (!SameBytes(File.ReadAllBytes(backups[0]), originalBytes)) throw new Exception("备份内容与覆盖前原文不一致");
            byte[] afterOverwrite = File.ReadAllBytes(p1);
            TestFailReplace = true;
            string failReplace = Save(n1, "BEL_16e_Mecanisee_multi", "比利时第16装甲师", cards);
            TestFailReplace = false;
            if (failReplace != null || SameBytes(File.ReadAllBytes(p1), afterOverwrite) == false) throw new Exception("替换失败时原文件未保留");
            if (!File.Exists(backups[0])) throw new Exception("替换失败时备份丢失");
            TestFailWrite = true;
            string failWrite = Save(n1, "BEL_16e_Mecanisee_multi", "比利时第16装甲师", cards);
            TestFailWrite = false;
            if (failWrite != null || !SameBytes(File.ReadAllBytes(p1), afterOverwrite)) throw new Exception("写入失败时原文件未保留");
            string p2 = Duplicate(p1, n1 + "_copy");
            if (p2 == null) throw new Exception("复制失败：" + LastError);
            string p3 = Rename(p2, n1 + "_renamed");
            if (p3 == null) throw new Exception("重命名失败：" + LastError);
            DeckFile f2 = Load(p3);
            if (f2 == null || f2.Cards.Count != 2) throw new Exception("重命名后读回失败");
            string bad = Path.Combine(temp, "bad.json");
            File.WriteAllText(bad, "{broken", Encoding.UTF8);
            if (Load(bad) != null) throw new Exception("损坏 JSON 被当成有效卡组");
            Dictionary<string, string> after = HashDir(real);
            if (before.Count != after.Count) throw new Exception("真实卡组目录文件数量变化");
            foreach (KeyValuePair<string, string> kv in before)
                if (!after.ContainsKey(kv.Key) || after[kv.Key] != kv.Value) throw new Exception("真实卡组被修改：" + kv.Key);
            LastSelfTestOk = true;
            return "deckio OK 2 cards / duplicate / rename / overwrite+failure safety / corrupt rejected / real decks unchanged";
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return "deckio FAIL " + LastError;
        }
        finally
        {
            TestFailWrite = false;
            TestFailReplace = false;
            overrideDir = null;
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); string parent = Path.GetDirectoryName(temp); if (Directory.Exists(parent) && Directory.GetFileSystemEntries(parent).Length == 0) Directory.Delete(parent); } catch { }
        }
    }

    static bool SameBytes(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static Dictionary<string, string> HashDir(string dir)
    {
        Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(dir)) return map;
        using (SHA256 sha = SHA256.Create())
        {
            foreach (string f in Directory.GetFiles(dir, "*.json"))
            {
                byte[] b = File.ReadAllBytes(f);
                map[f] = Convert.ToBase64String(sha.ComputeHash(b));
            }
        }
        return map;
    }

    public static string Duplicate(string path, string newName)
    {
        DeckFile f = Load(path);
        if (f == null) return null;
        string target = PathFor(newName);
        if (File.Exists(target)) { LastError = "目标卡组已存在"; return null; }
        return Save(newName, f.Division, f.DivisionName, f.Cards);
    }

    public static string Rename(string path, string newName)
    {
        DeckFile f = Load(path);
        if (f == null) return null;
        string target = PathFor(newName);
        if (File.Exists(target)) { LastError = "目标卡组已存在"; return null; }
        string saved = Save(newName, f.Division, f.DivisionName, f.Cards);
        if (saved == null) return null;
        try { File.Delete(path); }
        catch (Exception ex)
        {
            try { File.Delete(saved); } catch { }
            LastError = "删除旧卡组失败：" + ex.Message;
            return null;
        }
        return saved;
    }

    static string SafeName(string name)
    {
        string s = (name ?? "").Trim();
        if (s.Length == 0) s = "deck";
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        s = s.Replace('\\', '_').Replace('/', '_').Replace(':', '_').Replace('*', '_').Replace('?', '_');
        s = s.Replace('"', '_').Replace('<', '_').Replace('>', '_').Replace('|', '_');
        return s.Trim();
    }
}

public class NameDialog : Form
{
    TextBox txt;
    public string Value;

    public static string Ask(IWin32Window owner, string def)
    {
        return Ask(owner, "保存卡组", def);
    }

    public static string Ask(IWin32Window owner, string title, string def)
    {
        using (NameDialog d = new NameDialog(title))
        {
            d.txt.Text = def ?? "";
            if (d.ShowDialog(owner) == DialogResult.OK)
            {
                string v = d.txt.Text.Trim();
                return v.Length == 0 ? null : v;
            }
        }
        return null;
    }

    public NameDialog() : this("保存卡组") { }

    public NameDialog(string title)
    {
        Text = string.IsNullOrEmpty(title) ? "保存卡组" : title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(400, 148);
        BackColor = Endfield.BgBase;
        ForeColor = Endfield.Txt;
        Font = Endfield.FBase;

        Label l = new Label();
        l.AutoSize = true;
        l.Location = new Point(18, 18);
        l.BackColor = Endfield.BgBase;
        l.ForeColor = Endfield.Txt;
        l.Text = "卡组名称";
        l.UseMnemonic = false;
        Controls.Add(l);

        txt = new TextBox();
        txt.Bounds = new Rectangle(18, 44, 364, 26);
        txt.BackColor = Endfield.BgLayer1;
        txt.ForeColor = Endfield.Txt;
        txt.BorderStyle = BorderStyle.FixedSingle;
        txt.Font = Endfield.FBase;
        Controls.Add(txt);

        Button ok = new Button();
        ok.Text = "保存";
        ok.Bounds = new Rectangle(206, 92, 84, 30);
        ok.UseMnemonic = false;
        Endfield.StyleButton(ok, true);
        ok.DialogResult = DialogResult.OK;
        Controls.Add(ok);

        Button cancel = new Button();
        cancel.Text = "取消";
        cancel.Bounds = new Rectangle(298, 92, 84, 30);
        cancel.UseMnemonic = false;
        Endfield.StyleButton(cancel, false);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
        Shown += delegate { txt.Focus(); txt.SelectAll(); };
    }
}

public class DeckLibraryForm : Form
{
    Endfield.TListView list;
    public string SelectedPath;
    Label footer;

    public DeckLibraryForm()
    {
        Text = "卡组库";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(720, 460);
        BackColor = Endfield.BgBase;
        ForeColor = Endfield.Txt;
        Font = Endfield.FBase;
        MinimizeBox = false;

        list = new Endfield.TListView();
        list.Bounds = new Rectangle(18, 18, 684, 356);
        list.Columns.Add("名称", 220);
        list.Columns.Add("师团", 240);
        list.Columns.Add("卡数", 70);
        list.Columns.Add("更新时间", 140);
        list.Columns.Add("", 0);
        list.DoubleClick += delegate { LoadSelected(); };
        Controls.Add(list);
        list.Columns[4].Width = Math.Max(0, list.ClientSize.Width - (220 + 240 + 70 + 140) - 4);

        Button load = MakeBtn("载入", 76, 170, true, delegate { LoadSelected(); });
        Button del = MakeBtn("删除", 76, 254, false, delegate { DeleteSelected(); });
        Button rename = MakeBtn("重命名", 84, 338, false, delegate { RenameSelected(); });
        Button copy = MakeBtn("复制", 76, 430, false, delegate { DuplicateSelected(); });
        Button reveal = MakeBtn("打开目录", 96, 514, false, delegate { Reveal(); });
        Button close = MakeBtn("关闭", 76, 618, false, delegate { Close(); });

        footer = new Label();
        footer.AutoSize = false;
        footer.Bounds = new Rectangle(18, 424, 684, 20);
        footer.BackColor = Endfield.BgBase;
        footer.ForeColor = Endfield.Txt2;
        footer.Font = Endfield.FSmall;
        footer.Text = "目录：" + DeckStore.Dir;
        footer.UseMnemonic = false;
        Controls.Add(footer);

        Reload();
    }

    Button MakeBtn(string text, int w, int x, bool primary, EventHandler h)
    {
        Button b = new Button();
        b.Text = text;
        b.Bounds = new Rectangle(x, 388, w, 30);
        b.UseMnemonic = false;
        Endfield.StyleButton(b, primary);
        b.Click += h;
        Controls.Add(b);
        return b;
    }

    void Reload()
    {
        list.BeginUpdate();
        list.Items.Clear();
        List<DeckFileInfo> infos = DeckStore.List();
        foreach (DeckFileInfo info in infos)
        {
            ListViewItem it = new ListViewItem(info.Name);
            it.SubItems.Add(info.DivisionName == null ? "" : info.DivisionName);
            it.SubItems.Add(info.Cards.ToString());
            it.SubItems.Add(info.Updated == null ? "" : info.Updated);
            it.Tag = info.Path;
            list.Items.Add(it);
        }
        list.EndUpdate();
        footer.Text = DeckStore.LastError == null ? ("目录：" + DeckStore.Dir) : ("错误：" + DeckStore.LastError);
    }

    void LoadSelected()
    {
        if (list.SelectedItems.Count == 0) { MessageBox.Show(this, "请先选择一套卡组。", "卡组库"); return; }
        SelectedPath = (string)list.SelectedItems[0].Tag;
        DialogResult = DialogResult.OK;
        Close();
    }

    void DeleteSelected()
    {
        if (list.SelectedItems.Count == 0) return;
        string path = (string)list.SelectedItems[0].Tag;
        if (MessageBox.Show(this, "删除这套卡组？\n" + Path.GetFileName(path), "卡组库",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        try { File.Delete(path); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "删除失败"); }
        Reload();
    }

    void RenameSelected()
    {
        if (list.SelectedItems.Count == 0) { MessageBox.Show(this, "请先选择一套卡组。", "卡组库"); return; }
        string path = (string)list.SelectedItems[0].Tag;
        string oldName = list.SelectedItems[0].Text;
        string name = NameDialog.Ask(this, "重命名卡组", oldName);
        if (string.IsNullOrEmpty(name) || name == oldName) return;
        if (File.Exists(DeckStore.PathFor(name)))
        {
            MessageBox.Show(this, "已存在同名卡组：\n" + name, "重命名卡组", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string np = DeckStore.Rename(path, name);
        if (np == null) MessageBox.Show(this, "重命名失败。", "卡组库");
        else Reload();
    }

    void DuplicateSelected()
    {
        if (list.SelectedItems.Count == 0) { MessageBox.Show(this, "请先选择一套卡组。", "卡组库"); return; }
        string path = (string)list.SelectedItems[0].Tag;
        string oldName = list.SelectedItems[0].Text;
        string name = NameDialog.Ask(this, "复制卡组", oldName + " 副本");
        if (string.IsNullOrEmpty(name)) return;
        if (File.Exists(DeckStore.PathFor(name)))
        {
            MessageBox.Show(this, "已存在同名卡组：\n" + name, "复制卡组", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (DeckStore.Duplicate(path, name) == null) MessageBox.Show(this, "复制失败。", "卡组库");
        else Reload();
    }

    void Reveal()
    {
        try { Process.Start("explorer.exe", "/select,\"" + DeckStore.Dir + "\""); }
        catch { }
    }
}
