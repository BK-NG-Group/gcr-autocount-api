using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nancy;
using Nancy.Extensions;
using Newtonsoft.Json;
using static GCR_autocount_api.Utils;

namespace GCR_autocount_api.Doctypes.Sales
{
        public class Debtor : AuthenticatedModule
    {
        const string DoctypeName = "Debtor";
        const string DatabaseTable = "vDebtor";
        const string PrimaryKey = "DebtorCode";

        AutoCount.Data.DBSetting dbSetting;
        AutoCount.Authentication.UserSession userSession;

        private string SelectWithActive => "v.*, d.IsActive, d.TaxEntityID";

        private string FromWithActive
        {
            get
            {
                string dbName = dbSetting.DBName;
                return "[" + dbName + "].[dbo].[" + DatabaseTable + "] v " +
                    "LEFT JOIN [" + dbName + "].[dbo].[Debtor] d ON d.AccNo = v.DebtorCode";
            }
        }

        public Debtor()
        {
            dbSetting = Auth.dbSetting;
            userSession = Auth.userSession;
            Run();
        }

        public static void Test()
        {
            Debtor debtor = new Debtor();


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

            Get($"/{DoctypeName}/getSingle/{{debtorCode}}", args =>
            {
                try
                {
                    Response response = GetSingle(args.debtorCode);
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
                try
                {
                    dynamic jsonData = Utils.ParseRequest(this.Request);

                    Response response = Add(jsonData);
                    return response;
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
                }

            });

            Put($"/{DoctypeName}/edit", args =>
            {
                try
                {
                    dynamic jsonData = Utils.ParseRequest(this.Request);

                    Response response = Edit(jsonData);
                    response.StatusCode = HttpStatusCode.OK;
                    return response;
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
                }
            });

            Delete($"/{DoctypeName}/delete/{{debtorCode}}", args => {
                try
                {
                    Response response = Delete(args.debtorCode);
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
                    return Sql.GetCountFromSql(userSession, DatabaseTable, this.Request, FromWithActive);
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }
            });

            Get($"/{DoctypeName}/ageing", _ =>
            {
                try
                {
                    return GetAgeing(this.Request);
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
            return Sql.GetAllFromSql(userSession, DatabaseTable, request, FromWithActive, SelectWithActive);
        }
        private string GetSingle(string debtorCode)
        {
            return Sql.GetSingleFromSql(userSession, DatabaseTable, PrimaryKey, debtorCode, FromWithActive, SelectWithActive);
        }

        /// <summary>
        /// Debtor ageing by outstanding sales invoices: NetOutstanding (after knock-offs), cancelled invoices left out.
        /// Query params: debtorCode (optional), asOfDate dd-MM-yyyy (optional, default today).
        /// Buckets are aged by invoice date: Current (0-30 days), 31-60, 61-90, 91-120, over 120.
        /// </summary>
        private string GetAgeing(Request request)
        {
            string dbName = userSession.DBSetting.DBName;
            DateTime asOf = DateTime.Today;
            if (request.Query.asOfDate != null && !string.IsNullOrEmpty((string)request.Query.asOfDate))
            {
                try { asOf = DateStringToDateTime((string)request.Query.asOfDate); }
                catch { throw new Exception("Invalid asOfDate, expected dd-MM-yyyy"); }
            }
            string debtorCode = request.Query.debtorCode;

            // NetOutstanding = what is still unpaid after receipts and credit notes were knocked off.
            // (Outstanding is the invoice total and never goes down, so every invoice ever issued was counted.)
            string where = "NetOutstanding > 0 AND DocDate IS NOT NULL AND (Cancelled IS NULL OR Cancelled <> 'T')";
            var sqlParams = new List<object> { new SqlParameter("asOf", asOf) };
            if (!string.IsNullOrEmpty(debtorCode))
            {
                where += " AND DebtorCode = @debtorCode";
                sqlParams.Add(new SqlParameter("debtorCode", debtorCode));
            }

            string query = "SELECT DebtorCode, DebtorCompanyName AS CompanyName, " +
                "SUM(CASE WHEN AgeDays <= 30 THEN Outstanding ELSE 0 END) AS [Current], " +
                "SUM(CASE WHEN AgeDays BETWEEN 31 AND 60 THEN Outstanding ELSE 0 END) AS [Days31_60], " +
                "SUM(CASE WHEN AgeDays BETWEEN 61 AND 90 THEN Outstanding ELSE 0 END) AS [Days61_90], " +
                "SUM(CASE WHEN AgeDays BETWEEN 91 AND 120 THEN Outstanding ELSE 0 END) AS [Days91_120], " +
                "SUM(CASE WHEN AgeDays > 120 THEN Outstanding ELSE 0 END) AS [Over120Days], " +
                "SUM(Outstanding) AS [TotalOutstanding], COUNT(*) AS [OpenDocCount] " +
                "FROM (SELECT DebtorCode, DebtorCompanyName, NetOutstanding AS Outstanding, " +
                "DATEDIFF(day, DocDate, @asOf) AS AgeDays " +
                "FROM [" + dbName + "].[dbo].[vInvoice] WHERE " + where + ") t " +
                "GROUP BY DebtorCode, DebtorCompanyName ORDER BY TotalOutstanding DESC";
            return Sql.RunSqlQuery(userSession, query, sqlParams.ToArray());
        }

        private string Add(dynamic data)
        {
            if (Auth.Login(userSession))
            {
                try
                {
                    string debtorCode = data.debtorCode;
                    if (debtorCode != null) debtorCode = debtorCode.Trim();
                    if (string.IsNullOrWhiteSpace(debtorCode) || data.companyName == null ||
                        string.IsNullOrWhiteSpace((string)data.companyName))
                        throw new Exception("debtorCode and companyName are required. Nothing was saved.");
                    if (debtorCode.Length > 20)
                        throw new Exception("debtorCode is too long (max 20 characters). Nothing was saved.");

                    // never overwrite: a code already used (as a debtor or any account) is refused
                    System.Data.DataTable existing = userSession.DBSetting.GetDataTable(
                        "SELECT AccNo FROM GLMast WHERE AccNo = @code UNION SELECT AccNo FROM Debtor WHERE AccNo = @code",
                        false, new object[] { new SqlParameter("code", debtorCode) });
                    if (existing.Rows.Count > 0)
                        throw new Exception($"Debtor {debtorCode} already exists. Nothing was saved.");

                    // the control account the new debtor sits under, e.g. "302-0000" (Firm App, Dec 2026);
                    // omitted = "2200-0000" as before
                    string controlAccount = data.controlAccount == null ? "" : ((string)data.controlAccount).Trim();
                    if (controlAccount.Length == 0)
                        controlAccount = "2200-0000";
                    System.Data.DataTable control = userSession.DBSetting.GetDataTable(
                        "SELECT AccNo FROM GLMast WHERE AccNo = @acc AND AccType = 'CA' AND (SpecialAccType = 'SDC' OR SpecialAccType IS NULL)", false,
                        new object[] { new SqlParameter("acc", controlAccount) });
                    if (control.Rows.Count == 0)
                        throw new Exception($"Control account {controlAccount} is not an A/R control account in this book (must exist, AccType CA, SpecialAccType SDC or root). Nothing was saved.");

                    AutoCount.ARAP.Debtor.DebtorDataAccess cmd =
                        AutoCount.ARAP.Debtor.DebtorDataAccess.Create(userSession, userSession.DBSetting);
                    AutoCount.ARAP.Debtor.DebtorEntity debtorEntity = cmd.NewDebtor();

                    debtorEntity.ControlAccount = controlAccount;

                    debtorEntity.AccNo = debtorCode;
                    debtorEntity.CompanyName = data.companyName;
                    if (data.registerNo != null)
                        debtorEntity.RegisterNo = data.registerNo;      // business registration no.
                    if (data.postCode != null)
                        debtorEntity.PostCode = data.postCode;

                    debtorEntity.Address1 = data.billingAddress1;
                    debtorEntity.Address2 = data.billingAddress2;
                    debtorEntity.Address3 = data.billingAddress3;
                    debtorEntity.Address4 = data.billingAddress4;

                    debtorEntity.DeliverAddr1 = data.deliveryAddress1;
                    debtorEntity.DeliverAddr2 = data.deliveryAddress2;
                    debtorEntity.DeliverAddr3 = data.deliveryAddress3;
                    debtorEntity.DeliverAddr4 = data.deliveryAddress4;

                    debtorEntity.Phone1 = data.phone;
                    debtorEntity.Mobile = data.mobile;
                    debtorEntity.Fax1 = data.fax;
                    debtorEntity.EmailAddress = data.emailAddress;

                    debtorEntity.Attention = data.attention;
                    debtorEntity.NatureOfBusiness = data.businessNature;

                    debtorEntity.DisplayTerm = data.creditTerm;
                    debtorEntity.StatementType = data.statementType;
                    debtorEntity.AgingOn = data.agingOn;

                    debtorEntity.CreditLimit = data.creditLimit;
                    debtorEntity.OverdueLimit = data.overdueLimit;

                    cmd.SaveDebtor(debtorEntity, userSession.LoginUserID);
                    Log($"{DoctypeName} added: {debtorCode}");

                    return $"{DoctypeName} added: {debtorCode}";
                }
                catch (Exception ex)
                {
                    Log($"{DoctypeName} add error: {ex.Message}");
                    if (ex.InnerException != null)
                    {
                        Log($"Inner exception: {ex.InnerException.Message}");
                    }
                    throw;
                }
            }
            Log($"{DoctypeName} add error: Login failed");
            return $"{DoctypeName} add error: Login failed";

        }


        private string Edit(dynamic data)
        {
            if (Auth.Login(userSession))
            {
                string debtorCode = data.debtorCode;

                AutoCount.ARAP.Debtor.DebtorDataAccess cmd =
                    AutoCount.ARAP.Debtor.DebtorDataAccess.Create(userSession, userSession.DBSetting);
                AutoCount.ARAP.Debtor.DebtorEntity debtorEntity = cmd.GetDebtor(debtorCode);

                // control account: preserve the debtor's existing one unless a new valid one is supplied
                // (previously hardcoded "2200-0000" here, silently re-parenting every edited debtor)
                if (data.controlAccount != null && !string.IsNullOrWhiteSpace(data.controlAccount.ToString()))
                {
                    string controlAccount = data.controlAccount.ToString().Trim();
                    System.Data.DataTable control = userSession.DBSetting.GetDataTable(
                        "SELECT AccNo FROM GLMast WHERE AccNo = @acc AND AccType = 'CA' AND (SpecialAccType = 'SDC' OR SpecialAccType IS NULL)", false,
                        new object[] { new SqlParameter("acc", controlAccount) });
                    if (control.Rows.Count == 0)
                        throw new Exception($"Control account {controlAccount} is not an A/R control account in this book (must exist, AccType CA, SpecialAccType SDC or root). Nothing was saved.");
                    debtorEntity.ControlAccount = controlAccount;
                }
                if (data.registerNo != null)
                    debtorEntity.RegisterNo = data.registerNo;
                if (data.postCode != null)
                    debtorEntity.PostCode = data.postCode;

                debtorEntity.CompanyName = data.companyName;

                debtorEntity.Address1 = data.billingAddress1;
                debtorEntity.Address2 = data.billingAddress2;
                debtorEntity.Address3 = data.billingAddress3;
                debtorEntity.Address4 = data.billingAddress4;

                debtorEntity.DeliverAddr1 = data.deliveryAddress1;
                debtorEntity.DeliverAddr2 = data.deliveryAddress2;
                debtorEntity.DeliverAddr3 = data.deliveryAddress3;
                debtorEntity.DeliverAddr4 = data.deliveryAddress4;

                debtorEntity.Phone1 = data.phone;
                debtorEntity.Mobile = data.mobile;
                debtorEntity.Fax1 = data.fax;
                debtorEntity.EmailAddress = data.emailAddress;

                debtorEntity.Attention = data.attention;
                debtorEntity.NatureOfBusiness = data.businessNature;

                debtorEntity.DisplayTerm = data.creditTerm;
                debtorEntity.StatementType = data.statementType;
                debtorEntity.AgingOn = data.agingOn;

                debtorEntity.CreditLimit = data.creditLimit;
                debtorEntity.OverdueLimit = data.overdueLimit;

                cmd.SaveDebtor(debtorEntity, userSession.LoginUserID);
                Log($"{DoctypeName} edited: {debtorCode}");

                return $"{DoctypeName} edited: {debtorCode}";

            }
            Log($"{DoctypeName} edit error: Login failed");
            return $"{DoctypeName} edit error: Login failed";

        }

        private string Delete(string debtorCode)
        {
            if (Auth.Login(userSession))
            {
                AutoCount.ARAP.Debtor.DebtorDataAccess cmd =
                    AutoCount.ARAP.Debtor.DebtorDataAccess.Create(userSession, userSession.DBSetting);

                //AutoCount.ARAP.Debtor.DebtorEntity debtor = cmd.GetDebtor(debtorCode);
                //debtor.IsActive = false;

                cmd.DeleteDebtor(debtorCode);

                Log($"{DoctypeName} deleted: {debtorCode}");

                return $"{DoctypeName} deleted: {debtorCode}";
            }
            return $"{DoctypeName} delete error: Login failed";
        }



    }


    internal static class DebtorConstants
    {                    
        internal static string DebtorCode { get; } = "debtorCode";
        internal static string CompanyName { get; } = "companyName";
        internal static string BillingAddress1 { get; } = "billingAddress1";
        internal static string BillingAddress2 { get; } = "billingAddress2";
        internal static string BillingAddress3 { get; } = "billingAddress3";
        internal static string BillingAddress4 { get; } = "billingAddress4";
        internal static string DeliveryAddress1 { get; } = "deliveryAddress1";
        internal static string DeliveryAddress2 { get; } = "deliveryAddress2";
        internal static string DeliveryAddress3 { get; } = "deliveryAddress3";
        internal static string DeliveryAddress4 { get; } = "deliveryAddress4";
        internal static string Phone { get; } = "phone";
        internal static string Mobile { get; } = "mobile";
        internal static string Fax { get; } = "fax";
        internal static string EmailAddress { get; } = "emailAddress";
        internal static string Attention { get; } = "attention";
        internal static string BusinessNature { get; } = "businessNature";
        internal static string CreditTerm { get; } = "creditTerm";
        internal static string StatementType { get; } = "statementType";
        internal static string AgingOn { get; } = "agingOn";
        internal static string CreditLimit { get; } = "creditLimit";
        internal static string OverdueLimit { get; } = "overdueLimit";

    }




}

