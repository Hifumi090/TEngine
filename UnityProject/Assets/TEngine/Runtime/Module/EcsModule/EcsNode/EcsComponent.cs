
using System;
using System.Collections.Generic;

namespace ECS
{
    public interface IEcsComponent
    {

    }

    /// <summary>
    /// 组件是分离组合的机制，各个组件平级且分离
    /// </summary>
    public class EcsComponent : EcsObject, IEcsComponent
    {
        public EcsEntity Entity { get; set; }
        private bool enable;
        public bool Enable
        {
            get { return enable; }
            set
            {
                if (enable != value)
                {
                    if (!enable && value)
                    {
                        enable = value;
                        Entity.EcsNode.DriveComponentSystems(Entity, this, typeof(IEnable));
                    }
                    if (enable && !value)
                    {
                        enable = value;
                        Entity.EcsNode.DriveComponentSystems(Entity, this, typeof(IDisable));
                    }
                }
            }
        }

        public void Dispatch<T>(Action<T> action) where T : IDispatch
        {
            var entity = this.Entity;
            if (entity == null || entity.IsDisposed)
            {
                return;
            }
            foreach (var system in entity.EcsNode.AllSystems.Values)
            {
                if (system is T handler && system is IEcsComponentSystem componentSystem &&
                    componentSystem.EntityType.IsInstanceOfType(entity) &&
                    componentSystem.ComponentType.IsInstanceOfType(this))
                {
                    action(handler);
                }
            }
        }
    }

    public class EcsComponent<T> : EcsComponent where T : EcsEntity
    {
        public new T Entity => (T)base.Entity;
    }
}