namespace AegisWarp.EntityMapping.Contracts;

public interface IMapper<in TLeft, out TRight>
{
    TRight Map(TLeft leftEntity);
}

public interface IEntityMapper
{
    TRight Map<TLeft, TRight>(TLeft leftEntity);
}
