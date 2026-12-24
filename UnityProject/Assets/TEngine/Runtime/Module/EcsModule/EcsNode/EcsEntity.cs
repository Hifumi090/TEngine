using System;
using System.Collections.Generic;
using System.Linq;

namespace ECS
{
    /// <summary>
    /// 实体是树形节点的机制，父子节点具有包含的属性，同类节点具有独立分离的属性，能同时满足系统和组件的需求
    /// </summary>
    public class EcsEntity : EcsObject
    {
        public long Id { get; set; }
        public long InstanceId { get; set; }
        internal int TypeIndex { get; set; }
        public bool IsDisposed => InstanceId == 0;

        internal void ThrowIfDisposed()
        {
            if (IsDisposed) throw new ObjectDisposedException(GetType().Name);
        }
        public Dictionary<long, EcsEntity> Id2Children = new Dictionary<long, EcsEntity>();
        public Dictionary<Type, EcsComponent> Components { get; set; } = new Dictionary<Type, EcsComponent>();

        public EntityState<EcsEntity> EntityState { get; private set; }

        public EcsEntity Parent { get; set; }
        private bool _enabled = true;
        public bool Enable
        {
            get => _enabled;
            set
            {
                if (_enabled == value || IsDisposed) return;
                _enabled = value;
                foreach (var item in Components.Values.ToArray())
                {
                    if (IsDisposed || _enabled != value) return;
                    if (item.IsAttached) item.Enable = value;
                }
                if (!IsDisposed && _enabled == value)
                    EcsNode.DriveEntitySystems(this, value ? typeof(IEnable) : typeof(IDisable));
            }
        }

        // 父级可能在销毁回调中先行脱离，清理完成前仍需找到原节点。
        internal EcsNode OwnerNode { get; set; }
        public EcsNode EcsNode => this as EcsNode ?? OwnerNode;

        public T GetParent<T>() where T : EcsEntity
        {
            return (T)Parent;
        }

        public T As<T>() where T : EcsEntity
        {
            return (T)this;
        }

        public T AddChild<T>(Action<T> beforeAwake = null) where T : EcsEntity, new()
        {
            ThrowIfDisposed();
            return AddChild(EcsNode.NewEntityId(), beforeAwake);
        }

        public T AddChild<T>(long id, Action<T> beforeAwake = null) where T : EcsEntity, new()
        {
            return AttachChild(id, new T(), beforeAwake);
        }

        public EcsEntity AddChild(Type type, Action<EcsEntity> beforeAwake = null)
        {
            ThrowIfDisposed();
            return AddChild(EcsNode.NewEntityId(), type, beforeAwake);
        }

        public EcsEntity AddChild(long id, Type type, Action<EcsEntity> beforeAwake = null)
        {
            return AttachChild(id, (EcsEntity)Activator.CreateInstance(type), beforeAwake);
        }

        private T AttachChild<T>(long id, T entity, Action<T> beforeAwake) where T : EcsEntity
        {
            ThrowIfDisposed();
            var node = EcsNode;
            node.ThrowIfDisposed();
            if (entity is EcsNode || id == node.Id || node.AllEntities.ContainsKey(id))
            {
                throw new InvalidOperationException($"Invalid or duplicate child entity {id}.");
            }
            entity.Id = id;
            entity.InstanceId = node.NewInstanceId();

            entity.EntityState = new EntityState<EcsEntity>();
            entity.EntityState.SetEntity(entity);

            entity.Parent = this;
            entity.OwnerNode = node;
            Id2Children.Add(entity.Id, entity);
            node.AddEntity(entity);
            try
            {
                beforeAwake?.Invoke(entity);
                entity.ThrowIfDisposed();
                DriveAwake(entity);
                entity.ThrowIfDisposed();
                return entity;
            }
            catch (Exception error)
            {
                Rollback(entity, error);
                throw;
            }
        }

        public T GetChild<T>(long id) where T : EcsEntity, new()
        {
            Id2Children.TryGetValue(id, out var entity);
            return (T)entity;
        }

        public void RemoveChild(EcsEntity entity)
        {
            if (entity.Parent == this)
            {
                Destroy(entity);
            }
        }

