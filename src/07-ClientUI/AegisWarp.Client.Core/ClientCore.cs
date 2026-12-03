using Autofac;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegisWarp.Client.Core;

public abstract class ViewModelBase : ObservableObject
{
}

public sealed class ClientCoreModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<ShellViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<DashboardViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<InspectorViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<ProfilesViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<SettingsViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<DiagnosticsViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<TrayViewModel>().AsSelf().SingleInstance();
    }
}
