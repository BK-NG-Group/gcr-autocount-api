using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nancy;
using Nancy.Extensions;
using Newtonsoft.Json;
using static GCR_autocount_api.Utils;

namespace GCR_autocount_api.Doctypes
{
    public class StockItem : AuthenticatedModule
    {
        const string DoctypeName = "StockItem";
        const string DatabaseTable = "Item";
        const string UOMTable = "ItemUOM";
        AutoCount.Data.DBSetting dbSetting;
        AutoCount.Authentication.UserSession userSession;

        public StockItem()
        {
            //this.dbSetting = new AutoCount.Data.DBSetting(AutoCount.Data.DBServerType.SQL2000, ".\\A2006", "test", "test123456", "AED_Shrdc");
            //this.userSession = new AutoCount.Authentication.UserSession(dbSetting);
            dbSetting = Auth.dbSetting;
            userSession = Auth.userSession;
            Run();
        }

        public static void Test()
        {
            StockItem stockItem = new StockItem();

        }

        private void Run()
        {
            Get($"/{DoctypeName}/getAll", _ =>
            {
                try
                {
                    Response response = GetAll(this.Request);
                    return response;
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }

            });

            Get($"/{DoctypeName}/getSingle/{{itemCode}}", args =>
            {
                try
                {
                    Response response = GetSingle(args.itemCode, this.Request);
                    return response;
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }
            });

            Post($"/{DoctypeName}/add", args =>
            {
                dynamic jsonData = Utils.ParseRequest(this.Request);

                string itemCode = jsonData.itemCode;
                string description = jsonData.description;
                string uom = jsonData.uom;

                string unitCost = jsonData.unitCost;
                string price = jsonData.price;
                string costingMethod = jsonData.costingMethod;
                string itemGroup = jsonData.itemGroup;
                string leadTime = jsonData.leadTime;
                string dutyRate = jsonData.dutyRate;
                string taxType = jsonData.taxType;
                string purchaseTaxType = jsonData.purchaseTaxType;
                // Optional (Firm App, Dec 2026): service items such as fees. Omitted = AutoCount's defaults, as before.
                string stockControl = jsonData.stockControl == null ? null : jsonData.stockControl.ToString();
                string taxCode = jsonData.taxCode == null ? null : jsonData.taxCode.ToString();
                string classification = jsonData.classification == null ? null : jsonData.classification.ToString();

                try
                {
                    Response response = Add(itemCode, description, uom, unitCost, price, costingMethod, itemGroup,
                        leadTime, dutyRate, taxType, purchaseTaxType, stockControl, taxCode, classification);
                    return response;
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    if (ex.Message != null && ex.Message.Contains("Nothing was saved."))
                    {
                        var refused = (Response)Response.AsJson(new { success = false, message = ex.Message });
                        refused.StatusCode = ex.Message.Contains("already exists")
                            ? HttpStatusCode.Conflict
                            : HttpStatusCode.BadRequest;
                        return refused;
                    }
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }

            });

            Put($"/{DoctypeName}/edit", args =>
            {
                dynamic jsonData = Utils.ParseRequest(this.Request);

                string itemCode = jsonData.itemCode;
                string description = jsonData.description;
                string uom = jsonData.uom;

                string unitCost = jsonData.unitCost;
                string price = jsonData.price;
                string costingMethod = jsonData.costingMethod;
                string itemGroup = jsonData.itemGroup;
                string leadTime = jsonData.leadTime;
                string dutyRate = jsonData.dutyRate;
                string taxType = jsonData.taxType;
                string purchaseTaxType = jsonData.purchaseTaxType;

                try
                {
                    Response response = Edit(itemCode, description, uom, unitCost, price, costingMethod, itemGroup,
                        leadTime, dutyRate, taxType, purchaseTaxType);
                    return response;
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }

            });

            Delete($"/{DoctypeName}/delete/{{docNo}}", args => {
                try
                {
                    Response response = Delete(args.docNo);
                    return response;
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }
            });

            Get($"/{DoctypeName}/count", _ =>
            {
                try
                {
                    return Sql.GetCountFromSql(userSession, DatabaseTable, this.Request);
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }
            });


        }

