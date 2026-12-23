using System;
using System.Collections.Generic;

internal sealed class DlcPolicy
{
    public string Id;
    public string Zh;
    public string En;
}

internal sealed class DivisionPolicy
{
    public string Id;
    public string DlcId;
}

internal sealed class PolicyData
{
    public byte[] JsonBytes;
    public byte[] ZhBytes;
    public byte[] EnBytes;
    public string JsonSha;
    public string ZhSha;
    public string EnSha;
    public List<DlcPolicy> Dlcs = new List<DlcPolicy>();
    public List<DivisionPolicy> Divisions = new List<DivisionPolicy>();
    public Dictionary<string, string> ZhNames = new Dictionary<string, string>(StringComparer.Ordinal);
    public Dictionary<string, string> EnOverrides = new Dictionary<string, string>(StringComparer.Ordinal);
    public HashSet<string> DivisionIds = new HashSet<string>(StringComparer.Ordinal);
    public HashSet<string> DlcIds = new HashSet<string>(StringComparer.Ordinal);
    public Dictionary<string, string> DivisionDlc = new Dictionary<string, string>(StringComparer.Ordinal);
}

internal sealed class ArmorValue
{
    public string Family;
    public int Index;
}

internal sealed class AttributeSet
{
    public ArmorValue ArmorFront;
    public ArmorValue ArmorSides;
    public ArmorValue ArmorRear;
    public ArmorValue ArmorTop;
    public bool? Era;
    public bool AaRadar;
    public string BombMode;
    public long? Price;
    public double? Hp;
    public double? Speed;
    public double? RoadSpeed;
    public double? FuelCapacity;
    public double? FuelMoveDuration;
    public double? Concealment;
    public double? DeployTime;
    public double? PackTime;
    public double? SupplyCapacity;
    public double? Dangerousness;
    public double? Ecm;
    public double? VisionStandard;
    public double? VisionLow;
    public double? VisionHigh;
    public double? OpticStandard;
    public double? OpticLow;
    public double? OpticHigh;
    public double? OpticAntiRadar;
    public double? AltGRU;
    public double? PlaneSpeed;
    public double? AgilityGRU;
    public double? FlyAltGRU;
    public double? NearGroundAltGRU;
    public double? BombDist;
    public double? BombTime;
}

internal sealed class WeaponData
{
    public int MountIndex;
    public string WeaponId;
    public string AmmunitionId;
    public string MissileId;
    public int WeaponCount;
    public double? SalvoCount;
    public double? RoundsPerSalvo;
    public double? TotalRounds;
    public string Caliber;
    public string Type;
    public List<string> Traits;
    public string DamageFamily;
    public int? DamageFamilyIndex;
    public string DecayTableId;
    public double? Penetration;
}

internal sealed class UnitData
{
    public string UnitId;
    public string NameZh;
    public string NameEn;
    public string Country;
    public string Coalition;
    public string Slot;
    public List<string> DlcIds = new List<string>();
    public bool IsTransportOnly;
    public bool IsBuilding;
    public AttributeSet Attributes = new AttributeSet();
    public List<string> Specialties = new List<string>();
    public List<string> Skills = new List<string>();
    public string ExperienceProfileId;
    public List<WeaponData> Weapons = new List<WeaponData>();
}

internal sealed class TransportEntry
{
    public string TransportId;
    public long TransportPrice;
}

internal sealed class PoolEntry
{
    public string UnitId;
    public long UnitPrice;
    public int? MaxCards;
    public long BaseQuantity;
    public List<double> XpMultipliers = new List<double>();
    public List<long> QuantityByVet = new List<long>();
    public bool WithoutTransport;
    public List<TransportEntry> AllowedTransports = new List<TransportEntry>();
}

internal sealed class SlotData
{
    public string Slot;
    public List<long> Costs = new List<long>();
    public List<PoolEntry> Pool = new List<PoolEntry>();
}

internal sealed class DivisionData
{
    public string DivisionId;
    public string DlcId;
    public string NameZh;
    public string NameEn;
    public string Country;
    public string Coalition;
    public int MaxAP;
    public List<SlotData> Slots = new List<SlotData>();
}

internal sealed class AmmunitionData
{
    public string AmmunitionId;
    public Dictionary<string, double?> Parameters = new Dictionary<string, double?>(StringComparer.Ordinal);
}

internal sealed class MissileData
{
    public string MissileId;
    public double? DefaultSpeed;
    public double? DefaultAcceleration;
    public double? AscentSpeed;
    public double? AscentAcceleration;
    public double? TerminalSpeed;
    public double? TerminalAcceleration;
    public double? CruiseAltitude;
    public double? TerminalStartDistance;
    public string StressCapacity;
}

internal sealed class PublicModel
{
    public PolicyData Policy;
    public string DatasetVersion;
    public string GeneratedAtUtc;
    public List<DlcPolicy> Dlcs = new List<DlcPolicy>();
    public List<DivisionData> Divisions = new List<DivisionData>();
    public List<UnitData> Units = new List<UnitData>();
    public List<AmmunitionData> Ammunition = new List<AmmunitionData>();
    public List<MissileData> Missiles = new List<MissileData>();
    public Dictionary<string, int> ExpectedDivisionCodes = new Dictionary<string, int>(StringComparer.Ordinal);
    public Dictionary<string, int> ExpectedUnitCodes = new Dictionary<string, int>(StringComparer.Ordinal);
    public byte[] UnitsBytes;
    public byte[] CodecMapBytes;
    public byte[] ManifestBytes;
}

internal sealed class ExportResult
{
    public string Mode;
    public string DatasetVersion;
    public string GeneratedAtUtc;
    public int DlcCount;
    public int DivisionCount;
    public int UnitCount;
    public int WeaponMountCount;
    public int AmmunitionCount;
    public int MissileCount;
    public int ManifestSizeBytes;
    public int CodecMapSizeBytes;
    public int UnitsSizeBytes;
    public string ManifestSha256;
    public string CodecMapSha256;
    public string UnitsSha256;
}
