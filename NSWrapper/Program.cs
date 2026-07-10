using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSWrapper;

namespace WrapperService
{
    public class Program
    {
        public static void Main(string[] args)
        {
            Host.CreateDefaultBuilder(args)
                .UseWindowsService() // SCM integration only
                .ConfigureServices((hostContext, services) =>
                {
                    services.AddHostedService<Worker>();
                })
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders(); // remove console/Kestrel defaults
                    logging.AddEventLog(settings =>
                    {
                        settings.SourceName = "WrapperService";
                    });
                })
                .Build()
                .Run();
        }
    }
}
