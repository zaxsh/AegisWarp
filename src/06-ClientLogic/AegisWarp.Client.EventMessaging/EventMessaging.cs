using Autofac;
using Autofac.Core;
using Autofac.Core.Registration;
using Autofac.Core.Resolving.Pipeline;
using CommunityToolkit.Mvvm.Messaging;

namespace AegisWarp.Client.EventMessaging;

public interface IEventMessageReceiver
{
}

public interface IEventMessageReceiver<in TMessage> : IEventMessageReceiver, IRecipient<TMessage>
    where TMessage : class
{
}

public interface IEventMessageSender
{
    void Send<TMessage>(TMessage message) where TMessage : class;
}

public sealed class EventMessageSender(IMessenger messenger) : IEventMessageSender
{
    public void Send<TMessage>(TMessage message) where TMessage : class => messenger.Send(message);
}

public sealed class EventMessageReceiverActivationModule : Module
{
    protected override void AttachToComponentRegistration(
        IComponentRegistryBuilder componentRegistry,
        IComponentRegistration registration)
    {
        if (!typeof(IEventMessageReceiver).IsAssignableFrom(registration.Activator.LimitType))
        {
            return;
        }

        registration.PipelineBuilding += (_, pipeline) =>
        {
            pipeline.Use(PipelinePhase.Activation, (context, next) =>
            {
                next(context);
                if (context.Instance is IEventMessageReceiver receiver)
                {
                    var messenger = context.Resolve<IMessenger>();
                    messenger.RegisterAll(receiver);
                }
            });
        };
    }
}

public sealed class EventMessagingModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<WeakReferenceMessenger>().As<IMessenger>().SingleInstance();
        builder.RegisterType<EventMessageSender>().As<IEventMessageSender>().SingleInstance();
        builder.RegisterModule<EventMessageReceiverActivationModule>();
    }
}
