using AegisWarp.EntityMapping.Contracts;
using Autofac;

namespace AegisWarp.EntityMapping;

public sealed class EntityMapper(IComponentContext context) : IEntityMapper
{
    public TRight Map<TLeft, TRight>(TLeft leftEntity)
    {
        var mapper = context.Resolve<IMapper<TLeft, TRight>>();
        return mapper.Map(leftEntity);
    }
}

public sealed class EntityMappingModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<EntityMapper>().As<IEntityMapper>().SingleInstance();
    }
}
