using System;
using System.Collections.Generic;

namespace ECS
{
    /// <summary>
    /// 实体是树形节点的机制，父子节点具有包含的属性，同类节点具有独立分离的属性，能同时满足系统和组件的需求
    /// </summary>
    public class EcsEntity : EcsObject
    {
        public long Id { get; set; }
        public long InstanceId { get; set; }
        //public long UniqueId { get; set; }
        public bool IsDisposed
        {
            get
            {
                return InstanceId == 0;
            }
        }
        public Dictionary<long, EcsEntity> Id2Children = new Dictionary<long, EcsEntity>();
        public Dictionary<Type, EcsComponent> Components { get; set; } = new Dictionary<Type, EcsComponent>();

        public EntityState<EcsEntity> EntityState { get; private set; }

        public EcsEntity Parent { get; set; }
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
                        foreach (var item in Components.Values)
                        {
                            item.Enable = value;
                        }
                        EcsNode.DriveEntitySystems(this, typeof(IEnable));
                    }
                    if (enable && !value)
                    {
                        enable = value;
                        foreach (var item in Components.Values)
                        {
                            item.Enable = value;
                        }
                        EcsNode.DriveEntitySystems(this, typeof(IDisable));
                    }
                }
            }
        }

        public EcsNode EcsNode
        {
            get
            {
                if (this is EcsNode node)
                    return node;
                return Parent.EcsNode;
            }
        }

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
            if (IsDisposed) throw new ObjectDisposedException(GetType().Name);
            return AddChild(EcsNode.NewEntityId(), beforeAwake);
        }

        public T AddChild<T>(long id, Action<T> beforeAwake = null) where T : EcsEntity, new()
        {
            return AttachChild(id, new T(), beforeAwake);
        }

        public EcsEntity AddChild(Type type, Action<EcsEntity> beforeAwake = null)
        {
            if (IsDisposed) throw new ObjectDisposedException(GetType().Name);
            return AddChild(EcsNode.NewEntityId(), type, beforeAwake);
        }

        public EcsEntity AddChild(long id, Type type, Action<EcsEntity> beforeAwake = null)
        {
            return AttachChild(id, (EcsEntity)Activator.CreateInstance(type), beforeAwake);
        }

        private T AttachChild<T>(long id, T entity, Action<T> beforeAwake) where T : EcsEntity
        {
            if (IsDisposed) throw new ObjectDisposedException(GetType().Name);
            var node = EcsNode;
            if (entity is EcsNode || id == node.Id || node.AllEntities.ContainsKey(id))
            {
                throw new InvalidOperationException($"Invalid or duplicate child entity {id}.");
            }
            entity.Id = id;
            entity.InstanceId = node.NewInstanceId();

            entity.EntityState = new EntityState<EcsEntity>();
            entity.EntityState.SetEntity(entity);

            entity.Parent = this;
            Id2Children.Add(entity.Id, entity);
            node.AddEntity(entity);
            try
            {
                beforeAwake?.Invoke(entity);
                DriveAwake(entity);
                return entity;
            }
            catch
            {
                Destroy(entity);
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
            if (IsDisposed) throw new ObjectDisposedException(GetType().Name);
            var component = new T();
            component.Entity = this;
            Components.Add(typeof(T), component);
            try
            {
                beforeAwake?.Invoke(component);
                DriveAwake(component);
                EcsNode.DriveEntitySystems(this, typeof(IOnAddComponent), new object[] { this, component });
                return component;
            }
            catch
            {
                Destroy(component);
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
            try
            {
                DriveDestroy(component);
                EcsNode.DriveEntitySystems(this, typeof(IOnRemoveComponent), new object[] { this, component });
            }
            finally
            {
                component.Entity = null;
            }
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
            entity.EcsNode.DriveEntitySystems(entity, typeof(IOnChange), new object[] { entity });
        }

        public void Change<T>(Action<T> changeAction) where T : EcsComponent, new()
        {
            changeAction?.Invoke(GetComponent<T>());
            ComponentChange<T>();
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
            var ecsObject = this;
            if (ecsObject is EcsNode ecsNode)
            {
                //因为EcsNode是根节点，不走AddChild的Awake，所以这里手动Awake一下
                DriveAwake(ecsNode);
            }

            if (ecsObject is EcsEntity entity)
            {
                foreach (var item in entity.Components.Values)
                {
                    entity.EcsNode.DriveComponentSystems(entity, item, typeof(IInit));
                }
                entity.EcsNode.DriveEntitySystems(entity, typeof(IInit));

                foreach (var item in entity.Components.Values)
                {
                    entity.EcsNode.DriveComponentSystems(entity, item, typeof(IAfterInit));
                }
                entity.EcsNode.DriveEntitySystems(entity, typeof(IAfterInit));
            }
            //if (ecsObject is EcsComponent component)
            //{
            //    component.Entity.EcsNode.DriveComponentSystems(component.Entity, component, typeof(IInit));
            //    component.Entity.EcsNode.DriveComponentSystems(component.Entity, component, typeof(IAfterInit));
            //}
        }

        private void DriveDestroy<T>(T component) where T : EcsComponent, new()
        {
            EcsNode.DriveComponentSystems(this, component, typeof(IDestroy));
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
                    if (item is T eventHandleSystem)
                    {
                        action.Invoke(eventHandleSystem);
                    }
                }
            }
            if (entity.GetType() != typeof(EcsEntity) && entity.EcsNode.EntityType2Systems.TryGetValue(entity.GetType(), out var systems2))
            {
                foreach (var item in systems2)
                {
                    if (item is T eventHandleSystem)
                    {
                        action.Invoke(eventHandleSystem);
                    }
                }
            }
        }
    }
}