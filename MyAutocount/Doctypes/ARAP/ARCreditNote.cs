using System;
using System.Data.SqlClient;
using Nancy;
using static GCR_autocount_api.Utils;

namespace GCR_autocount_api.Doctypes.ARAP
{
    /// <summary>
    /// A/R credit notes (Accounts Receivable > Credit Note) with knock-off against the invoice they reduce.
    /// Written like Receipt.cs (ARPayment) and the SalesInvoice add fix: AutoCount numbers it when docNo is
    /// omitted, SST code per line (null/"" = no tax), JSON answer {success, docNo, message}, nothing saved unless
    /// every check passes.
    /// API: AutoCount.ARAP.ARCN.ARCNDataAccess (NuGet AutoCount2.Accounting).
    /// </summary>
    public class ARCreditNote : AuthenticatedModule
    {
        const string DoctypeName = "ARCreditNote";
        const string PrimaryKey = "DocNo";
        const string DatabaseTable = "ARCN";

        AutoCount.Data.DBSetting dbSetting;
        AutoCount.Authentication.UserSession userSession;

        public ARCreditNote()
        {
            dbSetting = Auth.dbSetting;
            userSession = Auth.userSession;
            Run();
        }

        private void Run()
        {
            Get($"/{DoctypeName}/getAll", _ =>
            {
                try
                {
                    return Sql.GetAllFromSql(userSession, DatabaseTable, this.Request);
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
                }
            });

            // ?docNo= because AutoCount's numbers may contain '/'
            Get($"/{DoctypeName}/getSingle", _ =>
            {
                try
                {
                    string docNo = this.Request.Query["docNo"];
                    if (string.IsNullOrEmpty(docNo))
                        return Bad("docNo is required.");
                    return Sql.GetSingleFromSql(userSession, DatabaseTable, PrimaryKey, docNo);
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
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
                    return Utils.ToErrorResponse(ex);
                }
            });

            Post($"/{DoctypeName}/add", args =>
            {
                try
                {
                    dynamic jsonData = Utils.ParseRequest(this.Request);
                    return Add(jsonData);
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
                }
            });
        }

        private static string MapDocType(string docType)
        {
            if (string.IsNullOrEmpty(docType)) return AutoCount.Document.DocumentType.ARInvoice;
            string t = docType.Trim().ToUpper();
            if (t == "DN" || t == "RD") return AutoCount.Document.DocumentType.ARDN;
            if (t == "RI" || t == "IV" || t == "INVOICE") return AutoCount.Document.DocumentType.ARInvoice;
            return t;
        }

        private static string Text(dynamic v)
        {
            return v == null ? null : v.ToString();
        }

        private Response Bad(string message)
        {
            var response = (Response)Response.AsJson(new { success = false, message = message + " Nothing was saved." });
            response.StatusCode = HttpStatusCode.BadRequest;
            return response;
        }

        private object Add(dynamic data)
        {
            // checks first: nothing is saved unless all pass
            if (data.debtorCode == null || string.IsNullOrWhiteSpace(data.debtorCode.ToString()))
                return Bad("debtorCode is required.");
            if (data.date == null)
                return Bad("date (dd-MM-yyyy) is required.");
            if (data.detailList == null)
                return Bad("detailList is required (accNo, description, amount, taxCode per line).");
            decimal lines = 0;
            foreach (dynamic d in data.detailList)
            {
                if (d.accNo == null || string.IsNullOrWhiteSpace(d.accNo.ToString()))
                    return Bad("every line needs accNo.");
                decimal a = decimal.Parse(d.amount.ToString());
                if (a <= 0)
                    return Bad("every line needs an amount above zero.");
                lines += a;
            }
            if (lines <= 0)
                return Bad("at least one line is required.");

            if (!Auth.Login(userSession))
            {
                Log($"{DoctypeName} add error: Login failed");
                return Response.AsJson(new { success = false, message = $"{DoctypeName} add error: Login failed" });
            }
            try
            {
                AutoCount.ARAP.ARCN.ARCNDataAccess cmd =
                    AutoCount.ARAP.ARCN.ARCNDataAccess.Create(userSession, userSession.DBSetting);
                AutoCount.ARAP.ARCN.ARCNEntity doc = cmd.NewARCN();

                doc.DebtorCode = data.debtorCode.ToString();
                doc.DocDate = DateStringToDateTime(data.date.ToString());
                if (data.docNo != null && !string.IsNullOrEmpty(data.docNo.ToString()))
                    doc.DocNo = data.docNo.ToString();            // omitted = AutoCount numbers it
                if (data.docNoFormatName != null && !string.IsNullOrEmpty(data.docNoFormatName.ToString()))
                    doc.DocNoFormatName = data.docNoFormatName.ToString();
                if (data.description != null)
                    doc.Description = data.description.ToString();
                if (data.note != null)
                    doc.Note = data.note.ToString();

                foreach (dynamic d in data.detailList)
                {
                    AutoCount.ARAP.ARCN.ARCNDTLEntity dtl = doc.NewDetail();
                    dtl.AccNo = d.accNo.ToString();
                    if (d.description != null)
                        dtl.Description = d.description.ToString();
                    string projNo = Text(d.projNo) ?? Text(d.project);
                    if (!string.IsNullOrEmpty(projNo))
                        dtl.ProjNo = projNo;
                    string deptNo = Text(d.deptNo) ?? Text(d.department);
                    if (!string.IsNullOrEmpty(deptNo))
                        dtl.DeptNo = deptNo;
                    // Setting AccNo may fill the account's default tax code (as in Cash Book): set it explicitly,
                    // null or "" = no tax.
                    string taxCode = Text(d.taxCode);
                    dtl.TaxCode = string.IsNullOrEmpty(taxCode) ? null : taxCode;
                    dtl.Amount = decimal.Parse(d.amount.ToString());
                }

                if (data.knockOff != null)
                {
                    foreach (dynamic k in data.knockOff)
                    {
                        string docType = MapDocType(Text(k.docType));
                        decimal amount = decimal.Parse(k.amount.ToString());
                        doc.KnockOff(docType, k.docNo.ToString(), amount);
                    }
                }

                cmd.SaveARCN(doc, userSession.LoginUserID);
                Log($"{DoctypeName} added: {doc.DocNo}");
                return Response.AsJson(new { success = true, docNo = doc.DocNo, message = $"{DoctypeName} added: {doc.DocNo}" });
            }
            catch (Exception ex)
            {
                Log($"{DoctypeName} add error: {ex.Message}");
                throw;
            }
        }
    }
}
