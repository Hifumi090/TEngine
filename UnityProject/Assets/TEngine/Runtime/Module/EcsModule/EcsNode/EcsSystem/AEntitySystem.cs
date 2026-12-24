using System;

namespace ECS
{
    internal interface IFrameSystem
    {
        Action<EcsEntity> BindFrame(bool fixedStep);
    }

    public abstract class AEntitySystem<TEntity> : IEcsEntitySystem, IFrameSystem where TEntity : EcsEntity
    {
        public Type EntityType { get => typeof(TEntity); }

        // 注册时绑定一次，帧循环不再反复判断驱动类型。
        Action<EcsEntity> IFrameSystem.BindFrame(bool fixedStep)
        {
            if (fixedStep)
            {
                var fixedSystem = (IFixedUpdate<TEntity>)this;
                return entity => fixedSystem.FixedUpdate((TEntity)entity);
            }
            var system = (IUpdate<TEntity>)this;
            return entity => system.Update((TEntity)entity);
        }
    }
}
