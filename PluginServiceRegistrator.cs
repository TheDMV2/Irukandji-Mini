using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller; // Added for IServerApplicationHost
using Irukandji.Middleware;

namespace Irukandji;

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    // Updated signature to include IServerApplicationHost per 10.11.x API
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddTransient<IStartupFilter, StartupFilter>();
    }

    private class StartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return builder =>
            {
                builder.UseMiddleware<QualityRewriteMiddleware>();
                next(builder);
            };
        }
    }
}