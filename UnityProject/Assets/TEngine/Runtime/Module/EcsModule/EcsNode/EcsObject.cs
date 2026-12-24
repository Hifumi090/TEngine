using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;

namespace ECS
{
    /// <summary>销毁时延迟抛出异常，保证同级对象及索引均有机会清理。</summary>
    internal struct CleanupErrors
    {
        private List<Exception> _errors;

        internal void Add(Exception error)
        {
            _errors ??= new List<Exception>();
            _errors.Add(error);
        }

        internal void ThrowIfAny()
        {
            if (_errors == null) return;
            if (_errors.Count == 1) ExceptionDispatchInfo.Capture(_errors[0]).Throw();
            throw new AggregateException(_errors).Flatten();
        }
    }

    public abstract class EcsObject
    {
        internal static void Rollback(EcsObject value, Exception original)
        {
            try { Destroy(value); }
            catch (Exception cleanup) { throw new AggregateException(original, cleanup).Flatten(); }
        }

        public static void Destroy(EcsObject ecsObject)
        {
            if (ecsObject is EcsEntity entity)
            {
                if (entity.IsDisposed)
                {
                    return;
                }
                var owner = entity.EcsNode;
                var errors = new CleanupErrors();
                entity.InstanceId = 0;
                if (entity is EcsNode node)
                {
                    node.OnRemoved?.Invoke(node);
                }

                if (entity.Id2Children.Count != 0)
                {
                    foreach (var item in entity.Id2Children.Values.ToArray())
                    {
                        try { Destroy(item); }
                        catch (Exception error) { errors.Add(error); }
                    }
                }

                if (entity.Components.Count != 0)
                {
                    foreach (var item in entity.Components.Values.ToArray())
                    {
                        try { entity.RemoveComponent(item.GetType()); }
                        catch (Exception error) { errors.Add(error); }
                    }
                }

                try
                {
                    owner.NotifyRemoval(entity, null, ref errors);
                }
                finally
                {
                    if (entity.Parent != null)
                    {
                        entity.Parent.Id2Children.Remove(entity.Id);
                        owner.RemoveEntity(entity);
                        entity.Parent = null;
                        entity.OwnerNode = null;
                    }
                    else
                    {
                        owner.AddEntities.Clear();
                        owner.RemoveEntities.Clear();
                        owner.UpdateEntities.Clear();
                    }
                }
                errors.ThrowIfAny();
            }

            if (ecsObject is EcsComponent component)
            {
                if (component.IsAttached) component.Entity.RemoveComponent(component.GetType());
            }
        }
    }
}