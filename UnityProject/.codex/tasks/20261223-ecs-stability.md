# ECS 生命周期与性能回归

- 基线：`feature/unity-6.7-ecsnode`。用户同意按审查建议修改，优先修复六个复现问题。用临时索引确认磁盘文件与 `ec46b0ea` 一致后只快进本地分支与索引，未覆盖文件。
- 验收：销毁出错仍清理所有引用并报告原异常；回调销毁后不再驱动；禁用暂停两种帧回调；重建不复用实例身份；注册系统重建已有实体索引。用相同输入对比压力测试，再调整 Odin 刷新。
- 验证范围：后台导入脚本、生成解决方案、运行测试。无平台切换、真实构建、商业插件分发变更或 Git 发布。

## 实施与验证

- 统一销毁、回滚异常收集及回调有效性检查；禁用暂停帧更新但保留事件。运行域内使用单调实例编号和逻辑时间序号。重新注册系统时重建轮询索引，不重放初始化。快速 Play 模式补充退出时模块清理与进入时业务缓存重置。
- 类型索引末尾补位，帧索引分类型批量压缩，强类型帧委托注册时绑定，广播不再为每次发送创建闭包。Odin 按节点引用和结构版本刷新，提供类型筛选、计时、数量基线和有界事件追踪。
- 用户要求动画改动统一从 LTS 同步。`TEngine.DOTween` 与 ID 等待、取消扩展由 LTS `e09ed022` 提供，通用生命周期来自 `eddc6446`。ECS 在 `2566f57f` 合入，核对动画源码、UniTask 扩展和 UI 测试与 LTS 一致。
- `UnityProject` 使用 Unity 6000.7.0f1：首轮 `-testFilter "EcsStabilityTests;EcsModuleTests"` 8/8；`UnityEditor.SyncVS.SyncSolution` PID 29464 成功，检查生成工程包含新辅助器和测试。最终 `-batchmode -nographics -runTests -testPlatform EditMode -assemblyNames TEngine.Resource.Tests` PID 40440，退出 0，18/18 通过，无跳过，`Logs/stability-final.xml`。
- `workflow.py verify --profile code` 单元测试与完整解决方案构建通过，文档检查缺 yaml、markdown_it（`.codex/runs/20261223T012854Z-56b5e9d9/report.md`）。`--profile unity --test-filter TEngine.Resource.Tests --filter-type assembly` 缺 `Tools/unity.exe`（`.codex/runs/20261223T012854Z-d08a953a/report.md`），上面的 Editor 批处理不是 Pipeline 通过。

## 合入 LTS 后复验

- Unity 6000.7.0f1 同一测试程序集 PID 35420，退出 0，19/19 通过，无跳过（`Logs/tween-ecs-sync.xml`）。包含原生 Tween、动画 ID、多等待者、取消与 UI 生命周期测试。`UnityEditor.SyncVS.SyncSolution` PID 5160 退出 0。
- 项目 `verify --profile unity --test-filter TEngine.Resource.Tests --filter-type assembly` 仍因 `Tools/unity.exe` 缺失阻塞（`.codex/runs/20261224T011104Z-cfc1c524/report.md`）。
- `verify --profile code` 的单元测试和完整解决方案构建通过；文档检查仍缺 `yaml`、`markdown_it`（`.codex/runs/20261224T011107Z-a3f88b0f/report.md`）。

## 独立性能对比

使用 .NET 9 Roslyn 优化编译相同的 ECS 核心测试，关闭分层编译，无 `UNITY_EDITOR`。单节点一个计数系统和一个广播处理器，先预热 1,000 个实体，基线与新代码交替运行 7 轮，以下为 Editor 退出后的中位数，单位 ms。每轮检查实体数量、更新次数、广播次数。不是 Unity/IL2CPP 帧率。

| 实体数 | 创建 | 更新 100 帧 | 销毁前 1,000 个再更新一帧 |
|---|---|---|---|
| 1,000 | 1.52 → 0.43 | 1.09 → 0.58 | 0.35 → 0.18 |
| 10,000 | 4.01 → 7.33 | 12.44 → 7.12 | 3.97 → 0.43 |
| 50,000 | 46.77 → 30.65 | 208.72 → 132.05 | 24.09 → 3.34 |

一万次广播当前线程分配中位数 1,200,000 → 0 字节。10,000 个实体的创建耗时有回退，需要在目标设备进一步定位；未据此加入对象池。未验证禁止域重载后的反复进出、Odin 鼠标交互、所有动画重载或 HybridCLR/IL2CPP 真机。保持调试器只读，不开放运行中编辑和增删实体。
