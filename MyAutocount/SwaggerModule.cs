using System;
using Nancy;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;

namespace GCR_autocount_api
{
    public class SwaggerModule : NancyModule
    {
        private static byte[] swaggerCssBytes = null;
        private static byte[] swaggerBundleBytes = null;
        private static byte[] swaggerPresetBytes = null;

        public SwaggerModule()
        {
            Get("/swagger", _ => { EnsureSwaggerFiles(); return GetSwaggerUI(); });
            Get("/swagger/spec", _ => { EnsureSwaggerFiles(); return GetSwaggerSpec(); });
            Get("/swagger-ui.css", _ => GetSwaggerFile("css"));
            Get("/swagger-ui-bundle.js", _ => GetSwaggerFile("bundle"));
            Get("/swagger-ui-standalone-preset.js", _ => GetSwaggerFile("preset"));
        }

        private static object downloadLock = new object();
        private static bool preloadStarted = false;
        private static DateTime lastPreloadAttempt = DateTime.MinValue;

        private class TimeoutWebClient : System.Net.WebClient
        {
            public int TimeoutMs = 15000;
            protected override System.Net.WebRequest GetWebRequest(System.Uri uri)
            {
                var req = base.GetWebRequest(uri);
                try { req.Timeout = TimeoutMs; } catch { }
                return req;
            }
        }

        public static void PreloadSwaggerFiles()
        {
            // Never block service/console startup on internet access: the old
            // synchronous download hung OnStart past the SCM timeout on boxes
            // with slow or no internet, so the service failed to start.
            lock (downloadLock)
            {
                if (preloadStarted || swaggerCssBytes != null) return;
                preloadStarted = true;
                lastPreloadAttempt = DateTime.Now;
            }
            System.Threading.Tasks.Task.Run(() => DownloadSwaggerFiles());
        }

        private static void DownloadSwaggerFiles()
        {
            try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; } catch { }
            try
            {
                using (var wc = new TimeoutWebClient())
                {
                    byte[] css = wc.DownloadData("https://unpkg.com/swagger-ui-dist@4.10.3/swagger-ui.css");
                    byte[] bundle = wc.DownloadData("https://unpkg.com/swagger-ui-dist@4.10.3/swagger-ui-bundle.js");
                    byte[] preset = wc.DownloadData("https://unpkg.com/swagger-ui-dist@4.10.3/swagger-ui-standalone-preset.js");
                    lock (downloadLock)
                    {
                        swaggerCssBytes = css;
                        swaggerBundleBytes = bundle;
                        swaggerPresetBytes = preset;
                    }
                }
                Utils.Log("Swagger UI files downloaded successfully");
            }
            catch (System.Exception ex)
            {
                lock (downloadLock) { preloadStarted = false; }
                Utils.Log("Swagger UI download failed (API unaffected; /swagger/spec still works, retrying on next /swagger visit): " + ex.Message);
            }
        }

        private static void EnsureSwaggerFiles()
        {
            // Lazy retry: if a previous attempt failed (e.g. no internet at
            // startup), kick off one fresh attempt per minute at most.
            bool retry = false;
            lock (downloadLock)
            {
                if (swaggerCssBytes == null && !preloadStarted
                    && (DateTime.Now - lastPreloadAttempt).TotalMinutes >= 1)
                {
                    preloadStarted = true;
                    lastPreloadAttempt = DateTime.Now;
                    retry = true;
                }
            }
            if (retry) System.Threading.Tasks.Task.Run(() => DownloadSwaggerFiles());
        }

        private Response GetSwaggerFile(string type)
        {
            byte[] data = null;
            string contentType = "";
            
            switch (type)
            {
                case "css":
                    data = swaggerCssBytes;
                    contentType = "text/css";
                    break;
                case "bundle":
                    data = swaggerBundleBytes;
                    contentType = "application/javascript";
                    break;
                case "preset":
                    data = swaggerPresetBytes;
                    contentType = "application/javascript";
                    break;
            }
            
            if (data == null)
                return Response.AsText("Not loaded", "text/plain");
            
            var response = (Response)"";
            response.ContentType = contentType;
            response.StatusCode = HttpStatusCode.OK;
            response.Headers["Content-Length"] = data.Length.ToString();
            response.Contents = stream =>
            {
                stream.Write(data, 0, data.Length);
            };
            return response;
        }

        private Response GetSwaggerUI()
        {
            var html = @"<!DOCTYPE html>
<html>
<head>
    <title>GCR AutoCount Sync - Swagger UI</title>
    <link rel=""stylesheet"" type=""text/css"" href=""/swagger-ui.css"">
    <style>
        body { margin: 0; padding: 0; }
        .swagger-ui .topbar { display: none; }
        .info { margin: 30px 0 !important; }
    </style>
</head>
<body>
    <div id=""swagger-ui""></div>
    <script src=""/swagger-ui-bundle.js""></script>
    <script src=""/swagger-ui-standalone-preset.js""></script>
    <script>
        window.onload = function() {
            window.ui = SwaggerUIBundle({
                url: window.location.origin + '/swagger/spec',
                dom_id: '#swagger-ui',
                deepLinking: true,
                presets: [
                    SwaggerUIBundle.presets.apis,
                    SwaggerUIStandalonePreset
                ],
                layout: 'StandaloneLayout'
            });
        };
    </script>
</body>
</html>";
            var response = Response.AsText(html, "text/html");
            return response;
        }

        private Response GetSwaggerSpec()
        {
            var swaggerDoc = new
            {
                openapi = "3.0.1",
                info = new
                {
                    title = "GCR AutoCount Sync API",
                    version = Utils.AppVersion,
                    description = "REST API for AutoCount ERP\n\n**How to use:**\n1. POST /login with username/password to get JWT token\n2. Click 'Authorize' button at top right\n3. Enter token as: Bearer <your-token>\n4. Now you can test all endpoints"
                },
                servers = new[] { new { url = "/" } },
                components = new
                {
                    securitySchemes = new Dictionary<string, object>
                    {
                        ["bearerAuth"] = new Dictionary<string, object>
                        {
                            ["type"] = "http",
                            ["scheme"] = "bearer",
                            ["bearerFormat"] = "JWT",
                            ["description"] = "Enter JWT token from /login endpoint. Format: Bearer <token>"
                        }
                    }
                },
                security = new[] { new Dictionary<string, string[]> { ["bearerAuth"] = new string[] { } } },
                paths = GetPaths()
            };
            return Response.AsJson(swaggerDoc);
        }