        private string GetAll(Request request = null)
        {
            string dbName = userSession.DBSetting.DBName;

            bool expandUoms = request != null && request.Query.ContainsKey("$expand") &&
                              request.Query["$expand"].ToString().ToLower().Contains("uoms");

            string baseQuery = $"SELECT * FROM [{dbName}].[dbo].[{DatabaseTable}]";

            if (ODataHelper.HasODataParams(request))
            {
                baseQuery = ODataHelper.BuildQuery(baseQuery, request, DatabaseTable, dbName);
            }
            else
            {
                baseQuery = $"SELECT TOP(5) * FROM [{dbName}].[dbo].[{DatabaseTable}]";
            }

            DataTable itemTable = userSession.DBSetting.GetDataTable(baseQuery, false);

            if (!expandUoms)
            {
                return Utils.DataTableToJsonString(itemTable);
            }

            var resultList = new List<Dictionary<string, object>>();
            foreach (DataRow itemRow in itemTable.Rows)
            {
                var itemDict = new Dictionary<string, object>();
                foreach (DataColumn col in itemTable.Columns)
                {
                    itemDict[col.ColumnName] = itemRow[col];
                }

                string itemCode = itemRow["ItemCode"].ToString();
                string uomQuery = $"SELECT UOM, Rate, Cost, Price FROM [{dbName}].[dbo].[{UOMTable}] " +
                    $"WHERE ItemCode = @itemCode ORDER BY Rate";
                DataTable uomTable = userSession.DBSetting.GetDataTable(uomQuery, false, new object[] {
                    new SqlParameter("itemCode", itemCode)
                });

                var uomsList = new List<Dictionary<string, object>>();
                foreach (DataRow uomRow in uomTable.Rows)
                {
                    var uomDict = new Dictionary<string, object>();
                    foreach (DataColumn col in uomTable.Columns)
                    {
                        uomDict[col.ColumnName] = uomRow[col];
                    }
                    uomsList.Add(uomDict);
                }
                itemDict["UOMs"] = uomsList;

                resultList.Add(itemDict);
            }

            return JsonConvert.SerializeObject(resultList, Formatting.Indented);
        }

        private string GetSingle(string itemCode, Request request)
        {
            string dbName = userSession.DBSetting.DBName;

            string itemQuery = $"SELECT * FROM [{dbName}].[dbo].[{DatabaseTable}] WHERE ItemCode = @itemCode";
            DataTable itemTable = userSession.DBSetting.GetDataTable(itemQuery, false, new object[] {
                new SqlParameter("itemCode", itemCode)
            });

            if (itemTable.Rows.Count == 0)
            {
                return "[]";
            }

            var result = new Dictionary<string, object>();
            var itemRow = itemTable.Rows[0];

            foreach (DataColumn col in itemTable.Columns)
            {
                result[col.ColumnName] = itemRow[col];
            }

            bool expandUoms = request.Query.ContainsKey("$expand") &&
                              request.Query["$expand"].ToString().ToLower().Contains("uoms");

            if (expandUoms)
            {
                string uomQuery = $"SELECT UOM, Rate, Cost, Price FROM [{dbName}].[dbo].[{UOMTable}] " +
                    $"WHERE ItemCode = @itemCode ORDER BY Rate";
                DataTable uomTable = userSession.DBSetting.GetDataTable(uomQuery, false, new object[] {
                    new SqlParameter("itemCode", itemCode)
                });

                var uomsList = new List<Dictionary<string, object>>();
                foreach (DataRow row in uomTable.Rows)
                {
                    var uomDict = new Dictionary<string, object>();
                    foreach (DataColumn col in uomTable.Columns)
                    {
                        uomDict[col.ColumnName] = row[col];
                    }
                    uomsList.Add(uomDict);
                }
                result["UOMs"] = uomsList;
            }

            return JsonConvert.SerializeObject(result, Formatting.Indented);
        }

