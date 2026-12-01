using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nancy;
using static GCR_autocount_api.Utils;

namespace GCR_autocount_api.Doctypes.GL
{
    /// <summary>
    /// READ-ONLY ledger movement aggregated straight from GL postings (GLDTL),
    /// so every source is covered: invoices, debit/credit notes, Cash Book,
    /// journals, opening balances. Amounts are home-currency (HomeDR/HomeCR).
    /// GET /GL/getMovement?fromDate=01-01-2025&toDate=31-12-2025&groupBy=month,project,dept
    /// </summary>
    public class GL : AuthenticatedModule
    {
        const string DoctypeName = "GL";

        AutoCount.Data.DBSetting dbSetting;
        AutoCount.Authentication.UserSession userSession;

        public GL()
        {
            dbSetting = Auth.dbSetting;
            userSession = Auth.userSession;
            Run();
        }

        private void Run()
        {
            Get($"/{DoctypeName}/getMovement", _ =>
            {
                try
                {
                    return GetMovement(this.Request);
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
                }
            });

            Get($"/{DoctypeName}/getEntries", _ =>
            {
                try
                {
                    return GetEntries(this.Request);
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
                }
            });
        }

        private string GetMovement(Request request)
        {
            string dbName = userSession.DBSetting.DBName;

            DateTime from = new DateTime(1900, 1, 1);
            DateTime to = DateTime.Today;
            if (request.Query.fromDate != null && !string.IsNullOrEmpty((string)request.Query.fromDate))
            {
                try { from = DateStringToDateTime((string)request.Query.fromDate); }
                catch { throw new Exception("Invalid fromDate, expected dd-MM-yyyy"); }
            }
            if (request.Query.toDate != null && !string.IsNullOrEmpty((string)request.Query.toDate))
            {
                try { to = DateStringToDateTime((string)request.Query.toDate); }
                catch { throw new Exception("Invalid toDate, expected dd-MM-yyyy"); }
            }

            var dims = new List<string>();
            string groupBy = request.Query.groupBy != null ? ((string)request.Query.groupBy).ToLower() : "month";
            foreach (string part in groupBy.Split(','))
            {
                string p = part.Trim();
                if ((p == "month" || p == "project" || p == "dept") && !dims.Contains(p))
                    dims.Add(p);
            }
            if (dims.Count == 0) dims.Add("month");

            string monthSel = dims.Contains("month") ? "CONVERT(varchar(7), g.TransDate, 120) AS [Month], " : "'ALL' AS [Month], ";
            string projSel = dims.Contains("project") ? "g.ProjNo AS ProjNo, " : "'ALL' AS ProjNo, ";
            string deptSel = dims.Contains("dept") ? "g.DeptNo AS DeptNo, " : "'ALL' AS DeptNo, ";

            string monthGrp = dims.Contains("month") ? ", CONVERT(varchar(7), g.TransDate, 120)" : "";
            string projGrp = dims.Contains("project") ? ", g.ProjNo" : "";
            string deptGrp = dims.Contains("dept") ? ", g.DeptNo" : "";

            string query = "SELECT g.AccNo, MAX(m.Description) AS AccDesc, MAX(m.AccType) AS AccType, " +
                monthSel + projSel + deptSel +
                "SUM(g.HomeDR) AS Debit, SUM(g.HomeCR) AS Credit " +
                "FROM [" + dbName + "].[dbo].[GLDTL] g " +
                "LEFT JOIN [" + dbName + "].[dbo].[GLMast] m ON m.AccNo = g.AccNo " +
                "WHERE g.TransDate >= @from AND g.TransDate < DATEADD(day, 1, @to) " +
                "GROUP BY g.AccNo" + monthGrp + projGrp + deptGrp + " " +
                "ORDER BY g.AccNo" + monthGrp + projGrp + deptGrp;

            return Sql.RunSqlQuery(userSession, query, new object[]
            {
                new SqlParameter("from", from),
                new SqlParameter("to", to)
            });
        }

