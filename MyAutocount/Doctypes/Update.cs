using System;
using Nancy;
using Newtonsoft.Json;
using static GCR_autocount_api.Utils;

namespace GCR_autocount_api.Doctypes
{
    /// <summary>
    /// Self-update from GitHub releases. Status is always safe to read; the
    /// check call only downloads + restarts when apply=true AND autoUpdate is
    /// enabled in settings.json (missing = enabled; "autoUpdate": false opts out).
    /// </summary>
    public class Update : AuthenticatedModule
    {
        const string DoctypeName = "Update";

        AutoCount.Data.DBSetting dbSetting;
        AutoCount.Authentication.UserSession userSession;

        public Update()
        {
            dbSetting = Auth.dbSetting;
            userSession = Auth.userSession;
            Run();
        }

        private void Run()
        {
            Get($"/{DoctypeName}/status", _ =>
            {
                try
                {
                    return Response.AsJson(AutoUpdater.GetStatus());
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
                }
            });

            Post($"/{DoctypeName}/check", _ =>
            {
                try
                {
                    bool apply = false;
                    try
                    {
                        if (this.Request.Query.apply != null)
                            bool.TryParse((string)this.Request.Query.apply, out apply);
                    }
                    catch { }
                    try
                    {
                        dynamic body = Utils.ParseRequest(this.Request);
                        if (body != null && body.apply != null)
                            apply = bool.Parse(body.apply.ToString());
                    }
                    catch { }
                    var result = AutoUpdater.CheckNow(apply);
                    return Response.AsJson(result);
                }
                catch (Exception ex)
                {
                    Log(ex.ToString());
                    return Utils.ToErrorResponse(ex);
                }
            });
        }
    }
}
