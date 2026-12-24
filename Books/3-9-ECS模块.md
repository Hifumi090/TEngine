# ECS 模块

业务通过 `GameModule.Ecs` 创建独立节点。例如，进入战斗时创建一个节点，离开时销毁，不需要另挂 `MonoBehaviour`。框架不会自动启动示例或扫描全部热更程序集。

## 示例：按固定帧恢复生命值

以下类型可以放在 `GameLogic` 热更程序集。系统需要公开的无参构造函数，每个节点各自实例化。

```csharp
using ECS;
using UnityEngine.Scripting;

namespace GameLogic
{
    public sealed class Actor : EcsEntity { }

    public sealed class Health : EcsComponent<Actor>
    {
        public int Value;
    }

    [Preserve]
    public sealed class RecoverySystem : AEntitySystem<Actor>, IFixedUpdate<Actor>
    {
        public void FixedUpdate(Actor actor)
        {
            if (actor.TryGetComponent<Health>(out var health) && health.Value < 100)
            {
                actor.Change<Health>(value => value.Value++);
            }
        }
    }
}
```

```csharp
// 进入战斗。节点编号范围为 0..16383，在模块中唯一。
var battle = GameModule.Ecs.CreateNode(1, typeof(RecoverySystem));
var actor = battle.AddChild<Actor>();
actor.AddComponent<Health>(health => health.Value = 50);
actor.Init();

// 在后续业务中可通过 GameModule.Ecs.GetNode(1) 获取节点。
// 离开战斗时调用，重复销毁返回 false。
GameModule.Ecs.DestroyNode(1);
```

## 生命周期与边界

- 在主线程操作。`CreateNode` 注册指定的系统并调用根节点 `Init`。`AddChild`、`AddComponent` 触发对应的 `IAwake`；子实体装配完成后按需调用一次 `Init()`，依次执行 `IInit` 和 `IAfterInit`。
- `ModuleSystem.Update` 驱动 `ECS.IUpdate<T>`，`RootModule.FixedUpdate` 驱动 `IFixedUpdate<T>`。不要再手动驱动同一节点。热更代码也有同名 `IUpdate` 时使用完整命名空间。
- `Change<T>` 通知 `IOnChange`；直接修改字段不会通知。`GameModule.Ecs.Send` 向各节点的 `IEventHandle<T>` 同步广播 `ECS.IEvent`，不替代业务 `GameEvent`。
- 调用 `EcsObject.Destroy(actor)` 销毁单个实体树。节点销毁时先退出事件和帧调度，再递归释放实体及组件。由系统申请的资源和订阅仍需在对应 `IDestroy` 中配对释放。`GameModule.Shutdown()` 只清空缓存，全局模块清理由 `ModuleSystem.Shutdown()` 执行。
- 系统构造和生命周期注册使用反射。IL2CPP 需保留相关类型和方法，并对目标平台验证裁剪和 HybridCLR 泛型。

### 有效性与重新注册

- 新实体默认启用，新增组件继承所属实体的启用状态。`actor.Enable = false` 暂停自身两种帧回调，不隐式禁用子实体；`node.Enable = false` 暂停整个节点的帧回调。禁用不等于销毁，仍可接收普通事件。
- `Id` 是业务标识，允许显式指定并在销毁后复用。自动分配保留 14/30/20 位格式，节点重建不会重置逻辑时钟和序号。`InstanceId` 在当前运行域内分配，销毁时变为 0。异步操作应事先保存实例标识或 `EntityState`，不能只比较业务 ID。这两类本地编号都不是跨设备、跨进程的全局 ID。
- 创建过程中对象被回调移除时，创建接口抛出 `ObjectDisposedException`，不返回已失效对象。销毁后停止普通事件和初始化链，清理回调仍尽可能执行。清理失败时，索引解除后抛出异常；多个异常通过 `AggregateException` 保留。重复销毁不重复执行回调。
- `node.RegisterSystems(new[] { typeof(RecoverySystem) })` **替换**整个系统集合并重建存活实体的帧索引，不重放 `Awake` / `Init`，不迁移旧系统实例字段。请在帧间调用、预先释放旧系统持有的外部资源。类型索引 `Type2Entities` 用末尾补位删除，不能依赖其顺序；帧轮询仍按创建顺序。通过 ECS API 修改结构，不要直接改写索引集合。

## Odin 运行时调试器

启用 `ODIN_INSPECTOR` 后打开 **TEngine → Debugger → ECS Debugger**。进入 Play Mode，在业务中创建节点。窗口只查询已注册的模块；没有节点时不会自动创建示例数据。

- 左侧按节点、子实体和组件展开。搜索框可按实体 ID、类型名、组件名、系统名过滤。点击组件查看 Odin 可见字段，字段只读。
- 点选节点查看帧队列、累计创建/移除数、按类型统计的实体数。点击类型或使用「按组件类型筛选」填入搜索词。「记录基线」对比实体、组件和系统的数量变化，不复制业务对象。托管堆是整个 Editor 的数值，不代表 ECS 独占内存。
- 展开「系统」选择具体系统，查看目标类型及 `Update`、`FixedUpdate` 各自成功完成的回调次数。按实体累计，不是帧数；系统重新注册后重新计数。「系统计时」仅采样开启期间的成功回调，展示均值和峰值（微秒），计时本身有开销。
- 「事件追踪」仅记录 `GameModule.Ecs.Send` 的节点广播序号和类型，每节点最多保留 32 条，不持有消息内容。
- 工具栏实体数不含根节点，组件数含根节点上的组件。每 0.25 秒检查节点引用和结构版本，未变化时不遍历实体树。暂停时仍可检查状态或点击「刷新」。关闭窗口或退出 Play Mode 释放检查器引用并停止计时、追踪。

调试窗口、查询接口和调用计数仅在 Editor 编译。调试器不会为业务对象增加 Odin 序列化基类，也不会主动驱动系统。

## 来源与验证

基于 [m969/EcsNode 的运行核心](https://github.com/m969/EcsNode/tree/6a2630fd1f761668da45e3dd3c923c096d0dae43/UnityApp/Assets/App.ThirdParty/EcsNode)，保留 [MIT 许可证](../UnityProject/Assets/TEngine/Runtime/Module/EcsModule/EcsNode/LICENSE)。未导入示例游戏、ETTask、编辑器插件和独立构建链。上游静态事件总线改为模块持有；系统注册使用显式类型列表，不依赖示例项目的过滤器或代码织入。

可在 Unity Test Runner 的 EditMode 中运行 [EcsModuleTests](../UnityProject/Assets/TEngine/Tests/Editor/EcsModuleTests.cs)，测试会进入 Play Mode。
