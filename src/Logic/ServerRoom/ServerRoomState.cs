using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

/// <summary>机房模块的纯存档模型；物品树由工作间保管，这里只保存机架引用。</summary>
internal static class ServerRoomState
{
    internal const int Version = 2, EnableCost = 120, VisitLimit = 2;
    private static readonly int[] UpgradeCosts = { 150, 450, 1100, 2300, 4000 };
    private static readonly int[] SlotCounts = { 1, 2, 4, 6, 8, 10 };
    private static readonly string[] coinIds = { "anchor", "matrix", "stellar", "pulse", "singularity" };
    internal static IReadOnlyList<string> CoinIds { get; } = System.Array.AsReadOnly(coinIds);


    internal sealed class Document
    {
        public Document() { }
        public int Version { get; set; } = ServerRoomState.Version;
        public string EconomyRules { get; set; } = "hm-econ-v1";
        public string Run { get; set; } = "";
        public int Slot { get; set; }
        public long Revision { get; set; }
        public bool Enabled { get; set; }
        public List<Upgrade> Upgrades { get; set; } = new();
        public List<RackReference> Racks { get; set; } = new();
        public List<Coin> Coins { get; set; } = new();
        public MarketState Market { get; set; } = new();
        public ServerRoomNetworkModel.State Network { get; set; } = new();
        public List<Maintenance> Maintenance { get; set; } = new();
        public AutoSalePolicy AutoSale { get; set; } = new();
        public ServerRoomLedger.State Ledger { get; set; } = new();
        public List<Lease> Leases { get; set; } = new();
        public VisitState Visit { get; set; } = new();
        public int? LastSettledDay { get; set; }
    }

    internal sealed class Upgrade
    {
        public Upgrade() { }
        public bool Power { get; set; }
        public bool Cooling { get; set; }
    }

    internal sealed class RackReference
    {
        public RackReference() { }
        public int RackIndex { get; set; }
        public string RecordId { get; set; } = "";
        public int UniqueId { get; set; }
        public string Kind { get; set; } = "";
        public bool PoweredOn { get; set; }
        public string CoinId { get; set; } = "anchor";
        public int Priority { get; set; }
        public int Mode { get; set; } = 1;
        public bool AutoDownshift { get; set; }
    }

    internal sealed class Coin
    {
        public Coin() { }
        public string Id { get; set; } = "";
        public long MicroUnits { get; set; }
        public long BoughtMicro { get; set; }
        public long MinedMicro { get; set; }
        public decimal Cost { get; set; }
        public decimal ResidueCoin { get; set; }
        public long DailyNetMicro { get; set; }
        public int Pool { get; set; }
        public int NextPool { get; set; }
    }

    // Physical box identity survives rack, storage and NPC inventory transfers.
    internal sealed class Maintenance
    {
        public int UniqueId { get; set; }
        public int Tier { get; set; }
        public decimal Health { get; set; } = 100m;
    }
    internal sealed class AutoSalePolicy
    {
        // 0 off, 1 cover three nights, 2 percentage of the latest night's output.
        public int Kind { get; set; }
        public int Percent { get; set; } = 100;
        public List<int> CoinOrder { get; set; } = new() { 0, 1, 2, 3, 4 };
        public List<decimal> MinimumNetPrices { get; set; } = new() { 0m, 0m, 0m, 0m, 0m };
    }

    internal sealed class MarketState
    {
        public MarketState() { }
        public bool Initialized { get; set; }
        public int? QuoteDay { get; set; }
        public List<decimal> Prices { get; set; } = new();
        public List<Quote> History { get; set; } = new();
        public string RandomState { get; set; } = "";
        public string BoomMarker { get; set; } = "";
    }

    internal sealed class Quote
    {
        public Quote() { }
        public int Day { get; set; }
        public List<decimal> Prices { get; set; } = new();
    }

    internal sealed class Lease
    {
        public Lease() { }
        public string RecordId { get; set; } = "";
        public int UniqueId { get; set; }
        public string ContractId { get; set; } = "";
        public int RemainingDays { get; set; }
        public int StartedDay { get; set; }
        public int DurationDays { get; set; }
        public int DueDay { get; set; }
        public decimal EffectiveCompute { get; set; }
        public decimal Watts { get; set; }
        public decimal SigningElectricity { get; set; } = 1m;
        public string Configuration { get; set; } = "";
        public int DailyFee { get; set; }
        public decimal GrossRent { get; set; }
        public int PrepaidFees { get; set; }
        public int NetIncome { get; set; }
        public string CollectionSource { get; set; } = "";
        public decimal CollectionMultiplier { get; set; } = 1m;
    }

