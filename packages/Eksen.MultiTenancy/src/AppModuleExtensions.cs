using Eksen.Core;

namespace Eksen.MultiTenancy;

public static class AppModuleExtensions
{
    static AppModuleExtensions()
    {
        AppModuleRegistry.Register(AppModules.MultiTenancy);
    }

    extension(AppModules)
    {
        public static string MultiTenancy
        {
            get { return AppModules.Eksen + ".MultiTenancy"; }
        }
    }
}
