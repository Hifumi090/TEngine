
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
        private bool _enabled;
        internal bool IsAttached => Entity != null && Entity.Components.TryGetValue(GetType(), out var current)
            && ReferenceEquals(this, current);

        internal void Attach(EcsEntity entity)
        {
            Entity = entity;
            _enabled = entity.Enable;
        }

        internal void ThrowIfDetached()
        {
            if (!IsAttached || Entity.IsDisposed) throw new ObjectDisposedException(GetType().Name);
        }

        public bool Enable
        {
            get => _enabled;
            set
            {
                if (_enabled == value || !IsAttached || Entity.IsDisposed) return;
                _enabled = value;
                Entity.EcsNode.DriveComponentSystems(Entity, this, value ? typeof(IEnable) : typeof(IDisable));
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
                if (entity.IsDisposed || !IsAttached) return;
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