    internal sealed class VisitState
    {
        public VisitState() { }
        public string VisitId { get; set; } = "";
        public int Purchased { get; set; }
    }

    internal sealed class Change
    {
        internal Document Next { get; }
        internal int CashDelta { get; }
        internal bool Changed { get; }
        internal Change(Document next, int cashDelta, bool changed = true)
        { Next = next; CashDelta = cashDelta; Changed = changed; }
    }

    internal static Document New(string run, int slot)
    {
        var result = new Document { Run = run, Slot = slot };
        for (var i = 0; i < 5; i++)
        {
            result.Upgrades.Add(new Upgrade());
            result.Coins.Add(new Coin { Id = coinIds[i] });
        }
        Validate(result);
        return result;
    }

    internal static Document Clone(Document value) => new()
    {
        Version = value.Version,
        EconomyRules = value.EconomyRules,
        Run = value.Run,
        Slot = value.Slot,
        Revision = value.Revision,
        Enabled = value.Enabled,
        Upgrades = value.Upgrades.Select(Copy).ToList(),
        Racks = value.Racks.Select(Copy).ToList(),
        Coins = value.Coins.Select(Copy).ToList(),
        Market = Copy(value.Market),
        Network = ServerRoomNetworkModel.Copy(value.Network),
        Maintenance = value.Maintenance.Select(Copy).ToList(),
        AutoSale = Copy(value.AutoSale),
        Ledger = ServerRoomLedger.Copy(value.Ledger),
        Leases = value.Leases.Select(Copy).ToList(),
        Visit = Copy(value.Visit),
        LastSettledDay = value.LastSettledDay
    };

    private static Upgrade Copy(Upgrade value) => new()
    {
        Power = value.Power,
        Cooling = value.Cooling
    };

    private static RackReference Copy(RackReference value) => new()
    {
        RackIndex = value.RackIndex,
        RecordId = value.RecordId,
        UniqueId = value.UniqueId,
        Kind = value.Kind,
        PoweredOn = value.PoweredOn,
        CoinId = value.CoinId,
        Priority = value.Priority,
        Mode = value.Mode,
        AutoDownshift = value.AutoDownshift
    };

    private static Coin Copy(Coin value) => new()
    {
        Id = value.Id,
        MicroUnits = value.MicroUnits,
        BoughtMicro = value.BoughtMicro,
        MinedMicro = value.MinedMicro,
        Cost = value.Cost,
        ResidueCoin = value.ResidueCoin,
        DailyNetMicro = value.DailyNetMicro,
        Pool = value.Pool,
        NextPool = value.NextPool
    };

    private static Maintenance Copy(Maintenance value) => new()
    {
        UniqueId = value.UniqueId,
        Tier = value.Tier,
        Health = value.Health
    };

    private static AutoSalePolicy Copy(AutoSalePolicy value) => new()
    {
        Kind = value.Kind,
        Percent = value.Percent,
        CoinOrder = new(value.CoinOrder),
        MinimumNetPrices = new(value.MinimumNetPrices)
    };

    private static MarketState Copy(MarketState value) => new()
    {
        Initialized = value.Initialized,
        QuoteDay = value.QuoteDay,
        Prices = new(value.Prices),
        History = value.History.Select(Copy).ToList(),
        RandomState = value.RandomState,
        BoomMarker = value.BoomMarker
    };

    private static Quote Copy(Quote value) => new()
    {
        Day = value.Day,
        Prices = new(value.Prices)
    };

    private static Lease Copy(Lease value) => new()
    {
        RecordId = value.RecordId,
        UniqueId = value.UniqueId,
        ContractId = value.ContractId,
        RemainingDays = value.RemainingDays,
        StartedDay = value.StartedDay,
        DurationDays = value.DurationDays,
        DueDay = value.DueDay,
        EffectiveCompute = value.EffectiveCompute,
        Watts = value.Watts,
        SigningElectricity = value.SigningElectricity,
        Configuration = value.Configuration,
        DailyFee = value.DailyFee,
        GrossRent = value.GrossRent,
        PrepaidFees = value.PrepaidFees,
        NetIncome = value.NetIncome,
        CollectionSource = value.CollectionSource,
        CollectionMultiplier = value.CollectionMultiplier
    };