        private string Add(string itemCode, string description, string uom, string unitCost, string price, 
            string costingMethod, string itemGroup, string leadTime, string dutyRate, string taxType, 
            string purchaseTaxType, string stockControl = null, string taxCode = null, string classification = null)
        {
            if (itemCode != null) itemCode = itemCode.Trim();
            if (string.IsNullOrWhiteSpace(itemCode) || string.IsNullOrWhiteSpace(description))
                throw new Exception("itemCode and description are required. Nothing was saved.");
            if (Auth.Login(userSession))
            {
                // never overwrite: an existing item code is refused
                DataTable existing = userSession.DBSetting.GetDataTable(
                    "SELECT ItemCode FROM Item WHERE ItemCode = @itemCode", false,
                    new object[] { new SqlParameter("itemCode", itemCode) });
                if (existing.Rows.Count > 0)
                    throw new Exception($"Item {itemCode} already exists. Nothing was saved.");
                bool recalculate = false;
                Utils.Log("Creating ItemDataAccess cmd...");
                AutoCount.Stock.Item.ItemDataAccess cmd =
                    AutoCount.Stock.Item.ItemDataAccess.Create(userSession, userSession.DBSetting);
                Utils.Log("Created ItemDataAccess cmd done.");
                Utils.Log("Creating NewItem... *Very slow*");
                AutoCount.Stock.Item.ItemEntity itemEntity = cmd.NewItem(); // ** Takes very long time !!!
                Utils.Log("Created NewItem done.");

                Utils.Log("Adding stuff into NewItem entity...");
                itemEntity.ItemCode = itemCode;

                itemEntity.Description = description;
                itemEntity.BaseUomRecord.Uom = uom;

                if (!string.IsNullOrEmpty(unitCost)) 
                {
                    decimal x = decimal.Parse(unitCost.ToString());
                    itemEntity.BaseUomRecord.StandardCost = x;
                }

                if (!string.IsNullOrEmpty(price))
                {
                    decimal x = decimal.Parse(price.ToString());
                    itemEntity.BaseUomRecord.StandardSellingPrice = x;
                }

                if (!string.IsNullOrEmpty(unitCost) && !string.IsNullOrEmpty(price))
                {
                    if (decimal.Parse(unitCost.ToString()) > decimal.Parse(price.ToString()))
                    {
                        throw new Exception("Price must be greater or equal to cost.");
                    }
                }


                //0 : Fixed Cost
                //1 : Weighted Average
                //2 : FIFO
                //3 : LIFO

                if (!string.IsNullOrEmpty(costingMethod))
                {
                    int x = int.Parse(costingMethod.ToString());
                    itemEntity.CostingMethod = x;
                }

                if (!string.IsNullOrEmpty(dutyRate))
                {
                    decimal x = decimal.Parse(dutyRate.ToString());
                    itemEntity.DutyRate = x;
                }

                itemEntity.ItemGroup = itemGroup;
                itemEntity.LeadTime = leadTime;
                // "F"/"false" = a service item (no stock kept), e.g. a fee
                if (!string.IsNullOrEmpty(stockControl))
                    itemEntity.StockControl = !(stockControl.Trim().ToUpper() == "F" || stockControl.Trim().ToLower() == "false");
                // the SST code AutoCount fills in on a sales line ("" = none)
                if (taxCode != null)
                    itemEntity.TaxCode = taxCode.Trim().Length == 0 ? null : taxCode.Trim();
                // e-Invoice classification, e.g. "022" (Others)
                if (!string.IsNullOrWhiteSpace(classification))
                    itemEntity.Classification = classification.Trim();
                //itemEntity.TaxType = taxType;
                //itemEntity.PurchaseTaxType = purchaseTaxType;

                Utils.Log("Added stuff into NewItem entity done.");
                Utils.Log("Saving data... (Sometimes slow)");
                cmd.SaveData(itemEntity);
                Utils.Log("Saved data done.");

                Utils.Log($"Saved {itemCode} successfully");

                return $"{DoctypeName} added: {itemCode}";

            }
            return $"{DoctypeName} add error: Login failed";
        }

        private string Edit(string itemCode, string description, string uom, string unitCost, string price,
            string costingMethod, string itemGroup, string leadTime, string dutyRate, string taxType,
            string purchaseTaxType)
        {
            if (Auth.Login(userSession))
            {
                bool recalculate = true;

                AutoCount.Stock.Item.ItemDataAccess cmd =
                    AutoCount.Stock.Item.ItemDataAccess.Create(userSession, userSession.DBSetting);
                AutoCount.Stock.Item.ItemEntity itemEntity;

                itemEntity = cmd.LoadItem(itemCode, AutoCount.Stock.Item.ItemEntryAction.Edit);
                itemEntity.Description = description;
                itemEntity.BaseUomRecord.Uom = uom;

                if (!string.IsNullOrEmpty(unitCost))
                {
                    decimal x = decimal.Parse(unitCost.ToString());
                    itemEntity.BaseUomRecord.StandardCost = x;
                } 

                if (!string.IsNullOrEmpty(price))
                {
                    decimal x = decimal.Parse(price.ToString());
                    itemEntity.BaseUomRecord.StandardSellingPrice = x;
                } 

                if (!string.IsNullOrEmpty(costingMethod))
                {
                    int x = int.Parse(costingMethod.ToString());
                    itemEntity.CostingMethod = x;
                }

                if (!string.IsNullOrEmpty(dutyRate))
                {
                    decimal x = decimal.Parse(dutyRate.ToString());
                    itemEntity.DutyRate = x;
                }

                if (!string.IsNullOrEmpty(unitCost) && !string.IsNullOrEmpty(price))
                {
                    if (decimal.Parse(unitCost.ToString()) > decimal.Parse(price.ToString()))
                    {
                        throw new Exception("Price must be greater or equal to cost.");
                    }
                }

                itemEntity.ItemGroup = itemGroup;
                itemEntity.LeadTime = leadTime;
                //itemEntity.TaxType = taxType;
                //itemEntity.PurchaseTaxType = purchaseTaxType;

                cmd.SaveData(itemEntity);
                Utils.Log($"Edited {itemCode} successfully");

                return $"{DoctypeName} edited: {itemCode}";
            }
            return $"{DoctypeName} edit error: Login failed";

        }

        private string Delete(string itemCode)
        {
            if (Auth.Login(userSession))
            {
                AutoCount.Stock.Item.ItemDataAccess cmd = 
                    AutoCount.Stock.Item.ItemDataAccess.Create(userSession, userSession.DBSetting);
                cmd.Delete(itemCode);
                Utils.Log($"Deleted {itemCode} successfully");

                return $"{DoctypeName} deleted: {itemCode}";
            }
            return $"{DoctypeName} delete error: Login failed";
        }




    }
}

