# TEngine 新手引导

在 `GameLogic` 通过 `GameModule.Guide` 启动引导。`GuideWindow` 是 `UILayer.Tips`
上的非全屏窗口，在现有 `UIRoot` 下生成面板，交给 `UIModule` 排序、更新与关闭。
不需要额外的场景管理器、Shader、Resources 目录或窗口 Prefab。

## 快速体验

在 Editor 中运行游戏，等待 `BattleMainUI` 打开，选择
**TEngine → 新手引导 → 播放 BattleMainUI 示例**。依次点击角色信息高亮、点击任意位置、
在最后两秒操作摇杆。示例不自动启动，也不修改原有窗口。用同一菜单可停止播放。

## 从业务窗口启动

在窗口准备好且目标节点可见后调用。以下示例的 `confirmButton` 是目标 `Button`：

```csharp
var steps = new[]
{
    new GuideStep
    {
        Id = "intro", Finish = GuideFinish.Middle, Text = "点击任意位置继续"
    },
    new GuideStep
    {
        Id = "confirm", Finish = GuideFinish.Manual,
        Target = (RectTransform)confirmButton.transform,
        Gesture = GuideGesture.Tap, Pulse = true, Text = "请确认选择"
    },
    new GuideStep
    {
        Id = "done", Finish = GuideFinish.Weak, Duration = 2,
        Mask = Color.clear, Text = "完成"
    }
};
GameModule.Guide.Play(steps, completed: () => Debug.Log("本组已完成"));
```

在确认业务成功的回调中调用 `GameModule.Guide.Finish("confirm")`。
`Finish` 只推进匹配的当前 ID，返回是否推进；`CurrentId` 可用于记录进度。
`Play(steps, startId: "confirm")` 可以从指定步骤开始。多组使用
`PlayLists(new[] { firstList, secondList }, startId: "confirm")`，按传入顺序串联，
ID 在本次播放内必须唯一。列表和步骤配置在播放期间应视为只读。

| 模式 | 指针行为 | 结束条件 |
|---|---|---|
| `Strong` | 阻挡下层，按下和点击都必须在高亮内 | 执行 `OnClick` 后推进，不模拟底层按钮 |
| `Middle` | 全屏拦截 | 点击任意位置执行 `OnClick` 后推进 |
| `Weak` | 不拦截 | 可见期间按非缩放秒数计时 |
| `Manual` | 高亮孔和目标矩形重合的区域允许穿透 | 业务调用 `Finish(id)`，适用于真实点击或拖动 |

`Strong`、`Manual` 必须提供当前 `UIRoot` 下的目标。高亮跟随目标的局部轴对齐包围盒。
`Manual` 由原 UGUI 射线命中下层控件，不会强制分发给被其他控件遮挡的按钮。
引导只处理 UGUI 指针输入，不屏蔽键盘快捷键或独立的游戏输入。
窗口被上层全屏窗口覆盖时暂停更新；目标销毁、失活或其 Canvas 隐藏时停止。
`Stop()`、替换播放或外部关窗不会触发完成回调。无目标的说明步骤由业务在离开页面时主动停止。

## Inspector 配置

可在场景实例上使用 `GuideList`，填写 `Steps` 和可选 `StartId`。运行时可播放列表或预览单步。
预览使用真实流程，会替换当前引导并调用配置的事件。

- 设置 `Shape`、`Padding`、`Stroke`、`Pulse`、`Arrow` 调整高亮。用 `TextOffset` 微调提示位置。
- `TmpFont` 优先于 UGUI `Font`。项目应绑定覆盖目标语言的字体；内置回退字体不保证中文字形。
- `GestureSprite` 为空时以色块演示运动。`Period` 是循环秒数，`Motion` 为归一化进度曲线，
  `DragOffset` 是拖动终点相对目标中心的偏移。
- `Gamepad` 按步内秒数升序配置按键文案和示意图，仅作演示，不自动检测设备或绑定 Input Actions。
- `CustomContent` 引用已有的装饰性 UI 模板，按步骤克隆并销毁；不要放独立 Canvas、射线器或业务按钮。

这里按 [BeginnerGuide](https://github.com/acced/BeginnerGuide) 的功能在 TEngine 中重新实现，
不读取上游 UXTools 的序列化 JSON，也不包含其美术素材、设备映射或独立编辑器。