    private static VisitState Copy(VisitState value) => new()
    {
        VisitId = value.VisitId,
        Purchased = value.Purchased
    };

    internal static int CompletedStages(Document value) =>
        value.Upgrades.TakeWhile(stage => stage.Power && stage.Cooling).Count();
    internal static int UnlockedSlots(Document value)
    { var stages = CompletedStages(value); return !value.Enabled ? 0 : SlotCounts[stages]; }
    internal static int HighestTier(Document value)
    { var stages = CompletedStages(value); return !value.Enabled ? 0 : Math.Min(5, stages + 1); }

    internal static Change PrepareEnable(Document source)
    {
        if (source.Enabled) throw new InvalidOperationException("机房已经启用。");
        var next = Advance(source); next.Enabled = true;
        ServerRoomLedger.Add(next, next.Market.QuoteDay ?? 0, a => a.InvestmentCash = EnableCost);
        Validate(next);
        return new Change(next, -EnableCost);
    }

    // true buys the next power stage; false buys its cooling stage.
    internal static Change PrepareUpgrade(Document source, bool power)
    {
        var stage = CompletedStages(source);
        if (!source.Enabled || stage == 5) throw new InvalidOperationException("当前不能扩建机房。");
        var old = source.Upgrades[stage];
        if (power ? old.Power : old.Cooling) throw new InvalidOperationException("该项升级已经购买。");
        var next = Advance(source);
        if (power) next.Upgrades[stage].Power = true; else next.Upgrades[stage].Cooling = true;
        if (next.Network.Day.HasValue)
            next.Network = ServerRoomNetworkModel.PrepareElectricity(next.Network, next.Run, next.Slot,
                next.Upgrades[0].Power && next.Upgrades[0].Cooling);
        ServerRoomLedger.Add(next, next.Market.QuoteDay ?? 0, a => a.InvestmentCash = UpgradeCosts[stage]);
        Validate(next);
        return new Change(next, -UpgradeCosts[stage]);
    }

    internal static Document Advance(Document source)
    {
        var next = Clone(source);
        next.Revision = checked(source.Revision + 1);
        return next;
    }

