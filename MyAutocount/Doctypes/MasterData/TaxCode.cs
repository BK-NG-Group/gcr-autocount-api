using System;
using Nancy;
using static GCR_autocount_api.Utils;

namespace GCR_autocount_api.Doctypes.MasterData
{
    /// <summary>
    /// Sales / purchase tax codes (SST/GST). Read-only, from vTaxCode
    /// (TaxCode, TaxCodeDescription, TaxRate, TaxAccNo, GovtTaxCode...).
    /// Use to discover which code means "no tax" in THIS book
    /// (books differ: some have NS/OS/ES 0% codes, some rely on NULL).
    /// </summary>
    public class TaxCode : AuthenticatedModule
    {
        const string DoctypeName = "TaxCode";
        const string DatabaseTable = "vTaxCode";
        const string PrimaryKey = "TaxCode";

        AutoCount.Data.DBSetting dbSetting;
        AutoCount.Authentication.UserSession userSession;

        public TaxCode()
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

            Get($"/{DoctypeName}/getSingle/{{code}}", args =>
            {
                try
                {
                    return Sql.GetSingleFromSql(userSession, DatabaseTable, PrimaryKey, args.code);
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
                    Response response = ex.Message;
                    response.StatusCode = HttpStatusCode.InternalServerError;
                    return response;
                }
            });
        }
    }
}
