using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nancy;
using Nancy.Hosting.Self;
using System.Net;
 
namespace GCR_autocount_api
{
    public class MyService
    {
        public const string WindowsServiceName = "GCR-AutoCount-API";

        NancyHost nancyHost;

        public bool Start(string username = null, string password = null)
        {
            try
            {
                Utils.RotateLog();
                Utils.StartDailyRotation();

                HostConfiguration hostConfigs = new HostConfiguration()
                {
                    UrlReservations = new UrlReservations() { CreateAutomatically = true }
                };

                // Credentials: explicit args win, then settings.json
                // (apiUsername/apiPassword — the only option in service mode,
                // which always starts argument-less), then built-in defaults.
                MySettings cfg = null;
                try { cfg = MySettings.GetMySettings(); } catch { }
                if (string.IsNullOrEmpty(username))
                    username = !string.IsNullOrEmpty(cfg?.apiUsername) ? cfg.apiUsername : "KENNY";
                if (string.IsNullOrEmpty(password))
                    password = !string.IsNullOrEmpty(cfg?.apiPassword) ? cfg.apiPassword : "1111";

                Auth.Init(username, password);

                SwaggerModule.PreloadSwaggerFiles();

                nancyHost = new NancyHost(hostConfigs, new Uri($"http://{Auth.ipAddress}:{Auth.port}"));
                nancyHost.Start();

                string version = Utils.AppVersion;
                Utils.Log($"GCR AutoCount API Server v{version}");
                Utils.Log($"Active project: {Auth.CurrentCompanyName} [{Auth.CurrentDatabaseName}]");
                Utils.Log($"DMF folder: {Auth.CurrentDmfFolder}");
                Utils.Log($"DMF files: {string.Join(", ", Auth.CurrentDmfFiles)}");
                Utils.Log("Service started");
                AutoUpdater.Start();
                Utils.Log($"Running on http://{Auth.ipAddress}:{Auth.port}");
                Utils.Log($"Swagger UI: http://{Auth.ipAddress}:{Auth.port}/swagger");

                return true;
            }
            catch (Exception ex)
            {
                Utils.Log($"Start error: {ex.Message}");
                return false;
            }
        }

        public bool Stop()
        {
            AutoUpdater.Stop();
            if (nancyHost != null)
            {
                nancyHost.Stop();
                Utils.Log("Service stopped");
            }
            return true;
        }
    }
}
