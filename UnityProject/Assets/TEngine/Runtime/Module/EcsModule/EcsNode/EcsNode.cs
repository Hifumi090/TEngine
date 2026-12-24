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
        internal Action<EcsEntity> FrameHandler { get; set; }
#if UNITY_EDITOR
        /// <summary>当前注册周期内成功完成的帧回调次数，按实体累计。</summary>
        public long FrameCalls { get; internal set; }
        public static bool ProfileFrames { get; set; }
        public long ProfiledCalls { get; internal set; }
        public long TotalTicks { get; internal set; }
        public long PeakTicks { get; internal set; }
#endif
    }

    public class EcsNode : EcsEntity
    {
        private static long _nextInstanceId;
        private static long _lastTimeSequence;
        private readonly HashSet<Type> _removedTypes = new();

#if UNITY_EDITOR
        public long StructureVersion { get; private set; }
        public long EntitiesCreated { get; private set; }
        public long EntitiesRemoved { get; private set; }
        public long BroadcastCount { get; private set; }
        public static bool TraceBroadcasts { get; set; }
        private const int TraceCapacity = 32;
        private Queue<(long Index, Type Message)> _recentBroadcasts;
        public IReadOnlyCollection<(long Index, Type Message)> RecentBroadcasts => _recentBroadcasts;
#endif

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        internal void MarkStructureChanged()
        {
#if UNITY_EDITOR
            StructureVersion++;
#endif
        }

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
            if (ecsTypeId > Mask14bit) throw new ArgumentOutOfRangeException(nameof(ecsTypeId));
            this.EcsTypeId = ecsTypeId;
            this.InstanceId = NewInstanceId();
            this.IdBaseTime = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks / 10000;
        }

        public long NewInstanceId()
        {
            return InstanceIdIndex = System.Threading.Interlocked.Increment(ref _nextInstanceId);
        }

        public long NewEntityId()
        {
            // 保留 14 位节点类型、30 位逻辑秒、20 位序号。重建节点、时钟回拨和序号溢出都不能复用旧值。
            long seconds = (DateTime.UtcNow.Ticks / 10000 - IdBaseTime) / 1000;
            long id;
            do
            {
                long sequence = Math.Max(seconds << 20, _lastTimeSequence + 1);
                if ((sequence >> 20) > Mask30bit) throw new OverflowException("ECS entity ID range exhausted.");
                _lastTimeSequence = sequence;
                TimeIdIndex = (int)(sequence & Mask20bit);
                id = ((long)EcsTypeId << 50) | sequence;
            } while (id == Id || AllEntities.ContainsKey(id));
            return id;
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
            entity.TypeIndex = list.Count;
            list.Add(entity);
#if UNITY_EDITOR
            EntitiesCreated++;
#endif
            MarkStructureChanged();
            if (ecsNode.UpdateEntityTypes.Contains(entityType))
            {
                ecsNode.AddEntities.Enqueue(entity);
            }
        }

        public void RemoveEntity(EcsEntity entity)
        {
            if (!AllEntities.TryGetValue(entity.Id, out var current) || !ReferenceEquals(current, entity)) return;
            AllEntities.Remove(entity.Id);
#if UNITY_EDITOR
            EntitiesRemoved++;
#endif
            MarkStructureChanged();
            var entityType = entity.GetType();
            if (Type2Entities.TryGetValue(entityType, out var list))
            {
                // 类型索引不参与帧顺序，末尾补位避免大量同类型实体移除时反复搬移。
                var last = list[list.Count - 1];
                list[entity.TypeIndex] = last;
                last.TypeIndex = entity.TypeIndex;
                list.RemoveAt(list.Count - 1);
                entity.TypeIndex = -1;
                if (!IsDisposed && UpdateEntityTypes.Contains(entityType))
                {
                    RemoveEntities.Enqueue(entity);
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
            ThrowIfDisposed();
            if (types == null) throw new ArgumentNullException(nameof(types));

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

            // 先构建完整替代索引。构造系统失败时保持原有注册及待处理队列不变。
            var updates = new Dictionary<Type, List<EcsEntity>>();
            foreach (var type in updateEntityTypes)
            {
                if (!Type2Entities.TryGetValue(type, out var entities)) continue;
                var live = entities.FindAll(entity => !entity.IsDisposed);
                live.Sort((a, b) => a.InstanceId.CompareTo(b.InstanceId));
                updates.Add(type, live);
            }
            AllTypes = types;
            UpdateEntities = updates;
            AddEntities.Clear();
            RemoveEntities.Clear();
            AllSystems = allSystems;
            EntityType2Systems = entityType2Systems;
            AllEntitySystems = allEntitySystems;
            AllEntityComponentSystems = allEntityComponentSystems;
            AllUpdateSystems = allUpdateSystems;
            AllFixedUpdateSystems = allFixedUpdateSystems;
            UpdateEntityTypes = updateEntityTypes;
            MarkStructureChanged();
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
            if (drive == typeof(IUpdate) || drive == typeof(IFixedUpdate))
            {
                info.FrameHandler = system is IFrameSystem frame
                    ? frame.BindFrame(drive == typeof(IFixedUpdate))
                    : entity => method.Invoke(system, new object[] { entity });
            }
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
                if (entity.IsDisposed || IsDisposed) return;
                if (driveType == typeof(IOnAddComponent) && args[1] is EcsComponent added && !added.IsAttached) return;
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
                if (entity.IsDisposed || IsDisposed || !component.IsAttached) return;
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

        internal void NotifyRemoval(EcsEntity entity, EcsComponent component, ref CleanupErrors errors)
        {
            var args = component == null ? new object[] { entity } : new object[] { entity, component };
            var type = entity.GetType();
            if (component != null)
            {
                Notify(typeof(EcsEntity), typeof(IDestroy), true, ref errors);
                if (entity is EcsNode && type != typeof(EcsNode)) Notify(typeof(EcsNode), typeof(IDestroy), true, ref errors);
                if (type != typeof(EcsEntity)) Notify(type, typeof(IDestroy), true, ref errors);
            }
            var drive = component == null ? typeof(IDestroy) : typeof(IOnRemoveComponent);
            Notify(typeof(EcsEntity), drive, false, ref errors);
            if (type != typeof(EcsEntity)) Notify(type, drive, false, ref errors);

            void Notify(Type target, Type phase, bool componentSystem, ref CleanupErrors failures)
            {
                Dictionary<Type, List<SystemInfo>> table;
                if (componentSystem) AllEntityComponentSystems.TryGetValue((target, component.GetType()), out table);
                else AllEntitySystems.TryGetValue(target, out table);
                if (table == null || !table.TryGetValue(phase, out var handlers)) return;
                foreach (var handler in handlers)
                {
                    try { handler.Action.Invoke(handler.System, args); }
                    catch (Exception error) { failures.Add(error); }
                }
            }
        }

        internal void Send<T>(T message) where T : IEvent
        {
            if (IsDisposed) return;
#if UNITY_EDITOR
            BroadcastCount++;
            if (TraceBroadcasts)
            {
                _recentBroadcasts ??= new Queue<(long, Type)>(TraceCapacity);
                if (_recentBroadcasts.Count == TraceCapacity) _recentBroadcasts.Dequeue();
                _recentBroadcasts.Enqueue((BroadcastCount, typeof(T)));
            }
#endif
            SendTo(typeof(EcsEntity));
            SendTo(GetType());

            void SendTo(Type type)
            {
                if (!EntityType2Systems.TryGetValue(type, out var systems)) return;
                foreach (var system in systems)
                {
                    if (IsDisposed) return;
                    if (system is IEventHandle<T> handler) handler.OnHandleEvent(this, message);
                }
            }
        }

        private void FlushEntityChanges()
        {
            while (AddEntities.Count > 0)
            {
                var entity = AddEntities.Dequeue();
                if (entity.IsDisposed || entity.TypeIndex < 0) continue;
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
                _removedTypes.Add(RemoveEntities.Dequeue().GetType());
            }
            foreach (var type in _removedTypes)
            {
                if (UpdateEntities.TryGetValue(type, out var list))
                    list.RemoveAll(entity => entity.IsDisposed || entity.TypeIndex < 0);
            }
            _removedTypes.Clear();
        }

        public void DriveEntityUpdate() => DriveFrame(AllUpdateSystems);

        public void DriveEntityFixedUpdate() => DriveFrame(AllFixedUpdateSystems);

        private void DriveFrame(Dictionary<Type, List<SystemInfo>> systems)
        {
            if (IsDisposed) return;
            FlushEntityChanges();
            if (!Enable) return;
            var index = UpdateEntities;
            foreach (var group in systems)
            {
                bool isRoot = group.Key == typeof(EcsNode) || group.Key == GetType();
                index.TryGetValue(group.Key, out var entities);
                foreach (var info in group.Value)
                {
                    if (IsDisposed || !Enable) return;
                    if (isRoot)
                    {
                        RunFrame(info, this);
                    }
                    else if (entities != null)
                    {
                        foreach (var entity in entities)
                        {
                            if (IsDisposed || !Enable) return;
                            if (!entity.IsDisposed && entity.Enable) RunFrame(info, entity);
                        }
                    }
                }
            }
        }

        private static void RunFrame(SystemInfo info, EcsEntity entity)
        {
#if UNITY_EDITOR
            bool profiling = SystemInfo.ProfileFrames;
            long start = profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
            info.FrameHandler(entity);
#if UNITY_EDITOR
            info.FrameCalls++;
            if (profiling)
            {
                long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
                info.ProfiledCalls++;
                info.TotalTicks += ticks;
                info.PeakTicks = Math.Max(info.PeakTicks, ticks);
            }
#endif
        }
    }
}