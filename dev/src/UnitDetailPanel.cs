// UnitInspekteurDerWARNOboo — GDI+ 自绘单位详情面板
// 设计对标 waryes.com：装甲俯视图 / 分区折叠卡片 / 数值语义着色 / 武器卡片分组
// 依赖：主程序的数据模型（PatchNotesCore.UnitInfo / WeaponSig）
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

public class UnitDetailPanel : Panel {
#if DPI_CANDIDATE
    internal Action<string> CopyProbe;
#endif
    // ===== 主题色（终末地工业编辑风，见 endfield-theme.cs）=====
    static readonly Color C_BG     = Endfield.BgBase;
    static readonly Color C_PANEL  = Endfield.BgLayer1;
    static readonly Color C_LINE   = Endfield.Line1;
    static readonly Color C_LINE2  = Endfield.Line2;
    static readonly Color C_TXT    = Endfield.Txt;
    static readonly Color C_DIM    = Endfield.Txt2;
    static Color C_ACC { get { return Endfield.Accent; } }
    // 属性名/参数名的"淡白"：TextRenderer(GDI) 不支持 alpha，故预先算好叠在卡片底色上的合成灰
    //   卡片底 ≈ BgBase(16,17,16) 上盖 BgLayer1 @81% ≈ (22,24,22)；白色(245,245,240) 按 45% 合成
    static readonly Color C_TXT_SOFT = Color.FromArgb(122, 123, 120);

    // 档位 token → 中/英文（GDConstants.ndf 注释：Value_1 Bad … Value_6 Exceptional；
    // 中文为官方译名：差劲/略差/适中/良好/极佳/非凡）
    static readonly Dictionary<string, string[]> TIER_WORD = new Dictionary<string, string[]> {
        {"Value_1", new[]{"差劲","Bad"}},        {"Value_2", new[]{"略差","Mediocre"}},
        {"Value_3", new[]{"适中","Normal"}},     {"Value_4", new[]{"良好","Good"}},
        {"Value_5", new[]{"极佳","Very good"}},  {"Value_6", new[]{"非凡","Exceptional"}},
    };
    static Color C_CYAN { get { return Endfield.Accent; } }   // 单一强调色槽位
    static readonly Color C_GOOD   = Endfield.Ok;
    static readonly Color C_MID    = Endfield.Txt2;
    static readonly Color C_BAD    = Endfield.Err;

    // ===== 字体（共享主题字体，勿 Dispose）=====
    Font fTitle, fTitleBig, fGroup, fName, fBase, fBold, fSmall, fTiny, fBig, fMono;
    // [UIB] 头部「基本信息 / 特性 / 老练度」三块共用的大字号：10pt，明显大于 FSmall(8.25pt)
    // 单独新建而不复用 FBase(9pt)，否则只大 0.75pt 看不出来
    public static readonly Font FChip = Endfield.MakeFont("IBM Plex Sans SC", 10f, FontStyle.Regular, "Microsoft YaHei UI");
    // ===== 数据 =====
    string displayName = "";
    PatchNotesCore.UnitInfo u;
    string thumbnailKind;
    List<PatchNotesCore.WeaponSig> ws = new List<PatchNotesCore.WeaponSig>();
    Dictionary<string, double[]> th;
    // 评价档位表（来自核心解析的 GDConstants.ndf Paliers*，由 SetUnit 传入）
    List<double> tOptV, tOptAirV, tStlV, tAgiV;
    List<string> tOptL, tOptAirL, tStlL, tAgiL;
    bool langEn;
    readonly HashSet<string> collapsed = new HashSet<string>();
    readonly List<object[]> hits = new List<object[]>();   // [Rectangle, key]
    string hoverKey = null;
    string lastUnitId, lastVersion;
    int selectedWeapon;
    bool traitsExpanded;
    readonly List<DivisionItem> availableDivs = new List<DivisionItem>();
    string divisionStatus = "";
    bool divisionPopupOpen;
    int divisionPopupScroll;
    Rectangle divisionButtonRect;
    Rectangle divisionPopupRect;
    Rectangle heroSourceRect;
    Rectangle heroTargetRect;
    double heroAspectError = -1;
    int divisionHover = -1;
    ToolTip detailTip;
    readonly List<Rectangle> weaponRows = new List<Rectangle>();
    bool weaponPositionsValid;

    // ===== [UIB] 特性 / 老练度 =====
    PatchNotesCore.TraitTables tr;                                  // 四张表（由 SetUnit 传入）
    int xpLevel = 0;                                                // 老练度档位 0..3
    readonly HashSet<string> traitsOff = new HashSet<string>();     // 被关掉的可切换特性
    // [UIB] 性能：本单有哪些特性带数值效果（SetUnit 时算一次，绘制时直接查）
    readonly HashSet<string> traitsWithFx = new HashSet<string>(StringComparer.Ordinal);
    // [UIB] 性能：各卡片内容高度缓存（key = 卡片名 + 宽度）；数据/语言/尺寸变化时清空
    readonly Dictionary<string, int> cardHeights = new Dictionary<string, int>(StringComparer.Ordinal);
    Rectangle xpBox;                                                // 老练度下拉盒子
    bool xpOpen;                                                    // 下拉是否展开
    bool othDefaultCollapsed;                                       // 「其他」卡片的默认折叠态
    /// 基准副本：每件武器的 Params + 会被修正的单位级字段（还原点）
    readonly Dictionary<int, Dictionary<string, double>> baseParams = new Dictionary<int, Dictionary<string, double>>();
    readonly Dictionary<string, string> baseUnit = new Dictionary<string, string>();
    /// 散布不在 Params 里，单独存基准（NaN 表示原本没有）
    readonly Dictionary<int, double[]> baseDisp = new Dictionary<int, double[]>();
    /// 汇总后的生效修饰（key = scope + "|" + field）
    readonly Dictionary<string, FxAgg> agg = new Dictionary<string, FxAgg>();
    readonly List<string> noteUnmodeled = new List<string>();// 未建模或无可用数值
    readonly List<string> noteAura = new List<string>();     // 纯友军光环（作用于附近友军，不计入本单位）
    readonly List<string> noteEnemy = new List<string>();    // 作用于敌方（不计入本单位）
    class FxAgg {
        public string F, Label, Unit, Scope;
        public double Mul = 1, Pct, Add;
        public double? Abs;
        public readonly List<string> Srcs = new List<string>();
    }

