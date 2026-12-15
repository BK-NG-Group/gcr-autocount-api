using System;
using Nancy;
using static GCR_autocount_api.Utils;

namespace GCR_autocount_api.Doctypes.MasterData
{
    /// <summary>
    /// e-Invoice details of customers and suppliers (AutoCount's "Tax Entity": TIN, ID type and number,
    /// address, city, state code, country, phone, email, SST numbers). Read-only, from vTaxEntity.
    /// Debtor and Creditor records point to it through TaxEntityID (returned by Debtor/getAll).
    /// Used to build LHDN MyInvois e-Invoices outside AutoCount; nothing is written.
    /// </summary>
    public class TaxEntity : AuthenticatedModule
    {
        const string DoctypeName = "TaxEntity";
        const string DatabaseTable = "vTaxEntity";
        const string PrimaryKey = "TaxEntityID";

        AutoCount.Data.DBSetting dbSetting;
        AutoCount.Authentication.UserSession userSession;

        public TaxEntity()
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

            Get($"/{DoctypeName}/getSingle/{{id}}", args =>
            {
                try
                {
                    return Sql.GetSingleFromSql(userSession, DatabaseTable, PrimaryKey, args.id);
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
