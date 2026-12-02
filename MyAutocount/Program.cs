using System;
using System.Threading;
using Topshelf;
using Topshelf.HostConfigurators;

namespace GCR_autocount_api
{
    class Program
    {
        // Topshelf service-control verbs. Anything else in position 1 is the
        // legacy AutoCount login username (console mode).
        private static bool IsServiceVerb(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return false;
            if (arg.StartsWith("-") || arg.StartsWith("/")) return true;
            switch (arg.ToLowerInvariant())
            {
                case "help":
                case "install":
                case "uninstall":
                case "start":
                case "stop":
                case "restart":
                    return true;
                default:
                    return false;
            }
        }

        private static void ConfigureService(HostConfigurator x)
        {
            x.Service<MyService>(s =>
            {
                s.ConstructUsing(name => new MyService());
                s.WhenStarted((svc, control) => svc.Start());
                s.WhenStopped((svc, control) => svc.Stop());
            });
            x.SetServiceName(MyService.WindowsServiceName);
            x.SetDisplayName("GCR AutoCount API Server");
            x.SetDescription("REST API for AutoCount Accounting (sales, purchase, stock, GL, auto-updates from GitHub releases).");
            x.StartAutomaticallyDelayed();
            x.RunAsLocalSystem();
            x.EnableServiceRecovery(r =>
            {
                r.RestartService(1);
                r.RestartService(1);
                r.RestartService(1);
                r.SetResetPeriod(1);
            });
            x.OnException(ex => Utils.Log("Service host error: " + ex));
        }

        static void Main(string[] args)
        {
            // Service control (install/uninstall/start/stop/help) and the
            // non-interactive SCM launch both go through Topshelf.
            if ((args.Length > 0 && IsServiceVerb(args[0])) || !Environment.UserInteractive)
            {
                HostFactory.Run(ConfigureService);
                return;
            }

            // Legacy console mode: optional AutoCount login args.
            string username = args.Length > 0 ? args[0] : null;
            string password = args.Length > 1 ? args[1] : null;

            var service = new MyService();
            service.Start(username, password);

            Console.WriteLine("Server running. Press Ctrl+C to stop...");

            // Keep running until Ctrl+C
            var exitEvent = new ManualResetEvent(false);
            Console.CancelKeyPress += (sender, e) => { e.Cancel = true; exitEvent.Set(); };
            exitEvent.WaitOne();

            service.Stop();
        }
    }
}
