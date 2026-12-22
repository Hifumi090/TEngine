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

## 来源与验证

基于 [m969/EcsNode 的运行核心](https://github.com/m969/EcsNode/tree/6a2630fd1f761668da45e3dd3c923c096d0dae43/UnityApp/Assets/App.ThirdParty/EcsNode)，保留 [MIT 许可证](../UnityProject/Assets/TEngine/Runtime/Module/EcsModule/EcsNode/LICENSE)。未导入示例游戏、ETTask、编辑器插件和独立构建链。上游静态事件总线改为模块持有；系统注册使用显式类型列表，不依赖示例项目的过滤器或代码织入。

可在 Unity Test Runner 的 EditMode 中运行 [EcsModuleTests](../UnityProject/Assets/TEngine/Tests/Editor/EcsModuleTests.cs)，测试会进入 Play Mode。