        private object GetPaths()
        {
            var paths = new Dictionary<string, object>
            {
                #region Authentication
                ["/login"] = GetLoginPathItem(),
                ["/companies"] = GetCompaniesPathItem(),
                #endregion

                #region Master Data
                ["/SalesAgent/getAll"] = GetPathItem("GET", "Get all Sales Agents", "Master Data", "Retrieve all sales agent records"),
                ["/SalesAgent/count"] = GetPathItem("GET", "Count Sales Agents", "Master Data", "Get total number of sales agent records. Supports optional $filter for filtered counts"),
                ["/SalesAgent/getSingle/{agentCode}"] = GetPathItem("GET", "Get Single Sales Agent", "Master Data", "Retrieve a single sales agent"),
                ["/SalesAgent/add"] = GetPathItem("POST", "Add Sales Agent", "Master Data", "Create a new sales agent", true, new {
                    agentCode = "SA001",
                    agentName = "John Doe"
                }),
                ["/SalesAgent/edit"] = GetPathItem("PUT", "Edit Sales Agent", "Master Data", "Update an existing sales agent", true, new {
                    agentCode = "SA001",
                    agentName = "John Doe Updated"
                }),
                ["/SalesAgent/delete/{agentCode}"] = GetPathItem("DELETE", "Delete Sales Agent", "Master Data", "Delete a sales agent"),

                ["/Debtor/getAll"] = GetPathItem("GET", "Get all Debtors", "Master Data", "Retrieve all debtor records. Includes IsActive field ('T' = active, 'F' = inactive)"),                ["/Debtor/count"] = GetPathItem("GET", "Count Debtors", "Master Data", "Get total number of debtor records. Supports optional $filter for filtered counts (IsActive field available for filtering)"),
                ["/Debtor/getSingle/{debtorCode}"] = GetPathItem("GET", "Get Single Debtor", "Master Data", "Retrieve a single debtor. Includes IsActive field ('T' = active, 'F' = inactive)"),
                ["/Debtor/add"] = GetPathItem("POST", "Add Debtor", "Master Data", "Create a new debtor. An existing debtorCode is refused (nothing saved) - add never overwrites.\n\n**Note**: debtorCode must follow existing format (e.g., 2200-T001, max 20 chars). Optional `controlAccount`: the A/R control account the debtor sits under - must exist in GLMast with AccType CA and SpecialAccType SDC (or be a root CA account); omitted = \"2200-0000\". Optional `registerNo` (business reg no.) and `postCode` (billing postcode). Read back via DebtorParentAccNo / DebtorRegisterNo / DebtorPostCode.", true, new {
                    debtorCode = "2200-T099",
                    controlAccount = "2200-T001",
                    registerNo = "201801044869",
                    postCode = "50000",
                    companyName = "Customer ABC Sdn Bhd",
                    billingAddress1 = "123 Jalan Ampang",
                    billingAddress2 = "Kuala Lumpur",
                    billingAddress3 = "Selangor",
                    billingAddress4 = "50000",
                    deliveryAddress1 = "456 Jalan Tun Razak",
                    deliveryAddress2 = "Kuala Lumpur",
                    deliveryAddress3 = "Selangor",
                    deliveryAddress4 = "55000",
                    phone = "03-12345678",
                    mobile = "012-3456789",
                    fax = "03-12345679",
                    emailAddress = "info@customerabc.com",
                    attention = "Mr. Tan",
                    businessNature = "Trading",
                    creditTerm = "C.O.D",
                    statementType = "O",
                    agingOn = "I",
                    creditLimit = 50000,
                    overdueLimit = 5000
                }),
                ["/Debtor/edit"] = GetPathItem("PUT", "Edit Debtor", "Master Data", "Update an existing debtor. Optional controlAccount/registerNo/postCode accepted; control account is preserved when omitted.", true, new {
                    debtorCode = "2200-T001",
                    companyName = "Customer ABC Updated Sdn Bhd",
                    billingAddress1 = "123 Jalan Ampang",
                    billingAddress2 = "Kuala Lumpur",
                    creditTerm = "C.O.D",
                    creditLimit = 75000
                }),
                ["/Debtor/delete/{debtorCode}"] = GetPathItem("DELETE", "Delete Debtor", "Master Data", "Delete a debtor"),
                ["/Debtor/ageing"] = GetPathItemWithQueryParams("GET", "Get Debtor Ageing", "Master Data", "Debtor ageing by outstanding sales invoices, grouped in buckets (Current 0-30 days, 31-60, 61-90, 91-120, over 120) aged by invoice date. Returns one row per debtor with open invoices.\n\n**Query Parameters:**\n- debtorCode: single debtor (optional, omit for all)\n- asOfDate: age as of this date in dd-MM-yyyy (optional, default today)", "debtorCode,asOfDate"),

                ["/Creditor/getAll"] = GetPathItem("GET", "Get all Creditors", "Master Data", "Retrieve all creditor records. Includes IsActive field ('T' = active, 'F' = inactive)"),
                ["/Creditor/count"] = GetPathItem("GET", "Count Creditors", "Master Data", "Get total number of creditor records. Supports optional $filter for filtered counts (IsActive field available for filtering)"),
                ["/Creditor/getSingle/{creditorCode}"] = GetPathItem("GET", "Get Single Creditor", "Master Data", "Retrieve a single creditor. Includes IsActive field ('T' = active, 'F' = inactive)"),
                ["/Creditor/add"] = GetPathItem("POST", "Add Creditor", "Master Data", "Create a new creditor\n\n**Note**: creditorCode must follow existing format (e.g., 3100-S001). Parent GL account 3100-0000 must exist.", true, new {
                    creditorCode = "3100-S001",
                    companyName = "Supplier XYZ Sdn Bhd",
                    billingAddress1 = "789 Jalan Bukit Bintang",
                    billingAddress2 = "Kuala Lumpur",
                    billingAddress3 = "Wilayah",
                    billingAddress4 = "55100",
                    phone = "03-9876543",
                    mobile = "019-8765432",
                    fax = "03-9876544",
                    emailAddress = "sales@supplierxyz.com",
                    attention = "Ms. Lim",
                    businessNature = "Manufacturing",
                    creditTerm = "C.O.D",
                    statementType = "O",
                    agingOn = "I",
                    creditLimit = 100000,
                    overdueLimit = 10000
                }),
                ["/Creditor/edit"] = GetPathItem("PUT", "Edit Creditor", "Master Data", "Update an existing creditor", true, new {
                    creditorCode = "3100-S001",
                    companyName = "Supplier XYZ Updated Sdn Bhd",
                    creditTerm = "C.O.D",
                    creditLimit = 150000
                }),
                ["/Creditor/delete/{creditorCode}"] = GetPathItem("DELETE", "Delete Creditor", "Master Data", "Delete a creditor"),

                ["/Receipt/getAll"] = GetPathItem("GET", "Get all Receipts", "ARAP", "Retrieve all customer receipts (Official Receipts) with knock-off support"),
                ["/Receipt/count"] = GetPathItem("GET", "Count Receipts", "ARAP", "Get total number of receipt records. Supports optional $filter for filtered counts"),
                ["/Receipt/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Receipt", "ARAP", "Retrieve a single receipt. If DocNo contains `/` (auto-generated OR numbers like `P/OR-26-11-001`), use `GET /Receipt/getSingle?docNo=...` instead"),
                ["/Receipt/getDetail/{docNo}"] = GetPathItem("GET", "Get Receipt Details", "ARAP", "Retrieve receipt payment-method lines. For `/`-numbered docs use `GET /Receipt/getDetail?docNo=...`"),
                ["/Receipt/getKnockOff/{docNo}"] = GetPathItem("GET", "Get Receipt Knock-Off", "ARAP", "List invoices/documents this receipt was knocked off against, with amounts. For `/`-numbered docs use `GET /Receipt/getKnockOff?docNo=...`"),
                ["/Receipt/add"] = GetPathItem("POST", "Add Receipt with Knock-Off", "ARAP", "Post a customer receipt and knock off invoices/debit notes. Returns JSON {success, docNo, message}.\n\n**knockOff**: array of `{docType: IV|DN, docNo, amount, date?}`. Omit to post an unapplied receipt. DocType accepts IV/RI (invoice) or DN/RD (debit note).\n\n**Project/department**: `projNo` (or `project`) + `deptNo` (or `department`) set the receipt header; use valid master codes. Knock-off GL lines inherit the header project automatically.\n\n**docNo is optional**: omit to auto-generate. NOTE: auto-generated OR numbers contain `/` which breaks URL routes — supply your own slash-free `docNo`, or use the `?docNo=` variants for reads/deletes.", true, new {
                    docNo = "OR-00001",
                    debtorCode = "300-A001",
                    date = "15-01-2024",
                    description = "Payment received",
                    note = "Received via bank transfer",
                    projNo = "HQ",
                    deptNo = "",
                    payments = new[] {
                        new { paymentMethod = "BANK", chequeNo = "", paymentAmount = 100.00, bankCharge = 0.00 }
                    },
                    knockOff = new[] {
                        new { docType = "IV", docNo = "IV-00001", amount = 100.00 }
                    }
                }),
                ["/Receipt/edit"] = GetPathItem("PUT", "Edit Receipt", "ARAP", "Update a receipt (header + lines + knock-off replaced for supplied sections). Returns JSON.", true, new {
                    docNo = "OR-00001",
                    description = "Payment received updated",
                    note = "Updated note",
                    projNo = "HQ",
                    payments = new[] {
                        new { paymentMethod = "BANK", paymentAmount = 120.00 }
                    },
                    knockOff = new[] {
                        new { docType = "IV", docNo = "IV-00001", amount = 120.00 }
                    }
                }),
                ["/Receipt/delete/{docNo}"] = GetPathItem("DELETE", "Delete Receipt", "ARAP", "Delete a receipt (knock-off released). Returns JSON. For `/`-numbered docs use `DELETE /Receipt/delete?docNo=...`"),
                ["/Payment/getAll"] = GetPathItem("GET", "Get all Payments", "ARAP", "Retrieve all supplier payment vouchers with knock-off support"),
                ["/Payment/count"] = GetPathItem("GET", "Count Payments", "ARAP", "Get total number of payment records. Supports optional $filter for filtered counts"),
                ["/Payment/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Payment", "ARAP", "Retrieve a single payment voucher. If DocNo contains `/`, use `GET /Payment/getSingle?docNo=...` instead"),
                ["/Payment/getDetail/{docNo}"] = GetPathItem("GET", "Get Payment Details", "ARAP", "Retrieve payment voucher payment-method lines. For `/`-numbered docs use `GET /Payment/getDetail?docNo=...`"),
                ["/Payment/getKnockOff/{docNo}"] = GetPathItem("GET", "Get Payment Knock-Off", "ARAP", "List supplier bills this payment was knocked off against, with amounts. For `/`-numbered docs use `GET /Payment/getKnockOff?docNo=...`"),
                ["/Payment/add"] = GetPathItem("POST", "Add Payment with Knock-Off", "ARAP", "Post a supplier payment and knock off bills/debit notes. Returns JSON {success, docNo, message}.\n\n**knockOff**: array of `{docType: PI|DN, docNo, amount, date?}`. Omit for unapplied payment. DocType accepts PI/PB (bill) or DN/PD (debit note).\n\n**Project/department**: `projNo` (or `project`) + `deptNo` (or `department`) set the voucher header; knock-off GL lines inherit the header project automatically.\n\n**docNo is optional**: omit to auto-generate (supply slash-free `docNo` if auto-numbers contain `/`).", true, new {
                    docNo = "PV-00001",
                    creditorCode = "400-S001",
                    date = "15-01-2024",
                    description = "Payment to supplier",
                    note = "Paid via bank transfer",
                    projNo = "HQ",
                    deptNo = "",
                    payments = new[] {
                        new { paymentMethod = "BANK", chequeNo = "", paymentAmount = 200.00, bankCharge = 0.00 }
                    },
                    knockOff = new[] {
                        new { docType = "PI", docNo = "PI-00001", amount = 200.00 }
                    }
                }),
                ["/Payment/edit"] = GetPathItem("PUT", "Edit Payment", "ARAP", "Update a payment voucher (header + lines + knock-off replaced for supplied sections). Returns JSON.", true, new {
                    docNo = "PV-00001",
                    description = "Payment to supplier updated",
                    note = "Updated note",
                    projNo = "HQ",
                    payments = new[] {
                        new { paymentMethod = "BANK", paymentAmount = 250.00 }
                    },
                    knockOff = new[] {
                        new { docType = "PI", docNo = "PI-00001", amount = 250.00 }
                    }
                }),
                ["/Payment/delete/{docNo}"] = GetPathItem("DELETE", "Delete Payment", "ARAP", "Delete a payment voucher (knock-off released). Returns JSON. For `/`-numbered docs use `DELETE /Payment/delete?docNo=...`"),
                ["/PurchaseInvoice/getAll"] = GetPathItem("GET", "Get all Purchase Invoices", "ARAP", "Retrieve all supplier bills (purchase invoices)"),
                ["/PurchaseInvoice/count"] = GetPathItem("GET", "Count Purchase Invoices", "ARAP", "Get total number of purchase invoice records. Supports optional $filter for filtered counts"),
                ["/PurchaseInvoice/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Purchase Invoice", "ARAP", "Retrieve a single supplier bill"),
                ["/PurchaseInvoice/getDetail/{docNo}"] = GetPathItem("GET", "Get Purchase Invoice Details", "ARAP", "Retrieve supplier bill with details"),
                ["/PurchaseInvoice/add"] = GetPathItem("POST", "Add Purchase Invoice", "ARAP", "Create a new supplier bill (purchase invoice). Returns JSON {success, docNo, message}.\n\n**docNo is optional**: Omit or pass null/empty to let AutoCount auto-generate the running number.", true, new {
                    docNo = "",
                    creditorCode = "3100-A001",
                    date = "15-01-2024",
                    shipInfo = "Ship to Warehouse",
                    detailList = new[] {
                        new { itemCode = "RM00001", uom = "UNIT", quantity = 100, unitPrice = 10.50, discount = "0" }
                    }
                }),
                ["/PurchaseInvoice/edit"] = GetPathItem("PUT", "Edit Purchase Invoice", "ARAP", "Update an existing supplier bill. Returns JSON.", true, new {
                    docNo = "PI-00001",
                    creditorCode = "400-S001",
                    date = "15-01-2024",
                    detailList = new[] {
                        new { itemCode = "RM00001", uom = "UNIT", quantity = 150, unitPrice = 10.50, discount = "0" }
                    }
                }),
                ["/PurchaseInvoice/delete/{docNo}"] = GetPathItem("DELETE", "Delete Purchase Invoice", "ARAP", "Delete a supplier bill. Returns JSON."),

                ["/StockGroup/getAll"] = GetPathItem("GET", "Get all Stock Groups", "Master Data", "Retrieve all stock group records"),
                ["/StockGroup/count"] = GetPathItem("GET", "Count Stock Groups", "Master Data", "Get total number of stock group records. Supports optional $filter for filtered counts"),
                ["/StockGroup/getSingle/{itemGroup}"] = GetPathItem("GET", "Get Single Stock Group", "Master Data", "Retrieve a single stock group"),
                ["/StockGroup/getCodes"] = GetPathItem("GET", "Get GL Codes", "Master Data", "Get general account codes for stock group"),
                ["/StockGroup/add"] = GetPathItem("POST", "Add Stock Group", "Master Data", "Create a new stock group\n\n**Note**: Use JSON Content-Type for nested stockCodes object. Form data supported for simple fields.", true, new {
                    itemGroup = "FG",
                    description = "Finished Goods",
                    stockCodes = new {
                        SalesCode = "5100-0001",
                        CashSalesCode = "5100-0001",
                        SalesReturnCode = "5200-0001",
                        SalesDiscountCode = "5300-0001",
                        PurchaseCode = "6100-0001",
                        CashPurchaseCode = "6100-0001",
                        PurchaseReturnCode = "6200-0001",
                        PurchaseDiscountCode = "6300-0001",
                        BalanceStockCode = "1500-0001"
                    }
                }),
                ["/StockGroup/edit"] = GetPathItem("PUT", "Edit Stock Group", "Master Data", "Update an existing stock group", true, new {
                    itemGroup = "FG",
                    description = "Finished Goods Updated",
                    stockCodes = new {
                        SalesCode = "5100-0001",
                        CashSalesCode = "5100-0001",
                        SalesReturnCode = "5200-0001",
                        SalesDiscountCode = "5300-0001",
                        PurchaseCode = "6100-0001",
                        CashPurchaseCode = "6100-0001",
                        PurchaseReturnCode = "6200-0001",
                        PurchaseDiscountCode = "6300-0001",
                        BalanceStockCode = "1500-0001"
                    }
                }),
                ["/StockGroup/delete/{itemGroup}"] = GetPathItem("DELETE", "Delete Stock Group", "Master Data", "Delete a stock group"),

                ["/StockItem/getAll"] = GetPathItem("GET", "Get all Stock Items", "Master Data", "Retrieve all stock item records.\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression (e.g., ItemGroup eq '01')\n- $orderby: Sort field (e.g., ItemCode desc)\n- $expand: Expand related entities (e.g., uoms) - includes UOMs array with UOM, Rate, Cost, Price for each item"),
                ["/StockItem/count"] = GetPathItem("GET", "Count Stock Items", "Master Data", "Get total number of stock item records. Supports optional $filter for filtered counts (e.g., $filter=ItemGroup eq '01')"),
                ["/StockItem/getSingle/{itemCode}"] = GetPathItem("GET", "Get Single Stock Item", "Master Data", "Retrieve a single stock item.\n\n**OData Parameters:**\n- $expand: Expand related entities (e.g., uoms) - includes UOMs array with UOM, Rate, Cost, Price"),
                ["/StockItem/add"] = GetPathItem("POST", "Add Stock Item", "Master Data", "Create a new stock item. An existing itemCode is refused (HTTP 409, nothing saved) - add never overwrites. Optional service-item fields: `stockControl` \"F\"/false = service item (no stock kept), `taxCode` (\"\" = none), `classification` (e-Invoice, e.g. \"022\"). Omitted = AutoCount defaults.", true, new {
                    itemCode = "FG-001",
                    description = "Finished Good Item 1",
                    uom = "UNIT",
                    unitCost = "10.00",
                    price = "20.00",
                    costingMethod = "0",
                    itemGroup = "01",
                    leadTime = "0",
                    dutyRate = "0",
                    stockControl = "F",
                    taxCode = "SV-8",
                    classification = "022"
                }),
                ["/StockItem/edit"] = GetPathItem("PUT", "Edit Stock Item", "Master Data", "Update an existing stock item. Note: stockControl/taxCode/classification are add-only and are ignored here (existing values preserved).", true, new {
                    itemCode = "FG-001",
                    description = "Finished Good Item 1 Updated",
                    uom = "UNIT",
                    unitCost = "12.00",
                    price = "25.00",
                    costingMethod = "0",
                    itemGroup = "01",
                    leadTime = "0",
                    dutyRate = "0"
                }),
                ["/StockItem/delete/{itemCode}"] = GetPathItem("DELETE", "Delete Stock Item", "Master Data", "Delete a stock item"),

                ["/StockBalance/getAll"] = GetPathItem("GET", "Get all Stock Balances", "Master Data", "Retrieve all stock balance records from ItemLocation table. Returns items with non-zero balance.\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression (e.g., BalQty gt 100)\n- $orderby: Sort field (e.g., ItemCode desc)"),
                ["/StockBalance/count"] = GetPathItem("GET", "Count Stock Balances", "Master Data", "Get total number of stock balance records. Supports optional $filter for filtered counts"),
                ["/StockBalance/getByItem/{itemCode}"] = GetPathItem("GET", "Get Stock Balance by Item", "Master Data", "Retrieve stock balance for a specific item code.\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression\n- $orderby: Sort field"),
                ["/StockBalance/getOnDate"] = GetPathItemWithQueryParams("GET", "Get Stock Balance on Date", "Master Data", "Retrieve stock balance as of a specific date using StockBalanceHelper.\n\n**Query Parameters:**\n- onDate: Date in yyyy-MM-dd format (default: today)\n- locationFrom: Location code range from\n- locationTo: Location code range to\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression\n- $orderby: Sort field", "onDate,locationFrom,locationTo"),
                ["/StockBalance/getByLocation"] = GetPathItemWithQueryParams("GET", "Get Stock Balance by Location", "Master Data", "Retrieve stock balance filtered by location range.\n\n**Query Parameters:**\n- locationFrom: Location code range from\n- locationTo: Location code range to\n- onDate: Date in yyyy-MM-dd format (default: today)\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression\n- $orderby: Sort field", "locationFrom,locationTo,onDate"),
                ["/StockBalance/getSerialNumbers/{itemCode}"] = GetPathItem("GET", "Get Serial Numbers by Item", "Master Data", "Retrieve serial numbers for a specific item.\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression\n- $orderby: Sort field"),

                ["/StockLocation/getAll"] = GetPathItem("GET", "Get all Stock Locations", "Master Data", "Retrieve all stock location records.\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression\n- $orderby: Sort field"),
                ["/StockLocation/count"] = GetPathItem("GET", "Count Stock Locations", "Master Data", "Get total number of stock location records. Supports optional $filter for filtered counts"),
                ["/StockLocation/getSingle/{locationCode}"] = GetPathItem("GET", "Get Single Stock Location", "Master Data", "Retrieve a single stock location"),
                ["/StockLocation/add"] = GetPathItem("POST", "Add Stock Location", "Master Data", "Create a new stock location", true, new {
                    locationCode = "WH-01",
                    description = "Warehouse 1",
                    description2 = "",
                    address1 = "123 Industrial Road",
                    address2 = "Kawasan Perindustrian",
                    address3 = "Penang",
                    address4 = "12000",
                    phone = "04-1234567",
                    fax = "04-1234568",
                    email = "warehouse@example.com",
                    contact = "Mr. Tan"
                }),
                ["/StockLocation/edit"] = GetPathItem("PUT", "Edit Stock Location", "Master Data", "Update an existing stock location", true, new {
                    locationCode = "WH-01",
                    description = "Warehouse 1 Updated",
                    phone = "04-7654321"
                }),
                ["/StockLocation/delete/{locationCode}"] = GetPathItem("DELETE", "Delete Stock Location", "Master Data", "Delete a stock location"),

                ["/PaymentMethod/getAll"] = GetPathItem("GET", "Get all Payment Methods", "Master Data", "Retrieve all payment method records (CASH, BANK, etc.)"),
                ["/PaymentMethod/count"] = GetPathItem("GET", "Count Payment Methods", "Master Data", "Get total number of payment method records. Supports optional $filter for filtered counts"),
                ["/PaymentMethod/getSingle/{code}"] = GetPathItem("GET", "Get Single Payment Method", "Master Data", "Retrieve a single payment method"),
                ["/Project/getAll"] = GetPathItem("GET", "Get all Projects", "Master Data", "Retrieve all project records (branches are set up as projects)"),
                ["/Project/count"] = GetPathItem("GET", "Count Projects", "Master Data", "Get total number of project records. Supports optional $filter for filtered counts"),
                ["/Project/getSingle/{code}"] = GetPathItem("GET", "Get Single Project", "Master Data", "Retrieve a single project"),
                ["/Department/getAll"] = GetPathItem("GET", "Get all Departments", "Master Data", "Retrieve all department records"),
                ["/Department/count"] = GetPathItem("GET", "Count Departments", "Master Data", "Get total number of department records. Supports optional $filter for filtered counts"),
                ["/Department/getSingle/{code}"] = GetPathItem("GET", "Get Single Department", "Master Data", "Retrieve a single department"),
                ["/Account/getAll"] = GetPathItem("GET", "Get Chart of Accounts", "Master Data", "Retrieve GL chart of accounts with AccType (CA/FA/CL/LL/CP/RE/SL/SA/OI/CO/EP/AP/TX).\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression (e.g., AccType eq 'EP')\n- $orderby: Sort field"),
                ["/Account/count"] = GetPathItem("GET", "Count GL Accounts", "Master Data", "Get total number of GL accounts. Supports optional $filter for filtered counts (e.g., AccType eq 'EP' for expenses)"),
                ["/Account/getSingle/{accNo}"] = GetPathItem("GET", "Get Single GL Account", "Master Data", "Retrieve a single GL account"),
                ["/Account/add"] = GetPathItem("POST", "Add GL Account", "Master Data", "Create a new ordinary GL account. An existing accNo (account, debtor or creditor) is refused with 409 - add never overwrites; other refusals answer 400 with {success:false, message}. Nothing is saved unless every check passes.\n\n`accNo` (max 12) and `description` are required. Optional `parentAccNo`: an existing account the new one sits under - the new account takes its AccType. Without a parent, `accType` is required (e.g. EP, CA). Optional `desc2`. Special accounts (bank, cash, control) are not created here. Answer: {success, accNo, message}.", true, new {
                    accNo = "9000-A099",
                    description = "Sample Expense 99",
                    parentAccNo = "9000-0000",
                    desc2 = ""
                }),
                #endregion

                #region Sales
                ["/SalesInvoice/getAll"] = GetPathItem("GET", "Get all Sales Invoices", "Sales", "Retrieve all sales invoice records.\n\n**Extra Field:** `SourceDocNos` - comma-separated delivery order number(s) this invoice was transferred from (empty if created directly).\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression (e.g., DocNo eq 'IV-0001', SourceDocNos like '%DO-0001%')\n- $orderby: Sort field (e.g., DocNo desc)\n- $select: Field selection\n- $skip: Records to skip"),
                ["/SalesInvoice/count"] = GetPathItem("GET", "Count Sales Invoices", "Sales", "Get total number of sales invoice records. Supports optional $filter for filtered counts (e.g., SourceDocNos like '%DO-0001%' to count invoices linked to a delivery order)"),
                ["/SalesInvoice/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Sales Invoice", "Sales", "Retrieve a single sales invoice.\n\n**Extra Field:** `SourceDocNos` - comma-separated delivery order number(s) this invoice was transferred from (empty if created directly)"),
                ["/SalesInvoice/getDetail/{docNo}"] = GetPathItem("GET", "Get Sales Invoice Details", "Sales", "Retrieve invoice with details"),
                ["/SalesInvoice/add"] = GetPathItem("POST", "Add Sales Invoice", "Sales", "Create a new sales invoice. Answers JSON {success, docNo, message}. docNo optional (AutoCount numbers it). Optional: docNoFormatName, refNo, note, displayTerm. Per line: project/projNo, department/deptNo; taxCode null or empty = no tax, left out = the item's tax code.", true, new {
                    debtorCode = "300-A001",
                    date = "15-01-2024",
                    displayTerm = "30 DAYS",
                    description = "Professional fees",
                    refNo = "PO-123",
                    detailList = new[] {
                        new {
                            itemCode = "SERVICE",
                            description = "Accounting fee for December",
                            quantity = 1,
                            unitPrice = 1200.00,
                            taxCode = "SV-8",
                            project = "HQ"
                        }
                    }
                }),
                ["/SalesInvoice/delete/{docNo}"] = GetPathItem("DELETE", "Delete Sales Invoice", "Sales", "Delete a sales invoice"),

                ["/DeliveryOrder/getAll"] = GetPathItem("GET", "Get all Delivery Orders", "Sales", "Retrieve all delivery order records"),
                ["/DeliveryOrder/count"] = GetPathItem("GET", "Count Delivery Orders", "Sales", "Get total number of delivery order records. Supports optional $filter for filtered counts"),
                ["/DeliveryOrder/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Delivery Order", "Sales", "Retrieve a single delivery order"),
                ["/DeliveryOrder/getDetail/{docNo}"] = GetPathItem("GET", "Get Delivery Order Details", "Sales", "Retrieve delivery order with details"),
                ["/DeliveryOrder/add"] = GetPathItem("POST", "Add Delivery Order", "Sales", "Create a new delivery order\n\n**docNo is optional**: Omit or pass null/empty to let AutoCount auto-generate the running number.", true, new {
                    docNo = "",
                    debtorCode = "2200-T001",
                    date = "15-01-2024",
                    shipInfo = "Deliver to customer address",
                    detailList = new[] {
                        new {
                            itemCode = "FG00001",
                            uom = "UNIT",
                            quantity = 10,
                            unitPrice = 25.00,
                            discount = ""
                        }
                    }
                }),
                ["/DeliveryOrder/edit"] = GetPathItem("PUT", "Edit Delivery Order", "Sales", "Update an existing delivery order", true, new {
                    docNo = "DO-00001",
                    debtorCode = "2200-T001",
                    date = "15-01-2024",
                    shipInfo = "Deliver to customer address",
                    detailList = new[] {
                        new {
                            itemCode = "FG00001",
                            uom = "UNIT",
                            quantity = 10,
                            unitPrice = 25.00,
                            discount = ""
                        }
                    }
                }),
                ["/DeliveryOrder/delete/{docNo}"] = GetPathItem("DELETE", "Delete Delivery Order", "Sales", "Delete a delivery order"),

                ["/DeliveryReturn/getAll"] = GetPathItem("GET", "Get all Delivery Returns", "Sales", "Retrieve all delivery return records"),
                ["/DeliveryReturn/count"] = GetPathItem("GET", "Count Delivery Returns", "Sales", "Get total number of delivery return records. Supports optional $filter for filtered counts"),
                ["/DeliveryReturn/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Delivery Return", "Sales", "Retrieve a single delivery return"),
                ["/DeliveryReturn/getDetail/{docNo}"] = GetPathItem("GET", "Get Delivery Return Details", "Sales", "Retrieve delivery return with details"),
                ["/DeliveryReturn/add"] = GetPathItem("POST", "Add Delivery Return", "Sales", "Create a new delivery return to reverse goods from a Delivery Order. This is the standard method to cancel/return items from a DO.\n\n**Stock Impact**: Stock is returned to inventory.\n\n**location is optional**: Omit to inherit the location from the source DO detail.", true, new {
                    docNo = "DR-00001",
                    debtorCode = "2200-T001",
                    date = "15-01-2024",
                    detailList = new[] {
                        new {
                            deliveryOrderNo = "DO-00001",
                            itemCode = "FG00001",
                            uom = "UNIT",
                            quantity = 10,
                            location = ""
                        }
                    }
                }),
                ["/DeliveryReturn/edit"] = GetPathItem("PUT", "Edit Delivery Return", "Sales", "Update an existing delivery return\n\n**location is optional**: Omit to inherit the location from the source DO detail.", true, new {
                    docNo = "DR-00001",
                    debtorCode = "2200-T001",
                    date = "15-01-2024",
                    detailList = new[] {
                        new {
                            deliveryOrderNo = "DO-00001",
                            itemCode = "FG00001",
                            uom = "UNIT",
                            quantity = 10,
                            location = ""
                        }
                    }
                }),
                ["/DeliveryReturn/delete/{docNo}"] = GetPathItem("DELETE", "Delete Delivery Return", "Sales", "Delete a delivery return"),

                ["/CashSale/getAll"] = GetPathItem("GET", "Get all Cash Sales", "Sales", "Retrieve all cash sale records"),
                ["/CashSale/count"] = GetPathItem("GET", "Count Cash Sales", "Sales", "Get total number of cash sale records. Supports optional $filter for filtered counts"),
                ["/CashSale/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Cash Sale", "Sales", "Retrieve a single cash sale"),
                ["/CashSale/getDetail/{docNo}"] = GetPathItem("GET", "Get Cash Sale Details", "Sales", "Retrieve a cash sale with details"),
                ["/CashSale/add"] = GetPathItem("POST", "Add Cash Sale", "Sales", "Create a new cash sale", true, new {
                    docNo = "CS-00001",
                    debtorCode = "300-C001",
                    date = "2024-01-15",
                    shipInfo = "Deliver to Front Desk",
                    paymentMode = 1,
                    cashPayment = 110.40,
                    detailList = new[] {
                        new {
                            itemCode = "FG00001",
                            quantity = 1,
                            unitPrice = 50.20,
                            uom = "UNIT",
                            discount = "0"
                        }
                    }
                }),
                ["/CashSale/edit"] = GetPathItem("PUT", "Edit Cash Sale", "Sales", "Update an existing cash sale", true, new {
                    docNo = "CS-00001",
                    debtorCode = "300-C001",
                    date = "2024-01-15",
                    shipInfo = "Deliver to Front Desk",
                    paymentMode = 1,
                    cashPayment = 110.40,
                    detailList = new[] {
                        new {
                            itemCode = "FG00001",
                            quantity = 1,
                            unitPrice = 50.20,
                            uom = "UNIT",
                            discount = "0"
                        }
                    }
                }),
                ["/CashSale/delete/{docNo}"] = GetPathItem("DELETE", "Delete Cash Sale", "Sales", "Delete a cash sale"),
                #endregion

                #region Purchase
                ["/PurchaseOrder/getAll"] = GetPathItem("GET", "Get all Purchase Orders", "Purchase", "Retrieve all purchase order records"),
                ["/PurchaseOrder/count"] = GetPathItem("GET", "Count Purchase Orders", "Purchase", "Get total number of purchase order records. Supports optional $filter for filtered counts"),
                ["/PurchaseOrder/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Purchase Order", "Purchase", "Retrieve a single purchase order"),
                ["/PurchaseOrder/add"] = GetPathItem("POST", "Add Purchase Order", "Purchase", "Create a new purchase order", true, new {
                    docNo = "PO-00001",
                    creditorCode = "400-S001",
                    date = "2024-01-15",
                    shipInfo = "Ship to Warehouse",
                    detailList = new[] {
                        new { itemCode = "RM00001", uom = "UNIT", quantity = 100, unitPrice = 10.50, discount = "5%" }
                    }
                }),
                ["/PurchaseOrder/edit"] = GetPathItem("PUT", "Edit Purchase Order", "Purchase", "Update an existing purchase order", true, new {
                    docNo = "PO-00001",
                    creditorCode = "400-S001",
                    date = "2024-01-15",
                    shipInfo = "Ship to Warehouse A",
                    detailList = new[] {
                        new { itemCode = "RM00001", uom = "UNIT", quantity = 150, unitPrice = 10.50, discount = "5%" }
                    }
                }),
                ["/PurchaseOrder/delete/{docNo}"] = GetPathItem("DELETE", "Delete Purchase Order", "Purchase", "Delete a purchase order"),

                ["/GoodsReceivedNote/getAll"] = GetPathItem("GET", "Get all Goods Received Notes", "Purchase", "Retrieve all GRN records"),
                ["/GoodsReceivedNote/count"] = GetPathItem("GET", "Count Goods Received Notes", "Purchase", "Get total number of GRN records. Supports optional $filter for filtered counts"),
                ["/GoodsReceivedNote/getSingle/{docNo}"] = GetPathItem("GET", "Get Single GRN", "Purchase", "Retrieve a single GRN"),
                ["/GoodsReceivedNote/add"] = GetPathItem("POST", "Add Goods Received Note", "Purchase", "Create a new GRN\n\n**docNo** is optional: Omit or pass null/empty to let AutoCount auto-generate the running number.\n\n**docNoFormatName** is optional: Pass a format name (e.g., \"GRN-PLAS\") from `/DocNoFormat/getAll` to use a specific DocNo format instead of the default. If both `docNo` and `docNoFormatName` are provided, `docNo` takes precedence.\n\n**location** is optional: Add location to each detail line. Omit to use default location.", true, new {
                    docNo = "",
                    docNoFormatName = "GRN-OTHER",
                    creditorCode = "400-S001",
                    date = "15-01-2024",
                    detailList = new[] {
                        new { itemCode = "RM00001", uom = "UNIT", quantity = 100, unitPrice = 10.50, location = "HQ" }
                    }
                }),
                ["/GoodsReceivedNote/edit"] = GetPathItem("PUT", "Edit Goods Received Note", "Purchase", "Update an existing GRN", true, new {
                    docNo = "GR3-26-01-001",
                    creditorCode = "400-S001",
                    date = "15-01-2024",
                    detailList = new[] {
                        new { itemCode = "RM00001", uom = "UNIT", quantity = 150, unitPrice = 10.50, location = "HQ" }
                    }
                }),
                ["/GoodsReceivedNote/delete/{docNo}"] = GetPathItem("DELETE", "Delete Goods Received Note", "Purchase", "Delete a GRN"),
                #endregion

                #region Stock Transactions
                ["/StockAdjustment/getAll"] = GetPathItem("GET", "Get all Stock Adjustments", "Stock Transactions", "Retrieve all stock adjustment records"),
                ["/StockAdjustment/count"] = GetPathItem("GET", "Count Stock Adjustments", "Stock Transactions", "Get total number of stock adjustment records. Supports optional $filter for filtered counts"),
                ["/StockAdjustment/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Stock Adjustment", "Stock Transactions", "Retrieve a single stock adjustment"),
                ["/StockAdjustment/add"] = GetPathItem("POST", "Add Stock Adjustment", "Stock Transactions", "Create a new stock adjustment", true, new {
                    docNo = "SA-00001",
                    docDate = "15-01-2024",
                    description = "Stock Adjustment entry",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 10, unitCost = 5.00, location = "DEFAULT" }
                    }
                }),
                ["/StockAdjustment/edit"] = GetPathItem("PUT", "Edit Stock Adjustment", "Stock Transactions", "Update an existing stock adjustment", true, new {
                    docNo = "SA-00001",
                    docDate = "15-01-2024",
                    description = "Stock Adjustment entry updated",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 15, unitCost = 5.00, location = "DEFAULT" }
                    }
                }),
                ["/StockAdjustment/delete/{docNo}"] = GetPathItem("DELETE", "Delete Stock Adjustment", "Stock Transactions", "Delete a stock adjustment"),

                ["/StockTransfer/getAll"] = GetPathItem("GET", "Get all Stock Transfers", "Stock Transactions", "Retrieve all stock transfer records"),
                ["/StockTransfer/count"] = GetPathItem("GET", "Count Stock Transfers", "Stock Transactions", "Get total number of stock transfer records. Supports optional $filter for filtered counts"),
                ["/StockTransfer/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Stock Transfer", "Stock Transactions", "Retrieve a single stock transfer"),
                ["/StockTransfer/getDetail/{docNo}"] = GetPathItem("GET", "Get Stock Transfer Details", "Stock Transactions", "Retrieve transfer with details"),
                ["/StockTransfer/add"] = GetPathItem("POST", "Add Stock Transfer", "Stock Transactions", "Create a new stock transfer", true, new {
                    docNo = "TR-00001",
                    docDate = "15-01-2024",
                    fromLocation = "HQ",
                    toLocation = "BRANCH1",
                    reason = "Restock",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 100 }
                    }
                }),
                ["/StockTransfer/edit"] = GetPathItem("PUT", "Edit Stock Transfer", "Stock Transactions", "Update an existing stock transfer", true, new {
                    docNo = "TR-00001",
                    docDate = "15-01-2024",
                    fromLocation = "HQ",
                    toLocation = "BRANCH1",
                    reason = "Restock Updated",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 150 }
                    }
                }),
                ["/StockTransfer/delete/{docNo}"] = GetPathItem("DELETE", "Delete Stock Transfer", "Stock Transactions", "Delete a stock transfer"),

                ["/StockAssembly/getAll"] = GetPathItem("GET", "Get all Stock Assemblies", "Stock Transactions", "Retrieve all stock assembly records"),
                ["/StockAssembly/count"] = GetPathItem("GET", "Count Stock Assemblies", "Stock Transactions", "Get total number of stock assembly records. Supports optional $filter for filtered counts"),
                ["/StockAssembly/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Stock Assembly", "Stock Transactions", "Retrieve a single stock assembly"),
                ["/StockAssembly/getDetail/{docNo}"] = GetPathItem("GET", "Get Stock Assembly Details", "Stock Transactions", "Retrieve assembly with details"),
                ["/StockAssembly/add"] = GetPathItem("POST", "Add Stock Assembly", "Stock Transactions", "Create a new stock assembly", true, new {
                    docNo = "AS-00001",
                    docDate = "2024-01-15",
                    description = "Assemble PC",
                    itemCode = "FG00002",
                    quantity = 1,
                    materialList = new[] {
                        new { itemCode = "RM00001", quantity = 2, uom = "UNIT", unitCost = 5.00 }
                    }
                }),
                ["/StockAssembly/edit"] = GetPathItem("PUT", "Edit Stock Assembly", "Stock Transactions", "Update an existing stock assembly", true, new {
                    docNo = "AS-00001",
                    docDate = "2024-01-15",
                    description = "Assemble PC Updated",
                    itemCode = "FG00002",
                    quantity = 2,
                    materialList = new[] {
                        new { itemCode = "RM00001", quantity = 4, uom = "UNIT", unitCost = 5.00 }
                    }
                }),
                ["/StockAssembly/delete/{docNo}"] = GetPathItem("DELETE", "Delete Stock Assembly", "Stock Transactions", "Delete a stock assembly"),

                ["/StockWriteOff/getAll"] = GetPathItem("GET", "Get all Stock Write Off", "Stock Transactions", "Retrieve all stock write off records"),
                ["/StockWriteOff/count"] = GetPathItem("GET", "Count Stock Write Off", "Stock Transactions", "Get total number of stock write off records. Supports optional $filter for filtered counts"),
                ["/StockWriteOff/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Stock Write Off", "Stock Transactions", "Retrieve a single stock write off"),
                ["/StockWriteOff/add"] = GetPathItem("POST", "Add Stock Write Off", "Stock Transactions", "Create a new stock write off", true, new {
                    docNo = "SW-00001",
                    docDate = "2024-01-15",
                    description = "Write off damaged goods",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 5 }
                    }
                }),
                ["/StockWriteOff/edit"] = GetPathItem("PUT", "Edit Stock Write Off", "Stock Transactions", "Update an existing stock write off", true, new {
                    docNo = "SW-00001",
                    docDate = "2024-01-15",
                    description = "Write off damaged goods updated",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 2 }
                    }
                }),
                ["/StockWriteOff/delete/{docNo}"] = GetPathItem("DELETE", "Delete Stock Write Off", "Stock Transactions", "Delete a stock write off"),

                ["/StockReceive/getAll"] = GetPathItem("GET", "Get all Stock Receive", "Stock Transactions", "Retrieve all stock receive records"),
                ["/StockReceive/count"] = GetPathItem("GET", "Count Stock Receive", "Stock Transactions", "Get total number of stock receive records. Supports optional $filter for filtered counts"),
                ["/StockReceive/add"] = GetPathItem("POST", "Add Stock Receive", "Stock Transactions", "Create a new stock receive", true, new {
                    docNo = "SR-00001",
                    docDate = "15-01-2024",
                    description = "Receive missing items",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 10, unitCost = 5.00 }
                    }
                }),

                ["/StockIssue/getAll"] = GetPathItem("GET", "Get all Stock Issue", "Stock Transactions", "Retrieve all stock issue records"),
                ["/StockIssue/count"] = GetPathItem("GET", "Count Stock Issue", "Stock Transactions", "Get total number of stock issue records. Supports optional $filter for filtered counts"),
                ["/StockIssue/add"] = GetPathItem("POST", "Add Stock Issue", "Stock Transactions", "Create a new stock issue", true, new {
                    docNo = "SI-00001",
                    docDate = "15-01-2024",
                    description = "Issue items for marketing",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 5 }
                    }
                }),

                ["/StockUpdateCost/getAll"] = GetPathItem("GET", "Get all Stock Update Cost", "Stock Transactions", "Retrieve all stock update cost records"),
                ["/StockUpdateCost/count"] = GetPathItem("GET", "Count Stock Update Cost", "Stock Transactions", "Get total number of stock update cost records. Supports optional $filter for filtered counts"),
                ["/StockUpdateCost/add"] = GetPathItem("POST", "Add Stock Update Cost", "Stock Transactions", "Create a new stock update cost", true, new {
                    docNo = "SU-00001",
                    docDate = "2024-01-15",
                    description = "Cost update",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", newCost = 6.50 }
                    }
                }),

                ["/StockTake/getAll"] = GetPathItem("GET", "Get all Stock Take", "Stock Transactions", "Retrieve all stock take records"),
                ["/StockTake/count"] = GetPathItem("GET", "Count Stock Take", "Stock Transactions", "Get total number of stock take records. Supports optional $filter for filtered counts"),
                ["/StockTake/add"] = GetPathItem("POST", "Add Stock Take", "Stock Transactions", "Create a new stock take", true, new {
                    docNo = "ST-00001",
                    docDate = "2024-01-15",
                    description = "Year end stock take",
                    detailList = new[] {
                        new { itemCode = "FG00001", uom = "UNIT", quantity = 95 }
                    }
                }),
                #endregion

                #region DocNo Format
                ["/DocNoFormat/getDocTypes"] = GetPathItem("GET", "Get DocNo Format Doc Types", "DocNo Format", "List all document types that support DocNo formatting.\n\nEach entry contains a `code` (used as filter in `/DocNoFormat/getAll`) and a `name` (human-readable description)."),
                ["/DocNoFormat/getAll"] = GetPathItem("GET", "Get All DocNo Formats", "DocNo Format", "Retrieve all DocNo format records.\n\n**OData Parameters:**\n- $top: Max records (default: 5, max: 1000)\n- $filter: Filter expression (e.g., DocType eq 'GR' for GRN formats)\n- $orderby: Sort field (e.g., DocType asc)\n- $select: Field selection\n- $skip: Records to skip\n\n**Key fields:** `Name` (format name, used as `docNoFormatName` in document creation), `DocType` (document type code), `IsDefault` (T/F), `Format` (format pattern), `Sample` (example output)"),
                ["/DocNoFormat/count"] = GetPathItem("GET", "Count DocNo Formats", "DocNo Format", "Get total number of DocNo format records. Supports optional $filter for filtered counts"),
                #endregion

                #region Cash Book
                ["/CashBook/getAll"] = GetPathItem("GET", "Get all Cash Book Vouchers", "Cash Book", "Retrieve all cash book vouchers (payments and receipts)"),
                ["/CashBook/count"] = GetPathItem("GET", "Count Cash Book Vouchers", "Cash Book", "Get total number of cash book vouchers. Supports optional $filter for filtered counts"),
                ["/CashBook/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Cash Book Voucher", "Cash Book", "Retrieve a single cash book voucher"),
                ["/CashBook/getDetail/{docNo}"] = GetPathItem("GET", "Get Cash Book Details", "Cash Book", "Retrieve voucher with GL detail lines"),
                ["/CashBook/add"] = GetPathItem("POST", "Add Cash Book Voucher", "Cash Book", "Create a cash payment or cash receipt voucher (direct GL posting, no knock-off). Returns JSON {success, docNo, message}.\n\n**type**: `payment` (default) or `receipt`.\n\n**docNo is optional**: omit to auto-generate, or pass `docNoFormatName` to pick a numbering format (e.g. petty-cash vs bank formats). NOTE: auto-generated receipt numbers contain `/` (e.g. `P/OR-26-11-001`) which breaks URL routes — for receipts, supply your own `docNo` without slashes.\n\n**Project/department**: per detail line via `projNo` (or `project`) + `deptNo` (or `department`); GL postings inherit the line project, so branch P&L works. Header has no project of its own.\n\n**note**: plain-text voucher note (stored by AutoCount, may round-trip as RTF).\n\n**Tax — no-tax lines**: omit `taxCode` or send `null` for no tax (stored as NULL). Do NOT send `\"\"` — empty string fails with FK_CBDTL_TaxCode. If you send a code it must exist in `TaxCode` (see GET /TaxCode/getAll). WARNING: setting `accNo` auto-fills TaxCode from the account's Input/OutputTaxCode (e.g. SV-8), so the API now explicitly clears it when `taxCode` is omitted/null. To charge tax, send e.g. `taxCode: \"SV-8\"` with `inclusiveTax: false`.", true, new {
                    type = "payment",
                    docNo = "PV-00001",
                    docNoFormatName = "",
                    date = "15-01-2024",
                    payTo = "TNB",
                    description = "Electricity bill",
                    note = "Paid via Maybank",
                    payments = new[] {
                        new { paymentMethod = "CASH", paymentAmount = 100.00, chequeNo = "", bankCharge = 0.00 }
                    },
                    details = new[] {
                        new { accNo = "9100-0000", description = "Electricity bill", amount = 100.00, inclusiveTax = false, projNo = "HQ" }
                    }
                }),
                ["/CashBook/edit"] = GetPathItem("PUT", "Edit Cash Book Voucher", "Cash Book", "Update an existing cash book voucher (header + lines replaced). Returns JSON.", true, new {
                    docNo = "PV-00001",
                    date = "15-01-2024",
                    payTo = "TNB Updated",
                    description = "Electricity bill updated",
                    payments = new[] {
                        new { paymentMethod = "CASH", paymentAmount = 120.00 }
                    },
                    details = new[] {
                        new { accNo = "9100-0000", description = "Electricity bill", amount = 120.00 }
                    }
                }),
                ["/CashBook/delete/{docNo}"] = GetPathItem("DELETE", "Delete Cash Book Voucher", "Cash Book", "Delete a cash book voucher. Returns JSON."),
                #endregion

                #region Journal Entry
                ["/JournalEntry/getAll"] = GetPathItem("GET", "Get all Journal Entries", "Journal Entry", "Retrieve all journal entry headers"),
                ["/JournalEntry/count"] = GetPathItem("GET", "Count Journal Entries", "Journal Entry", "Get total number of journal entries. Supports optional $filter for filtered counts"),
                ["/JournalEntry/getSingle/{docNo}"] = GetPathItem("GET", "Get Single Journal Entry", "Journal Entry", "Retrieve a single journal entry header"),
                ["/JournalEntry/getDetail/{docNo}"] = GetPathItem("GET", "Get Journal Entry Details", "Journal Entry", "Retrieve journal entry GL detail lines"),
                ["/JournalEntry/add"] = GetPathItem("POST", "Add Journal Entry", "Journal Entry", "Post a balanced journal entry (direct GL posting). Returns JSON {success, docNo, message}.\n\n**Validation (nothing is saved unless all pass):** `docDate` (dd-MM-yyyy) is required, at least 2 lines, each line must be a debit OR a credit (one positive amount, the other zero), and total debits must equal total credits — otherwise HTTP 400 {success:false, message}.\n\n**docNo is optional**: omit (or send \"\") to let AutoCount auto-generate the running number; optionally pass `docNoFormatName` to pick a numbering format.\n\n**Per detail line:** `accNo` (required), `debit`/`credit`, optional `description`, `projNo` (or `project`) + `deptNo` (or `department`) for branch P&L.\n\n**Tax — no-tax lines**: omit `taxCode` or send `null` for no tax (stored as NULL). Setting `accNo` auto-fills TaxCode from the account default, so the API explicitly clears it when `taxCode` is omitted/null. To charge tax, send an explicit code from GET /TaxCode/getAll.", true, new {
                    docNo = "",
                    docNoFormatName = "",
                    docDate = "15-01-2024",
                    description = "Year-end adjustment",
                    detailList = new[] {
                        new { accNo = "9100-0000", description = "Adjustment", debit = 100.00, credit = 0.00, projNo = "HQ" },
                        new { accNo = "1100-0000", description = "Adjustment", debit = 0.00, credit = 100.00, projNo = "" }
                    }
                }),
                #endregion

                #region General Ledger
                ["/GL/getMovement"] = GetPathItemWithQueryParams("GET", "Get GL Movement", "General Ledger", "READ-ONLY ledger movement aggregated straight from GL postings (GLDTL), covering every source: sales/purchase invoices, debit/credit notes, Cash Book, journals, opening balances. Amounts are home-currency (Debit = HomeDR, Credit = HomeCR).\n\nReturns rows like {accNo, accDesc, accType, month, projNo, deptNo, debit, credit}.\n\n**Query Parameters:**\n- fromDate/toDate: dd-MM-yyyy range (optional; default all history to today)\n- groupBy: comma list of month,project,dept (optional; default month). Non-grouped dimensions return 'ALL'.", "fromDate,toDate,groupBy"),
                ["/GL/getEntries"] = GetPathItemWithQueryParams("GET", "Get GL Entries", "General Ledger", "READ-ONLY individual ledger entries behind the getMovement totals — same GLDTL table, so HomeDR/HomeCR sums agree to the sen. Covers every source: sales/purchase invoices, credit/debit notes, receipts, payments, Cash Book, journals, opening balances.\n\n**Query Parameters:**\n- accNo (REQUIRED): one account, or several comma-separated (e.g. `310-1000` or `310-1000,320-0000`)\n- fromDate/toDate: dd-MM-yyyy range (optional; default all history to today, same as getMovement)\n- projNo: one project only (optional)\n- $top (default 500, max 1000) / $skip: paging, oldest entries first\n\nReturns rows like {TransDate (dd-MM-yyyy), AccNo, AccDesc, SourceType (RI/OR/PV/JE/OB...), DocNo (from RefNo1, e.g. IV-0012), Description, RefNo (cheque no. from RefNo2), ProjNo, DeptNo, HomeDR, HomeCR}.", "accNo,fromDate,toDate,projNo"),
                #endregion

                #region Tax Code
                ["/TaxCode/getAll"] = GetPathItem("GET", "Get all Tax Codes", "Tax Code", "List sales/purchase tax codes in THIS book (SST/GST). Key fields: `TaxCode` (e.g. SV-8, 0% codes like NS/OS/ES where present), `TaxCodeDescription`, `TaxRate`. Books differ — if no 0% code exists, use omitted/null `taxCode` (NULL) for no-tax Cash Book lines."),
                ["/TaxCode/getSingle/{code}"] = GetPathItem("GET", "Get Single Tax Code", "Tax Code", "Retrieve a single tax code by code (e.g. SV-8)"),
                ["/TaxCode/count"] = GetPathItem("GET", "Count Tax Codes", "Tax Code", "Get total number of tax codes. Supports optional $filter for filtered counts"),
                #endregion

                #region A/R Credit Note
                ["/ARCreditNote/add"] = GetPathItem("POST", "Add A/R Credit Note with Knock-Off", "ARAP", "Post an A/R credit note (Accounts Receivable > Credit Note) that knocks off the invoice it reduces. Returns JSON {success, docNo, message}.\n\n**Checked first, nothing saved unless all pass:** `debtorCode`, `date` (dd-MM-yyyy), at least one line, each line `accNo` and `amount` above zero.\n\n**docNo is optional**: omit to let AutoCount number it; `docNoFormatName` picks a numbering format.\n\n**Per line:** `accNo`, `description`, `amount` (before tax), `taxCode` (null or \"\" = no tax; set explicitly because the account's default may fill in), `projNo`/`deptNo`.\n\n**knockOff**: `[{docType: \"RI\" (invoice) or \"RD\" (debit note), docNo, amount}]`, as for Receipt/add.", true, new {
                    debtorCode = "300-X999", date = "15-12-2026", description = "Credit note: fee reduced", note = "",
                    detailList = new[] { new { accNo = "500-0000", description = "Fee reduced", amount = 100.00, taxCode = "SV-8" } },
                    knockOff = new[] { new { docType = "RI", docNo = "IV-000001", amount = 108.00 } }
                }),
                ["/ARCreditNote/getAll"] = GetPathItem("GET", "Get all A/R Credit Notes", "ARAP", "Read-only list from ARCN; supports $select, $filter, $top, $skip, $orderby"),
                ["/ARCreditNote/getSingle"] = GetPathItem("GET", "Get Single A/R Credit Note", "ARAP", "Read one credit note: ?docNo= (numbers may contain /)"),
                ["/ARCreditNote/count"] = GetPathItem("GET", "Count A/R Credit Notes", "ARAP", "Get total number of A/R credit notes. Supports optional $filter"),
                ["/ARCreditNote/getDetail"] = GetPathItem("GET", "Get A/R Credit Note Details", "ARAP", "GL detail lines: ?docNo= (numbers may contain /)"),
                ["/ARCreditNote/getKnockOff"] = GetPathItem("GET", "Get A/R Credit Note Knock-Off", "ARAP", "Invoice/debit note this credit note was knocked off against: ?docNo="),
                ["/ARCreditNote/delete/{docNo}"] = GetPathItem("DELETE", "Delete A/R Credit Note", "ARAP", "Delete a credit note (knock-off released). Returns JSON. For `/`-numbered docs use `DELETE /ARCreditNote/delete?docNo=...`"),
                #endregion

                #region Tax Entity
                ["/TaxEntity/getAll"] = GetPathItem("GET", "Get all Tax Entities", "Tax Entity", "READ-ONLY e-Invoice details of customers and suppliers (AutoCount Tax Entity, from vTaxEntity): `TaxEntityID`, `Name`, `TIN`, `IdentityType`, `IdentityNo`, `Address`, `City`, `PostCode`, `StateCode`, `CountryCode`, `Phone`, `EmailAddress`, `ServiceTaxRegisterNo`, `SalesTaxRegisterNo`, `MSICCode`. A debtor's `TaxEntityID` (Debtor/getAll) points here. Supports $select, $filter (e.g. `TaxEntityID eq 12`), $top, $skip, $orderby."),
                ["/TaxEntity/getSingle/{id}"] = GetPathItem("GET", "Get Single Tax Entity", "Tax Entity", "Retrieve one tax entity by its TaxEntityID"),
                ["/TaxEntity/count"] = GetPathItem("GET", "Count Tax Entities", "Tax Entity", "Get total number of tax entities. Supports optional $filter for filtered counts"),
                #endregion

                #region Database
                ["/getTId"] = GetPathItem("GET", "Get Transaction ID", "Database", "Get current transaction ID from SQL log"),
                #endregion

                #region Update
                ["/Update/status"] = GetPathItem("GET", "Get Update Status", "Update", "READ-ONLY: show the running build, the latest GitHub release tag, whether an update is available, and the auto-update schedule.\n\nAuto-update polls `releases/latest` every `updateCheckHours` (settings.json, default 6; missing `autoUpdate` flag = enabled, `\"autoUpdate\": false` opts out) and installs newer stable builds by itself: it stages the release zip under `update\\`, then a batch file waits for the server to exit, copies the new files over (never touching `settings.json` or `logs`), and relaunches. Rollback = any previous GitHub release, applied manually."),
                ["/Update/check"] = GetPathItem("POST", "Check For Updates", "Update", "Check GitHub releases now. Check-only by default (safe: reports availability, changes nothing). Pass `\"apply\": true` in the JSON body (or `?apply=true`) to download + install immediately when a newer build exists and autoUpdate is enabled — the server restarts on the new build by itself.", true, new { apply = false }),
                #endregion
            };
            return paths;
        }

        private object GetPathItem(string method, string summary, string tag, string description, bool hasBody = false, object example = null)
        {
            var operations = new Dictionary<string, object>
            {
                ["summary"] = summary,
                ["tags"] = new[] { tag },
                ["description"] = description + "\n\n**Authentication required**: Include 'Authorization: Bearer <token>' header or '?token=<token>' query parameter.",
                ["security"] = new[] { new { bearerAuth = new string[] { } } },
                ["responses"] = new Dictionary<string, object>
                {
                    ["200"] = new Dictionary<string, object> { ["description"] = "Successful response" },
                    ["400"] = new Dictionary<string, object> { ["description"] = "Bad request" },
                    ["401"] = new Dictionary<string, object> { ["description"] = "Unauthorized - Invalid or missing token" },
                    ["500"] = new Dictionary<string, object> { ["description"] = "Server error" }
                }
            };

            if (method.ToLower() == "get")
            {
                string selectDescription = GetSelectDescription(tag);
                operations["parameters"] = new[]
                {
                    new Dictionary<string, object> { ["name"] = "$select", ["in"] = "query", ["description"] = selectDescription, ["required"] = false, ["schema"] = new { type = "string" } },
                    new Dictionary<string, object> { ["name"] = "$filter", ["in"] = "query", ["description"] = "Filter results (e.g., DocNo eq 'SO-0001')", ["required"] = false, ["schema"] = new { type = "string" } },
                    new Dictionary<string, object> { ["name"] = "$orderby", ["in"] = "query", ["description"] = "Order by field (e.g., DocDate desc)", ["required"] = false, ["schema"] = new { type = "string" } },
                    new Dictionary<string, object> { ["name"] = "$top", ["in"] = "query", ["description"] = "Max records (default: 5, max: 1000)", ["required"] = false, ["schema"] = new { type = "integer" } },
                    new Dictionary<string, object> { ["name"] = "$skip", ["in"] = "query", ["description"] = "Skip N records for pagination (default order applies if $orderby not specified)", ["required"] = false, ["schema"] = new { type = "integer" } }
                };
            }

            if (hasBody)
            {
                var contentDict = new Dictionary<string, object>
                {
                    ["schema"] = new Dictionary<string, object> { ["type"] = "object" }
                };
                if (example != null)
                {
                    contentDict["example"] = example;
                }

                operations["requestBody"] = new Dictionary<string, object>
                {
                    ["content"] = new Dictionary<string, object>
                    {
                        ["application/json"] = contentDict
                    }
                };
            }

            var pathItem = new Dictionary<string, object>();
            var methodLower = method.ToLower();
            pathItem[methodLower] = operations;
            return pathItem;
        }

        private object GetPathItemWithQueryParams(string method, string summary, string tag, string description, string queryParamsList)
        {
            var operations = new Dictionary<string, object>
            {
                ["summary"] = summary,
                ["tags"] = new[] { tag },
                ["description"] = description + "\n\n**Authentication required**: Include 'Authorization: Bearer <token>' header or '?token=<token>' query parameter.",
                ["security"] = new[] { new { bearerAuth = new string[] { } } },
                ["responses"] = new Dictionary<string, object>
                {
                    ["200"] = new Dictionary<string, object> { ["description"] = "Successful response" },
                    ["400"] = new Dictionary<string, object> { ["description"] = "Bad request" },
                    ["401"] = new Dictionary<string, object> { ["description"] = "Unauthorized - Invalid or missing token" },
                    ["500"] = new Dictionary<string, object> { ["description"] = "Server error" }
                }
            };

            if (method.ToLower() == "get")
            {
                var paramList = new List<Dictionary<string, object>>();

                if (!string.IsNullOrEmpty(queryParamsList))
                {
                    foreach (var param in queryParamsList.Split(','))
                    {
                        paramList.Add(new Dictionary<string, object>
                        {
                            ["name"] = param.Trim(),
                            ["in"] = "query",
                            ["description"] = $"Query parameter: {param.Trim()}",
                            ["required"] = false,
                            ["schema"] = new { type = "string" }
                        });
                    }
                }

                paramList.Add(new Dictionary<string, object> { ["name"] = "$filter", ["in"] = "query", ["description"] = "Filter results (e.g., BalQty gt 100)", ["required"] = false, ["schema"] = new { type = "string" } });
                paramList.Add(new Dictionary<string, object> { ["name"] = "$orderby", ["in"] = "query", ["description"] = "Order by field (e.g., ItemCode desc)", ["required"] = false, ["schema"] = new { type = "string" } });
                paramList.Add(new Dictionary<string, object> { ["name"] = "$top", ["in"] = "query", ["description"] = "Max records (default: 5, max: 1000)", ["required"] = false, ["schema"] = new { type = "integer" } });
                paramList.Add(new Dictionary<string, object> { ["name"] = "$skip", ["in"] = "query", ["description"] = "Skip N records for pagination (default order applies if $orderby not specified)", ["required"] = false, ["schema"] = new { type = "integer" } });

                operations["parameters"] = paramList.ToArray();
            }

            var pathItem = new Dictionary<string, object>();
            var methodLower = method.ToLower();
            pathItem[methodLower] = operations;
            return pathItem;
        }

        private string GetSelectDescription(string tag)
        {
            var fields = new Dictionary<string, string[]>
            {
                ["SalesOrder"] = new[] { "DocNo", "DocDate", "DebtorCode", "SalesAgent", "Total", "Status" },
                ["SalesInvoice"] = new[] { "DocNo", "DocDate", "DebtorCode", "SalesAgent", "Total", "Status" },
                ["Quotation"] = new[] { "DocNo", "DocDate", "DebtorCode", "SalesAgent", "Total", "Status" },
                ["DeliveryOrder"] = new[] { "DocNo", "DocDate", "DebtorCode", "SalesAgent", "Total", "Status" },
                ["DeliveryReturn"] = new[] { "DocNo", "DocDate", "DebtorCode", "Total", "Status" },
                ["Debtor"] = new[] { "DebtorCode", "CompanyName", "Address1", "Address2", "Phone", "Fax", "Email" },
                ["DebitNote"] = new[] { "DocNo", "DocDate", "DebtorCode", "Total", "Status" },
                ["CreditNote"] = new[] { "DocNo", "DocDate", "DebtorCode", "Total", "Status" },
                ["CashSale"] = new[] { "DocNo", "DocDate", "DebtorCode", "Total", "Status" },
                ["PurchaseOrder"] = new[] { "DocNo", "DocDate", "CreditorCode", "Total", "Status" },
                ["Creditor"] = new[] { "CreditorCode", "CompanyName", "Address1", "Address2", "Phone", "Fax", "Email" },
                ["GoodsReceivedNote"] = new[] { "DocNo", "DocDate", "CreditorCode", "Total", "Status" },
                ["StockItem"] = new[] { "ItemCode", "Description", "ItemGroup", "UOM", "BalQty", "AvgCost" },
                ["StockBalance"] = new[] { "ItemCode", "Location", "BalQty", "ReservedQty", "OnOrderQty", "AllocatedQty", "AvgCost", "LastCost" },
                ["StockGroup"] = new[] { "GroupCode", "Description" },
                ["StockAdjustment"] = new[] { "DocNo", "DocDate", "Total", "Status" },
                ["StockWriteOff"] = new[] { "DocNo", "DocDate", "Total", "Status" },
                ["StockTransfer"] = new[] { "DocNo", "DocDate", "FromLoc", "ToLoc", "Total", "Status" },
                ["StockAssembly"] = new[] { "DocNo", "DocDate", "Total", "Status" },
                ["SalesAgent"] = new[] { "AgentCode", "AgentName", "Phone", "Email" },
                ["StockLocation"] = new[] { "Location", "Description", "Address1", "Phone1", "Contact" },
                ["JournalEntry"] = new[] { "DocNo", "DocDate", "Description", "TotalDebit", "TotalCredit" },
                ["Journal Entry"] = new[] { "DocNo", "DocDate", "Description", "TotalDebit", "TotalCredit" },
                ["DocNoFormat"] = new[] { "Name", "DocType", "IsDefault", "Format", "Sample", "NextNumber" },
                ["Cash Book"] = new[] { "DocNo", "DocDate", "PayTo", "Description", "Total" },
                ["Tax Code"] = new[] { "TaxCode", "TaxCodeDescription", "TaxRate", "TaxAccNo", "GovtTaxCode" },
                ["Tax Entity"] = new[] { "TaxEntityID", "Name", "TIN", "IdentityType", "IdentityNo", "Address", "City", "PostCode", "StateCode", "CountryCode", "Phone", "EmailAddress", "ServiceTaxRegisterNo", "SalesTaxRegisterNo", "MSICCode" }
            };

            if (fields.ContainsKey(tag))
            {
                return "Select fields (comma-separated).\nAvailable: " + string.Join(", ", fields[tag]);
            }
            return "Select specific fields (comma-separated)";
        }

        private object GetLoginPathItem()
        {
            return new Dictionary<string, object>
            {
                ["post"] = new Dictionary<string, object>
                {
                    ["summary"] = "Login to AutoCount",
                    ["tags"] = new[] { "Auth" },
                    ["description"] = "Authenticate with AutoCount and receive JWT token. No authentication required.\n\n**Project selection:** optionally pass `project` (accepts companyName, databaseName, or remark) to choose which AutoCount company to log in to. Omit to use the current default. Use `GET /companies` to list available projects.",
                    ["security"] = new object[] { }, // This removes the lock icon from the login endpoint
                    ["requestBody"] = new Dictionary<string, object>
                    {
                        ["content"] = new Dictionary<string, object>
                        {
                            ["application/x-www-form-urlencoded"] = new Dictionary<string, object>
                            {
                                ["schema"] = new Dictionary<string, object>
                                {
                                    ["type"] = "object",
                                    ["required"] = new[] { "username", "password" },
                                    ["properties"] = new Dictionary<string, object>
                                    {
                                        ["username"] = new Dictionary<string, object> { ["type"] = "string", ["example"] = "KENNY", ["default"] = "KENNY" },
                                        ["password"] = new Dictionary<string, object> { ["type"] = "string", ["example"] = "1111", ["default"] = "1111" },
                                        ["project"] = new Dictionary<string, object> { ["type"] = "string", ["example"] = "AED_TEST2", ["description"] = "Optional: companyName, databaseName, or remark from GET /companies" }
                                    }
                                }
                            }
                        }
                    },
                    ["responses"] = new Dictionary<string, object>
                    {
                        ["200"] = new Dictionary<string, object>
                        {
                            ["description"] = "Login successful",
                            ["content"] = new Dictionary<string, object>
                            {
                                ["application/json"] = new Dictionary<string, object>
                                {
                                    ["example"] = new { success = true, token = "jwt-token-here", databaseName = "AED_TEST2", companyName = "Example Sdn Bhd", message = "Login successful" }
                                }
                            }
                        },
                        ["401"] = new Dictionary<string, object> { ["description"] = "Invalid credentials" }
                    }
                }
            };
        }

        private object GetCompaniesPathItem()
        {
            return new Dictionary<string, object>
            {
                ["get"] = new Dictionary<string, object>
                {
                    ["summary"] = "List available AutoCount projects",
                    ["tags"] = new[] { "Auth" },
                    ["description"] = "List all AutoCount companies/projects from the .dmf file(s) configured via settings.json (dmfFolder/dmfFile, default %ProgramData%/AutoCount/Accounting 2). No authentication required. Pass any `companyName`, `databaseName`, or `remark` value as `project` in POST /login to choose a project.",
                    ["security"] = new object[] { },
                    ["responses"] = new Dictionary<string, object>
                    {
                        ["200"] = new Dictionary<string, object> { ["description"] = "List of projects" }
                    }
                }
            };
        }
    }
}