        /// <summary>
        /// Individual ledger entries straight from GLDTL (same table and date
        /// filter as getMovement, so HomeDR/HomeCR totals agree to the sen).
        /// DocNo comes from RefNo1 (AutoCount stores the source document number
        /// there, e.g. IV-26-06-00001, P/OR-26-11-001); cheque numbers from RefNo2.
        /// GET /GL/getEntries?accNo=310-1000&fromDate=01-11-2026&toDate=30-11-2026&projNo=SB&$top=500&$skip=0
        /// </summary>
        private string GetEntries(Request request)
        {
            string dbName = userSession.DBSetting.DBName;

            string accParam = request.Query.accNo != null ? (string)request.Query.accNo : null;
            if (string.IsNullOrWhiteSpace(accParam))
                throw new Exception("accNo query parameter required (one account, or several separated by commas, e.g. accNo=310-1000 or accNo=310-1000,320-0000)");
            var accNos = accParam.Split(',')
                .Select(a => a.Trim())
                .Where(a => !string.IsNullOrEmpty(a))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (accNos.Count == 0)
                throw new Exception("accNo query parameter required (one account, or several separated by commas, e.g. accNo=310-1000 or accNo=310-1000,320-0000)");

            DateTime from = new DateTime(1900, 1, 1);
            DateTime to = DateTime.Today;
            if (request.Query.fromDate != null && !string.IsNullOrEmpty((string)request.Query.fromDate))
            {
                try { from = DateStringToDateTime((string)request.Query.fromDate); }
                catch { throw new Exception("Invalid fromDate, expected dd-MM-yyyy"); }
            }
            if (request.Query.toDate != null && !string.IsNullOrEmpty((string)request.Query.toDate))
            {
                try { to = DateStringToDateTime((string)request.Query.toDate); }
                catch { throw new Exception("Invalid toDate, expected dd-MM-yyyy"); }
            }

            string projNo = request.Query.projNo != null ? ((string)request.Query.projNo).Trim() : null;

            int top = 500;
            if (request.Query["$top"] != null && !string.IsNullOrEmpty((string)request.Query["$top"]))
            {
                if (!int.TryParse((string)request.Query["$top"], out top) || top <= 0)
                    throw new Exception("Invalid $top, expected a positive integer (max 1000)");
                top = Math.Min(top, 1000);
            }
            int skip = 0;
            if (request.Query["$skip"] != null && !string.IsNullOrEmpty((string)request.Query["$skip"]))
            {
                if (!int.TryParse((string)request.Query["$skip"], out skip) || skip < 0)
                    throw new Exception("Invalid $skip, expected 0 or a positive integer");
            }

            var accPlaceholders = new List<string>();
            var sqlParams = new List<object>
            {
                new SqlParameter("from", from),
                new SqlParameter("to", to)
            };
            for (int i = 0; i < accNos.Count; i++)
            {
                accPlaceholders.Add("@acc" + i);
                sqlParams.Add(new SqlParameter("acc" + i, accNos[i]));
            }
            string projFilter = "";
            if (!string.IsNullOrEmpty(projNo))
            {
                projFilter = "AND g.ProjNo = @proj ";
                sqlParams.Add(new SqlParameter("proj", projNo));
            }
            sqlParams.Add(new SqlParameter("skip", skip));
            sqlParams.Add(new SqlParameter("top", top));

            string query = "SELECT CONVERT(varchar(10), g.TransDate, 105) AS TransDate, " +
                "g.AccNo, m.Description AS AccDesc, g.SourceType, " +
                "g.RefNo1 AS DocNo, g.Description AS Description, g.RefNo2 AS RefNo, " +
                "g.ProjNo, g.DeptNo, g.HomeDR, g.HomeCR " +
                "FROM [" + dbName + "].[dbo].[GLDTL] g " +
                "LEFT JOIN [" + dbName + "].[dbo].[GLMast] m ON m.AccNo = g.AccNo " +
                "WHERE g.AccNo IN (" + string.Join(", ", accPlaceholders) + ") " +
                "AND g.TransDate >= @from AND g.TransDate < DATEADD(day, 1, @to) " +
                projFilter +
                "ORDER BY g.TransDate, g.GLDtlKey " +
                "OFFSET @skip ROWS FETCH NEXT @top ROWS ONLY";

            return Sql.RunSqlQuery(userSession, query, sqlParams.ToArray());
        }
    }
}
