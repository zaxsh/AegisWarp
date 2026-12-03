using Autofac;
using Autofac.Core;

namespace AegisWarp.Common.Installers;

public static class ModuleRegistrarExtensions
{
    public static ContainerBuilder RegisterAssemblyModule<TModule>(this ContainerBuilder builder)
        where TModule : IModule, new()
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.RegisterModule<TModule>();
        return builder;
    }
}