    internal static void Validate(Document value)
    {
        if (value == null || value.Version != Version || value.EconomyRules != "hm-econ-v1" || !Token(value.Run) || value.Slot < 0 || value.Revision < 0 ||
            value.Upgrades == null || value.Upgrades.Count != 5 || value.Racks == null || value.Coins == null ||
            value.Market == null || value.Leases == null || value.Visit == null)
            throw new InvalidOperationException("机房封套字段无效。");
        var incomplete = false; var complete = 0;
        foreach (var stage in value.Upgrades)
        {
            if (stage == null || !value.Enabled && (stage.Power || stage.Cooling) || incomplete && (stage.Power || stage.Cooling))
                throw new InvalidOperationException("机房升级顺序无效。");
            if (stage.Power && stage.Cooling) complete++;
            else incomplete = true;
        }
        var limit = value.Enabled ? SlotCounts[complete] : 0;
        var racks = new HashSet<int>(); var records = new HashSet<string>(StringComparer.Ordinal); var identities = new HashSet<int>();
        foreach (var rack in value.Racks)
            if (rack == null || rack.RackIndex < 0 || rack.RackIndex >= limit || !racks.Add(rack.RackIndex) ||
                !Token(rack.RecordId) || !records.Add(rack.RecordId) || rack.UniqueId < 0 || !identities.Add(rack.UniqueId) ||
                rack.Kind != "mining" && rack.Kind != "server" || rack.Kind == "server" && rack.PoweredOn ||
                !coinIds.Contains(rack.CoinId, StringComparer.Ordinal) ||
                rack.Priority < 0 || rack.Priority >= 10 || rack.Mode is < 0 or > 2)
                throw new InvalidOperationException("机架引用或运行状态无效。");
        if (value.Coins.Count != 5) throw new InvalidOperationException("五币记录不完整。");
        for (var i = 0; i < 5; i++)
        {
            var coin = value.Coins[i];
            if (coin == null || coin.Id != coinIds[i] || coin.MicroUnits < 0 || coin.BoughtMicro < 0 || coin.MinedMicro < 0 ||
                coin.BoughtMicro > coin.MicroUnits || coin.MinedMicro != coin.MicroUnits - coin.BoughtMicro ||
                coin.Cost < 0 || coin.BoughtMicro == 0 && coin.Cost != 0 || coin.DailyNetMicro == long.MinValue ||
                coin.Pool is < 0 or > 1 || coin.NextPool is < 0 or > 1)
                throw new InvalidOperationException("钱包数量、来源或持仓成本无效。");
            ServerRoomMiningModel.ValidateResidue(coin.ResidueCoin);
        }
        if (value.Maintenance == null || value.AutoSale == null || value.AutoSale.Kind is < 0 or > 2 ||
            value.AutoSale.Percent is < 0 or > 100 || value.AutoSale.Percent % 10 != 0 ||
            value.AutoSale.CoinOrder == null || !value.AutoSale.CoinOrder.OrderBy(i => i).SequenceEqual(new[] { 0, 1, 2, 3, 4 }) ||
            value.AutoSale.MinimumNetPrices == null || value.AutoSale.MinimumNetPrices.Count != 5 ||
            value.AutoSale.MinimumNetPrices.Any(price => price < 0 || price > 15000000m))
            throw new InvalidOperationException("维护记录或自动出售策略无效。");
        var maintained = new HashSet<int>();
        foreach (var item in value.Maintenance)
            if (item == null || item.UniqueId < 0 || !maintained.Add(item.UniqueId) || item.Tier is < 1 or > 5 || item.Health < 0 || item.Health > 100)
                throw new InvalidOperationException("箱体维护身份无效。");
        if (value.Racks.Any(rack => rack.Kind == "mining" && !maintained.Contains(rack.UniqueId)))
            throw new InvalidOperationException("已上架矿机缺少维护记录。");
        ServerRoomMarket.Validate(value.Market);
        ServerRoomNetworkModel.Validate(value.Network);
        ServerRoomLedger.Validate(value.Ledger);
        if (value.Network.Day != value.Market.QuoteDay || value.Market.Initialized != value.Network.Day.HasValue ||
            value.Ledger.Days.Any(day => value.Market.QuoteDay.HasValue && day.Date > value.Market.QuoteDay.Value))
            throw new InvalidOperationException("网络、账本与行情日期不一致。");
        if (value.Market.Initialized)
            for (var i = 0; i < 5; i++)
                ServerRoomTradeProtocol.ValidatePosition(value.Market.Prices[i], ServerRoomTradeMath.Depth(i), value.Coins[i].DailyNetMicro);
        if (value.LastSettledDay < 0 || value.LastSettledDay != null &&
            (!value.Market.Initialized || value.Market.QuoteDay != value.LastSettledDay))
            throw new InvalidOperationException("行情与最后日结日期不一致。");
        var leasedRecords = new HashSet<string>(StringComparer.Ordinal);
        var contracts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var lease in value.Leases)
        {
            if (lease == null || !Token(lease.RecordId) || !Token(lease.ContractId) ||
                !value.Market.Initialized || lease.StartedDay > value.Market.QuoteDay ||
                !leasedRecords.Add(lease.RecordId) || !contracts.Add(lease.ContractId))
                throw new InvalidOperationException("租约身份重复或无效。");
            var machine = value.Racks.SingleOrDefault(rack => rack.RecordId == lease.RecordId);
            if (machine == null || machine.Kind != "server" || machine.UniqueId != lease.UniqueId)
                throw new InvalidOperationException("租约没有匹配的服务器。");
            ServerRoomLeaseContract.Validate(lease, value.LastSettledDay);
        }
        if (value.Visit.VisitId == null || value.Visit.VisitId != "" && !Token(value.Visit.VisitId) ||
            value.Visit.Purchased < 0 || value.Visit.Purchased > VisitLimit || value.Visit.VisitId == "" && value.Visit.Purchased != 0)
            throw new InvalidOperationException("设备来访额度无效。");
    }

    private static bool Token(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256 &&
        !value.Any(char.IsControl) && value == value.Trim();

}
