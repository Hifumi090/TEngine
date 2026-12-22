using System;

namespace ECS
{
    internal interface IFrameSystem
    {
        void RunFrame(EcsEntity entity, bool fixedStep);
    }

    public abstract class AEntitySystem<TEntity> : IEcsEntitySystem, IFrameSystem where TEntity : EcsEntity
    {
        public Type EntityType { get => typeof(TEntity); }

        // 由注册表选定对应的驱动，避免在每个实体的每一帧通过反射分配参数数组。
        void IFrameSystem.RunFrame(EcsEntity entity, bool fixedStep)
        {
            if (fixedStep)
            {
                ((IFixedUpdate<TEntity>)this).FixedUpdate((TEntity)entity);
            }
            else
            {
                ((IUpdate<TEntity>)this).Update((TEntity)entity);
            }
        }
    }
}