    public UnitDetailPanel() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
               | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoScroll = true;
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
        BackColor = C_BG;
        fTitle = Endfield.FTitle;
        fTitleBig = Endfield.FTitleBig;
        fGroup = Endfield.FGroup;
        fName  = Endfield.FName;
        fBase  = Endfield.FBase;
        fBold  = Endfield.FBold;
        fSmall = Endfield.FSmall;
        fTiny  = Endfield.FTiny;
        fBig   = Endfield.FBig;
        fMono  = Endfield.FMonoS;
        detailTip = new ToolTip();
        detailTip.InitialDelay = 450;
        detailTip.ReshowDelay = 80;
        detailTip.AutoPopDelay = 7000;
    }

    // ================= 对外接口 =================
    public void SetUnit(string name, PatchNotesCore.UnitInfo unit, List<PatchNotesCore.WeaponSig> weapons,
                        Dictionary<string, double[]> thresholds, bool english,
                        List<double> optV, List<string> optL, List<double> optAirV, List<string> optAirL,
                        List<double> stlV, List<string> stlL, List<double> agiV, List<string> agiL,
                        PatchNotesCore.TraitTables traits) {
        RestoreBase();                       // 先把上一个单位的数值还原，避免把修正写进它的数据
        bool sameUnit = unit != null && unit.Id == lastUnitId && AppState.CurrentVersion == lastVersion;
        Point oldScroll = AutoScrollPosition;
        tr = traits;
        tOptV = optV; tOptL = optL; tOptAirV = optAirV; tOptAirL = optAirL;
        tStlV = stlV; tStlL = stlL; tAgiV = agiV; tAgiL = agiL;
        displayName = name;
        u = unit;
        thumbnailKind = UnitThumbnail.Kind(u, AppState.CurrentVersion);
        ws = weapons == null ? new List<PatchNotesCore.WeaponSig>() : weapons;
        th = thresholds;
        langEn = english;
        // 同一单位/快照返回时保留老练度、特性、折叠和武器选择；换单位/快照才复位。
        if (!sameUnit) {
            CloseDivisionPopup();
            collapsed.Clear();
            xpLevel = XpOptions()[0];
            traitsOff.Clear();
            selectedWeapon = 0;
            traitsExpanded = false;
        } else {
            if (!XpHasLevel(xpLevel)) xpLevel = XpOptions()[0];
            if (selectedWeapon < 0 || selectedWeapon >= (ws == null ? 0 : ws.Count)) selectedWeapon = 0;
        }
        xpOpen = false;
        othDefaultCollapsed = collapsed.Contains("oth");
        // 记录基准副本
        baseParams.Clear();
        for (int i = 0; i < ws.Count; i++) baseParams[i] = new Dictionary<string, double>(ws[i].Params);
        baseDisp.Clear();
        for (int i = 0; i < ws.Count; i++) baseDisp[i] = new double[] { ws[i].DispMax ?? double.NaN, ws[i].DispMin ?? double.NaN };
        baseUnit.Clear();
        if (u != null) {
            baseUnit["Speed"] = u.Speed; baseUnit["VisionStandard"] = u.VisionStandard;
            baseUnit["OpticStandard"] = u.OpticStandard; baseUnit["OpticLow"] = u.OpticLow; baseUnit["OpticHigh"] = u.OpticHigh;
            baseUnit["Concealment"] = u.Concealment; baseUnit["Dangerousness"] = u.Dangerousness;
            baseUnit["SupplyCapacity"] = u.SupplyCapacity;
        }
        if (!sameUnit) AutoScrollPosition = new Point(0, 0);
        BuildTraitFxIndex();          // [UIB] 特性是否带数值效果 → 一次性算好
        cardHeights.Clear();          // [UIB] 换单位 → 卡片高度缓存作废
        lastUnitId = unit == null ? null : unit.Id;
        lastVersion = AppState.CurrentVersion;
        ApplyMods();
        Invalidate();
    }
    public void SetLang(bool english) { langEn = english; cardHeights.Clear(); Invalidate(); }
    public void SetAvailableDivisions(List<DivisionItem> divisions, string status) {
        availableDivs.Clear();
        if (divisions != null) {
            foreach (DivisionItem d in divisions) if (d != null) availableDivs.Add(d);
            availableDivs.Sort(delegate(DivisionItem a, DivisionItem b) { return string.Compare(a.Zh, b.Zh, StringComparison.CurrentCulture); });
        }
        CloseDivisionPopup();
        divisionStatus = status ?? "";
        Invalidate();
    }
    public void Clear() { RestoreBase(); u = null; ws = new List<PatchNotesCore.WeaponSig>(); agg.Clear(); lastUnitId = null; availableDivs.Clear(); divisionStatus = ""; Invalidate(); }

    // ================= [UIB] 特性 / 老练度：修饰计算与应用 =================
    static double Dbl(string s) { var n = NumOf(s); return n.HasValue ? n.Value : 0; }
    static string SetNum(double v) {
        return Math.Abs(v - Math.Round(v)) < 0.0001
            ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
            : v.ToString("0.##", CultureInfo.InvariantCulture);
    }
    void SetUnitField(string k, string v) {
        if (u == null) return;
        switch (k) {
            case "Speed": u.Speed = v; break;
            case "VisionStandard": u.VisionStandard = v; break;
            case "OpticStandard": u.OpticStandard = v; break;
            case "OpticLow": u.OpticLow = v; break;
            case "OpticHigh": u.OpticHigh = v; break;
            case "Concealment": u.Concealment = v; break;
            case "Dangerousness": u.Dangerousness = v; break;
            case "SupplyCapacity": u.SupplyCapacity = v; break;
        }
    }
    /// <summary>把武器参数与单位级字段还原成基准值</summary>
    void RestoreBase() {
        if (u == null) return;
        foreach (var kv in baseParams) {
            if (kv.Key < 0 || kv.Key >= ws.Count) continue;
            foreach (var p in kv.Value) ws[kv.Key].Params[p.Key] = p.Value;
        }
        foreach (var kv in baseDisp) {
            if (kv.Key < 0 || kv.Key >= ws.Count) continue;
            ws[kv.Key].DispMax = double.IsNaN(kv.Value[0]) ? (double?)null : kv.Value[0];
            ws[kv.Key].DispMin = double.IsNaN(kv.Value[1]) ? (double?)null : kv.Value[1];
        }
        foreach (var kv in baseUnit) SetUnitField(kv.Key, kv.Value);
    }
    static PatchNotesCore.FxMod CloneFx(PatchNotesCore.FxMod m, string src) {
        return new PatchNotesCore.FxMod {
            T = m.T, Op = m.Op, V = m.V, Dmg = m.Dmg, Tag = m.Tag, Src = src,
            Trait = m.Trait, Lbl = m.Lbl, Range = m.Range, Cond = m.Cond, Ot = m.Ot,
        };
    }
    /// <summary>收集当前生效的修饰：老练度档位 + 未关闭的 Cap 能力</summary>
    List<PatchNotesCore.FxMod> CollectFx() {
        var list = new List<PatchNotesCore.FxMod>();
        if (tr == null || u == null) return list;
        // 1) 老练度档位的效果包
        List<PatchNotesCore.XpLevel> lv;
        if (u.XpPack != null && tr.Xp.TryGetValue(u.XpPack, out lv) && xpLevel >= 0 && xpLevel < lv.Count) {
            foreach (var pn in lv[xpLevel].Packs) {
                List<PatchNotesCore.FxMod> fx;
                if (tr.Packs.TryGetValue(pn, out fx)) foreach (var m in fx) list.Add(CloneFx(m, pn));
            }
        }
        // 2) 单位自身的 Cap 能力（对应特性被关掉就整条跳过）
        //    契约：能否作用于自身由 TargetMySelf / TargetInSelf 判定（核心已折成 CapInfo.Aura）；
        //    光环能力的 Pack 为 null，绝不能算到本单位头上（例如 Capacite_MilitaryPolice 曾误算成
        //    "压制自愈 +1.25/s"）。这里跳过，改由 noteAura 在说明行里标出。
        foreach (var capName in u.SkillList) {
            PatchNotesCore.CapInfo ci;
            if (!tr.Caps.TryGetValue(capName, out ci)) continue;
            if (ci.Pack == null) {
                // 光环 / 作用于敌方 / 无自身效果：一律不算到本单位，只在说明行标出
                if (ci.Trait == null || !traitsOff.Contains(ci.Trait)) {
                    string nm0 = ci.Lbl ?? capName;
                    if (ci.Enemy) { if (!noteEnemy.Contains(nm0)) noteEnemy.Add(nm0); }
                    else if (ci.Aura) { if (!noteAura.Contains(nm0)) noteAura.Add(nm0); }
                    else if (!noteUnmodeled.Contains(nm0)) noteUnmodeled.Add(nm0);
                }
                continue;
            }
            if (ci.Trait != null && traitsOff.Contains(ci.Trait)) continue;
            List<PatchNotesCore.FxMod> fx;
            if (!tr.Packs.TryGetValue(ci.Pack, out fx)) continue;
            foreach (var m in fx) {
                var c = CloneFx(m, capName);
                c.Trait = ci.Trait; c.Lbl = ci.Lbl; c.Range = ci.Range; c.Cond = ci.Cond;
                list.Add(c);
            }
        }
        return list;
    }
    /// <summary>聚合 + 应用到数据（照 unit-traits.js 的 summarize/evalOp 规则）</summary>
    void ApplyMods() {
        cardHeights.Clear();          // [UIB] 老练度/特性变了 → 卡片内容（Δ/说明行）跟着变，高度缓存作废
        RestoreBase();
        agg.Clear(); noteUnmodeled.Clear(); noteAura.Clear(); noteEnemy.Clear();
        if (tr == null || u == null) return;
        foreach (var m in CollectFx()) {
            var f = PatchNotesCore.MapEffect(m.T, m.Dmg, m.Ot);
            bool special = m.T == "TUnitEffectIncreaseDamageTakenDescriptor"
                        || m.T == "TUnitEffectHealOverTimeDescriptor"
                        || m.T == "TUnitEffectIncreaseOpticalStrengthDescriptor";
            if (f == null) {
                // 纯标记类（抬标签 / 显示图标）对玩家没有意义，直接跳过：
                // 既不进说明行，也不落进「未建模」那行（否则又会显示 RaiseTag / ShowLabelIcon 这类内部类型名）
                if (m.T == "TUnitEffectRaiseTagDescriptor" || m.T == "TUnitEffectShowLabelIconDescriptor") continue;
                if (!noteUnmodeled.Contains(m.T)) noteUnmodeled.Add(m.T);
                continue;
            }
            string op = special ? (m.T == "TUnitEffectHealOverTimeDescriptor" ? "abs" : (m.Op ?? "pct")) : m.Op;
            if (m.V == null || op == null) { if (!noteUnmodeled.Contains(m.T)) noteUnmodeled.Add(m.T); continue; }
            // [UIB] 键名归一：核心 MapEffect 对「齐射间隔」返回 TimeBetweenTwoSalves（多一个 e），
            // 而 Params 里实际的参数名是 TimeBetweenTwoSalvos（见核心 PLABEL / HTML 侧 WAMMO）。
            // 不归一的话齐射间隔的修正会静默失效。已在报告里反馈给上级，核心修好后这行可删。
            string fkey = f.F == "TimeBetweenTwoSalves" ? "TimeBetweenTwoSalvos" : f.F;
            string key = f.Scope + "|" + fkey;
            FxAgg a;
            if (!agg.TryGetValue(key, out a)) { a = new FxAgg { F = fkey, Label = f.Label, Unit = f.Unit, Scope = f.Scope }; agg[key] = a; }
            if (op == "mul") a.Mul *= m.V.Value;
            else if (op == "pct") a.Pct += m.V.Value;
            else if (op == "add") a.Add += m.V.Value;
            else if (op == "abs") a.Abs = (a.Abs == null || m.V.Value > a.Abs.Value) ? m.V.Value : a.Abs;
            string src = (m.Lbl ?? m.Src ?? "") + (m.Range.HasValue && m.Range.Value > 0 ? "@" + ((long)m.Range.Value) + "m" : "")
                       + (m.Cond != null && m.Cond.Count > 0 ? "[" + string.Join("+", m.Cond.ToArray()) + "]" : "");
            if (!a.Srcs.Contains(src)) a.Srcs.Add(src);
        }
        // 应用到武器参数
        foreach (var kv in agg) {
            if (kv.Value.Scope != "w") continue;
            for (int i = 0; i < ws.Count; i++) {
                if (kv.Value.F == "DispersionAtMaxRangeGRU") { if (ws[i].DispMax != null) ws[i].DispMax = ApplyOp(ws[i].DispMax.Value, kv.Value); continue; }
                if (kv.Value.F == "DispersionAtMinRangeGRU") { if (ws[i].DispMin != null) ws[i].DispMin = ApplyOp(ws[i].DispMin.Value, kv.Value); continue; }
                double bv;
                if (!ws[i].Params.TryGetValue(kv.Value.F, out bv)) continue;
                ws[i].Params[kv.Value.F] = ApplyOp(bv, kv.Value);
            }
        }
        // 应用到单位级字段
        foreach (var kv in agg) {
            if (kv.Value.Scope != "u") continue;
            string fld = null; string src = null;
            switch (kv.Value.F) {
                case "@speed": fld = "Speed"; src = "Speed"; break;
                case "@visionGRU": fld = "VisionStandard"; src = "VisionStandard"; break;
                case "@oS": fld = "OpticStandard"; src = "OpticStandard"; break;
                case "@oL": fld = "OpticLow"; src = "OpticLow"; break;
                case "@oH": fld = "OpticHigh"; src = "OpticHigh"; break;
                case "@concealment": fld = "Concealment"; src = "Concealment"; break;
                case "@dangerousness": fld = "Dangerousness"; src = "Dangerousness"; break;
                case "@supply": fld = "SupplyCapacity"; src = "SupplyCapacity"; break;
            }
            if (fld == null) continue;
            SetUnitField(fld, SetNum(ApplyOp(Dbl(baseUnit[src]), kv.Value)));
        }
        // 「其他」卡片：有修正时自动展开，回到无修正时恢复默认
        bool hasFx = xpLevel > 0 || traitsOff.Count > 0;
        if (hasFx) collapsed.Remove("oth"); else if (othDefaultCollapsed) collapsed.Add("oth"); else collapsed.Remove("oth");
    }
    static double ApplyOp(double baseVal, FxAgg a) {
        // abs 分支 = TUnitEffectHealOverTimeDescriptor（压制自愈）：不走 ValueModifierSystem，
        // 由 AddHeal @0x140713130 逐条 push 进伤害状态对象 +0x30 的 {float; EDamageType} 表。
        // 布局/写入/Reset 已逆向确定，但**多条来源如何合成（求和 or 取最大）尚未取得证据** ——
        // 见《任务-HealOverTime合成规则-结论.md》。此处保留"取最大"是已知的未验证近似。
        if (a.Abs.HasValue) return a.Abs.Value;
        // 引擎合成规则（逆向 WARNO.exe 0x14099D3D0）：(基准 + Σ加) × (1 + Σ百分比/100) × Π乘数
        // —— 与 unit-traits.js / unit-inspector.js 的 applyAgg 同语义，改一处必须同步改另一处
        return (baseVal + a.Add) * (1 + a.Pct / 100.0) * a.Mul;
    }
    /// <summary>基准 → 生效值 的差值字符串（无变化返回 null）</summary>
    string DeltaOfWeapon(string key, double baseVal) {
        FxAgg a;
        if (!agg.TryGetValue("w|" + key, out a)) return null;
        double nv = ApplyOp(baseVal, a);
        double d = nv - baseVal;
        if (Math.Abs(d) < 0.0005) return null;
        return "(" + (d > 0 ? "+" : "") + SetNum(Math.Round(d, 3)) + ")";
    }
    /// <summary>单位级字段的差值（基准取自 baseUnit）</summary>
    string DeltaUnit(string field, string baseKey) {
        FxAgg a;
        if (!agg.TryGetValue("u|" + field, out a)) return null;
        string bs;
        if (!baseUnit.TryGetValue(baseKey, out bs)) return null;
        double bv = Dbl(bs);
        double nv = ApplyOp(bv, a);
        double d = nv - bv;
        if (Math.Abs(d) < 0.0005) return null;
        return "(" + (d > 0 ? "+" : "") + SetNum(Math.Round(d, 3)) + ")";
    }
    FxAgg AggOf(string field) { FxAgg a; return agg.TryGetValue("u|" + field, out a) ? a : null; }
    /// <summary>该特性的能力是否挂载了可用数值效果（绘制期直接查缓存）</summary>
    bool TraitHasEffect(string key) { return traitsWithFx.Contains(key); }
    /// <summary>[UIB] 一次性算出「哪些特性真的有数值效果」——原来是在绘制每个 chip 时现算
    /// （SkillList × Caps × Packs × MapEffect 的嵌套判断），重绘一次要跑几十遍。</summary>
    void BuildTraitFxIndex() {
        traitsWithFx.Clear();
        if (tr == null || u == null || u.Specialties == null) return;
        foreach (var key in u.Specialties) if (TraitHasEffectRaw(key)) traitsWithFx.Add(key);
    }
    bool TraitHasEffectRaw(string key) {
        if (tr == null || u == null) return false;
        foreach (var capName in u.SkillList) {
            PatchNotesCore.CapInfo ci;
            if (!tr.Caps.TryGetValue(capName, out ci) || ci.Pack == null || ci.Trait != key) continue;
            List<PatchNotesCore.FxMod> fx;
            if (!tr.Packs.TryGetValue(ci.Pack, out fx)) continue;
            foreach (var m in fx) {
                var f = PatchNotesCore.MapEffect(m.T, m.Dmg, m.Ot);
                if (f != null && m.V != null) return true;
            }
        }
        return false;
    }
    string TrName(string key) {
        if (langEn && tr != null) {
            PatchNotesCore.TraitSpec sp;
            if (tr.Spec.TryGetValue(key, out sp) && !string.IsNullOrEmpty(sp.En)) return sp.En;
        }
        var cn = PatchNotesCore.TraitCnKey(key);
        return cn ?? key.TrimStart('_');
    }
    const string XP_PACK_SF = "ExperienceLevelsPackDescriptor_XP_pack_SF_v2";
    /// <summary>[UIB] 可选老练度档位：特种部队（SF_v2 包，115 个单位）默认 1★ 起步，不提供 0★</summary>
    int[] XpOptions() {
        if (u != null && u.XpPack == XP_PACK_SF) return new int[] { 1, 2, 3 };
        return new int[] { 0, 1, 2, 3 };
    }
    bool XpHasLevel(int lv) {
        foreach (var o in XpOptions()) if (o == lv) return true;
        return false;
    }
    static readonly string[] XP_WORD_ZH = { "新兵", "受训", "老兵", "精英" };   // 游戏内官方译名
    static readonly string[] XP_WORD_EN = { "Regular", "Trained", "Veteran", "Elite" };
    string XpWord(int i) { return (i < 0 || i > 3) ? "?" : (langEn ? XP_WORD_EN[i] : XP_WORD_ZH[i]); }
    /// <summary>升到当前档位所需经验 = 单位价格 × 系数（ThresholdPriceMultiplier）</summary>
    double? XpThreshold() {
        if (tr == null || u == null || u.XpPack == null) return null;
        List<PatchNotesCore.XpLevel> lv;
        if (!tr.Xp.TryGetValue(u.XpPack, out lv) || xpLevel >= lv.Count) return null;
        var m = lv[xpLevel].Mult ?? 0;
        var p = NumOf(u.Price);
        if (!p.HasValue) return null;
        return Math.Round(p.Value * m);
    }

    // ================= 评级阈值（全库分位数）=================
    public static Dictionary<string, double[]> ComputeThresholds(IEnumerable<PatchNotesCore.UnitInfo> units) {
        var fields = new Dictionary<string, Func<PatchNotesCore.UnitInfo, string>>();
        fields["armorFront"] = x => x.ArmorFront; fields["armorSides"] = x => x.ArmorSides;
        fields["armorRear"] = x => x.ArmorRear;   fields["armorTop"] = x => x.ArmorTop;
        fields["hp"] = x => x.Hp;                 fields["speed"] = x => x.Speed;
        fields["roadSpeed"] = x => x.RoadSpeed;   fields["fuelCapacity"] = x => x.FuelCapacity;
        fields["fuelMoveDuration"] = x => x.FuelMoveDuration; fields["concealment"] = x => x.Concealment;
        fields["visionStandard"] = x => x.VisionStandard; fields["visionLow"] = x => x.VisionLow;
        fields["visionHigh"] = x => x.VisionHigh;
        fields["opticStandard"] = x => x.OpticStandard; fields["opticLow"] = x => x.OpticLow;
        fields["opticHigh"] = x => x.OpticHigh;   fields["opticAntiRadar"] = x => x.OpticAntiRadar;
        var res = new Dictionary<string, double[]>();
        var list = units.ToList();
        foreach (var kv in fields) {
            var vals = new List<double>();
            foreach (var x in list) { var n = NumOf(kv.Value(x)); if (n.HasValue) vals.Add(n.Value); }
            if (vals.Count < 8) continue;
            vals.Sort();
            int i1 = (int)Math.Round(0.25 * (vals.Count - 1)), i2 = (int)Math.Round(0.75 * (vals.Count - 1));
            res[kv.Key] = new double[] { vals[i1], vals[i2] };
        }
        return res;
    }
    /// <summary>取字符串末尾的数值（无正则：从尾部扫数字/小数点/负号）。
    /// 语义严格对齐原正则 `(-?\d+(?:\.\d+)?)\s*$`：小数点只有在「前面也是数字」时才算进数字里
    /// （例如 "HSS.820" → 820，而不是 0.82）。</summary>
    public static double? NumOf(string s) {
        if (string.IsNullOrEmpty(s)) return null;
        int i = s.Length - 1;
        while (i >= 0 && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i--;
        if (i < 0) return null;
        int end = i;
        bool digit = false;
        while (i >= 0 && s[i] >= '0' && s[i] <= '9') { digit = true; i--; }
        if (!digit) return null;
        // 小数部分：只有点号前面也是数字，才把这个点算进来（否则点属于名字，如 "Mk.12"）
        if (i >= 0 && s[i] == '.') {
            int j = i - 1;
            if (j >= 0 && s[j] >= '0' && s[j] <= '9') { i = j; while (i >= 0 && s[i] >= '0' && s[i] <= '9') i--; }
        }
        if (i >= 0 && s[i] == '-') i--;                       // 允许紧贴数字的负号
        int start = i + 1;
        double d;
        return double.TryParse(s.Substring(start, end - start + 1), NumberStyles.Any, CultureInfo.InvariantCulture, out d) ? (double?)d : null;
    }
    string Rate(string field, string raw) {
        double[] t;
        if (th == null || !th.TryGetValue(field, out t)) return null;
        var n = NumOf(raw);
        if (!n.HasValue) return null;
        if (n.Value >= t[1]) return "good";
        if (n.Value < t[0]) return "bad";
        return "mid";
    }
    Color RateColor(string cls) {
        if (cls == "good") return C_GOOD;
        if (cls == "bad") return C_BAD;
        if (cls == "mid") return C_MID;
        return C_TXT;
    }

    // ================= 绘制 =================
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var bgState = g.Save();
        g.ResetTransform();
        Form frm = FindForm();
        if (frm != null) {
            Point off = frm.PointToClient(PointToScreen(Point.Empty));
            Endfield.DrawBackdrop(g, frm.ClientSize.Width, frm.ClientSize.Height, off);
        } else {
            g.Clear(C_BG);
        }
        g.Restore(bgState);
        hits.Clear();
        int ox = AutoScrollPosition.X, oy = AutoScrollPosition.Y;
        if (u == null) {
            TextRenderer.DrawText(g, L("← 从左侧列表选择一个单位查看详细数据", "← Select a unit from the list"),
                fBase, new Point(20 + ox, 40 + oy), C_DIM);
            AutoScrollMinSize = new Size(0, 0);
            return;
        }
        int W = ClientSize.Width - 1;
        int contentW = W - 28;
        int y = oy;
        y = DrawHeader(g, 14 + ox, y, contentW);

        int gap = 16;
        int leftW = Math.Max(282, Math.Min(340, (int)(contentW * 0.38)));
        int rightW = contentW - leftW - gap;
        bool twoCols = rightW >= 320;
        if (!twoCols) leftW = contentW;
        bool air = IsAirCategory();

        if (twoCols) {
            int yL = y, yR = y;
            if (air) yL = DrawAirCard(g, 14 + ox, yL, leftW, ox, oy);
            else if (HasBlindage()) yL = DrawArmorCard(g, 14 + ox, yL, leftW, ox, oy);
            yL = DrawMovCard(g, 14 + ox, yL, leftW, ox, oy);
            yL = DrawOpticsCard(g, 14 + ox, yL, leftW, ox, oy);
            yL = DrawOtherCard(g, 14 + ox, yL, leftW, ox, oy);
            if (!air && HasAir()) yL = DrawAirCard(g, 14 + ox, yL, leftW, ox, oy);
            yR = DrawWeapons(g, 14 + leftW + gap + ox, yR, rightW, ox, oy);
            AutoScrollMinSize = new Size(0, Math.Max(yL, yR) - oy + 24);
        } else {
            y = DrawWeapons(g, 14 + ox, y, contentW, ox, oy);
            if (air) y = DrawAirCard(g, 14 + ox, y, contentW, ox, oy);
            else if (HasBlindage()) y = DrawArmorCard(g, 14 + ox, y, contentW, ox, oy);
            y = DrawMovCard(g, 14 + ox, y, contentW, ox, oy);
            y = DrawOpticsCard(g, 14 + ox, y, contentW, ox, oy);
            y = DrawOtherCard(g, 14 + ox, y, contentW, ox, oy);
            if (!air && HasAir()) y = DrawAirCard(g, 14 + ox, y, contentW, ox, oy);
            AutoScrollMinSize = new Size(0, y - oy + 24);
        }
        if (xpOpen) DrawXpList(g);
        if (divisionPopupOpen) DrawDivisionOverlay(g);
    }

    // ---------- [UIB] 老练度下拉列表（覆盖层）----------
    void DrawXpList(Graphics g) {
        int rowH = TextRenderer.MeasureText(g, "Hg", FChip).Height + 6;   // 与头部行同字号
        int[] opt = XpOptions();
        int bw = Math.Max(xpBox.Width, 96);
        int bh = opt.Length * rowH + 4;
        var box = new Rectangle(xpBox.X, xpBox.Bottom + 2, bw, bh);
        Wf.FillCard(g, box, C_PANEL, 250);
        Endfield.StrokeRect(g, box, C_ACC);
        for (int k = 0; k < opt.Length; k++) {
            int i = opt[k];
            var r = new Rectangle(box.X + 2, box.Y + 2 + k * rowH, bw - 4, rowH);
            bool on = i == xpLevel;
            bool hov = hoverKey == "xp:" + i;
            if (on) using (var b = new SolidBrush(Color.FromArgb(70, C_ACC))) g.FillRectangle(b, r);
            else if (hov) using (var b = new SolidBrush(Color.FromArgb(38, 255, 255, 255))) g.FillRectangle(b, r);
            TextRenderer.DrawText(g, i + "★ " + XpWord(i), FChip, new Point(r.X + 8, r.Y + 3), on ? C_ACC : C_TXT);
            hits.Add(new object[] { r, "xp:" + i });
        }
    }

    // ---------- 头部 ----------
    int DrawHeader(Graphics g, int x, int y, int w) {
        int px = x + 10;
        int pw = w - 20;
        int kpiW = 90, kpiH = 56, kpiGap = 8;
        int kx = px + pw - (kpiW * 2 + kpiGap);
        int nameW = Math.Max(120, kx - px - 18);

        // Measure the trait block first so the hero, bottom band and first card all use one geometry.
        int hitMark = hits.Count;
        int traitBottom = DrawTraitRow(MeasureGraphics, px, y + 84, Math.Max(180, nameW));
        if (hits.Count > hitMark) hits.RemoveRange(hitMark, hits.Count - hitMark);
        int bandY = Math.Max(y + 112, traitBottom + 6);
        int headerH = Math.Max(150, bandY - y + 34);
        DrawHero(g, new Rectangle(x - 14, y, w + 28, headerH));

        string name = string.IsNullOrEmpty(displayName)
            ? ((u.Id ?? "").StartsWith("Unit_") ? u.Id.Substring(5) : (u.Id ?? ""))
            : displayName;
        DrawKpi(g, new Rectangle(kx, y + 6, kpiW, kpiH), L("价格 CP", "PRICE"), F(u.Price), true);
        DrawKpi(g, new Rectangle(kx + kpiW + kpiGap, y + 6, kpiW, kpiH), L("生命 HP", "HEALTH"), F(u.Hp), false);

        string coal = u.Coalition;
        string coalTxt = langEn ? coal : (coal == "PACT" ? "华约" : coal == "NATO" ? "北约" : coal);
        string ctry = langEn ? Str(EN, u.Country) : Str(CN, u.Country);
        string fac = langEn ? Str(FAC_EN, u.Factory) : Str(FAC_CN, u.Factory);
        string meta = JoinMeta(coalTxt, ctry, fac);
        int metaW = Math.Max(100, kx - px - 18);
        TextRenderer.DrawText(g, meta, FChip, new Rectangle(px, y + 7, metaW, FChip.Height + 2), C_TXT,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        Rectangle nr = new Rectangle(px, y + 24, nameW, fName.Height + 6);
        TextRenderer.DrawText(g, name, fName, nr, C_TXT,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (TextRenderer.MeasureText(g, name, fName).Width > nameW) hits.Add(new object[] { nr, "name:full" });

        DrawCategoryBadges(g, px, y + 57, nameW);
        DrawTraitRow(g, px, y + 84, Math.Max(180, nameW));

        DrawMiniKpi(g, new Rectangle(kx, y + 66, kpiW, 30), PrimaryLabel(), AutoBadgePrimary());
        DrawMiniKpi(g, new Rectangle(kx + kpiW + kpiGap, y + 66, kpiW, 30), SecondaryLabel(), AutoBadgeSecondary());

        int xpY = bandY + 2;
        TextRenderer.DrawText(g, L("老练度", "VET"), fTiny, new Point(px, xpY + 4), C_DIM);
        int xcx = px + 40;
        int[] opts = XpOptions();
        for (int i = 0; i < opts.Length; i++) {
            int lv = opts[i];
            string t = lv + "★";
            Size ts = TextRenderer.MeasureText(g, t, FChip);
            Rectangle r = new Rectangle(xcx, xpY, ts.Width + 14, 20);
            bool on = lv == xpLevel;
            using (SolidBrush b = new SolidBrush(on ? C_ACC : Color.FromArgb(55, C_PANEL))) g.FillRectangle(b, r);
            Endfield.StrokeRect(g, r, on ? C_ACC : C_LINE2);
            TextRenderer.DrawText(g, t, FChip, new Point(r.X + 7, r.Y + 2), on ? Endfield.Ink : C_TXT, TextFormatFlags.NoPrefix);
            hits.Add(new object[] { r, "xp:set:" + lv });
            xcx = r.Right + 4;
        }

        int idW = 252;
        int idX = px + pw - idW;
        int divX = xcx + 8;
        int divW = Math.Min(158, Math.Max(80, idX - divX - 8));
        divisionButtonRect = new Rectangle(divX, xpY, divW, 20);
        DrawDivisionButton(g, divisionButtonRect);

        Rectangle idButton = new Rectangle(idX, bandY, idW, 28);
        DrawIdButton(g, idButton);
        return y + headerH + 4;
    }

    void DrawIdButton(Graphics g, Rectangle r) {
        using (SolidBrush b = new SolidBrush(Color.FromArgb(120, C_PANEL))) g.FillRectangle(b, r);
        Endfield.StrokeRect(g, r, C_LINE2);
        string caption = L("复制 ID", "COPY ID");
        int actionW = TextRenderer.MeasureText(g, caption, fSmall).Width + 12;
        Rectangle action = new Rectangle(r.Right - actionW, r.Y, actionW, r.Height);
        TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, u.Id ?? "", fMono, new Rectangle(r.X + 5, r.Y, r.Width - actionW - 9, r.Height),
            C_TXT_SOFT, flags | TextFormatFlags.EndEllipsis);
        Endfield.StrokeRect(g, action, C_LINE2);
        TextRenderer.DrawText(g, caption, fSmall, action, C_TXT, flags | TextFormatFlags.HorizontalCenter);
        hits.Add(new object[] { r, "id:copy" });
    }

    void DrawHero(Graphics g, Rectangle r) {
        using (SolidBrush b = new SolidBrush(Color.FromArgb(245, 16, 18, 16))) g.FillRectangle(b, r);
        using (Pen grid = new Pen(Color.FromArgb(24, C_LINE2))) {
            for (int gx = r.X; gx < r.Right; gx += 28) g.DrawLine(grid, gx, r.Top, gx, r.Bottom);
            for (int gy = r.Top; gy < r.Bottom; gy += 28) g.DrawLine(grid, r.Left, gy, r.Right, gy);
        }
        GraphicsState st = g.Save();
        g.SetClip(r, CombineMode.Intersect);
        Image img = UnitPortraits.Get(u == null ? null : u.Id);
        if (img != null && img.Width > 0 && img.Height > 0) {
            // Frame the vehicle between the identity and the stats. Sizing from the
            // artwork, rather than the window width, keeps the crop stable on resize.
            int h = r.Height;
            int w = Math.Min(r.Width, (int)Math.Round(h * 2.6));
            int left = r.X + Math.Max(0, (r.Width - w) * 54 / 100);
            Rectangle frame = new Rectangle(left, r.Y, w, h);
            double scale = Math.Max(w / (double)img.Width, h / (double)img.Height);
            int sw = Math.Max(1, (int)Math.Round(w / scale));
            int sh = Math.Max(1, (int)Math.Round(h / scale));
            heroSourceRect = new Rectangle((img.Width - sw) / 2, (img.Height - sh) * 60 / 100, sw, sh);
            heroTargetRect = frame;
            heroAspectError = Math.Abs(sw / (double)sh / (w / (double)h) - 1) * 100;
            using (ImageAttributes ia = new ImageAttributes()) {
                ColorMatrix cm = new ColorMatrix();
                cm.Matrix33 = 0.42f;
                ia.SetColorMatrix(cm);
                g.DrawImage(img, frame, heroSourceRect.X, heroSourceRect.Y, sw, sh, GraphicsUnit.Pixel, ia);
            }
            Color edge = Color.FromArgb(16, 18, 16);
            int fade = Math.Max(1, w / 6);
            Rectangle start = new Rectangle(frame.Left, frame.Top, fade, h);
            Rectangle end = new Rectangle(frame.Right - fade, frame.Top, fade, h);
            using (LinearGradientBrush brush = new LinearGradientBrush(start, edge, Color.FromArgb(0, edge), LinearGradientMode.Horizontal))
                g.FillRectangle(brush, start);
            using (LinearGradientBrush brush = new LinearGradientBrush(end, Color.FromArgb(0, edge), edge, LinearGradientMode.Horizontal))
                g.FillRectangle(brush, end);
        } else {
            Image line = UnitThumbnail.Get(thumbnailKind);
            if (line != null && line.Width > 0 && line.Height > 0) {
                int lh = Math.Min(r.Height - 12, Math.Max(24, r.Height - 12));
                int lw = Math.Max(20, line.Width * lh / Math.Max(1, line.Height));
                if (lw > (int)(r.Width * 0.46)) { lw = (int)(r.Width * 0.46); lh = Math.Max(18, line.Height * lw / Math.Max(1, line.Width)); }
                Rectangle lr = new Rectangle(r.Right - lw - 18, r.Y + (r.Height - lh) / 2, lw, lh);
                int sx = 0, sy = 0, sw = line.Width, sh = line.Height;
                double targetRatio = lr.Width / (double)Math.Max(1, lr.Height);
                if (sw / (double)sh > targetRatio) { sw = (int)Math.Round(sh * targetRatio); sx = (line.Width - sw) / 2; }
                else { sh = (int)Math.Round(sw / targetRatio); sy = (line.Height - sh) / 2; }
                heroSourceRect = new Rectangle(sx, sy, sw, sh);
                heroTargetRect = lr;
                heroAspectError = Math.Abs((sw / (double)Math.Max(1, sh)) / targetRatio - 1.0) * 100.0;
                using (ImageAttributes ia = new ImageAttributes()) {
                    ColorMatrix cm = new ColorMatrix();
                    cm.Matrix33 = 0.16f;
                    ia.SetColorMatrix(cm);
                    g.DrawImage(line, lr, sx, sy, sw, sh, GraphicsUnit.Pixel, ia);
                }
            } else {
                heroSourceRect = Rectangle.Empty;
                heroTargetRect = Rectangle.Empty;
                heroAspectError = 0;
            }
        }
        using (LinearGradientBrush sh = new LinearGradientBrush(r, Color.FromArgb(245, 15, 17, 15), Color.FromArgb(20, 15, 17, 15), LinearGradientMode.Horizontal))
            g.FillRectangle(sh, r);
        using (LinearGradientBrush sh = new LinearGradientBrush(r, Color.FromArgb(35, 15, 17, 15), Color.FromArgb(120, 15, 17, 15), LinearGradientMode.Vertical))
            g.FillRectangle(sh, r);
        g.Restore(st);
        Endfield.StrokeRect(g, r, C_LINE2);
    }

    void DrawKpi(Graphics g, Rectangle r, string label, string value, bool accent) {
        using (SolidBrush b = new SolidBrush(Color.FromArgb(220, C_PANEL))) g.FillRectangle(b, r);
        Endfield.StrokeRect(g, r, accent ? C_ACC : C_LINE2);
        TextRenderer.DrawText(g, label, fTiny, new Rectangle(r.X + 8, r.Y + 4, r.Width - 16, 14), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, value, fBig, new Rectangle(r.X + 8, r.Y + 18, r.Width - 16, 34), C_ACC, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }

    void DrawMiniKpi(Graphics g, Rectangle r, string label, string value) {
        using (SolidBrush b = new SolidBrush(Color.FromArgb(170, C_PANEL))) g.FillRectangle(b, r);
        Endfield.StrokeRect(g, r, C_LINE2);
        TextRenderer.DrawText(g, label, fTiny, new Rectangle(r.X + 5, r.Y + 2, r.Width - 10, 12), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, value, fTiny, new Rectangle(r.X + 5, r.Y + 14, r.Width - 10, 14), C_ACC, TextFormatFlags.Right | TextFormatFlags.NoPrefix);
    }

    void DrawCategoryBadges(Graphics g, int x, int y, int w) {
        int cx = x;
        string[] b = CategoryBadges();
        for (int i = 0; i < b.Length && i < 4; i++) {
            if (string.IsNullOrEmpty(b[i])) continue;
            Size s = TextRenderer.MeasureText(g, b[i], fTiny);
            Rectangle r = new Rectangle(cx, y, s.Width + 12, 20);
            if (r.Right > x + w) break;
            using (SolidBrush br = new SolidBrush(Color.FromArgb(55, C_PANEL))) g.FillRectangle(br, r);
            Endfield.StrokeRect(g, r, C_LINE2);
            TextRenderer.DrawText(g, b[i], fTiny, new Point(r.X + 6, r.Y + 4), C_TXT_SOFT, TextFormatFlags.NoPrefix);
            cx = r.Right + 6;
        }
    }

    string[] CategoryBadges() {
        var list = new List<string>();
        if (IsTrue(u.Era)) list.Add(L("爆反 ERA", "ERA"));
        if (IsAaRadarMark()) list.Add(L("雷达防空", "RADAR AA"));
        double? ecm = NumOf(u.Ecm);
        if (ecm.HasValue && ecm.Value > 0) list.Add("ECM " + Pct01(u.Ecm));
        string targets = WeaponTargets();
        if (!string.IsNullOrEmpty(targets)) list.Add(L("目标 ", "TGT ") + targets);
        if (list.Count == 0) list.Add(IsAirCategory() ? L("航空平台", "AIRFRAME") : L("常规平台", "PLATFORM"));
        return list.ToArray();
    }

    string PrimaryLabel() {
        if (IsAirCategory()) return "ECM";
        if (NumOf(u.SupplyCapacity).HasValue) return L("补给", "SUPPLY");
        return L("穿甲", "AP");
    }

    string SecondaryLabel() {
        if (IsAirCategory()) return L("速度", "SPEED");
        if (NumOf(u.SupplyCapacity).HasValue) return L("公路", "ROAD");
        if (IsInfantryCategory()) return L("隐蔽", "STEALTH");
        return L("正面", "FAV");
    }

    string AutoBadgePrimary() {
        if (IsAirCategory()) return NumOf(u.Ecm).HasValue ? Pct01(u.Ecm) : "—";
        double? ap = MaxPenetration();
        if (ap.HasValue && ap.Value > 0) return Num(ap);
        if (NumOf(u.SupplyCapacity).HasValue) return Num(NumOf(u.SupplyCapacity));
        return "—";
    }

    string AutoBadgeSecondary() {
        if (IsAirCategory()) {
            string sp = IsPlaneCategory() ? u.PlaneSpeed : u.Speed;
            return string.IsNullOrEmpty(sp) ? "—" : Speed(sp);
        }
        if (NumOf(u.SupplyCapacity).HasValue) {
            string sp = string.IsNullOrEmpty(u.RoadSpeed) ? u.Speed : u.RoadSpeed;
            return string.IsNullOrEmpty(sp) ? "—" : Speed(sp);
        }
        if (IsInfantryCategory()) return string.IsNullOrEmpty(u.Concealment) ? "—" : Fmt(u.Concealment);
        return ArmorVal(u.ArmorFront);
    }

    double? MaxPenetration() {
        double? best = null;
        if (ws != null) foreach (PatchNotesCore.WeaponSig wp in ws) if (wp.Penetration.HasValue && (!best.HasValue || wp.Penetration.Value > best.Value)) best = wp.Penetration;
        return best;
    }

    void DrawDivisionButton(Graphics g, Rectangle r) {
        bool has = availableDivs.Count > 0 && string.IsNullOrEmpty(divisionStatus);
        string text = string.IsNullOrEmpty(divisionStatus) ? (L("可用师团 ", "Divisions ") + availableDivs.Count + " ▾") : divisionStatus;
        using (SolidBrush b = new SolidBrush(Color.FromArgb(160, C_PANEL))) g.FillRectangle(b, r);
        Endfield.StrokeRect(g, r, has ? (divisionPopupOpen ? C_ACC : C_LINE2) : C_LINE);
        TextRenderer.DrawText(g, text, fTiny, new Rectangle(r.X + 7, r.Y + 4, r.Width - 12, 14),
            has ? C_ACC : C_TXT_SOFT, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (has) hits.Add(new object[] { r, "div:toggle" });
    }

    void OpenDivisionPopup() {
        if (availableDivs.Count == 0 || !string.IsNullOrEmpty(divisionStatus)) return;
        divisionPopupOpen = true;
        divisionPopupScroll = 0;
        divisionHover = -1;
        Invalidate();
    }

    void CloseDivisionPopup() {
        if (!divisionPopupOpen) return;
        divisionPopupOpen = false;
        divisionHover = -1;
        Invalidate();
    }

    static readonly Dictionary<string, Image> divEmblemCache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);

    void DrawDivisionOverlay(Graphics g) {
        if (availableDivs.Count == 0) return;
        int w = 356, headerH = 34, footerH = 20, rowH = 38;
        int visible = Math.Min(6, availableDivs.Count);
        int h = headerH + visible * rowH + footerH;
        int x = 14 + AutoScrollPosition.X;
        int y = divisionButtonRect.Bottom + 2;
        if (y + h > ClientSize.Height - 8) y = Math.Max(8, divisionButtonRect.Top - h - 2);
        divisionPopupRect = new Rectangle(x, y, w, h);
        GraphicsState st = g.Save();
        g.SetClip(divisionPopupRect);
        using (SolidBrush b = new SolidBrush(Color.FromArgb(250, C_PANEL))) g.FillRectangle(b, divisionPopupRect);
        Endfield.StrokeRect(g, divisionPopupRect, C_ACC);
        using (SolidBrush b = new SolidBrush(C_BG)) g.FillRectangle(b, x + 1, y + 1, w - 2, headerH - 1);
        TextRenderer.DrawText(g, L("可用师团清单 ", "AVAILABLE DIVISIONS ") + availableDivs.Count, fTiny, new Rectangle(x + 9, y + 7, w - 18, 16), C_ACC, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, L("Esc / 点击外部收起", "Esc / click outside to close"), fTiny, new Rectangle(x + 9, y + 19, w - 18, 14), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        int maxScroll = Math.Max(0, availableDivs.Count - 6);
        if (divisionPopupScroll > maxScroll) divisionPopupScroll = maxScroll;
        if (divisionPopupScroll < 0) divisionPopupScroll = 0;
        int firstRow = divisionPopupScroll;
        int lastRow = Math.Min(availableDivs.Count, divisionPopupScroll + 6);
        for (int i = firstRow; i < lastRow; i++) {
            int ry = y + headerH + (i - divisionPopupScroll) * rowH;
            if (ry + rowH < y + headerH || ry > y + h - footerH) continue;
            Rectangle row = new Rectangle(x + 1, ry, w - 2, rowH);
            if (i == divisionHover) using (SolidBrush b = new SolidBrush(Color.FromArgb(45, C_ACC))) g.FillRectangle(b, row);
            if (i == divisionHover) using (SolidBrush b = new SolidBrush(C_ACC)) g.FillRectangle(b, x, ry + 3, 3, rowH - 6);
            Rectangle ir = new Rectangle(x + 9, ry + 7, 24, 24);
            Image emb = DivisionEmblem(availableDivs[i]);
            if (emb != null) g.DrawImage(emb, ir); else DrawDivisionShield(g, ir);
            DivisionItem d = availableDivs[i];
            string zh = string.IsNullOrEmpty(d.Zh) ? d.Id : d.Zh;
            string en = string.IsNullOrEmpty(d.En) ? d.Id : d.En;
            TextRenderer.DrawText(g, zh, fSmall, new Rectangle(x + 41, ry + 4, w - 52, 18), C_TXT, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, en, fTiny, new Rectangle(x + 41, ry + 21, w - 52, 14), C_DIM, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (Pen p = new Pen(C_LINE)) g.DrawLine(p, x + 7, ry + rowH - 1, x + w - 7, ry + rowH - 1);
        }
        using (SolidBrush b = new SolidBrush(C_BG)) g.FillRectangle(b, x + 1, y + h - footerH, w - 2, footerH - 1);
        int first = divisionPopupScroll + 1;
        int last = Math.Min(availableDivs.Count, divisionPopupScroll + 6);
        string foot = availableDivs.Count <= 6 ? L("共 " + availableDivs.Count + " 个师团", "All " + availableDivs.Count + " divisions")
            : L("当前显示 " + first + "–" + last + " / " + availableDivs.Count + " · 向下滚动余 " + (availableDivs.Count - last) + " 项",
                "Showing " + first + "–" + last + " / " + availableDivs.Count + " · scroll for more");
        TextRenderer.DrawText(g, foot, fTiny, new Rectangle(x + 9, y + h - footerH + 4, w - 18, 14), C_DIM, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        g.Restore(st);
    }

    static Image DivisionEmblem(DivisionItem d) {
        if (d == null || string.IsNullOrEmpty(d.Id)) return null;
        Image cached;
        if (divEmblemCache.TryGetValue(d.Id, out cached)) return cached;
        try {
            string file = PatchNotesCore.EmblemFileForDivision(d.Id);
            if (string.IsNullOrEmpty(file)) return null;
            string path = Path.GetFullPath(Path.Combine(Application.StartupPath, "..", "VersionDiffTool", "Division_Emblems", file));
            if (!File.Exists(path)) return null;
            using (Image src = Image.FromFile(path)) {
                Bitmap b = new Bitmap(24, 24, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics gg = Graphics.FromImage(b)) {
                    gg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    gg.DrawImage(src, 0, 0, 24, 24);
                }
                divEmblemCache[d.Id] = b;
                return b;
            }
        } catch { return null; }
    }

    static void DrawDivisionShield(Graphics g, Rectangle r) {
        using (GraphicsPath p = new GraphicsPath()) {
            p.AddPolygon(new Point[] { new Point(r.X + 2, r.Y + 2), new Point(r.Right - 2, r.Y + 2), new Point(r.Right - 3, r.Y + 15), new Point(r.X + 12, r.Bottom - 2), new Point(r.X + 3, r.Y + 15) });
            using (Pen pen = new Pen(C_LINE2)) g.DrawPath(pen, p);
        }
        TextRenderer.DrawText(g, "?", Endfield.FTiny, new Rectangle(r.X, r.Y + 4, r.Width, 16), C_DIM, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }

    string JoinMeta(string coalition, string country, string factory) {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(coalition)) parts.Add(coalition);
        if (!string.IsNullOrEmpty(country)) parts.Add(country);
        if (!string.IsNullOrEmpty(factory)) parts.Add(factory);
        return string.Join(" · ", parts.ToArray());
    }

    int DrawTraitRow(Graphics g, int x, int y, int w) {
        int rh = TextRenderer.MeasureText(g, "Hg", FChip).Height + 6;
        TextRenderer.DrawText(g, L("特性", "Traits"), fTiny, new Point(x, y + 4), C_DIM);
        int startX = x + 54, cx = startX, cy = y, bottom = y + rh;
        int showed = 0;
        int total = u.Specialties == null ? 0 : u.Specialties.Count;
        if (total == 0) {
            TextRenderer.DrawText(g, L("无", "None"), FChip, new Point(cx, y + 3), C_TXT_SOFT);
            return y + rh;
        }
        int reserve = traitsExpanded ? 0 : 46;
        for (int i = 0; i < total; i++) {
            string key = u.Specialties[i];
            string txt = TrName(key);
            bool hasFx = TraitHasEffect(key);
            bool on = !traitsOff.Contains(key);
            Size ts = TextRenderer.MeasureText(g, txt, FChip);
            int bw = Math.Min(ts.Width + 16, x + w - startX);
            if (cx + bw > x + w - reserve) {
                if (!traitsExpanded) break;
                cx = startX; cy += rh + 4;
            }
            var r = new Rectangle(cx, cy, Math.Min(bw, Math.Max(48, x + w - cx)), ts.Height + 6);
            Endfield.StrokeRect(g, r, hasFx ? (on ? C_ACC : C_LINE2) : C_LINE);
            TextRenderer.DrawText(g, txt, FChip, new Rectangle(r.X + 8, r.Y + 3, r.Width - 12, ts.Height),
                hasFx ? (on ? C_ACC : C_DIM) : C_TXT_SOFT,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (hasFx) hits.Add(new object[] { r, "trait:" + key });
            else hits.Add(new object[] { r, "traitfull:" + key });
            cx = r.Right;
            showed++;
            bottom = Math.Max(bottom, r.Bottom);
        }
        if (!traitsExpanded && showed < total) {
            string more = "+" + (total - showed);
            Size ms = TextRenderer.MeasureText(g, more, fSmall);
            int mx = Math.Min(cx, x + w - (ms.Width + 16));
            var r = new Rectangle(Math.Max(startX, mx), cy, ms.Width + 16, rh);
            Endfield.StrokeRect(g, r, C_LINE2);
            TextRenderer.DrawText(g, more, fSmall, new Point(r.X + 8, r.Y + 4), C_ACC);
            hits.Add(new object[] { r, "traits:more" });
            bottom = Math.Max(bottom, r.Bottom);
        }
        if (traitsExpanded) {
            string less = L("收起", "Less");
            int width = TextRenderer.MeasureText(g, less, fSmall).Width + 12;
            if (cx + width > x + w) { cx = startX; cy += rh + 4; }
            Rectangle r = new Rectangle(cx, cy, width, rh);
            Endfield.StrokeRect(g, r, C_LINE2);
            TextRenderer.DrawText(g, less, fSmall, r, C_ACC, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            hits.Add(new object[] { r, "traits:less" });
            bottom = Math.Max(bottom, r.Bottom);
        }
        return bottom + 2;
    }

    bool IsAaRadarMark() {
        string aa = u == null ? null : u.AaRadar;
        return !string.IsNullOrEmpty(aa) && aa != "0" && aa.Trim().ToLowerInvariant() != "false";
    }

    int BadgeAt(Graphics g, int x, int y, string text, Color fg, Color border, Font font) {
        Size s = TextRenderer.MeasureText(g, text, font);
        var r = new Rectangle(x, y, s.Width + 16, s.Height + 6);
        Endfield.StrokeRect(g, r, border);
        TextRenderer.DrawText(g, text, font, new Point(r.X + 8, r.Y + 3), fg, TextFormatFlags.NoPrefix);   // 徽章承载国家/栏位等数据文本
        return r.Right;                       // 相邻标签边框相接（工业表格观感）
    }
    /// <summary>[UIB] 块间分隔：gap 空档 + 1px 竖线 + gap 空档，返回下一块的起始 x</summary>
    int BlockDivider(Graphics g, int x, int y, int rowH) {
        const int GAP = 16;
        int lx = x + GAP;
        using (var p = new Pen(C_LINE)) g.DrawLine(p, lx, y + 3, lx, y + rowH - 5);
        return lx + GAP;
    }

    // ---------- 卡片容器 ----------
    delegate int BodyDrawer(Graphics g, int x, int y, int w);
    Bitmap measureBmp; Graphics measureG;
    // 测量用 Graphics：绘制到小位图上被丢弃，仅用于取得内容高度
    Graphics MeasureGraphics {
        get {
            if (measureG == null) { measureBmp = new Bitmap(16, 16); measureG = Graphics.FromImage(measureBmp); }
            return measureG;
        }
    }
    int DrawCard(Graphics g, int x, int y, int w, string key, string titleZh, string titleEn, BodyDrawer body, string collapseKey = null) {
        string ckey = collapseKey ?? key;
        bool col = collapsed.Contains(ckey);
        int headH = 34;   // 标题栏高度（上下留白）
        int bottom;
        if (col) bottom = y + headH;
        else {
            // [UIB] 性能：内容高度按「卡片 + 宽度」缓存 —— 原来每帧都要先跑一遍 body 只为量高度、
            // 再跑一遍真正绘制（武器卡尤其贵，等于数据构建/测量/绘制各来一遍）。
            string ck = key + "|" + w;
            int h;
            if (!cardHeights.TryGetValue(ck, out h)) {
                h = body(MeasureGraphics, x + 10, y + headH + 4, w - 20) + 8 - y;
                cardHeights[ck] = h;
            }
            bottom = y + h;
        }

        // 1) 背景 + 边框（先铺底；圆角由主题设置控制）
        var cardRect = new Rectangle(x, y, w, bottom - y);
        Wf.FillCard(g, cardRect, C_PANEL, 246);
        Endfield.StrokeRect(g, cardRect, C_LINE);
        // 2) 标题 + 折叠箭头
        // NoPrefix：标题里可能含 &（如 "VISION & OPTICS"、"AMMO & FIRE"），否则 & 被当助记符吃掉
        TextRenderer.DrawText(g, langEn ? titleEn : titleZh, fTitleBig, new Point(x + 10, y + 8), C_CYAN, TextFormatFlags.NoPrefix);
        string ar = col ? "▶" : "▼";
        Size asz = TextRenderer.MeasureText(g, ar, fTiny);
        TextRenderer.DrawText(g, ar, fTiny, new Point(x + w - asz.Width - 12, y + 13), hoverKey == ckey ? C_ACC : C_DIM);
        // 3) 内容
        if (!col) body(g, x + 10, y + headH + 4, w - 20);
        hits.Add(new object[] { new Rectangle(x, y, w, headH), ckey });
        return bottom + 10;
    }

    // 键值行：rows = [zh, en, value, rateCls, colorName]
    /// 取某数值的游戏内档位文字（阈值升序，取不超过数值的最后一档）
    string TierWordOf(List<double> vals, List<string> labels, string raw) {
        if (vals == null || labels == null || vals.Count == 0) return null;
        var v = NumOf(raw);
        if (!v.HasValue) return null;
        int idx = -1;
        for (int i = 0; i < vals.Count && i < labels.Count; i++) if (v.Value >= vals[i]) idx = i;
        if (idx < 0) idx = 0;   // 低于首档阈值 → 取首档（如敏捷表首档=最优端，回转半径 530 < 706 仍属该档）
        string[] w;
        if (!TIER_WORD.TryGetValue(labels[idx], out w)) return null;
        return langEn ? w[1] : w[0];
    }
    /// 带档位的键值行：值显示为 档位 (数值)
    static string[] RT(string zh, string en, string value, string tier) {
        return new string[] { zh, en, value, null, null, tier };
    }
    /// <summary>武器精度类参数的值 → 百分比（源值 30 → 30%）</summary>
    static string Pct(string v) {
        if (string.IsNullOrEmpty(v)) return v;
        return v.EndsWith("%") ? v : v + "%";
    }
    int KvRows(Graphics g, int x, int y, int w, List<string[]> rows) {
        foreach (var r in rows) {
            if (r == null || r[2] == null) continue;
            string label = langEn ? r[1] : r[0];
            string val = r[2];
            string tier = r.Length > 5 ? r[5] : null;
            string delta = r.Length > 6 ? r[6] : null;                                     // [UIB] 老练度/特性造成的差值
            string disp = string.IsNullOrEmpty(tier) ? val : (tier + " (" + val + ")");   // 档位在前 + 括号数值（不染色）
            Size ls = TextRenderer.MeasureText(g, label, fBold);
            Size vs = TextRenderer.MeasureText(g, disp, fBold);
            int vx = x + w - vs.Width;
            if (!string.IsNullOrEmpty(delta)) {
                Size ds = TextRenderer.MeasureText(g, delta, fBold);
                int dx = x + w - ds.Width;
                vx = dx - vs.Width - 6;
                TextRenderer.DrawText(g, delta, fBold, new Point(dx, y + 1), C_ACC);      // Δ 用强调色（唯一的例外）
            }
            TextRenderer.DrawText(g, label, fBold, new Point(x, y + 1), C_TXT_SOFT);   // 属性名：中灰
            TextRenderer.DrawText(g, disp, fBold, new Point(vx, y + 1), C_TXT);        // 档位+数值：纯白
            y += Math.Max(ls.Height, vs.Height) + 5;
            using (var p = new Pen(Color.FromArgb(70, 52, 54, 51))) g.DrawLine(p, x, y - 3, x + w, y - 3);
        }
        return y;
    }

    // ---------- 类别概览 ----------
    bool IsHeliCategory() { return u != null && u.Factory == "Helis"; }
    bool IsPlaneCategory() { return u != null && u.Factory == "Planes"; }
    bool IsAirCategory() { return IsHeliCategory() || IsPlaneCategory(); }
    bool IsDcaCategory() { return u != null && u.Factory == "DCA"; }
    bool IsTankCategory() { return u != null && u.Factory == "Tanks"; }
    bool IsInfantryCategory() { return u != null && u.Factory == "Infantry"; }

    int DrawOverviewCard(Graphics g, int x, int y, int w, int ox, int oy) {
        return DrawCard(g, x, y, w, "overview", "概览", "OVERVIEW", delegate(Graphics g2, int bx, int by, int bw) {
            return KvRows(g2, bx, by, bw, OverviewRows());
        });
    }

    List<string[]> OverviewRows() {
        var rows = new List<string[]>();
        if (u == null) return rows;
        if (IsDcaCategory()) {
            if (IsAaRadarMark()) rows.Add(R("雷达防空", "Radar AA", "✔", "good", null));
            string targets = WeaponTargets();
            if (!string.IsNullOrEmpty(targets)) rows.Add(R("可攻击目标", "Targets", targets, null, null));
            if (u.DeployTime != null) rows.Add(R("架设时间", "Deploy time", F(u.DeployTime) + " s", null, "cyan"));
            if (u.SupplyCapacity != null) rows.Add(R("补给容量", "Supply capacity", F(u.SupplyCapacity), null, "cyan"));
            return rows;
        }
        if (IsInfantryCategory()) {
            if (u.Speed != null) rows.Add(R("速度", "Speed", Speed(u.Speed), null, "cyan"));
            if (!string.IsNullOrEmpty(u.Concealment)) rows.Add(R("隐蔽加成", "Concealment", Fmt(u.Concealment), null, null));
            return rows;
        }
        if (IsTankCategory()) {
            rows.Add(R("顶部装甲", "Top armor", ArmorVal(u.ArmorTop), null, null));
            rows.Add(R("正面装甲", "Front armor", ArmorVal(u.ArmorFront), null, null));
            rows.Add(R("后部装甲", "Rear armor", ArmorVal(u.ArmorRear), null, null));
            rows.Add(R("侧面装甲", "Side armor", ArmorVal(u.ArmorSides), null, null));
            if (IsTrue(u.Era)) rows.Add(R("爆反装甲", "ERA", "✔", "good", null));
            if (u.Speed != null) rows.Add(R("野地速度", "Off-road", Speed(u.Speed), null, "cyan"));
            if (u.RoadSpeed != null) rows.Add(R("公路速度", "Road speed", Speed(u.RoadSpeed), null, "cyan"));
            return rows;
        }
        if (IsHeliCategory() || IsPlaneCategory()) {
            if (IsHeliCategory() && u.Speed != null) rows.Add(R("飞行速度", "Flight speed", Speed(u.Speed), null, "cyan"));
            else if (IsPlaneCategory() && u.PlaneSpeed != null) rows.Add(R("飞行速度", "Flight speed", Speed(u.PlaneSpeed), null, "cyan"));
            if (u.AltGRU != null) rows.Add(R("高度", "Altitude", Dist(u.AltGRU), null, "cyan"));
            if (u.FlyAltGRU != null) rows.Add(R("飞行高度", "Fly altitude", Dist(u.FlyAltGRU), null, "cyan"));
            if (u.NearGroundAltGRU != null) rows.Add(R("低飞高度", "Low altitude", Dist(u.NearGroundAltGRU), null, "cyan"));
            if (IsPlaneCategory() && u.AgilityGRU != null) rows.Add(R("回转半径", "Turn radius", Dist(u.AgilityGRU), null, null));
            if (NumOf(u.Ecm).HasValue) rows.Add(R("ECM", "ECM", Pct01(u.Ecm), null, null));
            return rows;
        }
        if (u.Speed != null) rows.Add(R("速度", "Speed", Speed(u.Speed), null, "cyan"));
        if (!string.IsNullOrEmpty(u.Concealment)) rows.Add(R("隐蔽加成", "Concealment", Fmt(u.Concealment), null, null));
        if (NumOf(u.Ecm).HasValue) rows.Add(R("ECM", "ECM", Pct01(u.Ecm), null, null));
        return rows;
    }

    string WeaponTargets() {
        var names = new List<string>();
        if (ws == null) return "";
        foreach (PatchNotesCore.WeaponSig wp in ws) {
            if (HasRange(wp, "")) AddUnique(names, L("对地", "Ground"));
            if (HasRange(wp, "Helicopter")) AddUnique(names, L("对直升机", "Heli"));
            if (HasRange(wp, "Airplane")) AddUnique(names, L("对固定翼", "Plane"));
            if (HasRange(wp, "Projectile")) AddUnique(names, L("对弹药", "Projectile"));
        }
        return string.Join(" / ", names.ToArray());
    }
    static void AddUnique(List<string> list, string value) {
        if (!list.Contains(value)) list.Add(value);
    }
    static bool HasRange(PatchNotesCore.WeaponSig wp, string suffix) {
        double mn, mx;
        bool hm = wp.Params.TryGetValue("MinimumRange" + suffix + "GRU", out mn);
        bool hx = wp.Params.TryGetValue("MaximumRange" + suffix + "GRU", out mx);
        return (hm && mn > 0) || (hx && mx > 0);
    }

    bool HasBlindage() {
        if (u == null) return false;
        double? sup = NumOf(u.SupplyCapacity);
        if (sup.HasValue && sup.Value > 0) return false;
        double? a = NumOf(u.ArmorFront); if (a.HasValue && a.Value > 1) return true;
        double? b = NumOf(u.ArmorSides); if (b.HasValue && b.Value > 1) return true;
        double? c = NumOf(u.ArmorRear); if (c.HasValue && c.Value > 1) return true;
        double? d = NumOf(u.ArmorTop); if (d.HasValue && d.Value > 1) return true;
        return false;
    }

    // ---------- 装甲俯视图 ----------
    int DrawArmorCard(Graphics g, int x, int y, int w, int ox, int oy) {
        return DrawCard(g, x, y, w, "armor", "装甲", "ARMOR", delegate(Graphics g2, int bx, int by, int bw) {
            int cx = bx + bw / 2;
            int rowTop = by + 10, rowMid = by + 78, rowBot = by + 146;
            int colGap = Math.Min(125, bw / 2 - 24);
            Image thumb = UnitThumbnail.Get(thumbnailKind);
            if (thumb != null) {
                Rectangle bounds = new Rectangle(cx - Math.Min(80, colGap - 30), by + 35, Math.Min(160, 2 * colGap - 60), 78);
                float scale = Math.Min((float)bounds.Width / thumb.Width, (float)bounds.Height / thumb.Height);
                int iw = Math.Max(1, (int)(thumb.Width * scale)), ih = Math.Max(1, (int)(thumb.Height * scale));
                g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g2.DrawImage(thumb, new Rectangle(cx - iw / 2, bounds.Y + (bounds.Height - ih) / 2, iw, ih));
            }
            ArmorCell(g2, cx, rowTop, "\u9876\u90e8", "TOP", u.ArmorTop, "armorTop");
            ArmorCell(g2, cx - colGap, rowMid, "\u6b63\u9762", "FRONT", u.ArmorFront, "armorFront");
            ArmorCell(g2, cx + colGap, rowMid, "\u540e\u90e8", "REAR", u.ArmorRear, "armorRear");
            ArmorCell(g2, cx, rowBot, "\u4fa7\u9762", "SIDE", u.ArmorSides, "armorSides");
            return rowBot + 30;
        });
    }
    /// <summary>装甲数值标签：带底色边框，可叠在线稿上（名称=主题色加粗，数值=白）</summary>
    /// <summary>装甲数值格：名称=主题色小字，数值=白色大字（居中）</summary>
    void ArmorCell(Graphics g, int cx, int cy, string zh, string en, string raw, string field) {
        string v = ArmorVal(raw);
        Size vs = TextRenderer.MeasureText(g, v, fName);
        string lbl = langEn ? en : zh;
        Size ls = TextRenderer.MeasureText(g, lbl, fTiny);
        TextRenderer.DrawText(g, lbl, fTiny, new Point(cx - ls.Width / 2, cy - vs.Height / 2 - ls.Height - 2), C_ACC);
        TextRenderer.DrawText(g, v, fName, new Point(cx - vs.Width / 2, cy - vs.Height / 2), C_TXT);
    }
    /// <summary>装甲值（格式固定 Family:Index）：取冒号后的数字（无正则，绘制期高频调用）</summary>
    public static string ArmorVal(string raw) {
        if (string.IsNullOrEmpty(raw)) return "—";
        int i = raw.LastIndexOf(':');
        if (i >= 0 && i + 1 < raw.Length) {
            string tail = raw.Substring(i + 1).TrimEnd();
            bool ok = tail.Length > 0;
            for (int k = 0; k < tail.Length; k++) if (tail[k] < '0' || tail[k] > '9') { ok = false; break; }
            if (ok) return tail;
        }
        return raw;
    }
    public static string ArmorFam(string raw) {
        if (string.IsNullOrEmpty(raw)) return "";
        int i = raw.IndexOf(':');
        if (i <= 0) return "";
        string fam = raw.Substring(0, i);
        const string p = "ResistanceFamily_";
        if (fam.StartsWith(p, StringComparison.Ordinal)) fam = fam.Substring(p.Length);
        return fam;
    }

    // ---------- 分区卡片 ----------
    int DrawMovCard(Graphics g, int x, int y, int w, int ox, int oy) {
        return DrawCard(g, x, y, w, "mov", "机动", "MOVEMENT", delegate(Graphics g2, int bx, int by, int bw) {
            var rows = new List<string[]>();
            if (IsAirCategory()) {
                // Flight speed already lives in the air card; keep fuel/duration/pack here.
                if (u.FuelCapacity != null) rows.Add(R("燃料容量", "Fuel capacity", F(u.FuelCapacity), Rate("fuelCapacity", u.FuelCapacity), null));
                if (u.FuelMoveDuration != null) rows.Add(R("续航时间", "Fuel duration", F(u.FuelMoveDuration), Rate("fuelMoveDuration", u.FuelMoveDuration), null));
                if (u.PackTime != null) rows.Add(R("收起时间", "Pack time", F(u.PackTime) + " s", null, "cyan"));
                return KvRows(g2, bx, by, bw, rows);
            }
            rows.Add(R7("野地速度", "Off-road speed", Speed(u.Speed), null, "cyan", DeltaUnit("@speed", "Speed")));
            rows.Add(R("公路速度", "Road speed", Speed(u.RoadSpeed), null, "cyan"));
            rows.Add(R("燃料容量", "Fuel capacity", F(u.FuelCapacity), Rate("fuelCapacity", u.FuelCapacity), null));
            rows.Add(R("续航时间", "Fuel duration", F(u.FuelMoveDuration), Rate("fuelMoveDuration", u.FuelMoveDuration), null));
            if (u.DeployTime != null) rows.Add(R("架设时间", "Deploy time", F(u.DeployTime) + " s", null, "cyan"));
            if (u.PackTime != null) rows.Add(R("收起时间", "Pack time", F(u.PackTime) + " s", null, "cyan"));
            if (!string.IsNullOrEmpty(u.SupplyCapacity) && u.SupplyCapacity != "0")
                rows.Add(R("补给容量", "Supply capacity", Num(NumOf(u.SupplyCapacity)), null, "cyan"));
            return KvRows(g2, bx, by, bw, rows);
        });
    }
    int DrawOpticsCard(Graphics g, int x, int y, int w, int ox, int oy) {
        return DrawCard(g, x, y, w, "opt", "侦测与观瞄", "VISION & OPTICS", delegate(Graphics g2, int bx, int by, int bw) {
            var rows = new List<string[]>();
            rows.Add(R7("侦测（对地）", "Vision ground", Meter(u.VisionStandard), Rate("visionStandard", u.VisionStandard), null, DeltaUnit("@visionGRU", "VisionStandard")));
            rows.Add(R("侦测（对直升机）", "Vision heli", Meter(u.VisionLow), Rate("visionLow", u.VisionLow), null));
            rows.Add(R("侦测（对空中）", "Vision air", Meter(u.VisionHigh), Rate("visionHigh", u.VisionHigh), null));
            rows.Add(RTD("观瞄（对地）", "Optics ground", Fmt(u.OpticStandard), TierWordOf(tOptV, tOptL, u.OpticStandard), DeltaUnit("@oS", "OpticStandard")));
            rows.Add(RTD("观瞄（对直升机）", "Optics heli", Fmt(u.OpticLow), TierWordOf(tOptV, tOptL, u.OpticLow), DeltaUnit("@oL", "OpticLow")));
            rows.Add(RTD("观瞄（对空中）", "Optics air", Fmt(u.OpticHigh), TierWordOf(tOptAirV, tOptAirL, u.OpticHigh), DeltaUnit("@oH", "OpticHigh")));
            if (u.OpticAntiRadar != null) rows.Add(R("反辐射观瞄", "Anti-radar optics", Fmt(u.OpticAntiRadar), Rate("opticAntiRadar", u.OpticAntiRadar), null));
            rows.Add(RTD("隐蔽加成", "Concealment", Fmt(u.Concealment), TierWordOf(tStlV, tStlL, u.Concealment), DeltaUnit("@concealment", "Concealment")));
            return KvRows(g2, bx, by, bw, rows);
        });
    }
    int DrawOtherCard(Graphics g, int x, int y, int w, int ox, int oy) {
        return DrawCard(g, x, y, w, "oth", "其他", "OTHER", delegate(Graphics g2, int bx, int by, int bw) {
            var rows = new List<string[]>();
            rows.Add(R7("威胁度", "Dangerousness", Fmt(u.Dangerousness), null, null, DeltaUnit("@dangerousness", "Dangerousness")));
            rows.Add(R("ECM", "ECM", Pct01(u.Ecm), null, null));
            rows.Add(R("爆反装甲", "ERA", IsTrue(u.Era) ? "✔" : "✘", IsTrue(u.Era) ? "good" : null, null));
            // [UIB] 压制相关派生量：基准 100% / 0
            FxAgg ast = AggOf("@suppressTaken"), ash = AggOf("@suppressHeal");
            double st = ast == null ? 100 : ApplyOp(100, ast);
            double sh = (ash != null && ash.Abs.HasValue) ? ash.Abs.Value : 0;
            string dst = Math.Abs(st - 100) > 0.0005 ? "(" + (st - 100 > 0 ? "+" : "") + SetNum(Math.Round(st - 100)) + ")" : null;
            string dsh = sh > 0.0005 ? "(+" + SetNum(Math.Round(sh, 2)) + ")" : null;
            rows.Add(R7("受压伤害", "Suppression taken", SetNum(Math.Round(st)) + "%", null, null, dst));
            rows.Add(R7("压制自愈", "Suppression heal", SetNum(Math.Round(sh, 2)) + " /s", null, null, dsh));
            int ny = KvRows(g2, bx, by, bw, rows);
            return ny + Notes(g2, bx, ny, bw);
        });
    }
    /// <summary>[UIB] 修正来源 / 条件标注 / 光环 / 作用于敌方 / 未建模 的集中小字说明</summary>
    int Notes(Graphics g, int x, int y, int w) {
        var lines = new List<string>();
        foreach (var kv in agg) {
            var a = kv.Value;
            string v;
            if (a.Abs.HasValue) v = "=" + SetNum(a.Abs.Value);
            else {
                // 按引擎实际求值顺序书写：(基准 + 加) × (1 + 百分比/100) × 乘数
                v = ((a.Add != 0 ? (a.Add > 0 ? "+" : "") + SetNum(a.Add) + " " : "")
                   + (a.Pct != 0 ? (a.Pct > 0 ? "+" : "") + SetNum(a.Pct) + "% " : "")
                   + (a.Mul != 1 ? "×" + SetNum(a.Mul) : "")).Trim();
            }
            lines.Add(a.Label + " " + v + "  ← " + string.Join(" / ", a.Srcs.ToArray()));
        }
        if (noteAura.Count > 0)
            lines.Add(L("光环（作用于附近友军，不计入本单位）：", "Aura (nearby allies only, not this unit): ")
                      + string.Join(L("、", ", "), noteAura.ToArray()));
        if (noteEnemy.Count > 0)
            lines.Add(L("作用于敌方（不计入本单位）：", "Affects enemies (not this unit): ")
                      + string.Join(L("、", ", "), noteEnemy.ToArray()));
        if (noteUnmodeled.Count > 0) {
            var nm = new List<string>();
            foreach (var t in noteUnmodeled) nm.Add(t.Replace("TUnitEffect", "").Replace("TEffect", "").Replace("Descriptor", ""));
            lines.Add(L("未建模：", "Not modeled: ") + string.Join(L("、", ", "), nm.ToArray()));
        }
        if (lines.Count == 0) return 0;
        int lh = TextRenderer.MeasureText(g, "Hg", fTiny).Height + 3;
        int yy = y + 6;
        foreach (var s in lines) {
            TextRenderer.DrawText(g, "· " + s, fTiny, new Rectangle(x, yy, w, lh), C_TXT_SOFT,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            yy += lh;
        }
        return yy - y + 2;
    }
    bool HasAir() {
        return u.AltGRU != null || u.PlaneSpeed != null || u.AgilityGRU != null
            || u.FlyAltGRU != null || u.NearGroundAltGRU != null;
    }
    /// <summary>[UIB] 飞行卡片的行列表（绘制与诊断共用同一份，保证"看到的就是导出的"）</summary>
    public List<string[]> AirRows() {
        var rows = new List<string[]>();
        if (u == null) return rows;
        if (u.AltGRU != null) rows.Add(R("高度", "Altitude", Dist(u.AltGRU), null, "cyan"));
        if (u.PlaneSpeed != null) rows.Add(R("飞行速度", "Flight speed", Speed(u.PlaneSpeed), null, "cyan"));
        if (!string.IsNullOrEmpty(u.BombMode)) {
            string bz = u.BombMode == "dive" ? "俯冲投弹" : "平飞投弹";
            string be = u.BombMode == "dive" ? "Dive Bombing" : "Level Bombing";
            rows.Add(new string[] { "投弹方式", "Bombing", langEn ? be : bz });
        }
        // [UIB] 平飞投弹的派生量（俯冲机不给：引擎的俯冲几何是运行期仿真解出来的，见《投弹弹道-实算.md》）
        if (!string.IsNullOrEmpty(u.BombDist)) rows.Add(R("投弹距离", "Release dist.", Meter(u.BombDist), null, "cyan"));
        if (!string.IsNullOrEmpty(u.BombTime)) rows.Add(R("落弹时间", "Fall time", Fmt(u.BombTime) + " s", null, "cyan"));
        if (u.AgilityGRU != null) rows.Add(RT("回转半径", "Turn radius", Dist(u.AgilityGRU), TierWordOf(tAgiV, tAgiL, u.AgilityGRU)));
        if (u.FlyAltGRU != null) rows.Add(R("飞行高度", "Fly altitude", Dist(u.FlyAltGRU), null, "cyan"));
        if (u.NearGroundAltGRU != null) rows.Add(R("低飞高度", "Low altitude", Dist(u.NearGroundAltGRU), null, "cyan"));
        return rows;
    }
    /// <summary>诊断：无头渲染面板并自检「卡片高度缓存」是否改变输出。
    /// 先预热一次让滚动条/布局稳定，然后 冷缓存 → 热缓存 → 再冷缓存 各渲染一次，
    /// 三张位图必须逐像素相同、滚动范围一致（证明缓存不改变任何绘制结果）。最后落一张 PNG 供人工核对。</summary>
    public string SnapshotAndCheck(string pngPath, int w, int h) {
        var sb = new StringBuilder();
        try {
            if (w < 200) w = 1200;
            if (h < 200) h = 800;
            int s1, s2, s3, cards;
            long p1, p2, p3;
            double coldMs = 0, warmMs = 0;
            using (var a = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
                var rect = new Rectangle(0, 0, w, h);
                DrawToBitmap(a, rect);                                     // 预热：滚动条/布局就位
                cardHeights.Clear();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                DrawToBitmap(a, rect);                                     // 冷缓存（= 改动前的每次重绘成本）
                sw.Stop(); coldMs = sw.Elapsed.TotalMilliseconds;
                s1 = AutoScrollMinSize.Height; cards = cardHeights.Count; p1 = HashBitmap(a);
                sw.Restart();
                DrawToBitmap(a, rect);                                     // 热缓存（全部命中）
                sw.Stop(); warmMs = sw.Elapsed.TotalMilliseconds;
                s2 = AutoScrollMinSize.Height; p2 = HashBitmap(a);
                cardHeights.Clear();
                DrawToBitmap(a, rect);                                     // 再冷一次（应与第一次相同）
                s3 = AutoScrollMinSize.Height; p3 = HashBitmap(a);
                try { a.Save(pngPath, System.Drawing.Imaging.ImageFormat.Png); } catch { }
            }
            bool ok = p1 == p2 && p2 == p3 && s1 == s2 && s2 == s3;
            // [UIB] 顺带自检：特性「有无数值效果」的缓存必须与现算结果一致
            int fxMismatch = 0, fxCount = 0;
            if (u != null && u.Specialties != null) {
                foreach (var k in u.Specialties) {
                    fxCount++;
                    if (TraitHasEffect(k) != TraitHasEffectRaw(k)) fxMismatch++;
                }
            }
            sb.Append("snapshot=").Append(pngPath).Append(" ").Append(w).Append("x").Append(h)
              .Append(" unit=").Append(u == null ? "(null)" : "ok")
              .Append(" cards=").Append(cards)
              .Append(" traits=").Append(fxCount).Append("/fx=").Append(traitsWithFx.Count).Append("/mismatch=").Append(fxMismatch)
              .Append(" scroll=").Append(s1).Append("/").Append(s2).Append("/").Append(s3)
              .Append(" ms=").Append(coldMs.ToString("0.0")).Append("/").Append(warmMs.ToString("0.0"))
              .Append(" pixels=").Append(p1.ToString("x16")).Append("/").Append(p2.ToString("x16")).Append("/").Append(p3.ToString("x16"))
              .Append(" identical=").Append(ok ? "yes" : "NO");
        } catch (Exception ex) { sb.Append("snapshot failed: ").Append(ex.GetType().Name).Append(": ").Append(ex.Message); }
        return sb.ToString();
    }
    /// <summary>位图内容哈希（FNV-1a，够用来判断"两次渲染是否逐像素相同"）；不用 unsafe，逐行 Marshal.Copy</summary>
    static long HashBitmap(Bitmap bmp) {
        long h = -3750763034362895579L;   // FNV offset
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        System.Drawing.Imaging.BitmapData bd = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try {
            int stride = Math.Abs(bd.Stride), bw = bd.Width * 4, hgt = bd.Height;
            var row = new byte[stride];
            long baseAddr = bd.Scan0.ToInt64();
            for (int y = 0; y < hgt; y++) {
                System.Runtime.InteropServices.Marshal.Copy(new IntPtr(baseAddr + (long)y * bd.Stride), row, 0, stride);
                for (int x = 0; x < bw; x++) { h ^= row[x]; h *= 1099511628211L; }
            }
        } finally { bmp.UnlockBits(bd); }
        return h;
    }
    public string DumpAirRowsText() {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("unit=" + (u == null ? "(none)" : (u.Id ?? "")) + "  langEn=" + langEn);
        foreach (var r in AirRows()) {
            string label = langEn ? r[1] : r[0];
            sb.AppendLine("  " + label + " = " + (r[2] ?? "(null)") + (r.Length > 5 && r[5] != null ? "  [tier=" + r[5] + "]" : ""));
        }
        return sb.ToString();
    }
    int DrawAirCard(Graphics g, int x, int y, int w, int ox, int oy) {
        return DrawCard(g, x, y, w, "air", "飞行", "FLIGHT", delegate(Graphics g2, int bx, int by, int bw) {
            return KvRows(g2, bx, by, bw, AirRows());
        });
    }

    // ---------- 武器 ----------
    int DrawWeapons(Graphics g, int x, int y, int w, int ox, int oy) {
        string key = "weapons:" + selectedWeapon;
        if (collapsed.Contains("weapons")) weaponPositionsValid = false;
        return DrawCard(g, x, y, w, key, "武器", "WEAPONS", delegate(Graphics g2, int bx, int by, int bw) {
            bool measuring = ReferenceEquals(g2, MeasureGraphics);
            if (!measuring) { weaponRows.Clear(); weaponPositionsValid = true; }
            int cy = by;
            if (ws == null || ws.Count == 0) {
                bool hasSupply = u != null && NumOf(u.SupplyCapacity).HasValue && NumOf(u.SupplyCapacity).Value > 0;
                bool divKnown = string.IsNullOrEmpty(divisionStatus);
                int boxH = hasSupply ? 112 : 58;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(235, C_PANEL))) g2.FillRectangle(b, bx, cy + 4, bw, boxH);
                Endfield.StrokeRect(g2, new Rectangle(bx, cy + 4, bw, boxH), C_LINE2);
                TextRenderer.DrawText(g2, hasSupply ? L("无武装单位 · 专职战场补给运输", "UNARMED UNIT // LOGISTICS") : L("无武装单位", "UNARMED UNIT"),
                    fBold, new Rectangle(bx + 12, cy + 14, bw - 24, 18), C_ACC, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (!hasSupply) {
                    TextRenderer.DrawText(g2, L("无武器记录；源数据无补给字段。", "No weapon records; no supply field in source."), fSmall,
                        new Rectangle(bx + 12, cy + 36, bw - 24, 16), C_DIM, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    return cy + boxH + 10;
                }
                string sup = Num(NumOf(u.SupplyCapacity));
                string per = "—";
                double sv, pv;
                if (double.TryParse(u.SupplyCapacity, NumberStyles.Any, CultureInfo.InvariantCulture, out sv) && double.TryParse(u.Price, NumberStyles.Any, CultureInfo.InvariantCulture, out pv) && pv > 0)
                    per = (sv / pv).ToString("0.#", CultureInfo.InvariantCulture);
                int cw = Math.Max(70, (bw - 36) / 3);
                DrawStat(g2, bx + 12, cy + 42, cw, L("单车补给", "SUPPLY"), sup);
                DrawStat(g2, bx + 18 + cw, cy + 42, cw, L("每 CP", "PER CP"), per);
                DrawStat(g2, bx + 24 + cw * 2, cy + 42, cw, L("可编入师团", "DIVISIONS"), divKnown ? availableDivs.Count.ToString() : L("数据不可用", "N/A"));
                return cy + boxH + 10;
            }
            if (selectedWeapon < 0 || selectedWeapon >= ws.Count) selectedWeapon = 0;

            int nameW = Math.Max(110, bw - 236);

            int apX = bx + nameW;
            int heX = apX + 34;
            int accX = heX + 34;
            int rngX = accX + 92;
            int rowY = cy + 24;
            using (SolidBrush tableBg = new SolidBrush(C_PANEL)) g2.FillRectangle(tableBg, bx, cy, bw, 24);
            TextRenderer.DrawText(g2, L("武器 / 弹药", "WEAPON / AMMO"), fTiny, new Rectangle(bx + 2, cy + 3, nameW - 4, 16), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g2, "AP", fTiny, new Rectangle(apX, cy + 3, 30, 16), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g2, "HE", fTiny, new Rectangle(heX, cy + 3, 30, 16), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g2, L("精度 S/M", "ACC S/M"), fTiny, new Rectangle(accX, cy + 3, 88, 16), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g2, L("射程", "RANGE"), fTiny, new Rectangle(rngX, cy + 3, bw - (rngX - bx) - 2, 16), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            using (Pen p = new Pen(C_LINE)) g2.DrawLine(p, bx, cy + 21, bx + bw, cy + 21);

            for (int i = 0; i < ws.Count; i++) {
                PatchNotesCore.WeaponSig wp = ws[i];
                List<string> targets = RangeTags(wp);
                int rowHeight = Math.Max(38, 4 + Math.Max(1, targets.Count) * fTiny.Height);
                Rectangle row = new Rectangle(bx, rowY, bw, rowHeight);
                bool on = i == selectedWeapon;
                bool hot = hoverKey == "weapon:" + i;
                using (SolidBrush rowBg = new SolidBrush(C_PANEL)) g2.FillRectangle(rowBg, row);
                if (on) using (SolidBrush b = new SolidBrush(Color.FromArgb(70, C_ACC))) g2.FillRectangle(b, row);
                else if (hot) using (SolidBrush b = new SolidBrush(Color.FromArgb(30, C_ACC))) g2.FillRectangle(b, row);
                using (Pen p = new Pen(C_LINE)) g2.DrawLine(p, bx, row.Bottom, bx + bw, row.Bottom);
                if (on) using (SolidBrush b = new SolidBrush(C_ACC)) g2.FillRectangle(b, bx, row.Top + 2, 3, row.Height - 4);
                TextRenderer.DrawText(g2, "#" + (i + 1) + " " + WeaponTitle(wp), fSmall, new Rectangle(bx + 7, rowY + 2, nameW - 10, 17),
                    on ? C_TXT : C_TXT_SOFT, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g2, AmmoLine(wp), fTiny, new Rectangle(bx + 7, rowY + 20, nameW - 10, 14),
                    on ? C_ACC : C_DIM, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g2, PenValue(wp.Penetration), fTiny, new Rectangle(apX, rowY + 10, 30, 16), on ? C_TXT : C_TXT_SOFT, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g2, PenValue(WeaponHe(wp)), fTiny, new Rectangle(heX, rowY + 10, 30, 16), on ? C_TXT : C_TXT_SOFT, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g2, AccLine(wp), fTiny, new Rectangle(accX, rowY + 10, 88, 16), on ? C_TXT : C_TXT_SOFT, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                DrawRangeCell(g2, new Rectangle(rngX, row.Top, row.Right - rngX - 2, row.Height), targets, on);
                if (!measuring) { hits.Add(new object[] { row, "weapon:" + i }); weaponRows.Add(new Rectangle(row.X, row.Y - AutoScrollPosition.Y, row.Width, row.Height)); }
                rowY = row.Bottom;
            }

            rowY += 6;
            WeaponHead(g2, bx, rowY, bw, ws[selectedWeapon]);
            return WeaponBody(g2, bx, rowY + 25, bw, ws[selectedWeapon], selectedWeapon);
        }, "weapons");
    }

    void DrawStat(Graphics g, int x, int y, int w, string label, string value) {
        TextRenderer.DrawText(g, label, fTiny, new Rectangle(x, y, w, 14), C_DIM, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, value, fBold, new Rectangle(x, y + 15, w, 20), C_ACC, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }

    string WeaponTitle(PatchNotesCore.WeaponSig wp) {
        string s = (wp.Caliber ?? "") + " " + (wp.Type ?? "");
        s = s.Trim();
        if (s.Length == 0) s = wp.Ammo ?? "—";
        string raw = wp.Ammo ?? "";
        if (raw.StartsWith("MMG_", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("HMG_", StringComparison.OrdinalIgnoreCase))
        {
            string model = Regex.Replace(raw.Substring(4), @"(?:^|_)\d+(?:_\d+)?_?mm(?:_|$)", " ", RegexOptions.IgnoreCase);
            model = model.Replace('_', ' ').Trim();
            if (model.Length > 0) return ((wp.Caliber ?? "") + " " + model).Trim();
        }
        if (raw.IndexOf("_AP", StringComparison.OrdinalIgnoreCase) >= 0 || raw.StartsWith("Canon_AP", StringComparison.OrdinalIgnoreCase)) s += " AP";
        else if (raw.IndexOf("_HE", StringComparison.OrdinalIgnoreCase) >= 0 || raw.StartsWith("Canon_HE", StringComparison.OrdinalIgnoreCase)) s += " HE";
        return s;
    }

    string AmmoLine(PatchNotesCore.WeaponSig wp) {
        string s = "×" + wp.Nb;
        if (wp.TotalAmmo.HasValue) s += L(" · 备弹 ", " · Ammo ") + ((long)Math.Round(wp.TotalAmmo.Value));
        string raw = wp.Ammo ?? "";
        if (raw.IndexOf("_AP", StringComparison.OrdinalIgnoreCase) >= 0 || raw.StartsWith("Canon_AP", StringComparison.OrdinalIgnoreCase)) s = "AP · " + s;
        else if (raw.IndexOf("_HE", StringComparison.OrdinalIgnoreCase) >= 0 || raw.StartsWith("Canon_HE", StringComparison.OrdinalIgnoreCase)) s = "HE · " + s;
        return s;
    }

    string PenValue(double? v) {
        if (!v.HasValue) return "—";
        if (Math.Abs(v.Value) < 0.0001) return "0";
        return Math.Abs(v.Value - Math.Round(v.Value)) < 0.001
            ? ((long)Math.Round(v.Value)).ToString(CultureInfo.InvariantCulture)
            : v.Value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    double? WeaponHe(PatchNotesCore.WeaponSig wp) {
        double v;
        if (wp.Params.TryGetValue("PhysicalDamages", out v)) return v;
        return null;
    }

    string AccLine(PatchNotesCore.WeaponSig wp) {
        double a, b;
        bool ha = wp.Params.TryGetValue("Idling", out a), hb = wp.Params.TryGetValue("Moving", out b);
        if (!ha && !hb) return "—";
        return (ha ? ((long)Math.Round(a)).ToString() : "—") + " / " + (hb ? ((long)Math.Round(b)).ToString() : "—") + "%";
    }

    List<string> RangeTags(PatchNotesCore.WeaponSig wp) {
        var parts = new List<string>();
        AddRangeTag(parts, wp, "", "G");
        AddRangeTag(parts, wp, "Helicopter", "H");
        AddRangeTag(parts, wp, "Airplane", "A");
        AddRangeTag(parts, wp, "Projectile", "P");
        return parts;
    }

    void DrawRangeCell(Graphics g, Rectangle cell, List<string> targets, bool selected) {
        Color color = selected ? C_TXT : C_TXT_SOFT;
        int lines = Math.Max(1, targets.Count);
        int y = cell.Top + (cell.Height - lines * fTiny.Height) / 2;
        for (int i = 0; i < lines; i++) {
            string value = targets.Count == 0 ? "—" : targets[i];
            TextRenderer.DrawText(g, value, fTiny, new Rectangle(cell.X, y, cell.Width, fTiny.Height), color,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            y += fTiny.Height;
        }
    }

    void AddRangeTag(List<string> parts, PatchNotesCore.WeaponSig wp, string suffix, string tag) {
        double mx;
        if (!wp.Params.TryGetValue("MaximumRange" + suffix + "GRU", out mx) || mx <= 0) return;
        parts.Add(tag + ((long)Math.Round(mx)).ToString());
    }

    // 单件武器不再单独成卡片，由 DrawWeapons 统一排版
    void WeaponHead(Graphics g, int x, int y, int w, PatchNotesCore.WeaponSig wp) {
        int limit = x + w - 2;
        int cx = x + 2, cy = y;
        string wname = WeaponTitle(wp);
        Size ns = TextRenderer.MeasureText(g, wname, fBold);
        int nameMax = Math.Max(90, w / 2);
        var nrect = new Rectangle(cx, cy, Math.Min(ns.Width, nameMax), ns.Height);
        TextRenderer.DrawText(g, wname, fBold, nrect, C_ACC, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);  // 弹药名 → 强调色
        cx += Math.Min(ns.Width, nameMax) + 10;
        cx = WBadge(g, cx, cy, "×" + wp.Nb, C_TXT, Endfield.Line2, limit);
        if (wp.TotalAmmo != null)
            cx = WBadge(g, cx, cy, L("备弹 ", "Ammo ") + ((long)Math.Round(wp.TotalAmmo.Value)), C_ACC, Endfield.Accent, limit);
        if (!string.IsNullOrEmpty(wp.Caliber)) cx = WBadge(g, cx, cy, wp.Caliber, C_TXT, Endfield.Line2, limit);
        if (!string.IsNullOrEmpty(wp.Type)) cx = WBadge(g, cx, cy, wp.Type, C_TXT, Endfield.Line2, limit);
        if (!string.IsNullOrEmpty(wp.Traits)) cx = WBadge(g, cx, cy, wp.Traits, C_TXT, Endfield.Line2, limit);
        if (wp.Salvo != null) cx = WBadge(g, cx, cy, "Salvo " + ((long)Math.Round(wp.Salvo.Value)), C_TXT, Endfield.Line2, limit);
    }
    // 内容绘制（返回内容底部 y）；测量时传入 MeasureGraphics 即只取高度
    int WeaponBody(Graphics g, int x, int y, int w, PatchNotesCore.WeaponSig wp, int wi) {
        var groups = BuildGroups(wp, wi);
        int by = y;
        foreach (var gp in groups) {
            var rows = (List<string[]>)gp[2];
            by += 4;
            TextRenderer.DrawText(g, ((string)(langEn ? gp[1] : gp[0])), fGroup, new Point(x + 2, by), C_TXT, TextFormatFlags.NoPrefix);   // 分组标题可能含 &（AMMO & FIRE）
            by += 26;                       // 分组标题与参数行之间留出间隙
            int colW = 208;
            int cols = Math.Max(1, (w - 4) / colW);
            int i = 0;
            while (i < rows.Count) {
                int rowTop = by, maxH = 0;
                for (int c = 0; c < cols && i + c < rows.Count; c++) {
                    var r = rows[i + c];
                    int rx = x + 2 + c * colW;
                    string label = langEn ? r[1] : r[0];
                    string dl = r.Length > 6 ? r[6] : null;                       // [UIB] 老练度/特性差值
                    Size ls = TextRenderer.MeasureText(g, label, fBold);
                    Size vs = TextRenderer.MeasureText(g, r[2], fBold);
                    int vx2 = rx + colW - 20 - vs.Width;
                    if (!string.IsNullOrEmpty(dl)) {
                        Size ds = TextRenderer.MeasureText(g, dl, fBold);
                        int right = rx + colW - 20;
                        TextRenderer.DrawText(g, dl, fBold, new Point(right - ds.Width, rowTop), C_ACC);
                        vx2 = right - ds.Width - 6 - vs.Width;
                    }
                    TextRenderer.DrawText(g, label, fBold, new Point(rx, rowTop), C_TXT_SOFT);                            // 参数名：白色 @60%
                    TextRenderer.DrawText(g, r[2], fBold, new Point(vx2, rowTop), C_TXT);                                 // 参数值：白色
                    maxH = Math.Max(maxH, Math.Max(ls.Height, vs.Height));
                }
                by = rowTop + maxH + 4;
                i += cols;
            }
        }
        return by + 2;
    }
    List<object[]> BuildGroups(PatchNotesCore.WeaponSig wp, int wi) {
        var groups = new List<object[]>();
        var dmg = new List<string[]>();
        dmg.Add(new string[] { "穿深", "Penetration", Num(wp.Penetration) });                                   // 第一位
        AddRaw(dmg, "物理伤害", "Physical dmg", wp, "PhysicalDamages", "", wi);
        AddRaw(dmg, "压制伤害", "Suppression dmg", wp, "SuppressDamages", "", wi);
        AddRaw(dmg, "物理伤害溅射", "Physical splash", wp, "RadiusSplashPhysicalDamagesGRU", " m", wi);         // 倒数第二
        dmg.Add(new string[] { "压制伤害溅射", "Suppression splash", Num(wp.SplashSupp, " m") });                // 倒数第一
        if (dmg.Count > 0) groups.Add(new object[] { "伤害", "DAMAGE", dmg });
        var rng = new List<string[]>();
        AddRange(rng, wp, "", "对地", "Ground", wi);
        AddRange(rng, wp, "Helicopter", "对直升机", "Heli", wi);
        AddRange(rng, wp, "Airplane", "对固定翼", "Plane", wi);
        AddRange(rng, wp, "Projectile", "对弹药拦截", "Proj.", wi);
        if (rng.Count > 0) groups.Add(new object[] { "射程", "RANGE", rng });
        var acc = new List<string[]>();
        AddRaw(acc, "静止精度", "Standing acc", wp, "Idling", "", wi);
        AddRaw(acc, "移动精度", "Moving acc", wp, "Moving", "", wi);
        AddRaw(acc, "连发上限", "Max burst", wp, "MaxSuccessiveHitCount", "", wi);
        acc.Add(DispRow("最大开火距离散布", "Dispersion (max)", wp.DispMax, "DispersionAtMaxRangeGRU", wi));      // 精度组最后
        acc.Add(DispRow("最小开火距离散布", "Dispersion (min)", wp.DispMin, "DispersionAtMinRangeGRU", wi));
        if (acc.Count > 0) groups.Add(new object[] { "精度", "ACCURACY", acc });
        var amm = new List<string[]>();
        AddRaw(amm, "齐射发数", "Shots per Salvo", wp, "ShotsCountPerSalvo", "", wi);
        AddRaw(amm, "射击间隔", "Time Between Shots", wp, "TimeBetweenTwoShots", " s", wi);
        AddRaw(amm, "齐射间隔", "Time Between Salvos", wp, "TimeBetweenTwoSalvos", " s", wi);
        AddRaw(amm, "瞄准时间", "Aim time", wp, "AimingTime", " s", wi);
        double sd = 0, sa = 0, st = 0;
        bool hd = wp.Params.TryGetValue("msdDefSpeed", out sd), ha = wp.Params.TryGetValue("msdAscSpeed", out sa), ht = wp.Params.TryGetValue("msdTermSpeed", out st);
        if (hd || ha || ht) {
            // 导弹分段速度：默认 / 上升 / 末端（一行三列）
            amm.Add(new string[] { "分段弹速", "Speed (def/asc/term)", (hd ? Num(sd) : "—") + " / " + (ha ? Num(sa) : "—") + " / " + (ht ? Num(st) : "—") });
        } else {
            AddRaw(amm, "弹速", "Proj. speed", wp, "ProjectileSpeedGRU", "", wi);
        }
        AddRaw(amm, "补给消耗", "Supply cost", wp, "SupplyCost", "", wi);
        if (amm.Count > 0) groups.Add(new object[] { "弹药与射击", "AMMO & FIRE", amm });
        return groups;
    }
    /// <summary>散布行：值不在 Params 里，单独取基准算差值</summary>
    string[] DispRow(string zh, string en, double? v, string key, int wi) {
        string dl = null;
        if (v.HasValue) {
            double[] bd;
            if (baseDisp.TryGetValue(wi, out bd)) {
                double t = key == "DispersionAtMaxRangeGRU" ? bd[0] : bd[1];
                if (!double.IsNaN(t)) dl = DeltaOfWeapon(key, t);
            }
        }
        return new string[] { zh, en, Num(v, " m"), null, null, null, dl };
    }
    /// <summary>数值格式化：null → —，整数不留小数点</summary>
    static string Num(double? v, string unit = "") {
        if (!v.HasValue) return "—";
        double x = v.Value;
        string s = Math.Abs(x - Math.Round(x)) < 0.0001
            ? ((long)Math.Round(x)).ToString(CultureInfo.InvariantCulture)
            : x.ToString("0.###", CultureInfo.InvariantCulture);
        return s + unit;
    }
    void AddRaw(List<string[]> rows, string zh, string en, PatchNotesCore.WeaponSig wp, string key, string unit, int wi) {
        double v;
        if (!wp.Params.TryGetValue(key, out v)) return;
        double bv0 = v;
        Dictionary<string, double> bp;
        if (baseParams.TryGetValue(wi, out bp)) { double t; if (bp.TryGetValue(key, out t)) bv0 = t; }
        string sv = Math.Abs(v - Math.Round(v)) < 0.0001
            ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture)
            : v.ToString("0.###", CultureInfo.InvariantCulture);
        if (key == "Idling" || key == "Moving") sv += "%";   // 精度：源值 30 → 30%
        rows.Add(new string[] { zh, en, sv + unit, null, null, null, DeltaOfWeapon(key, bv0) });
    }
    void AddRange(List<string[]> rows, PatchNotesCore.WeaponSig wp, string suf, string zh, string en, int wi) {
        double mn, mx;
        bool hm = wp.Params.TryGetValue("MinimumRange" + suf + "GRU", out mn);
        bool hx = wp.Params.TryGetValue("MaximumRange" + suf + "GRU", out mx);
        if (!hm && !hx) return;
        double a = hm ? mn : 0, b = hx ? mx : 0;
        if (a == 0 && b == 0) return;
        string dl = null;
        Dictionary<string, double> bp;
        if (baseParams.TryGetValue(wi, out bp)) { double t; if (bp.TryGetValue("MaximumRange" + suf + "GRU", out t)) dl = DeltaOfWeapon("MaximumRange" + suf + "GRU", t); }
        string value;
        if (hm && hx) value = ((long)Math.Round(a)) + " – " + ((long)Math.Round(b)) + " m";
        else if (hx) value = "≤ " + ((long)Math.Round(b)) + " m";
        else value = "≥ " + ((long)Math.Round(a)) + " m";
        rows.Add(new string[] { zh, en, value, null, null, null, dl });
    }

    int WBadge(Graphics g, int x, int y, string text, Color fg, Color border, int limit) {
        Size s = TextRenderer.MeasureText(g, text, fTiny);
        int bw = s.Width + 12;
        if (limit > 0 && x + bw > limit) return limit + 1;   // 放不下：跳过本枚及后续徽章
        var r = new Rectangle(x, y, bw, s.Height + 6);
        Endfield.StrokeRect(g, r, border);
        TextRenderer.DrawText(g, text, fTiny, new Point(r.X + 6, r.Y + 3), fg, TextFormatFlags.NoPrefix);   // 武器标签承载特性等数据文本
        return r.Right + 2;
    }

    // ---------- 辅助 ----------
    /// <summary>比例值 → 百分比（ECM 源值形如 -0.4，表示减少 40% 被发现距离）</summary>
    string Pct01(string raw) {
        var v = NumOf(raw);
        if (!v.HasValue) return "—";
        double p = Math.Abs(v.Value) * 100;
        return (Math.Abs(p - Math.Round(p)) < 0.05 ? Math.Round(p).ToString("0") : p.ToString("0.#")) + "%";
    }
    static string[] R(string zh, string en, string value, string rateCls, string colorName) {
        return new string[] { zh, en, value, rateCls, colorName };
    }
    /// <summary>[UIB] 带差值的键值行（delta 显示在强调色）</summary>
    static string[] R7(string zh, string en, string value, string rateCls, string colorName, string delta) {
        return new string[] { zh, en, value, rateCls, colorName, null, delta };
    }
    static string[] RTD(string zh, string en, string value, string tier, string delta) {
        return new string[] { zh, en, value, null, null, tier, delta };
    }
    static GraphicsPath RoundRect(Rectangle r, int rad) {
        var p = new GraphicsPath();
        int d = rad * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    string L(string zh, string en) { return langEn ? en : zh; }
    static string F(string v) { return string.IsNullOrEmpty(v) ? "—" : v; }
    /// <summary>数值格式化：整数去掉 .0 尾巴，小数最多两位</summary>
    static string Fmt(string v) {
        var n = NumOf(v);
        if (!n.HasValue) return F(v);
        return Math.Abs(n.Value - Math.Round(n.Value)) < 0.0001
            ? ((long)Math.Round(n.Value)).ToString(CultureInfo.InvariantCulture)
            : n.Value.ToString("0.##", CultureInfo.InvariantCulture);
    }
    static string FmtN(double? v) {
        if (!v.HasValue) return "—";
        return Math.Abs(v.Value - Math.Round(v.Value)) < 0.0001
            ? ((long)Math.Round(v.Value)).ToString(CultureInfo.InvariantCulture)
            : v.Value.ToString("0.##", CultureInfo.InvariantCulture);
    }
    static string Speed(string v) { return string.IsNullOrEmpty(v) ? "—" : v + " km/h"; }
    static string Dist(string v) { return string.IsNullOrEmpty(v) ? "—" : v + " m"; }
    static string Meter(string v) {
        var n = NumOf(v);
        return n.HasValue ? ((long)Math.Round(n.Value)) + " m" : "—";
    }
    static bool IsTrue(string v) {
        if (string.IsNullOrEmpty(v)) return false;
        string s = v.Trim().ToLowerInvariant();
        return s == "true" || s == "1";
    }
    static string Str(Dictionary<string, string> d, string k) {
        if (string.IsNullOrEmpty(k)) return null;
        string r;
        return d.TryGetValue(k, out r) ? r : k;
    }

    public static readonly Dictionary<string, string> CN = new Dictionary<string, string> {
        { "SOV","苏联" },{ "US","美国" },{ "RFA","西德" },{ "DDR","东德" },{ "RDA","东德" },{ "UK","英国" },{ "FR","法国" },{ "POL","波兰" },{ "TCH","捷克斯洛伐克" },
        { "CUB","古巴" },{ "BEL","比利时" },{ "ESP","西班牙" },{ "NL","荷兰" },{ "VEN","委内瑞拉" },{ "DK","丹麦" },{ "CAN","加拿大" },{ "BRZ","巴西" },
        { "COL","哥伦比亚" },{ "LUX","卢森堡" },{ "SWI","瑞士" },{ "OST","奥地利" },{ "HON","匈牙利" },{ "ITA","意大利" },{ "ALB","阿尔巴尼亚" },{ "CYP","塞浦路斯" },
    };
    public static readonly Dictionary<string, string> EN = new Dictionary<string, string> {
        { "SOV","USSR" },{ "US","USA" },{ "RFA","West Germany" },{ "DDR","East Germany" },{ "UK","UK" },{ "FR","France" },{ "POL","Poland" },{ "TCH","Czechoslovakia" },
        { "CUB","Cuba" },{ "BEL","Belgium" },{ "ESP","Spain" },{ "NL","Netherlands" },{ "VEN","Venezuela" },{ "DK","Denmark" },{ "CAN","Canada" },{ "BRZ","Brazil" },
        { "COL","Colombia" },{ "LUX","Luxembourg" },{ "SWI","Switzerland" },{ "OST","Austria" },{ "HON","Hungary" },{ "ITA","Italy" },{ "ALB","Albania" },{ "CYP","Cyprus" },
    };
    public static readonly Dictionary<string, string> FAC_CN = new Dictionary<string, string> { { "Logistic","后勤" },{ "Infantry","步兵" },{ "Art","炮兵" },{ "Tanks","坦克" },{ "Recons","侦察" },{ "DCA","防空" },{ "Helis","直升机" },{ "Planes","空军" } };
    public static readonly Dictionary<string, string> FAC_EN = new Dictionary<string, string> { { "Logistic","LOG" },{ "Infantry","INF" },{ "Art","ART" },{ "Tanks","TNK" },{ "Recons","REC" },{ "DCA","AA" },{ "Helis","HEL" },{ "Planes","AIR" } };

    // ---------- 测试/诊断 ----------
    public string DebugState() {
        var rows = OverviewRows();
        string ov = "";
        for (int i = 0; i < rows.Count; i++) { if (i > 0) ov += "|"; ov += (langEn ? rows[i][1] : rows[i][0]) + "=" + rows[i][2]; }
        return "unit=" + (u == null ? "-" : u.Id) + " cat=" + (u == null ? "-" : u.Factory) +
            " weapons=" + (ws == null ? 0 : ws.Count) + " sel=" + selectedWeapon +
            " overview=" + ov + " avail=" + availableDivs.Count + " availStatus=" + divisionStatus + " divOpen=" + divisionPopupOpen +
            " traits=" + (u == null || u.Specialties == null ? 0 : u.Specialties.Count) +
            " xp=" + xpLevel + " traitsOff=" + traitsOff.Count + " collapsedWeapons=" + collapsed.Contains("weapons") +
            " en=" + langEn;
    }
    public string DebugSelectWeapon(int i) {
        if (ws != null && i >= 0 && i < ws.Count) { selectedWeapon = i; cardHeights.Clear(); Invalidate(); }
        return DebugState();
    }
    public string DebugKey(Keys key) {
        OnKeyDown(new KeyEventArgs(key));
        return DebugState();
    }
    public string DebugWeaponLabels() {
        if (ws == null) return "";
        var parts = new List<string>();
        for (int i = 0; i < ws.Count; i++) parts.Add("#" + (i + 1) + ":" + (ws[i].Ammo ?? "—") + "/" + ws[i].Nb + "/" + (ws[i].TotalAmmo == null ? "—" : ((long)Math.Round(ws[i].TotalAmmo.Value)).ToString()));
        return string.Join(" | ", parts.ToArray());
    }
    public string DebugAirLabels() {
        var parts = new List<string>();
        foreach (var r in AirRows()) parts.Add((langEn ? r[1] : r[0]) + "=" + r[2]);
        return string.Join(" | ", parts.ToArray());
    }
    public string DebugPaintProbe() {
        try { using (var bmp = new Bitmap(Math.Max(100, ClientSize.Width), Math.Max(100, ClientSize.Height))) DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height)); }
        catch { }
        return "hits=" + hits.Count + " " + DebugState();
    }
    public string DebugClickWeapon(int i) {
        string key = "weapon:" + i;
        for (int hi = hits.Count - 1; hi >= 0; hi--) {
            if ((string)hits[hi][1] == key) {
                var r = (Rectangle)hits[hi][0];
                OnMouseClick(new MouseEventArgs(MouseButtons.Left, 1, r.Left + r.Width / 2, r.Top + r.Height / 2, 0));
                return DebugState();
            }
        }
        return "missing";
    }
    public string DebugClickKey(string key) {
        for (int hi = hits.Count - 1; hi >= 0; hi--) {
            if ((string)hits[hi][1] == key) {
                var r = (Rectangle)hits[hi][0];
                OnMouseClick(new MouseEventArgs(MouseButtons.Left, 1, r.Left + r.Width / 2, r.Top + r.Height / 2, 0));
                return DebugState();
            }
        }
        return "missing";
    }
    public string DebugSetTrait(string key, bool on) {
        if (on) traitsOff.Remove(key); else traitsOff.Add(key);
        cardHeights.Clear(); ApplyMods(); Invalidate(); return DebugState();
    }
    public void CloseTransient() { CloseDivisionPopup(); xpOpen = false; Invalidate(); }

    public string DebugScrollDivisions(int n) {
        if (!divisionPopupOpen) OpenDivisionPopup();
        divisionPopupScroll = Math.Max(0, n);
        Invalidate();
        return "scroll=" + divisionPopupScroll + " count=" + availableDivs.Count;
    }

    public string DebugOpenDivisions() {
        OpenDivisionPopup();
        return "count=" + availableDivs.Count + " popup=" + (divisionPopupOpen ? "shown" : "none") + " status=" + divisionStatus;
    }

    public string DebugHero() {
        Image img = UnitPortraits.Get(u == null ? null : u.Id);
        return "unit=" + (u == null ? "" : u.Id) + " portrait=" + (img == null ? "none" : (img.Width + "x" + img.Height)) +
            " src=" + heroSourceRect.X + "," + heroSourceRect.Y + "," + heroSourceRect.Width + "x" + heroSourceRect.Height +
            " dst=" + heroTargetRect.X + "," + heroTargetRect.Y + "," + heroTargetRect.Width + "x" + heroTargetRect.Height +
            " aspectErr=" + heroAspectError.ToString("0.00", CultureInfo.InvariantCulture) + " " + UnitPortraits.DebugState();
    }

    public string DebugSetXp(int level) {
        if (XpHasLevel(level)) { xpLevel = level; cardHeights.Clear(); ApplyMods(); Invalidate(); }
        return DebugState();
    }
    public string DebugWeaponView() {
        int content = selectedWeapon >= 0 && selectedWeapon < weaponRows.Count ? weaponRows[selectedWeapon].Y : -1;
        int height = content < 0 ? 0 : weaponRows[selectedWeapon].Height;
        int top = content + AutoScrollPosition.Y;
        return "sel=" + selectedWeapon + " scroll=" + AutoScrollPosition.Y + " content=" + content +
            " top=" + top + " bottom=" + (top + height) + " clientH=" + ClientSize.Height +
            " valid=" + weaponPositionsValid + " collapsed=" + collapsed.Contains("weapons");
    }
    public string DebugProcessKey(Keys key) {
        Message m = new Message();
        ProcessCmdKey(ref m, key);
        return DebugState();
    }
    public string DebugScroll(int y) {
        AutoScrollPosition = new Point(0, Math.Max(0, y));
        Invalidate();
        return DebugState();
    }

    public string DebugToggleAvailability() {
        if (divisionPopupOpen) CloseDivisionPopup(); else OpenDivisionPopup();
        Invalidate(); return DebugState();
    }

    // ---------- 交互 ----------
    protected override void OnMouseClick(MouseEventArgs e) {
        base.OnMouseClick(e);
        Focus();
        int mx = e.X, my = e.Y;
        if (divisionPopupOpen) {
            if (divisionPopupRect.Contains(mx, my)) return;
            CloseDivisionPopup();
            if (divisionButtonRect.Contains(mx, my)) return;
        }
        // 倒序遍历：后注册的在更上层（老练度下拉列表优先于卡片/徽章）
        for (int hi = hits.Count - 1; hi >= 0; hi--) {
            var h = hits[hi];
            var r = (Rectangle)h[0];
            if (!r.Contains(mx, my)) continue;
            string key = (string)h[1];
            if (key.StartsWith("trait:", StringComparison.Ordinal)) {           // [UIB] 特性开关
                string k = key.Substring(6);
                if (traitsOff.Contains(k)) traitsOff.Remove(k); else traitsOff.Add(k);
                cardHeights.Clear(); ApplyMods(); Invalidate(); return;
            }
            if (key == "traits:more" || key == "traits:less") { traitsExpanded = key == "traits:more"; cardHeights.Clear(); Invalidate(); return; }
            if (key.StartsWith("traitfull:", StringComparison.Ordinal)) return;
            if (key.StartsWith("weapon:", StringComparison.Ordinal)) {
                int wi;
                if (int.TryParse(key.Substring(7), out wi) && wi >= 0 && wi < ws.Count) {
                    selectedWeapon = wi; cardHeights.Clear(); Invalidate(); EnsureWeaponVisible();
                }
                return;
            }
            if (key == "div:toggle") { OpenDivisionPopup(); return; }
            if (key.StartsWith("xp:set:", StringComparison.Ordinal)) {
                int lv;
                if (int.TryParse(key.Substring(7), out lv) && XpHasLevel(lv)) { xpLevel = lv; cardHeights.Clear(); ApplyMods(); Invalidate(); }
                return;
            }
            if (key == "id:copy") {
#if DPI_CANDIDATE
                if (CopyProbe != null) CopyProbe(u.Id ?? "");
                else
#endif
                try { Clipboard.SetText(u.Id ?? ""); } catch { }
                return;
            }
            if (key == "name:full") return;
            if (key == "xp:toggle") { xpOpen = !xpOpen; Invalidate(); return; }
            if (key.StartsWith("xp:", StringComparison.Ordinal)) {              // [UIB] 选档位
                int lv;
                if (int.TryParse(key.Substring(3), out lv) && XpHasLevel(lv)) xpLevel = lv;
                xpOpen = false; cardHeights.Clear(); ApplyMods(); Invalidate(); return;
            }
            if (xpOpen) xpOpen = false;
            if (collapsed.Contains(key)) collapsed.Remove(key); else collapsed.Add(key);
            if (key == "weapons") weaponPositionsValid = false;
            Invalidate();
            return;
        }
        if (xpOpen) { xpOpen = false; Invalidate(); }
    }
    protected override void OnMouseWheel(MouseEventArgs e) {
        if (divisionPopupOpen && divisionPopupRect.Contains(e.Location)) {
            int max = Math.Max(0, availableDivs.Count - 6);
            if (e.Delta < 0) divisionPopupScroll = Math.Min(max, divisionPopupScroll + 1);
            else divisionPopupScroll = Math.Max(0, divisionPopupScroll - 1);
            Invalidate();
            return;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        int mx = e.X, my = e.Y;
        if (divisionPopupOpen && divisionPopupRect.Contains(mx, my)) {
            int i = divisionPopupScroll + (my - divisionPopupRect.Top - 34) / 38;
            if (i < 0 || i >= availableDivs.Count) i = -1;
            if (i != divisionHover) { divisionHover = i; Invalidate(); }
        } else if (divisionHover != -1) { divisionHover = -1; Invalidate(); }
        string hk = null;
        for (int hi = hits.Count - 1; hi >= 0; hi--) {
            var r = (Rectangle)hits[hi][0];
            if (r.Contains(mx, my)) { hk = (string)hits[hi][1]; break; }
        }
        if (hk != hoverKey) { hoverKey = hk; Cursor = hk != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        if (detailTip != null) {
            string tip = null;
            if (hk == "name:full") tip = displayName;
            else if (hk != null && hk.StartsWith("weapon:", StringComparison.Ordinal)) {
                int wi;
                if (int.TryParse(hk.Substring(7), out wi) && wi >= 0 && wi < ws.Count)
                    tip = "#" + (wi + 1) + "  " + (ws[wi].Ammo ?? "—");
            } else if (hk != null && hk.StartsWith("trait:", StringComparison.Ordinal)) {
                tip = TrName(hk.Substring(6));
            } else if (hk != null && hk.StartsWith("traitfull:", StringComparison.Ordinal)) {
                tip = TrName(hk.Substring(10));
            }
            if (!string.IsNullOrEmpty(tip)) detailTip.SetToolTip(this, tip);
            else detailTip.SetToolTip(this, "");
        }
    }
    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        if (detailTip != null) detailTip.SetToolTip(this, "");
    }

    void MoveWeapon(int next) {
        if (ws == null || ws.Count == 0) return;
        if (next < 0 || next >= ws.Count) return;
        if (next == selectedWeapon) { EnsureWeaponVisible(); return; }
        selectedWeapon = next;
        cardHeights.Clear();
        Invalidate();
        EnsureWeaponVisible();
    }
    void EnsureWeaponVisible() {
        if (!weaponPositionsValid || selectedWeapon < 0 || selectedWeapon >= weaponRows.Count) return;
        int contentY = weaponRows[selectedWeapon].Y;
        int rowH = weaponRows[selectedWeapon].Height;
        int screenTop = contentY + AutoScrollPosition.Y;
        int screenBottom = screenTop + rowH;
        int top = 44, bottom = Math.Max(top + rowH, ClientSize.Height - 44);
        int target = -1;
        if (screenTop < top) target = Math.Max(0, contentY - top);
        else if (screenBottom > bottom) target = Math.Max(0, contentY + rowH - bottom);
        if (target >= 0) {
            // WinForms AutoScrollPosition getter is negative, setter takes the positive offset.
            AutoScrollPosition = new Point(0, target);
        }
    }
    protected override bool IsInputKey(Keys keyData) {
        Keys k = keyData & Keys.KeyCode;
        if (k == Keys.Up || k == Keys.Down || k == Keys.Home || k == Keys.End) return true;
        return base.IsInputKey(keyData);
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if (divisionPopupOpen) {
            int last = Math.Max(0, availableDivs.Count - 6);
            switch (keyData & Keys.KeyCode) {
                case Keys.Escape: CloseDivisionPopup(); return true;
                case Keys.Home: divisionPopupScroll = 0; break;
                case Keys.End: divisionPopupScroll = last; break;
                case Keys.Up: divisionPopupScroll = Math.Max(0, divisionPopupScroll - 1); break;
                case Keys.Down: divisionPopupScroll = Math.Min(last, divisionPopupScroll + 1); break;
                default: return base.ProcessCmdKey(ref msg, keyData);
            }
            Invalidate();
            return true;
        }
        if (ws != null && ws.Count > 1) {
            Keys k = keyData & Keys.KeyCode;
            int next = selectedWeapon;
            if (k == Keys.Down) next = (selectedWeapon + 1) % ws.Count;
            else if (k == Keys.Up) next = (selectedWeapon - 1 + ws.Count) % ws.Count;
            else if (k == Keys.Home) next = 0;
            else if (k == Keys.End) next = ws.Count - 1;
            else return base.ProcessCmdKey(ref msg, keyData);
            MoveWeapon(next);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        if (ws == null || ws.Count < 2) return;
        int next = selectedWeapon;
        if (e.KeyCode == Keys.Down) next = (selectedWeapon + 1) % ws.Count;
        else if (e.KeyCode == Keys.Up) next = (selectedWeapon - 1 + ws.Count) % ws.Count;
        else if (e.KeyCode == Keys.Home) next = 0;
        else if (e.KeyCode == Keys.End) next = ws.Count - 1;
        else return;
        MoveWeapon(next);
        e.Handled = true;
    }
    protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); cardHeights.Clear(); Invalidate(); }
}
