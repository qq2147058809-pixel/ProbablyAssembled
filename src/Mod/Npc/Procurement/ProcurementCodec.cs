using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

internal static class ProcurementCodec
{
    internal const string SaveKey = "pcexpansion.production.procurement.v1";
    internal static string Serialize(ProcurementDocument.Document value)
    { ProcurementDocument.Validate(value); return FormalServerRoomJson.Serialize(value); }
    internal static ProcurementDocument.Document Parse(string raw, string run, int slot)
    {
        var token = FormalServerRoomJson.Parse(raw, 20);
        Fields(token,"Version","Run","Slot","Revision","Companies");
        Types(token,JTokenType.Integer,"Version","Slot","Revision"); Types(token,JTokenType.String,"Run");
        foreach(var company in Array(token,"Companies"))
        {
            Fields(company,"Channel","NextOfferDay","AttemptDay","VisitId","VisitKind","LastResult","Arrived","Contract");
            Types(company,JTokenType.Integer,"Channel","NextOfferDay","AttemptDay");
            Types(company,JTokenType.String,"VisitId","VisitKind","LastResult");Types(company,JTokenType.Boolean,"Arrived");
            var contract=company["Contract"]!;if(contract.Type==JTokenType.Null)continue;
            Fields(contract,"Id","Status","Offer","Delivered","EndDay","Paid","DeliveryArrived","BonusClaimed","BonusPaid","Receipts");
            Types(contract,JTokenType.String,"Id","Status");Types(contract,JTokenType.Integer,"Delivered","EndDay","Paid");
            Types(contract,JTokenType.Boolean,"DeliveryArrived","BonusClaimed","BonusPaid");
            foreach(var receipt in Array(contract,"Receipts"))
            { Fields(receipt,"Id","NativeId","Count","Paid");Types(receipt,JTokenType.String,"Id");Types(receipt,JTokenType.Integer,"NativeId","Count","Paid"); }
            var offer=contract["Offer"]!;
            Fields(offer,"Spec","Quantity","UnitPrice","Bonus","OfferDay","DueDay","WorkDays","EarliestDays","RequiredOrders","Inputs","AvailableCount");
            Types(offer,JTokenType.Integer,"Quantity","UnitPrice","Bonus","OfferDay","DueDay","WorkDays","EarliestDays","AvailableCount");
            var spec=offer["Spec"]!;
            Fields(spec,"Kind","Family","RecipeId","Template","Tier","MinimumRamGB","MinimumStorageGB","MinimumVramGB","CpuTier","GpuTier");
            Types(spec,JTokenType.String,"Family","RecipeId","Template");
            Types(spec,JTokenType.Integer,"Kind","Tier","MinimumRamGB","MinimumStorageGB","MinimumVramGB","CpuTier","GpuTier");
            if(offer["Inputs"] is not JObject inputs||inputs.Properties().Any(x=>x.Value.Type!=JTokenType.Integer))
                throw new InvalidOperationException("采购投入字典字段类型无效。");
            foreach(var order in Array(offer,"RequiredOrders"))
            { Fields(order,"ItemId","Quantity","OrderDay","ArrivalDay","Existing");Types(order,JTokenType.String,"ItemId");
                Types(order,JTokenType.Integer,"Quantity","OrderDay","ArrivalDay");Types(order,JTokenType.Boolean,"Existing"); }
        }
        var value=token.ToObject<ProcurementDocument.Document>(JsonSerializer.Create(new JsonSerializerSettings {
            MissingMemberHandling=MissingMemberHandling.Error,MetadataPropertyHandling=MetadataPropertyHandling.Ignore,
            ObjectCreationHandling=ObjectCreationHandling.Replace,TypeNameHandling=TypeNameHandling.None,
            DateParseHandling=DateParseHandling.None }))??throw new InvalidOperationException("采购记录不是对象。");
        ProcurementDocument.Validate(value);
        if(value.Run!=run)throw new InvalidOperationException("采购记录不属于当前游戏。");
        value.Slot=slot;return value;
    }
    private static JArray Array(JToken owner,string key)=>owner[key] as JArray??throw new InvalidOperationException("采购列表字段无效："+key);
    private static void Types(JToken owner,JTokenType type,params string[] keys)
    { foreach(var key in keys)if(owner[key]?.Type!=type)throw new InvalidOperationException("采购字段类型无效："+key); }
    private static void Fields(JToken token,params string[] expected)
    {
        if(token is not JObject value||value.Count!=expected.Length||value.Properties().Any(x=>!expected.Contains(x.Name,StringComparer.Ordinal)))
            throw new InvalidOperationException("采购记录字段缺失或不受支持。");
    }
}
