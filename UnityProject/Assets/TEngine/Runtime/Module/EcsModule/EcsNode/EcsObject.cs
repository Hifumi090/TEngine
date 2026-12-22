using System;
using System.Collections.Generic;
using System.Linq;

namespace ECS
{
    /// <summary>
    /// </summary>
    public abstract class EcsObject
    {
        public static void Destroy(EcsObject ecsObject)
        {
            if (ecsObject is EcsEntity entity)
            {
                if (entity.IsDisposed)
                {
                    return;
                }
                entity.InstanceId = 0;
                if (entity is EcsNode node)
                {
                    node.OnRemoved?.Invoke(node);
                }

                var children = entity.Id2Children.Values.ToArray();
                foreach (var item in children)
                {
                    Destroy(item);
                }

                var components = entity.Components.Values.ToArray();
                foreach (var item in components)
                {
                    entity.RemoveComponent(item.GetType());
                }

                var owner = entity.EcsNode;
                try
                {
                    owner.DriveEntitySystems(entity, typeof(IDestroy));
                }
                finally
                {
                    if (entity.Parent != null)
                    {
                        entity.Parent.Id2Children.Remove(entity.Id);
                        owner.RemoveEntity(entity);
                        entity.Parent = null;
                    }
                    else
                    {
                        owner.AddEntities.Clear();
                        owner.RemoveEntities.Clear();
                        owner.UpdateEntities.Clear();
                    }
                }
            }

            if (ecsObject is EcsComponent component)
            {
                component.Entity?.RemoveComponent(component.GetType());
            }
        }
    }
}