        public T AddComponent<T>(Action<T> beforeAwake = null) where T : EcsComponent, new()
        {
            ThrowIfDisposed();
            var component = new T();
            component.Attach(this);
            Components.Add(typeof(T), component);
            EcsNode.MarkStructureChanged();
            try
            {
                beforeAwake?.Invoke(component);
                component.ThrowIfDetached();
                DriveAwake(component);
                component.ThrowIfDetached();
                EcsNode.DriveEntitySystems(this, typeof(IOnAddComponent), new object[] { this, component });
                component.ThrowIfDetached();
                return component;
            }
            catch (Exception error)
            {
                Rollback(component, error);
                throw;
            }
        }

        public void RemoveComponent<T>() where T : EcsComponent, new()
        {
            RemoveComponent(typeof(T));
        }

        public void RemoveComponent(Type type)
        {
            if (!Components.Remove(type, out var component))
            {
                return;
            }
            var node = EcsNode;
            node.MarkStructureChanged();
            var errors = new CleanupErrors();
            try
            {
                node.NotifyRemoval(this, component, ref errors);
            }
            finally
            {
                component.Entity = null;
            }
            errors.ThrowIfAny();
        }

        public T GetComponent<T>() where T : EcsComponent, new()
        {
            Components.TryGetValue(typeof(T), out var component);
            return component as T;
        }

        public bool TryGetComponent<T>(out T component) where T : EcsComponent, new()
        {
            Components.TryGetValue(typeof(T), out var component2);
            component = component2 as T;
            return component2 != null;
        }

        public void ComponentChange<T>() where T : EcsComponent, new()
        {
            var entity = this;
            var component = GetComponent<T>();
            if (component == null)
            {
                return;
            }
            entity.EcsNode.DriveComponentSystems(entity, component, typeof(IOnChange));
            if (!IsDisposed && component.IsAttached)
                entity.EcsNode.DriveEntitySystems(entity, typeof(IOnChange), new object[] { entity });
        }

        public void Change<T>(Action<T> changeAction) where T : EcsComponent, new()
        {
            if (IsDisposed || !TryGetComponent<T>(out var component)) return;
            changeAction?.Invoke(component);
            if (component.IsAttached) ComponentChange<T>();
        }

        private void DriveAwake(EcsEntity entity)
        {
            EcsNode.DriveEntitySystems(entity, typeof(IAwake));
        }

        private void DriveAwake<T>(T component) where T : EcsComponent, new()
        {
            EcsNode.DriveComponentSystems(this, component, typeof(IAwake));
        }

        public void Init()
        {
            ThrowIfDisposed();
            if (this is EcsNode node) DriveAwake(node);
            if (IsDisposed) return;
            var components = Components.Values.ToArray();
            DriveInit(components, typeof(IInit));
            if (!IsDisposed) DriveInit(components, typeof(IAfterInit));
        }

        private void DriveInit(EcsComponent[] components, Type drive)
        {
            foreach (var component in components)
            {
                if (IsDisposed) return;
                if (component.IsAttached) EcsNode.DriveComponentSystems(this, component, drive);
            }
            if (!IsDisposed) EcsNode.DriveEntitySystems(this, drive);
        }

        public void Dispatch<T>(Action<T> action) where T : IDispatch
        {
            var entity = this;
            if (entity == null || entity.IsDisposed)
            {
                return;
            }
            if (entity.EcsNode.EntityType2Systems.TryGetValue(typeof(EcsEntity), out var systems1))
            {
                foreach (var item in systems1)
                {
                    if (entity.IsDisposed) return;
                    if (item is T eventHandleSystem)
                    {
                        action.Invoke(eventHandleSystem);
                    }
                }
            }
            if (!entity.IsDisposed && entity.GetType() != typeof(EcsEntity) && entity.EcsNode.EntityType2Systems.TryGetValue(entity.GetType(), out var systems2))
            {
                foreach (var item in systems2)
                {
                    if (entity.IsDisposed) return;
                    if (item is T eventHandleSystem)
                    {
                        action.Invoke(eventHandleSystem);
                    }
                }
            }
        }
    }
}