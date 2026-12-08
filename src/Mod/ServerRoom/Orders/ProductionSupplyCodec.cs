using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

internal static class ProductionSupplyCodec
{
    internal const string SaveKey = "pcexpansion.production.supplies.v1";
    internal static ProductionSupplyRules.Document Parse(string raw, string run, int slot)
    {
        var root = FormalServerRoomJson.Parse(raw, 12);
        Types(root, JTokenType.Integer, "Version");
        var version = (int)root["Version"]!;
        if (version == 1)
            Fields(root, "Version", "Run", "Slot", "Revision", "LastDieOrderDay", "MaterialNextDay", "Orders");
        else if (version == 2)
        {
            Fields(root, "Version", "Run", "Slot", "Revision", "LastDieOrderDay", "LastBasketDay", "MaterialNextDay", "Orders");
            Types(root, JTokenType.Integer, "LastBasketDay");
        }
        else if (version is 3 or ProductionSupplyRules.CurrentVersion)
        {
            Fields(root, "Version", "Run", "Slot", "Revision", "LastDieOrderDay", "MaterialLastOrderDay", "DieLastOrderDay",
                "MaterialNextDay", "Orders");
            Types(root, JTokenType.Integer, "MaterialLastOrderDay", "DieLastOrderDay");
        }
        else throw new InvalidOperationException("供应订单存档版本不受支持。");
        if (root["Orders"] is not JArray orders || root["MaterialNextDay"] is not JObject)
            throw new InvalidOperationException("供应订单列表无效。");
        Types(root, JTokenType.Integer, "Slot", "Revision", "LastDieOrderDay");
        Types(root, JTokenType.String, "Run");
        foreach (var field in ((JObject)root["MaterialNextDay"]!).Properties())
            if (field.Value.Type != JTokenType.Integer) throw new InvalidOperationException("材料预约日期类型无效。");
        foreach (var token in orders)
        {
            if (version == 1)
                Fields(token, "Id", "ItemId", "VisitId", "Quantity", "UnitPrice", "OrderDay", "DueDay", "ArrivedDay", "Purchased",
                    "BlueprintId", "BlueprintPrice", "Posted", "Receipts");
            else if (version == 2)
                Fields(token, "Id", "ItemId", "VisitId", "BasketId", "Quantity", "UnitPrice", "OrderDay", "DueDay", "ArrivedDay",
                    "Purchased", "BlueprintId", "BlueprintPrice", "Posted", "Receipts");
            else
                Fields(token, "Id", "ItemId", "VisitId", "BasketId", "Quantity", "UnitPrice", "OrderDay", "DueDay", "ArrivedDay",
                    "Purchased", "CompanyOrder", "LooseStock", "Posted", "Receipts");

            var order = (JObject)token;
            if (order["Receipts"] is not JObject) throw new InvalidOperationException("供应成交凭据缺失。");
            Types(order, JTokenType.Integer, "Quantity", "UnitPrice", "OrderDay", "DueDay", "ArrivedDay", "Purchased");
            Types(order, JTokenType.String, "Id", "ItemId", "VisitId");
            Types(order, JTokenType.Boolean, "Posted");
            if (version != 1) Types(order, JTokenType.String, "BasketId");
            if (version >= 3)
                Types(order, JTokenType.Boolean, "CompanyOrder", "LooseStock");
            else
            {
                Types(order, JTokenType.String, "BlueprintId");
                Types(order, JTokenType.Integer, "BlueprintPrice");
                order.Remove("BlueprintId");
                order.Remove("BlueprintPrice");
                order["LooseStock"] = (bool)order["Posted"]! && ProductionCatalog.SavedSupplyLimits((string)order["ItemId"]!)?.Channel == ProductionSupplyChannel.Dies;
            }
            var receipts = (JObject)order["Receipts"]!;
            foreach (var field in receipts.Properties().ToArray())
            {
                if (!int.TryParse(field.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var nativeId) ||
                    nativeId <= 0 || nativeId.ToString(CultureInfo.InvariantCulture) != field.Name)
                    throw new InvalidOperationException("供应成交原物身份无效。");
                if (version < 4)
                {
                    if (field.Value.Type != JTokenType.Integer) throw new InvalidOperationException("旧供应成交数量无效。");
                    field.Value = new JObject { ["Quantity"] = (int)field.Value, ["Cost"] = null,
                        ["WholesaleId"] = "", ["WholesaleTotal"] = null };
                    continue;
                }
                var receipt = field.Value;
                Fields(receipt, "Quantity", "Cost", "WholesaleId", "WholesaleTotal");
                Types(receipt, JTokenType.Integer, "Quantity");
                Types(receipt, JTokenType.String, "WholesaleId");
                if (receipt["Cost"]!.Type is not (JTokenType.Integer or JTokenType.Null) ||
                    receipt["WholesaleTotal"]!.Type is not (JTokenType.Integer or JTokenType.Null))
                    throw new InvalidOperationException("供应成交金额类型无效。");
            }
        }
        var lastSharedOrderDay = -1;
        if (version == 2)
        {
            lastSharedOrderDay = (int)root["LastBasketDay"]!;
            ((JObject)root).Remove("LastBasketDay");
        }
        // Supply DTOs have fields and finite integer dictionaries, unlike the
        // property-only room DTO whitelist. Decode only after this schema's checks.
        var value = root.ToObject<ProductionSupplyRules.Document>(JsonSerializer.Create(new JsonSerializerSettings {
            MissingMemberHandling = MissingMemberHandling.Error, MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            ObjectCreationHandling = ObjectCreationHandling.Replace, TypeNameHandling = TypeNameHandling.None,
            DateParseHandling = DateParseHandling.None })) ?? throw new InvalidOperationException("供应订单不是对象。");
        if (version == 2)
        {
            value.MaterialLastOrderDay = value.DieLastOrderDay = lastSharedOrderDay;
            var days = value.Orders.Where(order => order.BasketId.Length != 0).GroupBy(order => order.BasketId)
                .Select(group => group.First().OrderDay).OrderBy(day => day).ToArray();
            if (days.Length > ProductionSupplyRules.MaximumPendingBaskets ||
                days.Zip(days.Skip(1), (first, second) => (long)second - first).Any(gap => gap < 2) ||
                days.Length != 0 && (long)lastSharedOrderDay - days[days.Length - 1] == 1)
                throw new InvalidOperationException("旧供应篮数量或日期无效。");
        }
        value.Version = ProductionSupplyRules.CurrentVersion;
        ProductionSupplyRules.Validate(value);
        // The newest old basket identifies which companies received an order that day.
        // If its rows have already cleared, only the shared submission date survives.
        if (version == 2 && value.Orders.Any(order => order.BasketId.Length != 0 && order.OrderDay == lastSharedOrderDay))
        {
            value.MaterialLastOrderDay = LastSavedOrderDay(ProductionSupplyChannel.Materials);
            value.DieLastOrderDay = LastSavedOrderDay(ProductionSupplyChannel.Dies);
        }
        if (value.Run != run) throw new InvalidOperationException("供应订单不属于当前游戏。");
        value.Slot = slot; // Only the native copy-save slot changes; business facts remain intact.
        return value;

        int LastSavedOrderDay(ProductionSupplyChannel channel) =>
            ProductionSupplyRules.SavedCompanyOrders(value, channel).Where(order => order.BasketId.Length != 0)
                .Select(order => order.OrderDay).DefaultIfEmpty(-1).Max();
    }
    internal static string Serialize(ProductionSupplyRules.Document value) => FormalServerRoomJson.Serialize(value);
    private static void Types(JToken owner, JTokenType type, params string[] keys)
    {
        foreach (var key in keys)
            if (owner[key]?.Type != type) throw new InvalidOperationException("供应订单字段类型无效：" + key);
    }
    private static void Fields(JToken token, params string[] expected)
    {
        if (token is not JObject value || value.Properties().Count() != expected.Length ||
            value.Properties().Any(field => !expected.Contains(field.Name, StringComparer.Ordinal)))
            throw new InvalidOperationException("供应订单字段不完整或不受支持。");
    }
}
