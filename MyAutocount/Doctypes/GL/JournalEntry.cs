using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nancy;
using Nancy.Extensions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static GCR_autocount_api.Utils;

namespace GCR_autocount_api.Doctypes.GL
{
    public class JournalEntry : AuthenticatedModule
    {
        const string DoctypeName = "JournalEntry";
        const string PrimaryKey = "DocNo";

        const string DatabaseTable = "vJournalEntry";
        const string DetailTable = "vJournalEntryDetail";

        AutoCount.Data.DBSetting dbSetting;
        AutoCount.Authentication.UserSession userSession;

        public JournalEntry()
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
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }
            });

            Get($"/{DoctypeName}/getSingle/{{docNo}}", args =>
            {
                try
                {
                    Response response = Sql.GetSingleFromSql(userSession, DatabaseTable, PrimaryKey, args.docNo);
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

            Get($"/{DoctypeName}/getDetail/{{docNo}}", args => {
                try
                {
                    Response response = Sql.GetSingleDetailFromSql(userSession, DatabaseTable, DetailTable, args.docNo);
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
                    return Add(jsonData);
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

        /// <summary>
        /// Reads an optional text field (null when missing or blank).
        /// </summary>
        private static string Opt(dynamic data, string name)
        {
            try
            {
                JObject o = data as JObject;
                if (o == null || !o.ContainsKey(name) || o[name] == null || o[name].Type == JTokenType.Null) return null;
                string s = o[name].ToString();
                return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            }
            catch { return null; }
        }

        private static decimal Money(dynamic line, string name)
        {
            string s = Opt(line, name);
            if (s == null) return 0m;
            decimal v = decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
            if (v < 0) throw new ArgumentException($"{name} cannot be negative");
            return Math.Round(v, 2);
        }

        /// <summary>
        /// Checks the journal BEFORE anything is created: a date, at least two lines, each line a debit OR a
        /// credit, and debits equal to credits. Throws ArgumentException with a plain reason.
        /// </summary>
        private static void Validate(dynamic data)
        {
            if (Opt(data, JournalEntryConstants.DocDate) == null)
                throw new ArgumentException("docDate is required (dd-MM-yyyy)");
            JArray lines = data[JournalEntryConstants.DetailList] as JArray;
            if (lines == null || lines.Count < 2)
                throw new ArgumentException("detailList needs at least two lines");
            decimal dr = 0m, cr = 0m;
            int i = 0;
            foreach (dynamic line in lines)
            {
                i++;
                if (Opt(line, JournalEntryConstants.AccNo) == null)
                    throw new ArgumentException($"line {i}: accNo is required");
                decimal d = Money(line, JournalEntryConstants.Debit), c = Money(line, JournalEntryConstants.Credit);
                if ((d > 0) == (c > 0))
                    throw new ArgumentException($"line {i}: give a debit OR a credit (one of them above zero)");
                dr += d;
                cr += c;
            }
            if (dr != cr)
                throw new ArgumentException($"debits ({dr:0.00}) do not equal credits ({cr:0.00}); nothing was saved");
        }

        private object Add(dynamic data)
        {
            try
            {
                Validate(data);
            }
            catch (ArgumentException ex)
            {
                Log($"{DoctypeName} add refused: {ex.Message}");
                Response refused = Response.AsJson(new { success = false, message = ex.Message });
                refused.StatusCode = HttpStatusCode.BadRequest;
                return refused;
            }

            if (Auth.Login(userSession))
            {
                AutoCount.GL.JournalEntry.JournalEntryCommand cmd =
                    AutoCount.GL.JournalEntry.JournalEntryCommand.Create(userSession, userSession.DBSetting);
                AutoCount.GL.JournalEntry.JournalEntry doc = cmd.AddNew();

                string docNo = Opt(data, JournalEntryConstants.DocNo);
                if (docNo != null)
                    doc.DocNo = docNo;                                   // omitted: AutoCount numbers it
                string format = Opt(data, JournalEntryConstants.DocNoFormatName);
                if (format != null)
                    doc.DocNoFormatName = format;
                doc.DocDate = DateStringToDateTime(Opt(data, JournalEntryConstants.DocDate));
                string description = Opt(data, JournalEntryConstants.Description);
                if (description != null)
                    doc.Description = description;

                foreach (dynamic line in (JArray)data[JournalEntryConstants.DetailList])
                {
                    AutoCount.GL.JournalEntry.JournalEntryDetail detail = doc.AddDetail();
                    detail.AccNo = Opt(line, JournalEntryConstants.AccNo);
                    // Setting AccNo may fill in the account's default tax code (as on Cash Book, 1.0.13):
                    // a journal line carries no tax unless one is sent.
                    detail.TaxCode = Opt(line, JournalEntryConstants.TaxCode);
                    string lineDesc = Opt(line, JournalEntryConstants.Description);
                    if (lineDesc != null)
                        detail.Description = lineDesc;
                    string proj = Opt(line, JournalEntryConstants.ProjNo) ?? Opt(line, "project");
                    if (proj != null)
                        detail.ProjNo = proj;                            // branch P&L, as on Cash Book
                    string dept = Opt(line, JournalEntryConstants.DeptNo) ?? Opt(line, "department");
                    if (dept != null)
                        detail.DeptNo = dept;
                    detail.DR = Money(line, JournalEntryConstants.Debit);
                    detail.CR = Money(line, JournalEntryConstants.Credit);
                }

                doc.Save();
                Log($"{DoctypeName} added: {doc.DocNo}");

                return Response.AsJson(new { success = true, docNo = doc.DocNo, message = $"{DoctypeName} added: {doc.DocNo}" });
            }
            Log($"{DoctypeName} add error: Login failed");
            return Response.AsJson(new { success = false, message = $"{DoctypeName} add error: Login failed" });
        }

        private string Edit(dynamic data)
        {
            if (Auth.Login(userSession))
            {
                string docNo = data[JournalEntryConstants.DocNo];

                AutoCount.GL.JournalEntry.JournalEntryCommand cmd =
                    AutoCount.GL.JournalEntry.JournalEntryCommand.Create(userSession, userSession.DBSetting);
                AutoCount.GL.JournalEntry.JournalEntry doc = cmd.Edit(docNo);

                doc.DocDate = DateStringToDateTime(data[JournalEntryConstants.DocDate].ToString());
                if (((JObject)data).ContainsKey(JournalEntryConstants.Description) && data[JournalEntryConstants.Description] != null) doc.Description = data[JournalEntryConstants.Description];

                dynamic detailList = data[JournalEntryConstants.DetailList];

                doc.ClearDetails();

                foreach (dynamic detailObject in detailList)
                {
                    AutoCount.GL.JournalEntry.JournalEntryDetail detail = doc.AddDetail();
                    detail.AccNo = detailObject[JournalEntryConstants.AccNo].ToString();
                    if (((JObject)detailObject).ContainsKey(JournalEntryConstants.Description) && detailObject[JournalEntryConstants.Description] != null) detail.Description = detailObject[JournalEntryConstants.Description].ToString();
                    detail.DR = decimal.Parse(detailObject[JournalEntryConstants.Debit].ToString());
                    detail.CR = decimal.Parse(detailObject[JournalEntryConstants.Credit].ToString());
                }

                doc.Save();
                Log($"{DoctypeName} edited: {docNo}");

                return $"{DoctypeName} edited: {docNo}";
            }
            Log($"{DoctypeName} edit error: Login failed");
            return $"{DoctypeName} edit error: Login failed";
        }

        private string Delete(string docNo)
        {
            if (Auth.Login(userSession))
            {
                AutoCount.GL.JournalEntry.JournalEntryCommand cmd =
                    AutoCount.GL.JournalEntry.JournalEntryCommand.Create(userSession, userSession.DBSetting);

                cmd.Delete(docNo);
                Log($"{DoctypeName} deleted: {docNo}");

                return $"{DoctypeName} deleted: {docNo}";
            }
            Log($"{DoctypeName} delete error: Login failed");
            return $"{DoctypeName} delete error: Login failed";
        }
    }

    internal static class JournalEntryConstants
    {
        internal static string DocNo { get; } = "docNo";
        internal static string DocDate { get; } = "docDate";
        internal static string Description { get; } = "description";
        internal static string DetailList { get; } = "detailList";
        internal static string AccNo { get; } = "accNo";
        internal static string Debit { get; } = "debit";
        internal static string Credit { get; } = "credit";
        internal static string DocNoFormatName { get; } = "docNoFormatName";
        internal static string ProjNo { get; } = "projNo";
        internal static string DeptNo { get; } = "deptNo";
        internal static string TaxCode { get; } = "taxCode";
    }
}
