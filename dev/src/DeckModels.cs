using System.Collections.Generic;

public class PoolUnit
{
    public string UnitId;
    public string Name;
    public int UnitPrice;
    public string Transport;
    public int TransportPrice;
    public List<string> Transports = new List<string>();
    public List<int> TransportPrices = new List<int>();
    public List<string> TransportIds = new List<string>();
    public int SelectedVet;
    public int SelectedTransport = -1;
    public bool WithoutTransport;
    public bool[] Vet;
    public int[] Quantities = new int[0];   // 每档每卡数量 = round(NumInPack × XP 乘数)
    public int MaxPack;
    public bool MaxPackKnown;
    public int NumInPack;
}

public class Card
{
    public string UnitId;
    public string Unit;
    public int Vet;
    public int UnitPrice;
    public string TransportId;
    public string Transport;
    public int TransportPrice;
    public int Quantity;
}

public class UnitDivisionMembership
{
    public DivisionItem Division;
    public int? MaxPack;
    public int? PerPack;
    public double[] XpMul = new double[0];
    public bool AsTransport;
}

public class Slot
{
    public string Name;
    public int[] Costs;
    public PoolUnit[] Pool;
    public List<Card> Cards = new List<Card>();
}
