using System;
using ECS;

namespace TEngine
{
    /// <summary>
    /// 管理主线程上的 ECS 节点。每个节点独立持有实体、组件和系统。
    /// </summary>
    public interface IEcsModule
    {
        /// <summary>按传入顺序注册系统并初始化节点。节点类型编号占 14 位，不能重复。</summary>
        EcsNode CreateNode(ushort typeId, params Type[] systemTypes);

        /// <summary>获取节点，未创建或已销毁时返回 null。</summary>
        EcsNode GetNode(ushort typeId);

        /// <summary>销毁节点及其全部子实体和组件。</summary>
        bool DestroyNode(ushort typeId);

        /// <summary>向当前模块的所有节点发送 ECS 事件。</summary>
        void Send<T>(T message) where T : ECS.IEvent;
    }
}
