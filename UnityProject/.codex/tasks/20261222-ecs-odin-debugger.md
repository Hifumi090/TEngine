# Odin ECS 可视化

- 状态：实现及后台测试完成，窗口外观待人工确认
- 授权：用户要求先推送两个已有分支，再做 Odin ECS 可视化，随后确认“改完了直接提交并推送”。新功能仅提交并推送到 `feature/unity-6.7-ecsnode`。
- 推送证据：`git push --atomic origin feature/unity-6.7-lts feature/unity-6.7-ecsnode` 后用 `ls-remote` 核对 LTS `451b3970`、ECS `d7276895`。
- 验收：Editor 只读浏览运行中的节点、系统、实体树、组件数据，能搜索，销毁重建或退出 Play Mode 不残留选中对象。查询不能创建模块；Player 不依赖调试窗口或 Odin Editor。
- 范围：后台 Unity 6000.7.0f1 导入新增脚本、更新生成工程并执行测试，不改场景、包或平台。

## 设计和验证

- `ModuleSystem.TryGetModule` 遍历已注册模块，不走懒加载。`IEcsModule.GetDebugNodes` 将事件总线持有的节点复制至窗口缓冲区。两者以及帧调用计数由 `UNITY_EDITOR` 隔离。
- `TEngine/Debugger/ECS Debugger` 使用 Odin MenuTree 和 PropertyTree，后者只对选中对象创建，切换、关闭、退出 Play Mode 时释放。每 0.25 秒比较树结构和对象引用，避免实体 ID 复用误选。
- 目标为本工作树 `UnityProject`。首次编译发现 `TEngine.Editor.Type` 名称冲突，显式使用 `System.Type` 后 `-batchmode -nographics -runTests -testPlatform EditMode -testFilter EcsModuleTests` PID 12700 退出 0，2/2 通过（`Logs/ecs-odin-1.xml`）。
- 最终 `-batchmode -nographics -runTests -testPlatform EditMode -assemblyNames TEngine.Resource.Tests` PID 22964 退出 0，11/11 通过（`Logs/ecs-odin-regression.xml`），包括 Odin 属性树读取实时组件值、节点重建、选择清理及调用计数。`UnityEditor.SyncVS.SyncSolution` PID 32532 退出 0，确认调试窗口进入 `TEngine.Editor.csproj`。
- `verify --profile code` 单元测试和解决方案构建通过，缺 yaml、markdown_it 阻塞文档检查（`.codex/runs/20261222T065920Z-442bcc90/report.md`）。`verify --profile unity --test-filter TEngine.Resource.Tests --filter-type assembly` 缺 `Tools/unity.exe`（`.codex/runs/20261222T065918Z-789d4268/report.md`）。批处理结果不代表 Pipeline 或可见窗口的鼠标交互、视觉验收；未构建 Player。
