using System;

namespace ECS
{
    public interface IEvent
    {
    }

    // 仅在增删节点时复制；回调中销毁或新建节点不会改变当前帧的遍历集合。
    internal sealed class EventBus
    {
        private EcsNode[] _nodes = Array.Empty<EcsNode>();

#if UNITY_EDITOR
        internal EcsNode[] Nodes => _nodes;
#endif

        internal EcsNode GetNode(ushort typeId)
        {
            foreach (var node in _nodes)
            {
                if (node.EcsTypeId == typeId)
                {
                    return node;
                }
            }
            return null;
        }

        internal void AddEcs(EcsNode node)
        {
            Array.Resize(ref _nodes, _nodes.Length + 1);
            _nodes[_nodes.Length - 1] = node;
            node.OnRemoved = RemoveEcs;
        }

        private void RemoveEcs(EcsNode node)
        {
            int index = Array.IndexOf(_nodes, node);
            var remaining = new EcsNode[_nodes.Length - 1];
            Array.Copy(_nodes, remaining, index);
            Array.Copy(_nodes, index + 1, remaining, index, remaining.Length - index);
            _nodes = remaining;
            node.OnRemoved = null;
        }

        internal void DriveUpdate()
        {
            foreach (var node in _nodes)
            {
                node.DriveEntityUpdate();
            }
        }

        internal void DriveFixedUpdate()
        {
            foreach (var node in _nodes)
            {
                node.DriveEntityFixedUpdate();
            }
        }

        internal void Send<T>(T message) where T : IEvent
        {
            foreach (var node in _nodes)
            {
                node.Send(message);
            }
        }

        internal void Clear()
        {
            var nodes = _nodes;
            _nodes = Array.Empty<EcsNode>();
            foreach (var node in nodes) node.OnRemoved = null;
            var errors = new CleanupErrors();
            foreach (var node in nodes)
            {
                try { EcsObject.Destroy(node); }
                catch (Exception error) { errors.Add(error); }
            }
            errors.ThrowIfAny();
        }
    }
}
