using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Linq;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;
using HandStack.Data.Client;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.DataObject;

using Newtonsoft.Json.Linq;

namespace HDS.Function.ERP
{
    public class ERP031
    {
        private const int MaxDiscountRate = 10;

        public DataSet? GF01(List<DynamicParameter> dynamicParameters, DataContext dataContext)
        {
            var partnerCode = dynamicParameters.Value("PartnerCode").ToStringSafe();
            var lines = JArray.Parse(dynamicParameters.Value("LinesJson").ToStringSafe());
            if (lines.Count == 0)
            {
                throw new InvalidOperationException("견적을 계산할 품목을 한 개 이상 추가하세요");
            }

            using var client = new SQLiteClient(dataContext.connectionString);
            var partner = FindPartner(client, partnerCode);
            var items = FindItems(client);
            var gradeDiscount = GetGradeDiscount(partner["Grade"].ToStringSafe());

            var quoteLines = new DataTableHelper();
            quoteLines.AddColumn("LineNo", typeof(int));
            quoteLines.AddColumn("ItemCode", typeof(string));
            quoteLines.AddColumn("ItemName", typeof(string));
            quoteLines.AddColumn("Qty", typeof(long));
            quoteLines.AddColumn("UnitPrice", typeof(long));
            quoteLines.AddColumn("DiscountRate", typeof(int));
            quoteLines.AddColumn("SupplyAmount", typeof(long));
            quoteLines.AddColumn("VatAmount", typeof(long));
            quoteLines.AddColumn("Message", typeof(string));

            var remainQuantities = items.ToDictionary(item => item.Key, item => Convert.ToInt64(item.Value["Available"]));
            var supplyTotal = 0L;
            var vatTotal = 0L;
            var rowIndex = 0;
            foreach (var line in lines)
            {
                var itemCode = line.Value<string>("ItemCode") ?? "";
                var qty = line.Value<long?>("Qty") ?? 0;
                if (items.TryGetValue(itemCode, out var item) == false)
                {
                    throw new InvalidOperationException($"품목 '{itemCode}'을 찾을 수 없습니다");
                }

                if (qty <= 0)
                {
                    throw new InvalidOperationException($"{item["ItemName"]}의 수량은 1 이상이어야 합니다");
                }

                var unitPrice = Convert.ToInt64(item["SalesPrice"]);
                var discountRate = Math.Min(gradeDiscount + GetQuantityDiscount(qty), MaxDiscountRate);
                var supplyAmount = qty * unitPrice * (100 - discountRate) / 100;
                var vatAmount = supplyAmount / 10;
                var isAvailable = remainQuantities[itemCode] >= qty;
                remainQuantities[itemCode] -= qty;
                supplyTotal += supplyAmount;
                vatTotal += vatAmount;

                quoteLines.NewRow();
                quoteLines.SetValue(rowIndex, 0, line.Value<int?>("LineNo") ?? rowIndex + 1);
                quoteLines.SetValue(rowIndex, 1, itemCode);
                quoteLines.SetValue(rowIndex, 2, item["ItemName"].ToStringSafe());
                quoteLines.SetValue(rowIndex, 3, qty);
                quoteLines.SetValue(rowIndex, 4, unitPrice);
                quoteLines.SetValue(rowIndex, 5, discountRate);
                quoteLines.SetValue(rowIndex, 6, supplyAmount);
                quoteLines.SetValue(rowIndex, 7, vatAmount);
                quoteLines.SetValue(rowIndex, 8, isAvailable ? "즉시 출하" : $"재고 부족, 조달 {item["LeadTimeDays"]}일");
                rowIndex++;
            }

            var creditRemain = Convert.ToInt64(partner["CreditRemain"]);
            var summary = new DataTableHelper();
            summary.AddColumn("SupplyAmount", typeof(long));
            summary.AddColumn("VatAmount", typeof(long));
            summary.AddColumn("TotalAmount", typeof(long));
            summary.AddColumn("CreditRemain", typeof(long));
            summary.AddColumn("CreditMessage", typeof(string));
            summary.NewRow();
            summary.SetValue(0, 0, supplyTotal);
            summary.SetValue(0, 1, vatTotal);
            summary.SetValue(0, 2, supplyTotal + vatTotal);
            summary.SetValue(0, 3, creditRemain);
            summary.SetValue(0, 4, supplyTotal + vatTotal <= creditRemain ? "여신 한도 이내" : "여신 한도 초과");

            var result = new DataSet();
            result.Tables.Add(quoteLines.GetDataTable());
            result.Tables.Add(summary.GetDataTable());
            return result;
        }

        private static DataRow FindPartner(SQLiteClient client, string partnerCode)
        {
            const string sql = @"
SELECT P.Grade, C.CreditLimit - C.Outstanding AS CreditRemain
FROM DMO_Partner P
    INNER JOIN ERP_PartnerCredit C ON C.PartnerCode = P.PartnerCode
WHERE P.PartnerCode = @PartnerCode
    AND P.PartnerType = 'C'
    AND P.UseYN = 'Y'";
            var parameters = new List<SQLiteParameter>()
            {
                client.CreateParameter(DbType.String, "@PartnerCode", partnerCode)!
            };
            using var dataSet = client.ExecuteDataSet(sql, parameters, CommandType.Text);
            if (dataSet == null || dataSet.Tables.Count == 0 || dataSet.Tables[0].Rows.Count == 0)
            {
                throw new InvalidOperationException("거래처를 선택하세요");
            }

            return dataSet.Tables[0].Rows[0];
        }

        private static Dictionary<string, DataRow> FindItems(SQLiteClient client)
        {
            const string sql = @"
SELECT I.ItemCode, I.ItemName, I.SalesPrice, I.LeadTimeDays, A.Available
FROM DMO_Item I
    INNER JOIN ERP_ItemAvailability A ON A.ItemCode = I.ItemCode
WHERE I.UseYN = 'Y'";
            using var dataSet = client.ExecuteDataSet(sql, CommandType.Text);
            return dataSet?.Tables[0].Rows.Cast<DataRow>().ToDictionary(row => row["ItemCode"].ToStringSafe()) ?? new Dictionary<string, DataRow>();
        }

        private static int GetGradeDiscount(string grade)
        {
            return grade switch
            {
                "A" => 5,
                "B" => 3,
                _ => 0
            };
        }

        private static int GetQuantityDiscount(long qty)
        {
            return qty switch
            {
                >= 100 => 5,
                >= 50 => 3,
                _ => 0
            };
        }
    }
}
