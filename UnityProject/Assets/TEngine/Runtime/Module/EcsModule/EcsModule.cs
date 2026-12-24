using System;
using ECS;
using UnityEngine.Scripting;

namespace TEngine
{
    /// <summary>
    /// 由框架驱动 ECS，不创建独立的 MonoBehaviour 或全局事件总线。
    /// </summary>
    [Preserve]
    internal sealed class EcsModule : Module, IEcsModule, IUpdateModule
    {
        private readonly EventBus _events = new EventBus();
        private bool _active;

#if UNITY_EDITOR
        public void GetDebugNodes(System.Collections.Generic.List<EcsNode> results)
        {
            results.Clear();
            results.AddRange(_events.Nodes);
        }
#endif

        public override void OnInit()
        {
            if (_active)
            {
                return;
            }

            _active = true;
            RootModule.FixedUpdateEvent += _events.DriveFixedUpdate;
        }

        public EcsNode CreateNode(ushort typeId, params Type[] systemTypes)
        {
            if (!_active)
            {
                throw new GameFrameworkException("ECS module is not active.");
            }
            if (typeId > EcsNode.Mask14bit)
            {
                throw new ArgumentOutOfRangeException(nameof(typeId));
            }
            if (GetNode(typeId) != null)
            {
                throw new GameFrameworkException($"ECS node {typeId} already exists.");
            }
            if (systemTypes == null)
            {
                throw new ArgumentNullException(nameof(systemTypes));
            }
            foreach (var type in systemTypes)
            {
                if (type == null || type.IsAbstract || type.ContainsGenericParameters ||
                    (!typeof(IEcsEntitySystem).IsAssignableFrom(type) && !typeof(IEcsComponentSystem).IsAssignableFrom(type)))
                {
                    throw new GameFrameworkException($"Invalid ECS system: {type}.");
                }
            }

            var node = new EcsNode(typeId);
            node.Id = node.NewEntityId();
            node.RegisterDrives(EcsNode.BuiltInDrives);
            node.RegisterSystems(systemTypes);
            _events.AddEcs(node);
            try
            {
                node.Init();
                node.ThrowIfDisposed();
                return node;
            }
            catch (Exception error)
            {
                EcsObject.Rollback(node, error);
                throw;
            }
        }

        public EcsNode GetNode(ushort typeId) => _events.GetNode(typeId);

        public bool DestroyNode(ushort typeId)
        {
            var node = GetNode(typeId);
            if (node == null)
            {
                return false;
            }

            EcsObject.Destroy(node);
            return true;
        }

        public void Send<T>(T message) where T : ECS.IEvent => _events.Send(message);

        public void Update(float elapseSeconds, float realElapseSeconds) => _events.DriveUpdate();

        public override void Shutdown()
        {
            _active = false;
            RootModule.FixedUpdateEvent -= _events.DriveFixedUpdate;
            _events.Clear();
        }
    }
}
