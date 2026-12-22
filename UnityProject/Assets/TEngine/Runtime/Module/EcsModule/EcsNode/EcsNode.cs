using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace ECS
{
    public class SystemInfo
    {
        public IEcsSystem System { get; set; }
        public MethodInfo Action { get; set; }
#if UNITY_EDITOR
        /// <summary>当前注册周期内成功完成的帧回调次数，按实体累计。</summary>
        public long FrameCalls { get; internal set; }
#endif
    }

    public class EcsNode : EcsEntity
    {
        internal Action<EcsNode> OnRemoved;
        internal static readonly Type[] BuiltInDrives =
        {
            typeof(IAwake), typeof(IInit), typeof(IAfterInit), typeof(IEnable), typeof(IDisable),
            typeof(IUpdate), typeof(IFixedUpdate), typeof(IDestroy), typeof(IOnChange),
            typeof(IOnAddComponent), typeof(IOnRemoveComponent)
        };

        public int TimeIdIndex { get; private set; }
        public long InstanceIdIndex { get; private set; }
        public long IdBaseTime { get; private set; }
        public ushort EcsTypeId { get; private set; }

        public const int Mask14bit = 0x3fff;
        public const int Mask30bit = 0x3fffffff;
        public const int Mask20bit = 0xfffff;

        public EcsNode(ushort ecsTypeId)
        {
            this.EcsTypeId = ecsTypeId;
            this.InstanceId = NewInstanceId();
            this.IdBaseTime = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks / 10000;
        }

        public long NewInstanceId()
        {
            return ++InstanceIdIndex;
        }

        public long NewEntityId()
        {
            uint timeAddition = (uint)((DateTime.UtcNow.Ticks / 10000 - this.IdBaseTime) / 1000);
            int v = 0;
            lock (this)
            {
                if (++TimeIdIndex > Mask20bit - 1)
                {
                    TimeIdIndex = 0;
                }
                v = TimeIdIndex;
            }

            ulong result = 0;
            result |= EcsTypeId;
            result <<= 30;
            result |= timeAddition;
            result <<= 20;
            result |= (uint)v;
            return (long)result;
        }

        public Dictionary<long, EcsEntity> AllEntities { get; set; } = new Dictionary<long, EcsEntity>();
        public Dictionary<Type, List<EcsEntity>> Type2Entities { get; set; } = new Dictionary<Type, List<EcsEntity>>();

        public Dictionary<Type, IEcsSystem> AllSystems { get; set; } = new Dictionary<Type, IEcsSystem>();
        public Dictionary<Type, List<IEcsSystem>> EntityType2Systems { get; set; } = new Dictionary<Type, List<IEcsSystem>>();
        public Dictionary<Type, Dictionary<Type, List<SystemInfo>>> AllEntitySystems { get; set; } = new Dictionary<Type, Dictionary<Type, List<SystemInfo>>>();
        public Dictionary<(Type, Type), Dictionary<Type, List<SystemInfo>>> AllEntityComponentSystems { get; private set; } = new();
        public Dictionary<Type, List<SystemInfo>> AllUpdateSystems { get; set; } = new Dictionary<Type, List<SystemInfo>>();
        public Dictionary<Type, List<SystemInfo>> AllFixedUpdateSystems { get; set; } = new Dictionary<Type, List<SystemInfo>>();
        public List<Type> DriveTypes { get; set; } = new List<Type>();
        public Type[] AllTypes { get; set; }

        public void AddEntity(EcsEntity entity)
        {
            var ecsNode = entity.EcsNode;
            ecsNode.AllEntities.Add(entity.Id, entity);
            var entityType = entity.GetType();
            if (!ecsNode.Type2Entities.TryGetValue(entityType, out var list))
            {
                list = new List<EcsEntity>();
                ecsNode.Type2Entities.Add(entityType, list);
            }
            list.Add(entity);
            if (ecsNode.UpdateEntityTypes.Contains(entityType))
            {
                ecsNode.AddEntities.Enqueue(entity);
            }
        }

        public void RemoveEntity(EcsEntity entity)
        {
            var ecsNode = entity.EcsNode;
            ecsNode.AllEntities.Remove(entity.Id);
            var entityType = entity.GetType();
            if (ecsNode.Type2Entities.TryGetValue(entityType, out var list))
            {
                list.Remove(entity);
                if (ecsNode.UpdateEntityTypes.Contains(entityType))
                {
                    ecsNode.RemoveEntities.Enqueue(entity);
                }
            }
        }

        public void RegisterDrives(Type[] types)
        {
            var driveTypes = new List<Type>();
            foreach (var driveType in types)
            {
                if (!driveType.IsInterface)
                {
                    continue;
                }
                if (driveType.ContainsGenericParameters)
                {
                    continue;
                }
                var interfaces = driveType.GetInterfaces();
                if (interfaces.Length == 0)
                {
                    continue;
                }

                if (interfaces.Contains(typeof(IDrive)))
                {
                    driveTypes.Add(driveType);
                    //ConsoleLog.Debug($"RegisterDrives {driveType.Name}");
                }
            }

            DriveTypes = driveTypes;
        }

        public void RegisterSystems(Type[] types)
        {
            AllTypes = types;

            var allSystems = new Dictionary<Type, IEcsSystem>();
            var entityType2Systems = new Dictionary<Type, List<IEcsSystem>>();
            var allEntitySystems = new Dictionary<Type, Dictionary<Type, List<SystemInfo>>>();
            var allEntityComponentSystems = new Dictionary<(Type, Type), Dictionary<Type, List<SystemInfo>>>();
            var allUpdateSystems = new Dictionary<Type, List<SystemInfo>>();
            var allFixedUpdateSystems = new Dictionary<Type, List<SystemInfo>>();
            var updateEntityTypes = new List<Type>();

            foreach (var systemType in types)
            {
                // Only consider non-abstract types that implement IEcsSystem
                if (systemType == null)
                {
                    continue;
                }
                if (systemType.IsAbstract || systemType.IsInterface)
                {
                    continue;
                }
                if (!typeof(IEcsSystem).IsAssignableFrom(systemType))
                {
                    continue;
                }
                if (systemType.ContainsGenericParameters)
                {
                    continue;
                }

                var system = (IEcsSystem)Activator.CreateInstance(systemType);

                allSystems.Add(systemType, system);

                if (system is IEcsEntitySystem ecsEntitySystem)
                {
                    var entityType = ecsEntitySystem.EntityType;

                    if (!entityType2Systems.TryGetValue(entityType, out var ecsSystems))
                    {
                        ecsSystems = new List<IEcsSystem>();
                        entityType2Systems.Add(entityType, ecsSystems);
                    }
                    ecsSystems.Add(system);

                    if (!allEntitySystems.TryGetValue(entityType, out var typeSystems))
                    {
                        typeSystems = new Dictionary<Type, List<SystemInfo>>();
                        allEntitySystems.Add(entityType, typeSystems);
                    }

                    var interfaces = systemType.GetInterfaces();
                    foreach (var item in DriveTypes)
                    {
                        if (interfaces.Contains(item))
                        {
                            var systemInfo = RegisterDrive(typeSystems, item, system, interfaces);

                            if (item == typeof(IUpdate))
                            {
                                if (allUpdateSystems.ContainsKey(entityType) == false)
                                {
                                    allUpdateSystems.Add(entityType, new List<SystemInfo>());
                                }
                                allUpdateSystems[entityType].Add(systemInfo);

                                if (updateEntityTypes.Contains(entityType) == false)
                                {
                                    updateEntityTypes.Add(entityType);
                                }
                            }

                            if (item == typeof(IFixedUpdate))
                            {
                                if (allFixedUpdateSystems.ContainsKey(entityType) == false)
                                {
                                    allFixedUpdateSystems.Add(entityType, new List<SystemInfo>());
                                }
                                allFixedUpdateSystems[entityType].Add(systemInfo);

                                if (updateEntityTypes.Contains(entityType) == false)
                                {
                                    updateEntityTypes.Add(entityType);
                                }
                            }
                        }
                    }
                }

                if (system is IEcsComponentSystem ecsEntitySystem2)
                {
                    var entityType = ecsEntitySystem2.EntityType;

                    if (!entityType2Systems.TryGetValue(entityType, out var ecsSystems))
                    {
                        ecsSystems = new List<IEcsSystem>();
                        entityType2Systems.Add(entityType, ecsSystems);
                    }
                    ecsSystems.Add(system);

                    var componentType = ecsEntitySystem2.ComponentType;
                    var tuple = (entityType, componentType);
                    allEntityComponentSystems.TryGetValue(tuple, out var pairs);
                    if (pairs == null)
                    {
                        pairs = new Dictionary<Type, List<SystemInfo>>();
                        allEntityComponentSystems.Add(tuple, pairs);
                    }

                    var interfaces = systemType.GetInterfaces();
                    foreach (var item in DriveTypes)
                    {
                        if (interfaces.Contains(item))
                        {
                            RegisterDrive(pairs, item, system, interfaces);
                        }
                    }
                }
            }

            AllSystems = allSystems;
            EntityType2Systems = entityType2Systems;
            AllEntitySystems = allEntitySystems;
            AllEntityComponentSystems = allEntityComponentSystems;
            AllUpdateSystems = allUpdateSystems;
            AllFixedUpdateSystems = allFixedUpdateSystems;
            UpdateEntityTypes = updateEntityTypes;
        }

        private static SystemInfo RegisterDrive(Dictionary<Type, List<SystemInfo>> table, Type drive,
            IEcsSystem system, Type[] interfaces)
        {
            // 从具体驱动接口取方法，支持显式接口实现，不依赖系统类名唯一。
            var contract = interfaces.FirstOrDefault(type => type.IsGenericType && drive.IsAssignableFrom(type));
            var method = (contract ?? system.GetType()).GetMethod(drive.Name.Substring(1));
            if (method == null)
            {
                throw new InvalidOperationException($"{system.GetType()} does not implement {drive}.");
            }

            if (!table.TryGetValue(drive, out var handlers))
            {
                handlers = new List<SystemInfo>();
                table.Add(drive, handlers);
            }
            var info = new SystemInfo { System = system, Action = method };
            handlers.Add(info);
            return info;
        }

        public T GetSystem<T>() where T : class, IEcsSystem, new()
        {
            var systemType = typeof(T);
            AllSystems.TryGetValue(systemType, out var system);
            return system as T;
        }

        public void DriveEntitySystems(EcsEntity entity, Type entityType, Type driveType, object[] args = null)
        {
            if (!AllEntitySystems.TryGetValue(entityType, out var systems) ||
                !systems.TryGetValue(driveType, out var handlers))
            {
                return;
            }
            args ??= new object[] { entity };
            foreach (var info in handlers)
            {
                info.Action.Invoke(info.System, args);
            }
        }

        public void DriveEntitySystems<T1>(T1 entity, Type driveType, object[] args = null) where T1 : EcsEntity
        {
            DriveEntitySystems(entity, typeof(EcsEntity), driveType, args);
            if (entity.GetType() != typeof(EcsEntity))
            {
                DriveEntitySystems(entity, entity.GetType(), driveType, args);
            }
        }

        public void DriveComponentSystems<T1, T2>(T1 entity, T2 component, Type entityType, Type driveType) where T1 : EcsEntity where T2 : EcsComponent
        {
            if (!AllEntityComponentSystems.TryGetValue((entityType, component.GetType()), out var systems) ||
                !systems.TryGetValue(driveType, out var handlers))
            {
                return;
            }
            var args = new object[] { entity, component };
            foreach (var info in handlers)
            {
                info.Action.Invoke(info.System, args);
            }
        }

        public void DriveComponentSystems<T1, T2>(T1 entity, T2 component, Type driveType) where T1 : EcsEntity where T2 : EcsComponent
        {
            DriveComponentSystems(entity, component, typeof(EcsEntity), driveType);
            if (entity is EcsNode && entity.GetType() != typeof(EcsNode)) DriveComponentSystems(entity, component, typeof(EcsNode), driveType);
            if (entity.GetType() == typeof(EcsEntity)) return;
            DriveComponentSystems(entity, component, entity.GetType(), driveType);
        }

        public List<Type> UpdateEntityTypes { get; set; } = new List<Type>();
        public Dictionary<Type, List<EcsEntity>> UpdateEntities { get; set; } = new Dictionary<Type, List<EcsEntity>>();
        public Queue<EcsEntity> AddEntities { get; set; } = new Queue<EcsEntity>();
        public Queue<EcsEntity> RemoveEntities { get; set; } = new Queue<EcsEntity>();

        private void FlushEntityChanges()
        {
            while (AddEntities.Count > 0)
            {
                var entity = AddEntities.Dequeue();
                var entityType = entity.GetType();
                if (!UpdateEntities.TryGetValue(entityType, out var list))
                {
                    list = new List<EcsEntity>();
                    UpdateEntities.Add(entityType, list);
                }
                list.Add(entity);
            }

            while (RemoveEntities.Count > 0)
            {
                var entity = RemoveEntities.Dequeue();
                var entityType = entity.GetType();
                if (UpdateEntities.TryGetValue(entityType, out var list))
                {
                    list.Remove(entity);
                }
            }
        }

        public void DriveEntityUpdate() => DriveFrame(AllUpdateSystems, false);

        public void DriveEntityFixedUpdate() => DriveFrame(AllFixedUpdateSystems, true);

        private void DriveFrame(Dictionary<Type, List<SystemInfo>> systems, bool fixedStep)
        {
            if (IsDisposed) return;
            FlushEntityChanges();
            foreach (var group in systems)
            {
                bool isRoot = group.Key == typeof(EcsNode) || group.Key == GetType();
                UpdateEntities.TryGetValue(group.Key, out var entities);
                foreach (var info in group.Value)
                {
                    if (IsDisposed) return;
                    if (isRoot)
                    {
                        RunFrame(info, this, fixedStep);
                    }
                    else if (entities != null)
                    {
                        foreach (var entity in entities)
                        {
                            if (!entity.IsDisposed) RunFrame(info, entity, fixedStep);
                        }
                    }
                }
            }
        }

        private static void RunFrame(SystemInfo info, EcsEntity entity, bool fixedStep)
        {
            if (info.System is IFrameSystem system)
            {
                system.RunFrame(entity, fixedStep);
            }
            else
            {
                // 兼容直接实现 IEcsEntitySystem 的上游系统。
                info.Action.Invoke(info.System, new object[] { entity });
            }
#if UNITY_EDITOR
            info.FrameCalls++;
#endif
        }
    }
}